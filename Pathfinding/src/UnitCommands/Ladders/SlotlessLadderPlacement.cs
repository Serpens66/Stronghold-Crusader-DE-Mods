using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    // 1. A player's laddermen take the places nearest to the wall tile they were sent to (OrderLadderPlaces).
    // 2. Placing a ladder at a wall that the laddermen reach only over other ladders (a second wall behind the first).
    // Laddermen climb only when a mod permits it (LadderClimbers); without the permission the second part never acts.
    //
    // Vanilla (FBCB9319): the order AttachLadderToWall (0x11E960 case 0x18) calls 0xDC900(path manager, wall tile,
    // laddermen, leader PCL, player). It floods from the wall, admits a tile when its PCL is the leader's or
    // 0xE2610(player, leader PCL, tile PCL, mode 0) at 0xDCABB is nonzero, and lists ground tiles beside a foreign
    // wall. Mode 0 leaves ladders out, so no place behind a ladder is ever listed. Each ladderman then walks to his
    // place by 0x196280, whose ladder stages the route graph already chooses (TryApplyRouteGraphReplan).
    //
    // The query at 0xDCABB is answered from the same route graph, but only when Vanilla lists no place at the ordered
    // wall itself. Otherwise one installed ladder would send later laddermen over the wall to place theirs from the
    // inside. The flood passes under walls: close behind an outer wall Vanilla lists places at the outer one instead,
    // so the listed walls are compared with the ordered wall by their region.
    // Vanilla's list is read by running 0xDC900 once more before the order; it writes only search scratch, which the
    // order's own call builds anew. The routes are decided before the order too, so no search runs inside the flood.
    // Case 0x18 then calls 0x123090, which sorts the list by the walk from the group and drops every place without a
    // ground route. So Vanilla's laddermen take the places nearest to themselves, up to ten tiles beside the order;
    // OrderLadderPlaces sorts what 0x123090 leaves by the distance to the ordered tile. The list is dealt out in order.
    // The listed wall is not always the one the ladder will lean on: 0xDC900 takes the first wall in the order E, W, S, N,
    // but the arriving ladderman picks his by 0x6A560 (LeaningWall). They differ where a place touches two walls.
    // 0xDC900 stops without an end mark once its list is full (twice the laddermen, at least 50), and 0x123090 then
    // reads on into entries of earlier attack orders. ClearLadderPlaces removes those before every search.
    // RunLadderPlaceConsumer keeps the places behind the ladders instead, sorted alike.
    // Simulation state only.
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        internal const int LadderPlaceSearchRva = 0xDC900, LadderPlaceSearchLength = 0x45C, LadderPlaceQueryReturn = 0xDCAC0;
        internal const string LadderPlaceSearchSha256 = "DAF270D0B9FB9544F3B6D58456C98D75A17989D8D571CF3A4B6C8AC2E3B6142C";
        // Path manager result triples (place, wall, walk of the group after 0x123090), places at a wall first; the flood
        // ends at this depth.
        private const int LadderPlaceResultOffset = 0x1B344, LadderPlaceResultLimit = 500, LadderPlaceDepth = 10;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void LadderPlaceSearchDelegate(IntPtr manager, int wallTile, int laddermen, int source, int player);
        private LadderPlaceSearchDelegate searchLadderPlaces;

        private sealed class LadderPlacementScope
        {
            internal int TribeId, WallTile, WallRegion, Laddermen, Player, Source;
            // The regions behind own ladders; empty while the game finds a place on foot.
            internal readonly HashSet<int> Reachable = new HashSet<int>();
            // Where the laddermen leave the ladder towards those regions.
            internal (int X, int Y)? Landing;
            // Laddermen on a ladder at the order and their state (HoldClimbingLadderman).
            internal readonly Dictionary<int, ushort> Climbers = new Dictionary<int, ushort>();
        }

        // The order in progress; CaptureTargetCommandContext restores the surrounding order afterwards.
        private LadderPlacementScope ladderPlacement;

        // Call on the Unity thread during LibraryLoaded; the ladder owner enables it with the runtime.
        internal bool TryBindSlotlessLadderPlacement(SHCDESE.API.LowLevel.CrusaderLibraryLoadContext context,
            out PclReachabilityRegistration registration, out string reason)
        {
            registration = null;
            if (!TribeFloodMembership.BodyMatches(context.Memory, LadderPlaceSearchRva, LadderPlaceSearchLength, LadderPlaceSearchSha256))
            {
                reason = "The ladder place search 0xDC900 differs from the audited body.";
                return false;
            }
            searchLadderPlaces = Marshal.GetDelegateForFunctionPointer<LadderPlaceSearchDelegate>(context.ModuleHandle + LadderPlaceSearchRva);
            return PclReachabilityBroker.TryRegister(PathfindingPlugin.PluginGuid, "slotless-ladder-placement", 3,
                PclReachabilityScope.AllQueries, (in PclReachabilityResult query) => AnswerLadderPlaceQuery(in query),
                out registration, out reason);
        }

        private void BeginLadderPlacement(TribeIssueOrderWithTargetEventArgs args)
        {
            ladderPlacement = null;
            if (args.AICommand != TribeAICommand.AttachLadderToWall || args.SkipOriginalFunction ||
                !settings.EnableMod || !IsValidTileId(args.TargetValue1)) return;
            var scope = ladderPlacement = new LadderPlacementScope
            {
                TribeId = args.TribeId, WallTile = args.TargetValue1, WallRegion = unchecked((short)pathRegionGrid[args.TargetValue1])
            };
            ClearLadderPlaces();
            try { PrepareLadderPlacement(args, scope); }
            finally { ClearLadderPlaces(); }
        }

        private void PrepareLadderPlacement(TribeIssueOrderWithTargetEventArgs args, LadderPlacementScope scope)
        {
            if (!TryCaptureOrderedActiveGroupUnits(nativeTribeManager, args.TribeId, out int[] units) || units.Length == 0) return;
            foreach (int id in units)
                if (APIShared.UnitAccess.TryGetById(id, out GameUnit* member, out _) &&
                    member->r_UnitChimp == eChimps.CHIMP_TYPE_LADDERMAN &&
                    member->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb)
                    scope.Climbers[id] = member->r_AIState;
            if (searchLadderPlaces == null || SlotlessLadderCandidate.Runtime?.HasActiveLadders != true ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                !APIShared.UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* leader, out _) ||
                (uint)leader->r_CurrentTilePositionX >= MapWidth || (uint)leader->r_CurrentTilePositionY >= MapWidth)
                return;

            // 0xDC900 receives the PCL of the leader's current tile and his player.
            int start = GameTileManagerAPI.Instance.GetTileId(leader->r_CurrentTilePositionX, leader->r_CurrentTilePositionY);
            int source = IsValidTileId(start) ? unchecked((short)pathRegionGrid[start]) : 0;
            if (source <= 0) return;
            int laddermen = 0, climber = 0, onLadder = 0, player = leader->r_ControllableForPlayerId;
            foreach (int id in units)
            {
                if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit->r_UnitChimp != eChimps.CHIMP_TYPE_LADDERMAN)
                    continue;
                // One list serves all laddermen of the order: every one of them must be able to follow.
                if (!CanClimbSlotlessLadders(unit)) return;
                laddermen++;
                if (scope.Climbers.ContainsKey(id))
                {
                    if (onLadder == 0 && unchecked((short)pathRegionGrid[unit->r_CurrentPositionTileId]) == source) onLadder = id;
                    continue;
                }
                GetNativeMovementStart(unit, out int x, out int y);
                if (climber == 0 && (uint)x < MapWidth && (uint)y < MapWidth &&
                    unchecked((short)pathRegionGrid[GameTileManagerAPI.Instance.GetTileId(x, y)]) == source) climber = id;
            }
            if (climber == 0) climber = onLadder;
            if (climber == 0) return;
            scope.Laddermen = laddermen;
            scope.Player = player;
            scope.Source = source;
            if (climber == onLadder && CollectPlacesBelowLadder(scope, climber)) return;
            searchLadderPlaces(nativePathManager, args.TargetValue1, laddermen, source, player);
            if (scope.WallRegion <= 0) return;
            foreach (var (_, wall) in ReadLadderPlaces())
                if (wall != 0 && pathRegionGrid[wall] == scope.WallRegion) return;

            CollectLadderPlaceRegions(scope, climber, args.TargetValue1);
            Shared.DevDiag.Log(() => $"LADDER_PLACEMENT tribe={args.TribeId} wall={args.TargetValue1} laddermen={laddermen} " +
                $"player={player} source={source} overLadders=[{string.Join(",", scope.Reachable)}]");
        }

        // Who climbs down still has the PCL of the wall. The game would let him return and place the ladder from above, so
        // the places on foot from the lower end come first. True: there is one at the ordered wall.
        private bool CollectPlacesBelowLadder(LadderPlacementScope scope, int climber)
        {
            if (scope.WallRegion <= 0 || !APIShared.UnitAccess.TryGetById(climber, out GameUnit* unit, out _) ||
                unit->N000000A6 == 0 || !TryReadClimbingLanding(climber, unit, out _, out int x, out int y)) return false;
            int below = unchecked((short)pathRegionGrid[GameTileManagerAPI.Instance.GetTileId(x, y)]);
            if (below <= 0 || below == scope.Source) return false;
            searchLadderPlaces(nativePathManager, scope.WallTile, scope.Laddermen, below, scope.Player);
            foreach (var (place, wall) in ReadLadderPlaces())
                if (wall != 0 && pathRegionGrid[wall] == scope.WallRegion) scope.Reachable.Add(unchecked((short)pathRegionGrid[place]));
            scope.Landing = (x, y);
            ClearLadderPlaces();
            return scope.Reachable.Count != 0;
        }

        // The regions within the flood's depth, each decided by its tile nearest to the wall.
        private void CollectLadderPlaceRegions(LadderPlacementScope scope, int climber, int wallTile)
        {
            if (!APIShared.UnitAccess.TryGetById(climber, out GameUnit* unit, out _)) return;
            var tiles = GameTileManagerAPI.Instance;
            var wall = tiles.GetTileVectorFromId(wallTile);
            var seen = new HashSet<int> { scope.Source };
            // Who is on a ladder walks on from its other end.
            bool landing = scope.Climbers.ContainsKey(climber);
            int landingX = 0, landingY = 0;
            if (landing && !TryReadClimbingLanding(climber, unit, out _, out landingX, out landingY)) return;
            if (landing) scope.Landing = (landingX, landingY);
            for (int distance = 1; distance <= LadderPlaceDepth; distance++)
            for (int dy = -distance; dy <= distance; dy++)
            for (int dx = -distance; dx <= distance; dx += Math.Abs(dy) == distance ? 1 : 2 * distance)
            {
                int x = wall.X + dx, y = wall.Y + dy;
                if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                int tile = tiles.GetTileId(x, y);
                int region = IsValidTileId(tile) ? unchecked((short)pathRegionGrid[tile]) : 0;
                if (region <= 0 || !seen.Add(region)) continue;
                if (landing)
                {
                    if (CanFinishClimbingMove(climber, unit, x, y, landingX, landingY)) scope.Reachable.Add(region);
                    continue;
                }
                int remaining = GroupCommandRules.MemberMoatRouteBudget;
                bool refreshed = false;
                if (ClassifyMemberRoute(unit, climber, scope.Player, x, y, cursor: false, fullField: false, ref remaining,
                        ref refreshed, null, out _, out SlotlessLadderApproach route) == ManualRegionAdmission.Reachable && route != null)
                {
                    scope.Reachable.Add(region);
                    if (scope.Landing == null)
                    {
                        var exit = tiles.GetTileVectorFromId(route.LastExitTile);
                        scope.Landing = (exit.X, exit.Y);
                    }
                }
            }
        }

        private void ClearLadderPlaces()
        {
            int* entry = (int*)((byte*)nativePathManager + LadderPlaceResultOffset);
            for (int i = 0; i < LadderPlaceResultLimit * 3; i++) entry[i] = 0;
        }

        // Case 0x18 orders a climbing ladderman like a walking one: it overwrites his climbing state 0x68 and routes him from
        // the middle of the ladder, although the landing (0x19AB10) restores the state from before the climb (+0x9CE) and
        // routes to +0x744/+0x746 anyway. So he would arrive without placing a ladder. Called for that 0x196280, after his
        // place and new state are written: the order goes to where the landing reads it, and the climb goes on.
        private bool HoldClimbingLadderman(SHCDESE.EventAPI.Units.UnitMoveHereEventArgs args)
        {
            LadderPlacementScope scope = ladderPlacement;
            if (disposed || scope == null || args.SkipOriginalFunction || !scope.Climbers.TryGetValue(args.UnitId, out ushort before) ||
                !APIShared.UnitAccess.TryGetById(args.UnitId, out GameUnit* unit, out _) || unit->r_TribeId != scope.TribeId ||
                unit->r_InterestingTodo1 != (ushort)PathConnectionClass.LadderClimb)
                return false;
            // The fall of a ladder that is being pushed over stays as it is.
            if (before != SlotlessLadderRuntime.TopplingState)
            {
                SlotlessLadderRuntime.SetStateAfterClimb(unit, unit->r_AIState);
                unit->r_TargetTilePositionX2 = (ushort)args.TileX;
                unit->r_TargetTilePositionY2 = (ushort)args.TileY;
                SlotlessLadderCandidate.Runtime?.RetargetClimb(args.UnitId, unit, args.TileX, args.TileY);
                TakeRestoredClimbingMoveOrders();
                climbingMoveOrders.Remove(args.UnitId);
                before = SlotlessLadderRuntime.ClimbingState;
            }
            unit->r_AIState = before;
            args.SkipOriginalFunction = true;
            args.ReturnValue = 1;
            return true;
        }

        private List<(int Place, int Wall)> ReadLadderPlaces()
        {
            var places = new List<(int Place, int Wall)>();
            int* entry = (int*)((byte*)nativePathManager + LadderPlaceResultOffset);
            for (int i = 0; i < LadderPlaceResultLimit && entry[0] != 0; i++, entry += 3)
                if (IsValidTileId(entry[0]) && IsValidTileId(entry[1])) places.Add((entry[0], entry[1]));
            return places;
        }

        // The ladder order's call of 0x123090. False: not such an order, or no place behind the ladders was found.
        private bool RunLadderPlaceConsumer(int tribeId)
        {
            LadderPlacementScope scope = ladderPlacement;
            if (disposed || scope == null || scope.TribeId != tribeId || scope.Reachable.Count == 0) return false;
            var places = SelectLadderPlaces(ReadLadderPlaces(), scope, tile => unchecked((short)pathRegionGrid[tile]));
            if (places.Count == 0)
            {
                // The wider flood may have displaced Vanilla's own places from the limited list.
                scope.Reachable.Clear();
                ClearLadderPlaces();
                searchLadderPlaces(nativePathManager, scope.WallTile, scope.Laddermen, scope.Source, scope.Player);
                return false;
            }
            WriteLadderPlaces(places);
            OrderLadderPlaces(tribeId, walked: false);
            return true;
        }

        private void WriteLadderPlaces(List<(int Place, int Wall)> places)
        {
            int* entry = (int*)((byte*)nativePathManager + LadderPlaceResultOffset);
            for (int i = 0; i < places.Count; i++, entry += 3)
            {
                entry[0] = places[i].Place;
                entry[1] = places[i].Wall;
                entry[2] = i + 1;
            }
            entry[0] = entry[1] = 0;
        }

        // Improved manual commands, players only: an AI chooses its walls and places itself.
        private void OrderLadderPlaces(int tribeId, bool walked = true)
        {
            LadderPlacementScope scope = ladderPlacement;
            if (scope == null || scope.TribeId != tribeId || !ManualCommandsEnabled ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) || tribe == null ||
                !ManualCommandOwner.Is(tribe->r_PlayerIdOwner)) return;
            var places = ReadLadderPlaces();
            if (places.Count < 2) return;
            // Standing ladders and own laddermen of other orders keep their places; the game itself would put two ladders on
            // one tile. The foot marker 0x800000 does not tell: it stays behind when a ladderman is deleted without dying.
            // The ordered laddermen all get a new place, so their old ones are free.
            var tiles = GameTileManagerAPI.Instance;
            var taken = new HashSet<int>();
            foreach (int id in APIShared.UnitAccess.GetAllReallyAliveUnits())
                if (APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit->r_UnitChimp == eChimps.CHIMP_TYPE_LADDERMAN &&
                    unit->r_TribeId != tribeId &&
                    (SlotlessLadderRuntime.TryGetStandingLadder(unit, out int x, out int y) ||
                     (unit->r_ControllableForPlayerId == tribe->r_PlayerIdOwner && !climbingMoveOrders.ContainsKey(id) &&
                      SlotlessLadderRuntime.TryGetOrderedLadderPlace(unit, out x, out y))) && x < MapWidth && y < MapWidth)
                    taken.Add(tiles.GetTileId(x, y));
            Func<int, int> region = tile => unchecked((short)pathRegionGrid[tile]);
            Func<int, (int X, int Y)> position = tile => { var at = tiles.GetTileVectorFromId(tile); return (at.X, at.Y); };
            var walks = new Dictionary<int, int>();
            int* entry = (int*)((byte*)nativePathManager + LadderPlaceResultOffset);
            for (int i = 0; i < LadderPlaceResultLimit && entry[0] != 0; i++, entry += 3) walks[entry[0]] = entry[2];
            // 0x123090 cannot measure a walk that starts at the far end of a ladder.
            int Walk(int tile)
            {
                if (walked || scope.Landing == null) return walks[tile];
                var (x, y) = position(tile);
                int dx = x - scope.Landing.Value.X, dy = y - scope.Landing.Value.Y;
                return dx * dx + dy * dy;
            }
            int TileAt(int x, int y) => (uint)x < MapWidth && (uint)y < MapWidth && tiles.GetTileId(x, y) is var tile && IsValidTileId(tile) ? tile : 0;
            // Only the sorting looks at the wall the ladder will lean on; the list keeps the game's own pairs.
            var listedWalls = new Dictionary<int, int>();
            foreach (var (place, wall) in places) listedWalls[place] = wall;
            var leaning = places.ConvertAll(entry => (entry.Place, entry.Wall == 0 ? 0 :
                LeaningWall(position(entry.Place), TileAt, tile => tileFlags[tile]) is var wall && wall != 0 ? wall : entry.Wall));
            WriteLadderPlaces(NearestLadderPlaces(leaning, scope, region, position, taken.Contains, Walk,
                (x, y) => TileAt(x, y) is var tile && tile != 0 ? region(tile) : 0).ConvertAll(entry => (entry.Place, listedWalls[entry.Place])));
        }

        // 0x6A560: the wall a ladder at this place leans on. The directions 0, 4, 2, 6, 1, 7, 3, 5; a low wall that is not
        // blocked, whoever owns it. 0: none, the ladder would not be placed.
        private static int LeaningWall((int X, int Y) place, Func<int, int, int> tileAt, Func<int, uint> flags)
        {
            foreach (var (dx, dy) in new[] { (0, -1), (0, 1), (1, 0), (-1, 0), (1, -1), (-1, -1), (1, 1), (-1, 1) })
            {
                int tile = tileAt(place.X + dx, place.Y + dy);
                if (tile != 0 && (flags(tile) & 0x400102u) == 0x100u) return tile;
            }
            return 0;
        }

        // The steps from one place to the others over connected ground around them.
        private static Dictionary<(int X, int Y), int> StepsBetweenPlaces((int X, int Y) start, List<(int X, int Y)> places,
            Func<int, int, int> regionAt)
        {
            const int margin = 8;
            int left = places.Min(tile => tile.X) - margin, right = places.Max(tile => tile.X) + margin;
            int top = places.Min(tile => tile.Y) - margin, bottom = places.Max(tile => tile.Y) + margin;
            int ground = regionAt(start.X, start.Y);
            var steps = new Dictionary<(int X, int Y), int> { [start] = 0 };
            var queue = new Queue<(int X, int Y)>();
            queue.Enqueue(start);
            while (queue.Count != 0)
            {
                var from = queue.Dequeue();
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var next = (X: from.X + dx, Y: from.Y + dy);
                    if (next.X < left || next.X > right || next.Y < top || next.Y > bottom || steps.ContainsKey(next) ||
                        regionAt(next.X, next.Y) != ground) continue;
                    // No step between two blocked corners.
                    if (dx != 0 && dy != 0 && regionAt(next.X, from.Y) != ground && regionAt(from.X, next.Y) != ground) continue;
                    steps[next] = steps[from] + 1;
                    queue.Enqueue(next);
                }
            }
            return steps;
        }

        // Places at a wall first, like the game's list, then those where surplus laddermen wait. Taken places go last,
        // then the ordered wall precedes others; at equal distance the given order (the walk) stays. Places behind the
        // wall follow those in front of it, however near: the laddermen would have to walk around the wall.
        private static List<(int Place, int Wall)> NearestLadderPlaces(List<(int Place, int Wall)> places, LadderPlacementScope scope,
            Func<int, int> region, Func<int, (int X, int Y)> position, Func<int, bool> taken, Func<int, int> walk,
            Func<int, int, int> regionAt)
        {
            var ordered = position(scope.WallTile);
            int Distance(int tile)
            {
                var at = position(tile);
                return (at.X - ordered.X) * (at.X - ordered.X) + (at.Y - ordered.Y) * (at.Y - ordered.Y);
            }
            bool OtherWall((int Place, int Wall) entry) => entry.Wall != 0 && scope.WallRegion > 0 && region(entry.Wall) != scope.WallRegion;
            // In front is the side of the shortest walk to the ordered spot. A place with the wall in between is more steps
            // away from there than its distance.
            const int spot = 3;
            var front = places.Where(entry => entry.Wall != 0 && !OtherWall(entry) && Distance(entry.Wall) <= spot * spot)
                .OrderBy(entry => walk(entry.Place)).Take(1).Select(entry => position(entry.Place)).ToList();
            var steps = front.Count == 0 ? null : StepsBetweenPlaces(front[0], places.ConvertAll(entry => position(entry.Place)), regionAt);
            bool Behind((int Place, int Wall) entry)
            {
                if (entry.Wall == 0 || steps == null) return false;
                var at = position(entry.Place);
                return !steps.TryGetValue(at, out int count) ||
                    count > Math.Max(Math.Abs(at.X - front[0].X), Math.Abs(at.Y - front[0].Y)) + 1;
            }
            return places.OrderBy(entry => entry.Wall == 0).ThenBy(entry => taken(entry.Place))
                .ThenBy(OtherWall).ThenBy(Behind)
                .ThenBy(entry => entry.Wall == 0 ? 0 : Distance(entry.Wall)).ThenBy(entry => Distance(entry.Place)).ToList();
        }

        // The places at the ordered wall, then those without a wall where Vanilla lets surplus laddermen wait. The flood
        // order stays. Without a place at the wall itself there is nothing to keep.
        private static List<(int Place, int Wall)> SelectLadderPlaces(List<(int Place, int Wall)> listed,
            LadderPlacementScope scope, Func<int, int> region)
        {
            var places = listed.FindAll(entry => entry.Wall != 0 && region(entry.Wall) == scope.WallRegion &&
                scope.Reachable.Contains(region(entry.Place)));
            if (places.Count != 0)
                places.AddRange(listed.FindAll(entry => entry.Wall == 0 && scope.Reachable.Contains(region(entry.Place))));
            return places;
        }

        // The search tests the answer for zero only.
        private int? AnswerLadderPlaceQuery(in PclReachabilityResult query)
        {
            if (query.NativeReturnRva != LadderPlaceQueryReturn) return null;
            LadderPlacementScope scope = ladderPlacement;
            return !disposed && scope != null && query.CurrentResult == 0 && query.Manager == nativePathManager &&
                query.Player == scope.Player && query.FirstComponent == scope.Source && scope.Reachable.Contains(query.SecondComponent)
                    ? query.SecondComponent : (int?)null;
        }
    }
}
