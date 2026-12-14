using System;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private PlacementUnit CreateDryRallyUnstackUnit(IntPtr manager, int id)
        {
            if (manager != (IntPtr)nativeUnitManager || nativeExecutingUnitId == null || *nativeExecutingUnitId != id ||
                SlotlessLadderCandidate.Runtime?.HasActiveLadders != true ||
                !APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) ||
                !APIShared.UnitAccess.IsReallyAlive(unit)) return null;
            var tiles = GameTileManagerAPI.Instance;
            int current = (int)unit->r_CurrentPositionTileId;
            int x = unit->r_CurrentTilePositionX, y = unit->r_CurrentTilePositionY;
            int orderX = unit->r_AttackMoveToTargetTileX, orderY = unit->r_AttackMoveToTargetTileY;
            if ((uint)x >= MapWidth || (uint)y >= MapWidth || current != tiles.GetTileId(x, y) ||
                (uint)orderX >= MapWidth || (uint)orderY >= MapWidth || !IsLadderRallyGround(current) ||
                !IsOccupiedByOtherLivingUnit(current, id) || !CanClimbSlotlessLadders(unit)) return null;
            int requested = tiles.GetTileId(orderX, orderY);
            int component = unchecked((short)pathRegionGrid[current]);
            if (component <= 0 || !IsLadderRallyGround(requested) || pathRegionGrid[requested] != pathRegionGrid[current])
                return null;
            return new PlacementUnit { Id = id, Global = unit->r_GlobalId, Player = unit->r_ControllableForPlayerId,
                X = x, Y = y, Epoch = mapEpoch, Tick = CaptureCurrentGameTick(), DryRegion = component };
        }

        private void KeepDryRallyUnstackOnGround(PlacementUnit scope, IntPtr manager, int x, int y)
        {
            // F03C0 has returned its native output triple. Only intercept an actual
            // recovery from the dry foot component to the crest of a managed or borrowed ladder.
            int* output = (int*)((byte*)manager + 0x44);
            int proposed = output[2];
            if (!IsValidTileId(proposed) || (tileFlags[proposed] & (uint)TilePropertyFlag.IsWall) == 0 ||
                SlotlessLadderCandidate.Runtime?.HasRallyAscent(scope.Player, scope.DryRegion,
                    unchecked((short)pathRegionGrid[proposed])) != true) return;

            output[0] = output[1] = output[2] = 0;
            if (movementTargetAvailability[y * MapWidth + x] == 0) return;
            const int inspectionBudget = 24;
            Traversal.RefreshPlacementGateAccess(scope.Player);
            var candidates = FormationRuntime.CaptureGroundSlots(x, y, inspectionBudget, 1, false,
                movementTargetAvailability, IsLadderRallyGround, inspectionBudget,
                (from, to, direction) => Traversal.IsDryRallyEdge(scope.Player, from, to, direction));
            int current = y * MapWidth + x;
            foreach (var candidate in candidates)
            {
                int cell = candidate.Y * MapWidth + candidate.X;
                if (cell == current || !IsLadderRallyGround(candidate.TileId) ||
                    IsForbiddenMoveDestination(scope.Player, candidate.X, candidate.Y) ||
                    nativePlaceReservations[candidate.TileId] != 0 || IsOccupiedByOtherLivingUnit(candidate.TileId, scope.Id) ||
                    !idleReservedCells.Add(cell)) continue;
                scope.Cell = cell;
                output[0] = candidate.X;
                output[1] = candidate.Y;
                output[2] = candidate.TileId;
                return;
            }
        }
    }
}
