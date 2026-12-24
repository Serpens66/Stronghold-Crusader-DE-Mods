using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.Interop;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // Scope is a single synchronous target order, including its native member loop.
        // Read only the proved contact prefix. The unused flood tail is stale.
        internal sealed class MeleePlacement
        {
            private readonly Dictionary<int, int> loads = new Dictionary<int, int>();
            internal int LadderAnchor, AnchorOwner;
            internal HashSet<int> AnchorArea;
            internal readonly List<int> Contacts = new List<int>();
            internal readonly Dictionary<int, int> Rally = new Dictionary<int, int>();
            internal readonly Dictionary<int, FormationRuntime.NativeDestination[]> Areas =
                new Dictionary<int, FormationRuntime.NativeDestination[]>();
            internal int Load(int tile) => loads.TryGetValue(tile, out int used) ? used : 0;
            internal void Take(int tile) => loads[tile] = Load(tile) + 1;

            internal int LeastUsedContact()
            {
                int best = 0, least = int.MaxValue;
                foreach (int tile in Contacts)
                {
                    int used = Load(tile);
                    if (used >= least) continue;
                    best = tile;
                    least = used;
                    if (least == 0) break;
                }
                return best;
            }

            // Stable insertion order. After one dispatch only the chosen tile's
            // load changed. A blocked first entry must not bias the remaining ring.
            internal void OrderByLoad<T>(Span<T> items, Func<T, int> tile)
            {
                for (int i = 1; i < items.Length; i++)
                {
                    T item = items[i];
                    int load = Load(tile(item)), j = i;
                    while (j > 0 && Load(tile(items[j - 1])) > load)
                    {
                        items[j] = items[j - 1];
                        j--;
                    }
                    items[j] = item;
                }
            }
        }

        // A reverse field is expensive. Route each actor to a common contact when
        // a directed dry suffix proves its own contact. Only the next ladder is
        // committed. The landing replan always uses the actual assigned position.
        private bool TryContactLadder(GameUnit* unit, int id, int player, int contact,
            ref int budget, ref bool refreshed, RouteLadderLoad load, out SlotlessLadderApproach route)
        {
            var tiles = GameTileManagerAPI.Instance;
            var target = tiles.GetTileVectorFromId(contact);
            var scope = activeAttackCommand;
            if (scope != null && Traversal != null && !APIShared.Pathfinding.RouteTileRules.HasRules &&
                ResolveMovementSurface(unit) == RouteSurfaceClass.Any && pathRegionGrid[contact] > 0 &&
                movementTargetAvailability[target.Y * MapWidth + target.X] != 0)
            {
                var places = scope.Placement ??= new MeleePlacement();
                if (places.LadderAnchor == 0)
                {
                    places.LadderAnchor = contact;
                    places.AnchorOwner = player;
                }
                else if (places.AnchorOwner == player && places.LadderAnchor != contact &&
                    pathRegionGrid[places.LadderAnchor] == pathRegionGrid[contact])
                {
                    var anchor = tiles.GetTileVectorFromId(places.LadderAnchor);
                    if (places.AnchorArea == null)
                    {
                        Traversal.RefreshPlacementGateAccess(player);
                        var area = new HashSet<int>();
                        foreach (var slot in FormationRuntime.CaptureGroundSlots(anchor.X, anchor.Y, 256, 1,
                            false, movementTargetAvailability, null, 256, (from, to, direction) =>
                                Traversal.IsDryRallyEdge(player, from, to, direction)))
                            area.Add(slot.TileId);
                        places.AnchorArea = area;
                    }
                    int sharedBudget = budget;
                    if (places.AnchorArea.Contains(contact) &&
                        ClassifyMemberRoute(unit, id, player, anchor.X, anchor.Y, false, false,
                            ref sharedBudget, ref refreshed, load, out _, out var leg) == ManualRegionAdmission.Reachable &&
                        leg != null)
                    {
                        route = leg.WithTarget(target.X, target.Y);
                        return true;
                    }
                }
            }
            return ClassifyMemberRoute(unit, id, player, target.X, target.Y, false, false,
                ref budget, ref refreshed, load, out _, out route) == ManualRegionAdmission.Reachable && route != null;
        }

        // Extend a proved route only along live, directed ground edges on the target side.
        private int NextRallyTile(MeleePlacement places, GameUnit* unit, int anchor)
        {
            if (anchor <= 0 || !IsValidTileId(anchor) || Traversal == null) return 0;
            var tiles = GameTileManagerAPI.Instance;
            int player = unit->r_ControllableForPlayerId;
            int region = pathRegionGrid[anchor];
            if (region <= 0) return 0;
            if (!places.Areas.TryGetValue(region, out var area))
            {
                var origin = tiles.GetTileVectorFromId(anchor);
                if (movementTargetAvailability[origin.Y * MapWidth + origin.X] == 0) return 0;
                Traversal.RefreshPlacementGateAccess(player);
                area = FormationRuntime.CaptureGroundSlots(origin.X, origin.Y, FormationSlotSearchLimit, 1,
                    false, movementTargetAvailability, null, FormationSlotSearchLimit,
                    (from, to, direction) => Traversal.IsDryRallyEdge(player, from, to, direction));
                places.Areas.Add(region, area);
            }
            var surface = ResolveMovementSurface(unit);
            int best = 0, least = int.MaxValue;
            foreach (var slot in area)
            {
                int load = places.Load(slot.TileId);
                if (load >= least || !IsMovementSurfaceAllowed(surface, slot.TileId) ||
                    IsForbiddenMoveDestination(player, slot.X, slot.Y)) continue;
                least = load;
                best = slot.TileId;
                if (load == 0) break;
            }
            return best;
        }

        internal bool IsRallyReceipt(AttackCommandScope command, int unitId, GameUnit* unit) =>
            command?.Placement?.Rally.TryGetValue(unitId, out int rally) == true &&
            unit->r_AI_LastIssuedTribeCommand == 0 &&
            unit->r_AttackMoveToTargetTileX < MapWidth && unit->r_AttackMoveToTargetTileY < MapWidth &&
            GameTileManagerAPI.Instance.GetTileId(unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY) == rally;

        private bool BindRallyPlan(GameUnit* unit, int rally, ref PlanScope plan)
        {
            if (plan == null) return true;
            var target = GameTileManagerAPI.Instance.GetTileVectorFromId(rally);
            GetNativeMovementStart(unit, out int sx, out int sy);
            var next = CreateExactAttackApproachPlan(plan.UnitId, unit, sx, sy, target.X, target.Y);
            if (!TryFindRequiredFriendlyCompletedMoatRouteForPlan(next, exactTarget: true,
                allowReservedTarget: false, out _)) return false;
            next.FriendlyRouteQualified = true;
            plan = next;
            return true;
        }

        // A completely filled DA020 list has no trailing zero. Keep the native
        // iterator on the last record and treat subsequent reads as exhausted.
        private int* AdvanceBuildingPair(AttackCommandScope command, int* pair, int approach)
        {
            if (approach == 0) return pair;
            int* last = (int*)((byte*)nativePathManager + PathManagerFloodResultTileOffset +
                (VanillaAttackFloodResultCapacity - 1) * PathManagerFloodResultStride + BuildingCandidateFootprintTileOffset);
            if (pair != last) return pair + PathManagerFloodResultStride / sizeof(int);
            command.BuildingPairsConsumed = true;
            return pair;
        }

        private void AssignBuildingPlace(AttackCommandScope command, int unitId, GameUnit* unit,
            int nativeApproach, int nativeFootprint, ref int approach, ref int footprint,
            ref SlotlessLadderApproach slotlessRoute)
        {
            var places = command.Placement;
            if (!settings.EnableAllMeleeAttack)
            {
                bool nativeMove = nativeApproach > 0 && nativeFootprint == 0 &&
                    IsValidTileId(nativeApproach) && pathRegionGrid[nativeApproach] == pathRegionGrid[approach] &&
                    IsAllowedBuildingAttackApproach(unit->r_ControllableForPlayerId, ResolveMovementSurface(unit), nativeApproach);
                if (nativeMove || places.Load(approach) != 0)
                {
                    int rally = nativeMove ? nativeApproach : NextRallyTile(places, unit, approach);
                    if (rally > 0 && BindRallyPlan(unit, rally, ref command.ManualBuildingAttackPlan))
                    {
                        var point = GameTileManagerAPI.Instance.GetTileVectorFromId(rally);
                        if (slotlessRoute != null) slotlessRoute = slotlessRoute.WithTarget(point.X, point.Y);
                        approach = rally;
                        footprint = 0;
                        places.Rally[unitId] = rally;
                    }
                }
            }
            places.Take(approach);
        }

        private int ChooseNativeMeleePlace(AttackCommandScope command, int id, GameUnit* unit, int* pair)
        {
            int tile = pair[-1];
            if (tile < 0 || !IsValidTileId(tile) || !IsManualUnitAttackMelee(unit->r_UnitChimp)) return 0;
            var places = command.Placement ??= new MeleePlacement();
            // DBC60 emits the contact prefix before the movement ring. At most
            // 24 cells fit in radius 2, below even the minimum capacity (50).
            // Snapshot once, including when another mod pins the native iterator.
            if (places.Contacts.Count == 0 && tile > 0 && *pair == 1)
            {
                for (int i = 0; i < MaximumUnitAttackContacts; i++)
                {
                    int* entry = pair + i * (PathManagerFloodResultStride / sizeof(int));
                    if (entry[-1] <= 0 || !IsValidTileId(entry[-1]) || *entry != 1) break;
                    if (!places.Contacts.Contains(entry[-1])) places.Contacts.Add(entry[-1]);
                }
            }
            if (!settings.EnableAllMeleeAttack)
            {
                if (tile > 0)
                {
                    places.Take(tile);
                    if (*pair == 0) places.Rally[id] = tile;
                    return 0;
                }
                int rally = NextRallyTile(places, unit, places.LeastUsedContact());
                if (rally == 0) return 0;
                places.Take(rally);
                places.Rally[id] = rally;
                return rally | MovingAttackReplacement | RallyReplacement;
            }
            int contact = places.LeastUsedContact();
            if (contact == 0) return 0;
            places.Take(contact);
            return contact == tile && *pair == 1 ? 0 : contact | MovingAttackReplacement;
        }
    }
}
