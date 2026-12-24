using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace InGameTestFramework
{
    // GRP-01 acceptance for the user-reported group fixes G15-G18 (Pathfinding/Anforderungen.md).
    // Reuses the hostile ring, own moat island, interior stairs, Hovel and first own ladder of the
    // combined ladder fixtures; adds a second ladder, a deployed own siege tower, a hostile tower
    // roof and the own Keep as targets. Every case observes the cursor, the accepted order per member,
    // the destination marker (+0x2D8/+0x2DA), moat crossing, ladder use, arrival and excluded members.
    internal static partial class PathfindingHoverSteps
    {
        private static int groupLadderId, groupTowerBuilding, groupRoofBuilding;
        private static uint groupLadderGlobal, groupTowerGlobal;
        private static int groupDryLadderSpread = -1;
        private static (int X, int Y) groupTowerWall, groupRoofTarget;
        private static List<(int X, int Y)> groupRoofTiles = new List<(int X, int Y)>();

        private sealed class GroupActor
        {
            internal int Id;
            internal uint Global;
            internal eChimps Type;
            internal bool Capable;
            internal (int X, int Y) Start, Rally, RallyLast;
            internal int Accepted, OnMoat, Climbed, OnTarget, OnTowerDeck;
            internal (int X, int Y) AcceptedTile, Marker;
            // Ladderman global IDs of the slotless ladders this member climbed.
            internal readonly HashSet<uint> Ladders = new HashSet<uint>();
            // Ladderman global ID of the first confirmed slotless approach (SlotlessLadderRuntime.Actors), 0 = none.
            internal uint BoundLadder;
            internal ((int X, int Y) Position, (int X, int Y) Target, int AIOrder, uint ContextTarget, int PlanIndex, int PlanLength) Before;
        }

        private sealed class GroupTarget
        {
            internal string Kind;
            internal (int X, int Y) Tile;
            internal int Building;
            internal Func<int, int, bool> Surface;
            internal Func<int, bool> Arrived;
            internal Func<bool> Hover;
        }

        private static void RegisterGroupRuleSteps()
        {
            Runner.Register("PathfindingGroupRules.ResetFixture", GroupResetFixture);
            Runner.Register("PathfindingGroupRules.SecondLadder", GroupSecondLadder);
            Runner.Register("PathfindingGroupRules.PrepareRoof", GroupPrepareRoof);
            Runner.Register("PathfindingGroupRules.DeploySiegeTower", GroupDeploySiegeTower);
            Runner.Register("PathfindingGroupRules.Move", GroupMove);
            Runner.Register("PathfindingGroupRules.AttackUnit", GroupAttackUnit);
            Runner.Register("PathfindingGroupRules.StartupLogScan", GroupStartupLogScan);
            Runner.Register("PathfindingGroupRules.SurveyMap", GroupSurveyMap);
            RegisterGroupPerfSteps();
            RegisterTestMapSteps();
            RegisterManualMassSteps();
            RegisterManualAssassinSteps();
        }

        // Statics survive QuitToMenu; every match that uses these steps starts with this reset.
        private static IEnumerable<Wait> GroupResetFixture(Step step)
        {
            groupLadderId = groupTowerBuilding = groupRoofBuilding = 0;
            groupLadderGlobal = groupTowerGlobal = 0;
            groupDryLadderSpread = -1;
            groupTowerWall = groupRoofTarget = default;
            groupRoofTiles = new List<(int X, int Y)>();
            AcceptLog.Info("PATHFINDING_GROUP_RESET");
            yield break;
        }

        private static List<(eChimps Type, bool Capable)> ParseGroupComposition(string text)
        {
            // "6xMACEMAN+1xARAB_ASSASIN|1xKNIGHT": members before '|' must receive the order, the rest must not.
            var result = new List<(eChimps, bool)>();
            string[] halves = text.Split('|');
            Runner.Require(halves.Length <= 2, $"composition {text} has more than one '|' separator");
            for (int half = 0; half < halves.Length; half++)
            foreach (string part in halves[half].Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int separator = part.IndexOf('x');
                int count = separator > 0 ? int.Parse(part.Substring(0, separator), CultureInfo.InvariantCulture) : 1;
                string name = separator > 0 ? part.Substring(separator + 1) : part;
                Runner.Require(Enum.TryParse("CHIMP_TYPE_" + name, false, out eChimps type) && Enum.IsDefined(typeof(eChimps), type),
                    $"unknown unit type {name} in composition {text}");
                for (int i = 0; i < count; i++) result.Add((type, half == 0));
            }
            Runner.Require(result.Any(member => member.Item2), $"composition {text} has no member that must move");
            return result;
        }

        private static bool IsGroupMoatTile(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            return tiles.IsTileInsideMapBounds(x, y) &&
                (tiles.GetTilePropertyFlag(tiles.GetTileId(x, y)) & TilePropertyFlag.IsMoat) != 0;
        }

        private static IEnumerable<(int X, int Y)> GroupSquare((int X, int Y) center, int radius)
        {
            for (int y = center.Y - radius; y <= center.Y + radius; y++)
            for (int x = center.X - radius; x <= center.X + radius; x++)
                yield return (x, y);
        }

        // Ordered free start tiles in one path component; the far end of the list serves as rally tiles.
        private static List<(int X, int Y)> GroupStartPool(string kind)
        {
            (int X, int Y) center;
            IEnumerable<(int X, int Y)> area;
            int region;
            switch (kind)
            {
                case "moat":
                {
                    var fixture = ladderBarrier ?? throw new StepFailure("the own moat island is not prepared");
                    // The test_pathfinding.map island keeps the map's moat ring (PathfindingTestMapSteps.cs).
                    if (fixture.Kind == TestMapMoatKind) VerifyTestMapMoat();
                    else
                    {
                        Runner.Require(fixture.Kind == "moat", "the group moat start needs the completed own moat ring");
                        VerifyLadderBarrierMoat(fixture.Start);
                    }
                    center = fixture.Start;
                    region = RegressionRegion(center);
                    area = GroupSquare(center, 3);
                    break;
                }
                case "dry":
                    center = (west - 4, wallCenter.Y + 1);
                    region = RegressionRegion(center);
                    area = Enumerable.Range(wallCenter.Y - 2, 8).SelectMany(y => Enumerable.Range(west - 11, 9).Select(x => (X: x, Y: y)));
                    break;
                case "keep":
                {
                    var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(owner);
                    center = (door.X, door.Y);
                    var nearest = GroupSquare(center, 3).Where(p => IsFreeGround(p.X, p.Y))
                        .OrderBy(p => Math.Abs(p.X - center.X) + Math.Abs(p.Y - center.Y)).FirstOrDefault();
                    Runner.Require(nearest != default, $"no free ground next to the own Keep door {center}");
                    region = RegressionRegion(nearest);
                    area = GroupSquare(center, 8);
                    break;
                }
                default:
                    if (!TryTestMapStartArea(kind, out center, out area)) throw new StepFailure($"unknown group start {kind}");
                    region = RegressionRegion(center);
                    break;
            }
            Runner.Require(region > 0, $"the {kind} start area has no path component at {center}");
            return area.Where(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == region)
                .OrderBy(p => Math.Max(Math.Abs(p.X - center.X), Math.Abs(p.Y - center.Y)))
                .ThenBy(p => Math.Abs(p.X - center.X) + Math.Abs(p.Y - center.Y)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
        }

        private static List<(int X, int Y)> GroupInteriorTiles()
        {
            int crest = RegressionRegion((west, wallCenter.Y));
            var anchor = (X: west + 2, Y: wallCenter.Y + 1);
            return Enumerable.Range(north + 1, south - north - 1)
                .SelectMany(y => Enumerable.Range(west + 1, east - west - 1).Select(x => (X: x, Y: y)))
                .Where(p => IsFreeGround(p.X, p.Y) && RegressionRegion(p) == crest &&
                    (GameTileManagerAPI.Instance.GetTilePropertyFlag(GameTileManagerAPI.Instance.GetTileId(p.X, p.Y)) & TilePropertyFlag.IsStairs) == 0)
                .OrderBy(p => Math.Abs(p.X - anchor.X) + Math.Abs(p.Y - anchor.Y)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
        }

        private static GroupTarget ResolveGroupTarget(string kind)
        {
            var tiles = GameTileManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            var testMapTarget = ResolveTestMapTarget(kind);
            if (testMapTarget != null) return testMapTarget;
            switch (kind)
            {
                case "crest":
                case "tower-crest":
                {
                    var tile = kind == "crest" ? (X: west, Y: wallCenter.Y + 1) : groupTowerWall;
                    Runner.Require(kind == "crest" || groupTowerBuilding != 0, "the siege tower is not deployed");
                    Runner.Require(IsStressWall(tiles, tile.X, tile.Y), $"{kind} target {tile} is not on the hostile wall");
                    return new GroupTarget
                    {
                        Kind = kind, Tile = tile,
                        Surface = (x, y) => IsStressWall(GameTileManagerAPI.Instance, x, y),
                        Arrived = IsOnWall,
                        Hover = () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0
                    };
                }
                case "inside":
                {
                    var interior = GroupInteriorTiles();
                    Runner.Require(interior.Count > 0, "no free interior ground connected to the crest (stairs missing)");
                    var tile = interior[0];
                    int region = RegressionRegion(tile);
                    return new GroupTarget
                    {
                        Kind = kind, Tile = tile,
                        Surface = (x, y) => x > west && x < east && y > north && y < south && RegressionRegion((x, y)) == region,
                        Arrived = IsInsideWall,
                        Hover = () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                            GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0
                    };
                }
                case "keep":
                {
                    int keep = players.GetPlayerKeepId(owner);
                    var tile = FindGroupKeepRoof(keep);
                    return new GroupTarget
                    {
                        Kind = kind, Tile = tile, Building = keep,
                        Surface = (x, y) => GameTileManagerAPI.Instance.GetTileBuildingId(GameTileManagerAPI.Instance.GetTileId(x, y)) == keep,
                        Arrived = id => IsGroupActorOnBuilding(id, keep),
                        Hover = () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keep
                    };
                }
                case "roof":
                {
                    int building = groupRoofBuilding;
                    Runner.Require(building != 0 && RegressionBuildingGlobal(groupRoofTarget) != 0, "the hostile tower roof is not prepared");
                    return new GroupTarget
                    {
                        Kind = kind, Tile = groupRoofTarget, Building = building,
                        Surface = (x, y) => GameTileManagerAPI.Instance.GetTileBuildingId(GameTileManagerAPI.Instance.GetTileId(x, y)) == building,
                        Arrived = id => IsGroupActorOnBuilding(id, building),
                        Hover = () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == building
                    };
                }
                default:
                    throw new StepFailure($"unknown group target {kind}");
            }
        }

        private static unsafe (int X, int Y) FindGroupKeepRoof(int keep)
        {
            Runner.Require(BuildingAccess.TryGetById(keep, out GameBuilding* entry, out _) && entry != null &&
                entry->r_PlayerIdOwner == owner && entry->r_GlobalId != 0, $"own Keep {keep} is not a live building of player {owner}");
            var tiles = GameTileManagerAPI.Instance;
            int x0 = entry->r_TilePositionXBegin, y0 = entry->r_TilePositionYBegin, size = (int)entry->r_OccupyTileGridSize;
            var center = (X: x0 + size / 2, Y: y0 + size / 2);
            var standable = GroupSquare(center, size).Where(p =>
                tiles.GetTileBuildingId(tiles.GetTileId(p.X, p.Y)) == keep && RegressionRegion(p) > 0).ToList();
            var roof = standable.Where(p => (tiles.GetTilePropertyFlag(tiles.GetTileId(p.X, p.Y)) & TilePropertyFlag.IsElevated) != 0).ToList();
            if (roof.Count == 0 && standable.Count > 0)
            {
                // Fallback if the Keep top carries no elevation flag: its highest standable footprint tiles.
                int top = standable.Max(p => tiles.GetTileHeight(tiles.GetTileId(p.X, p.Y)));
                roof = standable.Where(p => tiles.GetTileHeight(tiles.GetTileId(p.X, p.Y)) == top).ToList();
            }
            roof = roof.OrderBy(p => Math.Abs(p.X - center.X) + Math.Abs(p.Y - center.Y)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
            Runner.Require(roof.Count > 0, $"own Keep {keep} exposes no elevated tile with a path component");
            AcceptLog.Info($"PATHFINDING_GROUP_KEEP keep={keep}/{entry->r_GlobalId} type={entry->r_BuildingType} footprint=({x0},{y0})+{size} " +
                $"roofTiles={roof.Count} target={roof[0]}/{RegressionRegion(roof[0])}");
            return roof[0];
        }

        private static unsafe bool IsGroupActorOnBuilding(int id, int building)
        {
            lock (WorldActions.Engine())
            {
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit)) return false;
                var tiles = GameTileManagerAPI.Instance;
                int tile = tiles.GetTileId(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
                return tiles.GetTileBuildingId(tile) == building && unit->r_HeightElevation == tiles.GetTileHeight(tile);
            }
        }

        private static unsafe (int X, int Y) ReadGroupMarker(int id, uint global)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global
                    ? (unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY) : (-1, -1);
        }

        // Runs on the simulation tick. Records moat contact, the bound and climbed slotless ladder identities and
        // target-surface contact. A slotless climber is in the native climb state with portal id 0 and carries the
        // ladder's private serial; the ladder owns no native portal record.
        private static unsafe void ObserveGroupActors(List<GroupActor> actors, GroupTarget target, int tower = 0)
        {
            try
            {
                var tiles = GameTileManagerAPI.Instance;
                foreach (var actor in actors)
                {
                    if (!UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit) ||
                        unit->r_GlobalId != actor.Global) continue;
                    int x = unit->r_CurrentTilePositionX, y = unit->r_CurrentTilePositionY;
                    int tile = tiles.GetTileId(x, y);
                    if ((tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsMoat) != 0)
                        Interlocked.Exchange(ref actor.OnMoat, 1);
                    if (target != null && target.Surface(x, y)) Interlocked.Exchange(ref actor.OnTarget, 1);
                    if (tower != 0 && unit->N0000006A > 0 && tiles.GetTileBuildingId(tile) == tower)
                        Interlocked.Exchange(ref actor.OnTowerDeck, 1);
                    // Allocation-free readers: this runs every tick for every member (see SlotlessLadderState).
                    if (actor.BoundLadder == 0 && SlotlessLadderState.TryGetApproachGlobal(actor.Id, actor.Global, out uint bound))
                        actor.BoundLadder = bound;
                    if (!SlotlessLadderState.TryGetClimbGlobal(unit, out uint climbed)) continue;
                    Interlocked.Exchange(ref actor.Climbed, 1);
                    lock (actor.Ladders) actor.Ladders.Add(climbed);
                }
            }
            catch (Exception error) { AcceptLog.Warn("PATHFINDING_GROUP_OBSERVE_ERROR " + error.Message); }
        }

        private static bool IsGroupTowerSlot(GroupTarget target, int tower, int region, int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(x, y) || RegressionRegion((x, y)) != region) return false;
            int tile = tiles.GetTileId(x, y);
            int building = tiles.GetTileBuildingId(tile);
            const TilePropertyFlag structures = TilePropertyFlag.IsBuilding | TilePropertyFlag.IsWall |
                TilePropertyFlag.IsElevated | TilePropertyFlag.GoodsyardRelated;
            // After arrival, a legal ground slot is occupied by its assigned member.
            return target.Surface(x, y) || (tower > 0 && building == tower) ||
                (building == 0 && (tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsStairs) != 0) ||
                (building == 0 && (tiles.GetTilePropertyFlag(tile) & structures) == 0 && !IsGroupMoatTile(x, y));
        }

        private static unsafe bool ArrivedAtGroupTowerSlot(GroupActor actor, GroupTarget target, int tower)
        {
            lock (WorldActions.Engine())
            {
                if (!UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit) ||
                    unit->r_GlobalId != actor.Global || (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) != actor.Marker ||
                    (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2) != actor.Marker ||
                    unit->r_CurrentPathPlanIndex < unit->r_PathPlanLength) return false;
                var tiles = GameTileManagerAPI.Instance;
                return target.Surface(actor.Marker.X, actor.Marker.Y) ||
                    tiles.GetTileBuildingId(tiles.GetTileId(actor.Marker.X, actor.Marker.Y)) != tower || unit->N0000006A > 0;
            }
        }

        // G15 in the route graph model (Pathfinding WEG-05, ClassifyMemberRoute -> SlotlessLadderRuntime.TrySelectLadder):
        // in the click's member order (119F90 ordinals; the native roster follows the unit IDs, see SpawnGroupActors)
        // each member takes the installed ladder of its component pair with the lowest max axis distance from its own
        // tile to the entry + 8 x (confirmed participants + members of the same click that chose this ladder before it),
        // a ladder with 50 such participants is full, ties go to the lower ladderman ID. Returns the expected ladderman
        // global ID per member (0 = no ladder). Holds for members that reach every entry of the pair on a dry first stage.
        private static Dictionary<int, uint> ExpectSlotlessLadders(IEnumerable<GroupActor> members, (int X, int Y) target, out string description)
        {
            var ladders = SlotlessLadderState.Read(out bool accepting);
            Runner.Require(accepting && ladders.Count > 0, $"no slotless ladder accepts orders (ladders={ladders.Count} accepting={accepting})");
            var expected = new Dictionary<int, uint>();
            var notes = new List<string>();
            int destination = RegressionRegion(target);
            var pending = new Dictionary<int, int>();
            foreach (var actor in members.OrderBy(member => member.Id))
            {
                var tile = PathfindingShiftOrders.Tile(actor.Id);
                int source = RegressionRegion(tile);
                SlotlessLadderState.Ladder best = null;
                int bestScore = int.MaxValue;
                var scores = new List<string>();
                foreach (var ladder in ladders)
                {
                    pending.TryGetValue(ladder.Id, out int earlier);
                    int load = ladder.Participants + earlier;
                    if (!ladder.Connects(source, destination) || load >= SlotlessLadderState.ParticipantLimit) continue;
                    var entry = ladder.EntryFrom(source);
                    int score = Math.Max(Math.Abs(tile.X - entry.X), Math.Abs(tile.Y - entry.Y)) +
                        SlotlessLadderState.ParticipantCost * load;
                    scores.Add($"{ladder.Id}:{score}");
                    if (score < bestScore || score == bestScore && ladder.Id < best.Id)
                    {
                        best = ladder;
                        bestScore = score;
                    }
                }
                expected[actor.Id] = best?.GlobalId ?? 0;
                if (best != null) pending[best.Id] = (pending.TryGetValue(best.Id, out int taken) ? taken : 0) + 1;
                notes.Add($"{actor.Id}@{tile}->{best?.Id ?? 0}[{string.Join(",", scores)}]");
            }
            description = $"ladders=[{string.Join("; ", ladders)}] members=[{string.Join(" ", notes)}]";
            return expected;
        }

        private static string DescribeGroupActors(IEnumerable<GroupActor> actors) => string.Join("; ", actors.Select(actor =>
        {
            string ladders;
            lock (actor.Ladders) ladders = string.Join("/", actor.Ladders);
            return $"{actor.Id}/{actor.Global} {actor.Type} capable={actor.Capable} start={actor.Start} accepted={actor.Accepted}@{actor.AcceptedTile} " +
                $"marker={actor.Marker} moat={actor.OnMoat} climbed={actor.Climbed} bound={actor.BoundLadder} ladders=[{ladders}] " +
                $"onTarget={actor.OnTarget} onTowerDeck={actor.OnTowerDeck} " +
                $"now={DescribeRegressionActor(actor.Id)}";
        }));

        // A queued group waypoint is distributed over per-member slots (G18), so the excluded member
        // reaches a slot next to the clicked waypoint rather than the waypoint tile itself.
        private static bool NearQueueWaypoint((int X, int Y) tile, (int X, int Y) waypoint) =>
            Math.Max(Math.Abs(tile.X - waypoint.X), Math.Abs(tile.Y - waypoint.Y)) <= 2;

        private static List<GroupActor> SpawnGroupActors(List<(eChimps Type, bool Capable)> composition, List<(int X, int Y)> pool,
            bool excludedFirst, int onBuilding = 0)
        {
            int excluded = composition.Count(member => !member.Capable);
            Runner.Require(pool.Count >= composition.Count + 2 * excluded,
                $"start area offers {pool.Count} tiles, the group needs {composition.Count + 2 * excluded}");
            // Native roster order follows the unit IDs: spawning order chooses the likely leader.
            var ordered = excludedFirst ? composition.OrderBy(member => member.Capable ? 1 : 0).ToList() : composition;
            var actors = new List<GroupActor>();
            for (int i = 0; i < ordered.Count; i++)
            {
                int id = SpawnRegressionActor(owner, pool[i], ordered[i].Type, onBuilding);
                actors.Add(new GroupActor { Id = id, Global = ReadRegressionActorIdentity(id), Type = ordered[i].Type, Capable = ordered[i].Capable, Start = pool[i] });
            }
            int rally = pool.Count - 1;
            foreach (var actor in actors.Where(member => !member.Capable))
            {
                actor.Rally = pool[rally--];
                actor.RallyLast = pool[rally--];
            }
            return actors;
        }

        private static IEnumerable<Wait> RemoveGroupActors(List<GroupActor> actors)
        {
            foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            yield return new Until("group fixture actors retired", () =>
            {
                lock (WorldActions.Engine()) return actors.All(actor => RegressionIdentityRemoved(actor.Id, actor.Global));
            });
        }

        // args: <start moat|dry|keep|roof> <target crest|inside|tower-crest|keep|roof> <composition> [options]
        // options: formation, queue, excluded-first, require-ladder, record-ladder-spread, match-ladder-spread, tower-slots, deadline=<ticks>
        private static IEnumerable<Wait> GroupMove(Step step)
        {
            string startKind = step.Arg(0), targetKind = step.Arg(1);
            var composition = ParseGroupComposition(step.Arg(2));
            var options = new HashSet<string>(step.Args.Skip(3));
            bool formation = options.Contains("formation"), queue = options.Contains("queue");
            bool requireLadder = options.Contains("require-ladder");
            int deadline = options.Where(o => o.StartsWith("deadline=", StringComparison.Ordinal))
                .Select(o => int.Parse(o.Substring(9), CultureInfo.InvariantCulture)).DefaultIfEmpty(9000).First();
            string label = $"{step.Id}:{startKind}->{targetKind}";
            Runner.Require(!(formation && queue), "formation and queue cases are separate");
            GroupTarget target;
            int tower = 0, targetRegion = 0;
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine())
            {
                target = ResolveGroupTarget(targetKind);
                if (options.Contains("tower-slots"))
                {
                    Runner.Require(targetKind == "tower-crest" && IsTestMapBuildingLive(groupTowerBuilding, groupTowerGlobal),
                        "tower slot validation needs the deployed siege tower fixture");
                    tower = groupTowerBuilding;
                    targetRegion = RegressionRegion(target.Tile);
                    Runner.Require(targetRegion > 0, "the tower crest must have a walkable component");
                }
                if (startKind == "roof")
                {
                    Runner.Require(groupRoofBuilding != 0 && composition.All(member => member.Capable),
                        "roof starts need the prepared hostile tower and no excluded members");
                    pool = groupRoofTiles.Where(p => p != groupRoofTarget && UnitIdAtRegressionTile(p) == 0).ToList();
                }
                else pool = GroupStartPool(startKind);
                if (startKind != "keep" && targetKind != "keep" && targetKind != "roof" && startKind != "roof")
                    VerifyGroupLadders();
            }
            Func<int, int, bool> legalDestination = target.Surface;
            if (tower != 0) legalDestination = (x, y) => IsGroupTowerSlot(target, tower, targetRegion, x, y);
            var actors = SpawnGroupActors(composition, pool, options.Contains("excluded-first"), startKind == "roof" ? groupRoofBuilding : 0);
            var capable = actors.Where(actor => actor.Capable).ToList();
            var excluded = actors.Where(actor => !actor.Capable).ToList();
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var problems = new List<string>();
            int attackOrders = 0, lastPosts = 0, lastBeforeClick = 0, clicked = 0, spread = 0;
            bool finished = false;
            Action<int> observe = _ => ObserveGroupActors(actors, target, tower);
            var time = GameTimeManagerAPI.Instance;
            try
            {
                if (options.Contains("variants"))
                {
                    yield return new Until("all queue carriers are live", () => actors.All(actor => IsRegressionActorAlive(actor.Id, actor.Global)));
                    MarkVariantActors(actors);
                    if (queue && excluded.Count > 0)
                    {
                        var actor = excluded[0];
                        lock (WorldActions.Engine())
                        {
                            int region = RegressionRegion(actor.Start);
                            actor.Rally = FindGroundNear(actor.Start, region, 9, 18, (-1, 0));
                            var directions = new[] { (X: -1, Y: 0), (X: 0, Y: 1), (X: 0, Y: -1) };
                            Runner.Require(directions.Any(direction =>
                                TryFindGroundNear(actor.Rally, region, 8, 18, direction, out actor.RallyLast)),
                                "The excluded unit needs two separated queue waypoints on dry ground.");
                        }
                    }
                }
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                AcceptLog.Info($"PATHFINDING_GROUP_SETUP case={label} target={target.Tile} building={target.Building} tribe={tribe} " +
                    $"leader={GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe)} options=[{string.Join(",", options)}] members={DescribeGroupActors(actors)}");
                using var queued = queue && excluded.Count > 0
                    ? new PathfindingShiftOrders(actors.Select(actor => actor.Id).ToArray(), excluded[0].Rally, excluded[0].RallyLast) : null;
                time.OnTick += observe;
                // Subscribed before any preparatory order so an early queue waypoint cannot be missed.
                using var moveEvents = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.ReturnValue != 1) return;
                    var actor = actors.FirstOrDefault(member => member.Id == args.UnitId);
                    if (actor == null) return;
                    if (queued != null && actor == excluded[0] && NearQueueWaypoint((args.TileX, args.TileY), actor.RallyLast))
                    {
                        Interlocked.Increment(ref lastPosts);
                        if (Volatile.Read(ref clicked) == 0) Interlocked.Exchange(ref lastBeforeClick, 1);
                    }
                    if (Volatile.Read(ref clicked) == 0 || !target.Surface(args.TileX, args.TileY)) return;
                    lock (actors)
                    {
                        if (actor.Accepted != 0) return;
                        actor.Accepted = 1;
                        actor.AcceptedTile = (args.TileX, args.TileY);
                    }
                });
                using var targetEvents = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && Volatile.Read(ref clicked) != 0)
                        Interlocked.Increment(ref attackOrders);
                });
                if (queued != null)
                {
                    // The whole group queues two waypoints; the click must replace only the capable members' queues.
                    foreach (Wait wait in queued.SelectAndEnqueue(owner)) yield return wait;
                    var first = excluded[0];
                    // The first waypoint can be reached within a few ticks even at speed 40; the queue
                    // is running once the member left its start for either queued waypoint.
                    yield return new Until("the excluded member started its queued waypoints", () =>
                    {
                        var order = ReadRegressionOrder(first.Id, first.Global);
                        return order.Position != first.Start &&
                            (NearQueueWaypoint(order.Target, first.Rally) || NearQueueWaypoint(order.Target, first.RallyLast));
                    });
                }
                else if (excluded.Count > 0)
                {
                    lock (WorldActions.Engine())
                        foreach (var actor in excluded) MoveRegressionActor(actor.Id, actor.Rally);
                    yield return new Until("excluded members hold their own live Move before the group command", () =>
                        excluded.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                    foreach (var actor in excluded) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                }
                {
                    var preMarkers = actors.ToDictionary(actor => actor.Id, actor => ReadGroupMarker(actor.Id, actor.Global));
                    // Idle dry starts: the ladder each capable member must be bound to (queued or formation orders
                    // take other admission paths; moat starts use the moat-and-ladder route).
                    Dictionary<int, uint> expectedLadders = null;
                    if (requireLadder && startKind == "dry" && !queue && !formation)
                        lock (WorldActions.Engine())
                        {
                            expectedLadders = ExpectSlotlessLadders(capable, target.Tile, out string selection);
                            AcceptLog.Info($"PATHFINDING_GROUP_LADDER_SELECTION case={label} {selection}");
                        }
                    // Accepted moves after this point belong to the tested command.
                    Interlocked.Exchange(ref clicked, -1);
                    if (formation)
                        DispatchWallFormation(capable[0].Id, actors.Count, target.Tile);
                    else
                        foreach (Wait wait in RegressionClick(target.Tile, target.Hover, actual => cursor = actual)) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    Interlocked.Exchange(ref clicked, clickTick);
                    yield return new Until("every capable member received its order or the dispatch window closed", () =>
                        capable.All(actor => Volatile.Read(ref actor.Accepted) != 0) || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 60);
                    foreach (var actor in actors)
                    {
                        actor.Marker = ReadGroupMarker(actor.Id, actor.Global);
                        // A member whose native destination moved to a legal slot without an observed
                        // UnitMoveHere Post still received the order; Accepted=2 keeps that visible in the log.
                        lock (actors)
                            if (actor.Accepted == 0 && actor.Marker != preMarkers[actor.Id] && legalDestination(actor.Marker.X, actor.Marker.Y))
                                actor.Accepted = 2;
                    }
                    var movers = actors.Where(actor => actor.Accepted != 0).ToList();
                    AcceptLog.Info($"PATHFINDING_GROUP_MARKERS case={label} movers={movers.Count}/{capable.Count} " +
                        $"distinct={movers.Select(actor => actor.Marker).Distinct().Count()} markers=[{string.Join(" ", movers.Select(actor => $"{actor.Id}@{actor.Marker}"))}]");
                    if (queued == null)
                        foreach (var actor in excluded)
                        {
                            var after = ReadRegressionOrder(actor.Id, actor.Global);
                            if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder || after.ContextTarget != actor.Before.ContextTarget)
                                problems.Add($"excluded {actor.Id} order changed {actor.Before} -> {after}");
                        }
                    // Roof starts already stand on the target surface: there arrival means the own marker tile.
                    Func<GroupActor, bool> arrived = startKind == "roof"
                        ? actor => target.Arrived(actor.Id) && PathfindingShiftOrders.Tile(actor.Id) == actor.Marker
                        : (Func<GroupActor, bool>)(actor => target.Arrived(actor.Id));
                    if (tower != 0) arrived = actor => ArrivedAtGroupTowerSlot(actor, target, tower);
                    int lastLog = clickTick;
                    yield return new Until("all ordered members physically reached their destinations", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_GROUP_PROGRESS case={label} tick={now - clickTick} " +
                                $"arrived={movers.Count(arrived)}/{movers.Count} {DescribeGroupActors(movers)}");
                        }
                        // Without any ordered member there is nothing to wait for; the evaluation below fails the case.
                        return movers.All(arrived) || now >= clickTick + deadline;
                    });
                    if (!formation && !IsKeepMoveFeedback(cursor)) problems.Add($"cursor {cursor} offers no Move/Climb");
                    var missing = capable.Where(actor => actor.Accepted == 0).Select(actor => actor.Id).ToList();
                    if (missing.Count > 0) problems.Add($"capable members without an accepted order to the target surface: [{string.Join(",", missing)}]");
                    var unexpected = excluded.Where(actor => actor.Accepted != 0 || actor.OnTarget != 0).Select(actor => actor.Id).ToList();
                    if (unexpected.Count > 0) problems.Add($"excluded members moved to the target surface: [{string.Join(",", unexpected)}]");
                    if (Volatile.Read(ref attackOrders) != 0) problems.Add($"the Move issued {attackOrders} targeted tribe orders");
                    // G18 requires one distinct legal marker per moving member.
                    int distinct = movers.Select(actor => actor.Marker).Distinct().Count();
                    if (distinct != movers.Count) problems.Add($"G18 markers: {distinct} distinct for {movers.Count} moving members");
                    var invalidSlots = movers.Where(actor => !legalDestination(actor.Marker.X, actor.Marker.Y)).Select(actor => $"{actor.Id}@{actor.Marker}").ToList();
                    if (invalidSlots.Count > 0) problems.Add($"G18 markers outside the legal destinations: [{string.Join(",", invalidSlots)}]");
                    var late = movers.Where(actor => !arrived(actor)).Select(actor => actor.Id).ToList();
                    var markerOnly = excluded.Where(actor => actor.Marker != preMarkers[actor.Id] && legalDestination(actor.Marker.X, actor.Marker.Y))
                        .Select(actor => $"{actor.Id}@{actor.Marker}").ToList();
                    if (markerOnly.Count > 0) problems.Add($"excluded members got a destination on the target surface: [{string.Join(",", markerOnly)}]");
                    if (late.Count > 0) problems.Add($"members without physical arrival after {deadline} ticks: [{string.Join(",", late)}]");
                    if (tower != 0)
                    {
                        var crest = movers.Where(actor => target.Surface(actor.Marker.X, actor.Marker.Y)).ToList();
                        if (crest.Count == 0 || crest.Count == movers.Count)
                            problems.Add($"expected both crest and spill slots, got {crest.Count}/{movers.Count} markers on the crest");
                        var bypassedTower = crest.Where(actor => actor.OnTowerDeck == 0).Select(actor => actor.Id).ToList();
                        if (bypassedTower.Count > 0)
                            problems.Add($"crest-bound members without observed elevated tower passage: [{string.Join(",", bypassedTower)}]");
                    }
                    if (startKind == "moat")
                    {
                        var dry = movers.Where(actor => actor.OnMoat == 0).Select(actor => actor.Id).ToList();
                        if (dry.Count > 0) problems.Add($"members arrived without crossing the own moat: [{string.Join(",", dry)}]");
                    }
                    var ladderSubjects = new HashSet<uint>();
                    foreach (var actor in movers) lock (actor.Ladders) ladderSubjects.UnionWith(actor.Ladders);
                    spread = ladderSubjects.Count;
                    if (requireLadder)
                    {
                        var noLadder = movers.Where(actor => actor.Type != eChimps.CHIMP_TYPE_ARAB_ASSASIN && actor.Climbed == 0).Select(actor => actor.Id).ToList();
                        if (noLadder.Count > 0) problems.Add($"members reached the wall without a recorded ladder climb: [{string.Join(",", noLadder)}]");
                    }
                    if (expectedLadders != null)
                    {
                        var misbound = capable.Where(actor => actor.BoundLadder != expectedLadders[actor.Id])
                            .Select(actor => $"{actor.Id}:{actor.BoundLadder}!={expectedLadders[actor.Id]}").ToList();
                        if (misbound.Count > 0) problems.Add($"G15 slotless ladder selection differs (bound!=expected): [{string.Join(",", misbound)}]");
                    }
                    if (options.Contains("record-ladder-spread")) groupDryLadderSpread = spread;
                    if (options.Contains("match-ladder-spread") && (groupDryLadderSpread <= 0 || spread < groupDryLadderSpread))
                        problems.Add($"ladder distribution {spread} below the dry control {groupDryLadderSpread}");
                    if (queued != null)
                    {
                        var rider = excluded[0];
                        yield return new Until("the excluded member completed its preserved queue", () =>
                            Volatile.Read(ref lastPosts) > 0 && queued.Finished && NearQueueWaypoint(ReadRegressionOrder(rider.Id, rider.Global).Position, rider.RallyLast));
                        if (lastPosts != 1 || lastBeforeClick != 0)
                            problems.Add($"excluded queue: last waypoint posts={lastPosts} beforeClick={lastBeforeClick}");
                    }
                    else
                        foreach (var actor in excluded)
                        {
                            var after = ReadRegressionOrder(actor.Id, actor.Global);
                            if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder)
                                problems.Add($"excluded {actor.Id} final order changed {actor.Before} -> {after}");
                        }
                    finished = true;
                    Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
                }
            }
            finally
            {
                time.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_GROUP_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} cursor={cursor} " +
                    $"target={target.Tile} ladderSpread={spread} dryLadderSpread={groupDryLadderSpread} attackOrders={attackOrders} " +
                    $"problems=[{string.Join("; ", problems)}] members={DescribeGroupActors(actors)}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
        }

        private static void VerifyGroupLadders()
        {
            Runner.Require(regressionLadderId != 0 && IsRegressionActorAlive(regressionLadderId, regressionLadderGlobalId) &&
                SlotlessLadderState.IsInstalled(regressionLadderId, regressionLadderGlobalId),
                "the first own ladder is not attached: " + SlotlessLadderState.Describe(regressionLadderId, regressionLadderGlobalId));
            if (groupLadderId != 0)
                Runner.Require(IsRegressionActorAlive(groupLadderId, groupLadderGlobal) && SlotlessLadderState.IsInstalled(groupLadderId, groupLadderGlobal),
                    "the second own ladder was lost: " + SlotlessLadderState.Describe(groupLadderId, groupLadderGlobal));
        }

        // args: <start moat|dry> <composition> [excluded-first]
        private static IEnumerable<Wait> GroupAttackUnit(Step step)
        {
            string startKind = step.Arg(0);
            var composition = ParseGroupComposition(step.Arg(1));
            bool excludedFirst = step.Args.Skip(2).Contains("excluded-first");
            string label = $"{step.Id}:{startKind}->unit";
            (int X, int Y) defenderTile;
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine())
            {
                VerifyGroupLadders();
                // test_pathfinding.map: defender and ladder checks of the map fixture (PathfindingTestMapSteps.cs).
                if (!TryTestMapDefender(out defenderTile))
                {
                    Runner.Require(groupTowerBuilding == 0, "the unit attack fixture expects separate outside and crest components (no tower)");
                    Runner.Require(RegressionLadderConnects((west, wallCenter.Y), RegressionRegion((west - 2, wallCenter.Y)), RegressionRegion((west, wallCenter.Y))),
                        "the first own ladder must connect the dry approach and the crest");
                    var interior = GroupInteriorTiles();
                    Runner.Require(interior.Count > 1, "no free interior tile for the hostile defender");
                    defenderTile = interior[1];
                }
                pool = GroupStartPool(startKind);
            }
            // Spearmen push ladders (native defence); a held Swordsman keeps the ladder intact.
            int defender = SpawnRegressionActor(enemy, defenderTile, eChimps.CHIMP_TYPE_SWORDSMAN);
            uint defenderGlobal = ReadRegressionActorIdentity(defender);
            var actors = SpawnGroupActors(composition, pool, excludedFirst);
            var capable = actors.Where(actor => actor.Capable).ToList();
            var excluded = actors.Where(actor => !actor.Capable).ToList();
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var problems = new List<string>();
            long result = 0;
            int delivered = 0;
            uint health = 0, endHealth = 0;
            bool finished = false;
            Action<int> observe = _ => ObserveGroupActors(actors, null);
            var time = GameTimeManagerAPI.Instance;
            try
            {
                foreach (Wait wait in HoldRegressionDefender(defender, defenderTile)) yield return wait;
                lock (WorldActions.Engine()) SetGroupDefenderHealth(defender, defenderGlobal, 100000);
                health = ReadRegressionUnitHealth(defender);
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                if (excluded.Count > 0)
                {
                    lock (WorldActions.Engine())
                        foreach (var actor in excluded) MoveRegressionActor(actor.Id, actor.Rally);
                    yield return new Until("excluded members hold their own live Move before the attack", () =>
                        excluded.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                    foreach (var actor in excluded) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                }
                AcceptLog.Info($"PATHFINDING_GROUP_ATTACK_SETUP case={label} defender={defender}/{defenderGlobal}@{defenderTile} hp={health} tribe={tribe} " +
                    $"leader={GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe)} members={DescribeGroupActors(actors)}");
                time.OnTick += observe;
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.TribeId != tribe || args.AICommand != TribeAICommand.AttackUnit ||
                        args.TargetValue1 != defender || args.TargetValue2 != unchecked((int)defenderGlobal)) return;
                    result = args.ReturnValue;
                    Interlocked.Exchange(ref delivered, 1);
                }))
                {
                    foreach (Wait wait in RegressionClick(defenderTile, () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == defender,
                        actual => cursor = actual, defender)) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("native AttackUnit posted for the defender", () =>
                        Volatile.Read(ref delivered) != 0 || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 60);
                    int settle = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("member orders settled after the click", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= settle + 8);
                    var ordered = capable.Where(actor => ReadRegressionOrder(actor.Id, actor.Global).AIOrder == (int)TribeAICommand.AttackUnit).ToList();
                    foreach (var actor in excluded)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder || after.ContextTarget != actor.Before.ContextTarget)
                            problems.Add($"excluded {actor.Id} order changed {actor.Before} -> {after}");
                    }
                    int lastLog = clickTick;
                    yield return new Until("every capable member crossed the moat, climbed and the defender took damage", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_GROUP_PROGRESS case={label} tick={now - clickTick} defenderHp={ReadRegressionUnitHealth(defender)} {DescribeGroupActors(capable)}");
                        }
                        // A rejected click has nothing to observe; the evaluation below reports it.
                        if (Volatile.Read(ref delivered) == 0) return true;
                        bool members = capable.All(actor => (startKind != "moat" || actor.OnMoat != 0) && actor.Climbed != 0);
                        return members && ReadRegressionUnitHealth(defender) < health || now >= clickTick + 9000;
                    });
                    endHealth = ReadRegressionUnitHealth(defender);
                    bool attackCursor = cursor.File == 0x6B && cursor.Image == 0x20 && cursor.Command == 9 && cursor.Detail > 0;
                    if (!attackCursor) problems.Add($"cursor {cursor} offers no attack on the defender");
                    if (delivered == 0 || result != 1) problems.Add($"AttackUnit delivered={delivered} result={result}");
                    if (ordered.Count != capable.Count)
                        problems.Add($"capable members with AttackUnit order {ordered.Count}/{capable.Count}");
                    var missing = capable.Where(actor => startKind == "moat" && actor.OnMoat == 0 || actor.Climbed == 0).Select(actor => actor.Id).ToList();
                    if (missing.Count > 0) problems.Add($"members without moat crossing or ladder climb: [{string.Join(",", missing)}]");
                    if (endHealth >= health) problems.Add($"defender health unchanged {health}->{endHealth}");
                    foreach (var actor in excluded)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder || IsOnWall(actor.Id) || IsInsideWall(actor.Id))
                            problems.Add($"excluded {actor.Id} final order or position changed {actor.Before} -> {after}");
                    }
                    finished = true;
                    Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
                }
            }
            finally
            {
                time.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_GROUP_ATTACK_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} cursor={cursor} " +
                    $"defender={defender}/{defenderGlobal} hp={health}->{endHealth} result={result} inside={actors.Count(actor => IsInsideWall(actor.Id))} " +
                    $"problems=[{string.Join("; ", problems)}] members={DescribeGroupActors(actors)}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
                RemoveRegressionActor(defender, defenderGlobal);
            }
            foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
            yield return new Until("the defender retired and released its tile", () =>
            {
                lock (WorldActions.Engine()) return RegressionIdentityRemoved(defender, defenderGlobal) && UnitIdAtRegressionTile(defenderTile) == 0;
            });
        }

        private static unsafe void SetGroupDefenderHealth(int id, uint global, uint health)
        {
            Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global,
                "defender identity changed before its health reset");
            unit->r_MaxHealth = health;
            unit->r_CurrentHealth = health;
        }

        // args: [row offset from the ring centre, default 4]
        private static IEnumerable<Wait> GroupSecondLadder(Step step)
        {
            var wall = (X: west, Y: wallCenter.Y + step.Int(0, 4));
            int outside, crest;
            lock (WorldActions.Engine())
            {
                VerifyGroupLadders();
                outside = RegressionRegion((west - 2, wall.Y));
                crest = RegressionRegion(wall);
                Runner.Require(groupLadderId == 0 && outside > 0 && crest > 0 && outside != crest &&
                    IsStressWall(GameTileManagerAPI.Instance, wall.X, wall.Y) && IsFreeGround(west - 2, wall.Y),
                    $"second ladder site {wall} needs a free foot and distinct outside/crest components ({outside}/{crest})");
            }
            groupLadderId = SpawnRegressionActor(owner, (west - 2, wall.Y), eChimps.CHIMP_TYPE_LADDERMAN);
            yield return new Until("second ladderman leaves native initialization", () => IsAlive(groupLadderId));
            groupLadderGlobal = WallUnitGlobalId(groupLadderId);
            lock (WorldActions.Engine())
            {
                int tribe = EnsureRegressionTribe(owner, groupLadderId);
                Runner.Require(GameTribeManagerAPI.Instance.AttachLadderToWall(tribe, GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y)),
                    "native AttachLadderToWall rejected the second wall segment");
            }
            yield return new Until("the second own ladder connects the outside to the crest", () =>
                SlotlessLadderConnects(groupLadderId, groupLadderGlobal, wall, outside, crest, owner));
            lock (WorldActions.Engine())
                AcceptLog.Info($"PATHFINDING_GROUP_SECOND_LADDER unit={groupLadderId}/{groupLadderGlobal} wall={wall} components={outside}/{crest} " +
                    $"first={regressionLadderId}/{regressionLadderGlobalId} slotless=[{SlotlessLadderState.Describe(groupLadderId, groupLadderGlobal)}] " +
                    $"nativeRecord={DescribeNativeLadderRecord(groupLadderId)}");
        }

        // A hostile stone tower east of the ring (away from the ladder side and the moat island).
        private static IEnumerable<Wait> GroupPrepareRoof(Step step)
        {
            const eMappers mapper = eMappers.MAPPER_TOWER2;
            (int X, int Y) site;
            lock (WorldActions.Engine())
            {
                int size = BuildingScales.GetScale(mapper);
                // East of the ring first (away from the ladder side), then north and south of it.
                site = FindGroupBuildingSite(east + 6, east + 26, north - 6, south + 6, size, false);
                if (site == default) site = FindGroupBuildingSite(west - 6, east + 6, north - 26, north - 6, size, false);
                if (site == default) site = FindGroupBuildingSite(west - 6, east + 6, south + 6, south + 26, size, true);
                PlaceRegressionBuilding(site, mapper);
            }
            yield return new Until("hostile tower exists at its staged footprint", () => RegressionBuildingGlobal(site) != 0);
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("tower roof components are published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                groupRoofBuilding = BuildingIdAtRegressionTile(site);
                var tiles = GameTileManagerAPI.Instance;
                var roof = GroupSquare(site, 6).Where(p =>
                {
                    int id = tiles.GetTileId(p.X, p.Y);
                    return tiles.GetTileBuildingId(id) == groupRoofBuilding && RegressionRegion(p) > 0 &&
                        (tiles.GetTilePropertyFlag(id) & (TilePropertyFlag.IsElevated | TilePropertyFlag.IsWall)) != 0;
                }).GroupBy(RegressionRegion).OrderByDescending(group => group.Count()).FirstOrDefault()?
                    .OrderBy(p => p.Y).ThenBy(p => p.X).ToList() ?? new List<(int X, int Y)>();
                Runner.Require(roof.Count >= 4, $"hostile tower {groupRoofBuilding} exposes only {roof.Count} standable roof tiles in one component");
                groupRoofTarget = roof[roof.Count / 2];
                groupRoofTiles = roof;
                AcceptLog.Info($"PATHFINDING_GROUP_ROOF building={groupRoofBuilding}/{RegressionBuildingGlobal(site)} site={site} " +
                    $"roof={roof.Count}/{RegressionRegion(groupRoofTarget)} target={groupRoofTarget} tiles=[{string.Join(" ", roof)}]");
            }
        }

        private static (int X, int Y) FindGroupBuildingSite(int minX, int maxX, int minY, int maxY, int footprint, bool required)
        {
            var tiles = GameTileManagerAPI.Instance;
            var island = ladderBarrier?.Start;
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                if (island is { } moat && Math.Max(Math.Abs(x - moat.X), Math.Abs(y - moat.Y)) <= footprint + 10) continue;
                int height = tiles.IsTileInsideMapBounds(x, y) ? tiles.GetTileHeight(tiles.GetTileId(x, y)) : -1;
                if (height < 0) continue;
                if (Enumerable.Range(y - 2, footprint + 4).All(row => Enumerable.Range(x - 2, footprint + 4).All(column =>
                    IsFreeGround(column, row) && !IsGroupMoatTile(column, row) &&
                    tiles.GetTileHeight(tiles.GetTileId(column, row)) == height)))
                    return (x, y);
            }
            if (!required) return default;
            throw new StepFailure($"no clear flat site for a {footprint}x{footprint} tower around the ring (last area {minX}..{maxX}/{minY}..{maxY})");
        }

        // args: [row offset of the attacked wall tile from the ring centre, default -4]
        private static IEnumerable<Wait> GroupDeploySiegeTower(Step step)
        {
            var wall = (X: west, Y: wallCenter.Y + step.Int(0, -4));
            (int X, int Y) spawn;
            List<(int X, int Y)> crewTiles;
            int approach;
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(groupTowerBuilding == 0 && IsStressWall(tiles, wall.X, wall.Y), $"siege tower target {wall} is not a hostile wall tile");
                approach = RegressionRegion((west - 4, wallCenter.Y + 1));
                spawn = GroupSquare((west - 8, wall.Y), 2).Where(p => RegressionRegion(p) == approach &&
                        GroupSquare(p, 1).All(q => IsFreeGround(q.X, q.Y) && !IsGroupMoatTile(q.X, q.Y)))
                    .OrderBy(p => Math.Abs(p.X - (west - 8)) + Math.Abs(p.Y - wall.Y)).FirstOrDefault();
                Runner.Require(spawn != default, "no free 3x3 ground for the siege tower on the dry approach");
                var tower = spawn;
                crewTiles = GroupSquare(spawn, 4).Where(p => Math.Max(Math.Abs(p.X - tower.X), Math.Abs(p.Y - tower.Y)) >= 2 &&
                        p.X < tower.X && IsFreeGround(p.X, p.Y) && RegressionRegion(p) == approach)
                    .OrderBy(p => Math.Abs(p.X - tower.X) + Math.Abs(p.Y - tower.Y)).ThenBy(p => p.Y).Take(4).ToList();
                Runner.Require(crewTiles.Count == 4, "no free ground for four engineers behind the siege tower");
            }
            int towerUnit = SpawnRegressionActor(owner, spawn, eChimps.CHIMP_TYPE_SIEGE_TOWER);
            int[] crew = crewTiles.Select(tile => SpawnRegressionActor(owner, tile, eChimps.CHIMP_TYPE_ENGINEER)).ToArray();
            yield return new Until("siege tower and engineers leave native initialization", () => IsAlive(towerUnit) && crew.All(IsAlive));
            uint towerGlobal = ReadRegressionActorIdentity(towerUnit);
            uint[] crewGlobals = crew.Select(ReadRegressionActorIdentity).ToArray();
            lock (WorldActions.Engine())
                foreach (int engineer in crew)
                    Runner.Require(GameTribeManagerAPI.Instance.ManSiegeEquipmentEx(EnsureRegressionTribe(owner, engineer), towerUnit, unchecked((int)towerGlobal)),
                        $"native ManSiegeEquipment rejected engineer {engineer}");
            int start = Volatile.Read(ref FrameworkPlugin.Ticks), lastLog = start;
            yield return new Until("four engineers mounted the siege tower", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                bool mounted = crew.Select((id, i) => IsGroupEngineerMounted(id, crewGlobals[i])).All(value => value);
                if (now - lastLog >= 300 || mounted)
                {
                    lastLog = now;
                    AcceptLog.Info($"PATHFINDING_GROUP_TOWER_CREW tick={now - start} mounted={mounted} tower={DescribeRegressionActor(towerUnit)} " +
                        $"crew=[{string.Join("; ", crew.Select(DescribeRegressionActor))}]");
                }
                Runner.Require(now < start + 1500, "the engineers did not mount the siege tower within 1500 ticks");
                return mounted;
            });
            lock (WorldActions.Engine())
            {
                // A manned tower has no tribe; native accepted AttackWall from an own created tribe (CRENELATED_WALLS.md).
                int tribe = EnsureRegressionTribe(owner, towerUnit);
                Runner.Require(GameTribeManagerAPI.Instance.AttackWall(tribe, GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y)),
                    "native AttackWall rejected the manned siege tower");
            }
            start = lastLog = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the own siege tower deployed against the hostile wall", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                if (now - lastLog >= 300)
                {
                    lastLog = now;
                    AcceptLog.Info($"PATHFINDING_GROUP_TOWER_MOVE tick={now - start} tower={DescribeRegressionActor(towerUnit)}");
                }
                Runner.Require(now < start + 4000, "the siege tower did not deploy within 4000 ticks");
                lock (WorldActions.Engine()) return FindGroupDeployedTower(wall);
            });
            int published = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("deployed tower geometry is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= published + 25);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                int outside = RegressionRegion((west - 4, wallCenter.Y + 1)), crest = RegressionRegion(groupTowerWall);
                int inside = GroupInteriorTiles().Select(RegressionRegion).FirstOrDefault();
                AcceptLog.Info($"PATHFINDING_GROUP_TOWER building={groupTowerBuilding}/{groupTowerGlobal} unit={towerUnit}/{towerGlobal} " +
                    $"attackedWall={wall} deckWall={groupTowerWall} components outside={outside} crest={crest} inside={inside} " +
                    $"island={RegressionRegion(ladderBarrier?.Start ?? default)} struct={(int)eStructs.STRUCT_SIEGE_TOWER}");
                Runner.Require(outside > 0 && outside == crest, $"the deployed tower did not join the dry approach and the crest ({outside}/{crest})");
            }
        }

        private static unsafe bool IsGroupEngineerMounted(int id, uint global)
        {
            lock (WorldActions.Engine())
                // Mounted crew: native action state 5 (TrappedUnitRescueTest siege fixture, catapult crew).
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    unit->r_GlobalId == global && unit->r_AIState == 5;
        }

        private static unsafe bool FindGroupDeployedTower((int X, int Y) wall)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int y = wall.Y - 4; y <= wall.Y + 4; y++)
            for (int x = wall.X - 5; x < wall.X; x++)
            {
                int building = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
                if (building == 0 || !BuildingAccess.TryGetById(building, out GameBuilding* entry, out _) || entry == null ||
                    entry->r_BuildingType != eStructs.STRUCT_SIEGE_TOWER || entry->r_PlayerIdOwner != owner ||
                    entry->r_AliveState != AliveState.IsAlive) continue;
                groupTowerBuilding = building;
                groupTowerGlobal = entry->r_GlobalId;
                int size = Math.Max(1, (int)entry->r_OccupyTileGridSize);
                groupTowerWall = (west, entry->r_TilePositionYBegin + size / 2);
                return true;
            }
            return false;
        }

        // First line of every game start in the appended BepInEx log (no fixed BepInEx version).
        private static readonly Regex BepInExSessionStart =
            new Regex(@"^\[Message:\s+BepInEx\] BepInEx .* - Stronghold Crusader Definitive Edition", RegexOptions.CultureInvariant);

        // args: [success regex] [failure regex]. Passes only when this game session logged the RedBird thread-patch
        // prelink success line (Shared/APIShared RedBirdThreadPatchPrelink, once per process) and no prelink failure.
        private static IEnumerable<Wait> GroupStartupLogScan(Step step)
        {
            // Every pattern skips this step's own summary line, which quotes matched lines (repeated runs per session).
            const string notSummary = "^(?!.*PATHFINDING_PRELINK_SCAN)";
            var success = new Regex(notSummary + "(?:.*(?:" + step.Arg(0, "RedBird thread-patch imports bound before the first suspending patch") + "))",
                RegexOptions.CultureInvariant);
            string failure = step.Arg(1, "(?i:exception|error|failed|DllNotFound|EntryPointNotFound|MarshalDirective)");
            const string related = "Prelink|WindowsThreadMethods|ThreadPatchScope|thread-patch imports";
            // The helper's Warning when binding fails, or any prelink-related line that reports a failure.
            var bad = new Regex(notSummary + "(?:.*thread-patch imports could not be bound|(?=.*(?:" + related + "))(?=.*(?:" + failure + ")))",
                RegexOptions.CultureInvariant);
            var monoLoad = new Regex(notSummary + ".*RedBird.*(TypeLoadException|MissingMethodException|EntryPointNotFoundException|MarshalDirectiveException|DllNotFoundException)",
                RegexOptions.CultureInvariant);
            // AppendLog keeps earlier sessions in the imported log; only this session counts.
            long session = AcceptLog.LastPosition(BepInExSessionStart);
            int successes = AcceptLog.Count(session, success), failures = AcceptLog.Count(session, bad), loads = AcceptLog.Count(session, monoLoad);
            AcceptLog.Info($"PATHFINDING_PRELINK_SCAN sessionFrom={session} success={successes} failures={failures} redbirdLoadErrors={loads} " +
                $"last=[{AcceptLog.Last(session, success) ?? "none"}] lastFailure=[{AcceptLog.Last(session, bad) ?? AcceptLog.Last(session, monoLoad) ?? "none"}]");
            Runner.Require(successes > 0, "the startup log of this session lacks the RedBird thread-patch prelink success line");
            Runner.Require(failures == 0 && loads == 0, "the startup log reports a failing RedBird prelink or Mono load error");
            yield break;
        }

        // Read-only survey of a user map. args: "name:x,y" points and one optional "bbox:x0,y0,x1,y1".
        private static IEnumerable<Wait> GroupSurveyMap(Step step)
        {
            lock (WorldActions.Engine()) LogGroupSurvey(step.Args);
            yield break;
        }

        private static unsafe void LogGroupSurvey(string[] args)
        {
            var tiles = GameTileManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            var owners = tiles.GetWallOwnerLayer();
            int local = WorldActions.Local();
            AcceptLog.Info($"PATHFINDING_SURVEY map={tiles.GetCurrentMapSize()} local={local}");
            for (int player = 1; player <= 8; player++)
            {
                int keep = players.GetPlayerKeepId(player);
                if (keep <= 0) continue;
                var door = players.GetPlayerKeepDoorPosition(player);
                AcceptLog.Info($"PATHFINDING_SURVEY_KEEP player={player} keep={keep} position={players.GetPlayerKeepPosition(player)} " +
                    $"door=({door.X},{door.Y}) allied={players.IsPlayerAlliedTo(local, player)}");
            }
            foreach (string arg in args)
            {
                int colon = arg.IndexOf(':');
                if (colon <= 0) continue;
                string name = arg.Substring(0, colon);
                int[] values = arg.Substring(colon + 1).Split(',').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                if (name == "bbox" && values.Length == 4)
                {
                    var walls = new SortedDictionary<int, int>();
                    var moats = new SortedDictionary<string, int>();
                    for (int y = values[1]; y <= values[3]; y++)
                    for (int x = values[0]; x <= values[2]; x++)
                    {
                        if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                        int id = tiles.GetTileId(x, y);
                        TilePropertyFlag flags = tiles.GetTilePropertyFlag(id);
                        if ((flags & TilePropertyFlag.IsWall) != 0)
                        {
                            int wallOwner = (owners[id] & 7) + 1;
                            walls[wallOwner] = walls.TryGetValue(wallOwner, out int count) ? count + 1 : 1;
                        }
                        if ((flags & TilePropertyFlag.IsMoat) != 0)
                        {
                            string key = tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) && !work.IsNull
                                ? $"owner{work.Pointer->r_OwnerPlayerId}/progress{work.Pointer->r_Progress}" : "no-task";
                            moats[key] = moats.TryGetValue(key, out int count) ? count + 1 : 1;
                        }
                    }
                    AcceptLog.Info($"PATHFINDING_SURVEY_BBOX {arg} wallsByOwner=[{string.Join(" ", walls.Select(p => $"p{p.Key}:{p.Value}"))}] " +
                        $"moats=[{string.Join(" ", moats.Select(p => $"{p.Key}:{p.Value}"))}]");
                    continue;
                }
                if (values.Length != 2 || !tiles.IsTileInsideMapBounds(values[0], values[1]))
                {
                    AcceptLog.Info($"PATHFINDING_SURVEY_POINT {arg} outside-map");
                    continue;
                }
                int tile = tiles.GetTileId(values[0], values[1]);
                int building = tiles.GetTileBuildingId(tile);
                string buildingState = building > 0 && BuildingAccess.TryGetById(building, out GameBuilding* entry, out _) && entry != null
                    ? $"{building}/{entry->r_BuildingType}/owner{entry->r_PlayerIdOwner}" : building.ToString(CultureInfo.InvariantCulture);
                string moat = tiles.TryGetMoatWorkTaskAtTile(values[0], values[1], out var task) && !task.IsNull
                    ? $"owner{task.Pointer->r_OwnerPlayerId}/progress{task.Pointer->r_Progress}" : "none";
                AcceptLog.Info($"PATHFINDING_SURVEY_POINT {name}=({values[0]},{values[1]}) flags={tiles.GetTilePropertyFlag(tile)} " +
                    $"height={tiles.GetTileHeight(tile)} region={RegressionRegion((values[0], values[1]))} wallOwner={(owners[tile] & 7) + 1} " +
                    $"building={buildingState} unit={tiles.GetTileUnitId(tile)} moatTask={moat}");
            }
        }
    }
}
