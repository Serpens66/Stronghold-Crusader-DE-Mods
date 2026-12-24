using APIShared.Multiplayer;
using SHCDESE.API;
using SHCDESE.Interop;
using System;
using System.Collections.Generic;
using System.IO;

namespace ExtraFeatures
{
    internal sealed partial class AIDefenseRepairRuntime
    {
        private const string DefenseResyncRecord = "ai-defense-rebuild-history";
        private const int MaximumDefenseRepairBytes = 2 * 1024 * 1024;
        private const int TargetBytes = 3 * sizeof(int) + sizeof(byte);
        private const byte LiveDefenseFlag = 8;
        private bool defenseResyncAttempted, defenseResyncReady, defenseRepairing;

        private bool DefenseHistoryAvailable => !defenseRepairing;
        private bool DefenseRepairActive => defenseRepairing && HasDefenseHistory;
        private bool HasDefenseHistory => mapActive && realMultiplayer && nativeInitialized &&
            Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod) &&
            (settings.AITowerGateRebuildDelaySeconds > 0 || TryGetConfiguredAIRadii(out _, out _));

        private void RegisterDefenseResync()
        {
            if (defenseResyncAttempted) return;
            defenseResyncAttempted = true;
            defenseResyncReady = MultiplayerResync.TryRegister<DefenseRepairState>(ExtraFeaturesPlugin.PluginGuid, DefenseResyncRecord,
                1, MaximumDefenseRepairBytes, CaptureDefenseRepair, PrepareDefenseRepair, CommitDefenseRepair, out string reason,
                BeginDefenseResync, CompleteDefenseResync,
                checkpoint: CaptureDefenseCheckpoint, automatic: true);
            if (!defenseResyncReady)
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtraFeatures/AI-defense-repair/resync",
                    "AI defense rebuild multiplayer repair is unavailable: " + reason);
        }

        private void BeginDefenseResync()
        {
            defenseRepairing = defenseResyncReady;
            if (DefenseRepairActive && activeContext != null)
                throw new InvalidOperationException("Defense repair crossed a live placement callback.");
            if (!defenseRepairing) return;
            // These observations belong to the preceding native call, even if a
            // foreign callback failed before the expected Post publication.
            pendingWallRepair = default;
            pendingDefenseDamage = default;
            hasPendingDefenseDamage = false;
        }

        private void CompleteDefenseResync() => defenseRepairing = false;

        private byte[] CaptureDefenseRepair()
        {
            return defenseRepairing ? CaptureDefenseCheckpoint() : Array.Empty<byte>();
        }

        private byte[] CaptureDefenseCheckpoint()
        {
            if (!HasDefenseHistory) return Array.Empty<byte>();
            if ((long)(observedDefenseTargets.Count + damageWatchQueue.Count) * (TargetBytes + sizeof(byte)) >
                MaximumDefenseRepairBytes)
                throw new InvalidDataException("AI defense history exceeds its repair record capacity.");

            var targets = new List<DefenseTargetKey>(observedDefenseTargets);
            targets.Sort(CompareDefenseTargets);
            var frames = new List<BuildStepKey>();
            foreach (var pair in buildStepHistory)
                if (pair.Value.EverSpawnedDefense) frames.Add(pair.Key);
            frames.Sort((left, right) => left.PlayerId == right.PlayerId
                ? left.FrameIndex.CompareTo(right.FrameIndex) : left.PlayerId.CompareTo(right.PlayerId));
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(targets.Count);
                foreach (var target in targets) WriteDefenseHistory(writer, target);
                writer.Write(frames.Count);
                foreach (var frame in frames)
                {
                    writer.Write(frame.PlayerId);
                    writer.Write(frame.FrameIndex);
                }
                writer.Write(damageWatchQueue.Count);
                // Queue position controls the tick at which a surviving damage watch is checked.
                foreach (var target in damageWatchQueue) WriteDefenseWatch(writer, target);
                if (stream.Length > MaximumDefenseRepairBytes)
                    throw new InvalidDataException("AI defense history exceeds its repair record capacity.");
                return stream.ToArray();
            }
        }

        private void WriteDefenseHistory(BinaryWriter writer, DefenseTargetKey target)
        {
            WriteDefenseTarget(writer, target);
            bool destroyed = destroyedDefenseTicks.TryGetValue(target, out int destroyedTick);
            bool delayed = rebuildDelays.TryGetValue(target, out var delay);
            bool live = liveDefenseTargets.TryGetValue(target, out var identity) && ValidateRepairDefenseLiveness(target, identity);
            byte flags = 0;
            if (destroyed) flags |= AIDefenseRebuildSaveRecord.DestroyedFlag;
            if (delayed)
            {
                flags |= AIDefenseRebuildSaveRecord.DelayFlag;
                if (delay.Source == ConfirmedDestructionSource) flags |= AIDefenseRebuildSaveRecord.DelayFromConfirmedDestructionFlag;
            }
            if (live) flags |= LiveDefenseFlag;
            writer.Write(flags);
            if (destroyed) writer.Write(destroyedTick);
            if (delayed) writer.Write(delay.FirstDetectedTick);
            if (live) WriteDefenseIdentity(writer, identity);
        }

        private void WriteDefenseWatch(BinaryWriter writer, DefenseTargetKey target)
        {
            WriteDefenseTarget(writer, target);
            if (!damagedDefenseWatches.TryGetValue(target, out var identity))
            {
                // An earlier native spawn can cancel the watch while retaining its queue position.
                writer.Write((byte)0);
                return;
            }
            writer.Write(ValidateRepairDefenseLiveness(target, identity) ? (byte)2 : (byte)1);
            WriteDefenseIdentity(writer, identity);
        }

        private DefenseRepairState PrepareDefenseRepair(ReadOnlyMemory<byte> data)
        {
            if (!DefenseRepairActive)
            {
                if (!data.IsEmpty) throw new InvalidDataException("AI defense history is inactive on this peer.");
                return null;
            }
            if (data.IsEmpty || data.Length > MaximumDefenseRepairBytes)
                throw new InvalidDataException("Invalid AI defense repair payload length.");

            var next = new DefenseRepairState();
            int buildingCapacity = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan().Length;
            using (var stream = new MemoryStream(data.ToArray(), writable: false))
            using (var reader = new BinaryReader(stream))
            {
                int count = ReadDefenseCount(reader, TargetBytes + sizeof(byte));
                for (int i = 0; i < count; i++) ReadDefenseHistory(reader, buildingCapacity, next);
                count = ReadDefenseCount(reader, 2 * sizeof(int));
                for (int i = 0; i < count; i++)
                {
                    int player = reader.ReadInt32(), frame = reader.ReadInt32();
                    var key = new BuildStepKey(player, frame);
                    if (player < 1 || player > GamePlayerManagerAPI.MAX_PLAYERS || frame < 0 ||
                        frame >= MaximumFrameCount || next.Frames.ContainsKey(key))
                        throw new InvalidDataException("Invalid AI defense repair frame history.");
                    next.Frames.Add(key, new BuildStepHistory { EverSpawnedDefense = true });
                }
                count = ReadDefenseCount(reader, TargetBytes + sizeof(byte));
                for (int i = 0; i < count; i++) ReadDefenseWatch(reader, buildingCapacity, next);
                if (stream.Position != stream.Length) throw new InvalidDataException("Unexpected AI defense repair bytes.");
            }
            return next;
        }

        private void ReadDefenseHistory(BinaryReader reader, int buildingCapacity, DefenseRepairState next)
        {
            DefenseTargetKey target = ReadDefenseTarget(reader);
            byte flags = reader.ReadByte();
            bool delayed = (flags & AIDefenseRebuildSaveRecord.DelayFlag) != 0;
            bool confirmed = (flags & AIDefenseRebuildSaveRecord.DelayFromConfirmedDestructionFlag) != 0;
            if (!next.Observed.Add(target) || (flags & ~(AIDefenseRebuildSaveRecord.KnownFlags | LiveDefenseFlag)) != 0 ||
                (confirmed && !delayed))
                throw new InvalidDataException("Invalid AI defense repair target history.");
            if ((flags & AIDefenseRebuildSaveRecord.DestroyedFlag) != 0)
                next.Destroyed.Add(target, reader.ReadInt32());
            if (delayed)
                next.Delays.Add(target, new RebuildDelayState(reader.ReadInt32(),
                    confirmed ? ConfirmedDestructionSource : FirstMissingAttemptSource));
            if ((flags & LiveDefenseFlag) == 0) return;
            LiveDefenseIdentity identity = ReadDefenseIdentity(reader, buildingCapacity, target);
            if (!ValidateRepairDefenseLiveness(target, identity))
                throw new InvalidDataException("The repaired world does not confirm AI defense " + target + ".");
            next.Live.Add(target, identity);
        }

        private void ReadDefenseWatch(BinaryReader reader, int buildingCapacity, DefenseRepairState next)
        {
            DefenseTargetKey target = ReadDefenseTarget(reader);
            byte kind = reader.ReadByte();
            if (kind > 2 || !next.Observed.Contains(target) || !next.Queued.Add(target))
                throw new InvalidDataException("Invalid AI defense repair watch queue.");
            next.WatchQueue.Enqueue(target);
            if (kind == 0) return;
            LiveDefenseIdentity identity = ReadDefenseIdentity(reader, buildingCapacity, target);
            if (ValidateRepairDefenseLiveness(target, identity) != (kind == 2))
                throw new InvalidDataException("The repaired world disagrees about a watched AI defense " + target + ".");
            next.Watches.Add(target, identity);
        }

        private void CommitDefenseRepair(DefenseRepairState state)
        {
            if (state == null) return;
            observedDefenseTargets = state.Observed;
            destroyedDefenseTicks = state.Destroyed;
            rebuildDelays = state.Delays;
            liveDefenseTargets = state.Live;
            buildStepHistory = state.Frames;
            damagedDefenseWatches = state.Watches;
            damageWatchQueue = state.WatchQueue;
            queuedDamageWatchTargets = state.Queued;
        }

        private static int CompareDefenseTargets(DefenseTargetKey left, DefenseTargetKey right)
        {
            int order = left.PlayerId.CompareTo(right.PlayerId);
            if (order == 0) order = left.X.CompareTo(right.X);
            if (order == 0) order = left.Y.CompareTo(right.Y);
            return order != 0 ? order : left.Family.CompareTo(right.Family);
        }

        private static int ReadDefenseCount(BinaryReader reader, int minimumRowBytes)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / minimumRowBytes)
                throw new InvalidDataException("Invalid AI defense repair section count.");
            return count;
        }

        private static void WriteDefenseTarget(BinaryWriter writer, DefenseTargetKey target)
        {
            writer.Write(target.PlayerId);
            writer.Write(target.X);
            writer.Write(target.Y);
            writer.Write((byte)target.Family);
        }

        private static DefenseTargetKey ReadDefenseTarget(BinaryReader reader)
        {
            int player = reader.ReadInt32(), x = reader.ReadInt32(), y = reader.ReadInt32();
            var family = (DefenseFamily)reader.ReadByte();
            if (player < 1 || player > GamePlayerManagerAPI.MAX_PLAYERS ||
                x < 0 || x >= GameTileManagerAPI.MAX_WIDTH || y < 0 || y >= GameTileManagerAPI.MAX_HEIGHT ||
                (family != DefenseFamily.Tower && family != DefenseFamily.Gate))
                throw new InvalidDataException("Invalid AI defense repair target.");
            return new DefenseTargetKey(player, x, y, family);
        }

        private unsafe bool ValidateRepairDefenseLiveness(DefenseTargetKey target, LiveDefenseIdentity identity)
        {
            if (!identity.ObservedTarget.Equals(target))
                throw new InvalidDataException("AI defense identity belongs to a different observed target.");
            if (!TryGetLiveDefense(target, identity, out GameBuilding* building)) return false;
            if (!TryCreateTargetKey(building->r_PlayerIdOwner, building->r_TilePositionXBegin,
                    building->r_TilePositionYBegin, building->r_BuildingType, out DefenseTargetKey nativeTarget) ||
                nativeTarget.Family != target.Family ||
                nativeTarget.X != identity.NativeAnchorX || nativeTarget.Y != identity.NativeAnchorY)
                throw new InvalidDataException("Native AI defense family or anchor differs for " + target + ".");
            return true;
        }

        private static void WriteDefenseIdentity(BinaryWriter writer, LiveDefenseIdentity identity)
        {
            writer.Write(identity.BuildingId);
            writer.Write(identity.GlobalId);
            // Spawn Post reports the original coordinates. A Pre subscriber can move
            // the building, so retain that observed key separately from its native anchor.
            WriteDefenseTarget(writer, identity.ObservedTarget);
            writer.Write(identity.NativeAnchorX);
            writer.Write(identity.NativeAnchorY);
        }

        private static LiveDefenseIdentity ReadDefenseIdentity(BinaryReader reader, int buildingCapacity, DefenseTargetKey target)
        {
            int id = reader.ReadInt32();
            uint global = reader.ReadUInt32();
            DefenseTargetKey observed = ReadDefenseTarget(reader);
            int nativeX = reader.ReadInt32(), nativeY = reader.ReadInt32();
            if (id <= 0 || id > buildingCapacity || global == 0 || !observed.Equals(target) ||
                nativeX < 0 || nativeX >= GameTileManagerAPI.MAX_WIDTH ||
                nativeY < 0 || nativeY >= GameTileManagerAPI.MAX_HEIGHT)
                throw new InvalidDataException("Invalid AI defense repair building identity.");
            return new LiveDefenseIdentity(id, global, observed, nativeX, nativeY);
        }

        private sealed class DefenseRepairState
        {
            internal readonly HashSet<DefenseTargetKey> Observed = new HashSet<DefenseTargetKey>();
            internal readonly Dictionary<DefenseTargetKey, int> Destroyed = new Dictionary<DefenseTargetKey, int>();
            internal readonly Dictionary<DefenseTargetKey, RebuildDelayState> Delays = new Dictionary<DefenseTargetKey, RebuildDelayState>();
            internal readonly Dictionary<DefenseTargetKey, LiveDefenseIdentity> Live = new Dictionary<DefenseTargetKey, LiveDefenseIdentity>();
            internal readonly Dictionary<BuildStepKey, BuildStepHistory> Frames = new Dictionary<BuildStepKey, BuildStepHistory>();
            internal readonly Dictionary<DefenseTargetKey, LiveDefenseIdentity> Watches = new Dictionary<DefenseTargetKey, LiveDefenseIdentity>();
            internal readonly Queue<DefenseTargetKey> WatchQueue = new Queue<DefenseTargetKey>();
            internal readonly HashSet<DefenseTargetKey> Queued = new HashSet<DefenseTargetKey>();
        }
    }
}
