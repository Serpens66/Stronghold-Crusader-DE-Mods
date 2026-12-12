using APIShared;
using APIShared.Internal;
using SHCDESE.API;
using SHCDESE.Interop;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // The B70C0 dry tile-pair callback supplies the actual approach tile only
        // after Vanilla checked the footprint perimeter, height and component.
        private bool TryOfferSlotlessBuildingAttackCursor(BuildingCursorConnectivityScope scope,
            GameUnit* unit, int routeStart, int approachTile)
        {
            var ladder = SlotlessLadderCandidate.Runtime;
            if (ladder == null || nativeManualProbe || !UnitAccess.IsReallyAlive(unit) || unit->r_UnitHover == 0 ||
                manualGroundCommandMode?.Read() != GroundMovePreviewEligibility.OrdinaryMoveCommandMode)
                return false;

            var cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
            if (cursor == null || cursor->r_HoverOverBuildingId != (uint)scope.BuildingId ||
                !TryValidateHostileBuildingTarget(scope.BuildingId, scope.BuildingGlobalId, scope.PlayerId, out _))
                return false;

            if (IsCompletedMoatTile(routeStart) || IsCompletedMoatTile(approachTile))
                return false;

            int source = unchecked((short)pathRegionGrid[routeStart]);
            int destination = unchecked((short)pathRegionGrid[approachTile]);
            // The route may begin at the unit's reserved next tile. TryOfferCursor
            // revalidates this component against its actual current position.
            return source > 0 && destination > 0 && source != destination &&
                ladder.TryOfferCursor(scope.UnitId, approachTile, source, destination);
        }
    }
}
