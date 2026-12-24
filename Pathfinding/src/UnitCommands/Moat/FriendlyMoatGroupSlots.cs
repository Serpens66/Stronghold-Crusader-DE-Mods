using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.Interop;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private bool TryPrepareFriendlyMoatGroupSlots(ManualRegionAdmissionBatch batch)
        {
            if (!ManualCommandsEnabled || !TraversalEnabled || !batch.HasMoatMember || batch.HasSlotlessRoutes ||
                batch.AssassinClimbers?.Count > 0 || (!batch.MoatTarget && batch.Reachable < 2)) return false;
            var tiles = GameTileManagerAPI.Instance;
            int anchorTile = tiles.GetTileId(batch.X, batch.Y);
            if (!batch.MoatTarget && ((tileFlags[anchorTile] & CursorSpecialStructureTileFlagMask) != 0 ||
                IsKeepMoveSurface(anchorTile) || IsFortificationRoofDestination(anchorTile))) return false;

            var dry = batch.MoatTarget ? Array.Empty<FormationRuntime.NativeDestination>() :
                FormationRuntime.CaptureGroundSlots(batch.X, batch.Y, batch.Reachable, 1, false,
                    movementTargetAvailability, inspectionLimit: FormationSlotSearchLimit);
            if (dry.Length >= batch.Reachable)
            {
                if (!Array.Exists(dry, slot => IsOccupiedByOtherLivingUnit(slot.TileId, 0))) return false;
                // Occupied tiles can be crossed. Inspect beyond the first candidate
                // prefix so the next unoccupied island tile can still be assigned.
                dry = FormationRuntime.CaptureGroundSlots(batch.X, batch.Y, FormationSlotSearchLimit, 1, false,
                    movementTargetAvailability, inspectionLimit: FormationSlotSearchLimit);
            }

            Traversal.RefreshPlacementGateAccess(batch.Player);
            int anchor = batch.Y * MapWidth + batch.X;
            // A single directed local flood serves the whole command. Keep the existing dry prefix
            // in Vanilla order, followed by water and then the other bank. For a water click use
            // distance from the click for both surfaces, as the existing moat placement does.
            var parents = new Dictionary<int, (int Cell, byte Direction)> { [anchor] = (-1, 0) };
            var flood = new List<int> { anchor };
            var water = new List<int>();
            var outerBank = new List<int>();
            var included = new HashSet<int>();
            foreach (var slot in dry) included.Add(slot.Y * MapWidth + slot.X);
            for (int i = 0; i < flood.Count; i++)
            {
                int cell = flood[i], cx = cell % MapWidth, cy = cell / MapWidth;
                int tile = tiles.GetTileId(cx, cy);
                bool wet = IsCompletedMoatTile(tile);
                if (!included.Contains(cell) && (wet || (movementTargetAvailability[cell] != 0 &&
                    (tileFlags[tile] & CursorSpecialStructureTileFlagMask) == 0)))
                {
                    if (wet || batch.MoatTarget) water.Add(cell);
                    else outerBank.Add(cell);
                }
                for (int step = 0; step < 8 && flood.Count < FormationSlotSearchLimit; step++)
                {
                    int direction = GroupMoatSlotDirections[step];
                    int x = cx + WeightedMoatRoutePlanner.DirectionX[direction];
                    int y = cy + WeightedMoatRoutePlanner.DirectionY[direction];
                    if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                    int next = y * MapWidth + x;
                    if (parents.ContainsKey(next) || !Traversal.IsGroupMoatSlotEdge(batch.Player, cell, next, direction)) continue;
                    parents.Add(next, (cell, (byte)direction));
                    flood.Add(next);
                }
            }
            if (water.Count == 0) return false;
            water.AddRange(outerBank);
            var suffixes = new Dictionary<int, byte[]>();
            var used = new HashSet<int>();
            var rebound = new List<KeyValuePair<int, PlanScope>>();
            var drySuffixes = batch.HasQualifiedMoatRoutes && dry.Length != 0
                ? FormationRuntime.TraceGroundSlotSuffixes(batch.X, batch.Y, Array.ConvertAll(dry, slot => slot.TileId)) : null;
            var routes = batch.MoatRoutes as Dictionary<int, PlanScope>;
            var dryUsed = new bool[dry.Length];
            int firstDry = 0, firstFree = 0;
            HashSet<int> unusedClimbProofs = null;
            if (dry.Length != 0)
            {
                // Reserve dry slots for members that have no water alternative before
                // assigning the remaining slots in native order.
                for (int i = 0; i < batch.Count && firstDry < dry.Length; i++)
                {
                    ref var member = ref batch.Members[i];
                    if (member.Decision == ManualRegionAdmission.Reachable && !member.CanCrossMoat)
                        TryAssignDry(ref member);
                }
            }
            for (int i = 0; i < batch.Count; i++)
            {
                ref var member = ref batch.Members[i];
                if (member.Decision != ManualRegionAdmission.Reachable || !member.CanCrossMoat) continue;
                TryAssignDry(ref member);
                if (member.HasDestination ||
                    !APIShared.UnitAccess.TryGetById(member.Id, out GameUnit* unit, out _) || unit == null) continue;
                for (int j = firstFree; j < water.Count; j++)
                {
                    int cell = water[j], x = cell % MapWidth, y = cell / MapWidth;
                    if (used.Contains(cell)) continue;
                    int tile = tiles.GetTileId(x, y);
                    if (IsForbiddenMoveDestination(batch.Player, x, y) || IsOccupiedByOtherLivingUnit(tile, member.Id) ||
                        !IsMovementSurfaceAllowed(ResolveMovementSurface(unit), tile)) continue;
                    PlanScope admitted = null;
                    routes?.TryGetValue(member.Id, out admitted);
                    if (!suffixes.TryGetValue(cell, out byte[] suffix))
                    {
                        var reversed = new List<byte>();
                        for (int node = cell; parents[node].Cell >= 0; node = parents[node].Cell)
                            reversed.Add(parents[node].Direction);
                        reversed.Reverse();
                        suffixes.Add(cell, suffix = reversed.ToArray());
                    }
                    if (!Traversal.TryPrepareGroupMoatSlot(unit, member.Id, batch.Player, batch.X, batch.Y, x, y,
                        admitted, suffix, out var plan)) continue;
                    Assign(ref member, x, y, plan);
                    used.Add(cell);
                    while (firstFree < water.Count && used.Contains(water[firstFree])) firstFree++;
                    break;
                }
                // A proven anchor remains legal if the bounded candidate set is exhausted.
            }
            batch.MoatSlotsPrepared = batch.DefaultSlotsPrepared = true;
            CommitSlotMoatRoutes(batch, rebound);
            return true;

            void TryAssignDry(ref ManualRegionAdmissionBatch.Member member)
            {
                for (int j = firstDry; j < dry.Length; j++)
                {
                    if (dryUsed[j]) continue;
                    var slot = dry[j];
                    if (IsOccupiedByOtherLivingUnit(slot.TileId, member.Id) ||
                        !TryAcceptMemberSlot(batch, member.Id, slot.X, slot.Y, drySuffixes, ref unusedClimbProofs, out var plan)) continue;
                    Assign(ref member, slot.X, slot.Y, plan);
                    dryUsed[j] = true;
                    while (firstDry < dry.Length && dryUsed[firstDry]) firstDry++;
                    return;
                }
            }

            void Assign(ref ManualRegionAdmissionBatch.Member member, int x, int y, PlanScope plan)
            {
                member.HasDestination = true;
                member.DestinationX = x;
                member.DestinationY = y;
                if (plan != null) rebound.Add(new KeyValuePair<int, PlanScope>(member.Id, plan));
            }
        }

        // The native default slot flood's neighbour order.
        private static readonly int[] GroupMoatSlotDirections = { 6, 2, 0, 7, 1, 4, 5, 3 };
    }
}
