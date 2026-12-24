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
using System.Threading;

namespace InGameTestFramework
{
    // WEG-05 route chains (Pathfinding/Anforderungen.md): obstacles in any order and number, observed per member in
    // single player. Fixture: a larger hostile ring near the own Keep (PathfindingRouteChain.Ring) whose courtyard holds
    // interior stairs from the crest, an own finished moat island (target inner-island) and a free-standing hostile wall
    // (crest2) with an own ladder from the courtyard; the outer own moat island, the first own ladder and the stairs come
    // from the existing combined-ladder fixtures; an own gate enclosure (TOR-01, known gap #1) can later be closed by an
    // own moat ring (gate -> moat -> ladder). A third player's ladder on the ring checks the owner filter of ladder edges
    // (allied allowed, hostile excluded) and, with a full own ladder (50 participants), the G15 choice of the other ladder.
    // Every case observes cursor, accepted order per member, G18 markers, moat entries, ladder climbs per ladder identity,
    // gate passage, physical arrival and the unchanged live order (or Shift queue) of excluded members.
    internal static partial class PathfindingHoverSteps
    {
        private const int ChainIslandRadius = 3, ChainGateMoatRadius = 9, ChainGateSiteRadius = 14;
        private const int ChainInnerWallOffset = 7, ChainInnerWallHalf = 4;
        // Minimum Chebyshev distance of near=<ladder> starts from that ladder's foot (its ladderman stands there).
        private const int ChainForeignLadderClearance = 3;

        private sealed class ChainLadder
        {
            internal int Id, Owner, Outside, Crest;
            internal uint Global;
            internal (int X, int Y) Wall;
            internal IDisposable Protection;
            // A foreign owner's AI stays suspended while its ladder is a fixture (RegressionAiOrderScope): run 034 lost
            // the third player's installed ladder within one case after the placement step had restored that AI.
            internal IDisposable AiSuspension;
        }

        private sealed class ChainActor
        {
            internal int Id;
            internal uint Global;
            internal eChimps Type;
            internal bool Capable;
            internal (int X, int Y) Start, Rally, RallyLast, AcceptedTile, Marker;
            internal int Accepted, OnTarget, OnGate, MoatEntries, Climbs;
            internal bool WasMoat, WasClimbing;
            // Ladderman global ID of the first slotless approach after the click (0 = none).
            internal uint FirstBound;
            internal readonly HashSet<uint> Climbed = new HashSet<uint>();
            internal readonly HashSet<uint> Approached = new HashSet<uint>();
            internal ((int X, int Y) Position, (int X, int Y) Target, int AIOrder, uint ContextTarget, int PlanIndex, int PlanLength) Before;
        }

        private static readonly Dictionary<string, ChainLadder> chainLadders = new Dictionary<string, ChainLadder>(StringComparer.Ordinal);
        private static LadderBarrierFixture chainGate;
        private static (int X, int Y) chainIsland, chainCrest2, chainStairExit, chainGateMoatCenter;
        private static int chainInnerWallX, chainThird;
        // Set only by a completed Ring step of the current match, so later steps fail fast instead of using stale geometry.
        private static bool chainRingReady;

        private static void RequireChainRing() =>
            Runner.Require(chainRingReady, "the route chain ring of this match is not prepared (PathfindingRouteChain.Ring failed or did not run)");

        private static void RegisterRouteChainSteps()
        {
            Runner.Register("PathfindingRouteChain.Ring", ChainRing);
            Runner.Register("PathfindingRouteChain.Courtyard", ChainCourtyard);
            Runner.Register("PathfindingRouteChain.Gate", ChainGateFixture);
            Runner.Register("PathfindingRouteChain.GateMoat", ChainGateMoat);
            Runner.Register("PathfindingRouteChain.Teams", ChainTeams);
            Runner.Register("PathfindingRouteChain.PlaceLadder", ChainPlaceLadder);
            Runner.Register("PathfindingRouteChain.Move", ChainMove);
            Runner.Register("PathfindingRouteChain.LadderCapacity", ChainLadderCapacity);
            Runner.Register("PathfindingRouteChain.Reset", ChainReset);
        }

        // Statics survive QuitToMenu; protections are R3 subscriptions and must not outlive their match.
        private static void ResetChainState()
        {
            foreach (var ladder in chainLadders.Values)
            {
                ladder.Protection?.Dispose();
                ladder.AiSuspension?.Dispose();
            }
            chainLadders.Clear();
            chainGate = null;
            chainIsland = chainCrest2 = chainStairExit = chainGateMoatCenter = default;
            chainInnerWallX = chainThird = 0;
            chainRingReady = false;
        }

        private static IEnumerable<Wait> ChainReset(Step step)
        {
            ResetChainState();
            AcceptLog.Info("PATHFINDING_ROUTECHAIN_RESET");
            yield break;
        }

        private static bool ChainSwitch(Dictionary<string, string> args, string key)
        {
            Runner.Require(args.TryGetValue(key, out string value) && (value == "on" || value == "off"), $"argument {key}=on|off is required");
            return value == "on";
        }

        // ---- Fixtures ---------------------------------------------------------------------------------

        // Own completed moat brushes (3x3). PlaceMapperItem only posts the placement; the native chore digs it some ticks
        // later and checks the Keep build range then (series 25, PathfindingGateAssassinTroopSteps.ReqPlaceMoat: brushes
        // far from the own Keep were dropped after the range was restored). The extended range is therefore held until
        // every brush tile carries a completed own moat record or 80 ticks passed; missing tiles are logged per tile.
        private static IEnumerable<Wait> ChainPlaceMoat(string what, List<(int X, int Y)> cells)
        {
            var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
            int previous, nativeRange;
            (int X, int Y) keep;
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var position = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(owner);
                keep = ((int)position.X, (int)position.Y);
                nativeRange = GameBuildingManagerAPI.Instance.GetKeepProximityRange(tiles.GetCurrentMapSize());
                previous = range.GetValue();
                var blocked = cells.SelectMany(cell => GroupSquare(cell, 1)).Where(p => !IsFreeGround(p.X, p.Y)).Distinct().ToList();
                Runner.Require(blocked.Count == 0, $"the {what} moat site is not clear ground: {string.Join(" ", blocked.Take(12))}");
                range.SetValue(tiles.GetCurrentMapSize());
            }
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            string missing = null;
            try
            {
                lock (WorldActions.Engine())
                {
                    int brush = (int)eMappers.MAPPER_DUGMOAT;
                    Runner.Require(EngineInterface.StartMapperItem(brush) == brush, "completed moat brush unavailable");
                    try
                    {
                        foreach (var cell in cells) EngineInterface.PlaceMapperItem(brush, cell.X, cell.Y, 0, owner, true, false, 1);
                    }
                    finally { EngineInterface.StartMapperItem(0); }
                }
                yield return new Until($"the {what} moat chore dug every brush tile or 80 ticks passed", () =>
                {
                    lock (WorldActions.Engine()) missing = ChainMissingMoat(cells);
                    return missing == null || Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 80;
                });
            }
            finally { lock (WorldActions.Engine()) range.SetValue(previous); }
            AcceptLog.Info($"PATHFINDING_ROUTECHAIN_MOAT what={what} brushes={cells.Count} ticks={Volatile.Read(ref FrameworkPlugin.Ticks) - start} " +
                $"ownKeep={keep} nativeKeepRange={nativeRange} previousOverride={previous} " +
                $"keepDistance={cells.Min(cell => PerfChebyshev(cell, keep))}..{cells.Max(cell => PerfChebyshev(cell, keep))} missing=[{missing ?? "none"}]");
        }

        // null when every 3x3 tile of the brushes is moat with an own record (same rule as PerfVerifyRing); otherwise count and per-tile state.
        private static unsafe string ChainMissingMoat(IEnumerable<(int X, int Y)> cells)
        {
            var tiles = GameTileManagerAPI.Instance;
            var missing = new List<string>();
            foreach (var p in cells.SelectMany(cell => GroupSquare(cell, 1)).Distinct())
            {
                TilePropertyFlag flags = tiles.GetTilePropertyFlag(tiles.GetTileId(p.X, p.Y));
                bool task = tiles.TryGetMoatWorkTaskAtTile(p.X, p.Y, out var work) && !work.IsNull;
                if ((flags & TilePropertyFlag.IsMoat) == 0 || !task || work.Pointer->r_OwnerPlayerId != owner)
                    missing.Add($"{p}/{flags}/{(task ? $"owner={work.Pointer->r_OwnerPlayerId}/progress={work.Pointer->r_Progress}" : "no task")}");
            }
            return missing.Count == 0 ? null : $"{missing.Count}: {string.Join(" ", missing.Take(16))}";
        }

        // Hostile ring like PathfindingRegression.ClosedWallNearOwnKeep, but with a courtyard large enough for stairs,
        // an inner moat island and a free-standing inner wall. Sets the shared ring statics, so the existing ladder,
        // moat island and group helpers work on it unchanged.
        // args: moat=on|off manual=on|off [half=<h1,h2,...>, each >= 9; default 9,10]
        private static IEnumerable<Wait> ChainRing(Step step)
        {
            var args = PerfArgs(step);
            bool moats = ChainSwitch(args, "moat"), manual = ChainSwitch(args, "manual");
            int[] halves = (args.TryGetValue("half", out string text) ? text : "9,10").Split(',')
                .Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
            Runner.Require(halves.Length > 0 && halves.All(h => h >= 9), "the route chain courtyard needs a ring half width of at least 9");
            RequireCursorLayout();
            ReadEffectiveSettings(moats, manual);
            PrepareRegressionWallReference();
            ResetChainState();
            var tiles = GameTileManagerAPI.Instance;
            int half = 0;
            (int X, int Y) keep;
            lock (WorldActions.Engine())
            {
                var position = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(owner);
                keep = ((int)position.X, (int)position.Y);
                foreach (int candidate in halves)
                {
                    int h = candidate;
                    var own = keep;
                    var center = Enumerable.Range(h + 26, 16).SelectMany(distance => new[]
                        {
                            (X: own.X + distance, Y: own.Y), (X: own.X - distance, Y: own.Y),
                            (X: own.X, Y: own.Y + distance), (X: own.X, Y: own.Y - distance)
                        })
                        .FirstOrDefault(c => Enumerable.Range(c.Y - h - 4, 2 * h + 9).All(y =>
                            Enumerable.Range(c.X - h - 4, 2 * h + 9).All(x => IsFreeGround(x, y) &&
                                tiles.GetTileHeight(tiles.GetTileId(x, y)) == 8)));
                    if (center == default) continue;
                    wallCenter = center;
                    half = h;
                    break;
                }
                Runner.Require(half > 0, $"no clear flat site for a hostile ring of half width {string.Join("/", halves)} near the own Keep {keep}");
                west = wallCenter.X - half; east = wallCenter.X + half;
                north = wallCenter.Y - half; south = wallCenter.Y + half;
            }
            // The courtyard's own moat island is dug before the hostile walls exist (run 026: brushes inside the finished
            // ring, ~34 tiles from the own Keep, left 63 of 72 tiles undug, see ChainPlaceMoat).
            var island = (X: wallCenter.X - 1, Y: wallCenter.Y + 3);
            foreach (Wait wait in ChainPlaceMoat("courtyard-island", PerfRingBrushes(island, ChainIslandRadius).ToList())) yield return wait;
            lock (WorldActions.Engine())
            {
                Runner.Require(ChainMissingMoat(PerfRingBrushes(island, ChainIslandRadius)) == null, "the courtyard moat island was not dug");
                WithLadderBarrierBuildRange(() =>
                {
                    BuildWallRing(enemy);
                    foreach (var point in RingTiles())
                        if (!IsStressWall(tiles, point.X, point.Y))
                            GameBuildingManagerAPI.Instance.CreateWall(enemy, point.X, point.Y, point.X, point.Y, eMappers.MAPPER_WALL);
                });
            }
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the hostile route chain ring is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            CheckWalls(enemy);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                // The ring centre lies on the island moat; a dry courtyard tile in the south-west stands for the inside.
                int inside = RegressionRegion((west + 2, south - 2)), outside = RegressionRegion((west - 4, wallCenter.Y));
                Runner.Require(inside > 0 && outside > 0 && inside != outside, $"the route chain ring did not separate ground components: {inside}/{outside}");
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_RING center={wallCenter} half={half} ownKeep={keep} owner={owner} enemy={enemy} " +
                    $"components={inside}/{outside} moats={moats} manual={manual} island={island}/{RegressionRegion(island)}");
                chainIsland = island;
                chainRingReady = true;
            }
        }

        // Interior stairs from the west crest, an own finished moat island and a free-standing hostile wall (crest2).
        // Layout relative to the ring centre C (half >= 9): stairs on the west wall in rows north+2..north+4 (or the
        // north wall), island ring C+(-1,+3) +-4 with a 3x3 dry interior, inner wall x = C.X+7, rows C.Y-4..C.Y+4, with a
        // free column to the east wall so its crest is a separate component. Needs the first own ladder.
        private static IEnumerable<Wait> ChainCourtyard(Step step)
        {
            RequireChainRing();
            var island = (X: wallCenter.X - 1, Y: wallCenter.Y + 3);
            int wallX = wallCenter.X + ChainInnerWallOffset;
            int top = wallCenter.Y - ChainInnerWallHalf, bottom = wallCenter.Y + ChainInnerWallHalf;
            lock (WorldActions.Engine())
            {
                Runner.Require(regressionLadderId != 0 && east - wallCenter.X >= 9 && south - wallCenter.Y >= 9 && chainIsland == island,
                    "the courtyard needs the route chain ring (half >= 9) with its moat island and the first own ladder");
                chainStairExit = BuildChainStairs();
                Runner.Require(GroupSquare(island, 1).All(p => IsFreeGround(p.X, p.Y)), $"the inner moat island interior {island} is not clear ground");
                Runner.Require(Enumerable.Range(top - 1, bottom - top + 3).All(y => Enumerable.Range(wallX - 2, 4).All(x => IsFreeGround(x, y))),
                    $"the inner wall site x={wallX} rows {top}..{bottom} is not clear courtyard ground");
                var players = GamePlayerManagerAPI.Instance;
                const eGoods stone = eGoods.STORED_STONE_BLOCKS;
                for (int i = 0; i < 4 && players.GetGoodAmount(enemy, stone) < 2 * (bottom - top + 1); i++) players.TryAddGood(enemy, stone, 25);
                Runner.Require(players.GetGoodAmount(enemy, stone) >= bottom - top + 1, "the inner wall needs native stone");
                WithLadderBarrierBuildRange(() => GameBuildingManagerAPI.Instance.CreateWall(enemy, wallX, top, wallX, bottom, eMappers.MAPPER_WALL));
            }
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the stairs and the inner wall are published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 23);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                PerfVerifyRing(island, ChainIslandRadius);
                var tiles = GameTileManagerAPI.Instance;
                var missing = Enumerable.Range(top, bottom - top + 1).Where(y => !IsStressWall(tiles, wallX, y)).ToList();
                Runner.Require(missing.Count == 0, $"the inner hostile wall lacks rows [{string.Join(",", missing)}] at x={wallX}");
                int crest1 = RegressionRegion((west, wallCenter.Y + 1)), yard = RegressionRegion(chainStairExit), inner = RegressionRegion(island);
                int crest2 = RegressionRegion((wallX, wallCenter.Y)), foot = RegressionRegion((wallX - 2, wallCenter.Y));
                Runner.Require(crest1 > 0 && yard == crest1 && inner > 0 && inner != yard && crest2 > 0 && crest2 != crest1 && foot == yard,
                    $"courtyard components: crest1={crest1} stairsExit={yard} island={inner} crest2={crest2} innerLadderFoot={foot}");
                chainIsland = island;
                chainInnerWallX = wallX;
                chainCrest2 = (wallX, wallCenter.Y + 2);
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_COURTYARD stairsExit={chainStairExit} island={island}/{inner} innerWall=x{wallX}:{top}..{bottom}/{crest2} " +
                    $"crest1={crest1} crest2Target={chainCrest2}");
            }
        }

        // Native stairs need a plain high wall tile (same rule as BuildLadderBuildingMoatStairs); tried on the west wall
        // north of the centre first, then on the north wall near the west corner, away from the island and inner wall.
        private static (int X, int Y) BuildChainStairs()
        {
            var tiles = GameTileManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            var faces = Enumerable.Range(north + 2, 3).Select(y => (Wall: (X: west, Y: y), Inward: (X: 1, Y: 0)))
                .Concat(Enumerable.Range(west + 2, 3).Select(x => (Wall: (X: x, Y: north), Inward: (X: 0, Y: 1)))).ToList();
            const TilePropertyFlag nativeAttachment = TilePropertyFlag.IsWall | TilePropertyFlag.CrenelatedLow | TilePropertyFlag.GoodsyardRelated;
            var rejected = new List<string>();
            (int X, int Y) exit = default;
            WithLadderBarrierBuildRange(() =>
            {
                foreach (var face in faces)
                {
                    (int X, int Y) Tile(int distance) => (face.Wall.X + distance * face.Inward.X, face.Wall.Y + distance * face.Inward.Y);
                    TilePropertyFlag Flags((int X, int Y) point) => tiles.GetTilePropertyFlag(tiles.GetTileId(point.X, point.Y));
                    if ((Flags(face.Wall) & nativeAttachment) != TilePropertyFlag.IsWall ||
                        tiles.GetTileHeight(tiles.GetTileId(face.Wall.X, face.Wall.Y)) <= 16 ||
                        !Enumerable.Range(1, 7).Select(Tile).All(point => IsFreeGround(point.X, point.Y))) continue;
                    var first = Tile(1);
                    var last = Tile(6);
                    buildings.CreateWall(enemy, first.X, first.Y, last.X, last.Y, eMappers.MAPPER_STAIR);
                    if ((Flags(first) & TilePropertyFlag.IsStairs) != 0)
                    {
                        exit = Tile(7);
                        return;
                    }
                    Runner.Require(Enumerable.Range(1, 7).Select(Tile).All(point => IsFreeGround(point.X, point.Y)),
                        $"native stair attempt partly changed the courtyard at {first}");
                    rejected.Add($"{face.Wall}->{last}");
                }
            });
            Runner.Require(exit != default, $"native stairs could not attach to the checked inner wall lines: {string.Join(", ", rejected)}");
            AcceptLog.Info($"PATHFINDING_ROUTECHAIN_STAIRS exit={exit} rejected=[{string.Join(", ", rejected)}]");
            return exit;
        }

        // Own small gatehouse with a closed own wall enclosure (the combined-ladder gate fixture) on a clear site of the
        // ring's dry approach component, far from the ring and the outer moat island.
        private static IEnumerable<Wait> ChainGateFixture(Step step)
        {
            RequireChainRing();
            var fixture = new LadderBarrierFixture
            {
                Kind = "gate",
                Approach = (west - 4, wallCenter.Y + 1),
                Crest = (west, wallCenter.Y + 1)
            };
            chainGate = null;
            lock (WorldActions.Engine())
            {
                Runner.Require(regressionLadderId != 0 && ladderBarrier != null, "the route chain gate needs the first own ladder and the outer moat island");
                int approach = RegressionRegion(fixture.Approach);
                int reach = east - wallCenter.X;
                var island = ladderBarrier.Start;
                var site = FindPerfSite(approach, ChainGateSiteRadius, p =>
                    PerfChebyshev(p, wallCenter) > ChainGateSiteRadius + reach + 6 && PerfChebyshev(p, island) > ChainGateSiteRadius + 12, true);
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_GATE_SITE site={site} approach={fixture.Approach}/{approach}");
                WithLadderBarrierBuildRange(() => PlaceLadderBarrierGate(fixture, site, owner));
            }
            yield return new Until("native small gatehouse endpoints are initialized", () => LadderBarrierGateGeometryReady(fixture));
            lock (WorldActions.Engine()) WithLadderBarrierBuildRange(() => BuildLadderBarrierGateEnclosure(fixture, owner));
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the gate enclosure is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine()) Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
            // As in PrepareLadderBarrier: the portal records follow the rebuilt components a few ticks later.
            yield return new Until("portal records reflect the rebuilt path components", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 23);
            lock (WorldActions.Engine())
            {
                VerifyChainGate(fixture, RegressionRegion(fixture.Approach));
                chainGate = fixture;
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_GATE gate={fixture.Gate}/{fixture.GateGlobal} start={fixture.Start}/{RegressionRegion(fixture.Start)} " +
                    $"depth={fixture.GateDepthDirection} outside={RegressionRegion(fixture.Approach)}");
            }
        }

        private static unsafe void VerifyChainGate(LadderBarrierFixture fixture, int outside)
        {
            int start = RegressionRegion(fixture.Start);
            Runner.Require(start > 0 && outside > 0 && start != outside && RegressionRegion(fixture.Companion) == start &&
                IsFreeGround(fixture.Start.X, fixture.Start.Y), $"gate enclosure components start={start} outside={outside}");
            Runner.Require(GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByBuildingId(fixture.Gate, out PathConnectionRecord* gate) && gate != null &&
                gate->r_SubjectGlobalId == fixture.GateGlobal && gate->r_OwnerOrAccessPlayerId == owner && gate->r_IsEnabledOrOpen != 0 &&
                (gate->r_PathComponentA == start && gate->r_PathComponentB == outside || gate->r_PathComponentB == start && gate->r_PathComponentA == outside),
                $"the own open gate does not connect the enclosure {start} with {outside}");
        }

        // Closes the ground in front of the own gate with an own finished moat ring (3x3 brushes, radius 9 around the
        // enclosure centre): enclosure -> gate -> front ground -> moat -> dry approach -> first own ladder.
        private static IEnumerable<Wait> ChainGateMoat(Step step)
        {
            RequireChainRing();
            var fixture = chainGate ?? throw new StepFailure("the route chain gate is not prepared");
            var dir = fixture.GateDepthDirection;
            (int X, int Y) Depth(int depth) => (fixture.Start.X + (depth - 6) * dir.X, fixture.Start.Y + (depth - 6) * dir.Y);
            var center = Depth(3);
            var front = Depth(-3);
            int approach;
            lock (WorldActions.Engine())
            {
                approach = RegressionRegion(fixture.Approach);
                VerifyChainGate(fixture, approach);
                Runner.Require(IsFreeGround(front.X, front.Y) && RegressionRegion(front) == approach, $"the ground in front of the gate {front} is not on the approach");
            }
            foreach (Wait wait in ChainPlaceMoat("gate-ring", PerfRingBrushes(center, ChainGateMoatRadius).ToList())) yield return wait;
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the gate moat ring is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine()) Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
            yield return new Until("portal records reflect the rebuilt path components", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 23);
            lock (WorldActions.Engine())
            {
                PerfVerifyRing(center, ChainGateMoatRadius);
                int start = RegressionRegion(fixture.Start), shore = RegressionRegion(front);
                int reach = ChainGateMoatRadius + 4;
                var beyond = new[] { (center.X + reach, center.Y), (center.X - reach, center.Y), (center.X, center.Y + reach), (center.X, center.Y - reach) };
                Runner.Require(shore > 0 && shore != approach && shore != start && beyond.Any(p => RegressionRegion(p) == approach),
                    $"the gate moat ring did not isolate the gate front: start={start} front={shore} approach={approach} " +
                    $"beyond=[{string.Join(" ", beyond.Select(p => RegressionRegion(p)))}]");
                VerifyChainGate(fixture, shore);
                chainGateMoatCenter = center;
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_GATE_MOAT center={center} radius={ChainGateMoatRadius} front={front}/{shore} start={start} approach={approach}");
            }
        }

        // args: third=ally|hostile. Local player and the ring owner get fixed teams 1 and 2; the third player (the second
        // DoNothing lord) joins team 1 or plays alone on team 3. It stays hostile to the ring owner, so its ladderman may
        // attach to the ring.
        private static IEnumerable<Wait> ChainTeams(Step step)
        {
            RequireChainRing();
            var args = PerfArgs(step);
            Runner.Require(args.TryGetValue("third", out string relation) && (relation == "ally" || relation == "hostile"), "argument third=ally|hostile is required");
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                if (chainThird == 0)
                    chainThird = players.GetAlivePlayerIds().Where(id => id != owner && id != enemy && players.GetPlayerKeepId(id) > 0)
                        .OrderBy(id => id).FirstOrDefault();
                Runner.Require(chainThird > 0, "the ladder owner cases need a third living player with a Keep");
                SetChainTeams(relation == "ally");
            }
            yield break;
        }

        private static void SetChainTeams(bool thirdAllied)
        {
            var players = GamePlayerManagerAPI.Instance;
            players.SetPlayerTeam(owner, 1);
            players.SetPlayerTeam(enemy, 2);
            players.SetPlayerTeam(chainThird, thirdAllied ? 1 : 3);
            Runner.Require(players.IsPlayerAlliedTo(owner, chainThird) == thirdAllied && !players.IsPlayerAlliedTo(owner, enemy) &&
                !players.IsPlayerAlliedTo(chainThird, enemy), $"team setup failed: owner={owner} enemy={enemy} third={chainThird} allied={thirdAllied}");
            AcceptLog.Info($"PATHFINDING_ROUTECHAIN_TEAMS owner={owner}/{players.GetPlayerTeam(owner)} enemy={enemy}/{players.GetPlayerTeam(enemy)} " +
                $"third={chainThird}/{players.GetPlayerTeam(chainThird)} thirdAllied={thirdAllied}");
        }

        // args: <label> <owner own|third> <site west:<row offset from the ring centre>|inner>
        private static IEnumerable<Wait> ChainPlaceLadder(Step step)
        {
            RequireChainRing();
            string label = step.Arg(0), who = step.Arg(1), site = step.Arg(2);
            Runner.Require(label != "own" && !chainLadders.ContainsKey(label), $"ladder label {label} is reserved or already placed");
            int player = who == "own" ? owner : who == "third" ? chainThird : 0;
            Runner.Require(player > 0, $"ladder owner {who} is unknown (third needs PathfindingRouteChain.Teams first)");
            (int X, int Y) wall;
            if (site == "inner")
            {
                Runner.Require(chainInnerWallX != 0, "the inner wall is not prepared");
                wall = (chainInnerWallX, wallCenter.Y);
            }
            else
            {
                Runner.Require(site.StartsWith("west:", StringComparison.Ordinal), $"unknown ladder site {site}");
                wall = (west, wallCenter.Y + int.Parse(site.Substring(5), CultureInfo.InvariantCulture));
            }
            var foot = (X: wall.X - 2, Y: wall.Y);
            int outside, crest;
            lock (WorldActions.Engine())
            {
                outside = RegressionRegion(foot);
                crest = RegressionRegion(wall);
                Runner.Require(IsStressWall(GameTileManagerAPI.Instance, wall.X, wall.Y) && IsFreeGround(foot.X, foot.Y) &&
                    IsFreeGround(wall.X - 1, wall.Y) && outside > 0 && crest > 0 && outside != crest,
                    $"ladder site {wall} needs a hostile wall, a free foot and distinct ground/crest components ({outside}/{crest})");
            }
            var suspend = player != owner ? new RegressionAiOrderScope(player) : null;
            int id;
            uint global;
            try
            {
                id = SpawnRegressionActor(player, foot, eChimps.CHIMP_TYPE_LADDERMAN);
                global = ReadRegressionActorIdentity(id);
            }
            catch
            {
                suspend?.Dispose();
                throw;
            }
            // Registered before any wait so a failed placement is still disposed by the next reset.
            var ladder = new ChainLadder
            {
                Id = id, Global = global, Owner = player, Wall = wall, Outside = outside, Crest = crest,
                // A foreign ladderman next to the test actors must not be killed by their automatic engagement.
                Protection = player != owner ? ProtectRegressionActor(id, global) : null,
                AiSuspension = suspend
            };
            chainLadders[label] = ladder;
            yield return new Until("the ladderman leaves native initialization", () => { lock (WorldActions.Engine()) return IsAlive(id); });
            lock (WorldActions.Engine())
            {
                int tribe = player == owner ? EnsureRegressionTribe(owner, id) : AssignTargetLadderFixtureTribe(player, id);
                Runner.Require(GameTribeManagerAPI.Instance.AttachLadderToWall(tribe, GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y)),
                    $"native AttachLadderToWall rejected the {label} ladder of player {player}");
            }
            yield return new Until($"the {label} ladder connects {outside} and {crest}", () => SlotlessLadderConnects(id, global, wall, outside, crest, player));
            lock (WorldActions.Engine())
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_LADDER label={label} owner={player} unit={id}/{global} wall={wall} components={outside}/{crest} " +
                    $"slotless=[{SlotlessLadderState.Describe(id, global)}] nativeRecord={DescribeNativeLadderRecord(id)}");
        }

        private static (int Id, uint Global) ChainLadderIdentity(string label)
        {
            if (label == "own") return (regressionLadderId, regressionLadderGlobalId);
            Runner.Require(chainLadders.TryGetValue(label, out var ladder), $"ladder {label} is not placed");
            return (ladder.Id, ladder.Global);
        }

        private static SlotlessLadderState.Ladder ChainLadderState(string label)
        {
            var (id, global) = ChainLadderIdentity(label);
            Runner.Require(SlotlessLadderState.TryGet(id, global, out var ladder) && ladder.Installed,
                $"ladder {label} is not installed: {SlotlessLadderState.Describe(id, global)} ladderman={DescribeChainLadderman(id, global)}");
            return ladder;
        }

        // Native fields of the member rule's gate (GRP-02): AI state (207 skipped, 0x6A melee contact), the +0x428 mark
        // and the +0x442 group-command constant.
        private static unsafe string DescribeChainMemberGate(int id)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null
                    ? $"aiState={unit->r_AIState} mark428={unit->N000000D8} group442={unit->N000000DB}" : "gate=removed";
        }

        // Native melee state: the contact step 195170 writes AI state 0x6A and the opponent into GameUnit.r_AttackingUnitId
        // (native +0x996); 1853F0 -> 1976C0 ends the fight once the opponent is gone (FBCB9319, MANUAL_GROUP_ADMISSION.md).
        private const int ManualMeleeAiState = 0x6A;

        // Lock-free like ObserveChainActors: the simulation tick reads its own unit records.
        private static unsafe (bool Alive, int State, int Attacking, bool Climbing) ReadChainMelee(int id, uint global)
        {
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) ||
                unit->r_GlobalId != global) return (false, -1, 0, false);
            return (true, unit->r_AIState, unit->r_AttackingUnitId, SlotlessLadderState.TryGetClimb(unit, out _));
        }

        // Why TryReadInstalled refused: identity, life, native AI state (installed = 3), position and foot marker.
        private static unsafe string DescribeChainLadderman(int id, uint global)
        {
            lock (WorldActions.Engine())
            {
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null) return $"{id}/removed";
                var tiles = GameTileManagerAPI.Instance;
                int x = unit->r_CurrentTilePositionX, y = unit->r_CurrentTilePositionY;
                string flags = tiles.IsTileInsideMapBounds(x, y) ? tiles.GetTilePropertyFlag(tiles.GetTileId(x, y)).ToString() : "off-map";
                return $"{DescribeRegressionActor(id)} sameIdentity={unit->r_GlobalId == global} aiState={unit->r_AIState} " +
                    $"player={unit->r_ControllableForPlayerId} direction={(short)unit->r_MovementDirection} tileFlags={flags}";
            }
        }

        private static void VerifyChainLadders()
        {
            ChainLadderState("own");
            foreach (string label in chainLadders.Keys) ChainLadderState(label);
        }

        // ---- Starts and targets -----------------------------------------------------------------------

        private static List<(int X, int Y)> ChainStartPool(string kind, string near)
        {
            List<(int X, int Y)> pool;
            switch (kind)
            {
                case "dry":
                case "moat":
                    pool = GroupStartPool(kind);
                    break;
                case "crest":
                {
                    // Ring crest tiles next to the first own ladder; its landing and the crest target stay free.
                    var tiles = GameTileManagerAPI.Instance;
                    int crest = RegressionRegion((west, wallCenter.Y + 1));
                    var anchor = (X: west, Y: wallCenter.Y + 2);
                    pool = RingTiles().Where(p => p != (west, wallCenter.Y) && p != (west, wallCenter.Y + 1) &&
                            IsStressWall(tiles, p.X, p.Y) && RegressionRegion(p) == crest && UnitIdAtRegressionTile(p) == 0)
                        .OrderBy(p => PerfChebyshev(p, anchor)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
                    break;
                }
                case "gate":
                {
                    var fixture = chainGate ?? throw new StepFailure("the route chain gate is not prepared");
                    int region = RegressionRegion(fixture.Start);
                    pool = GroupSquare(fixture.Start, 5).Where(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == region)
                        .OrderBy(p => PerfChebyshev(p, fixture.Start)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
                    break;
                }
                default:
                    throw new StepFailure($"unknown route chain start {kind}");
            }
            if (near != null)
            {
                // Run 035: the G15 tie (equal distance to both feet) went to the lower ladderman ID, which depends on
                // free unit slots, so the owner filter cases were sensitive only by chance. The members therefore start
                // strictly closer to this ladder's foot than to every other ladder entry on their component. They also
                // keep 3 tiles from its ladderman: within 2 tiles of a hostile one members enter melee contact (AI state
                // 106, 0x6A) and fight the protected ladderman endlessly (runs 034-036). The scenario places the third
                // ladder at west:7 so that the way from these starts to the own ladder stays at least 3 tiles away too.
                var ladder = ChainLadderState(near);
                var foot = ladder.FootTile;
                var others = SlotlessLadderState.Read().Where(other => other.Installed && other.Id != ladder.Id &&
                        (other.FootComponent == ladder.FootComponent || other.CrestComponent == ladder.FootComponent))
                    .Select(other => other.EntryFrom(ladder.FootComponent)).ToList();
                int Other((int X, int Y) p) => others.Count == 0 ? int.MaxValue : others.Min(entry => PerfChebyshev(p, entry));
                pool = pool.Where(p => PerfChebyshev(p, foot) >= ChainForeignLadderClearance)
                    .OrderBy(p => PerfChebyshev(p, foot) < Other(p) ? 0 : 1).ThenBy(p => PerfChebyshev(p, foot))
                    .ThenByDescending(p => Other(p)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_NEAR ladder={near} foot={foot} others=[{string.Join(" ", others)}] " +
                    $"first=[{string.Join(" ", pool.Take(9).Select(p => $"{p}:{PerfChebyshev(p, foot)}/{Other(p)}"))}]");
            }
            return pool;
        }

        private static GroupTarget ResolveChainTarget(string kind)
        {
            switch (kind)
            {
                case "crest":
                    return ResolveGroupTarget("crest");
                case "crest2":
                {
                    Runner.Require(chainInnerWallX != 0, "the inner wall is not prepared");
                    var tile = chainCrest2;
                    int region = RegressionRegion(tile);
                    Runner.Require(region > 0 && IsStressWall(GameTileManagerAPI.Instance, tile.X, tile.Y), $"crest2 target {tile} is not on the inner wall");
                    return new GroupTarget
                    {
                        Kind = kind, Tile = tile,
                        Surface = (x, y) => IsStressWall(GameTileManagerAPI.Instance, x, y) && RegressionRegion((x, y)) == region,
                        Arrived = id => IsOnWall(id) && ChainActorRegion(id) == region,
                        Hover = () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0
                    };
                }
                case "ground":
                {
                    // Dry control target on the dry start component, west of the dry start area (GroupStartPool "dry":
                    // x = west-11..west-3), so no ladder, moat or gate lies on the way. First free tile from a fixed anchor.
                    var dry = (X: west - 4, Y: wallCenter.Y + 1);
                    int region = RegressionRegion(dry);
                    var anchor = (X: west - 18, Y: wallCenter.Y + 1);
                    var tile = GroupSquare(anchor, 3).Where(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == region)
                        .OrderBy(p => PerfChebyshev(p, anchor)).ThenBy(p => p.Y).ThenBy(p => p.X).DefaultIfEmpty((X: -1, Y: -1)).First();
                    Runner.Require(region > 0 && tile.X >= 0, $"no free dry ground target near {anchor} on the dry start component {region}");
                    return new GroupTarget
                    {
                        Kind = kind, Tile = tile,
                        // G18 slots of up to seven members lie within two tiles; four leave room without reaching the starts.
                        Surface = (x, y) => PerfChebyshev((x, y), tile) <= 4 && !IsGroupMoatTile(x, y) && RegressionRegion((x, y)) == region,
                        Arrived = id => { var p = ChainActorTile(id); return p.X >= 0 && PerfChebyshev(p, tile) <= 4; },
                        Hover = () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                            GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0
                    };
                }
                case "inner-island":
                case "island":
                {
                    var tile = kind == "island" ? (ladderBarrier ?? throw new StepFailure("the outer moat island is not prepared")).Start : chainIsland;
                    // The inner island is reachable only through the courtyard, which a completed Courtyard step marks (inner wall).
                    Runner.Require(tile != default && (kind == "island" || chainInnerWallX != 0), $"{kind} is not prepared");
                    int region = RegressionRegion(tile);
                    Runner.Require(region > 0 && !IsGroupMoatTile(tile.X, tile.Y), $"{kind} target {tile} has no dry island component");
                    return new GroupTarget
                    {
                        Kind = kind, Tile = tile,
                        Surface = (x, y) => !IsGroupMoatTile(x, y) && RegressionRegion((x, y)) == region,
                        Arrived = id => ChainActorRegion(id) == region && !ChainActorOnMoat(id),
                        Hover = () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                            GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0
                    };
                }
                default:
                    throw new StepFailure($"unknown route chain target {kind}");
            }
        }

        private static unsafe (int X, int Y) ChainActorTile(int id)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit)
                    ? (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) : (-1, -1);
        }

        // The direct Maceman move aims at dry ground, starting on the dry centre of the outer island.
        // The ordinary ground slot rule in 0xE1D30 uses every second Manhattan step from the target.
        private static HashSet<(int X, int Y)> ChainInnerIslandMacemanSlots(GroupTarget target)
        {
            const int spacing = 2;
            lock (WorldActions.Engine())
                return new HashSet<(int X, int Y)>(GroupSquare(target.Tile, ChainIslandRadius)
                    .Where(tile => target.Surface(tile.X, tile.Y) && IsFreeGround(tile.X, tile.Y) &&
                        (Math.Abs(tile.X - target.Tile.X) + Math.Abs(tile.Y - target.Tile.Y)) % spacing == 0));
        }

        private static int ChainActorRegion(int id)
        {
            var tile = ChainActorTile(id);
            return tile.X < 0 ? -1 : RegressionRegion(tile);
        }

        private static bool ChainActorOnMoat(int id)
        {
            var tile = ChainActorTile(id);
            return tile.X >= 0 && IsGroupMoatTile(tile.X, tile.Y);
        }

        // Capable members start on the capable pool (on the crest for crest starts); excluded members on their pool.
        // Rally tiles come from the pool ends: for excluded members, and for every member when its order must survive.
        private static List<ChainActor> SpawnChainActors(List<(eChimps Type, bool Capable)> composition, List<(int X, int Y)> capablePool,
            List<(int X, int Y)> excludedPool, bool capableOnWall, bool excludedFirst, bool rallyAll)
        {
            bool shared = ReferenceEquals(capablePool, excludedPool);
            int capableCount = composition.Count(member => member.Capable), excludedCount = composition.Count - capableCount;
            int capableNeed = capableCount * (rallyAll ? 3 : 1), excludedNeed = excludedCount * 3;
            if (shared)
                Runner.Require(capablePool.Count >= capableNeed + excludedNeed, $"start area offers {capablePool.Count} tiles, the group needs {capableNeed + excludedNeed}");
            else
            {
                Runner.Require(capablePool.Count >= capableNeed, $"capable start area offers {capablePool.Count} tiles, needs {capableNeed}");
                Runner.Require(excludedPool.Count >= excludedNeed, $"excluded start area offers {excludedPool.Count} tiles, needs {excludedNeed}");
            }
            // Native roster order follows the unit IDs: spawning order chooses the likely leader.
            var ordered = excludedFirst ? composition.OrderBy(member => member.Capable ? 1 : 0).ToList() : composition;
            int nextCapable = 0, nextExcluded = 0;
            var actors = new List<ChainActor>();
            foreach (var member in ordered)
            {
                var tile = shared || member.Capable ? capablePool[nextCapable++] : excludedPool[nextExcluded++];
                bool wall = member.Capable && capableOnWall;
                int id = SpawnRegressionActor(owner, tile, member.Type, onWall: wall);
                actors.Add(new ChainActor { Id = id, Global = ReadRegressionActorIdentity(id), Type = member.Type, Capable = member.Capable, Start = tile });
            }
            int capableEnd = capablePool.Count - 1, excludedEnd = excludedPool.Count - 1;
            foreach (var actor in actors.Where(member => !member.Capable || rallyAll))
            {
                if (shared || actor.Capable)
                {
                    actor.Rally = capablePool[capableEnd--];
                    actor.RallyLast = capablePool[capableEnd--];
                }
                else
                {
                    actor.Rally = excludedPool[excludedEnd--];
                    actor.RallyLast = excludedPool[excludedEnd--];
                }
            }
            return actors;
        }

        // Runs on the simulation tick. Counts only after the click (armed): dry->moat transitions, climb starts and the
        // climbed slotless ladder identities, slotless approaches, gate passage and target-surface contact.
        private static unsafe void ObserveChainActors(List<ChainActor> actors, GroupTarget target, int gate, bool armed)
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
                    bool moat = (tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsMoat) != 0;
                    // Allocation-free per tick (run 035/037: the GC stall hit this simulation-thread observer).
                    bool climbing = SlotlessLadderState.TryGetClimbGlobal(unit, out uint climbedGlobal);
                    uint boundGlobal = 0;
                    bool approaching = armed && SlotlessLadderState.TryGetApproachGlobal(actor.Id, actor.Global, out boundGlobal) && boundGlobal != 0;
                    lock (actor)
                    {
                        if (armed)
                        {
                            if (moat && !actor.WasMoat) actor.MoatEntries++;
                            if (climbing && !actor.WasClimbing) actor.Climbs++;
                            if (climbing) actor.Climbed.Add(climbedGlobal);
                            if (approaching)
                            {
                                if (actor.FirstBound == 0) actor.FirstBound = boundGlobal;
                                actor.Approached.Add(boundGlobal);
                            }
                            if (gate != 0 && tiles.GetTileBuildingId(tile) == gate) actor.OnGate = 1;
                            if (target.Surface(x, y)) actor.OnTarget = 1;
                        }
                        actor.WasMoat = moat;
                        actor.WasClimbing = climbing;
                    }
                }
            }
            catch (Exception error) { AcceptLog.Warn("PATHFINDING_ROUTECHAIN_OBSERVE_ERROR " + error.Message); }
        }

        // Only the observer fields are read under the actor lock; the engine reads follow outside it, so the
        // simulation-thread observer never waits for this main-thread formatting.
        private static string DescribeChainActors(IEnumerable<ChainActor> actors) => string.Join("; ", actors.Select(actor =>
        {
            string own;
            lock (actor)
                own = $"{actor.Id}/{actor.Global} {actor.Type} capable={actor.Capable} start={actor.Start} accepted={actor.Accepted}@{actor.AcceptedTile} " +
                    $"marker={actor.Marker} moatEntries={actor.MoatEntries} climbs={actor.Climbs} climbed=[{string.Join("/", actor.Climbed)}] " +
                    $"bound={actor.FirstBound} approached=[{string.Join("/", actor.Approached)}] gate={actor.OnGate} onTarget={actor.OnTarget} ";
            return own + $"now={DescribeRegressionActor(actor.Id)} {DescribeChainMemberGate(actor.Id)}";
        }));

        // G15 rule as ExpectSlotlessLadders (DF720: max axis distance to the entry + 8 x participants including earlier
        // members of the same click, at most 50, ties to the lower ladderman ID), with the WEG-05 owner filter of ladder
        // edges: only own ladders and ladders of allied owners (ownerFilter=false gives the unfiltered control).
        private static Dictionary<int, uint> ExpectChainLadders(IEnumerable<int> members, (int X, int Y) target, bool ownerFilter, out string description)
        {
            var ladders = SlotlessLadderState.Read(out bool accepting);
            Runner.Require(accepting && ladders.Count > 0, $"no slotless ladder accepts orders (ladders={ladders.Count} accepting={accepting})");
            var players = GamePlayerManagerAPI.Instance;
            var expected = new Dictionary<int, uint>();
            var notes = new List<string>();
            int destination = RegressionRegion(target);
            var pending = new Dictionary<int, int>();
            foreach (int id in members.OrderBy(member => member))
            {
                var tile = ChainActorTile(id);
                int source = RegressionRegion(tile);
                SlotlessLadderState.Ladder best = null;
                int bestScore = int.MaxValue;
                var scores = new List<string>();
                foreach (var ladder in ladders)
                {
                    if (ownerFilter && ladder.Owner != owner && !players.IsPlayerAlliedTo(owner, ladder.Owner)) continue;
                    pending.TryGetValue(ladder.Id, out int earlier);
                    int load = ladder.Participants + earlier;
                    if (!ladder.Connects(source, destination) || load >= SlotlessLadderState.ParticipantLimit) continue;
                    var entry = ladder.EntryFrom(source);
                    int score = Math.Max(Math.Abs(tile.X - entry.X), Math.Abs(tile.Y - entry.Y)) + SlotlessLadderState.ParticipantCost * load;
                    scores.Add($"{ladder.Id}:{score}");
                    if (score < bestScore || score == bestScore && ladder.Id < best.Id)
                    {
                        best = ladder;
                        bestScore = score;
                    }
                }
                expected[id] = best?.GlobalId ?? 0;
                if (best != null) pending[best.Id] = (pending.TryGetValue(best.Id, out int taken) ? taken : 0) + 1;
                notes.Add($"{id}@{tile}->{best?.Id ?? 0}[{string.Join(",", scores)}]");
            }
            description = $"filter={ownerFilter} ladders=[{string.Join("; ", ladders)}] members=[{string.Join(" ", notes)}]";
            return expected;
        }

        private static Dictionary<string, string> ParseChainOptions(IEnumerable<string> args)
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string arg in args)
            {
                int separator = arg.IndexOf('=');
                string key = separator > 0 ? arg.Substring(0, separator) : arg;
                Runner.Require(!options.ContainsKey(key), $"option {key} is given twice");
                options.Add(key, separator > 0 ? arg.Substring(separator + 1) : "");
            }
            return options;
        }

        private static int ChainOption(Dictionary<string, string> options, string key, int fallback) =>
            options.TryGetValue(key, out string value) ? int.Parse(value, CultureInfo.InvariantCulture) : fallback;

        // ---- The move ---------------------------------------------------------------------------------

        // args: <start dry|moat|crest|gate> <target crest|crest2|inner-island|island> <composition> [options]
        // composition as PathfindingGroupRules.Move: members before '|' must receive the order, the rest must not.
        // options: moats=<n> (moat entries per mover), climbs=<n> (ladder climbs per mover), ladders=<n> (distinct
        //   climbed ladders per mover), gate (every mover passes the own gate), near=<ladder> (dry start nearest that
        //   ladder's foot), expect-ladders (dry -> crest: G15 choice with owner filter), require-use=<ladder> (filtered
        //   choice and at least one mover use it), forbid=<ladder> (unfiltered choice would use it, nobody approaches or
        //   climbs it), excluded-first, queue (excluded member keeps a two-waypoint Shift queue), native-group (improved
        //   manual commands off: native group handling, only capable members are judged), expect-blocked (blocked cursor,
        //   no order and every member's own order, settled before the click, unchanged), expect-wall-attack (with
        //   native-group on a wall target where the scenario expects Vanilla's wall attack cursor (run 036: b-dry and
        //   b-gate-ladder-group; crest2 and the gate moat case offer the move): hover only, no click),
        //   deadline=<ticks, default 12000>, fight[=<hp, default 1>] (GRP-01 fighting member, user rule "as in Vanilla:
        //   the member gets the order, fights to the end, then follows"): a hostile Maceman of the enemy player stands
        //   next to the first capable member and is protected until the member is in melee (AI state 0x6A) with it; the
        //   member must still be in 0x6A when the tribe Move starts (fixture sensitivity), then the foe becomes mortal
        //   with <hp> hit points. The foe must die and the fighter must receive the order and arrive like every mover.
        //   Target ground: dry control target on the start component (no ladder; Vanilla's own 11B520 path).
        private static IEnumerable<Wait> ChainMove(Step step)
        {
            RequireChainRing();
            string startKind = step.Arg(0), targetKind = step.Arg(1);
            var composition = ParseGroupComposition(step.Arg(2));
            var options = ParseChainOptions(step.Args.Skip(3));
            bool blocked = options.ContainsKey("expect-blocked"), native = options.ContainsKey("native-group");
            bool wallAttack = options.ContainsKey("expect-wall-attack");
            bool queue = options.ContainsKey("queue"), viaGate = options.ContainsKey("gate"), expectLadders = options.ContainsKey("expect-ladders");
            int moats = ChainOption(options, "moats", 0), climbs = ChainOption(options, "climbs", 0), distinct = ChainOption(options, "ladders", 0);
            int deadline = ChainOption(options, "deadline", 12000);
            options.TryGetValue("near", out string near);
            options.TryGetValue("require-use", out string requireUse);
            options.TryGetValue("forbid", out string forbid);
            bool fight = options.TryGetValue("fight", out string fightText);
            int fightHealth = fight && fightText.Length > 0 ? int.Parse(fightText, CultureInfo.InvariantCulture) : 1;
            string label = $"{step.Id}:{startKind}->{targetKind}";
            Runner.Require(!fight || !blocked && !wallAttack && !queue && fightHealth > 0, "fight is a plain Move case with a positive foe health");
            Runner.Require(!(blocked && (native || queue || expectLadders)), "expect-blocked is a separate case");
            Runner.Require(!(native && queue), "native group handling has no excluded-member contract");
            // User decision 12.12.2026 ("exactly Vanilla"): without improved manual commands a mixed selection that is not
            // all ladder-capable gets no move query on a wall unless mode 0 answers (0x8E8A8), and mode 0 admits no ladder
            // (0xE26DD); a Maceman representative then publishes the wall attack. Hover only: a click would damage the
            // wall and the own ladder that later cases use (run 034).
            Runner.Require(!wallAttack || native && !blocked && !queue && !expectLadders && (targetKind == "crest" || targetKind == "crest2") &&
                moats == 0 && climbs == 0 && distinct == 0 && !viaGate, "expect-wall-attack is a hover-only native-group case on a wall target");
            Runner.Require(!queue || composition.Any(member => !member.Capable), "the queue case needs an excluded member");
            Runner.Require(!expectLadders || startKind == "dry" && targetKind == "crest", "expect-ladders judges the direct dry -> crest ladder pair");
            Runner.Require(!viaGate || startKind == "gate", "gate passage needs a start inside the gate enclosure");
            GroupTarget target;
            List<(int X, int Y)> capablePool, excludedPool;
            int gateId = 0;
            uint requireGlobal = 0, forbidGlobal = 0;
            lock (WorldActions.Engine())
            {
                VerifyChainLadders();
                target = ResolveChainTarget(targetKind);
                capablePool = ChainStartPool(startKind, near);
                excludedPool = startKind == "crest" ? ChainStartPool("dry", null) : capablePool;
                if (startKind == "gate") gateId = chainGate.Gate;
                if (requireUse != null) requireGlobal = ChainLadderIdentity(requireUse).Global;
                if (forbid != null) forbidGlobal = ChainLadderIdentity(forbid).Global;
            }
            // Count the dry island slots before the movers can occupy them.
            var islandSlots = !native && !blocked && !queue && startKind == "moat" && targetKind == "inner-island" &&
                composition.All(member => !member.Capable || member.Type == eChimps.CHIMP_TYPE_MACEMAN)
                ? ChainInnerIslandMacemanSlots(target) : null;
            if (islandSlots != null)
                Runner.Require(islandSlots.Contains(target.Tile), $"the inner island has no dry anchor slot at {target.Tile}");
            var actors = SpawnChainActors(composition, capablePool, excludedPool, startKind == "crest", options.ContainsKey("excluded-first"), blocked);
            var capable = actors.Where(actor => actor.Capable).ToList();
            var excluded = actors.Where(actor => !actor.Capable).ToList();
            // Members whose live order must survive the click.
            var held = blocked ? actors : native || queue ? new List<ChainActor>() : excluded;
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var problems = new List<string>();
            int attackOrders = 0, tribeAccepted = 0, lastPosts = 0, lastBeforeClick = 0, clicked = 0;
            bool finished = false;
            // fight: foe identity, its protection and AI suspension, and the fighter's melee record.
            var foe = (Id: 0, Global: 0u);
            IDisposable foeProtection = null;
            RegressionAiOrderScope foeAi = null;
            ChainActor fighter = fight ? capable.FirstOrDefault() : null;
            int fighterStateAtCommand = -1, fighterAttackingAtCommand = 0, foeDeathTick = 0, reengagedTick = 0, fighterClimbTick = 0, commandTick = 0;
            Runner.Require(!fight || fighter != null, "fight needs a capable member");
            Action<int> observe = _ => ObserveChainActors(actors, target, gateId, Volatile.Read(ref clicked) != 0);
            // Simulation tick: foe death, the fighter's renewed melee with the foe and its first climb after the command.
            Action<int> observeFight = _ =>
            {
                if (fighter == null || foe.Id == 0 || Volatile.Read(ref commandTick) == 0) return;
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                try
                {
                    if (foeDeathTick == 0 && !ReadChainMelee(foe.Id, foe.Global).Alive) foeDeathTick = now;
                    var melee = ReadChainMelee(fighter.Id, fighter.Global);
                    if (reengagedTick == 0 && melee.State == ManualMeleeAiState && melee.Attacking == foe.Id) reengagedTick = now;
                    if (fighterClimbTick == 0 && melee.Climbing) fighterClimbTick = now;
                }
                catch (Exception error) { AcceptLog.Warn("PATHFINDING_ROUTECHAIN_FIGHT_OBSERVE_ERROR " + error.Message); }
            };
            var time = GameTimeManagerAPI.Instance;
            try
            {
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_SETUP case={label} target={target.Tile} gate={gateId} tribe={tribe} " +
                    $"leader={GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe)} options=[{string.Join(",", step.Args.Skip(3))}] members={DescribeChainActors(actors)}");
                using var queued = queue ? new PathfindingShiftOrders(actors.Select(actor => actor.Id).ToArray(), excluded[0].Rally, excluded[0].RallyLast) : null;
                time.OnTick += observe;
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
                    lock (actor)
                    {
                        if (actor.Accepted != 0) return;
                        actor.Accepted = 1;
                        actor.AcceptedTile = (args.TileX, args.TileY);
                    }
                });
                using var tribeMoves = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    // fight: the fighter's melee state as the tested tribe Move starts (before 11B520 writes anything).
                    if (fighter != null && foe.Id != 0 && args.Phase == EventHookPhase.Pre && args.TribeId == tribe &&
                        Volatile.Read(ref clicked) != 0 && Volatile.Read(ref commandTick) == 0)
                    {
                        var melee = ReadChainMelee(fighter.Id, fighter.Global);
                        fighterStateAtCommand = melee.State;
                        fighterAttackingAtCommand = melee.Attacking;
                        Volatile.Write(ref commandTick, Math.Max(1, Volatile.Read(ref FrameworkPlugin.Ticks)));
                    }
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.ReturnValue == 1 && Volatile.Read(ref clicked) != 0)
                        Interlocked.Increment(ref tribeAccepted);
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
                    yield return new Until("the excluded member started its queued waypoints", () =>
                    {
                        var order = ReadRegressionOrder(first.Id, first.Global);
                        return order.Position != first.Start &&
                            (NearQueueWaypoint(order.Target, first.Rally) || NearQueueWaypoint(order.Target, first.RallyLast));
                    });
                }
                else if (held.Count > 0)
                {
                    lock (WorldActions.Engine())
                        foreach (var actor in held) MoveRegressionActor(actor.Id, actor.Rally);
                    yield return new Until("held members run their own live Move before the command", () =>
                        held.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                    if (blocked)
                    {
                        // A whole group walks its rally Moves on the same 1-wide crest or small enclosure; the native
                        // movement then retargets a blocked member near its position (run 034: 121 (323,404) -> (305,406),
                        // 135 (288,374) -> (286,373), no tribe order, blocked cursor). The blocked click is judged
                        // against orders that no longer change by themselves: same order for 20 ticks, plan finished.
                        var last = held.ToDictionary(actor => actor.Id, actor => ReadRegressionOrder(actor.Id, actor.Global));
                        var since = held.ToDictionary(actor => actor.Id, _ => Volatile.Read(ref FrameworkPlugin.Ticks));
                        int settleStart = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until("held members stand still on their own orders before the blocked command", () =>
                        {
                            int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                            bool settled = true;
                            foreach (var actor in held)
                            {
                                var order = ReadRegressionOrder(actor.Id, actor.Global);
                                if (order != last[actor.Id]) { last[actor.Id] = order; since[actor.Id] = now; }
                                if (now - since[actor.Id] < 20 || order.PlanIndex < order.PlanLength) settled = false;
                            }
                            Runner.Require(settled || now - settleStart < 3000,
                                $"held members did not settle within 3000 ticks: {string.Join("; ", held.Select(actor => $"{actor.Id}={last[actor.Id]}"))}");
                            return settled;
                        });
                    }
                    foreach (var actor in held) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                }
                Dictionary<int, uint> expected = null;
                if (expectLadders)
                    lock (WorldActions.Engine())
                    {
                        var ids = capable.Select(actor => actor.Id).ToList();
                        expected = ExpectChainLadders(ids, target.Tile, true, out string filtered);
                        var unfiltered = ExpectChainLadders(ids, target.Tile, false, out string control);
                        AcceptLog.Info($"PATHFINDING_ROUTECHAIN_LADDER_SELECTION case={label} expected: {filtered} control: {control}");
                        // Proof of the trigger: the allowed ladder is chosen by the rule, the excluded one would be chosen without the filter.
                        Runner.Require(requireUse == null || expected.Values.Contains(requireGlobal),
                            $"{label}: the G15 rule chooses the {requireUse} ladder for no member (fixture not sensitive)");
                        Runner.Require(forbid == null || unfiltered.Values.Contains(forbidGlobal) && !expected.Values.Contains(forbidGlobal),
                            $"{label}: without the owner filter no member would choose the {forbid} ladder (fixture not sensitive)");
                        Runner.Require(expected.Values.All(global => global != 0), $"{label}: a capable member has no allowed ladder");
                    }
                if (fight)
                {
                    // A free tile next to the fighter on its own component (fixed order); the foe's AI stays suspended so only
                    // unit-level combat acts, and it is protected until the command so the melee holds until the click.
                    (int X, int Y) foeTile;
                    lock (WorldActions.Engine())
                    {
                        var at = ChainActorTile(fighter.Id);
                        int region = RegressionRegion(at);
                        foeTile = GroupSquare(at, 1).Where(p => p != at && IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) &&
                                RegressionRegion(p) == region && UnitIdAtRegressionTile(p) == 0)
                            .OrderBy(p => p.Y).ThenBy(p => p.X).DefaultIfEmpty((X: -1, Y: -1)).First();
                        Runner.Require(at.X >= 0 && foeTile.X >= 0, $"{label}: no free tile next to the fighter {fighter.Id} at {at}");
                    }
                    foeAi = new RegressionAiOrderScope(enemy);
                    foe.Id = SpawnRegressionActor(enemy, foeTile, eChimps.CHIMP_TYPE_MACEMAN);
                    foe.Global = ReadRegressionActorIdentity(foe.Id);
                    foeProtection = ProtectRegressionActor(foe.Id, foe.Global);
                    int fightStart = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the fighter is in melee with the foe", () =>
                    {
                        var melee = ReadChainMelee(fighter.Id, fighter.Global);
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) - fightStart < 1500,
                            $"{label}: no melee between fighter {fighter.Id} and foe {foe.Id} within 1500 ticks: " +
                            $"fighter={DescribeRegressionActor(fighter.Id)} {DescribeChainMemberGate(fighter.Id)} foe={DescribeRegressionActor(foe.Id)}");
                        return melee.State == ManualMeleeAiState && melee.Attacking == foe.Id;
                    });
                    time.OnTick += observeFight;
                    AcceptLog.Info($"PATHFINDING_ROUTECHAIN_FIGHT_SETUP case={label} fighter={DescribeRegressionActor(fighter.Id)} " +
                        $"{DescribeChainMemberGate(fighter.Id)} foe={DescribeRegressionActor(foe.Id)} foeHealthAfterCommand={fightHealth}");
                }
                var preMarkers = actors.ToDictionary(actor => actor.Id, actor => ReadGroupMarker(actor.Id, actor.Global));
                // Accepted moves after this point belong to the tested command.
                Interlocked.Exchange(ref clicked, -1);
                // The upper sprite half is fixed (a player clicks the wall top); Unity would take it from the real OS
                // cursor, and Vanilla's wall hover asks the move query for mixed selections only then (0x8E8A8).
                foreach (Wait wait in RegressionClick(target.Tile, target.Hover, actual => cursor = actual,
                    hoverOnly: wallAttack ? _ => true : (Func<(int File, int Image, int Command, int Detail), bool>)null, overTopHalf: true)) yield return wait;
                int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                Interlocked.Exchange(ref clicked, clickTick);
                if (wallAttack)
                {
                    yield return new Until("the wall attack hover settled", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 40);
                    if (cursor.File != 0x6B || cursor.Image != 0x20 || cursor.Command != 9 || cursor.Detail <= 0)
                        problems.Add($"cursor {cursor} is not Vanilla's wall attack");
                    if (Volatile.Read(ref tribeAccepted) != 0) problems.Add($"{tribeAccepted} tribe Moves were accepted without a click");
                    if (Volatile.Read(ref attackOrders) != 0) problems.Add($"{attackOrders} targeted tribe orders without a click");
                    foreach (var actor in actors)
                        lock (actor)
                            if (actor.Accepted != 0 || actor.OnTarget != 0 || actor.Climbs != 0)
                                problems.Add($"{actor.Id} moved toward the hovered wall (accepted={actor.Accepted} onTarget={actor.OnTarget} climbs={actor.Climbs})");
                    finished = true;
                    Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
                }
                else if (blocked)
                {
                    yield return new Until("the blocked click settled", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 40);
                    if (cursor.File != 0xAC || cursor.Image != 0x41 || cursor.Command != 0x11) problems.Add($"cursor {cursor} is not the blocked cursor");
                    if (Volatile.Read(ref tribeAccepted) != 0) problems.Add($"{tribeAccepted} tribe Moves were accepted");
                    if (Volatile.Read(ref attackOrders) != 0) problems.Add($"the click issued {attackOrders} targeted tribe orders");
                    foreach (var actor in actors)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        lock (actor)
                        {
                            if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder || after.ContextTarget != actor.Before.ContextTarget)
                                problems.Add($"{actor.Id} order changed {actor.Before} -> {after}");
                            if (actor.Accepted != 0 || actor.OnTarget != 0 || actor.Climbs != 0 || actor.MoatEntries != 0)
                                problems.Add($"{actor.Id} moved toward the blocked target (accepted={actor.Accepted} onTarget={actor.OnTarget} " +
                                    $"climbs={actor.Climbs} moat={actor.MoatEntries})");
                        }
                    }
                    finished = true;
                    Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
                }
                else
                {
                    yield return new Until("every capable member received its order or the dispatch window closed", () =>
                        capable.All(actor => Volatile.Read(ref actor.Accepted) != 0) || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 60);
                    if (fight)
                    {
                        // The command has run: the foe becomes mortal with few hit points, so the fight ends for sure.
                        foeProtection?.Dispose();
                        foeProtection = null;
                        lock (WorldActions.Engine())
                            SetGroupDefenderHealth(foe.Id, foe.Global, (uint)fightHealth);
                        if (Volatile.Read(ref commandTick) == 0) problems.Add("fight: no tribe Move started after the click");
                        else if (fighterStateAtCommand != ManualMeleeAiState || fighterAttackingAtCommand != foe.Id)
                            problems.Add($"fight fixture not sensitive: fighter {fighter.Id} had AI state {fighterStateAtCommand} and opponent " +
                                $"{fighterAttackingAtCommand} at the command, expected {ManualMeleeAiState} against {foe.Id}");
                    }
                    foreach (var actor in actors)
                    {
                        actor.Marker = ReadGroupMarker(actor.Id, actor.Global);
                        // A destination moved onto the target surface without an observed UnitMoveHere Post (Accepted=2).
                        lock (actor)
                            if (actor.Accepted == 0 && actor.Marker != preMarkers[actor.Id] && target.Surface(actor.Marker.X, actor.Marker.Y))
                                actor.Accepted = 2;
                    }
                    var movers = native ? capable : actors.Where(actor => actor.Accepted != 0).ToList();
                    AcceptLog.Info($"PATHFINDING_ROUTECHAIN_MARKERS case={label} movers={movers.Count}/{capable.Count} " +
                        $"distinct={movers.Select(actor => actor.Marker).Distinct().Count()} markers=[{string.Join(" ", movers.Select(actor => $"{actor.Id}@{actor.Marker}"))}]");
                    foreach (var actor in held)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder || after.ContextTarget != actor.Before.ContextTarget)
                            problems.Add($"excluded {actor.Id} order changed {actor.Before} -> {after}");
                    }
                    int lastLog = clickTick;
                    yield return new Until("all ordered members physically reached the target surface", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_ROUTECHAIN_PROGRESS case={label} tick={now - clickTick} " +
                                $"arrived={movers.Count(actor => target.Arrived(actor.Id))}/{movers.Count} {DescribeChainActors(movers)}");
                        }
                        return movers.All(actor => target.Arrived(actor.Id)) && (!fight || Volatile.Read(ref foeDeathTick) != 0) ||
                            now >= clickTick + deadline;
                    });
                    if (fight)
                    {
                        AcceptLog.Info($"PATHFINDING_ROUTECHAIN_FIGHT case={label} fighter={fighter.Id} foe={foe.Id}/{foe.Global} " +
                            $"stateAtCommand={fighterStateAtCommand} opponentAtCommand={fighterAttackingAtCommand} commandTick={commandTick - clickTick} " +
                            $"foeDeath={(foeDeathTick == 0 ? "alive" : (foeDeathTick - clickTick).ToString(CultureInfo.InvariantCulture))} " +
                            $"reengaged={(reengagedTick == 0 ? "no" : (reengagedTick - clickTick).ToString(CultureInfo.InvariantCulture))} " +
                            $"firstClimb={(fighterClimbTick == 0 ? "no" : (fighterClimbTick - clickTick).ToString(CultureInfo.InvariantCulture))} " +
                            $"accepted={fighter.Accepted} arrived={target.Arrived(fighter.Id)}");
                        if (foeDeathTick == 0) problems.Add($"fight: foe {foe.Id} still alive after {deadline} ticks ({DescribeRegressionActor(foe.Id)})");
                        if (!movers.Contains(fighter)) problems.Add($"fight: fighter {fighter.Id} is no mover");
                    }
                    if (!IsKeepMoveFeedback(cursor)) problems.Add($"cursor {cursor} offers no Move/Climb");
                    var missing = capable.Where(actor => actor.Accepted == 0).Select(actor => actor.Id).ToList();
                    if (missing.Count > 0) problems.Add($"capable members without an accepted order to the target surface: [{string.Join(",", missing)}]");
                    if (Volatile.Read(ref attackOrders) != 0) problems.Add($"the Move issued {attackOrders} targeted tribe orders");
                    var late = movers.Where(actor => !target.Arrived(actor.Id)).Select(actor => actor.Id).ToList();
                    if (late.Count > 0) problems.Add($"members without physical arrival after {deadline} ticks: [{string.Join(",", late)}]");
                    if (!native)
                    {
                        var unexpected = excluded.Where(actor => actor.Accepted != 0 || actor.OnTarget != 0).Select(actor => actor.Id).ToList();
                        if (unexpected.Count > 0) problems.Add($"excluded members moved to the target surface: [{string.Join(",", unexpected)}]");
                        var markerOnly = excluded.Where(actor => actor.Marker != preMarkers[actor.Id] && target.Surface(actor.Marker.X, actor.Marker.Y))
                            .Select(actor => $"{actor.Id}@{actor.Marker}").ToList();
                        if (markerOnly.Count > 0) problems.Add($"excluded members got a destination on the target surface: [{string.Join(",", markerOnly)}]");
                        // G18 uses every available legal slot before sharing. Only this fixture restricts the
                        // ordinary Maceman slots to the dry component inside an enclosing moat ring.
                        int expectedMarkers = Math.Min(movers.Count, islandSlots?.Count ?? movers.Count);
                        int markers = movers.Select(actor => actor.Marker).Distinct().Count();
                        if (markers != expectedMarkers)
                            problems.Add($"G18 markers: {markers} distinct for {movers.Count} moving members, expected {expectedMarkers}");
                        var invalidSlots = movers.Where(actor => islandSlots != null ? !islandSlots.Contains(actor.Marker) :
                            !target.Surface(actor.Marker.X, actor.Marker.Y)).Select(actor => $"{actor.Id}@{actor.Marker}").ToList();
                        if (invalidSlots.Count > 0) problems.Add($"G18 markers outside the legal target slots: [{string.Join(",", invalidSlots)}]");
                    }
                    var judged = capable.Where(actor => actor.Type != eChimps.CHIMP_TYPE_ARAB_ASSASIN).ToList();
                    foreach (var actor in judged)
                        lock (actor)
                        {
                            if (actor.MoatEntries < moats) problems.Add($"{actor.Id} entered the moat {actor.MoatEntries} times, expected >= {moats}");
                            if (actor.Climbs < climbs) problems.Add($"{actor.Id} climbed {actor.Climbs} times, expected >= {climbs}");
                            if (actor.Climbed.Count < distinct) problems.Add($"{actor.Id} climbed {actor.Climbed.Count} distinct ladders, expected >= {distinct}");
                            if (viaGate && actor.OnGate == 0) problems.Add($"{actor.Id} did not pass the own gate");
                            if (expected != null && actor.FirstBound != expected[actor.Id])
                                problems.Add($"G15 ladder choice of {actor.Id}: bound {actor.FirstBound}, expected {expected[actor.Id]}");
                        }
                    if (requireUse != null && !judged.Any(actor => { lock (actor) return actor.Climbed.Contains(requireGlobal); }))
                        problems.Add($"no member climbed the {requireUse} ladder");
                    if (forbid != null)
                    {
                        var users = actors.Where(actor => { lock (actor) return actor.Climbed.Contains(forbidGlobal) || actor.Approached.Contains(forbidGlobal); })
                            .Select(actor => actor.Id).ToList();
                        if (users.Count > 0) problems.Add($"members used the excluded {forbid} ladder: [{string.Join(",", users)}]");
                    }
                    if (queued != null)
                    {
                        var rider = excluded[0];
                        yield return new Until("the excluded member completed its preserved queue", () =>
                            Volatile.Read(ref lastPosts) > 0 && queued.Finished && NearQueueWaypoint(ReadRegressionOrder(rider.Id, rider.Global).Position, rider.RallyLast));
                        if (lastPosts != 1 || lastBeforeClick != 0) problems.Add($"excluded queue: last waypoint posts={lastPosts} beforeClick={lastBeforeClick}");
                    }
                    else
                        foreach (var actor in held)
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
                time.OnTick -= observeFight;
                foeProtection?.Dispose();
                foeAi?.Dispose();
                if (foe.Id != 0) RemoveRegressionActor(foe.Id, foe.Global);
                // Ladder states after the case, so a ladder lost during a case is attributed to it (run 034: the third
                // ladder was installed at the selection and gone at the next case).
                string ladderStates;
                try { lock (WorldActions.Engine()) ladderStates = string.Join("; ", SlotlessLadderState.Read()); }
                catch (Exception error) { ladderStates = "unavailable: " + error.Message; }
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} blocked={blocked} native={native} " +
                    $"cursor={cursor} target={target.Tile} tribeAccepted={tribeAccepted} attackOrders={attackOrders} " +
                    $"problems=[{string.Join("; ", problems)}] ladders=[{ladderStates}] members={DescribeChainActors(actors)}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            }
            yield return new Until("route chain actors retired", () =>
            {
                lock (WorldActions.Engine()) return actors.All(actor => RegressionIdentityRemoved(actor.Id, actor.Global));
            });
        }

        // ---- Ladder capacity --------------------------------------------------------------------------

        // G15 / WEG-05 capacity 50: traffic of 50 Macemen far from the own ladder moves onto the crest while the third
        // player's ladder is hostile (excluded), so all 50 bind the own ladder. Then the third player becomes allied and a
        // group near the third ladder moves to the crest: the own ladder is full and every member must choose the third.
        // The traffic releases its participation only when a climb ends; the group's click is checked against the own
        // ladder's load at the native order (Pre). Speed is lowered for the window and restored afterwards.
        // args: traffic=<n, default 50> group=<n, default 6> ladder=<label, default third> slow=<speed, 40> fast=<speed, 250>
        private static IEnumerable<Wait> ChainLadderCapacity(Step step)
        {
            RequireChainRing();
            var args = PerfArgs(step);
            int trafficCount = PerfInt(args, "traffic", SlotlessLadderState.ParticipantLimit), groupCount = PerfInt(args, "group", 6);
            int slow = PerfInt(args, "slow", 40), fast = PerfInt(args, "fast", 250);
            string other = args.TryGetValue("ladder", out string text) ? text : "third";
            string label = step.Id;
            Runner.Require(trafficCount == SlotlessLadderState.ParticipantLimit && groupCount >= 1,
                $"the capacity case fills exactly {SlotlessLadderState.ParticipantLimit} participants");
            GroupTarget crest;
            List<(int X, int Y)> trafficTiles, groupTiles;
            (int Id, uint Global) own, third;
            lock (WorldActions.Engine())
            {
                VerifyChainLadders();
                crest = ResolveGroupTarget("crest");
                own = ChainLadderIdentity("own");
                third = ChainLadderIdentity(other);
                var ownLadder = ChainLadderState("own");
                var thirdLadder = ChainLadderState(other);
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(chainLadders[other].Owner == chainThird && !players.IsPlayerAlliedTo(owner, chainThird),
                    "the other ladder must belong to the hostile third player so the traffic can only use the own ladder");
                Runner.Require(ownLadder.Participants == 0 && thirdLadder.Participants == 0,
                    $"ladders must be idle before the capacity case: own={ownLadder.Participants} {other}={thirdLadder.Participants}");
                int approach = RegressionRegion((west - 4, wallCenter.Y + 1));
                Runner.Require(ownLadder.Connects(approach, RegressionRegion(crest.Tile)) && thirdLadder.Connects(approach, RegressionRegion(crest.Tile)),
                    "both ladders must connect the dry approach and the crest");
                groupTiles = GroupStartPool("dry").Where(p => PerfChebyshev(p, thirdLadder.FootTile) >= ChainForeignLadderClearance)
                    .OrderBy(p => PerfChebyshev(p, thirdLadder.FootTile)).ThenBy(p => p.Y).ThenBy(p => p.X).Take(groupCount).ToList();
                var reserved = new HashSet<(int X, int Y)>(groupTiles);
                // Far from both feet: the first release (end of a climb) comes late enough for the group's click.
                trafficTiles = GroupSquare(ownLadder.FootTile, 40)
                    .Where(p => PerfChebyshev(p, ownLadder.FootTile) >= 14 && PerfChebyshev(p, thirdLadder.FootTile) >= 14 && !reserved.Contains(p) &&
                        IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == approach)
                    .OrderBy(p => PerfChebyshev(p, ownLadder.FootTile)).ThenBy(p => p.Y).ThenBy(p => p.X).Take(trafficCount).ToList();
                Runner.Require(groupTiles.Count == groupCount && trafficTiles.Count == trafficCount,
                    $"only {groupTiles.Count}/{groupCount} group and {trafficTiles.Count}/{trafficCount} traffic tiles on the approach");
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_CAPACITY_SETUP case={label} own={own.Id}/{own.Global} other={third.Id}/{third.Global} " +
                    $"traffic={PerfChebyshev(trafficTiles[0], ownLadder.FootTile)}..{PerfChebyshev(trafficTiles[trafficTiles.Count - 1], ownLadder.FootTile)} " +
                    $"group=[{string.Join(" ", groupTiles)}] ladders=[{string.Join("; ", SlotlessLadderState.Read())}]");
            }
            var traffic = PerfSpawn(trafficTiles, eChimps.CHIMP_TYPE_MACEMAN);
            var group = groupTiles.Select(tile =>
            {
                int id = SpawnRegressionActor(owner, tile, eChimps.CHIMP_TYPE_MACEMAN);
                return new ChainActor { Id = id, Global = ReadRegressionActorIdentity(id), Type = eChimps.CHIMP_TYPE_MACEMAN, Capable = true, Start = tile };
            }).ToList();
            var problems = new List<string>();
            var trafficCursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            int clicked = 0, full = -1, atClick = -1, groupTribe = 0;
            bool finished = false, allied = false;
            Dictionary<int, uint> expected = null;
            Action<int> observe = _ => ObserveChainActors(group, crest, 0, Volatile.Read(ref clicked) != 0);
            var time = GameTimeManagerAPI.Instance;
            try
            {
                Director.instance.SetEngineFrameRate(slow);
                foreach (Wait wait in SelectRegressionActors(traffic.Select(actor => actor.Id).ToArray())) yield return wait;
                foreach (Wait wait in RegressionClick(crest.Tile, crest.Hover, actual => trafficCursor = actual, overTopHalf: true)) yield return wait;
                int ordered = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the own ladder holds the full traffic or 60 ticks passed", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        full = SlotlessLadderState.TryGet(own.Id, own.Global, out var ladder) ? ladder.Participants : -1;
                        return full >= SlotlessLadderState.ParticipantLimit || Volatile.Read(ref FrameworkPlugin.Ticks) >= ordered + 60;
                    }
                });
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_CAPACITY_TRAFFIC case={label} cursor={trafficCursor} ticks={Volatile.Read(ref FrameworkPlugin.Ticks) - ordered} " +
                    $"own={full} ladders=[{string.Join("; ", SlotlessLadderState.Read())}]");
                Runner.Require(IsKeepMoveFeedback(trafficCursor) && full == SlotlessLadderState.ParticipantLimit,
                    $"{label}: the traffic did not fill the own ladder (cursor={trafficCursor} participants={full})");
                lock (WorldActions.Engine()) SetChainTeams(true);
                allied = true;
                foreach (Wait wait in SelectRegressionActors(group.Select(actor => actor.Id).ToArray())) yield return wait;
                groupTribe = RegressionTribe(group[0].Id);
                lock (WorldActions.Engine())
                {
                    expected = ExpectChainLadders(group.Select(actor => actor.Id), crest.Tile, true, out string selection);
                    AcceptLog.Info($"PATHFINDING_ROUTECHAIN_CAPACITY_SELECTION case={label} {selection}");
                }
                Runner.Require(expected.Values.All(global => global == third.Global),
                    $"{label}: the own ladder load fell before the group's click (expected choice {string.Join(",", expected.Values)})");
                time.OnTick += observe;
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Pre || args.TribeId != groupTribe || Volatile.Read(ref clicked) == 0 || Volatile.Read(ref atClick) >= 0) return;
                    // Simulation thread at the native order: the load the member rule sees.
                    Interlocked.Exchange(ref atClick, SlotlessLadderState.TryGet(own.Id, own.Global, out var ladder) ? ladder.Participants : -2);
                }))
                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.ReturnValue != 1 || Volatile.Read(ref clicked) == 0 || !crest.Surface(args.TileX, args.TileY)) return;
                    var actor = group.FirstOrDefault(member => member.Id == args.UnitId);
                    if (actor == null) return;
                    lock (actor)
                        if (actor.Accepted == 0)
                        {
                            actor.Accepted = 1;
                            actor.AcceptedTile = (args.TileX, args.TileY);
                        }
                }))
                {
                    Interlocked.Exchange(ref clicked, -1);
                    foreach (Wait wait in RegressionClick(crest.Tile, crest.Hover, actual => cursor = actual, overTopHalf: true)) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    Interlocked.Exchange(ref clicked, clickTick);
                    yield return new Until("every group member bound a ladder or 60 ticks passed", () =>
                        group.All(actor => { lock (actor) return actor.FirstBound != 0; }) || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 60);
                    Director.instance.SetEngineFrameRate(fast);
                    int lastLog = clickTick;
                    yield return new Until("the group reached the crest", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_ROUTECHAIN_PROGRESS case={label} tick={now - clickTick} {DescribeChainActors(group)}");
                        }
                        return group.All(actor => crest.Arrived(actor.Id)) || now >= clickTick + 12000;
                    });
                    if (!IsKeepMoveFeedback(cursor)) problems.Add($"cursor {cursor} offers no Move/Climb");
                    if (Volatile.Read(ref atClick) != SlotlessLadderState.ParticipantLimit)
                        problems.Add($"own ladder load at the group's order was {atClick}, not {SlotlessLadderState.ParticipantLimit} (window missed)");
                    foreach (var actor in group)
                        lock (actor)
                        {
                            if (actor.Accepted == 0) problems.Add($"{actor.Id} has no accepted order to the crest");
                            if (actor.FirstBound != third.Global) problems.Add($"{actor.Id} bound ladder {actor.FirstBound}, expected the {other} ladder {third.Global}");
                            if (!actor.Climbed.Contains(third.Global) || actor.Climbed.Contains(own.Global) || actor.Approached.Contains(own.Global))
                                problems.Add($"{actor.Id} climbed [{string.Join("/", actor.Climbed)}] approached [{string.Join("/", actor.Approached)}]");
                            if (!crest.Arrived(actor.Id)) problems.Add($"{actor.Id} did not reach the crest");
                        }
                    finished = true;
                }
            }
            finally
            {
                time.OnTick -= observe;
                Director.instance.SetEngineFrameRate(fast);
                if (allied) lock (WorldActions.Engine()) SetChainTeams(false);
                AcceptLog.Info($"PATHFINDING_ROUTECHAIN_CAPACITY_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"trafficCursor={trafficCursor} cursor={cursor} fullAfterTraffic={full} ownAtGroupOrder={atClick} " +
                    $"expected=[{(expected == null ? "" : string.Join(",", expected.Select(pair => $"{pair.Key}:{pair.Value}")))}] " +
                    $"problems=[{string.Join("; ", problems)}] group={DescribeChainActors(group)}");
                foreach (var actor in traffic) RemoveRegressionActor(actor.Id, actor.Global);
                foreach (var actor in group) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in PerfRemove(traffic.Concat(group.Select(actor => (actor.Id, actor.Global))).ToList())) yield return wait;
            Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
        }
    }
}
