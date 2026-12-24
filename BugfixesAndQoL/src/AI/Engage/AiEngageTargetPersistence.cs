using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using APIShared.Multiplayer;
using APIShared.Savegames;
using SHCDESE.API;
using Shared;

namespace BugfixesAndQoL
{
    internal sealed unsafe partial class AiEngagePhaseSixFixRuntime
    {
        private const string TargetRecord = "engage-targets";
        private const int RowSize = 8 * sizeof(int);
        private const int MaximumRecord = PlayerLimit * MaxRejections * RowSize;
        private byte[] preparedTargets;
        private long preparedSession;
        private RepairedTargetState repairedTargets;
        private bool saveReady, restoreReady, earlyRestore;

        private void InitializeTargetSave()
        {
            var registration = new VersionedSaveDataRegistration(BugfixesAndQoLPlugin.PluginGuid, TargetRecord,
                1, 1, new[] { "targets" }, SaveTargets, _ => { })
            {
                SimulationRelevant = true,
                RequireAtomicWrite = true,
                Prepared = PrepareSavedTargets,
            };
            try
            {
                saveReady = VersionedSaveData.TryRegister(registration, out _, out string reason);
                if (!saveReady) DebugLogHelper.LogError(log, "AI Engage target save data unavailable: " + reason);
                restoreReady = NativeWorldRestoreEvents.TryRegister(BugfixesAndQoLPlugin.PluginGuid, TargetRecord,
                    RestoreTargetsBeforeSimulation, out reason);
                if (!restoreReady) DebugLogHelper.LogError(log, "AI Engage native save restore unavailable: " + reason);
            }
            catch (Exception error)
            {
                DebugLogHelper.LogError(log, "AI Engage target save data unavailable: " + error);
            }
        }

        private bool SaveTargets(VersionedSaveWriter writer)
        {
            lock (gate)
            {
                bool active = CanUseTargets;
                int tick = 0;
                bool includeLocalFailure = active && !multiplayerWorld && TryReadSelectionTick(out tick);
                writer.Write("targets", active ? CaptureTargets(includeLocalFailure, tick) : Array.Empty<byte>());
            }
            return true;
        }

        private void PrepareSavedTargets(VersionedSaveLoad load)
        {
            lock (gate)
            {
                preparedSession = load.MissionSessionId;
                preparedTargets = load.Status == VersionedSaveLoadStatus.Restored &&
                    load.Entries.TryGetValue("targets", out var bytes) ? bytes : null;
            }
        }

        private bool RestoreTargetsBeforeSimulation(NativeWorldRestoreContext restore)
        {
            var context = restore.Mission;
            if (context == null || !context.IsSave) return true;
            lock (gate)
            {
                if (preparedSession != context.SessionId || preparedTargets == null ||
                    !requested || !SupportsMode(context.Mode) || native.Integrity?.Invoke() != true ||
                    context.Mode.IsRealMultiplayer && !agreement) return true;

                // The raw loader has already installed the saved map clock. The public
                // lifecycle clock becomes available only after this locked restore boundary.
                int tick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                try
                {
                    var loaded = ReadTargets(preparedTargets, tick);
                    ResetTargets();
                    groups = loaded;
                    session = context.SessionId;
                    multiplayerWorld = context.Mode.IsRealMultiplayer;
                    worldReady = true;
                    earlyRestore = true;
                    preparedSession = 0;
                    preparedTargets = null;
                }
                catch (InvalidDataException error)
                {
                    DebugLogHelper.LogError(log, "AI Engage target save data rejected: " + error.Message);
                }
            }
            return true;
        }

        private bool TryReadSelectionTick(out int tick)
        {
            if (!earlyRestore) return MissionEvents.TryGetCurrentMapTick(out tick);
            tick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
            return true;
        }

        private void RestoreSavedTargets(GameplaySessionStartedContext context)
        {
            byte[] data = context.IsLoadedSave && preparedSession == session ? preparedTargets : null;
            preparedSession = 0;
            preparedTargets = null;
            if (data == null || !CanUseTargets || !MissionEvents.TryGetCurrentMapTick(out int tick)) return;
            try { groups = ReadTargets(data, tick); }
            catch (InvalidDataException error)
            {
                DebugLogHelper.LogError(log, "AI Engage target save data rejected: " + error.Message);
            }
        }

        private byte[] CaptureTargets(bool includeLocalFailure = false, int tick = 0)
        {
            using (var bytes = new MemoryStream())
            using (var writer = new BinaryWriter(bytes))
            {
                foreach (var state in groups)
                {
                    if (state == null) continue;
                    var rejected = state.Rejected;
                    var pending = state.Pending;
                    // A single-player save can fall between a verified failure and the
                    // next selector. Preserve that evidence without mutating the live ledger.
                    if (includeLocalFailure && pending?.ObservationCount == 1 &&
                        pending.FailureTick is int failure && failure != tick && IsRecent(tick, failure, RejectionTicks) &&
                        TryReadGroup(state.Key.Tribe, out var key, out var cached) && key.Equals(state.Key) &&
                        cached.Equals(pending.Target) && IsLiveTarget(cached, key.Victim))
                    {
                        rejected = new List<(Target Target, int Tick)>(state.Rejected);
                        RejectTarget(rejected, cached, failure, tick);
                    }
                    foreach (var entry in rejected)
                    {
                        writer.Write(state.Key.Owner);
                        writer.Write(state.Key.Tribe);
                        writer.Write(state.Key.Global);
                        writer.Write(state.Key.Victim);
                        writer.Write(state.Key.Attempt);
                        writer.Write(entry.Target.Id);
                        writer.Write(entry.Target.Global);
                        writer.Write(entry.Tick);
                    }
                }
                return bytes.ToArray();
            }
        }

        private byte[] CaptureRepairTargets()
        {
            if (!worldReady || !multiplayerWorld || !agreement) return Array.Empty<byte>();
            if (!MissionEvents.TryGetCurrentMapTick(out int tick))
                throw new InvalidOperationException("The host AI Engage repair has no simulation tick.");
            var targets = requested ? CaptureTargets() : Array.Empty<byte>();
            var snapshot = new byte[sizeof(int) + targets.Length];
            BinaryPrimitives.WriteInt32LittleEndian(snapshot, tick);
            targets.CopyTo(snapshot, sizeof(int));
            return snapshot;
        }

        private RepairedTargetState PrepareRepairTargets(ReadOnlyMemory<byte> data)
        {
            if (data.IsEmpty) return null;
            if (data.Length < sizeof(int))
                throw new InvalidDataException("Missing Engage repair cutoff.");
            int tick = BinaryPrimitives.ReadInt32LittleEndian(data.Span);
            return new RepairedTargetState(tick, ReadTargets(data.Span.Slice(sizeof(int)), tick));
        }

        private void CommitRepairTargets(RepairedTargetState next) => repairedTargets = next;

        private sealed class RepairedTargetState
        {
            internal readonly int Cutoff;
            internal readonly GroupState[] Groups;
            internal RepairedTargetState(int cutoff, GroupState[] groups)
            { Cutoff = cutoff; Groups = groups; }
        }

        private static GroupState[] ReadTargets(ReadOnlySpan<byte> data, int tick)
        {
            if (data.Length > MaximumRecord || data.Length % RowSize != 0)
                throw new InvalidDataException("Unexpected size for the Engage target record.");
            var result = new GroupState[PlayerLimit + 1];
            while (!data.IsEmpty)
            {
                int owner = BinaryPrimitives.ReadInt32LittleEndian(data);
                int tribe = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(4));
                uint tribeGlobal = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(8));
                int victim = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(12));
                uint attempt = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(16));
                var target = new Target(BinaryPrimitives.ReadInt32LittleEndian(data.Slice(20)),
                    BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(24)));
                int failureTick = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(28));
                data = data.Slice(RowSize);

                if (owner < 1 || owner > PlayerLimit || victim < 1 || victim > PlayerLimit || owner == victim ||
                    tribe <= 0 || tribeGlobal == 0 || target.Id <= 0 || target.Id >= AiEngagePhaseSixNative.BuildingIdLimit ||
                    target.Global == 0)
                    throw new InvalidDataException("Invalid group or building identity in the Engage target record.");
                if (!IsRecent(tick, failureTick, RejectionTicks) ||
                    !TryReadGroup(tribe, out var liveKey, out _) ||
                    !liveKey.Equals(new GroupKey(owner, tribe, tribeGlobal, victim, attempt)) ||
                    !IsLiveTarget(target, victim)) continue;

                var state = result[owner] ?? (result[owner] = new GroupState(liveKey));
                if (state.Rejected.Count >= MaxRejections ||
                    state.Rejected.Exists(entry => entry.Target.Equals(target)))
                    throw new InvalidDataException("Duplicate or excessive rejected targets for an Engage group.");
                state.Rejected.Add((target, failureTick));
            }
            return result;
        }
    }
}
