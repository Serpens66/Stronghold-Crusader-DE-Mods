using APIShared.Pathfinding;
using System;
using System.Collections.Generic;
using SHCDESE.API;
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

        private bool IsWallDeck(int tile) => IsValidTileId(tile) &&
            ((tileFlags[tile] & (CursorSpecialStructureTileFlagMask | (uint)TilePropertyFlag.IsStairs)) != 0 ||
             IsFortificationRoofDestination(tile) || IsKeepMoveSurface(tile));

        // Keep the native enqueue order, but finish the connected deck before descending.
        // A failed per-member proof never consumes another member's opportunity.
        private void PrepareWallSlots(ManualRegionAdmissionBatch batch,
            FormationUnit[] units, FormationRuntime.NativeDestination[] preferred)
        {
            int anchor = GameTileManagerAPI.Instance.GetTileId(batch.X, batch.Y);
            var deck = FormationRuntime.CaptureGroundSlots(batch.X, batch.Y, FormationSlotSearchLimit, 1, false,
                movementTargetAvailability, IsWallDeck, FormationSlotSearchLimit);
            if (deck.Length == 0) return;
            // Vanilla interleaves early ground cells and more distant wall cells. Preserve the
            // exact per-unit sequence whenever the selected prefix already fills the whole deck.
            if (batch.Reachable > deck.Length && !batch.HasSlotlessRoutes &&
                (batch.AssassinClimbers?.Count ?? 0) == 0 && TryUseNativeWallOrder(batch, deck, units, preferred))
                return;
            var overflow = new LadderWallOverflow(unchecked((short)pathRegionGrid[anchor]));
            var wanted = new Dictionary<int, int>();
            if (units != null)
                for (int i = 0; i < units.Length; i++) wanted[units[i].UnitId] = preferred[i].TileId;
            var remaining = new LinkedList<FormationRuntime.NativeDestination>(deck);
            var byTile = new Dictionary<int, LinkedListNode<FormationRuntime.NativeDestination>>();
            if (units != null)
                for (var n = remaining.First; n != null; n = n.Next) byTile.Add(n.Value.TileId, n);
            LinkedList<FormationRuntime.NativeDestination> down = null;
            int repeat = 0;
            BeginNativeProbeBatch();
            try
            {
                for (int i = 0; i < batch.Count; i++)
                {
                    var member = batch.Members[i];
                    if (member.Decision != ManualRegionAdmission.Reachable) continue;
                    int id = member.Id;
                    bool Take(LinkedListNode<FormationRuntime.NativeDestination> node)
                    {
                        var slot = node.Value;
                        int proof = 1;
                        if (!TryAcceptMemberSlot(batch, id, slot.X, slot.Y, null, ref proof, out _)) return false;
                        node.List.Remove(node);
                        byTile.Remove(slot.TileId);
                        member.DestinationX = slot.X;
                        member.DestinationY = slot.Y;
                        member.HasDestination = true;
                        return true;
                    }
                    bool TakeFirst(LinkedList<FormationRuntime.NativeDestination> pool)
                    {
                        for (var node = pool.First; node != null; node = node.Next)
                            if (Take(node)) return true;
                        return false;
                    }
                    bool assigned = wanted.TryGetValue(id, out int tile) && byTile.TryGetValue(tile, out var wish) && Take(wish);
                    if (!assigned) assigned = TakeFirst(remaining);
                    if (!assigned && !APIShared.Pathfinding.RouteTileRules.HasRules)
                    {
                        if (batch.HasSlotlessRoute(id))
                            assigned = TryStageLadderWallOverflow(overflow, batch, ref member);
                        else if (batch.AssassinClimbers?.Contains(id) == true)
                            assigned = TryStageAssassinFoot(overflow, batch, ref member);
                    }
                    if (!assigned && !batch.HasSlotlessRoute(id) && !IsRouteBoundMember(batch, id))
                    {
                        // Stairs and siege decks already carry the native edges to the ground.
                        if (down == null)
                        {
                            down = new LinkedList<FormationRuntime.NativeDestination>();
                            foreach (var slot in FormationRuntime.CaptureGroundSlots(batch.X, batch.Y,
                                FormationSlotSearchLimit, 1, false, movementTargetAvailability, null, FormationSlotSearchLimit))
                                if (!IsWallDeck(slot.TileId)) down.AddLast(slot);
                        }
                        assigned = TakeFirst(down);
                    }
                    if (!assigned)
                    {
                        // No proven ground exit, e.g. a destroyed ladder. Retain a proven order.
                        var slot = deck[repeat++ % deck.Length];
                        int proof = 1;
                        bool legal = TryAcceptMemberSlot(batch, id, slot.X, slot.Y, null, ref proof, out _);
                        member.DestinationX = legal ? slot.X : batch.X;
                        member.DestinationY = legal ? slot.Y : batch.Y;
                        member.HasDestination = true;
                    }
                    batch.Members[i] = member;
                }
                batch.DefaultSlotsPrepared = true;
            }
            finally { EndNativeProbeBatch(); }
        }

        private bool TryUseNativeWallOrder(ManualRegionAdmissionBatch batch,
            FormationRuntime.NativeDestination[] deck, FormationUnit[] units, FormationRuntime.NativeDestination[] preferred)
        {
            var slots = FormationRuntime.CaptureGroundSlots(batch.X, batch.Y, batch.Reachable, 1, false,
                movementTargetAvailability, null, FormationSlotSearchLimit);
            if (slots.Length != batch.Reachable) return false;
            var covered = new HashSet<int>();
            foreach (var slot in slots) if (!covered.Add(slot.TileId)) return false;
            foreach (var slot in deck) if (!covered.Contains(slot.TileId)) return false;
            if (units != null)
            {
                // A custom shape may reorder these positions. A ground preference near
                // the click cannot replace a position at the actual stair or tower exit.
                foreach (var slot in preferred) if (!covered.Remove(slot.TileId)) return false;
                slots = preferred;
            }

            int next = 0;
            for (int i = 0; i < batch.Count; i++)
            {
                var member = batch.Members[i];
                if (member.Decision != ManualRegionAdmission.Reachable) continue;
                var slot = slots[next];
                int id = units == null ? member.Id : units[next].UnitId;
                int proof = 0;
                if (!TryAcceptMemberSlot(batch, id, slot.X, slot.Y, null, ref proof, out _)) return false;
                next++;
            }
            next = 0;
            for (int i = 0; i < batch.Count; i++)
            {
                var member = batch.Members[i];
                if (member.Decision != ManualRegionAdmission.Reachable) continue;
                var slot = slots[next];
                batch.SetMemberDestination(units == null ? member.Id : units[next].UnitId, slot.X, slot.Y);
                next++;
            }
            batch.DefaultSlotsPrepared = true;
            return true;
        }

        private bool TryStageAssassinFoot(LadderWallOverflow overflow, ManualRegionAdmissionBatch batch,
            ref ManualRegionAdmissionBatch.Member member)
        {
            var runtime = AssassinCursorRuntime;
            if (runtime == null || Traversal == null ||
                !APIShared.UnitAccess.TryGetById(member.Id, out var unit, out _) || unit == null) return false;
            GetNativeMovementStart(unit, out int sx, out int sy);
            int id = member.Id;
            int foot = runtime.FindWallApproach(unit, sx, sy, batch.X, batch.Y);
            if (foot < 0) return false;
            int x = foot % MapWidth, y = foot / MapWidth;
            int entry = GameTileManagerAPI.Instance.GetTileId(x, y);
            // The chosen climb may start on a ladder bearer. The entry seeds the
            // search, but only CaptureFootSlots can accept it as a final destination.
            if (!IsValidTileId(entry) || movementTargetAvailability[foot] == 0 ||
                pathRegionGrid[entry] == 0 || pathRegionGrid[entry] !=
                pathRegionGrid[GameTileManagerAPI.Instance.GetTileId(sx, sy)]) return false;
            if (!overflow.ByEntry.TryGetValue(entry, out var slots))
                overflow.ByEntry.Add(entry, slots = CaptureFootSlots(x, y, batch.Player));
            if (!slots.TryAssign(overflow.Assigned, out var destination)) return false;
            member.DestinationX = destination.X;
            member.DestinationY = destination.Y;
            member.HasDestination = true;
            batch.AssassinClimbers.Remove(id);
            return true;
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

            return CaptureFootSlots(route.EntryX, route.EntryY, player);
        }

        private LadderFootSlots CaptureFootSlots(int x, int y, int player)
        {
            var result = new LadderFootSlots();
            Traversal.RefreshPlacementGateAccess(player);
            var candidates = FormationRuntime.CaptureGroundSlots(x, y, FormationSlotSearchLimit, 1, false,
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
