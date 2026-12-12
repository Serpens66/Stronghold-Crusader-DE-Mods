using SHCDESE.API;
using SHCDESE.Interop;

namespace Pathfinding.UnitCommands
{
    // Route graph executor outside command admission (WEG-05): the landing replan after a slotless
    // climb and ordinary AI moves over slotless ladders. See UnitCommandPathRuntime.RouteGraph.cs.
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // A single unit's native move (UnitMoveHere) that no command admission already decided:
        //  - the landing replan after a private climb (see the class comment): any first stage;
        //  - an ordinary AI move (named exception NonPlayerCommand for group admission): with the portal
        //    table empty, native E2610 no longer sees ladders that Vanilla registered as portals, so an
        //    AI unit whose target lies behind a ladder takes the same Ladder edge (alliance rule of the
        //    graph). Only a ladder first stage is applied; moat-only AI routes keep their existing handling.
        // Simulation context only. Dry continuations and unreachable targets keep the native call unchanged.
        private bool TryApplyRouteGraphReplan(SHCDESE.EventAPI.Units.UnitMoveHereEventArgs args,
            out SlotlessLadderApproach route, out PlanScope stagePlan)
        {
            route = null; stagePlan = null;
            SlotlessLadderRuntime ladders = SlotlessLadderCandidate.Runtime;
            if (ladders == null || args.SkipOriginalFunction || !ManualCommandsEnabled || !ladders.HasActiveLadders ||
                !APIShared.UnitAccess.TryGetById(args.UnitId, out GameUnit* unit, out _) || unit == null ||
                !APIShared.UnitAccess.IsReallyAlive(unit) ||
                (uint)args.TileX >= MapWidth || (uint)args.TileY >= MapWidth)
                return false;
            bool landing = ladders.IsLandingReplan(args.UnitId, args.TileX, args.TileY, out _);
            if (!landing && (GetCurrentUnitMoveFrame() != null || APIShared.GameModes.GameModeHelper.IsMapEditor() ||
                !GamePlayerManagerAPI.Instance.IsAIPlayer(unit->r_ControllableForPlayerId) || !CanClimbSlotlessLadders(unit)))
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
                return false;
            int remaining = GroupCommandRules.MemberMoatRouteBudget;
            bool refreshed = false;
            if (ClassifyMemberRoute(unit, args.UnitId, player, args.TileX, args.TileY, cursor: false, fullField: false,
                    ref remaining, ref refreshed, null, out PlanScope moatPlan, out route) != ManualRegionAdmission.Reachable)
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
