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
            if (manager != (IntPtr)nativeUnitManager ||
                !APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) ||
                !APIShared.UnitAccess.IsReallyAlive(unit)) return null;
            if (SlotlessLadderCandidate.Runtime?.HasActiveLadders != true &&
                unit->r_AI_LastIssuedTribeCommand != (ushort)TribeAICommand.MoveHerePosition) return null;
            var tiles = GameTileManagerAPI.Instance;
            int current = (int)unit->r_CurrentPositionTileId;
            int x = unit->r_CurrentTilePositionX, y = unit->r_CurrentTilePositionY;
            int orderX = unit->r_AttackMoveToTargetTileX, orderY = unit->r_AttackMoveToTargetTileY;
            if ((uint)x >= MapWidth || (uint)y >= MapWidth || current != tiles.GetTileId(x, y) ||
                (uint)orderX >= MapWidth || (uint)orderY >= MapWidth || !IsLadderRallyGround(current) ||
                tiles.GetTileUnitId(current) == id) return null;
            // Vanilla 181890 may send a stopped ground member onto a nearby wall
            // via F03C0, even when the group climbed without any ladder. Use live
            // order data so save/load and a later order need no extra state.
            bool climbingMove = unit->r_AI_LastIssuedTribeCommand == (ushort)TribeAICommand.MoveHerePosition &&
                CanUseAssassinClimb(unit) && ManualCommandOwner.Is(unit->r_ControllableForPlayerId) &&
                GameTribeManagerAPI.Instance.TryGetTribeById(unit->r_TribeId, out var tribe) &&
                tribe != null && tribe->r_UnitsInGroup > 1 && tribe->r_PlayerIdOwner == unit->r_ControllableForPlayerId;
            if (!climbingMove && !CanClimbSlotlessLadders(unit)) return null;
            int requested = tiles.GetTileId(orderX, orderY);
            int component = unchecked((short)pathRegionGrid[current]);
            if (component <= 0 || !IsLadderRallyGround(requested) || pathRegionGrid[requested] != pathRegionGrid[current])
                return null;
            return new PlacementUnit { Id = id, Global = unit->r_GlobalId, Player = unit->r_ControllableForPlayerId,
                X = x, Y = y, Epoch = mapEpoch, Tick = CaptureCurrentGameTick(), DryRegion = component, ClimbingGroundMove = climbingMove };
        }

        private void KeepDryRallyUnstackOnGround(PlacementUnit scope, IntPtr manager, int x, int y)
        {
            // The matching F03C0 call already proves native collision recovery. Its flood checks
            // building membership, so it can also propose unoccupied ground beyond a ladder.
            int* output = (int*)((byte*)manager + 0x44);
            int proposed = output[2];
            if (proposed == 0 || !IsValidTileId(proposed) ||
                (IsLadderRallyGround(proposed) && pathRegionGrid[proposed] == scope.DryRegion) ||
                (!scope.ClimbingGroundMove && SlotlessLadderCandidate.Runtime?.HasRallyAscent(scope.Player, scope.DryRegion) != true)) return;

            output[0] = output[1] = output[2] = 0;
            if (movementTargetAvailability[y * MapWidth + x] == 0) return;
            Traversal.RefreshPlacementGateAccess(scope.Player);
            // The first 24 tiles can all be occupied in a full formation. Search
            // through them, stopping as soon as one legal free slot is found.
            var candidates = FormationRuntime.CaptureGroundSlots(x, y, 1, 1, false,
                movementTargetAvailability, tile => IsLadderRallyGround(tile) && pathRegionGrid[tile] == scope.DryRegion,
                FormationSlotSearchLimit, (from, to, direction) => Traversal.IsDryRallyEdge(scope.Player, from, to, direction),
                (tile, cx, cy) => (cx != x || cy != y) && !IsForbiddenMoveDestination(scope.Player, cx, cy) &&
                    nativePlaceReservations[tile] == 0 && !IsOccupiedByOtherLivingUnit(tile, scope.Id) &&
                    !idleReservedCells.Contains(cy * MapWidth + cx));
            foreach (var candidate in candidates)
            {
                int cell = candidate.Y * MapWidth + candidate.X;
                if (!idleReservedCells.Add(cell)) continue;
                scope.Cell = cell;
                output[0] = candidate.X;
                output[1] = candidate.Y;
                output[2] = candidate.TileId;
                return;
            }
        }
    }
}
