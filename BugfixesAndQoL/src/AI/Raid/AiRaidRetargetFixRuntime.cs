using APIShared.Multiplayer;
using APIShared.Units.AiMilitary;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace BugfixesAndQoL
{
    internal sealed unsafe class AiRaidRetargetFixRuntime
    {
        private bool simulationTickRegistered, repairRegistered, repairInProgress;
        private static AiRaidRetargetFixRuntime participant;
        private static volatile bool multiplayerAgreed;
        private const int MaxPlayers = 8;
        private const int RaidGroupCount = 6;
        private const int RetargetCounterOffset = 0x2B78;
        private const int RemainingCounterOffset = 0x390C;
        private const int TargetBuildingIdOffset = 0x622;
        private const int TargetGlobalIdOffset = 0x626;
        private const int NativeRaidCandidateCapacity = 100;
        private const int NativePlayerResourceStride = 0x583C;
        private const int NativeResourcePointerBias = 0x5C;
        private const int NativeRaidCandidateListRva = 0x379E38C;
        private const int NativeRaidCandidateCountRva = 0x379E454;
        private const int NativeRaidTargetPlayerRva = 0x379D9A4;
        private const int RaidCandidateListOffset = 0x3560 + NativeResourcePointerBias;
        private const int RaidCandidateCountOffset = 0x3628 + NativeResourcePointerBias;
        private const int NativePrioritySelectorRva = 0x856A6D2;
        private const int NativePriorityTable0Rva = 0x2C7F80;
        private const int NativePriorityTable1Rva = 0x2C7EC0;
        private const int NativePriorityTable2Rva = 0x2C7E00;
        private const int NativePriorityCount = 47;
        private const int MaximumRetryCommandsPerTick = 4;
        private const int RejectedTargetDurationTicks = 300;
        private const int RejectionCleanupIntervalTicks = 200;

        private readonly ManualLogSource log;
        private readonly RaidActivationState activation = new RaidActivationState();
        private readonly object attackCaptureLock = new object();
        private readonly Dictionary<RaidGroupKey, RaidRetry> pendingRaidRetries = new Dictionary<RaidGroupKey, RaidRetry>();
        private readonly Dictionary<RaidGroupKey, Dictionary<ulong, int>> rejectedRaidTargets = new Dictionary<RaidGroupKey, Dictionary<ulong, int>>();
        private readonly HashSet<string> warningReasons = new HashSet<string>();
        private IDisposable sessionSubscription;
        private long sessionId, observationEpoch;
        private int? nextRejectionCleanupTick;
        private bool initialized, sessionStarted, firstTickLogged, searchConfirmed, firstRetryLogged, issuingFallback;
        private volatile bool active;
        private int lastTick = -1, fallbackBuildingId;
        private RaidGroupKey fallbackGroup;
        private uint fallbackBuildingGlobalId;
        private MeleeAttackPointResult fallbackResult;
        private int fallbackObservationCount;
        private string fallbackDetails;
        private int attackCommandCount, validCount, negativeCount, unknownCount, retryCount, selectedCount, abortedCount, suppressedMessageCount;

        internal AiRaidRetargetFixRuntime(ManualLogSource log)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            ValidateLayout();
        }

        internal static void RegisterAgreement() =>
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, "ai-raid-retarget-v2", false,
                () => Volatile.Read(ref participant)?.ReadyForMultiplayer == true, enabled => multiplayerAgreed = enabled);

        private bool ReadyForMultiplayer => repairRegistered && MultiplayerResyncEvents.CheckIntegrity();

        internal void Initialize(bool enabled)
        {
            lock (attackCaptureLock) activation.Requested = enabled;
            IDisposable pendingSession = null;
            try
            {
                pendingSession = Shared.GameplaySessionLifecycle.SubscribeStarted(log, OnSessionStarted, OnSessionEnded);
                if (!simulationTickRegistered)
                {
                    if (!APIShared.Simulation.SimulationTickEvents.TryRegister(BugfixesAndQoLPlugin.PluginGuid, "ai-raid-retarget", OnTick, out string tickReason, 500))
                        throw new InvalidOperationException("Native simulation ticks unavailable: " + tickReason);
                    simulationTickRegistered = true;
                }
                if (!MeleeAttackPointEvents.TryRegister(BugfixesAndQoLPlugin.PluginGuid, "ai-raid-retarget",
                    WantsAttackPointObservation, OnAttackPointObserved, out string searchReason))
                    throw new InvalidOperationException("Shared melee attack observation unavailable: " + searchReason);
                repairRegistered = MultiplayerResync.TryRegisterRebuild(BugfixesAndQoLPlugin.PluginGuid, "ai-raid-retarget-v2",
                    SuspendForRepair, ResumeAfterRepair, out string repairReason);
                if (!repairRegistered) Warn("AI_RAID_MP_INACTIVE: " + repairReason);
                CompleteInitialization(pendingSession);
                Volatile.Write(ref participant, this);
            }
            catch (Exception ex)
            {
                FailInitialization();
                pendingSession?.Dispose();
                Warn("AI_RAID_INACTIVE: event initialization failed; Vanilla preserved: " + ex);
            }
            Info($"AI_RAID_READY: available={activation.Available && initialized}, requested={enabled}, publisher=APIShared.SimulationTickEvents,roles=6,tribeTarget=0x622/0x626,candidates=resource+0x35BC/0x3684,bias=-0x5C.");
        }

        private void CompleteInitialization(IDisposable pendingSession)
        {
            lock (attackCaptureLock)
            {
                sessionSubscription = pendingSession;
                activation.Available = true;
                initialized = true;
                // A cached APIShared start may already have supplied the session.
                active = activation.Active && !repairInProgress;
            }
        }

        private void FailInitialization()
        {
            lock (attackCaptureLock)
            {
                initialized = false;
                activation.Available = false;
                active = false;
                ClearObservations();
            }
        }

        internal void SetEnabled(bool enabled)
        {
            lock (attackCaptureLock)
            {
                bool wasActive = active;
                activation.Requested = enabled;
                active = initialized && activation.Active && !repairInProgress;
                if (wasActive != active) ClearObservations();
            }
        }

        internal void OnSessionStarted(Shared.GameplaySessionStartedContext session)
        {
            lock (attackCaptureLock)
            {
                ClearObservations();
                sessionId = session.SessionId;
                sessionStarted = true;
                // IsReplay is cached lifecycle delivery, not a game replay; it must not disable this persistent feature.
                activation.SessionAllowed = !session.IsEditor && (!session.Mode.IsRealMultiplayer || multiplayerAgreed);
                active = initialized && activation.Active && !repairInProgress;
                warningReasons.Clear();
                firstRetryLogged = false;
                attackCommandCount = validCount = negativeCount = unknownCount = retryCount = selectedCount = abortedCount = suppressedMessageCount = 0;
            }
        }

        private void SuspendForRepair()
        {
            lock (attackCaptureLock)
            {
                repairInProgress = true;
                active = false;
                ClearObservations();
            }
        }

        private void ResumeAfterRepair()
        {
            lock (attackCaptureLock)
            {
                repairInProgress = false;
                active = initialized && activation.Active;
            }
        }

        internal void OnSessionEnded()
        {
            lock (attackCaptureLock)
            {
                if (sessionStarted) LogSummary("end");
                sessionStarted = false;
                repairInProgress = false;
                activation.SessionAllowed = false;
                active = false;
                ClearObservations();
            }
        }

        internal void OnTick(int tick)
        {
            if (!active) return;
            lock (attackCaptureLock)
            {
                if (!active) return;
                try
                {
                    if (!firstTickLogged)
                    {
                        firstTickLogged = true;
                        Info($"AI_RAID_RUNTIME_CONFIRMED: session={sessionId}, tick={tick}, publisher=APIShared.SimulationTickEvents,roles=6,tribeTarget=0x622/0x626,candidates=resource+0x35BC/0x3684,bias=-0x5C.");
                    }
                    lastTick = tick;
                    PruneExpiredRejectedTargets();
                    PruneReplacedRaidGroups();
                    ProcessRaidRetries();
                }
                catch (Exception ex)
                {
                    LogRepeated("tickError:" + ex.GetType().Name, "AI_RAID_TICK_ERROR: " + ex, true);
                }
            }
        }
        internal bool WantsAttackPointObservation(int tribeId) =>
            active && TryIdentifyRaidGroup(tribeId, out _, out _, out _);

        internal void OnAttackPointObserved(MeleeAttackPointObservation observation)
        {
            if (!active) return;
            lock (attackCaptureLock)
            {
                if (!active || observation.SessionId != sessionId) return;
                if (!TryIdentifyRaidGroup(observation.TribeId, out int raidPlayer, out int raidGroup,
                        out uint raidGlobalId) || raidGlobalId != observation.TribeGlobalId)
                    return;

                MeleeAttackPointResult result = observation.Result;
                var key = new RaidGroupKey(raidPlayer, raidGroup, observation.TribeId, raidGlobalId);
                if (issuingFallback)
                {
                    CaptureFallbackOutcome(key, observation);
                    return;
                }

                if (result != MeleeAttackPointResult.Unknown && !searchConfirmed)
                {
                    searchConfirmed = true;
                    Info($"AI_RAID_SEARCH_CONFIRMED: session={sessionId},tick={lastTick}," +
                        $"sequence={observation.InvocationId},tribe={observation.TribeId}/{observation.TribeGlobalId}," +
                        $"target={observation.BuildingId}/{observation.BuildingGlobalId};observer=APIShared.");
                }

                attackCommandCount++;
                if (result == MeleeAttackPointResult.AttackPoint) validCount++;
                else if (result == MeleeAttackPointResult.NoAttackPoint) negativeCount++;
                else unknownCount++;
                if (observation.Command != TribeAICommand.AttackBuilding) return;
                if (result == MeleeAttackPointResult.Unknown)
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled && ShouldLogRepeated("uncertain:sharedObservation"))
                        Info($"AI_RAID_UNCERTAIN: session={sessionId}, tick={lastTick}, " +
                            $"tribe={observation.TribeId}/{raidGlobalId}, target={observation.BuildingId}/{observation.BuildingGlobalId}; vanillaPreserved=true.");
                    return;
                }
                if (result != MeleeAttackPointResult.NoAttackPoint) return;

                if (TryIsMeleeRaidGroup(observation.TribeId, raidGlobalId, out string reason))
                {
                    if (APIShared.BuildingAccess.TryGetById(GameBuildingManagerAPI.Instance, observation.BuildingId, out GameBuilding* failedBuilding, out _) &&
                        failedBuilding != null && failedBuilding->r_AliveState == AliveState.IsAlive &&
                        failedBuilding->r_GlobalId == observation.BuildingGlobalId &&
                        TryGetPriorityTable(out int priorityTableRva, out _))
                    {
                        RememberRejectedTarget(key, observation.BuildingId, observation.BuildingGlobalId);
                        if (pendingRaidRetries.TryGetValue(key, out RaidRetry prior))
                            LogRetry(prior, "superseded", 0, 0);
                        pendingRaidRetries[key] = new RaidRetry(raidPlayer, raidGroup, observation.TribeId,
                            raidGlobalId, failedBuilding->r_PlayerIdOwner, observation.BuildingId,
                            observation.BuildingGlobalId, priorityTableRva, lastTick);
                        return;
                    }
                    reason = "priorityOrBuildingUnavailable";
                }
                if (!ShouldLogRepeated("composition:" + reason)) return;
                string message = $"AI_RAID_SKIPPED: session={sessionId}, tick={lastTick}, player={raidPlayer}, role={raidGroup}, " +
                    $"tribe={observation.TribeId}/{raidGlobalId}, target={observation.BuildingId}/{observation.BuildingGlobalId}, " +
                    $"reason={reason}; action=preserve-vanilla; correctionApplied=false.";
                if (reason.StartsWith("knownExcludedUnit:", StringComparison.Ordinal) ||
                    reason.StartsWith("buildingCapableSiegeUnit:", StringComparison.Ordinal) || reason == "noMeleeAttackers")
                    SupportInfo(message);
                else Warn(message);
            }
        }

        private void CaptureFallbackOutcome(RaidGroupKey key, MeleeAttackPointObservation observation)
        {
            if (observation.Command != TribeAICommand.AttackBuilding || !fallbackGroup.Equals(key) ||
                observation.BuildingId != fallbackBuildingId || observation.BuildingGlobalId != fallbackBuildingGlobalId)
                return;

            fallbackObservationCount++;
            fallbackResult = fallbackObservationCount == 1 ? observation.Result : MeleeAttackPointResult.Unknown;
            fallbackDetails = fallbackObservationCount == 1
                ? $"invocation={observation.InvocationId},result={observation.Result}"
                : "multipleObservedInvocations";
        }

        private void PruneExpiredRejectedTargets()
        {
            if (nextRejectionCleanupTick.HasValue && unchecked(lastTick - nextRejectionCleanupTick.Value) < 0) return;
            nextRejectionCleanupTick = unchecked(lastTick + RejectionCleanupIntervalTicks);
            foreach (RaidGroupKey key in new List<RaidGroupKey>(rejectedRaidTargets.Keys))
            {
                Dictionary<ulong, int> rejected = rejectedRaidTargets[key];
                var expired = new List<ulong>();
                foreach (KeyValuePair<ulong, int> target in rejected)
                    if (unchecked(lastTick - target.Value) >= 0) expired.Add(target.Key);
                foreach (ulong identity in expired) rejected.Remove(identity);
                if (rejected.Count == 0) rejectedRaidTargets.Remove(key);
            }
        }

        private void PruneReplacedRaidGroups()
        {
            var keys = new HashSet<RaidGroupKey>(rejectedRaidTargets.Keys);
            keys.UnionWith(pendingRaidRetries.Keys);
            foreach (RaidGroupKey key in keys)
            {
                if (IsCurrentRaidGroup(key)) continue;
                rejectedRaidTargets.Remove(key);
                if (pendingRaidRetries.TryGetValue(key, out RaidRetry replaced))
                {
                    LogRetry(replaced, "groupReplaced", 0, 0);
                    pendingRaidRetries.Remove(key);
                }
            }
        }

        internal static bool TryIsMeleeRaidGroup(int tribeId, uint tribeGlobalId,
            out string reason)
        {
            reason = "tribeUnavailable";
            var tribes = GameTribeManagerAPI.Instance;
            if (!tribes.TryGetTribeById(tribeId, out GameTribe* tribe) || tribe == null ||
                tribe->r_GlobalId != tribeGlobalId) return false;
            var unitIds = new List<int>();
            if (!tribes.GetUnits(tribeId, unitIds))
            {
                reason = "unitListUnavailable";
                return false;
            }
            int meleeCount = 0;
            var units = GameUnitManagerAPI.Instance;
            foreach (int unitId in unitIds)
            {
                if (!units.IsValidId(unitId) || !APIShared.UnitAccess.TryGetById(units, unitId, out GameUnit* unit, out _) ||
                    unit == null || !APIShared.UnitAccess.IsReallyAlive(unit) ||
                    unit->r_TribeId != tribeId) continue;
                switch (unit->r_UnitChimp)
                {
                    case eChimps.CHIMP_TYPE_SPEARMAN:
                    case eChimps.CHIMP_TYPE_TUNNELER:
                    case eChimps.CHIMP_TYPE_PIKEMAN:
                    case eChimps.CHIMP_TYPE_MACEMAN:
                    case eChimps.CHIMP_TYPE_SWORDSMAN:
                    case eChimps.CHIMP_TYPE_KNIGHT:
                    case eChimps.CHIMP_TYPE_MONK:
                    case eChimps.CHIMP_TYPE_LORD:
                    case eChimps.CHIMP_TYPE_ARAB_SLAVE:
                    case eChimps.CHIMP_TYPE_ARAB_ASSASIN:
                    case eChimps.CHIMP_TYPE_ARAB_SWORDSMAN:
                    case eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER:
                    case eChimps.CHIMP_TYPE_BEDOUIN_EUNUCH:
                    case eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL:
                    case eChimps.CHIMP_TYPE_BEDOUIN_SAPPER:
                    case eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER:
                        meleeCount++;
                        break;
                    case eChimps.CHIMP_TYPE_ARCHER:
                    case eChimps.CHIMP_TYPE_XBOWMAN:
                    case eChimps.CHIMP_TYPE_ARAB_BOW:
                    case eChimps.CHIMP_TYPE_ARAB_SLINGER:
                    case eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER:
                        // Command 9 does not count these toward its melee approach search.
                        break;
                    case eChimps.CHIMP_TYPE_CATAPULT:
                    case eChimps.CHIMP_TYPE_TREBUCHET:
                    case eChimps.CHIMP_TYPE_MANGONEL:
                    case eChimps.CHIMP_TYPE_BALLISTA:
                    case eChimps.CHIMP_TYPE_ARAB_BALLISTA:
                    case eChimps.CHIMP_TYPE_BATTERING_RAM:
                        reason = $"buildingCapableSiegeUnit:{unit->r_UnitChimp}";
                        return false;
                    case eChimps.CHIMP_TYPE_PEASANT:
                    case eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER:
                        reason = $"knownExcludedUnit:{unit->r_UnitChimp}";
                        return false; // Same conservative exclusion; this is not an unknown enum/layout.
                    default:
                        reason = $"unknownOrSpecialUnit:{unit->r_UnitChimp}";
                        return false;
                }
            }
            reason = meleeCount != 0 ? "eligibleMelee" : "noMeleeAttackers";
            return meleeCount != 0;
        }

        private static ulong BuildingIdentity(int buildingId, uint globalId) =>
            ((ulong)globalId << 32) | (uint)buildingId;

        private void RememberRejectedTarget(RaidGroupKey groupKey, int buildingId, uint globalId)
        {
            if (!rejectedRaidTargets.TryGetValue(groupKey, out Dictionary<ulong, int> rejected))
            {
                rejected = new Dictionary<ulong, int>();
                rejectedRaidTargets.Add(groupKey, rejected);
            }
            rejected[BuildingIdentity(buildingId, globalId)] =
                unchecked(lastTick + RejectedTargetDurationTicks);
        }

        private bool IsRejectedTarget(RaidGroupKey groupKey, int buildingId, uint globalId) =>
            rejectedRaidTargets.TryGetValue(groupKey, out Dictionary<ulong, int> rejected) &&
            rejected.TryGetValue(BuildingIdentity(buildingId, globalId), out int until) &&
            unchecked(lastTick - until) < 0;

        private static bool IsCurrentRaidGroup(RaidGroupKey key)
        {
            if (key.PlayerId < 1 || key.PlayerId > MaxPlayers ||
                key.Group < 0 || key.Group >= RaidGroupCount ||
                !GamePlayerManagerAPI.Instance.IsAIPlayer(key.PlayerId)) return false;
            AITribeStorageRole16 role = (AITribeStorageRole16)
                ((int)AITribeStorageRole16.HarassmentCombat0 + key.Group);
            return GameTribeManagerAPI.Instance.TryGetAITribeStorageRole(key.PlayerId, role,
                out ushort tribeId, out uint globalId) &&
                tribeId == key.TribeId && globalId == key.TribeGlobalId &&
                GameTribeManagerAPI.Instance.TryResolveAITribeStorageRole(key.PlayerId, role,
                    out GameTribe* tribe) && tribe != null &&
                tribe->r_GlobalId == key.TribeGlobalId;
        }

        private void ProcessRaidRetries()
        {
            if (pendingRaidRetries.Count == 0) return;
            var queued = new List<RaidRetry>(pendingRaidRetries.Values);
            pendingRaidRetries.Clear();
            long retryEpoch = observationEpoch;
            foreach (RaidRetry retry in queued)
            {
                if (!TryIdentifyRaidGroup(retry.TribeId, out int player, out int group,
                        out uint currentGlobalId) || player != retry.PlayerId ||
                    group != retry.Group || currentGlobalId != retry.TribeGlobalId ||
                    !GameTribeManagerAPI.Instance.TryGetTribeById(retry.TribeId,
                        out GameTribe* tribe) || tribe == null ||
                    tribe->r_AliveState != AliveState.IsAlive ||
                    !TryIsMeleeRaidGroup(retry.TribeId, retry.TribeGlobalId, out _))
                {
                    LogRetry(retry, "groupUnavailableOrIneligible", 0, 0);
                    continue;
                }

                byte* tribeBytes = (byte*)tribe;
                int currentId = *(ushort*)(tribeBytes + TargetBuildingIdOffset);
                uint currentGlobal = *(uint*)(tribeBytes + TargetGlobalIdOffset);
                if (currentId != retry.LastFailedId || currentGlobal != retry.LastFailedGlobalId)
                {
                    LogRetry(retry, $"targetChanged:{currentId}/{currentGlobal}", 0, 0);
                    continue;
                }

                if (retry.Candidates == null && !TryReadOrderedRaidCandidates(retry,
                        out retry.Candidates, out string reason))
                {
                    LogRetry(retry, $"candidateListUncertain:{reason};vanillaPreserved", 0, 0);
                    continue;
                }

                int issued = 0;
                bool finished = false;
                while (retry.NextCandidate < retry.Candidates.Count &&
                    issued < MaximumRetryCommandsPerTick)
                {
                    BuildingTarget candidate = retry.Candidates[retry.NextCandidate++];
                    if (IsRejectedTarget(retry.Key, candidate.Id, candidate.GlobalId) ||
                        !IsLiveBuildingIdentity(candidate.Id, candidate.GlobalId,
                            retry.TargetPlayerId)) continue;
                    fallbackResult = MeleeAttackPointResult.Unknown;
                    fallbackObservationCount = 0;
                    fallbackDetails = "noObservedInvocation";
                    issuingFallback = true;
                    fallbackGroup = retry.Key;
                    fallbackBuildingId = candidate.Id;
                    fallbackBuildingGlobalId = candidate.GlobalId;
                    bool commandIssued;
                    try
                    {
                        commandIssued = GameTribeManagerAPI.Instance.AttackBuildingEx(
                            retry.TribeId, candidate.Id, unchecked((int)candidate.GlobalId));
                    }
                    finally
                    {
                        issuingFallback = false;
                        fallbackGroup = default;
                        fallbackBuildingId = 0;
                        fallbackBuildingGlobalId = 0;
                    }
                    if (retryEpoch != observationEpoch) return;
                    if (!IsCurrentRaidGroup(retry.Key) || tribe->r_AliveState != AliveState.IsAlive)
                    {
                        LogRetry(retry, "groupChangedDuringFallback", 0, 0);
                        finished = true;
                        break;
                    }
                    bool storedCandidate = *(ushort*)(tribeBytes + TargetBuildingIdOffset) == candidate.Id &&
                        *(uint*)(tribeBytes + TargetGlobalIdOffset) == candidate.GlobalId;
                    if (!commandIssued)
                    {
                        fallbackResult = MeleeAttackPointResult.Unknown;
                        fallbackDetails += ",commandNotIssued=true";
                    }
                    if (!storedCandidate)
                    {
                        fallbackResult = MeleeAttackPointResult.Unknown;
                        fallbackDetails += ",storedTargetMismatch=true";
                    }
                    issued++;
                    string code = fallbackResult == MeleeAttackPointResult.AttackPoint ? "A" :
                        fallbackResult == MeleeAttackPointResult.NoAttackPoint ? "N" : "U";
                    retry.Attempts.Add($"{candidate.Id}/{candidate.GlobalId}/{candidate.Type}:{code}" +
                        (commandIssued ? "" : "!i") + (storedCandidate ? "" : "!s") +
                        $"{{{fallbackDetails}}}");
                    if (!commandIssued || fallbackResult == MeleeAttackPointResult.Unknown)
                    {
                        LogRetry(retry, "uncertain;vanillaPreserved", 0, 0,
                            *(ushort*)(tribeBytes + TargetBuildingIdOffset),
                            *(uint*)(tribeBytes + TargetGlobalIdOffset));
                        finished = true; // Preserve the command outcome when the scratch result is uncertain.
                        break;
                    }
                    if (fallbackResult == MeleeAttackPointResult.AttackPoint)
                    {
                        LogRetry(retry, "selected", candidate.Id, candidate.GlobalId);
                        finished = true;
                        break;
                    }
                    RememberRejectedTarget(retry.Key, candidate.Id, candidate.GlobalId);
                    retry.LastFailedId = candidate.Id;
                    retry.LastFailedGlobalId = candidate.GlobalId;
                }
                if (finished) continue;
                if (retry.NextCandidate < retry.Candidates.Count)
                {
                    pendingRaidRetries[retry.Key] = retry;
                    continue;
                }
                if (*(ushort*)(tribeBytes + TargetBuildingIdOffset) == retry.LastFailedId &&
                    *(uint*)(tribeBytes + TargetGlobalIdOffset) == retry.LastFailedGlobalId)
                {
                    *(ushort*)(tribeBytes + TargetBuildingIdOffset) = 0;
                    *(uint*)(tribeBytes + TargetGlobalIdOffset) = 0;
                    LogRetry(retry, "noTarget;storedTargetCleared", 0, 0);
                }
                else LogRetry(retry, "noTarget;storedTargetChanged", 0, 0);
            }
        }

        private static bool IsLiveBuildingIdentity(int id, uint globalId, int owner)
        {
            var buildings = GameBuildingManagerAPI.Instance;
            return APIShared.BuildingAccess.TryGetById(buildings, id, out GameBuilding* building, out _) &&
                building != null && building->r_AliveState == AliveState.IsAlive &&
                building->r_GlobalId == globalId && building->r_PlayerIdOwner == owner;
        }

        private bool TryReadOrderedRaidCandidates(RaidRetry retry,
            out List<BuildingTarget> result, out string reason)
        {
            result = null;
            reason = "unavailable";
            if (retry.TargetPlayerId < 1 || retry.TargetPlayerId > MaxPlayers ||
                retry.PlayerId < 1 || retry.PlayerId > MaxPlayers ||
                !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(
                    retry.TargetPlayerId, out GamePlayerResources* resources) || resources == null)
                return false;
            if (!TryGetPriorityTable(out _, out byte* library))
            {
                reason = "nativeModuleUnavailable";
                return false;
            }
            byte* nativeIds = library + NativeRaidCandidateListRva +
                retry.TargetPlayerId * NativePlayerResourceStride;
            byte* nativeCount = library + NativeRaidCandidateCountRva +
                retry.TargetPlayerId * NativePlayerResourceStride;
            if ((byte*)resources + RaidCandidateListOffset != nativeIds ||
                (byte*)resources + RaidCandidateCountOffset != nativeCount)
            {
                reason = "extenderNativeCandidateAddressMismatch";
                return false;
            }
            int nativeTargetPlayer = *(int*)(library + NativeRaidTargetPlayerRva +
                retry.PlayerId * NativePlayerResourceStride);
            if (nativeTargetPlayer != retry.TargetPlayerId)
            {
                reason = $"nativeTargetPlayerMismatch:{nativeTargetPlayer}/{retry.TargetPlayerId}";
                return false;
            }
            int count = *(int*)nativeCount;
            if (count < 1 || count > NativeRaidCandidateCapacity)
            {
                reason = $"candidateCountContradictsLiveSelection:{count}";
                return false;
            }
            if (!IsLiveBuildingIdentity(retry.LastFailedId, retry.LastFailedGlobalId,
                    retry.TargetPlayerId))
            {
                reason = "selectedBuildingIdentityChanged";
                return false;
            }
            ushort* ids = (ushort*)nativeIds;
            bool selectedIdInList = false;
            for (int index = 0; index < count; index++)
                if (ids[index] == retry.LastFailedId) selectedIdInList = true;
            if (!selectedIdInList)
            {
                reason = $"selectedBuildingMissingFromCandidateList:{retry.LastFailedId}/{count}";
                return false;
            }
            int tableRva = retry.PriorityTableRva;
            int* priorities = (int*)(library + tableRva);
            result = new List<BuildingTarget>(count);
            var seen = new HashSet<ulong>();
            for (int rank = 0; rank < NativePriorityCount; rank++)
            {
                // 0x2C620 replaces its selection on equal rank, so the last
                // candidate in the native list wins each priority tie.
                for (int index = count - 1; index >= 0; index--)
                {
                    int id = ids[index];
                    var buildings = GameBuildingManagerAPI.Instance;
                    if (id <= 0 || !APIShared.BuildingAccess.TryGetById(buildings, id, out GameBuilding* building, out _) ||
                        building == null || building->r_AliveState != AliveState.IsAlive ||
                        building->r_PlayerIdOwner != retry.TargetPlayerId ||
                        (int)building->r_BuildingType != priorities[rank]) continue;
                    ulong identity = BuildingIdentity(id, building->r_GlobalId);
                    if (seen.Add(identity))
                        result.Add(new BuildingTarget(id, building->r_GlobalId,
                            (int)building->r_BuildingType));
                }
            }
            if (!seen.Contains(BuildingIdentity(retry.LastFailedId, retry.LastFailedGlobalId)))
            {
                result = null;
                reason = "selectedBuildingMissingFromPriorityOrder";
                return false;
            }
            var profiles = raidProfiles;
            if (profiles != RaidFocusProfiles.Empty &&
                GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(retry.PlayerId, out GamePlayerResources* raider) && raider != null)
                Prioritize(result, profiles.ForLord(raider->r_AILordMinusOne));
            reason = $"count={count},priorityTableRva=0x{tableRva:X}";
            return true;
        }

        private static bool TryGetPriorityTable(out int tableRva, out byte* library)
        {
            tableRva = 0;
            IntPtr module = GetModuleHandle("CrusaderDE.dll");
            library = (byte*)module.ToPointer();
            if (library == null) return false;
            int selector = (*(ushort*)(library + NativePrioritySelectorRva)) & 7;
            tableRva = selector < 2 ? NativePriorityTable0Rva :
                selector < 4 ? NativePriorityTable1Rva : NativePriorityTable2Rva;
            return true;
        }

        private static bool TryIdentifyRaidGroup(int tribeId, out int playerId,
            out int group, out uint tribeGlobalId)
        {
            playerId = 0;
            group = -1;
            tribeGlobalId = 0;
            var tribes = GameTribeManagerAPI.Instance;
            if (tribeId <= 0 || !tribes.IsValidId(tribeId)) return false;
            for (int candidatePlayer = 1; candidatePlayer <= MaxPlayers; candidatePlayer++)
            {
                if (!GamePlayerManagerAPI.Instance.IsAIPlayer(candidatePlayer)) continue;
                for (int candidateGroup = 0; candidateGroup < RaidGroupCount; candidateGroup++)
                {
                    AITribeStorageRole16 role = (AITribeStorageRole16)
                        ((int)AITribeStorageRole16.HarassmentCombat0 + candidateGroup);
                    if (!tribes.TryGetAITribeStorageRole(candidatePlayer, role,
                            out ushort storedId, out uint storedGlobalId) ||
                        storedId != tribeId ||
                        !tribes.TryResolveAITribeStorageRole(candidatePlayer, role,
                            out GameTribe* tribe) || tribe == null ||
                        tribe->r_GlobalId != storedGlobalId) continue;
                    playerId = candidatePlayer;
                    group = candidateGroup;
                    tribeGlobalId = storedGlobalId;
                    return true;
                }
            }
            return false;
        }

        private static void ValidateLayout()
        {
            if ((int)AITribeStorageRole16.HarassmentCombat0 != 180 ||
                (int)AITribeStorageRole16.HarassmentCombat5 != 185 ||
                Marshal.SizeOf(typeof(GameTribe)) != 0x688 ||
                Marshal.OffsetOf(typeof(GameTribe), nameof(GameTribe.r_UnitsInGroup)).ToInt32() != 0x32 ||
                Marshal.OffsetOf(typeof(GameTribe), nameof(GameTribe.r_TribeStance)).ToInt32() != 0x60A ||
                Marshal.OffsetOf(typeof(GameTribe), nameof(GameTribe.N00000580)).ToInt32() != 0x620 ||
                Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.r_CurrentTilePositionX)).ToInt32() != 0xC0 ||
                Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.r_TargetTilePositionX)).ToInt32() != 0xC4 ||
                Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.r_PathPlanStateBitFlags)).ToInt32() != 0xF2 ||
                Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.r_AIState)).ToInt32() != 0x2BC ||
                Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.r_TribeId)).ToInt32() != 0x2D4 ||
                Marshal.OffsetOf(typeof(GameUnit), nameof(GameUnit.r_AI_ContextTargetBuildingTileId)).ToInt32() != 0x3A4 ||
                Marshal.OffsetOf(typeof(GamePlayerResources), nameof(GamePlayerResources.N00003F66)).ToInt32() != RetargetCounterOffset ||
                Marshal.OffsetOf(typeof(GamePlayerResources), nameof(GamePlayerResources.N00005341)).ToInt32() != RemainingCounterOffset ||
                Marshal.SizeOf(typeof(GamePlayerResources)) != 0x583C ||
                Marshal.OffsetOf(typeof(GamePlayerResources), nameof(GamePlayerResources.r_BuildingIds)).ToInt32() != RaidCandidateListOffset ||
                Marshal.OffsetOf(typeof(GamePlayerResources), nameof(GamePlayerResources.r_TrackedBuildingCount)).ToInt32() != RaidCandidateCountOffset)
                throw new InvalidOperationException("Installed Script Extender raid layout differs from audited native layout.");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "GetModuleHandleW")]
        private static extern IntPtr GetModuleHandle(string moduleName);
        private void LogRetry(RaidRetry retry, string outcome, int selectedId, uint selectedGlobalId,
            int storedId = 0, uint storedGlobalId = 0)
        {
            retryCount++;
            if (outcome == "selected")
            {
                selectedCount++;
                if (!firstRetryLogged)
                {
                    firstRetryLogged = true;
                    Info($"AI_RAID_RETRY_CONFIRMED: session={sessionId}, tick={lastTick}, player={retry.PlayerId}, role={retry.Group}, tribe={retry.TribeId}/{retry.TribeGlobalId}, " +
                        $"original={retry.OriginalFailedId}/{retry.OriginalFailedGlobalId}, attempts=[{String.Join(";", retry.Attempts)}], selected={selectedId}/{selectedGlobalId}.");
                }
            }
            else
            {
                abortedCount++;
                if (outcome.StartsWith("candidateListUncertain", StringComparison.Ordinal) || outcome.StartsWith("uncertain;", StringComparison.Ordinal))
                {
                    string reasonKey = outcome.StartsWith("candidateListUncertain:", StringComparison.Ordinal)
                        ? "candidateList:" + outcome.Split(':')[1].Split(';')[0]
                        : "retry:uncertainObservation";
                    if (!ShouldLogRepeated(reasonKey)) return;
                    string message = $"AI_RAID_RETRY_ABORT: session={sessionId}, tick={lastTick}, player={retry.PlayerId}, role={retry.Group}, tribe={retry.TribeId}/{retry.TribeGlobalId}, " +
                        $"original={retry.OriginalFailedId}/{retry.OriginalFailedGlobalId}, targetPlayerExpected={retry.TargetPlayerId}, " +
                        $"stored={storedId}/{storedGlobalId}, attempts=[{String.Join(";", retry.Attempts)}], reason={outcome}; action=preserve-vanilla.";
                    if (outcome.StartsWith("candidateListUncertain:nativeTargetPlayerMismatch:", StringComparison.Ordinal)) SupportInfo(message);
                    else Warn(message);
                }
            }
        }

        private void LogRepeated(string key, string message, bool warning)
        {
            if (!ShouldLogRepeated(key)) return;
            if (warning) Warn(message);
            else Info(message);
        }

        private bool ShouldLogRepeated(string key)
        {
            // Once per reason/session, rather than per changing group or target ID.
            string[] parts = key.Split(':');
            key = parts[0] + (parts.Length > 1 ? ":" + parts[1] : "") + (parts.Length > 2 ? ":" + parts[2] : "");
            if (!warningReasons.Add(key)) { suppressedMessageCount++; return false; }
            return true;
        }

        private void SupportInfo(string message) => Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(
            () => Shared.DebugLogHelper.LogInfo(log, message));

        private void LogSummary(string reason)
        {
            if (suppressedMessageCount == 0 && !Shared.DebugLogHelper.IsDebugEnabled()) return;
            SupportInfo($"AI_RAID_SUMMARY: session={sessionId}, tick={lastTick}, reason={reason}, attacks={attackCommandCount}, valid={validCount}, negative={negativeCount}, unknown={unknownCount}, " +
                $"retries={retryCount}, selected={selectedCount}, aborted={abortedCount}, pending={pendingRaidRetries.Count}, suppressedWarnings={suppressedMessageCount}.");
        }

        private void ClearObservations()
        {
            // Late command completions must not continue a retry in a retired activation.
            observationEpoch++;
            pendingRaidRetries.Clear();
            rejectedRaidTargets.Clear();
            issuingFallback = false;
            fallbackGroup = default;
            fallbackBuildingId = 0;
            fallbackBuildingGlobalId = 0;
            fallbackResult = MeleeAttackPointResult.Unknown;
            fallbackObservationCount = 0;
            fallbackDetails = null;
            lastTick = -1;
            nextRejectionCleanupTick = null;
        }

        private void Info(string value, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0) { try { if (Shared.DebugLogHelper.DiagnosticsEnabled)
                                                                                                                                                                                                    Shared.DebugLogHelper.LogDebugLimited(log, callerFile + ":" + callerLine, value); } catch { } }
        private void Warn(string value, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0) { try { Shared.DebugLogHelper.LogWarningLimited(log, callerFile + ":" + callerLine, value); } catch { } }

        private readonly struct RaidGroupKey : IEquatable<RaidGroupKey>
        {
            internal readonly int PlayerId;
            internal readonly int Group;
            internal readonly int TribeId;
            internal readonly uint TribeGlobalId;

            internal RaidGroupKey(int playerId, int group, int tribeId, uint tribeGlobalId)
            {
                PlayerId = playerId;
                Group = group;
                TribeId = tribeId;
                TribeGlobalId = tribeGlobalId;
            }

            public bool Equals(RaidGroupKey other) =>
                PlayerId == other.PlayerId && Group == other.Group &&
                TribeId == other.TribeId && TribeGlobalId == other.TribeGlobalId;

            public override bool Equals(object obj) => obj is RaidGroupKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = PlayerId;
                    hash = (hash * 397) ^ Group;
                    hash = (hash * 397) ^ TribeId;
                    return (hash * 397) ^ (int)TribeGlobalId;
                }
            }
        }

        private sealed class RaidRetry
        {
            internal readonly int PlayerId;
            internal readonly int Group;
            internal readonly int TribeId;
            internal readonly uint TribeGlobalId;
            internal RaidGroupKey Key => new RaidGroupKey(PlayerId, Group, TribeId, TribeGlobalId);
            internal readonly int TargetPlayerId;
            internal readonly int PriorityTableRva;
            internal readonly int StartedTick;
            internal readonly int OriginalFailedId;
            internal readonly uint OriginalFailedGlobalId;
            internal readonly List<string> Attempts = new List<string>();
            internal int LastFailedId;
            internal uint LastFailedGlobalId;
            internal List<BuildingTarget> Candidates;
            internal int NextCandidate;

            internal RaidRetry(int playerId, int group, int tribeId, uint tribeGlobalId,
                int targetPlayerId, int failedId, uint failedGlobalId, int priorityTableRva,
                int startedTick)
            {
                PlayerId = playerId;
                Group = group;
                TribeId = tribeId;
                TribeGlobalId = tribeGlobalId;
                TargetPlayerId = targetPlayerId;
                PriorityTableRva = priorityTableRva;
                StartedTick = startedTick;
                OriginalFailedId = failedId;
                OriginalFailedGlobalId = failedGlobalId;
                LastFailedId = failedId;
                LastFailedGlobalId = failedGlobalId;
            }
        }

        private volatile RaidFocusProfiles raidProfiles = RaidFocusProfiles.Empty;

        internal void ConfigureProfiles(string value)
        {
            if (!RaidFocusProfiles.TryParse(value, out var parsed))
                Warn("AI_RAID_PROFILE_INVALID: expected e.g. *=Food,2=Industry. Using native priority.");
            raidProfiles = parsed;
        }

        // Stable partition only. Keep the native tie order, all fallbacks and the per-group rejection history.
        internal static void Prioritize(List<BuildingTarget> candidates, RaidFocus focus)
        {
            if (focus == RaidFocus.Native) return;
            var remainder = new List<BuildingTarget>(candidates.Count);
            int next = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                var item = candidates[i];
                if (RaidFocusProfiles.Category((eStructs)item.Type) == focus) candidates[next++] = item;
                else remainder.Add(item);
            }
            foreach (var item in remainder) candidates[next++] = item;
        }

        internal readonly struct BuildingTarget
        {
            internal readonly int Id;
            internal readonly uint GlobalId;
            internal readonly int Type;

            internal BuildingTarget(int id, uint globalId, int type)
            {
                Id = id;
                GlobalId = globalId;
                Type = type;
            }
        }
    }
}
