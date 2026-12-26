// Feature: Fix synchronized movement speed for mixed troop groups.
using APIShared.Multiplayer;
using BepInEx.Logging;
using Pathfinding.UnitCommands;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.MapLoader;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using RedBird.Core.Memory;

namespace Pathfinding
{
    internal sealed unsafe partial class TroopMovementFixRuntime
    {
        private const int ExpectedMaximumTrackedUnits = 10000;

        // The complete native tribe record stores freeUnitSpeeds at +0x56C.
        // Script Extender's GameTribe* begins +0x2A into that record.
        private const int TribeFreeUnitSpeedsOffset = 0x542;
        private const int TribeMovementSpeedOffset = 0x54E;
        private const string SaveDataIdentifier = "BugfixesAndQoL-TroopMovementSync";
        private const int RepairEntryBytes = sizeof(ushort) + sizeof(uint) + 2 * sizeof(byte) + 4 * sizeof(ushort);
        private const int RepairMemberBytes = 4 * sizeof(ushort) + sizeof(uint) + sizeof(byte);
        private const int RepairRecordBytes = sizeof(ushort) + SynchronizedMovementCadencePatch.MaximumTrackedTribeId * RepairEntryBytes +
            FeatureSaveLimits.MaximumEntries * RepairMemberBytes;

        private readonly ManualLogSource log;
        private readonly PathfindingViewModel settings;
        private Dictionary<int, TribeSynchronization>
            synchronizationByTribeId =
                new Dictionary<int, TribeSynchronization>();
        private readonly Dictionary<int, PendingTribeSource>
            pendingTribeSourcesByTargetId =
                new Dictionary<int, PendingTribeSource>();
        private readonly Dictionary<int, (int Tribe, uint Global, TribeSynchronization Order)> deleting =
            new Dictionary<int, (int, uint, TribeSynchronization)>();
        private readonly List<int> unitIds =
            new List<int>(ExpectedMaximumTrackedUnits);
        private readonly Dictionary<eChimps, UnitTypeMovementInfo>
            unitTypeMovementInfoByType =
                new Dictionary<eChimps, UnitTypeMovementInfo>(
                    (int)eChimps.CHIMP_NUM_TYPES);
        private readonly List<IDisposable> troopSubscriptions =
            new List<IDisposable>(5);
        private readonly MovementLoggingStateTracker movementLoggingState =
            new MovementLoggingStateTracker();

        private SpearmanMovementPatch spearmanMovementPatch;
        private static SpearmanMovementPatch processSpearmanMovementPatch;
        private SynchronizedMovementCadencePatch cadencePatch;
        private SessionSaveRecordSlot<TroopMovementSyncSaveState> saveSlot;
        private GameUnit* unitArray;
        private int unitArrayLength;
        private IntPtr libraryHandle;
        private int libraryLength;
        private ScanRegion nativeRegion;
        private bool nativeLibraryAvailable;
        private bool fixedLayoutHashValidated;
        private bool fixedLayoutErrorLogged;
        private bool initializationFailed;
        private bool resyncRegistered;

        public TroopMovementFixRuntime(
            ManualLogSource log,
            PathfindingViewModel settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings =
                settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public void InitializeNative(
            IntPtr newLibraryHandle,
            ScanRegion region,
            ReadOnlySpan<byte> memory,
            bool isFixedLayoutHashValidated)
        {
            if (nativeLibraryAvailable)
                return;

            if (newLibraryHandle == IntPtr.Zero || memory.Length == 0)
                throw new ArgumentException("The Crusader library is unavailable.");

            libraryHandle = newLibraryHandle;
            libraryLength = memory.Length;
            nativeRegion = region ?? throw new ArgumentNullException(nameof(region));
            fixedLayoutHashValidated = isFixedLayoutHashValidated;
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            unitArray = units._array;
            unitArrayLength = units.Length;
            if (unitArray == null || unitArrayLength <= 0)
                throw new InvalidOperationException("The native unit array is unavailable.");
            nativeLibraryAvailable = true;
            MovementCadenceIntegration.StateChanged += ApplySetting;
            try
            {
                // APIShared closes native registration at the first mission. Later settings
                // changes and late rally consumers only toggle the process-lifetime tables.
                if (fixedLayoutHashValidated)
                    EnableCadencePatch();
                ApplySetting();
            }
            catch (Exception ex)
            {
                // A conflicting native hook must disable only the movement feature.
                initializationFailed = true;
                MovementCadenceIntegration.StateChanged -= ApplySetting;
                Disable();
                Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/TroopMovementFix3Runtime/InitializeNative", $"Pathfinding Troop Movement Fix could not be initialized and remains inactive: {ex}");
            }
        }

        public void ApplySetting()
        {
            if (!nativeLibraryAvailable || initializationFailed)
                return;

            bool shouldEnableTroopMovementFix =
                fixedLayoutHashValidated &&
                settings.EnableMod &&
                settings.EnableTroopMovementFix;
            bool shouldEnableCadencePatch =
                fixedLayoutHashValidated &&
                ((settings.EnableMod && (settings.EnableTroopMovementFix || settings.EnableRallyTerrainSlowdownFix)) ||
                 MovementCadenceIntegration.HasFastRecruitCallbacks);

            if (((settings.EnableMod &&
                  (settings.EnableTroopMovementFix || settings.EnableRallyTerrainSlowdownFix)) ||
                 MovementCadenceIntegration.HasFastRecruitCallbacks) &&
                !fixedLayoutHashValidated &&
                !fixedLayoutErrorLogged)
            {
                fixedLayoutErrorLogged = true;
                Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/TroopMovementFix3Runtime/ApplySetting", "Pathfinding movement hooks remain inactive because their fixed native tribe and unit field layouts are not validated for this CrusaderDE.dll.");
            }

            cadencePatch?.SetSynchronizationEnabled(
                shouldEnableTroopMovementFix);
            cadencePatch?.SetTerrainEnabled(settings.EnableMod && settings.EnableRallyTerrainSlowdownFix);

            try
            {
                if (shouldEnableTroopMovementFix &&
                    !AreTroopMovementFixComponentsActive)
                {
                    EnableTroopMovementFixComponents();
                }
                else if (AreTroopMovementFixComponentsActive)
                {
                    spearmanMovementPatch.SetEnabled(
                        shouldEnableTroopMovementFix);
                    if (!shouldEnableTroopMovementFix)
                        DeactivateTroopMovementFix();
                }
            }
            catch
            {
                cadencePatch?.SetSynchronizationEnabled(false);
                if (!MovementCadenceIntegration.HasFastRecruitCallbacks && !settings.EnableRallyTerrainSlowdownFix)
                    DisableCadencePatch();

                throw;
            }

            if (!shouldEnableCadencePatch)
                DisableCadencePatch();

            bool sameSpeedActive = shouldEnableTroopMovementFix &&
                cadencePatch != null &&
                AreTroopMovementFixComponentsActive;
            bool rallyActive = cadencePatch != null &&
                MovementCadenceIntegration.IsRallyEnabled;
            bool nativeFastpathsActive = cadencePatch != null;
            if (movementLoggingState.TryUpdate(
                    sameSpeedActive,
                    rallyActive,
                    nativeFastpathsActive))
            {
                TroopMovementFixModLog.Debug(
                    log,
                    $"Movement features: sameSpeed={sameSpeedActive}, " +
                    $"rally={rallyActive}, " +
                    $"rallyTerrain={settings.EnableMod && settings.EnableRallyTerrainSlowdownFix && cadencePatch?.IsTerrainAvailable == true}, " +
                    $"nativeFastpaths={nativeFastpathsActive}.");
            }
        }

        // The native save keeps the synchronized tribe speed (+0x54E) and the cleared free-unit
        // speed, but neither the speed to restore nor the cadence entry. Without them a loaded
        // tribe keeps the slowest member's speed after its synchronized order ends.
        public void InitializeSaveData()
        {
            if (saveSlot != null)
                return;

            saveSlot = SessionSaveRecordSlot<TroopMovementSyncSaveState>.Register(
                log,
                SaveDataIdentifier,
                CaptureSaveState,
                state => MessagePack.MessagePackSerializer.Serialize(state),
                bytes => MessagePack.MessagePackSerializer.Deserialize<TroopMovementSyncSaveState>(bytes));
        }

        internal void InitializeResync()
        {
            resyncRegistered = MultiplayerResync.TryRegister(
                PathfindingPlugin.PluginGuid, "troop-movement-cadence", 6, RepairRecordBytes,
                CaptureRepair, PrepareRepair, CommitRepair, out string reason);
            if (!resyncRegistered)
                TroopMovementFixModLog.Warning(log, "Troop movement repair unavailable: " + reason);
        }

        private byte[] CaptureRepair()
        {
            if (!IsFeatureEnabled)
                return Array.Empty<byte>();

            var tribeIds = new List<int>(synchronizationByTribeId.Keys);
            tribeIds.Sort();
            using (var stream = new MemoryStream())
            using (var output = new BinaryWriter(stream))
            {
                ushort count = 0;
                output.Write(count);
                foreach (int tribeId in tribeIds)
                {
                    TribeSynchronization state = synchronizationByTribeId[tribeId];
                    if (!MatchesLiveTribe(tribeId, state, out GameTribe* _))
                        continue;

                    output.Write((ushort)tribeId);
                    output.Write(state.TribeGlobalId);
                    output.Write((byte)state.Owner);
                    output.Write((byte)state.Cadence);
                    output.Write(state.RunningSpeedBonus);
                    output.Write(state.PreviousMovementSpeed);
                    output.Write(state.AppliedMovementSpeed);
                    var members = CaptureLivePaceMembers(tribeId, state.Members);
                    output.Write((ushort)(members?.Length ?? 0));
                    if (members != null)
                    {
                        foreach (var member in members)
                        {
                            output.Write(member.UnitId);
                            output.Write(member.GlobalId);
                            output.Write(member.Delay);
                            output.Write(member.Cadence);
                            output.Write(member.Bonus);
                            output.Write(member.OrderGroup);
                        }
                    }
                    count++;
                }
                stream.Position = 0;
                output.Write(count);
                return stream.ToArray();
            }
        }

        private Dictionary<int, TribeSynchronization> PrepareRepair(ReadOnlyMemory<byte> record)
        {
            var states = new Dictionary<int, TribeSynchronization>();
            if (record.IsEmpty)
                return states;
            if (!IsFeatureEnabled || record.Length < sizeof(ushort) || record.Length > RepairRecordBytes)
                throw new InvalidDataException("Troop movement state is unavailable or its repair record has an invalid size.");

            using (var stream = new MemoryStream(record.ToArray(), writable: false))
            using (var input = new BinaryReader(stream))
            {
                int count = input.ReadUInt16();
                if (record.Length < sizeof(ushort) + count * RepairEntryBytes)
                    throw new InvalidDataException("Unexpected troop movement entry count.");
                int previousTribeId = 0;
                var unitIds = new HashSet<int>();
                for (int index = 0; index < count; index++)
                {
                    if (stream.Length - stream.Position < RepairEntryBytes)
                        throw new InvalidDataException("Truncated troop movement entry.");
                    int tribeId = input.ReadUInt16();
                    uint globalId = input.ReadUInt32();
                    ushort owner = input.ReadByte();
                    var cadence = (SynchronizedMovementCadence)input.ReadByte();
                    if (tribeId <= previousTribeId || tribeId > SynchronizedMovementCadencePatch.MaximumTrackedTribeId ||
                        globalId == 0 || owner == 0 || owner > GamePlayerManagerAPI.MAX_PLAYERS ||
                        cadence > SynchronizedMovementCadence.Native)
                        throw new InvalidDataException("Invalid troop movement repair entry.");
                    previousTribeId = tribeId;
                    ushort bonus = input.ReadUInt16(), previous = input.ReadUInt16(), applied = input.ReadUInt16();
                    int membersCount = input.ReadUInt16();
                    if (membersCount > FeatureSaveLimits.MaximumEntries - unitIds.Count ||
                        stream.Length - stream.Position < membersCount * RepairMemberBytes ||
                        (membersCount != 0 && cadence != SynchronizedMovementCadence.Native) ||
                        (cadence != SynchronizedMovementCadence.Running && bonus != 0))
                        throw new InvalidDataException("Invalid troop movement cohort.");
                    var members = membersCount == 0 ? null : new TroopMarchPaceMember[membersCount];
                    int previousUnitId = 0;
                    for (int memberIndex = 0; memberIndex < membersCount; memberIndex++)
                    {
                        var member = new TroopMarchPaceMember(input.ReadUInt16(), input.ReadUInt32(),
                            input.ReadUInt16(), input.ReadByte(), input.ReadUInt16(), input.ReadUInt16());
                        if (!member.IsValid || member.UnitId <= previousUnitId || !unitIds.Add(member.UnitId))
                            throw new InvalidDataException("Invalid troop movement member.");
                        members[memberIndex] = member;
                        previousUnitId = member.UnitId;
                    }
                    var state = new TribeSynchronization(globalId, owner, cadence, bonus, previous, applied, members);
                    if (MatchesLiveTribe(tribeId, state, out _))
                        states.Add(tribeId, state);
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Unexpected troop movement data.");
            }
            return states;
        }

        private void CommitRepair(Dictionary<int, TribeSynchronization> states)
        {
            cadencePatch?.ClearAllSynchronization();
            synchronizationByTribeId = states;
            foreach (KeyValuePair<int, TribeSynchronization> entry in states)
                PublishSynchronization(entry.Key, entry.Value);
        }

        private static bool MatchesLiveTribe(int tribeId, TribeSynchronization state, out GameTribe* tribe) =>
            TryGetTribe(tribeId, out tribe) && tribe->r_AliveState == AliveState.IsAlive &&
            tribe->r_GlobalId == state.TribeGlobalId && tribe->r_PlayerIdOwner == state.Owner;

        private TroopMovementSyncSaveState CaptureSaveState()
        {
            var tribeIds = new List<int>(synchronizationByTribeId.Keys);
            tribeIds.Sort();
            var entries = new List<TroopMovementSyncSaveEntry>(tribeIds.Count);
            foreach (int tribeId in tribeIds)
            {
                TribeSynchronization synchronization = synchronizationByTribeId[tribeId];
                if (!TryGetTribe(tribeId, out GameTribe* tribe) ||
                    tribe->r_GlobalId != synchronization.TribeGlobalId || tribe->r_PlayerIdOwner != synchronization.Owner)
                    continue;

                entries.Add(new TroopMovementSyncSaveEntry
                {
                    TribeId = tribeId,
                    TribeGlobalId = synchronization.TribeGlobalId,
                    Running = synchronization.Cadence == SynchronizedMovementCadence.Running,
                    NativeCadence = synchronization.Cadence == SynchronizedMovementCadence.Native,
                    Members = CaptureLivePaceMembers(tribeId, synchronization.Members),
                    RunningSpeedBonus = synchronization.RunningSpeedBonus,
                    PreviousMovementSpeed = synchronization.PreviousMovementSpeed,
                    AppliedMovementSpeed = synchronization.AppliedMovementSpeed
                });
            }

            return new TroopMovementSyncSaveState { Entries = entries.ToArray() };
        }

        // Runs at the loaded session's start, before its first simulation tick, on every peer
        // with that peer's save copy.
        public void RestoreSessionState(Shared.GameplaySessionStartedContext context)
        {
            if (saveSlot == null || !saveSlot.TryTake(context, out TroopMovementSyncSaveState state))
                return;

            ClearSynchronization();
            if (state.Entries.Length == 0)
                return;
            if (!nativeLibraryAvailable || initializationFailed || !fixedLayoutHashValidated)
            {
                TroopMovementFixModLog.Warning(
                    log,
                    $"Troop movement save data ignored because the native tribe layout is unavailable: tribes={state.Entries.Length}.");
                return;
            }

            bool enabled = IsFeatureEnabled;
            int restored = 0;
            int reverted = 0;
            int rejected = 0;
            foreach (TroopMovementSyncSaveEntry entry in state.Entries)
            {
                if (!TryGetTribe(entry.TribeId, out GameTribe* tribe) ||
                    tribe->r_GlobalId != entry.TribeGlobalId)
                {
                    rejected++;
                    continue;
                }

                if (!enabled)
                {
                    // Same result as DeactivateTroopMovementFix in the uninterrupted game.
                    ushort* movementSpeed =
                        (ushort*)((byte*)tribe + TribeMovementSpeedOffset);
                    if (*movementSpeed == entry.AppliedMovementSpeed)
                        *movementSpeed = entry.PreviousMovementSpeed;
                    reverted++;
                    continue;
                }

                var synchronization = new TribeSynchronization(
                    tribe->r_GlobalId,
                    tribe->r_PlayerIdOwner,
                    entry.NativeCadence ? SynchronizedMovementCadence.Native : entry.Running
                        ? SynchronizedMovementCadence.Running
                        : SynchronizedMovementCadence.Walking,
                    entry.RunningSpeedBonus,
                    entry.PreviousMovementSpeed,
                    entry.AppliedMovementSpeed,
                    CaptureLivePaceMembers(entry.TribeId, entry.Members));
                synchronizationByTribeId[entry.TribeId] = synchronization;
                PublishSynchronization(entry.TribeId, synchronization);
                restored++;
            }

            TroopMovementFixModLog.Debug(
                log,
                $"Troop movement synchronization restored from save: restored={restored}, " +
                $"revertedToVanilla={reverted}, rejected={rejected}.");
        }

        private bool AreTroopMovementFixComponentsActive =>
            spearmanMovementPatch != null &&
            troopSubscriptions.Count != 0;

        private bool IsFeatureEnabled =>
            settings.EnableMod &&
            settings.EnableTroopMovementFix &&
            (resyncRegistered || Shared.MissionEvents.CurrentContext?.Mode.IsRealMultiplayer != true) &&
            cadencePatch != null &&
            AreTroopMovementFixComponentsActive;

        private ReadOnlySpan<byte> GetNativeLibraryMemory()
        {
            // The module stays loaded for the process lifetime, so this span
            // remains valid when an option installs a native patch later.
            return nativeRegion == null ? ReadOnlySpan<byte>.Empty : nativeRegion.Span;
        }

        private void EnableCadencePatch()
        {
            SynchronizedMovementCadencePatch newCadencePatch = null;

            try
            {
                newCadencePatch =
                new SynchronizedMovementCadencePatch(
                        log,
                        nativeRegion,
                        GetNativeLibraryMemory(),
                        unchecked((ulong)libraryHandle.ToInt64()),
                        fixedLayoutHashValidated);

                cadencePatch = newCadencePatch;
                MovementCadenceIntegration.SetCadencePatch(newCadencePatch);
            }
            catch
            {
                newCadencePatch?.Dispose();
                throw;
            }
        }

        private void EnableTroopMovementFixComponents()
        {
            ReadOnlySpan<byte> memory =
                GetNativeLibraryMemory();

            SpearmanMovementPatch newSpearmanMovementPatch = null;
            List<IDisposable> newSubscriptions =
                new List<IDisposable>(4);

            try
            {
                newSpearmanMovementPatch = new SpearmanMovementPatch(
                    log,
                    nativeRegion,
                    memory,
                    unchecked((ulong)libraryHandle.ToInt64()),
                    fixedLayoutHashValidated);
                processSpearmanMovementPatch = newSpearmanMovementPatch;

                newSubscriptions.Add(
                    TribeR3EventHooks.OnTribeAssignUnit.Observable
                        .Subscribe(OnTribeAssignUnit));
                newSubscriptions.Add(
                    TribeR3EventHooks.OnTribeCreate.Observable
                        .Subscribe(OnTribeCreate));
                newSubscriptions.Add(
                    TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable
                        .Subscribe(OnTribeIssueOrderMoveHere));
                newSubscriptions.Add(UnitR3EventHooks.OnUnitDelete.Observable.Subscribe(OnMarchMemberDeleted));
                TribeCommandDispatchBoundary.BindMarchPace(OnAcceptedTarget);
                newSubscriptions.Add(TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (!TribeCommandDispatchBoundary.IsAvailable && args.Phase == EventHookPhase.Post)
                        OnAcceptedTarget(args);
                }));
                newSubscriptions.Add(
                    Shared.MissionEvents.Ended
                        .Subscribe(OnUnloadMap));

                InstallMarchSelectionHook();
                spearmanMovementPatch = newSpearmanMovementPatch;
                spearmanMovementPatch.SetEnabled(true);
                troopSubscriptions.AddRange(newSubscriptions);
            }
            catch
            {
                foreach (IDisposable subscription in newSubscriptions)
                    subscription.Dispose();

                newSpearmanMovementPatch?.Dispose();
                throw;
            }

        }

        private void DisableTroopMovementFixComponents()
        {
            DeactivateTroopMovementFix();
        }

        private void DeactivateTroopMovementFix()
        {
            spearmanMovementPatch?.SetEnabled(false);
            cadencePatch?.SetSynchronizationEnabled(false);
            foreach (int tribeId in
                     new List<int>(synchronizationByTribeId.Keys))
            {
                RemoveSynchronization(tribeId, restoreSpeed: true);
            }

            ClearSynchronization();
        }

        private void DisableCadencePatch()
        {
            cadencePatch?.SetSynchronizationEnabled(false);
            cadencePatch?.SetTerrainEnabled(false);
            if (!MovementCadenceIntegration.HasFastRecruitCallbacks)
                cadencePatch?.SetRallyEnabled(false);
        }

        private void Disable()
        {
            if (AreTroopMovementFixComponentsActive ||
                synchronizationByTribeId.Count != 0)
            {
                DisableTroopMovementFixComponents();
            }

            DisableCadencePatch();
        }

        private void OnTribeIssueOrderMoveHere(TribeIssueOrderMoveHereEventArgs args)
        {
            if (args.Phase == EventHookPhase.Post && args.ReturnValue == 1 &&
                UnitCommandPathAPI.Runtime?.DispatchesMarchPace != true)
                ReconcileMarchPace(args, null);
        }

        private void OnUnloadMap(APIShared.MissionLifecycleNotification args)
        {
            ClearSynchronization();
        }

        private void OnAcceptedTarget(
            TribeIssueOrderWithTargetEventArgs args)
        {
            if (IsFeatureEnabled && !(UnitCommandPathRuntime.IsAttackCommand(args.AICommand) &&
                UnitCommandPathAPI.Runtime?.reconcileAttackPace != null &&
                TryGetTribe(args.TribeId, out var tribe) && ManualCommandOwner.Is(tribe->r_PlayerIdOwner)))
                RemoveSynchronization(args.TribeId, restoreSpeed: true);
        }

        // Delete Pre and Post use different event objects. A veto produces no Post.
        // Capture the exact order before the native record loses its tribe and verify
        // removal after the call. A replacement order or a reused slot cannot inherit it.
        private void OnMarchMemberDeleted(UnitDeleteEventArgs args)
        {
            if (!IsFeatureEnabled || args.UnitId == 0 || args.UnitId > unitArrayLength || unitArray == null) return;
            int id = (int)args.UnitId;
            GameUnit* unit = unitArray + id - 1;
            if (args.Phase == EventHookPhase.Pre)
            {
                deleting.Remove(id);
                int tribeId = unit->r_TribeId;
                if (tribeId > 0 && synchronizationByTribeId.TryGetValue(tribeId, out var state))
                    deleting[id] = (tribeId, unit->r_GlobalId, state);
                return;
            }
            if (!deleting.TryGetValue(id, out var before)) return;
            deleting.Remove(id);
            if ((unit->r_GlobalId == before.Global && APIShared.UnitAccess.IsReallyAlive(unit)) ||
                !synchronizationByTribeId.TryGetValue(before.Tribe, out var order) ||
                !order.Equals(before.Order) || !MatchesLiveTribe(before.Tribe, order, out var tribe) ||
                TribeCommandDispatchBoundary.IsMovingTribe(before.Tribe)) return;

            if (order.Members == null)
            {
                ApplyMarchPace(before.Tribe, tribe, null);
                return;
            }
            var removed = Array.Find(order.Members, m => m.UnitId == id && m.GlobalId == before.Global);
            if (removed.OrderGroup == 0) return;
            var participants = new HashSet<QueueUnitIdentity>();
            foreach (var member in order.Members)
            {
                // A partially rejected order can retain a separate earlier cadence.
                if (member.UnitId != id && member.OrderGroup == removed.OrderGroup)
                    participants.Add(new QueueUnitIdentity(member.UnitId, member.GlobalId));
            }
            ApplyMarchPace(before.Tribe, tribe, (member, global) =>
                participants.Contains(new QueueUnitIdentity(member, global))
                    ? MarchParticipation.Marching : MarchParticipation.Previous);
        }

        private void OnTribeAssignUnit(TribeAssignUnitEventArgs args)
        {
            if (!IsFeatureEnabled ||
                args.Phase != EventHookPhase.Pre ||
                args.UnitId <= 0)
            {
                return;
            }

            int previousTribeId = 0;
            if (APIShared.UnitAccess.TryGetById(
                    args.UnitId,
                    out GameUnit* unit, out _) &&
                unit != null)
            {
                previousTribeId = unit->r_TribeId;
            }

            if (previousTribeId > 0)
            {
                pendingTribeSourcesByTargetId.Remove(args.TribeId);
            }
            else if (unit != null &&
                pendingTribeSourcesByTargetId.TryGetValue(
                    args.TribeId,
                    out PendingTribeSource pendingSource))
            {
                pendingTribeSourcesByTargetId.Remove(args.TribeId);
                if (TryGetTribe(args.TribeId, out GameTribe* targetTribe) &&
                    targetTribe->r_GlobalId == pendingSource.TargetTribeGlobalId &&
                    targetTribe->r_UnitsInGroup == 0 &&
                    TryGetTribe(pendingSource.SourceTribeId, out GameTribe* sourceTribe) &&
                    sourceTribe->r_GlobalId == pendingSource.SourceTribeGlobalId &&
                    pendingSource.MemberGlobalIds.TryGetValue(
                        args.UnitId,
                        out uint expectedGlobalId) &&
                    unit->r_GlobalId == expectedGlobalId)
                {
                    previousTribeId = pendingSource.SourceTribeId;
                }
            }

            bool keepPartialPace = regroupingSelection &&
                synchronizationByTribeId.TryGetValue(previousTribeId, out var previousPace) &&
                previousPace.Members != null;
            if (!keepPartialPace && !TribeCommandDispatchBoundary.IsMovingTribe(previousTribeId))
                RemoveSynchronization(previousTribeId, restoreSpeed: true);
            if (args.TribeId != previousTribeId &&
                !TribeCommandDispatchBoundary.IsMovingTribe(args.TribeId))
            {
                RemoveSynchronization(args.TribeId, restoreSpeed: true);
            }
        }

        private void OnTribeCreate(TribeCreateEventArgs args)
        {
            // The patrol split's tribe has no selection source. In real multiplayer the selection
            // (tribe manager +0) is local to each peer while simulation-side creates run on all peers;
            // a pending source would make only the owner restore speed/cadence of the source tribe
            // (desync, analysis 12.12.2026), so the heuristic is single-player only.
            if (!IsFeatureEnabled || args.Phase != EventHookPhase.Post ||
                args.ReturnValue <= 0 || args.ReturnValue > int.MaxValue ||
                Pathfinding.UnitCommands.UnitCommandPathRuntime.CreatingPatrolSplitTribe ||
                Shared.MissionEvents.CurrentContext?.Mode.IsRealMultiplayer == true)
            {
                return;
            }

            GameTribeManager* manager =
                GameTribeManagerAPI.Instance.GetTribeManager().Pointer;
            if (manager == null || manager->CurrentSelectedTribeId > int.MaxValue)
                return;

            int sourceTribeId = unchecked((int)manager->CurrentSelectedTribeId);
            int targetTribeId = unchecked((int)args.ReturnValue);
            if (!synchronizationByTribeId.ContainsKey(sourceTribeId) ||
                !TryGetTribe(sourceTribeId, out GameTribe* sourceTribe) ||
                !TryGetTribe(targetTribeId, out GameTribe* targetTribe) ||
                sourceTribe->r_PlayerIdOwner != args.PlayerIdOwner ||
                targetTribe->r_PlayerIdOwner != args.PlayerIdOwner ||
                targetTribe->r_UnitsInGroup != 0)
            {
                return;
            }

            var memberIds = new List<int>();
            GameTribeManagerAPI.Instance.GetUnits(sourceTribeId, memberIds);
            var memberGlobalIds = new Dictionary<int, uint>(memberIds.Count);
            foreach (int unitId in memberIds)
            {
                if (unitId > 0 &&
                    APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) &&
                    unit != null)
                {
                    memberGlobalIds[unitId] = unit->r_GlobalId;
                }
            }

            if (memberGlobalIds.Count != 0)
            {
                pendingTribeSourcesByTargetId[targetTribeId] = new PendingTribeSource(
                    sourceTribeId,
                    sourceTribe->r_GlobalId,
                    targetTribe->r_GlobalId,
                    memberGlobalIds);
            }
        }

        internal void ReconcileMarchPace(TribeIssueOrderMoveHereEventArgs args, ManualRegionAdmissionBatch batch)
        {
            if (!IsFeatureEnabled || (batch?.PatrolLeg != true && (!args.IsNewOrder || args.MoveType == TribeMoveType.NoChange)) ||
                !TryGetTribe(args.TribeId, out GameTribe* tribe))
                return;

            ApplyMarchPace(args.TribeId, tribe, batch == null ? null :
                (id, global) => batch.ExcludesFromMarchPace(id, global) ? MarchParticipation.Previous : MarchParticipation.Marching);
        }

        internal void ReconcileAttackPace(int tribeId, Func<int, uint, MarchParticipation> participation)
        {
            if (IsFeatureEnabled && TryGetTribe(tribeId, out GameTribe* tribe) &&
                ManualCommandOwner.Is(tribe->r_PlayerIdOwner))
                ApplyMarchPace(tribeId, tribe, participation);
        }

        private void ApplyMarchPace(int tribeId, GameTribe* tribe, Func<int, uint, MarchParticipation> participation)
        {
            synchronizationByTribeId.TryGetValue(tribeId, out TribeSynchronization previous);
            RemoveSynchronization(tribeId, restoreSpeed: true);
            // The input wrapper writes the native mode. The event's MoveType does not encode it.
            bool freeUnitSpeeds = *(ushort*)((byte*)tribe + TribeFreeUnitSpeedsOffset) != 0;
            if (participation == null ? !freeUnitSpeeds : cadencePatch.HasFlatMarchPace)
                TryApplyMixedGroupSynchronization(tribeId, participation, previous, freeUnitSpeeds);
        }

        private bool TryApplyMixedGroupSynchronization(int tribeId, Func<int, uint, MarchParticipation> participation,
            TribeSynchronization previous, bool freeUnitSpeeds)
        {
            if (!TryGetTribe(tribeId, out GameTribe* tribe))
            {
                TroopMovementFixModLog.Warning(
                    log,
                    $"Mixed-group synchronization could not access " +
                    $"tribeId={tribeId}; this order remains Vanilla.");
                return false;
            }

            unitIds.Clear();
            unitTypeMovementInfoByType.Clear();
            if (!GameTribeManagerAPI.Instance.GetUnits(tribeId, unitIds))
                return false;

            ushort slowestMaximumSpeed = 0, firstMaximumSpeed = 0;
            bool mixedEffectiveSpeed = false, hasVariantDelay = false;
            ushort sharedRunningSpeedBonus = 0;
            int activeUnitCount = 0;
            var admitted = participation == null ? null : new List<TroopMarchPaceMember>();
            var retained = participation == null ? null : new List<TroopMarchPaceMember>();
            var previousMembers = previous.TribeGlobalId == tribe->r_GlobalId && previous.Members != null
                ? Array.ConvertAll(previous.Members, member => (int)member.UnitId) : null;
            bool supportsSharedCadence = true;
            bool improvedSpearmen =
                GamePlayerManagerAPI.Instance.IsImprovedSpearman();

            foreach (int unitId in unitIds)
            {
                // Tribe membership can contain the empty sentinel 0, while
                // the native array is zero-based. Validate once, then convert
                // exactly once at the array boundary.
                if (unitId <= 0 ||
                    unitId > unitArrayLength)
                {
                    continue;
                }

                GameUnit* unit = unitArray + unitId - 1;
                if (unit == null ||
                    !APIShared.UnitAccess.IsReallyAlive(unit))
                {
                    continue;
                }
                var role = participation?.Invoke(unitId, unit->r_GlobalId) ?? MarchParticipation.Marching;
                if (role == MarchParticipation.Stationary) continue;
                if (role == MarchParticipation.Previous)
                {
                    int oldIndex = previousMembers == null ? -1 : Array.BinarySearch(previousMembers, unitId);
                    if (oldIndex >= 0 && previous.Members[oldIndex].GlobalId == unit->r_GlobalId)
                        retained.Add(previous.Members[oldIndex]);
                    else if (previous.Cadence != SynchronizedMovementCadence.Native && previous.Members == null &&
                        previous.TribeGlobalId == tribe->r_GlobalId)
                        retained.Add(new TroopMarchPaceMember((ushort)unitId, unit->r_GlobalId,
                            previous.AppliedMovementSpeed, (byte)previous.Cadence, previous.RunningSpeedBonus));
                    continue;
                }

                admitted?.Add(new TroopMarchPaceMember((ushort)unitId, unit->r_GlobalId, 0, 0, 0));
                bool isFirstActiveUnit = activeUnitCount == 0;
                activeUnitCount++;
                eChimps unitType = unit->r_UnitChimp;
                if (!unitTypeMovementInfoByType.TryGetValue(
                        unitType,
                        out UnitTypeMovementInfo movementInfo))
                {
                    bool supportsSynchronizedCadence =
                        cadencePatch.TryGetSynchronizedCadenceBonus(
                            unitType,
                            improvedSpearmen,
                            out ushort nativeRunningSpeedBonus);
                    movementInfo = new UnitTypeMovementInfo(
                        supportsSynchronizedCadence,
                        nativeRunningSpeedBonus);
                    unitTypeMovementInfoByType.Add(
                        unitType,
                        movementInfo);
                }

                ushort maximumSpeed = APIShared.Pathfinding.UnitPathTraits.GetEffectiveMovementDelay(unitId, unit->r_GlobalId, unit->r_CurrentSpeed);
                hasVariantDelay |= maximumSpeed != unit->r_CurrentSpeed;
                if (isFirstActiveUnit) firstMaximumSpeed = maximumSpeed;
                else if (maximumSpeed != firstMaximumSpeed) mixedEffectiveSpeed = true;
                if (isFirstActiveUnit ||
                    maximumSpeed > slowestMaximumSpeed)
                {
                    slowestMaximumSpeed = maximumSpeed;
                    sharedRunningSpeedBonus =
                        movementInfo.NativeRunningSpeedBonus;
                }
                else if (maximumSpeed == slowestMaximumSpeed &&
                         movementInfo.NativeRunningSpeedBonus <
                             sharedRunningSpeedBonus)
                {
                    sharedRunningSpeedBonus =
                        movementInfo.NativeRunningSpeedBonus;
                }

                if (!movementInfo.SupportsSynchronizedCadence)
                    supportsSharedCadence = false;
            }

            bool useNativeCadence = unitTypeMovementInfoByType.Count == 1 && !(hasVariantDelay && mixedEffectiveSpeed);
            if (participation == null && (activeUnitCount == 0 || useNativeCadence))
                return false;

            ushort* movementSpeed = (ushort*)((byte*)tribe + TribeMovementSpeedOffset);
            var cadence = useNativeCadence ? SynchronizedMovementCadence.Native :
                supportsSharedCadence && sharedRunningSpeedBonus > 0
                    ? SynchronizedMovementCadence.Running : SynchronizedMovementCadence.Walking;
            ushort bonus = !useNativeCadence && supportsSharedCadence ? sharedRunningSpeedBonus : (ushort)0;
            if (participation == null && hasVariantDelay && mixedEffectiveSpeed && cadencePatch.HasFlatMarchPace)
            {
                // Vanilla can use a separate minimum delay for a group of one carrier type.
                // Keep the accepted effective pace with each exact member when variants mix their delays.
                retained = new List<TroopMarchPaceMember>(activeUnitCount);
                foreach (int unitId in unitIds)
                {
                    if (unitId <= 0 || unitId > unitArrayLength) continue;
                    GameUnit* unit = unitArray + unitId - 1;
                    if (unit->r_TribeId == tribeId && APIShared.UnitAccess.IsReallyAlive(unit))
                        retained.Add(new TroopMarchPaceMember((ushort)unitId, unit->r_GlobalId,
                            slowestMaximumSpeed, (byte)cadence, bonus));
                }
            }
            if (admitted != null && !freeUnitSpeeds && admitted.Count != 0)
            {
                // A group can keep several earlier orders with identical speeds. Give this
                // order the first unused key, bounded by the number of live unit slots.
                ushort group = 1;
                if (retained.Count != 0)
                {
                    var used = new HashSet<ushort>();
                    foreach (var member in retained) used.Add(member.OrderGroup);
                    while (used.Contains(group)) group++;
                }
                foreach (var member in admitted)
                    retained.Add(new TroopMarchPaceMember(member.UnitId, member.GlobalId, slowestMaximumSpeed, (byte)cadence, bonus, group));
            }
            if (retained?.Count == 0) return false;
            retained?.Sort((left, right) => left.UnitId.CompareTo(right.UnitId));

            var synchronization = new TribeSynchronization(tribe->r_GlobalId, tribe->r_PlayerIdOwner,
                retained == null ? cadence : SynchronizedMovementCadence.Native,
                retained == null ? bonus : (ushort)0, *movementSpeed,
                retained == null ? slowestMaximumSpeed : *movementSpeed, retained?.ToArray());

            // The native tribe delay belongs to the whole tribe. A partial Move only owns its receipts.
            if (retained == null) *movementSpeed = slowestMaximumSpeed;
            synchronizationByTribeId[tribeId] = synchronization;
            PublishSynchronization(tribeId, synchronization);

            return true;
        }

        private void PublishSynchronization(int tribeId, TribeSynchronization synchronization)
        {
            cadencePatch.SetSynchronization(tribeId, synchronization.Cadence, synchronization.RunningSpeedBonus);
            if (synchronization.Members != null && cadencePatch.HasFlatMarchPace)
                foreach (var member in synchronization.Members)
                    if (MatchesLivePaceMember(tribeId, member))
                        cadencePatch.SetUnitPace(synchronization.TribeGlobalId, member);
        }

        private TroopMarchPaceMember[] CaptureLivePaceMembers(int tribeId, TroopMarchPaceMember[] members)
        {
            if (members == null) return null;
            var live = Array.FindAll(members, member => MatchesLivePaceMember(tribeId, member));
            return live.Length == 0 ? null : live;
        }

        private bool MatchesLivePaceMember(int tribeId, TroopMarchPaceMember member)
        {
            if (member.UnitId == 0 || member.UnitId > unitArrayLength) return false;
            GameUnit* unit = unitArray + member.UnitId - 1;
            return unit->r_GlobalId == member.GlobalId && unit->r_TribeId == tribeId &&
                APIShared.UnitAccess.IsReallyAlive(unit);
        }

        private bool TryGetCadence(
            int tribeId,
            out SynchronizedMovementCadence cadence,
            out ushort runningSpeedBonus)
        {
            if (IsFeatureEnabled &&
                synchronizationByTribeId.TryGetValue(
                    tribeId,
                    out TribeSynchronization synchronization))
            {
                cadence = synchronization.Cadence;
                runningSpeedBonus =
                    synchronization.RunningSpeedBonus;
                return true;
            }

            cadence = default;
            runningSpeedBonus = 0;
            return false;
        }

        private void RemoveSynchronization(
            int tribeId,
            bool restoreSpeed)
        {
            if (tribeId <= 0 ||
                !synchronizationByTribeId.TryGetValue(
                    tribeId,
                    out TribeSynchronization synchronization))
            {
                return;
            }

            synchronizationByTribeId.Remove(tribeId);
            cadencePatch?.ClearSynchronization(tribeId);
            if (synchronization.Members != null)
                foreach (var member in synchronization.Members)
                    cadencePatch?.ClearUnitPace(member.UnitId, synchronization.TribeGlobalId);
            if (!restoreSpeed ||
                !MatchesLiveTribe(tribeId, synchronization, out GameTribe* tribe))
            {
                return;
            }

            ushort* movementSpeed =
                (ushort*)((byte*)tribe + TribeMovementSpeedOffset);
            if (*movementSpeed == synchronization.AppliedMovementSpeed)
                *movementSpeed = synchronization.PreviousMovementSpeed;
        }

        private void ClearSynchronization()
        {
            cadencePatch?.ClearAllSynchronization();
            synchronizationByTribeId.Clear();
            deleting.Clear();
            pendingTribeSourcesByTargetId.Clear();
            unitIds.Clear();
            unitTypeMovementInfoByType.Clear();
        }

        private sealed class PendingTribeSource
        {
            public PendingTribeSource(
                int sourceTribeId,
                uint sourceTribeGlobalId,
                uint targetTribeGlobalId,
                Dictionary<int, uint> memberGlobalIds)
            {
                SourceTribeId = sourceTribeId;
                SourceTribeGlobalId = sourceTribeGlobalId;
                TargetTribeGlobalId = targetTribeGlobalId;
                MemberGlobalIds = memberGlobalIds;
            }

            public int SourceTribeId { get; }
            public uint SourceTribeGlobalId { get; }
            public uint TargetTribeGlobalId { get; }
            public Dictionary<int, uint> MemberGlobalIds { get; }
        }

        private static bool TryGetTribe(
            int tribeId,
            out GameTribe* tribe)
        {
            tribe = null;
            return tribeId > 0 &&
                   GameTribeManagerAPI.Instance.TryGetTribeById(
                       tribeId,
                       out tribe) &&
                   tribe != null;
        }

        private readonly struct UnitTypeMovementInfo
        {
            public UnitTypeMovementInfo(
                bool supportsSynchronizedCadence,
                ushort nativeRunningSpeedBonus)
            {
                SupportsSynchronizedCadence =
                    supportsSynchronizedCadence;
                NativeRunningSpeedBonus =
                    nativeRunningSpeedBonus;
            }

            public bool SupportsSynchronizedCadence { get; }
            public ushort NativeRunningSpeedBonus { get; }
        }

        private readonly struct TribeSynchronization
        {
            public TribeSynchronization(
                uint tribeGlobalId,
                ushort owner,
                SynchronizedMovementCadence cadence,
                ushort runningSpeedBonus,
                ushort previousMovementSpeed,
                ushort appliedMovementSpeed,
                TroopMarchPaceMember[] members)
            {
                TribeGlobalId = tribeGlobalId;
                Owner = owner;
                Cadence = cadence;
                RunningSpeedBonus = runningSpeedBonus;
                PreviousMovementSpeed = previousMovementSpeed;
                AppliedMovementSpeed = appliedMovementSpeed;
                Members = members;
            }

            public uint TribeGlobalId { get; }
            public ushort Owner { get; }
            public SynchronizedMovementCadence Cadence { get; }
            public ushort RunningSpeedBonus { get; }
            public ushort PreviousMovementSpeed { get; }
            public ushort AppliedMovementSpeed { get; }
            public TroopMarchPaceMember[] Members { get; }
        }
    }
}
