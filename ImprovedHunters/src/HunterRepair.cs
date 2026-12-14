using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace ImprovedHunters
{
    internal sealed partial class ImprovedHuntersRuntime
    {
        private const int HunterRepairMaximum = 4 * 1024 * 1024;
        private bool hunterRepairReady;
        private Dictionary<int, uint> hunterOwners = new Dictionary<int, uint>();
        private HunterRepair pendingHunterRepair;

        internal sealed class HunterRepair
        {
            internal readonly Dictionary<int, uint> Owners = new Dictionary<int, uint>();
            internal readonly Dictionary<int, long> Better = new Dictionary<int, long>();
            internal readonly Dictionary<int, long> Idle = new Dictionary<int, long>();
            internal readonly Dictionary<uint, long> Preserve = new Dictionary<uint, long>();
            internal readonly Dictionary<int, HunterTargetSnapshot> Hit = new Dictionary<int, HunterTargetSnapshot>();
            internal readonly Dictionary<int, HunterTargetSnapshot> Targets = new Dictionary<int, HunterTargetSnapshot>();
            internal readonly Dictionary<int, HunterTargetSnapshot> Choices = new Dictionary<int, HunterTargetSnapshot>();
            internal readonly Dictionary<HunterPreyCooldownKey, long> Cooldowns = new Dictionary<HunterPreyCooldownKey, long>();
        }

        // Slot ownership changes must also invalidate decisions between repairs.
        private void ObserveHunterIdentity(int id, uint global)
        {
            if (hunterOwners.TryGetValue(id, out uint previous))
            {
                if (previous == global) return;
                nextBetterPreyChecks.Remove(id);
                nextIdleHunterRequeryTimestamps.Remove(id);
                activeHunterTargets.Remove(id);
                bestTargetCache.Remove(id);
                hunterHitCorpses.Remove(id);
                hunterCorpseChoicePatch?.Set(id, 0, 0);
                foreach (var key in abortedTargetCooldowns.Keys.Where(k => k.hunterUnitId == id).ToArray())
                    abortedTargetCooldowns.Remove(key);
            }
            hunterOwners[id] = global;
        }

        private static unsafe bool MatchesUnit(int id, uint global, bool hunter = false) =>
            global != 0 && APIShared.UnitAccess.TryGetById(id, out var unit, out _) &&
            unit->r_GlobalId == global && unit->r_AliveState != AliveState.None &&
            (!hunter || unit->r_UnitChimp == eChimps.CHIMP_TYPE_HUNTER);

        private byte[] CaptureHunterRepair()
        {
            if (!targetSelectionModeAllowed && !pathfindingModeAllowed) return Array.Empty<byte>();
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                // Compact fixed-width rows. Global-only prey keys survive slot recycling.
                void Row(byte kind, int id, uint owner, int prey, uint global, long until)
                {
                    if (stream.Length + HunterRowBytes > HunterRepairMaximum) throw new InvalidDataException("Hunter state exceeds repair budget.");
                    writer.Write(kind); writer.Write(id); writer.Write(owner);
                    writer.Write(prey); writer.Write(global); writer.Write(until);
                }
                foreach (var pair in shortLivedCorpsePreserveUntil.OrderBy(p => p.Key))
                    if (pair.Key != 0) Row(0, 0, 0, 0, pair.Key, pair.Value);
                foreach (var pair in hunterOwners.OrderBy(p => p.Key))
                {
                    int id = pair.Key;
                    uint owner = pair.Value;
                    if (!MatchesUnit(id, owner, true)) continue;
                    if (nextBetterPreyChecks.TryGetValue(id, out long better)) Row(1, id, owner, 0, 0, better);
                    if (nextIdleHunterRequeryTimestamps.TryGetValue(id, out long idle)) Row(2, id, owner, 0, 0, idle);
                    if (activeHunterTargets.TryGetValue(id, out var target) && MatchesUnit(target.UnitId, target.GlobalId))
                        Row(3, id, owner, target.UnitId, target.GlobalId, 0);
                    if (hunterHitCorpses.TryGetValue(id, out var hit) && MatchesUnit(hit.UnitId, hit.GlobalId))
                        Row(4, id, owner, hit.UnitId, hit.GlobalId, 0);
                    if (hunterCorpseChoicePatch != null && hunterCorpseChoicePatch.TryGetChoice(id, out int prey, out uint global) &&
                        MatchesUnit(prey, global)) Row(5, id, owner, prey, global, 0);
                }
                long now = APIShared.Simulation.SimulationTickEvents.TryGetCurrentTick(out int currentTick)
                    ? currentTick : long.MinValue;
                foreach (var pair in abortedTargetCooldowns.Where(p => p.Value > now)
                    .OrderBy(p => p.Key.hunterUnitId).ThenBy(p => p.Key.preyGlobalId))
                {
                    int id = pair.Key.hunterUnitId;
                    if (hunterOwners.TryGetValue(id, out uint owner) && MatchesUnit(id, owner, true))
                        Row(6, id, owner, 0, pair.Key.preyGlobalId, pair.Value);
                }
                return stream.ToArray();
            }
        }

        private const int HunterRowBytes = 1 + 4 * sizeof(int) + sizeof(long);
        private HunterRepair PrepareHunterRepair(ReadOnlyMemory<byte> data)
        {
            if (!data.IsEmpty && !targetSelectionModeAllowed && !pathfindingModeAllowed)
                throw new InvalidDataException("Hunter gameplay modes disagree.");
            return DecodeHunterRepair(data, MatchesUnit, hunterCorpseChoicePatch?.IsAvailable == true);
        }

        internal static HunterRepair DecodeHunterRepair(ReadOnlyMemory<byte> data,
            Func<int, uint, bool, bool> matches, bool choicesAvailable)
        {
            if (data.Length > HunterRepairMaximum || data.Length % HunterRowBytes != 0) throw new InvalidDataException();
            var state = new HunterRepair();
            using (var reader = new BinaryReader(new MemoryStream(data.ToArray())))
                for (int i = 0; i < data.Length; i += HunterRowBytes)
                {
                    byte kind = reader.ReadByte();
                    int id = reader.ReadInt32();
                    uint owner = reader.ReadUInt32();
                    int prey = reader.ReadInt32();
                    uint global = reader.ReadUInt32();
                    long until = reader.ReadInt64();
                    if (kind == 0)
                    {
                        if (id != 0 || owner != 0 || prey != 0 || global == 0 ||
                            until < 0 && until != ExpiredShortLivedCorpsePreserve) throw new InvalidDataException();
                        state.Preserve.Add(global, until);
                        continue;
                    }
                    if (id <= 0 || owner == 0 || !matches(id, owner, true)) throw new InvalidDataException("Hunter identity changed.");
                    state.Owners[id] = owner;
                    if (kind == 1 || kind == 2)
                    {
                        if (prey != 0 || global != 0) throw new InvalidDataException();
                        (kind == 1 ? state.Better : state.Idle).Add(id, until);
                    }
                    else if (kind == 6)
                    {
                        if (prey != 0 || global == 0) throw new InvalidDataException();
                        state.Cooldowns.Add(new HunterPreyCooldownKey(id, global), until);
                    }
                    else
                    {
                        if (kind < 3 || kind > 5 || until != 0 || prey <= 0 || prey > ushort.MaxValue ||
                            global == 0 || !matches(prey, global, false) || (kind == 5 && !choicesAvailable))
                            throw new InvalidDataException("Invalid repaired hunter target.");
                        var table = kind == 3 ? state.Targets : kind == 4 ? state.Hit : state.Choices;
                        table.Add(id, new HunterTargetSnapshot((ushort)prey, global));
                    }
                }
            return state;
        }

        private void CommitHunterRepair(HunterRepair state) => pendingHunterRepair = state;

        private unsafe void ResumeHunterDecisions()
        {
            var state = pendingHunterRepair ?? throw new InvalidOperationException("Hunter repair did not commit.");
            pendingHunterRepair = null;
            ClearTargetSelectionCaches();
            ResetCorpseChoices();
            corpsesChosenThisScan.Clear();
            scanHunters.Clear();
            scanEligiblePrey.Clear();
            ResetHunterSearches();
            hunterOwners = state.Owners;
            nextBetterPreyChecks = state.Better;
            nextIdleHunterRequeryTimestamps = state.Idle;
            shortLivedCorpsePreserveUntil = state.Preserve;
            activeHunterTargets = state.Targets;
            hunterHitCorpses = state.Hit;
            abortedTargetCooldowns = state.Cooldowns;
            if (IsCorpseChoiceEnabled)
            {
                var units = SHCDESE.API.GameUnitManagerAPI.Instance.GetUnitArray();
                if (units._array == null) throw new InvalidDataException("Repaired unit table unavailable.");
                RebuildFreeCorpses(units);
            }
            foreach (var choice in state.Choices)
                hunterCorpseChoicePatch.Set(choice.Key, choice.Value.UnitId, choice.Value.GlobalId);
        }
    }
}
