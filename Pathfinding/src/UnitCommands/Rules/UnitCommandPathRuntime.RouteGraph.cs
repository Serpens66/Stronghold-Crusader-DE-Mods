using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    // Anforderungen WEG-05: one route graph for every obstacle. Edge kinds: Dry (native direction
    // byte; stairs, Keep, siege tower and open gates through the existing traversal words), Moat
    // (own/allied completed moat, height rule only on moat edges, G16) and Ladder (installed slotless
    // ladders, both directions). The assassin climb stays in its own core. The Fast field
    // (FriendlyMoatTraversalProvider.ClassifyManualRoute) is the only search over this graph; it
    // returns the member's first stage and the executor publishes only that stage:
    //   - no ladder: the whole route (a wet route is published like every friendly moat route; a dry
    //     one is left to the normal movement path and all other Pathfinding features);
    //   - a ladder: the stage to its entry (wet: published moat route; dry: normal movement path) and
    //     the SlotlessLadderRuntime approach that climbs once the member stands on the entry.
    // After the climb 0x19AB10 replans natively to the stored final target (196280 at 0x19B156); the
    // landing replan below asks the same search again from the landing tile. No chain state is kept,
    // so no code depends on the order of moat, ladder, gate or stair on a route.
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // F4630's bound of registrations per ladder, kept by the private records (SlotlessLadderRuntime).
        internal const int SlotlessLadderCapacity = 50;
        // DF720 ranks ladders by distance + 8 per registered participant. The edge cost uses the same
        // unit: 8 for the climb itself (it occupies the ladder like one participant) plus 8 per current
        // participant, so the graph prefers a nearby free ladder exactly as native ranks them.
        internal const int SlotlessLadderParticipantCost = 8;
        internal static int SlotlessLadderEdgeCost(int participants) =>
            SlotlessLadderParticipantCost * (1 + Math.Max(0, participants));

        // Per command (click admission, formation preview): ladders members already took in dispatch
        // order. A ladder whose live and pending participants reach the capacity is excluded for the
        // following members, whose field then routes around it (SlotlessLadder skips full ladders the same way).
        internal sealed class RouteLadderLoad
        {
            private readonly Dictionary<int, int> pending = new Dictionary<int, int>();
            internal readonly List<int> Full = new List<int>();
            internal int Pending(int ladder) => pending.TryGetValue(ladder, out int count) ? count : 0;
            internal void Add(int ladder) => pending[ladder] = Pending(ladder) + 1;
        }

        // Portal classes of field keys: 1 = every ladder; (index + 1) << 1 | 1 = every ladder except one
        // registered exclusion set. Both threads (simulation, local UI) register, hence the lock.
        private readonly object ladderPortalClassLock = new object();
        private readonly List<int[]> ladderPortalExclusions = new List<int[]>();

        internal bool CanClimbSlotlessLadders(GameUnit* unit) =>
            SlotlessLadderCandidate.Runtime?.HasActiveLadders == true &&
            APIShared.Pathfinding.UnitPathTraits.CanTypeUseConnection(APIShared.Pathfinding.UnitPathTraits.GetEffectivePathfindingType(unit->r_GlobalId, unit->r_UnitChimp), PathConnectionClass.LadderClimb);

        private int ResolveLadderPortalClass(List<int> excluded)
        {
            if (excluded == null || excluded.Count == 0) return 1;
            int[] set = excluded.ToArray();
            Array.Sort(set);
            lock (ladderPortalClassLock)
            {
                for (int i = 0; i < ladderPortalExclusions.Count; i++)
                    if (((ReadOnlySpan<int>)ladderPortalExclusions[i]).SequenceEqual(set)) return (i + 1) << 1 | 1;
                // Bounded; a recycled class only changes the edge set a field is (re)built with.
                if (ladderPortalExclusions.Count >= 64) ladderPortalExclusions.Clear();
                ladderPortalExclusions.Add(set);
                return ladderPortalExclusions.Count << 1 | 1;
            }
        }

        internal int[] GetLadderPortalExclusions(int portalClass)
        {
            int index = (portalClass >> 1) - 1;
            if (index < 0) return null;
            lock (ladderPortalClassLock) return index < ladderPortalExclusions.Count ? ladderPortalExclusions[index] : null;
        }

        // One member's route over the graph from its native movement start to (x, y). Reachable:
        // moatPlan holds a moat route to the target (no ladder), or ladder holds the ladder approach whose
        // first stage (ladder.Stage) is either null (dry, normal movement path) or a published moat route.
        // Unknown and Excluded as in ClassifyManualRoute. cursor: local UI pool and no simulation reads.
        internal ManualRegionAdmission ClassifyMemberRoute(GameUnit* unit, int id, int player, int x, int y, bool cursor,
            bool fullField, ref int remaining, ref bool refreshed, RouteLadderLoad load,
            out PlanScope moatPlan, out SlotlessLadderApproach ladder)
        {
            moatPlan = null; ladder = null;
            bool moat = TraversalEnabled && CanDigMoat(unit);
            bool ladders = CanClimbSlotlessLadders(unit);
            if (Traversal == null || (!moat && !ladders)) return ManualRegionAdmission.Unknown;
            List<int> full = load?.Full;
            // At most one retry per ladder a previous member filled (bounded by the installed ladders).
            for (int attempt = 0; attempt <= SlotlessLadderCapacity; attempt++)
            {
                var plan = new PlanScope(id, x, y) { PlayerId = player, UnitGlobalId = unit->r_GlobalId, IdentityBound = true };
                int portals = ladders ? ResolveLadderPortalClass(full) : 0;
                ManualRegionAdmission result = Traversal.ClassifyManualRoute(plan, unit, moat, portals, ref remaining, ref refreshed,
                    cursor, fullField, out ManualRouteStage stage);
                if (result != ManualRegionAdmission.Reachable) return result;
                if (!stage.Ladder) { moatPlan = plan; return result; }
                SlotlessLadderRuntime runtime = SlotlessLadderCandidate.Runtime;
                var tiles = GameTileManagerAPI.Instance;
                int entry = tiles.GetTileId(stage.EntryX, stage.EntryY), exit = tiles.GetTileId(stage.ExitX, stage.ExitY);
                if (runtime == null || !IsValidTileId(entry) || !IsValidTileId(exit)) return ManualRegionAdmission.Unknown;
                // G15: the field names the component pair the route crosses; which ladder of that pair the
                // member takes follows DF720's rule including the earlier members of this command.
                Func<int, int> pending = load == null ? (Func<int, int>)null : load.Pending;
                if (!runtime.TrySelectLadder(id, unchecked((short)pathRegionGrid[entry]), unchecked((short)pathRegionGrid[exit]),
                        pending, out int chosen, out int chosenEntry))
                {
                    // Every ladder of the pair is full for this command: route around the field's ladder.
                    if (load == null || load.Full.Contains(stage.LadderId)) return ManualRegionAdmission.Unknown;
                    load.Full.Add(stage.LadderId);
                    continue;
                }
                PlanScope stagePlan = stage.StagePlan;
                if (chosen != stage.LadderId &&
                    !TryRouteToLadderEntry(unit, id, player, chosenEntry, moat, cursor, fullField, ref remaining, ref refreshed, out stagePlan))
                {
                    // The DF720 choice is not reachable as a first stage of this member: keep the field's ladder.
                    chosen = stage.LadderId; chosenEntry = entry; stagePlan = stage.StagePlan;
                }
                if (!runtime.TryCreateApproach(id, chosen, chosenEntry, x, y, cursor, out SlotlessLadderApproach approach))
                    return ManualRegionAdmission.Unknown;
                // A dry first stage runs on the normal movement path; native must reach the entry itself
                // (same component, or E2610 over gates with the member's own route mode).
                if (stagePlan == null && !CanWalkDryToLadderEntry(unit, player, chosenEntry)) return ManualRegionAdmission.Unknown;
                approach.Stage = stagePlan;
                approach.AuditedDryEntry = stagePlan == null && chosen == stage.LadderId && chosenEntry == entry;
                if ((!cursor || fullField) && !approach.AuditedDryEntry && stage.StagePlan == null &&
                    (fullField || manualPlayerMove.GroupArguments != null || manualAdmission?.FormationOrder == true) &&
                    IsLadderWallOverflowTarget(tiles.GetTileId(x, y)) &&
                    runtime.TryCreateApproach(id, stage.LadderId, entry, x, y, cursor, out var audited))
                    approach.AuditedRallyApproach = audited;
                load?.Add(chosen);
                ladder = approach;
                return result;
            }
            return ManualRegionAdmission.Unknown;
        }

        // First stage to another ladder entry of the same component pair: dry when native walks there
        // itself, otherwise the member's moat route (tile edges only, same field kind as any moat route).
        private bool TryRouteToLadderEntry(GameUnit* unit, int id, int player, int entry, bool moat, bool cursor, bool fullField,
            ref int remaining, ref bool refreshed, out PlanScope stagePlan)
        {
            stagePlan = null;
            if (CanWalkDryToLadderEntry(unit, player, entry)) return true;
            if (!moat) return false;
            var position = GameTileManagerAPI.Instance.GetTileVectorFromId(entry);
            var plan = new PlanScope(id, position.X, position.Y) { PlayerId = player, UnitGlobalId = unit->r_GlobalId, IdentityBound = true };
            if (Traversal.ClassifyManualRoute(plan, unit, true, 0, ref remaining, ref refreshed, cursor, fullField,
                    out ManualRouteStage stage) != ManualRegionAdmission.Reachable || stage.Ladder) return false;
            GetNativeMovementStart(unit, out int sx, out int sy);
            plan.RouteStartX = sx; plan.RouteStartY = sy; plan.ExactRouteEndpoints = true;
            stagePlan = plan;
            return true;
        }

        private bool CanWalkDryToLadderEntry(GameUnit* unit, int player, int entry)
        {
            GetNativeMovementStart(unit, out int sx, out int sy);
            if ((uint)sx >= MapWidth || (uint)sy >= MapWidth || !IsValidTileId(entry)) return false;
            int start = GameTileManagerAPI.Instance.GetTileId(sx, sy);
            if (!IsValidTileId(start)) return false;
            int source = unchecked((short)pathRegionGrid[start]), destination = unchecked((short)pathRegionGrid[entry]);
            if (source <= 0 || destination <= 0) return false;
            if (source == destination) return true;
            return originalRegionPairReachability != null && nativePathManager != IntPtr.Zero &&
                QueryGroupRegionPreservingState(player, source, destination,
                    SlotlessLadderCandidate.Runtime?.HasBorrowedPortals == true ? 0 : unchecked((short)unit->r_PathConnectionMode)) != 0;
        }
    }
}
