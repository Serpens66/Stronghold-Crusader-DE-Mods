using BepInEx.Logging;
using CrusaderDE;
using R3;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Backends.NativeX64;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BugfixesAndQoL
{
    internal sealed unsafe partial class WaterboyTargetReservationRuntime
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FindNearestBurningBuildingDelegate(IntPtr buildingManager, int nativeUnitId);

        private readonly ManualLogSource log;
        private ReservationLedger ledger = new ReservationLedger();
        private readonly List<FireReservation> reservationScratch = new List<FireReservation>();
        private readonly List<MaskedFire> maskedFireScratch = new List<MaskedFire>();
        private readonly DetourHandle<FindNearestBurningBuildingDelegate> targetSearchHook =
            new DetourHandle<FindNearestBurningBuildingDelegate>();
        private readonly HookTransaction transaction;
        private readonly IDisposable mapUnloadSubscription;
        private readonly IDisposable mapEndSubscription;
        private readonly IDisposable mapStartSubscription;
        private readonly int targetSearchDisplacedByteCount;
        private readonly string targetSearchScheme;
        private volatile bool correctionAvailable = true;
        private bool initialMapSeedCompleted;
        private volatile bool nativeMapReady;
        private volatile bool optimizationEnabled;
        private volatile bool repairing;
        private bool resyncReady;
        // Settings arrive on the UI thread; the ledger is only touched on the simulation thread.
        private volatile bool ledgerResetPending;

        internal WaterboyTargetReservationRuntime(ManualLogSource log, bool enabled,
            CrusaderLibraryLoadContext context, bool referenceHashMatches)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            optimizationEnabled = enabled;
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            if (!referenceHashMatches || !string.Equals(WaterboyNativeDefinition.ReferenceSha256,
                Shared.DebugLogHelper.CurrentNativeSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The waterboy native contract is not validated for this CrusaderDE.dll.");

            ValidateManagedLayout();

            Shared.NativeResolution resolution = Shared.NativePatternResolver.ResolveUnique(
                context.Memory, WaterboyNativeDefinition.FindNearestBurningBuildingPattern,
                WaterboyNativeDefinition.FindNearestBurningBuildingRva, referenceHashMatches,
                "waterboy nearest-burning-building search", log);
            if (resolution.Rva != WaterboyNativeDefinition.FindNearestBurningBuildingRva)
                throw new InvalidOperationException("The waterboy target search resolved outside its audited RVA.");

            HookTransaction pendingTransaction = null;
            IDisposable pendingMapUnload = null;
            try
            {
                pendingTransaction = new HookTransaction(context.Region,
                    SHCDESE.BepInEx.Bootstrap.Plugin.Instance.LoggerFactory,
                    new HookTransactionOptions
                    {
                        Backend = HookInstallPhase.Backend(),
                        FailureMode = TransactionFailureMode.RollbackAndThrow,
                        OwnsHooks = true,
                        InstallOnCommit = false
                    });
                ulong expectedTargetAddress = unchecked((ulong)context.ModuleHandle.ToInt64()) +
                    unchecked((ulong)resolution.Rva);
                pendingTransaction.AddDetour(targetSearchHook,
                    HookTarget.FromAddress(expectedTargetAddress), FindNearestEligibleFire);
                CommitResult result = Shared.NativePatchGuard.Commit(pendingTransaction, "Waterboy target reservation");
                NativeDetour<FindNearestBurningBuildingDelegate> committedDetour =
                    targetSearchHook.Hook as NativeDetour<FindNearestBurningBuildingDelegate>;
                if (!result.IsCompleteSuccess || !targetSearchHook.Success)
                    throw new InvalidOperationException($"The waterboy target-search detour was not installed: {result}.");
                ValidateCommittedDetour(committedDetour, expectedTargetAddress);

                if (!APIShared.Simulation.SimulationTickEvents.TryRegister(BugfixesAndQoLPlugin.PluginGuid,
                    "waterboy-reservations", OnGameTick, out string tickReason, 300))
                    throw new InvalidOperationException(tickReason);
                pendingMapUnload = Shared.MissionEvents.Initialization.Subscribe(e =>
                {
                    if (e.IsBeforeInitialization) OnMapUnload();
                    else if (e.Phase == APIShared.MissionInitializationPhase.NativeLoaded)
                        OnNativeLoaded(e.Context.Mode.IsRealMultiplayer);
                });
                mapEndSubscription = Shared.MissionEvents.Ended.Subscribe(_ => OnMapUnload());
                // NativeLoaded never replays, and nested/repeated loads can still replace the
                // initialized state. Confirm the final inventory before regular simulation.
                mapStartSubscription = Shared.MissionEvents.Started.Subscribe(e => OnNativeLoaded(e.Context.Mode.IsRealMultiplayer, required: true));

                transaction = pendingTransaction;
                mapUnloadSubscription = pendingMapUnload;
                targetSearchDisplacedByteCount = committedDetour.DisplacedByteCount;
                targetSearchScheme = committedDetour.Scheme.ToString();
                pendingTransaction = null;
                pendingMapUnload = null;
            }
            catch
            {
                correctionAvailable = false;
                nativeMapReady = false; // The APIShared registration is process-owned.
                mapStartSubscription?.Dispose();
                mapEndSubscription?.Dispose();
                pendingMapUnload?.Dispose();
                pendingTransaction?.Dispose();
                throw;
            }

            RegisterRepair();
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/WaterboyTargetReservationRuntime/Constructor", $"Waterboy QoL hook active: rva=0x{resolution.Rva:X}, " +
                    $"scheme={targetSearchScheme}, displaced={targetSearchDisplacedByteCount}, " +
                    $"span=0x{resolution.Rva:X}-0x{resolution.Rva + targetSearchDisplacedByteCount:X}, " +
                    $"stationaryTimeoutTicks={ReservationLedger.StationaryTimeoutTicks}.");
        }

        internal void SetEnabled(bool enabled)
        {
            bool changed = optimizationEnabled != enabled;
            if (!changed)
                return;
            // Request the reset before publishing the new state, so a search never uses a
            // ledger from the previous activation; OnGameTick performs it on the simulation thread.
            ledgerResetPending = true;
            optimizationEnabled = enabled;
        }

        private void ApplyPendingLedgerReset()
        {
            if (!ledgerResetPending)
                return;
            ledger.Clear();
            reservationScratch.Clear();
            maskedFireScratch.Clear();
            initialMapSeedCompleted = false;
            ledgerResetPending = false;
        }

        private int FindNearestEligibleFire(IntPtr buildingManager, int nativeUnitId)
        {
            if (repairing || !correctionAvailable || !optimizationEnabled || ledgerResetPending || !nativeMapReady || !initialMapSeedCompleted)
                return targetSearchHook.Original(buildingManager, nativeUnitId);
            if (!APIShared.Simulation.SimulationTickEvents.TryGetCurrentTick(out int nativeTick))
                return targetSearchHook.Original(buildingManager, nativeUnitId);

            NativeIdentity requester;
            GameUnit* requesterUnit;
            int requesterPlayerId;
            try
            {
                requester = ResolveLivingFiremanIdentity(nativeUnitId);
                requesterUnit = ResolveLivingFireman(requester);
                requesterPlayerId = requesterUnit->r_ControllableForPlayerId;
                if (!IsOptimizedForPlayer(requesterPlayerId) || !IsOriginalFireman(nativeUnitId, requesterUnit))
                    return targetSearchHook.Original(buildingManager, nativeUnitId);
                PruneInvalidReservations(nativeTick);
            }
            catch (Exception exception)
            {
                DisableCorrection("pre-search validation failed", exception);
                return targetSearchHook.Original(buildingManager, nativeUnitId);
            }

            List<MaskedFire> masked = maskedFireScratch;
            masked.Clear();
            FireReservation displacedOwner = null;
            int requesterDistance = 0;
            int previousOwnerDistance = 0;
            int selectedBuildingId = 0;
            bool selectionAccepted = false;
            Exception selectionFailure = null;
            try
            {
                int nearest = -1;
                MaskRequesterSuppression(requester, requesterUnit, masked);
                int attemptLimit = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan().Length + 1;
                for (int attempt = 0; attempt < attemptLimit; attempt++)
                {
                    selectedBuildingId = targetSearchHook.Original(buildingManager, nativeUnitId);
                    if (selectedBuildingId == 0)
                    {
                        ledger.Release(requester.GlobalId, clearSuppression: false);
                        selectionAccepted = true;
                        break;
                    }

                    GameBuilding* target = ResolveBurningBuilding(selectedBuildingId);
                    if (AiCivicRules.LimitFire)
                    {
                        int distance = Distance(requesterUnit, target);
                        if (nearest < 0) nearest = distance;
                        if (distance > nearest + 40)
                        {
                            ledger.Release(requester.GlobalId, clearSuppression: false);
                            selectedBuildingId = 0;
                            selectionAccepted = true;
                            break;
                        }
                    }
                    NativeIdentity targetIdentity = new NativeIdentity(selectedBuildingId, target->r_GlobalId);
                    uint compoundKey = ReadCompoundKey(target);
                    if (!ledger.TryGetCoveringReservation(requesterPlayerId, targetIdentity,
                        compoundKey, requester.GlobalId, out FireReservation conflict))
                    {
                        ReservationClaimResult claim = ledger.Claim(requesterPlayerId, requester,
                            targetIdentity, compoundKey, requesterUnit->r_CurrentTilePositionX,
                            requesterUnit->r_CurrentTilePositionY, nativeTick);
                        if (claim == ReservationClaimResult.Conflict)
                            throw new InvalidOperationException("Reservation changed during target claim.");
                        if (claim == ReservationClaimResult.Suppressed)
                        {
                            MaskCoverage(targetIdentity, compoundKey, masked);
                            continue;
                        }
                        selectionAccepted = true;
                        break;
                    }

                    if (TryResolveLivingFireman(conflict.Owner, out GameUnit* currentOwner) &&
                        currentOwner->r_ControllableForPlayerId == requesterPlayerId &&
                        TryResolveBurningBuilding(conflict.Target, out GameBuilding* ownerTarget))
                    {
                        requesterDistance = Distance(requesterUnit, target);
                        previousOwnerDistance = Distance(currentOwner, ownerTarget);
                        if (WaterboyTargetPolicy.CanTakeOver(requesterUnit->r_AIState,
                            currentOwner->r_AIState, requesterDistance, previousOwnerDistance) &&
                            ledger.TryTransfer(conflict, requesterPlayerId, requester, targetIdentity,
                                compoundKey, requesterUnit->r_CurrentTilePositionX,
                                requesterUnit->r_CurrentTilePositionY, nativeTick))
                        {
                            displacedOwner = conflict;
                            selectionAccepted = true;
                            break;
                        }
                    }

                    MaskCoverage(targetIdentity, compoundKey, masked);
                }
                if (!selectionAccepted)
                    throw new InvalidOperationException("The bounded target-selection loop exhausted all building candidates.");
            }
            catch (Exception exception)
            {
                selectionFailure = exception;
            }
            finally
            {
                RestoreMaskedFires(masked);
                masked.Clear();
            }

            if (selectionFailure != null)
            {
                DisableCorrection("target selection or reservation failed", selectionFailure);
                return targetSearchHook.Original(buildingManager, nativeUnitId);
            }

            if (correctionAvailable && displacedOwner != null)
            {
                InvalidateDisplacedOwner(displacedOwner);
            }
            return selectedBuildingId;
        }

        private void OnNativeLoaded(bool multiplayer, bool required = false)
        {
            try
            {
                ApplyPendingLedgerReset();
                if (!resyncReady && multiplayer)
                {
                    nativeMapReady = false;
                    return;
                }
                if (!Shared.MissionEvents.TryGetCurrentMapTick(out int tick))
                {
                    nativeMapReady = false;
                    if (required) throw new InvalidOperationException("Ready mission has no current map clock.");
                    return; // An enclosing native loader can still be running; Started confirms again.
                }
                if (correctionAvailable && optimizationEnabled) SeedMap(tick);
                nativeMapReady = true;
            }
            catch (Exception ex) { DisableCorrection("native-load reservation reconstruction failed", ex); }
        }

        private void BeginRepair()
        {
            if (!resyncReady) return;
            repairing = true;
            preparedLedger = null;
        }

        private void CompleteRepair()
        {
            if (!repairing) return;
            if (preparedLedger == null)
                throw new InvalidOperationException("Waterboy repair completed without the host reservations.");
            ledger = preparedLedger;
            preparedLedger = null;
            initialMapSeedCompleted = nativeMapReady && correctionAvailable && optimizationEnabled;
            repairing = false;
        }

        private void SeedMap(int tick)
        {
            for (int playerId = 1; playerId <= 8; playerId++)
            {
                ledger.ClearPlayer(playerId);
                SeedPlayerReservations(ledger, playerId, tick, preserveHistory: false);
            }
            initialMapSeedCompleted = true;
        }

        private void OnGameTick(int currentTick)
        {
            try
            {
                ApplyPendingLedgerReset();
                if (repairing || !nativeMapReady || !correctionAvailable || !optimizationEnabled)
                    return;
                if (!initialMapSeedCompleted)
                {
                    SeedMap(currentTick);
                }
                PruneInvalidReservations(currentTick);
            }
            catch (Exception exception)
            {
                DisableCorrection("per-tick reservation validation failed", exception);
            }
        }

        private void SeedPlayerReservations(ReservationLedger targetLedger, int playerId, int currentTick, bool preserveHistory)
        {
            var candidates = new List<SeedCandidate>();
            int unitCount = GameUnitManagerAPI.Instance.GetUnitsAsSpan().Length;
            for (int unitId = 1; unitId <= unitCount; unitId++)
            {
                if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                    unit == null || !APIShared.UnitAccess.IsReallyAlive(unit) ||
                    unit->r_UnitChimp != eChimps.CHIMP_TYPE_FIREMAN || !IsOriginalFireman(unitId, unit) ||
                    unit->r_ControllableForPlayerId != playerId ||
                    (unit->r_AIState != ReservationLedger.WalkingState &&
                     unit->r_AIState != ReservationLedger.ExtinguishingState))
                    continue;
                NativeIdentity targetIdentity = ReadTargetIdentity(unit);
                if (!TryResolveBurningBuilding(targetIdentity, out GameBuilding* target))
                    continue;
                if (preserveHistory && targetLedger.HasRepairHistory(new NativeIdentity(unitId, unit->r_GlobalId))) continue;
                candidates.Add(new SeedCandidate(unitId, unit->r_GlobalId, unit->r_AIState,
                    targetIdentity, ReadCompoundKey(target), unit->r_CurrentTilePositionX,
                    unit->r_CurrentTilePositionY, Distance(unit, target)));
            }
            candidates.Sort(SeedCandidate.Compare);
            foreach (SeedCandidate candidate in candidates)
                targetLedger.Claim(playerId, candidate.Owner, candidate.Target, candidate.CompoundKey,
                    candidate.X, candidate.Y, currentTick);
        }

        private void PruneInvalidReservations(int currentTick)
        {
            ledger.CopyReservationsTo(reservationScratch);
            foreach (FireReservation reservation in reservationScratch)
            {
                bool ownerValid = TryResolveLivingFireman(reservation.Owner, out GameUnit* owner) &&
                    IsOriginalFireman(reservation.Owner.Slot, owner);
                int ownerState = ownerValid ? owner->r_AIState : 0;
                int ownerPlayerId = ownerValid ? owner->r_ControllableForPlayerId : 0;
                NativeIdentity currentTarget = ownerValid ? ReadTargetIdentity(owner) : default;
                ushort x = ownerValid ? owner->r_CurrentTilePositionX : (ushort)0;
                ushort y = ownerValid ? owner->r_CurrentTilePositionY : (ushort)0;
                bool targetBurning = TryResolveBurningBuilding(reservation.Target, out GameBuilding* target);
                uint compoundKey = targetBurning ? ReadCompoundKey(target) : 0;
                ledger.Reconcile(reservation, ownerValid,
                    ownerPlayerId, ownerState, currentTarget, targetBurning, compoundKey,
                    x, y, currentTick);
            }
        }

        private void MaskRequesterSuppression(NativeIdentity requester, GameUnit* requesterUnit,
            List<MaskedFire> masked)
        {
            if (!ledger.TryGetSuppressedCoverage(requester, requesterUnit->r_CurrentTilePositionX,
                requesterUnit->r_CurrentTilePositionY, out NativeIdentity target, out uint compound))
                return;
            if (!TryResolveBurningBuilding(target, out GameBuilding* building) ||
                ReadCompoundKey(building) != compound)
            {
                ledger.ClearSuppression(requester.GlobalId);
                return;
            }
            MaskCoverage(target, compound, masked);
        }

        private void MaskCoverage(NativeIdentity target, uint compoundKey, List<MaskedFire> masked)
        {
            int count = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan().Length;
            for (int buildingId = 1; buildingId <= count; buildingId++)
            {
                if (!APIShared.BuildingAccess.TryGetById(buildingId, out GameBuilding* building, out _) ||
                    building == null || building->r_AliveState != AliveState.IsAlive || building->r_OnFireTicks == 0)
                    continue;
                NativeIdentity identity = new NativeIdentity(buildingId, building->r_GlobalId);
                uint candidateCompound = ReadCompoundKey(building);
                if (!ReservationLedger.CoversSuppression(identity, candidateCompound, target, compoundKey))
                    continue;
                bool alreadyMasked = false;
                foreach (MaskedFire item in masked)
                    if (item.Identity.Equals(identity)) { alreadyMasked = true; break; }
                if (alreadyMasked)
                    continue;
                masked.Add(new MaskedFire(identity, building->r_OnFireTicks));
                building->r_OnFireTicks = 0;
            }
        }

        private void RestoreMaskedFires(List<MaskedFire> masked)
        {
            Exception firstFailure = null;
            foreach (MaskedFire item in masked)
            {
                try
                {
                    if (!APIShared.BuildingAccess.TryGetById(item.Identity.Slot, out GameBuilding* building, out _) ||
                        building == null || building->r_GlobalId != item.Identity.GlobalId)
                        throw new InvalidOperationException($"Masked building identity changed: {item.Identity}.");
                    if (building->r_OnFireTicks != 0)
                        throw new InvalidOperationException($"Masked fire counter changed: {item.Identity}.");
                    building->r_OnFireTicks = item.OriginalFireTicks;
                }
                catch (Exception exception) { if (firstFailure == null) firstFailure = exception; }
            }
            if (firstFailure == null)
                return;
            DisableCorrection("temporary fire counters could not be restored safely", firstFailure);
        }

        private void InvalidateDisplacedOwner(FireReservation displaced)
        {
            if (!TryResolveLivingFireman(displaced.Owner, out GameUnit* owner) ||
                !IsOriginalFireman(displaced.Owner.Slot, owner) ||
                owner->r_AIState != ReservationLedger.WalkingState ||
                !ReadTargetIdentity(owner).Equals(displaced.Target))
                return;
            *(uint*)((byte*)owner + WaterboyNativeDefinition.FiremanTargetGlobalIdOffset) = 0;
        }

        private void OnMapUnload()
        {
            repairing = false;
            preparedLedger = null;
            nativeMapReady = false;
            ledger.Clear();
            reservationScratch.Clear();
            maskedFireScratch.Clear();
            initialMapSeedCompleted = false;
            ledgerResetPending = false;
            // A local fail-closed decision lasts only for the failed map, so every peer
            // starts the next map with the same reservation behavior.
            correctionAvailable = true;
        }

        private bool IsOptimizedForPlayer(int playerId)
        {
            return WaterboyModePolicy.Resolve(true, optimizationEnabled, playerId);
        }

        private static bool IsOriginalFireman(int id, GameUnit* unit)
        {
            if (!APIShared.VariantIdentity.IsOriginalUnit(id, unit->r_GlobalId)) return false;
            int home = unit->r_LinkedProductionBuildingId;
            return home == 0 || (APIShared.BuildingAccess.TryGetById(home, out GameBuilding* building, out _) &&
                building != null && APIShared.VariantIdentity.IsOriginalBuilding(home, building->r_GlobalId));
        }

        private NativeIdentity ResolveLivingFiremanIdentity(int unitId)
        {
            if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                unit == null || !APIShared.UnitAccess.IsReallyAlive(unit) ||
                unit->r_UnitChimp != eChimps.CHIMP_TYPE_FIREMAN || unit->r_GlobalId == 0)
                throw new InvalidOperationException($"Target search received an invalid fireman unit: {unitId}.");
            return new NativeIdentity(unitId, unit->r_GlobalId);
        }

        private static GameUnit* ResolveLivingFireman(NativeIdentity identity)
        {
            if (!TryResolveLivingFireman(identity, out GameUnit* unit))
                throw new InvalidOperationException($"Fireman identity is no longer valid: {identity}.");
            return unit;
        }

        private static bool TryResolveLivingFireman(NativeIdentity identity, out GameUnit* unit) =>
            APIShared.UnitAccess.TryGetById(identity.Slot, out unit, out _) && unit != null &&
            unit->r_GlobalId == identity.GlobalId && APIShared.UnitAccess.IsReallyAlive(unit) &&
            unit->r_UnitChimp == eChimps.CHIMP_TYPE_FIREMAN;

        private static GameBuilding* ResolveBurningBuilding(int buildingId)
        {
            if (!APIShared.BuildingAccess.TryGetById(buildingId, out GameBuilding* building, out _) ||
                building == null || building->r_AliveState != AliveState.IsAlive ||
                building->r_GlobalId == 0 || building->r_OnFireTicks == 0)
                throw new InvalidOperationException($"Vanilla returned a building that is no longer burning: {buildingId}.");
            return building;
        }

        private static bool TryResolveBurningBuilding(NativeIdentity identity, out GameBuilding* building) =>
            APIShared.BuildingAccess.TryGetById(identity.Slot, out building, out _) &&
            building != null && building->r_GlobalId == identity.GlobalId &&
            building->r_AliveState == AliveState.IsAlive && building->r_OnFireTicks != 0;

        private static NativeIdentity ReadTargetIdentity(GameUnit* unit) => new NativeIdentity(
            *(ushort*)((byte*)unit + WaterboyNativeDefinition.FiremanTargetSlotOffset),
            *(uint*)((byte*)unit + WaterboyNativeDefinition.FiremanTargetGlobalIdOffset));

        private static uint ReadCompoundKey(GameBuilding* building) =>
            *(uint*)((byte*)building + WaterboyNativeDefinition.ManagedBuildingCompoundKeyOffset);

        private static int Distance(GameUnit* unit, GameBuilding* building) =>
            WaterboyTargetPolicy.ManhattanDistance(unit->r_CurrentTilePositionX,
                unit->r_CurrentTilePositionY, building->r_TilePositionXBegin,
                building->r_TilePositionYBegin);

        private static bool IsValidPlayerId(int playerId) => playerId >= 1 && playerId <= 8;

        private static void ValidateCommittedDetour(NativeDetour<FindNearestBurningBuildingDelegate> detour,
            ulong expectedTargetAddress)
        {
            if (detour == null)
                throw new InvalidOperationException("The committed waterboy NativeDetour is missing.");
            IntPtr target = new IntPtr(unchecked((long)expectedTargetAddress));
            int displacement = Marshal.ReadInt32(IntPtr.Add(target, 2));
            byte[] patch = new byte[WaterboyNativeDefinition.FindNearestBurningBuildingDisplacedLength];
            Marshal.Copy(target, patch, 0, patch.Length);
            var snapshot = new DetourContractSnapshot
            {
                IsInstalled = detour.IsInstalled,
                TargetAddress = detour.TargetAddress,
                Scheme = detour.Scheme.ToString(),
                DisplacedByteCount = detour.DisplacedByteCount,
                TrampolineAddress = detour.TrampolineAddress,
                TrampolineSize = detour.TrampolineSize,
                HookEntryPointAddress = detour.HookEntryPointAddress,
                OriginalEntryPointAddress = detour.OriginalEntryPointAddress,
                PointerSlot = detour.PointerSlot,
                ChainDepth = detour.ChainDepth,
                EntryPatch = patch,
                ResolvedPointerSlot = IntPtr.Add(target, 6 + displacement),
                PointerSlotTarget = detour.PointerSlot == IntPtr.Zero
                    ? IntPtr.Zero
                    : new IntPtr(Marshal.ReadInt64(detour.PointerSlot))
            };
            if (!WaterboyNativeDefinition.TryValidateDetourContract(
                snapshot, expectedTargetAddress, out string failure))
                throw new InvalidOperationException(
                    $"The committed waterboy NativeDetour does not match the audited contract: {failure}");
        }

        private static void ValidateManagedLayout()
        {
            if (Marshal.SizeOf(typeof(GameBuilding)) != 0x32C ||
                Marshal.OffsetOf(typeof(GameBuilding), nameof(GameBuilding.r_AliveState)).ToInt32() != 0xD0 ||
                Marshal.OffsetOf(typeof(GameBuilding), nameof(GameBuilding.r_GlobalId)).ToInt32() != 0xD8 ||
                Marshal.OffsetOf(typeof(GameBuilding), nameof(GameBuilding.r_OnFireTicks)).ToInt32() != WaterboyNativeDefinition.ManagedBuildingFireTicksOffset ||
                Marshal.SizeOf(typeof(GameUnit)) != 0x490 ||
                Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.r_ControllableForPlayerId)).ToInt32() != 0x92 ||
                Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.r_GlobalId)).ToInt32() != 0x94 ||
                Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.r_AIState)).ToInt32() != 0x2BC)
                throw new InvalidOperationException("The installed managed layouts differ from the audited waterboy contract.");
        }

        private void DisableCorrection(string reason, Exception exception)
        {
            if (!correctionAvailable)
                return;
            correctionAvailable = false;
            ledger.Clear();
            Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/WaterboyTargetReservationRuntime/DisableCorrection", $"Waterboy target reservations disabled; Vanilla remains active. reason={reason}; exception={exception}");
        }

        private readonly struct MaskedFire
        {
            internal MaskedFire(NativeIdentity identity, ushort originalFireTicks)
            { Identity = identity; OriginalFireTicks = originalFireTicks; }
            internal NativeIdentity Identity { get; }
            internal ushort OriginalFireTicks { get; }
        }

        private readonly struct SeedCandidate
        {
            internal SeedCandidate(int unitId, uint globalId, int state, NativeIdentity target,
                uint compoundKey, ushort x, ushort y, int distance)
            {
                UnitId = unitId; Owner = new NativeIdentity(unitId, globalId); State = state;
                Target = target; CompoundKey = compoundKey; X = x; Y = y; Distance = distance;
            }
            internal int UnitId { get; }
            internal NativeIdentity Owner { get; }
            internal int State { get; }
            internal NativeIdentity Target { get; }
            internal uint CompoundKey { get; }
            internal ushort X { get; }
            internal ushort Y { get; }
            internal int Distance { get; }
            internal static int Compare(SeedCandidate left, SeedCandidate right)
            {
                int state = (left.State == ReservationLedger.ExtinguishingState ? 0 : 1)
                    .CompareTo(right.State == ReservationLedger.ExtinguishingState ? 0 : 1);
                if (state != 0) return state;
                int distance = left.Distance.CompareTo(right.Distance);
                return distance != 0 ? distance : left.UnitId.CompareTo(right.UnitId);
            }
        }
    }
}
