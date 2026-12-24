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
            internal readonly Dictionary<int, LadderFootSlots> ByEntry = new Dictionary<int, LadderFootSlots>();
            internal readonly HashSet<int> Assigned = new HashSet<int>();
        }

        private sealed class LadderFootSlots
        {
            internal readonly List<FormationRuntime.NativeDestination> Tiles = new List<FormationRuntime.NativeDestination>();
            internal Dictionary<int, byte[]> Suffixes;
            private int next;

            internal bool TryAssign(HashSet<int> assigned, out FormationRuntime.NativeDestination slot)
            {
                while (next < Tiles.Count)
                {
                    slot = Tiles[next++];
                    if (assigned.Add(slot.TileId)) return true;
                }

                slot = default;
                return false;
            }
        }

        private bool IsWallDeck(int tile) => IsValidTileId(tile) &&
            ((tileFlags[tile] & (CursorSpecialStructureTileFlagMask | (uint)TilePropertyFlag.IsStairs)) != 0 ||
             IsFortificationRoofDestination(tile) || IsKeepMoveSurface(tile));

        // Keep the native enqueue order, but finish the connected deck before descending.
        // A failed proof spends command budget but leaves the slot available to later members.
        private void PrepareWallSlots(ManualRegionAdmissionBatch batch,
            FormationUnit[] units, FormationRuntime.NativeDestination[] preferred)
        {
            var deck = FormationRuntime.CaptureGroundSlots(batch.X, batch.Y, FormationSlotSearchLimit, 1, false,
                movementTargetAvailability, IsWallDeck, FormationSlotSearchLimit);
            if (deck.Length == 0) return;
            // Vanilla interleaves early ground cells and more distant wall cells. Preserve the
            // exact per-unit sequence whenever the selected prefix already fills the whole deck.
            if (batch.Reachable > deck.Length && !batch.HasSlotlessRoutes && !batch.HasQualifiedMoatRoutes &&
                (batch.AssassinClimbers?.Count ?? 0) == 0 && TryUseNativeWallOrder(batch, deck, units, preferred))
                return;
            var overflow = new LadderWallOverflow();
            var deckTiles = new HashSet<int>();
            foreach (var slot in deck) deckTiles.Add(slot.TileId);
            var rebound = new List<KeyValuePair<int, PlanScope>>();
            Dictionary<int, byte[]> suffixes = batch.HasQualifiedMoatRoutes
                ? FormationRuntime.TraceGroundSlotSuffixes(batch.X, batch.Y, Array.ConvertAll(deck, slot => slot.TileId), IsWallDeck)
                : null;
            var wanted = new Dictionary<int, int>();
            if (units != null)
                for (int i = 0; i < units.Length; i++) wanted[units[i].UnitId] = preferred[i].TileId;
            var remaining = new LinkedList<FormationRuntime.NativeDestination>(deck);
            var byTile = new Dictionary<int, LinkedListNode<FormationRuntime.NativeDestination>>();
            if (units != null)
                for (var n = remaining.First; n != null; n = n.Next) byTile.Add(n.Value.TileId, n);
            LinkedList<FormationRuntime.NativeDestination> down = null;
            int repeat = 0;
            int climbProofs = GroupCommandRules.MemberSlotClimbProofs;
            BeginNativeProbeBatch();
            try
            {
                for (int i = 0; i < batch.Count; i++)
                {
                    var member = batch.Members[i];
                    if (member.Decision != ManualRegionAdmission.Reachable) continue;
                    int id = member.Id;
                    bool assassin = batch.AssassinClimbers?.Contains(id) == true;
                    bool Take(LinkedListNode<FormationRuntime.NativeDestination> node)
                    {
                        var slot = node.Value;
                        if (!TryAcceptMemberSlot(batch, id, slot.X, slot.Y, suffixes, ref climbProofs, out var plan)) return false;
                        if (!overflow.Assigned.Add(slot.TileId)) return false;
                        if (plan != null) rebound.Add(new KeyValuePair<int, PlanScope>(id, plan));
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
                        {
                            if (assassin && climbProofs == 0) break;
                            if (Take(node)) return true;
                        }
                        return false;
                    }
                    bool assigned = wanted.TryGetValue(id, out int tile) && byTile.TryGetValue(tile, out var wish) && Take(wish);
                    if (!assigned) assigned = TakeFirst(remaining);
                    // Admission already proved the click. When wall slots remain but the
                    // command budget is spent, do not misclassify this as deck overflow.
                    if (!assigned && assassin && climbProofs == 0 && remaining.Count != 0)
                    {
                        member.DestinationX = batch.X;
                        member.DestinationY = batch.Y;
                        member.HasDestination = true;
                        batch.Members[i] = member;
                        continue;
                    }
                    bool ladder = batch.TryGetSlotlessRoute(id, member.GlobalId, out var approach);
                    // If the last ladder landed away from this deck, a later native
                    // ascent owns the nearest ground slots. Keep every earlier leg.
                    if (!assigned && !assassin && (!ladder || !deckTiles.Contains(approach.LastExitTile)))
                    {
                        // Stairs and siege decks already carry the native edges to the ground.
                        if (down == null)
                        {
                            down = new LinkedList<FormationRuntime.NativeDestination>();
                            foreach (var slot in FormationRuntime.CaptureGroundSlots(batch.X, batch.Y,
                                FormationSlotSearchLimit, 1, false, movementTargetAvailability, null, FormationSlotSearchLimit))
                                if (!IsWallDeck(slot.TileId)) down.AddLast(slot);
                            if (suffixes != null)
                            {
                                var ids = new List<int>();
                                foreach (var ground in down) ids.Add(ground.TileId);
                                foreach (var upper in deck) ids.Add(upper.TileId);
                                suffixes = FormationRuntime.TraceGroundSlotSuffixes(batch.X, batch.Y, ids.ToArray(), null);
                            }
                        }
                        assigned = TakeFirst(down);
                    }
                    if (!assigned && ladder)
                        assigned = TryStageLadderWallOverflow(overflow, batch, ref member, rebound);
                    else if (!assigned && assassin)
                        assigned = TryStageAssassinFoot(overflow, batch, ref member);
                    if (!assigned)
                    {
                        // No proven ground exit, e.g. a destroyed ladder. Retain a proven order.
                        var slot = deck[repeat++ % deck.Length];
                        bool legal = TryAcceptMemberSlot(batch, id, slot.X, slot.Y, suffixes, ref climbProofs, out var repeatPlan);
                        if (legal && repeatPlan != null) rebound.Add(new KeyValuePair<int, PlanScope>(id, repeatPlan));
                        member.DestinationX = legal ? slot.X : batch.X;
                        member.DestinationY = legal ? slot.Y : batch.Y;
                        member.HasDestination = true;
                    }
                    batch.Members[i] = member;
                }
                CommitSlotMoatRoutes(batch, rebound);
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

        internal bool IsLadderWallOverflowTarget(int tile) => IsValidTileId(tile) &&
            (tileFlags[tile] & (uint)(TilePropertyFlag.IsWall | TilePropertyFlag.IsStairs)) == (uint)TilePropertyFlag.IsWall &&
            !IsKeepMoveSurface(tile);

        private bool TryStageLadderWallOverflow(LadderWallOverflow overflow, ManualRegionAdmissionBatch batch,
            ref ManualRegionAdmissionBatch.Member member, List<KeyValuePair<int, PlanScope>> rebound)
        {
            if (Traversal == null || !batch.TryGetSlotlessRoute(member.Id, member.GlobalId, out var route) ||
                !APIShared.UnitAccess.TryGetById(member.Id, out var unit, out _) || unit == null ||
                !LadderGeometry.TryReadInstalled(route.Ladder.Id, route.Ladder.GlobalId, out var geometry) ||
                (route.EntryTile != geometry.Foot && route.EntryTile != geometry.Crest)) return false;

            // Prefer the last approach, then shorten the route by one transition at a time.
            for (int depth = route.SubsequentEntries?.Length ?? 0; depth >= 0; depth--)
            {
                int entry = depth == 0 ? route.EntryTile : route.SubsequentEntries[depth - 1];
                if (!IsValidTileId(entry) || IsWallDeck(entry)) continue;
                var position = GameTileManagerAPI.Instance.GetTileVectorFromId(entry);
                if (!overflow.ByEntry.TryGetValue(entry, out var slots))
                    overflow.ByEntry.Add(entry, slots = CaptureFootSlots(position.X, position.Y, batch.Player));
                if (depth == 0 && route.Stage != null && slots.Suffixes == null)
                    slots.Suffixes = FormationRuntime.TraceGroundSlotSuffixes(position.X, position.Y,
                        slots.Tiles.ConvertAll(tile => tile.TileId).ToArray(), IsLadderRallyGround);
                while (slots.TryAssign(overflow.Assigned, out var slot))
                {
                    if (depth == 0 && route.Stage is PlanScope wet)
                    {
                        if (!slots.Suffixes.TryGetValue(slot.TileId, out var suffix) ||
                            !Traversal.TryExtendManualMoatRoute(wet, unit, slot.X, slot.Y, suffix, out var plan))
                        {
                            overflow.Assigned.Remove(slot.TileId);
                            continue;
                        }
                        rebound.Add(new KeyValuePair<int, PlanScope>(member.Id, plan));
                    }
                    // Bind the new final component before TryRetarget checks the dispatched slot.
                    // A later approach still needs the original first climb and landing replan.
                    if (depth > 0) batch.SetSlotlessRoute(member.Id, route.WithTarget(slot.X, slot.Y));
                    member.DestinationX = slot.X;
                    member.DestinationY = slot.Y;
                    member.HasDestination = true;
                    member.LadderFootDestination = depth == 0;
                    return true;
                }
            }
            return false;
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
