using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    // Placing a ladder at a wall that the laddermen reach only over other ladders (a second wall behind the first).
    // Laddermen climb only when a mod permits it (LadderClimbers); without the permission nothing here acts.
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
    // ground route. RunLadderPlaceConsumer keeps the places behind the ladders instead, nearest to the wall first.
    // Simulation state only.
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        internal const int LadderPlaceSearchRva = 0xDC900, LadderPlaceSearchLength = 0x45C, LadderPlaceQueryReturn = 0xDCAC0;
        internal const string LadderPlaceSearchSha256 = "DAF270D0B9FB9544F3B6D58456C98D75A17989D8D571CF3A4B6C8AC2E3B6142C";
        // Path manager result triples (place, wall, unused), places at a wall first; the flood ends at this depth.
        private const int LadderPlaceResultOffset = 0x1B344, LadderPlaceResultLimit = 500, LadderPlaceDepth = 10;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void LadderPlaceSearchDelegate(IntPtr manager, int wallTile, int laddermen, int source, int player);
        private LadderPlaceSearchDelegate searchLadderPlaces;

        private sealed class LadderPlacementScope
        {
            internal int TribeId, WallTile, WallRegion, Laddermen, Player, Source;
            internal readonly HashSet<int> Reachable = new HashSet<int>();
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
                searchLadderPlaces == null || !settings.EnableMod || !IsValidTileId(args.TargetValue1) ||
                SlotlessLadderCandidate.Runtime?.HasActiveLadders != true ||
                !TryCaptureOrderedActiveGroupUnits(nativeTribeManager, args.TribeId, out int[] units) || units.Length == 0 ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                !APIShared.UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* leader, out _) ||
                (uint)leader->r_CurrentTilePositionX >= MapWidth || (uint)leader->r_CurrentTilePositionY >= MapWidth)
                return;

            // 0xDC900 receives the PCL of the leader's current tile and his player.
            int start = GameTileManagerAPI.Instance.GetTileId(leader->r_CurrentTilePositionX, leader->r_CurrentTilePositionY);
            int source = IsValidTileId(start) ? unchecked((short)pathRegionGrid[start]) : 0;
            if (source <= 0) return;
            int laddermen = 0, climber = 0, player = leader->r_ControllableForPlayerId;
            foreach (int id in units)
            {
                if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit->r_UnitChimp != eChimps.CHIMP_TYPE_LADDERMAN)
                    continue;
                // One list serves all laddermen of the order: every one of them must be able to follow.
                if (!CanClimbSlotlessLadders(unit)) return;
                laddermen++;
                GetNativeMovementStart(unit, out int x, out int y);
                if (climber == 0 && (uint)x < MapWidth && (uint)y < MapWidth &&
                    unchecked((short)pathRegionGrid[GameTileManagerAPI.Instance.GetTileId(x, y)]) == source) climber = id;
            }
            if (climber == 0) return;
            searchLadderPlaces(nativePathManager, args.TargetValue1, laddermen, source, player);
            int wallRegion = unchecked((short)pathRegionGrid[args.TargetValue1]);
            if (wallRegion <= 0) return;
            foreach (var (_, wall) in ReadLadderPlaces())
                if (wall != 0 && pathRegionGrid[wall] == wallRegion) return;

            var scope = new LadderPlacementScope
            {
                TribeId = args.TribeId, WallTile = args.TargetValue1, WallRegion = wallRegion, Laddermen = laddermen,
                Player = player, Source = source
            };
            CollectLadderPlaceRegions(scope, climber, args.TargetValue1);
            if (scope.Reachable.Count != 0) ladderPlacement = scope;
            Shared.DevDiag.Log(() => $"LADDER_PLACEMENT tribe={args.TribeId} wall={args.TargetValue1} laddermen={laddermen} " +
                $"player={player} source={source} overLadders=[{string.Join(",", scope.Reachable)}]");
        }

        // The regions within the flood's depth, each decided by its tile nearest to the wall.
        private void CollectLadderPlaceRegions(LadderPlacementScope scope, int climber, int wallTile)
        {
            if (!APIShared.UnitAccess.TryGetById(climber, out GameUnit* unit, out _)) return;
            var tiles = GameTileManagerAPI.Instance;
            var wall = tiles.GetTileVectorFromId(wallTile);
            var seen = new HashSet<int> { scope.Source };
            for (int distance = 1; distance <= LadderPlaceDepth; distance++)
            for (int dy = -distance; dy <= distance; dy++)
            for (int dx = -distance; dx <= distance; dx += Math.Abs(dy) == distance ? 1 : 2 * distance)
            {
                int x = wall.X + dx, y = wall.Y + dy;
                if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                int tile = tiles.GetTileId(x, y);
                int region = IsValidTileId(tile) ? unchecked((short)pathRegionGrid[tile]) : 0;
                if (region <= 0 || !seen.Add(region)) continue;
                int remaining = GroupCommandRules.MemberMoatRouteBudget;
                bool refreshed = false;
                if (ClassifyMemberRoute(unit, climber, scope.Player, x, y, cursor: false, fullField: false, ref remaining,
                        ref refreshed, null, out _, out SlotlessLadderApproach route) == ManualRegionAdmission.Reachable && route != null)
                    scope.Reachable.Add(region);
            }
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
            if (disposed || scope == null || scope.TribeId != tribeId) return false;
            var places = SelectLadderPlaces(ReadLadderPlaces(), scope, tile => unchecked((short)pathRegionGrid[tile]));
            if (places.Count == 0)
            {
                // The wider flood may have displaced Vanilla's own places from the limited list.
                ladderPlacement = null;
                searchLadderPlaces(nativePathManager, scope.WallTile, scope.Laddermen, scope.Source, scope.Player);
                return false;
            }
            int* entry = (int*)((byte*)nativePathManager + LadderPlaceResultOffset);
            for (int i = 0; i < places.Count; i++, entry += 3)
            {
                entry[0] = places[i].Place;
                entry[1] = places[i].Wall;
                entry[2] = i + 1;
            }
            entry[0] = entry[1] = 0;
            return true;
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
