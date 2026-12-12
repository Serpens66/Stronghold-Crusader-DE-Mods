using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    // GRP-01 patrol (user decision 12.12.2026, option A). A patrol has one native progression per tribe:
    // 11A980 advances a waypoint only when 1178D0 sees every living member idle (188340), so the members the
    // rule excludes leave the patrolling tribe before 11B520 writes anything. They form ONE new tribe that
    // keeps the previous order the way Vanilla keeps it for a reselected subset of one tribe (191250:
    // 11B150 record copy, 1173F0 removal, 11D510 assignment in unit-id order plus statistics, 11DB40
    // order fields; PatrolOrderTransfer). Their previous routes stay untouched (123EA0/11D370 do not
    // touch unit routes). They are deselected like Vanilla's single-unit deselection (19A5D0): the
    // selection is the commanded tribe, and further commands would no longer reach them.
    //
    // Context: only the player frame of 196100 (Chore 17 via 10AE0, or the fast scheduler's own dispatch,
    // which already creates tribes there). Both run before or outside the simulation's tribe loops 117520
    // and 1261F0, which use the tribe cursor 1809302B0 that 119C00 resets. Every peer executes the Chore
    // with the same synchronized state, so the decision and every write are identical on all peers.
    // 119C00 is not reservation-safe: 11D1B0 reserves a slot for a pending local selection only locally
    // (+0x2A). Create searches upwards from 1 and the reservations come from the top (SP 499.., MP lanes
    // 0x1F0-p / 0x1194-p), so a collision needs every lower slot taken; Vanilla's own 119C00 callers share it.
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // Read by the queue and troop-movement OnTribeCreate handlers: their source guess reads the local
        // selection (tribe manager +0), which differs between peers. This tribe has no such source.
        [ThreadStatic] internal static bool CreatingPatrolSplitTribe;

        // Returns false only for NamedGroupException.PatrolSplitUnavailable (nothing changed, or every
        // change rolled back); the caller then leaves the whole order to Vanilla.
        private bool TrySplitExcludedPatrolMembers(ManualRegionAdmissionBatch batch, out string failure)
        {
            failure = null;
            // 11D510 assigns in unit-id order; the first assignment becomes the leader.
            var moved = new List<KeyValuePair<int, uint>>();
            batch.CollectPatrolLeavers(moved);
            if (moved.Count == 0) return true;
            int original = batch.Tribe, player = batch.Player;
            var tribes = GameTribeManagerAPI.Instance;
            if (!TryGetSplitTribe(original, player, out _, out byte* sourceRecord))
            { failure = "source tribe unavailable"; return false; }
            foreach (KeyValuePair<int, uint> member in moved)
                if (!TryGetSplitMember(member, original, out _)) { failure = $"member {member.Key} changed"; return false; }

            long created;
            CreatingPatrolSplitTribe = true;
            try { created = tribes.Create(player, false); }
            finally { CreatingPatrolSplitTribe = false; }
            if (created <= 0 || created >= MaximumTribeCount) { failure = $"no free tribe slot (create returned {created})"; return false; }
            int own = (int)created;
            if (!TryGetSplitTribe(own, player, out GameTribe* target, out byte* targetRecord) || target->r_UnitsInGroup != 0)
            {
                failure = $"created tribe {own} is unusable";
                DeleteEmptySplitTribe(own, 0);
                return false;
            }
            uint ownGlobal = target->r_GlobalId;
            PatrolOrderTransfer.CopyOrder(new ReadOnlySpan<byte>(sourceRecord, PatrolOrderTransfer.RecordSize),
                new Span<byte>(targetRecord, PatrolOrderTransfer.RecordSize));

            // Remove from the highest id down: a removed leader is re-elected (11A2B0) at most once per
            // command instead of once per excluded lower-id member. Then assign upwards like 11D510.
            bool complete = true;
            for (int i = moved.Count - 1; i >= 0 && complete; i--)
                complete = tribes.UnassignUnit(original, moved[i].Key) &&
                    TryGetSplitMember(moved[i], 0, out _);
            for (int i = 0; i < moved.Count && complete; i++)
                complete = tribes.AssignUnit(own, moved[i].Key) && TryGetSplitMember(moved[i], own, out _);
            if (!complete)
            {
                RollBackPatrolSplit(moved, original, own, ownGlobal);
                failure = "member assignment failed";
                return false;
            }

            var statistics = PatrolOrderTransfer.Statistics.Start();
            foreach (KeyValuePair<int, uint> member in moved)
                if (TryGetSplitMember(member, own, out GameUnit* unit))
                    statistics.Add(unchecked((short)unit->r_CurrentSpeed), unchecked((short)unit->r_CurrentHealthPercentage));
            short leaderWord90C = 0, leaderWord914 = 0;
            if (APIShared.UnitAccess.TryGetById(target->r_LeaderUnitId, out GameUnit* leader, out _) && leader != null)
            {
                // Native unit +0x90C/+0x914 (public 0x2B0/0x2B8 = raw - 0x65C).
                leaderWord90C = (short)leader->r_MovementDirection;
                leaderWord914 = unchecked((short)leader->N000000AA);
            }
            PatrolOrderTransfer.WriteStatistics(new Span<byte>(targetRecord, PatrolOrderTransfer.RecordSize),
                statistics, leaderWord90C, leaderWord914);
            DeselectSplitMembers(moved);

            var ids = new HashSet<int>();
            foreach (KeyValuePair<int, uint> member in moved) ids.Add(member.Key);
            batch.RemoveMembers(ids);
            Shared.DevDiag.Count("manual.patrol.split");
            Shared.DevDiag.Count("manual.patrol.splitMembers", moved.Count);
            return true;
        }

        // The Extender's GameTribe starts at raw record +0x2A; the order copy addresses the raw record.
        private bool TryGetSplitTribe(int id, int player, out GameTribe* tribe, out byte* record)
        {
            record = null;
            if (id <= 0 || id >= MaximumTribeCount || nativeTribeManager == IntPtr.Zero ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(id, out tribe) || tribe == null ||
                tribe->r_AliveState != AliveState.IsAlive || tribe->r_PlayerIdOwner != player)
            { tribe = null; return false; }
            record = (byte*)nativeTribeManager + (long)id * TribeRecordSize;
            return (byte*)tribe == record + 0x2A;
        }

        private static bool TryGetSplitMember(KeyValuePair<int, uint> member, int tribe, out GameUnit* unit) =>
            APIShared.UnitAccess.TryGetById(member.Key, out unit, out _) && unit != null &&
            APIShared.UnitAccess.IsReallyAlive(unit) && unit->r_GlobalId == member.Value && unit->r_TribeId == tribe;

        // Practically unreachable after the checks above (11D370/123EA0 only refuse invalid ids). Every
        // member returns to its tribe; a re-elected leader of the original tribe stays re-elected.
        private void RollBackPatrolSplit(List<KeyValuePair<int, uint>> moved, int original, int own, uint ownGlobal)
        {
            var tribes = GameTribeManagerAPI.Instance;
            foreach (KeyValuePair<int, uint> member in moved)
            {
                if (TryGetSplitMember(member, own, out _)) tribes.UnassignUnit(own, member.Key);
                if (TryGetSplitMember(member, 0, out _)) tribes.AssignUnit(original, member.Key);
            }
            DeleteEmptySplitTribe(own, ownGlobal);
        }

        private static void DeleteEmptySplitTribe(int own, uint ownGlobal)
        {
            if (GameTribeManagerAPI.Instance.TryGetTribeById(own, out GameTribe* tribe) && tribe != null &&
                tribe->r_AliveState == AliveState.IsAlive && (ownGlobal == 0 || tribe->r_GlobalId == ownGlobal) &&
                tribe->r_UnitsInGroup == 0)
                GameTribeManagerAPI.Instance.DeleteTribeSafe(own);
        }

        // Both selection stages, in the order of Vanilla's removal 1869C0: 186C20 clears the local mark
        // (typed +0x30, read by the HUD roster 19D960 and the representative 18D460) and decrements
        // r_HoveredChimpsCount; 19A5D0, individual branch, clears the selector and decrements its positive
        // selection count. r_UnitSelected is part of the multiplayer unit checksum; this runs on every peer
        // alike. The local mark exists only on the commanding peer; elsewhere it is already zero.
        private static void DeselectSplitMembers(List<KeyValuePair<int, uint>> moved)
        {
            GameUnitManager* manager = GameUnitManagerAPI.Instance.GetUnitManager().Pointer;
            if (manager == null) return;
            foreach (KeyValuePair<int, uint> member in moved)
            {
                if (!APIShared.UnitAccess.TryGetById(member.Key, out GameUnit* unit, out _) || unit == null ||
                    unit->r_GlobalId != member.Value) continue;
                if (unit->r_UnitHover != 0)
                {
                    unit->r_UnitHover = 0;
                    manager->r_HoveredChimpsCount--;
                }
                int selector = unit->r_UnitSelected;
                if (selector < 1 || selector > 8) continue;
                unit->r_UnitSelected = 0;
                if (manager->r_SelectedChimpsCount[selector] > 0) manager->r_SelectedChimpsCount[selector]--;
            }
        }
    }
}
