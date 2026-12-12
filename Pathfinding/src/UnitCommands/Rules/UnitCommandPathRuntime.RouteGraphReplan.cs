using SHCDESE.API;
using SHCDESE.Interop;

namespace Pathfinding.UnitCommands
{
    // Route graph executor outside command admission (WEG-05): the landing replan after a slotless
    // climb and ordinary AI moves over slotless ladders. See UnitCommandPathRuntime.RouteGraph.cs.
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // A single unit's native move (UnitMoveHere) that no mod decision already covers (user decision 12.12.2026:
        // slotless ladders are the base of Pathfinding, independent of the improved manual commands):
        //  - the landing replan after a private climb (see the class comment): any first stage;
        //  - every other native move of a ladder-capable unit: player moves without the member rule (Vanilla group
        //    handling), AI moves, internal replans. Vanilla would ask its portal table in 196280 (E2610 phase 2,
        //    DF720) for exactly this unit; the table is empty now, so the Ladder edge replaces that per-unit portal
        //    query. Only a ladder first stage is applied; moat-only routes keep their existing handling.
        // Not for members the member rule already decided (current admission batch, rule attack routes) and not for
        // climbing Assassins (own core). Simulation context only. Dry continuations and unreachable targets keep
        // the native call unchanged.
        private bool TryApplyRouteGraphReplan(SHCDESE.EventAPI.Units.UnitMoveHereEventArgs args,
            out SlotlessLadderApproach route, out PlanScope stagePlan)
        {
            route = null; stagePlan = null;
            SlotlessLadderRuntime ladders = SlotlessLadderCandidate.Runtime;
            if (ladders == null || args.SkipOriginalFunction || !settings.EnableMod || !ladders.HasActiveLadders ||
                !APIShared.UnitAccess.TryGetById(args.UnitId, out GameUnit* unit, out _) || unit == null ||
                !APIShared.UnitAccess.IsReallyAlive(unit) ||
                (uint)args.TileX >= MapWidth || (uint)args.TileY >= MapWidth)
                return false;
            bool landing = ladders.IsLandingReplan(args.UnitId, args.TileX, args.TileY, out _);
            if (!landing && (GetCurrentUnitMoveFrame() != null || !CanClimbSlotlessLadders(unit) || CanUseAssassinClimb(unit) ||
                IsRuleDecidedMember(args.UnitId, args.TileX, args.TileY)))
                return false;
            int target = GameTileManagerAPI.Instance.GetTileId(args.TileX, args.TileY);
            GetNativeMovementStart(unit, out int sx, out int sy);
            if (!IsValidTileId(target) || (uint)sx >= MapWidth || (uint)sy >= MapWidth) return false;
            int start = GameTileManagerAPI.Instance.GetTileId(sx, sy);
            int player = unit->r_ControllableForPlayerId;
            int source = IsValidTileId(start) ? unchecked((short)pathRegionGrid[start]) : 0;
            int destination = unchecked((short)pathRegionGrid[target]);
            // Native reaches the target alone: same component, or E2610 over gates.
            if (source > 0 && (source == destination || (originalRegionPairReachability != null &&
                QueryGroupRegionPreservingState(player, source, destination, unchecked((short)unit->r_PathConnectionMode)) != 0)))
            {
                // TEMP_SIM_FREEZE_PROBE: remove with SimFreezeProbe.DevDiag.cs.
                if (landing) Shared.DevDiag.Log(() => $"LANDING_REPLAN unit={args.UnitId} start=({sx},{sy}) pcl={source}->{destination} result=native-reach");
                return false;
            }
            int remaining = GroupCommandRules.MemberMoatRouteBudget;
            bool refreshed = false;
            ManualRegionAdmission classified = ClassifyMemberRoute(unit, args.UnitId, player, args.TileX, args.TileY, cursor: false, fullField: false,
                ref remaining, ref refreshed, null, out PlanScope moatPlan, out route);
            // TEMP_SIM_FREEZE_PROBE: remove with SimFreezeProbe.DevDiag.cs.
            if (landing)
            {
                SlotlessLadderApproach seen = route;
                Shared.DevDiag.Log(() => $"LANDING_REPLAN unit={args.UnitId} start=({sx},{sy}) target=({args.TileX},{args.TileY}) pcl={source}->{destination} " +
                    $"result={classified} ladder={(seen == null ? "none" : $"entry=({seen.EntryX},{seen.EntryY})")} moatPlan={moatPlan != null} remaining={remaining}");
            }
            if (classified != ManualRegionAdmission.Reachable)
                return false;
            if (route != null)
            {
                stagePlan = route.Stage as PlanScope;
                args.TileX = route.EntryX;
                args.TileY = route.EntryY;
                return true;
            }
            if (!landing) return false;
            stagePlan = moatPlan;
            return moatPlan != null;
        }

        // The member rule decided this unit's move in the current command (click, Shift, patrol leg, formation)
        // or its attack contact; its accepted stage stays as admitted.
        private bool IsRuleDecidedMember(int unitId, int x, int y)
        {
            ManualRegionAdmissionBatch batch = manualAdmission;
            if (batch?.Supported == true && batch.CommonEntered && batch.Epoch == mapEpoch && batch.Tick == CaptureCurrentGameTick() &&
                batch.IsMemberDestination(unitId, x, y)) return true;
            AttackCommandScope command = activeAttackCommand;
            return command != null && command.MapEpoch == mapEpoch &&
                (command.ManualUnitAttackRoutes?.ContainsKey(unitId) == true || command.ManualBuildingAttackPlan?.UnitId == unitId);
        }
        // A published first stage of the route graph for this UnitMoveHere (frame.StagePlan): the
        // moat route to a ladder entry, or the landing replan's moat route to the target.
        private static PlanScope FindRouteStagePlan(UnitMoveFrame frame, int unitId, int x, int y) =>
            frame?.StagePlan is PlanScope plan && plan.UnitId == unitId && plan.TargetX == x && plan.TargetY == y ? plan : null;

        // UnitMoveHere calls whose target the route graph redirected to a ladder entry (args object ->
        // final tile, entry). Consumers that bound their own final tile (FormationRuntime's slot) use it to
        // recognize the ladder's first stage of exactly that tile; the climb's landing replan continues there.
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SHCDESE.EventAPI.Units.UnitMoveHereEventArgs, LadderRedirect> ladderRedirects =
            new System.Runtime.CompilerServices.ConditionalWeakTable<SHCDESE.EventAPI.Units.UnitMoveHereEventArgs, LadderRedirect>();
        private sealed class LadderRedirect { internal int TargetX, TargetY, EntryX, EntryY; }

        private void RecordLadderRedirect(SHCDESE.EventAPI.Units.UnitMoveHereEventArgs args, SlotlessLadderApproach route)
        {
            ladderRedirects.Remove(args);
            ladderRedirects.Add(args, new LadderRedirect { TargetX = route.TargetX, TargetY = route.TargetY, EntryX = route.EntryX, EntryY = route.EntryY });
        }

        internal bool IsLadderStageOf(SHCDESE.EventAPI.Units.UnitMoveHereEventArgs args, int targetX, int targetY, out int entryX, out int entryY)
        {
            entryX = entryY = -1;
            if (args == null || !ladderRedirects.TryGetValue(args, out LadderRedirect redirect) ||
                redirect.TargetX != targetX || redirect.TargetY != targetY) return false;
            entryX = redirect.EntryX; entryY = redirect.EntryY;
            return true;
        }    }
}
