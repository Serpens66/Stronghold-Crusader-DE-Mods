using APIShared.Pathfinding;
using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private sealed class LadderWallOverflow
        {
            internal readonly int TargetComponent;
            internal readonly Dictionary<int, LadderFootSlots> ByEntry = new Dictionary<int, LadderFootSlots>();
            internal readonly HashSet<int> Assigned = new HashSet<int>();

            internal LadderWallOverflow(int targetComponent) => TargetComponent = targetComponent;
        }

        private sealed class LadderFootSlots
        {
            internal readonly List<FormationRuntime.NativeDestination> Tiles = new List<FormationRuntime.NativeDestination>();
            private readonly List<FormationRuntime.NativeDestination> reusable = new List<FormationRuntime.NativeDestination>();
            private int next;
            private int repeat;

            internal bool TryAssign(HashSet<int> assigned, out FormationRuntime.NativeDestination slot)
            {
                while (next < Tiles.Count)
                {
                    slot = Tiles[next++];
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
            if (!batch.HasSlotlessRoutes || (args != null && (!args.IsNewOrder || args.IsPatrolPath != (short)TribePatrolMode.None ||
                (!batch.FormationOrder && !ReferenceEquals(manualPlayerMove.GroupArguments, args)))) || !IsLadderWallOverflowTarget(targetTile))
                return null;
            // The ordinary ground executor can fall back to native routing, which has no APIShared tile rules.
            if (APIShared.Pathfinding.RouteTileRules.HasRules) return null;

            var overflow = new LadderWallOverflow(unchecked((short)pathRegionGrid[targetTile]));
            for (int i = 0; i < batch.Count; i++)
            {
                var member = batch.Members[i];
                // A failed exact proof for a climber or moat crossing advances the shared
                // cursor, but says nothing about whether the skipped slots were used up.
                if (member.Decision == ManualRegionAdmission.Reachable && IsRouteBoundMember(batch, member.Id))
                    return null;
            }
            return overflow;
        }

        private bool IsLadderWallOverflowTarget(int tile) => IsValidTileId(tile) &&
            (tileFlags[tile] & (uint)(TilePropertyFlag.IsWall | TilePropertyFlag.IsStairs)) == (uint)TilePropertyFlag.IsWall &&
            !IsKeepMoveSurface(tile);

        private bool TryStageLadderWallOverflow(LadderWallOverflow overflow, ManualRegionAdmissionBatch batch,
            ref ManualRegionAdmissionBatch.Member member)
        {
            if (!batch.TryGetSlotlessRoute(member.Id, member.GlobalId, out var route) || route.Stage != null) return false;
            if (!route.AuditedDryEntry) route = route.AuditedRallyApproach;
            // A borrowed portal has the same audited dry approach. Foot orders
            // never enter the ladder, so the record can stay native in the editor.
            if (route == null || !IsValidTileId(route.ExitTile) ||
                unchecked((short)pathRegionGrid[route.ExitTile]) != overflow.TargetComponent)
                return false;

            if (!overflow.ByEntry.TryGetValue(route.EntryTile, out LadderFootSlots slots))
            {
                slots = CaptureLadderFootSlots(route, batch.Player);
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

        private LadderFootSlots CaptureLadderFootSlots(SlotlessLadderApproach route, int player)
        {
            if (Traversal == null || !LadderGeometry.TryReadInstalled(route.Ladder.Id, route.Ladder.GlobalId, out var geometry) ||
                route.EntryTile != geometry.Foot || route.ExitTile != geometry.Crest || geometry.FootComponent <= 0 ||
                movementTargetAvailability[route.EntryY * MapWidth + route.EntryX] == 0)
                return null;

            var result = new LadderFootSlots();
            Traversal.RefreshPlacementGateAccess(player);
            var candidates = FormationRuntime.CaptureGroundSlots(route.EntryX, route.EntryY, FormationSlotSearchLimit, 1, false,
                movementTargetAvailability, IsLadderRallyGround,
                FormationSlotSearchLimit, (from, to, direction) => Traversal.IsDryRallyEdge(player, from, to, direction));
            // The camp also owns walkable tiles. Use the actual tile flags for
            // the destination (including the seed), not the building ID of the plot.
            foreach (var candidate in candidates)
                if (IsLadderRallyGround(candidate.TileId)) result.Tiles.Add(candidate);
            return result;
        }

        private bool IsLadderRallyGround(int tile)
        {
            const uint occupied = CursorSpecialStructureTileFlagMask |
                (uint)(TilePropertyFlag.IsStairs | TilePropertyFlag.IsBuilding | TilePropertyFlag.Unknown23);
            return IsValidTileId(tile) && (tileFlags[tile] & occupied) == 0 && !IsCompletedMoatTile(tile);
        }
    }
}
