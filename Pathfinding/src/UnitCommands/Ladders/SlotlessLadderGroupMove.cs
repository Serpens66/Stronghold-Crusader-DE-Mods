using System.Collections.Generic;
using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;

namespace Pathfinding.UnitCommands
{
    // WEG-05 for native group moves (user decision 12.12.2026: "without improved manual commands the group handling
    // stays native like Vanilla; the ladder edge replaces exactly the native portal query").
    //
    // Vanilla (FBCB9319, PORTAL_TABLE.md "Group move leader query"): 0x11B520 decides a whole group move by its
    // leader before any member write. Outside the moat and Assassin branches, with leader PCL != target PCL, it
    // calls 0xE2610(player = tribe+0x2C, leader PCL, target PCL, mode 0x117C70) at 0x11B755. Zero takes the
    // E9D90/E9FF0 fallback, which rejects the order (return 0) here; nonzero goes to 0xDF720(leader, leader PCL,
    // next) at 0x11B7C7, whose zero also rejects. Only after both does 11B520 flood the target, assign slots and
    // call 0x196280 per member, where each member asks its own portal query. A native ladder lets 0xE2610's
    // phase 2 (mode != 0, team-admitted type-1 records) and 0xDF720 (A/B pair, unit class) accept the leader.
    //
    // Slotless ladders have no record, so AI tribes, non-player orders and player groups without the member rule
    // were rejected up front (SHCDE-SE "IssueMoveHereCommand ... Result: 0"). This answers exactly that leader query
    // (return 0x11B75A) when the route graph lets the leader reach the target over a ladder edge, the same decision
    // the leader's own 196280 later takes in TryApplyRouteGraphReplan. The answer is the target PCL with
    // path manager +0xC0 = 0 (E2610 phase-1 form): 0xDF720 then returns its sentinel 200 at 0xDF75D without writes,
    // and 11B520 continues on its stock path up to its admission flood check (TryAdmitLadderFloodMembers). Each member's ladder stage is chosen per member by the route-graph
    // replan in 196280 (Vanilla's per-unit portal query); a member without a route fails natively, as in Vanilla.
    // Orders the member rule owns (GRP-01) keep its decision. Simulation state only (MP deterministic).
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private const int GroupLeaderPortalQueryReturn = 0x11B75A;
        private const int PathManagerPortalPhaseOffset = 0xC0;

        // The 11B520 invocation in progress on this thread (Begin/EndManualGroupAdmission, balanced per event pair).
        private struct TribeMoveFrame
        {
            internal TribeIssueOrderMoveHereEventArgs Arguments;
            internal bool LeaderAdmittedByLadder;
            internal int OverriddenFloodStamp;
        }

        [System.ThreadStatic] private static Stack<TribeMoveFrame> tribeMoveFrames;
        [System.ThreadStatic] private static TribeMoveFrame tribeMoveFrame;
        private static TribeIssueOrderMoveHereEventArgs CurrentTribeMove => tribeMoveFrame.Arguments;

        private static void EnterTribeMoveFrame(TribeIssueOrderMoveHereEventArgs args)
        {
            (tribeMoveFrames ??= new Stack<TribeMoveFrame>()).Push(tribeMoveFrame);
            tribeMoveFrame = new TribeMoveFrame { Arguments = args };
        }

        private static void LeaveTribeMoveFrame()
        {
            tribeMoveFrame = tribeMoveFrames?.Count > 0 ? tribeMoveFrames.Pop() : default;
        }

        private static void ResetTribeMoveFrames()
        {
            tribeMoveFrames?.Clear();
            tribeMoveFrame = default;
        }

        // Call on the Unity thread during LibraryLoaded; the ladder owner enables it with the runtime.
        internal bool TryBindSlotlessLadderGroupMove(out PclReachabilityRegistration registration, out string reason) =>
            PclReachabilityBroker.TryRegister(PathfindingPlugin.PluginGuid, "slotless-ladder-group-move", 2,
                PclReachabilityScope.AllQueries,
                (in PclReachabilityResult query) => AnswerGroupLeaderLadderQuery(in query),
                out registration, out reason);

        [System.ThreadStatic] internal static OutpostFrame CurrentOutpost;
        internal struct OutpostFrame
        {
            internal int Tribe, From, To;
            internal bool Connected;
        }

        // 30620 only. Both DA020 ring walks and the final 3E650 check use mode zero.
        // Leave selection, priorities, the actual member flood and all other callers alone.
        private int? AnswerOutpostQuery(in PclReachabilityResult query)
        {
            ref var frame = ref CurrentOutpost;
            var ladder = SlotlessLadderCandidate.Runtime;
            if (query.Mode != 0 || query.OriginalResult != 0 || query.CurrentResult != 0 ||
                query.Manager != nativePathManager || query.FirstComponent <= 0 || query.SecondComponent <= 0 ||
                query.FirstComponent == query.SecondComponent || ladder == null || !ladder.HasActiveLadders ||
                !CanDispatchSlotlessLadders || !CanCorrectGroupFlood || !CanUseVanillaRegionRejection() ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(frame.Tribe, out GameTribe* tribe) || tribe == null ||
                tribe->r_PlayerIdOwner != query.Player ||
                !APIShared.UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* leader, out _) ||
                leader == null || !APIShared.UnitAccess.IsReallyAlive(leader) || leader->r_TribeId != frame.Tribe ||
                leader->r_ControllableForPlayerId != query.Player || !CanClimbSlotlessLadders(leader) ||
                CanUseAssassinClimb(leader) || !IsValidTileId((int)leader->r_CurrentPositionTileId) ||
                unchecked((short)pathRegionGrid[(int)leader->r_CurrentPositionTileId]) != query.FirstComponent)
                return null;

            // Adjacent candidates normally share a component. Never cache across updates.
            if (frame.From != query.FirstComponent || frame.To != query.SecondComponent)
            {
                bool reachable = HasAiLadderPath(ladder, query.Player, query.FirstComponent, query.SecondComponent);
                frame.From = query.FirstComponent;
                frame.To = query.SecondComponent;
                frame.Connected = reachable;
            }
            return frame.Connected ? (int?)query.SecondComponent : null;
        }

        private int? AnswerGroupLeaderLadderQuery(in PclReachabilityResult query)
        {
            if (!disposed && CurrentOutpost.Tribe > 0 && (query.NativeReturnRva == 0x3E6AE ||
                (activeAttackCommand == null && (query.NativeReturnRva == 0xDA1FE || query.NativeReturnRva == 0xDA481))))
                return AnswerOutpostQuery(in query);
            if (disposed || query.NativeReturnRva != GroupLeaderPortalQueryReturn) return null;
            int? answer = DecideGroupLeaderLadderQuery(in query, out string reason);
            int player = query.Player, source = query.FirstComponent, destination = query.SecondComponent, mode = query.Mode;
            int original = query.OriginalResult, current = query.CurrentResult;
            Shared.DevDiag.Log(() => $"LADDER_GROUP_LEADER_QUERY player={player} pcl={source}->{destination} mode={mode} " +
                $"original={original} current={current} answer={(answer?.ToString() ?? "none")} reason={reason}");
            return answer;
        }

        private int? DecideGroupLeaderLadderQuery(in PclReachabilityResult query, out string reason)
        {
            // Phase 2 admits type-1 records only for mode != 0 (0xE26DD..0xE26EB).
            reason = "query";
            if (query.OriginalResult != 0 || query.CurrentResult != 0 || query.Manager != nativePathManager || query.Mode == 0 ||
                query.FirstComponent <= 0 || query.SecondComponent <= 0 || query.FirstComponent == query.SecondComponent)
                return null;
            TribeIssueOrderMoveHereEventArgs args = CurrentTribeMove;
            SlotlessLadderRuntime ladders = SlotlessLadderCandidate.Runtime;
            reason = "frame";
            if (args == null || args.SkipOriginalFunction || ladders == null || !settings.EnableMod || !CanCorrectGroupFlood ||
                !ladders.HasActiveLadders || (uint)args.TileX >= MapWidth || (uint)args.TileY >= MapWidth)
                return null;
            reason = "rule-owned";
            if (IsRuleOwnedGroupMove(args)) return null;
            reason = "tribe-or-leader";
            if (!GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                tribe->r_PlayerIdOwner != query.Player ||
                !APIShared.UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* leader, out _) || leader == null ||
                !APIShared.UnitAccess.IsReallyAlive(leader) || leader->r_TribeId != args.TribeId)
                return null;
            // The query's components are the leader's current tile and the order's target (11B520's own reads).
            var tiles = GameTileManagerAPI.Instance;
            int target = tiles.GetTileId(args.TileX, args.TileY);
            reason = "components";
            if ((uint)leader->r_CurrentTilePositionX >= MapWidth || (uint)leader->r_CurrentTilePositionY >= MapWidth) return null;
            int start = tiles.GetTileId(leader->r_CurrentTilePositionX, leader->r_CurrentTilePositionY);
            if (!IsValidTileId(target) || !IsValidTileId(start) ||
                unchecked((short)pathRegionGrid[target]) != query.SecondComponent ||
                unchecked((short)pathRegionGrid[start]) != query.FirstComponent)
                return null;
            // Same unit filter as the per-unit replan (TryApplyRouteGraphReplan); climbing Assassins keep their core.
            reason = "unit-class";
            if (!CanClimbSlotlessLadders(leader) || CanUseAssassinClimb(leader)) return null;
            int remaining = GroupCommandRules.MemberMoatRouteBudget;
            bool refreshed = false;
            ManualRegionAdmission result = ClassifyMemberRoute(leader, tribe->r_LeaderUnitId, leader->r_ControllableForPlayerId,
                args.TileX, args.TileY, cursor: false, fullField: false, ref remaining, ref refreshed, null, out _,
                out SlotlessLadderApproach route);
            reason = "route-" + result + (route == null ? "-noladder" : "");
            if (result != ManualRegionAdmission.Reachable || route == null) return null;
            *(int*)((byte*)query.Manager + PathManagerPortalPhaseOffset) = 0;
            tribeMoveFrame.LeaderAdmittedByLadder = true;
            reason = "ladder";
            return query.SecondComponent;
        }

        // 0x124740 in the same 11B520 call (FBCB9319, MANUAL_GROUP_ADMISSION.md "Admission flood"): 11B520 floods
        // from the target with 0xDA590 and repeats it with a growing budget while an active member stands on an
        // unstamped tile; at the cap it floods target -> leader (budget 100,000) and returns 0 if that fails.
        // A native ladder joins the components for that ground flood, a slotless ladder cannot, so every group
        // across a slotless ladder failed here after the leader query above admitted it (Result 0, run 027).
        // Members outside the target's component count as reached, as the flood across a native ladder reaches
        // them; members inside it keep Vanilla's growing flood. Each member's own 196280 then takes its ladder
        // stage or fails natively (TryApplyRouteGraphReplan), as Vanilla's per-unit portal query would.
        // The successful bypass uses the corrected 119EE0 writer for unstamped members. Slots come from
        // 0xE1D30 over this first flood, bounded to its tail (BoundCurrentGroupFloodSlot). Simulation state only.
        // Without the bound's audited contract the group is not admitted (Vanilla's rejection).
        private bool TryAdmitLadderFloodMembers(System.IntPtr tribeManager, int tribeId, int stamp)
        {
            TribeIssueOrderMoveHereEventArgs args = CurrentTribeMove;
            if (args == null || !tribeMoveFrame.LeaderAdmittedByLadder || args.TribeId != tribeId || !CanCorrectGroupFlood ||
                !exactFloodMembership ||
                !ladderFloodSlotBound ||
                floodStamps == null || tribeManager != nativeTribeManager || (uint)args.TileX >= MapWidth || (uint)args.TileY >= MapWidth)
                return false;
            int target = GameTileManagerAPI.Instance.GetTileId(args.TileX, args.TileY);
            if (!IsValidTileId(target)) return false;
            short targetRegion = unchecked((short)pathRegionGrid[target]);
            bool admitted = TribeFloodMembership.Check((byte*)tribeManager.ToPointer() + (long)tribeId * TribeFloodMembership.TribeStride,
                nativeUnitManager, floodStamps, stamp, pathRegionGrid, MapWidth * MapWidth, targetRegion) != 0;
            Shared.DevDiag.Log(() => $"LADDER_GROUP_FLOOD tribe={tribeId} target=({args.TileX},{args.TileY}) region={targetRegion} admitted={admitted}");
            return admitted;
        }

        // Set at library load when LadderFloodSlotBound.ContractMatches the unmodified image.
        internal bool ladderFloodSlotBound;

        // E1D30 serves 11B520 only. The command frame and the live queue's anchor qualify the
        // current flood. The original selector picks the slot; only a stale result is replaced.
        partial void BoundCurrentGroupFloodSlot(System.IntPtr manager, int x, int y)
        {
            TribeIssueOrderMoveHereEventArgs args = CurrentTribeMove;
            if (!ladderFloodSlotBound || disposed || !settings.EnableMod || nativeManualProbe || args == null ||
                manager != nativePathManager || nativeTribeManager == System.IntPtr.Zero || nativeRowLookup == null ||
                args.TileX != x || args.TileY != y ||
                !LadderFloodSlotBound.MatchesAnchor((byte*)manager, nativeRowLookup, MapWidth, x, y))
                return;
            if (LadderFloodSlotBound.Apply((byte*)manager, (byte*)nativeTribeManager, nativeRowLookup, MapWidth, out _))
                Shared.DevDiag.Log(() => $"GROUP_FLOOD_SLOT_BOUND tribe={args.TribeId} target=({x},{y})");
        }

        // GRP-01: a move the member rule decided (improved manual commands on, supported batch of this very order).
        private bool IsRuleOwnedGroupMove(TribeIssueOrderMoveHereEventArgs args)
        {
            ManualRegionAdmissionBatch batch = manualAdmission;
            return ManualCommandsEnabled && batch?.Supported == true && ReferenceEquals(batch.NativeArguments, args);
        }
    }
}
