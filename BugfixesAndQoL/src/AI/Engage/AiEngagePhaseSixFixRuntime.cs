using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.GameModes;
using APIShared.Units.AiMilitary;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Shared;

namespace BugfixesAndQoL
{
    internal sealed unsafe partial class AiEngagePhaseSixFixRuntime
    {
        private const int PlayerLimit = 8;
        private const uint BuildingAttackPhase = 6; // Native siege dispatcher state.
        private const int GroupCachedId = 0x622, GroupCachedGlobal = 0x626;
        private const int ChoreManagerRva = 0x8574320, Sequence = 0xDA0, Sender = 0x36FA50, ActiveSlot = 0x84CC8;
        private const int SlotCount = 500, Slots = 0xB0BF8, SlotStride = 0x500;
        // The Extender enum's label for this opcode is narrower than the native group-command handler.
        private const byte GroupCommandChore = 36;
        private const int Payload = 17, CommandIdSenderStride = 100000000;
        private const int RejectionTicks = 600, MaxRejections = 8, ReceiptAgeTicks = 200;

        private readonly ManualLogSource log;
        private readonly object gate = new object();
        private readonly AiEngagePhaseSixNative native = new AiEngagePhaseSixNative();
        private GroupState[] groups = new GroupState[PlayerLimit + 1];
        private IDisposable lifecycle;
        private IntPtr choreManager;
        private long session;
        private bool initialized, requested, worldReady, errorReported;

        internal AiEngagePhaseSixFixRuntime(ManualLogSource log) { this.log = log; }

        internal void Initialize(CrusaderLibraryLoadContext context, bool enabled)
        {
            if (initialized) return;
            initialized = true;
            requested = enabled;
            // Register the shared record shape even when this peer cannot publish the optional native fix.
            InitializeTargetSave();
            InitializeMultiplayer();
            try
            {
                if (context == null || context.Memory.Length < ChoreManagerRva + Sender + sizeof(int))
                    throw new InvalidOperationException("Native Chore manager is outside the loaded image.");
                if (!MeleeAttackPointEvents.TryRegister(BugfixesAndQoLPlugin.PluginGuid, AiEngagePhaseSixNative.Feature,
                    WantsObservation, Observe, out string reason))
                    throw new InvalidOperationException(reason);
                choreManager = IntPtr.Add(context.ModuleHandle, ChoreManagerRva);
                native.Install(context, Select);
                lifecycle = GameplaySessionLifecycle.SubscribeStarted(log, Start, End);
                DebugLogHelper.LogInfo(log, "AI Engage Units phase-six targeting is available.");
            }
            catch (Exception error)
            {
                DebugLogHelper.LogHookInstallFailure(log, AiEngagePhaseSixNative.Feature, "phase-six building selection", error.ToString());
            }
        }

        internal void SetEnabled(bool enabled)
        {
            lock (gate)
            {
                if (requested == enabled) return;
                requested = enabled;
                ResetTargets();
            }
        }

        private void Start(GameplaySessionStartedContext context)
        {
            bool fault;
            lock (gate)
            {
                if (!earlyRestore || session != context.SessionId) EndWorld();
                earlyRestore = false;
                session = context.SessionId;
                multiplayerWorld = context.Mode.IsRealMultiplayer;
                bool nativeReady = native.Integrity?.Invoke() == true;
                bool multiplayerReady = !multiplayerWorld || BeginMultiplayerWorld(context);
                worldReady = session > 0 && SupportsMode(context.Mode) && nativeReady && multiplayerReady;
                RestoreSavedTargets(context);
                fault = multiplayerWorld && agreement && !worldReady;
            }
            if (fault)
                APIShared.Multiplayer.SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid,
                    AgreementFeature, "world-activation-failed", "The agreed AI Engage target fix could not start.");
        }

        private static bool SupportsMode(GameModeSnapshot mode) =>
            mode.Kind != GameModeKind.Unknown && !mode.HasConflictingCustomizedOrigin &&
            (!mode.MultiplayerSave || mode.IsRealMultiplayer);

        private void End()
        {
            lock (gate) EndWorld();
        }

        private void EndWorld()
        {
            worldReady = false;
            earlyRestore = false;
            session = 0;
            localHost = false;
            admissionHost = 0;
            discardThroughTick = 0;
            ResetTargets();
        }

        private int Select(IntPtr manager, int tribeId, int storage, int leader, int aicIndex)
        {
            // Serialize the process-lifetime relay slot and clear it for any nested producer.
            // Selectors also check their exact return address before consulting that slot.
            lock (gate)
            {
                IntPtr previous = native.Scope;
                native.Scope = IntPtr.Zero;
                try
                {
                    if (!CanUseTargets || storage != (int)AITribeStorageRole16.SiegeShock)
                        return native.Original(manager, tribeId, storage, leader, aicIndex);

                    uint* scope = stackalloc uint[AiEngagePhaseSixNative.ScopeWords];
                    GroupState state = Prepare(tribeId, leader, scope, out int sequence, out int sender, out int tick);
                    int result;
                    try { result = native.Original(manager, tribeId, storage, leader, aicIndex); }
                    finally { native.Scope = IntPtr.Zero; }
                    if (state != null && CanObserveLocalOrder)
                        CompleteSelection(state, sender, sequence, tick, result);
                    return result;
                }
                finally { native.Scope = previous; }
            }
        }

        private GroupState Prepare(int tribeId, int leader, uint* scope, out int sequence, out int sender, out int tick)
        {
            sequence = sender = tick = 0;
            bool hasTick = false;
            try
            {
                if (leader <= 0) return null;
                hasTick = TryReadSelectionTick(out tick);
                if (!hasTick || !TryReadGroup(tribeId, out var key, out var cached)) return null;
                var state = groups[key.Owner];
                if (state == null || !state.Key.Equals(key))
                    groups[key.Owner] = state = new GroupState(key);

                if (!multiplayerWorld) ApplyObservedRejection(state, cached, tick);

                if (state.Rejected.Count != 0)
                    PrepareRejections(state, cached, tick, scope);

                if (!CanObserveLocalOrder) return null;
                sequence = Marshal.ReadInt32(choreManager, Sequence);
                sender = Marshal.ReadInt32(choreManager, Sender);
                return state;
            }
            catch (Exception error)
            {
                native.Scope = IntPtr.Zero;
                if (multiplayerWorld && agreement && worldReady)
                    APIShared.Multiplayer.SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid, AgreementFeature,
                        "target-selection-preparation-failed", "An agreed AI Engage selection could not be prepared: " + error.Message,
                        error, hasTick ? (long?)tick : null);
                else Report(error);
                return null;
            }
        }

        private void PrepareRejections(GroupState state, Target cached, int tick, uint* scope)
        {
            var key = state.Key;
            if (!AiRaidRetargetFixRuntime.TryIsMeleeRaidGroup(key.Tribe, key.Global, out _))
            {
                state.Rejected.Clear();
                return;
            }
            new Span<uint>(scope, AiEngagePhaseSixNative.ScopeWords).Clear();
            var rejected = state.Rejected;
            for (int i = rejected.Count - 1; i >= 0; i--)
            {
                var item = rejected[i];
                if (!IsRecent(tick, item.Tick, RejectionTicks) || !IsLiveTarget(item.Target, key.Victim))
                {
                    rejected.RemoveAt(i);
                    continue;
                }
                AiEngagePhaseSixNative.Reject(scope, item.Target.Id, item.Target.Equals(cached));
            }
            if (rejected.Count != 0) native.Scope = (IntPtr)scope;
        }

        private void CompleteSelection(GroupState state, int sender, int sequence, int tick, int result)
        {
            try
            {
                int after = Marshal.ReadInt32(choreManager, Sequence);
                if (after == sequence) return; // A valid cached target creates no new Chore.
                state.Pending = null;
                if (!requested || !worldReady || result != 1 || after != unchecked(sequence + 1) ||
                    sender < 1 || sender > PlayerLimit ||
                    !TryReadGroup(state.Key.Tribe, out var current, out var target) || !state.Key.Equals(current) ||
                    !IsLiveTarget(target, state.Key.Victim)) return;

                int slot = Marshal.ReadInt32(choreManager, ActiveSlot);
                if ((uint)slot >= SlotCount) return;
                IntPtr entry = IntPtr.Add(choreManager, Slots + slot * SlotStride);
                int scheduled = Marshal.ReadInt32(entry);
                int command = Marshal.ReadInt32(entry, 12);
                if (scheduled <= 0 || command <= 0 || command != unchecked(sender * CommandIdSenderStride + sequence) ||
                    Marshal.ReadInt32(entry, 4) != sender || Marshal.ReadByte(entry, 8) != GroupCommandChore ||
                    Marshal.ReadInt16(entry, Payload) != current.Tribe ||
                    Marshal.ReadByte(entry, Payload + 2) != (byte)TribeAICommand.AttackBuilding ||
                    Marshal.ReadInt32(entry, Payload + 3) != target.Id ||
                    unchecked((uint)Marshal.ReadInt32(entry, Payload + 7)) != target.Global) return;
                state.Pending = new Receipt(target, sender, command, scheduled, tick);
            }
            catch (Exception error)
            {
                state.Pending = null;
                Report(error);
            }
        }

        private bool WantsObservation(int tribe)
        {
            lock (gate)
            {
                if (!CanObserveLocalOrder) return false;
                foreach (var state in groups)
                    if (state != null && state.Key.Tribe == tribe && state.Pending != null)
                        return TryReadGroup(tribe, out var current, out _) && FindPending(current) != null;
                return false;
            }
        }

        private GroupState FindPending(GroupKey key)
        {
            var state = groups[key.Owner];
            return state != null && state.Pending != null && state.Key.Equals(key) ? state : null;
        }

        private void Observe(MeleeAttackPointObservation note)
        {
            lock (gate)
            {
                if (!CanObserveLocalOrder || note.SessionId != session ||
                    !TryReadGroup(note.TribeId, out var current, out var cached)) return;
                var receipt = FindPending(current)?.Pending;
                if (receipt == null || !receipt.MatchesChore(note, current.Global, multiplayerWorld)) return;

                // The Extender can run another building original while the same Chore is
                // active. Only one compatible result across the whole dispatch may contribute.
                receipt.Observe();
                if (receipt.ObservationCount != 1 || note.Command != TribeAICommand.AttackBuilding ||
                    note.BuildingId != receipt.Target.Id || note.BuildingGlobalId != receipt.Target.Global ||
                    note.Result != MeleeAttackPointResult.NoAttackPoint ||
                    !MissionEvents.TryGetCurrentMapTick(out int tick) || !IsRecent(tick, receipt.CreatedTick, ReceiptAgeTicks) ||
                    !cached.Equals(receipt.Target) || !IsLiveTarget(cached, current.Victim) ||
                    !AiRaidRetargetFixRuntime.TryIsMeleeRaidGroup(current.Tribe, current.Global, out _)) return;
                receipt.FailureTick = tick;
                if (multiplayerWorld) MarkFailureForPublication(current.Owner);
            }
        }

        private static void ApplyObservedRejection(GroupState state, Target cached, int tick)
        {
            var receipt = state.Pending;
            if (receipt == null) return;
            if (!receipt.Target.Equals(cached))
            {
                state.Pending = null;
                return;
            }
            if (receipt.ObservationCount == 0)
            {
                if (!IsRecent(tick, receipt.CreatedTick, ReceiptAgeTicks)) state.Pending = null;
                return;
            }

            // A reentrant selection in the same simulation tick can still be part of this Chore.
            if (receipt.ObservationCount == 1 && receipt.FailureTick == tick) return;

            state.Pending = null;
            if (receipt.ObservationCount != 1 || !receipt.FailureTick.HasValue ||
                !IsRecent(tick, receipt.FailureTick.Value, RejectionTicks)) return;

            RejectTarget(state.Rejected, cached, receipt.FailureTick.Value, tick);
        }

        private static void RejectTarget(List<(Target Target, int Tick)> rejected, Target cached, int failureTick, int tick)
        {
            for (int index = rejected.Count - 1; index >= 0; index--)
                if (rejected[index].Target.Equals(cached) || !IsRecent(tick, rejected[index].Tick, RejectionTicks))
                    rejected.RemoveAt(index);
            if (rejected.Count == MaxRejections) rejected.RemoveAt(0);
            rejected.Add((cached, failureTick));
        }

        private static bool TryReadGroup(int id, out GroupKey key, out Target cached)
        {
            key = default;
            cached = default;
            var tribes = GameTribeManagerAPI.Instance;
            if (tribes == null || id <= 0 || !tribes.IsValidId(id) ||
                !tribes.TryGetTribeById(id, out GameTribe* group) || group == null ||
                group->r_AliveState != AliveState.IsAlive || group->r_GlobalId == 0)
                return false;
            int owner = group->r_PlayerIdOwner;
            if (owner < 1 || owner > PlayerLimit ||
                !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(owner, out GamePlayerResources* resources) ||
                resources == null || resources->r_AISiegeState != BuildingAttackPhase ||
                !tribes.TryGetAITribeStorageRole(owner, AITribeStorageRole16.SiegeShock, out ushort storedId, out uint storedGlobal) ||
                storedId != id || storedGlobal != group->r_GlobalId)
                return false;
            uint victim = resources->r_SiegeAttackTargetPlayerId;
            if (victim == owner || victim < 1 || victim > PlayerLimit) return false;

            key = new GroupKey(owner, id, storedGlobal, (int)victim, resources->r_AISiegeAttempts);
            IntPtr pointer = (IntPtr)group;
            cached = new Target(unchecked((ushort)Marshal.ReadInt16(pointer, GroupCachedId)),
                unchecked((uint)Marshal.ReadInt32(pointer, GroupCachedGlobal)));
            return true;
        }

        private static bool IsLiveTarget(Target target, int victim) =>
            target.Id > 0 && target.Id < AiEngagePhaseSixNative.BuildingIdLimit && target.Global != 0 &&
            BuildingAccess.TryGetById(target.Id, out GameBuilding* building, out _) &&
            building->r_AliveState == AliveState.IsAlive && building->r_GlobalId == target.Global &&
            building->r_PlayerIdOwner == victim && building->r_OnFireTicks == 0 && building->r_CurrentHealth > 0;

        private static bool IsRecent(int tick, int from, int duration) =>
            unchecked((uint)(tick - from)) < (uint)duration;

        private void Report(Exception error)
        {
            if (errorReported) return;
            errorReported = true;
            try { DebugLogHelper.LogError(log, "AI Engage Units phase-six targeting: " + error); }
            catch { }
        }

        private readonly struct GroupKey
        {
            internal readonly int Owner, Tribe, Victim;
            internal readonly uint Global, Attempt;
            internal GroupKey(int owner, int tribe, uint global, int victim, uint attempt)
            { Owner = owner; Tribe = tribe; Global = global; Victim = victim; Attempt = attempt; }

            internal bool Equals(GroupKey other) => Owner == other.Owner && Tribe == other.Tribe &&
                Global == other.Global && Victim == other.Victim && Attempt == other.Attempt;
        }

        private readonly struct Target
        {
            internal readonly int Id;
            internal readonly uint Global;
            internal Target(int id, uint global) { Id = id; Global = global; }
            internal bool Equals(Target other) => Id == other.Id && Global == other.Global;
        }

        private sealed class Receipt
        {
            internal readonly Target Target;
            internal readonly int CreatedTick;
            internal int? FailureTick;
            internal int ObservationCount { get; private set; }
            private readonly int sender, command, scheduled;

            internal Receipt(Target target, int sender, int command, int scheduled, int created)
            { Target = target; this.sender = sender; this.command = command; this.scheduled = scheduled; CreatedTick = created; }

            // The multiplayer barrier can move a pending Chore to another tick without changing its identity.
            internal bool MatchesChore(MeleeAttackPointObservation note, uint tribeGlobal, bool multiplayerWorld) =>
                note.TribeGlobalId == tribeGlobal && note.ChoreSender == sender &&
                note.ChoreCommandId == command && (multiplayerWorld || note.ChoreScheduledTick == scheduled);

            internal void Observe()
            {
                if (ObservationCount < 2) ObservationCount++;
            }
        }

        private sealed class GroupState
        {
            internal readonly GroupKey Key;
            internal readonly List<(Target Target, int Tick)> Rejected = new List<(Target, int)>(MaxRejections);
            internal Receipt Pending;

            internal GroupState(GroupKey key) { Key = key; }
        }
    }
}
