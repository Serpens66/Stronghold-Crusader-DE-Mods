using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private const int CrestRallyClearance = 2;
        private const int LadderMouthClearance = 3;

        private sealed class LadderWallOverflow
        {
            internal readonly int TargetComponent;
            internal readonly Dictionary<int, LadderFootSlots> ByEntry = new Dictionary<int, LadderFootSlots>();
            internal readonly HashSet<int> Assigned = new HashSet<int>();
            internal readonly HashSet<int> LadderEntryClearance = new HashSet<int>();

            internal LadderWallOverflow(int targetComponent) => TargetComponent = targetComponent;
        }

        private sealed class LadderFootSlots
        {
            internal readonly List<FormationRuntime.NativeDestination> Tiles = new List<FormationRuntime.NativeDestination>();
            private readonly List<FormationRuntime.NativeDestination> reusable = new List<FormationRuntime.NativeDestination>();
            private readonly Func<FormationRuntime.NativeDestination, bool> clearOfCrest;
            private int next;
            private int repeat;

            internal LadderFootSlots(Func<FormationRuntime.NativeDestination, bool> clearOfCrest) => this.clearOfCrest = clearOfCrest;

            internal bool TryAssign(HashSet<int> assigned, out FormationRuntime.NativeDestination slot)
            {
                while (next < Tiles.Count)
                {
                    slot = Tiles[next++];
                    if (!clearOfCrest(slot)) continue;
                    reusable.Add(slot);
                    if (assigned.Add(slot.TileId)) return true;
                }

                // Only repeat on this side of the ladder once the local legal slots are exhausted.
                if (reusable.Count != 0)
                {
                    slot = reusable[repeat++];
                    if (repeat == reusable.Count) repeat = 0;
                    return true;
                }

                slot = default;
                return false;
            }
        }

        private LadderWallOverflow BeginLadderWallOverflow(TribeIssueOrderMoveHereEventArgs args,
            ManualRegionAdmissionBatch batch, int targetTile)
        {
            if (!batch.HasSlotlessRoutes || !args.IsNewOrder || args.IsPatrolPath != (short)TribePatrolMode.None ||
                !ReferenceEquals(manualPlayerMove.GroupArguments, args) || !IsLadderWallOverflowTarget(targetTile))
                return null;
            // The ordinary ground executor can fall back to native routing, which has no APIShared tile rules.
            if (APIShared.Pathfinding.RouteTileRules.HasRules) return null;

            var overflow = new LadderWallOverflow(unchecked((short)pathRegionGrid[targetTile]));
            var entries = new HashSet<(int Ladder, int Tile)>();
            var tiles = GameTileManagerAPI.Instance;
            for (int i = 0; i < batch.Count; i++)
            {
                var member = batch.Members[i];
                // A failed exact proof for a climber or moat crossing advances the shared
                // cursor, but says nothing about whether the skipped slots were used up.
                if (member.Decision == ManualRegionAdmission.Reachable && IsRouteBoundMember(batch, member.Id))
                    return null;
                if (!batch.TryGetSlotlessRoute(member.Id, member.GlobalId, out var route)) continue;
                ReserveEntry(route);
                if (route.AuditedRallyApproach != null) ReserveEntry(route.AuditedRallyApproach);
            }
            return overflow;

            void ReserveEntry(SlotlessLadderApproach route)
            {
                if (!entries.Add((route.Ladder.Id, route.EntryTile)) ||
                    !SlotlessLadderGeometry.TryReadInstalled(route.Ladder.Id, route.Ladder.GlobalId, out var geometry) ||
                    route.EntryTile != geometry.Foot) return;
                // Keep final rally slots clear of the crowd approaching either foot.
                // The rally flood may still cross these tiles.
                for (int y = route.EntryY - LadderMouthClearance; y <= route.EntryY + LadderMouthClearance; y++)
                for (int x = route.EntryX - LadderMouthClearance; x <= route.EntryX + LadderMouthClearance; x++)
                    if (tiles.IsTileInsideMapBounds(x, y))
                        overflow.LadderEntryClearance.Add(tiles.GetTileId(x, y));
            }
        }

        private bool IsLadderWallOverflowTarget(int tile) => IsValidTileId(tile) &&
            (tileFlags[tile] & (uint)(TilePropertyFlag.IsWall | TilePropertyFlag.IsStairs)) == (uint)TilePropertyFlag.IsWall &&
            !IsKeepMoveSurface(tile);

        private bool TryStageLadderWallOverflow(LadderWallOverflow overflow, ManualRegionAdmissionBatch batch,
            ref ManualRegionAdmissionBatch.Member member)
        {
            if (!batch.TryGetSlotlessRoute(member.Id, member.GlobalId, out var route) || route.Stage != null) return false;
            if (!route.AuditedDryEntry) route = route.AuditedRallyApproach;
            if (route == null ||
                route.Ladder.NativePortalId != 0 || !IsValidTileId(route.ExitTile) ||
                unchecked((short)pathRegionGrid[route.ExitTile]) != overflow.TargetComponent)
                return false;

            if (!overflow.ByEntry.TryGetValue(route.EntryTile, out LadderFootSlots slots))
            {
                slots = CaptureLadderFootSlots(route, batch.Player, overflow);
                overflow.ByEntry.Add(route.EntryTile, slots);
            }

            if (slots == null || !slots.TryAssign(overflow.Assigned, out var destination))
                return false;

            // Both the approach and the continuation have a live dry route proof.
            member.DestinationX = destination.X;
            member.DestinationY = destination.Y;
            member.HasDestination = member.LadderFootDestination = true;
            return true;
        }

        private LadderFootSlots CaptureLadderFootSlots(SlotlessLadderApproach route, int player, LadderWallOverflow overflow)
        {
            if (Traversal == null || !SlotlessLadderGeometry.TryReadInstalled(route.Ladder.Id, route.Ladder.GlobalId, out var geometry) ||
                route.EntryTile != geometry.Foot || route.ExitTile != geometry.Crest || geometry.FootComponent <= 0 ||
                movementTargetAvailability[route.EntryY * MapWidth + route.EntryX] == 0)
                return null;

            var result = new LadderFootSlots(slot => IsClearOfCrest(slot.X, slot.Y, overflow.TargetComponent));
            const uint occupied = CursorSpecialStructureTileFlagMask |
                (uint)(TilePropertyFlag.IsStairs | TilePropertyFlag.IsBuilding | TilePropertyFlag.Unknown23);
            var candidates = FormationRuntime.CaptureGroundSlots(route.EntryX, route.EntryY, FormationSlotSearchLimit, 1, false,
                movementTargetAvailability, tile => (tileFlags[tile] & occupied) == 0 && !IsCompletedMoatTile(tile),
                FormationSlotSearchLimit, (from, to, direction) => Traversal.IsDryRallyEdge(player, from, to, direction));
            foreach (var slot in candidates)
            {
                if (!overflow.LadderEntryClearance.Contains(slot.TileId))
                    result.Tiles.Add(slot);
            }
            return result;
        }

        private bool IsClearOfCrest(int slotX, int slotY, int crestComponent)
        {
            // In a dense approach the engine can retarget a unit within two tiles of its
            // ground slot. Where that neighborhood includes the upper component, it can
            // end up on the wall even while its final Move marker remains on the ground.
            var tiles = GameTileManagerAPI.Instance;
            for (int y = slotY - CrestRallyClearance; y <= slotY + CrestRallyClearance; y++)
            for (int x = slotX - CrestRallyClearance; x <= slotX + CrestRallyClearance; x++)
            {
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int tile = tiles.GetTileId(x, y);
                if (IsValidTileId(tile) && unchecked((short)pathRegionGrid[tile]) == crestComponent)
                    return false;
            }
            return true;
        }
    }
}
