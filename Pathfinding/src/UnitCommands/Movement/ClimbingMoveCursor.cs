using APIShared.Pathfinding;
using System.Collections.Generic;
using System.Threading;
using SHCDESE.API;
using SHCDESE.Interop;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private bool WitnessClimbingAction(int id, GameUnit* unit, AttackCursorPairScope scope, out int x, out int y)
        {
            if (!TryReadClimbingLanding(id, unit, out _, out x, out y, cursor: true)) return false;
            if (scope.FallbackKind == CursorPairFallbackKind.BuildingApproach)
                return TryValidateHostileBuildingTarget(scope.BuildingId, scope.BuildingGlobalId, scope.PlayerId, out var building) &&
                    CanReachAfterClimb(id, unit, CreateHudBuildingCursorRule(scope.BuildingId, building).Approaches, true);
            if (scope.FallbackKind == CursorPairFallbackKind.UnitApproach)
                return CanReachAfterClimb(id, unit, CreateContactRule(scope.TargetTileId)?.Contacts, true);
            return CanFinishClimbingMove(id, unit, scope.TargetX, scope.TargetY, x, y, cursor: true);
        }

        private bool TryQualifyClimbingMoveCursor(AttackCursorPairScope template, int[] ids, string token,
            ref MoveRuleQuery query, ref AttackCursorPairScope bound, ref CursorGroupRouteSummary group)
        {
            if (!climbingMoveOrdersReady || !settings.EnableMod || !template.OrdinaryGroundMove ||
                !CanUseVanillaRegionRejection() || IsForbiddenMoveDestination(template.PlayerId, query.X, query.Y))
                return false;
            HashSet<(int Tile, eChimps UnitType, ushort Mode)> checkedLandings = null;
            foreach (int id in ids)
            {
                if (!TryGetLivingControlledCursorUnit(id, template.PlayerId, out GameUnit* unit) ||
                    !CanWitnessGroundMove(unit) ||
                    !TryReadClimbingLanding(id, unit, out _, out int x, out int y, cursor: true) ||
                    !IsMovementSurfaceAllowed(ResolveMovementSurface(unit), query.Tile))
                    continue;

                int landing = GameTileManagerAPI.Instance.GetTileId(x, y);
                checkedLandings ??= new HashSet<(int Tile, eChimps UnitType, ushort Mode)>();
                if (!checkedLandings.Add((landing, unit->r_UnitChimp, unit->r_PathConnectionMode)))
                    continue;

                // Ordinary ground in the landing's component needs only the same-region
                // witness. Other landings use the dry proof/cursor graph, without reserving
                // a ladder. The synchronized click still revalidates the actual climber.
                bool sameGround = !query.StructureTarget && unchecked((short)pathRegionGrid[landing]) == query.TargetRegion &&
                    !IsCompletedMoatTile(landing) && (tileFlags[landing] & CursorSpecialStructureTileFlagMask) == 0;
                if (!sameGround && !CanFinishClimbingMove(id, unit, query.X, query.Y, x, y, cursor: true))
                    continue;

                bool canDig = CanDigMoat(unit);
                bound = CreateCursorScopeForSnapshot(template, new SelectedCursorUnitSnapshot(id, x, y, landing, canDig));
                bound.GroupCursorAuthorized = true;
                bound.GroupSelectionSignature = token;
                group.AllowFallback = true;
                group.LegallyReachableUnits = 1;
                group.RepresentativeUnitId = id;
                group.RepresentativeStartX = x;
                group.RepresentativeStartY = y;
                group.RepresentativeStartTileId = landing;
                group.RepresentativeCanDig = canDig;
                return true;
            }
            return false;
        }
    }

    internal sealed unsafe partial class SlotlessLadderRuntime
    {
        // The cursor may read the live ladder topology, like TryOfferCursor. It does not
        // access the simulation-owned actor ledger. Command staging verifies that ledger.
        internal bool TryReadClimbingCursorExit(uint serial, int exitTile)
        {
            var session = Volatile.Read(ref current);
            if (session?.AcceptingOrders != true) return false;
            foreach (var ladder in session.Ladders.Values)
                if (ladder.NativePortalId == 0 && ladder.Serial == serial &&
                    LadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry))
                    return exitTile == geometry.Foot || exitTile == geometry.Crest;
            return false;
        }
    }
}
