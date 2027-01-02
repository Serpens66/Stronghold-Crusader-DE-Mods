using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        internal sealed class LadderBarrierFixture
        {
            internal string Kind;
            internal (int X, int Y) Start, Companion, Approach, NearShore, Crest, GateDepthDirection;
            internal int Gate;
            internal uint GateGlobal;
        }

        private static LadderBarrierFixture ladderBarrier;

        private static void RegisterCombinedLadderRegressions()
        {
            Runner.Register("PathfindingRegression.ClosedWallNearOwnKeep", ClosedWallNearOwnKeep);
            Runner.Register("PathfindingRegression.PrepareLadderBarrier", PrepareLadderBarrier);
            Runner.Register("PathfindingRegression.MoveAcrossLadderBarrier", MoveAcrossLadderBarrier);
        }

        private static IEnumerable<Wait> ClosedWallNearOwnKeep(Step step)
        {
            RequireCursorLayout();
            // "mod-off": the same wall for the EnableMod=false control (PathfindingSettingsLifecycleSteps).
            if (step.Arg(0, "") == "mod-off") RequirePathfindingModOff();
            else ReadEffectiveSettings(moats: true, manualCommands: step.Arg(0, "") != "no-manual");
            PrepareRegressionWallReference();
            var tiles = GameTileManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            var keep = players.GetPlayerKeepPosition(owner);
            lock (WorldActions.Engine())
            {
                const int half = 6;
                var candidates = Enumerable.Range(32, 16).SelectMany(distance => new[]
                {
                    (X: keep.X + distance, Y: keep.Y), (X: keep.X - distance, Y: keep.Y),
                    (X: keep.X, Y: keep.Y + distance), (X: keep.X, Y: keep.Y - distance)
                });
                wallCenter = candidates.FirstOrDefault(center => Enumerable.Range(center.Y - half - 4, 2 * half + 9).All(y =>
                    Enumerable.Range(center.X - half - 4, 2 * half + 9).All(x => IsFreeGround(x, y) &&
                        tiles.GetTileHeight(tiles.GetTileId(x, y)) == 8)));
                Runner.Require(wallCenter != default, "no clear flat site for a hostile ladder wall near the local Keep");
                west = wallCenter.X - half; east = wallCenter.X + half;
                north = wallCenter.Y - half; south = wallCenter.Y + half;
                WithLadderBarrierBuildRange(() =>
                {
                    BuildWallRing(enemy);
                    foreach (var point in RingTiles())
                        if (!IsStressWall(tiles, point.X, point.Y))
                            GameBuildingManagerAPI.Instance.CreateWall(enemy, point.X, point.Y, point.X, point.Y, eMappers.MAPPER_WALL);
                });
            }
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the hostile wall near the local Keep is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            CheckWalls(enemy);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                int inside = RegressionRegion(wallCenter), outside = RegressionRegion((west - 4, wallCenter.Y));
                Runner.Require(inside > 0 && outside > 0 && inside != outside, $"the new ring did not separate ground components: {inside}/{outside}");
                AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_LOCAL_WALL center={wallCenter} ownKeep={keep} components={inside}/{outside}");
            }
        }

        private static IEnumerable<Wait> PrepareLadderBarrier(Step step)
        {
            string kind = step.Arg(0);
            Runner.Require(kind == "moat" || kind == "gate", $"unknown ladder barrier {kind}");
            var fixture = new LadderBarrierFixture
            {
                Kind = kind,
                Approach = (west - 4, wallCenter.Y + 1),
                Crest = (west, wallCenter.Y + 1)
            };
            ladderBarrier = null;
            lock (WorldActions.Engine())
            {
                var site = FindLadderBarrierSite(fixture.Approach, kind == "moat");
                AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_SITE kind={kind} owner={owner} site={site} approach={fixture.Approach}");
                if (kind == "gate") PlaceLadderBarrierGate(fixture, site, owner);
                else PlaceLadderBarrierMoat(fixture, site);
            }
            if (fixture.Gate != 0)
            {
                yield return new Until("native small gatehouse endpoints are initialized", () => LadderBarrierGateGeometryReady(fixture));
                lock (WorldActions.Engine())
                {
                    WithLadderBarrierBuildRange(() => BuildLadderBarrierGateEnclosure(fixture, owner));
                    KeepLadderGateOpen(fixture);
                }
            }
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the separate gate or moat enclosure is published", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                if (fixture.Gate == 0) VerifyLadderBarrierMoat(fixture.Start);
            }
            yield return new Until("portal records reflect the rebuilt path components", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 23);
            lock (WorldActions.Engine())
            {
                VerifyLadderBarrier(fixture);
                ladderBarrier = fixture;
            }
        }

        internal static void WithLadderBarrierBuildRange(Action place)
        {
            // These isolated obstacles share the existing ladder approach near the opposing Keep.
            // The test replaces the local build radius only for placement under the engine lock.
            var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
            int previous = range.GetValue();
            try
            {
                range.SetValue(GameTileManagerAPI.Instance.GetCurrentMapSize());
                place();
            }
            finally { range.SetValue(previous); }
        }

        private static (int X, int Y) FindLadderBarrierSite((int X, int Y) approach, bool moat,
            int minimumFriendlyKeepDistance = 0)
        {
            var tiles = GameTileManagerAPI.Instance;
            int elevation = tiles.GetTileHeight(tiles.GetTileId(approach.X, approach.Y));
            int component = RegressionRegion(approach);
            var players = GamePlayerManagerAPI.Instance;
            var lord = PathfindingShiftOrders.Tile(players.GetLordUnitId(enemy));
            var hostileKeep = players.GetPlayerKeepPosition(enemy);
            var keep = players.GetPlayerKeepPosition(owner);
            var buildings = GameBuildingManagerAPI.Instance;
            int range = buildings.KeepProximityOverride.GetValue();
            if (range <= 0) range = buildings.GetKeepProximityRange(tiles.GetCurrentMapSize());
            int radius = moat ? 6 : 12;
            // Leave room for the native no-build margin around the ladder fortress.
            for (int distance = radius + (moat ? 18 : 10); distance <= 52 + minimumFriendlyKeepDistance; distance++)
            foreach (var direction in new[] { (X: -1, Y: 0), (X: 0, Y: -1), (X: 0, Y: 1), (X: 1, Y: 0) })
            foreach (int side in new[] { 0, -6, 6, -12, 12 })
            {
                var site = (X: approach.X + distance * direction.X - side * direction.Y,
                    Y: approach.Y + distance * direction.Y + side * direction.X);
                if (!moat && direction.X > 0) continue;
                if (moat && Math.Max(Math.Abs(site.X - keep.X), Math.Abs(site.Y - keep.Y)) + radius > range) continue;
                if (Math.Max(Math.Abs(site.X - keep.X), Math.Abs(site.Y - keep.Y)) < minimumFriendlyKeepDistance)
                    continue;
                if (Math.Max(Math.Abs(site.X - lord.X), Math.Abs(site.Y - lord.Y)) <= radius + 17 ||
                    Math.Max(Math.Abs(site.X - hostileKeep.X), Math.Abs(site.Y - hostileKeep.Y)) <= radius + 17 ||
                    !IsFreeGround(site.X, site.Y) || RegressionRegion(site) != component) continue;
                if (Enumerable.Range(site.Y - radius, 2 * radius + 1).All(y =>
                    Enumerable.Range(site.X - radius, 2 * radius + 1).All(x =>
                        IsFreeGround(x, y) && tiles.GetTileHeight(tiles.GetTileId(x, y)) == elevation &&
                        tiles.GetTilePropertyFlag(tiles.GetTileId(x, y)) == TilePropertyFlag.IsLand))) return site;
            }
            throw new StepFailure($"no clear level site for a separate ladder barrier near {approach}");
        }

        private static void PlaceLadderBarrierMoat(LadderBarrierFixture fixture, (int X, int Y) site)
        {
            fixture.Start = site;
            fixture.Companion = (site.X + 1, site.Y);
            fixture.NearShore = (site.X + 6, site.Y);
            int brush = (int)eMappers.MAPPER_DUGMOAT;
            Runner.Require(EngineInterface.StartMapperItem(brush) == brush, "completed moat brush unavailable");
            try
            {
                foreach (var cell in LadderBarrierMoatBrushes(site))
                    EngineInterface.PlaceMapperItem(brush, cell.X, cell.Y, 0, owner, true, false, 1);
            }
            finally { EngineInterface.StartMapperItem(0); }
        }

        private static unsafe void VerifyLadderBarrierMoat((int X, int Y) site)
        {
            var tiles = GameTileManagerAPI.Instance;
            var missing = new List<string>();
            foreach (var cell in LadderBarrierMoatBrushes(site))
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                int x = cell.X + dx, y = cell.Y + dy;
                TilePropertyFlag flags = tiles.GetTilePropertyFlag(tiles.GetTileId(x, y));
                bool hasTask = tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) && !work.IsNull;
                if ((flags & TilePropertyFlag.IsMoat) == 0 || !hasTask || work.Pointer->r_OwnerPlayerId != owner)
                    missing.Add($"({x},{y})/{flags}/{(hasTask ? $"owner={work.Pointer->r_OwnerPlayerId}/progress={work.Pointer->r_Progress}" : "no task")}");
            }
            Runner.Require(missing.Count == 0, $"the closed ladder moat ring lacks {missing.Count} completed own moat tiles: " +
                string.Join(", ", missing.Take(12)));
        }

        private static IEnumerable<(int X, int Y)> LadderBarrierMoatBrushes((int X, int Y) site)
        {
            for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
                if (x == 0 || x == 3 || y == 0 || y == 3)
                    yield return (site.X + x * 3 - 5, site.Y + y * 3 - 5);
        }

        internal static unsafe void PlaceLadderBarrierGate(LadderBarrierFixture fixture, (int X, int Y) site, int gateOwner)
        {
            const eMappers mapper = eMappers.MAPPER_GATE_STONE1A;
            var buildings = GameBuildingManagerAPI.Instance;
            // variation: this type may read the value as its direction, so the tested 0 stays.
            buildings.CreatePrefab(gateOwner, site.X, site.Y, mapper, BuildingScales.GetScale(mapper), 0, true, true);
            for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                int id = BuildingIdAtRegressionTile((site.X + dx, site.Y + dy));
                if (!BuildingAccess.TryGetById(id, out GameBuilding* gate, out _) || gate == null ||
                    gate->r_PlayerIdOwner != gateOwner || gate->r_BuildingType != eStructs.STRUCT_GATE_INNER || gate->r_GlobalId == 0) continue;
                fixture.Gate = id;
                fixture.GateGlobal = gate->r_GlobalId;
                return;
            }
            throw new StepFailure("gate fixture not placed on the verified vacant site");
        }

        private static IDisposable openLadderGate;

        // In this skirmish the game closed the gate for a hostile chicken 24 tiles away, so strolling civilians would end
        // the test. This gate must stay open.
        private static unsafe void KeepLadderGateOpen(LadderBarrierFixture fixture)
        {
            openLadderGate?.Dispose();
            int gateId = fixture.Gate;
            uint global = fixture.GateGlobal;
            openLadderGate = BuildingR3EventHooks.OnGatehouseQuery.Observable.Subscribe(args =>
            {
                if (args != null && args.BuildingId == gateId && BuildingAccess.TryGetById(gateId, out GameBuilding* gate, out _) &&
                    gate != null && gate->r_GlobalId == global) args.ShouldClose = false;
            });
        }

        internal static unsafe bool LadderBarrierGateGeometryReady(LadderBarrierFixture fixture)
        {
            lock (WorldActions.Engine())
                return GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByBuildingId(fixture.Gate, out PathConnectionRecord* record) &&
                    record != null && record->r_ConnectionClass == PathConnectionClass.GatehouseSmall &&
                    record->r_EntryTileId > 0 && record->r_ExitTileId > 0 && record->r_EntryTileId != record->r_ExitTileId;
        }

        internal static unsafe void BuildLadderBarrierGateEnclosure(LadderBarrierFixture fixture, int gateOwner, bool bypass = false)
        {
            if (!BuildingAccess.TryGetById(fixture.Gate, out GameBuilding* gate, out _) || gate == null || gate->r_GlobalId != fixture.GateGlobal)
                throw new StepFailure("gate fixture identity changed");
            if (!GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByBuildingId(fixture.Gate, out PathConnectionRecord* record) ||
                record == null || record->r_ConnectionClass != PathConnectionClass.GatehouseSmall)
                throw new StepFailure("own gate fixture has no small gatehouse record");
            var first = (X: record->r_EntryTilePositionX, Y: record->r_EntryTilePositionY);
            var second = (X: record->r_ExitTilePositionX, Y: record->r_ExitTilePositionY);
            int Distance((int X, int Y) p) => Math.Abs(p.X - fixture.Approach.X) + Math.Abs(p.Y - fixture.Approach.Y);
            if (Distance(first) > Distance(second)) (first, second) = (second, first);
            int dx = Math.Sign(second.X - first.X), dy = Math.Sign(second.Y - first.Y);
            int size = checked((int)gate->r_OccupyTileGridSize);
            Runner.Require(Math.Abs(dx) + Math.Abs(dy) == 1 &&
                Math.Abs(second.X - first.X) + Math.Abs(second.Y - first.Y) == size + 1,
                $"gate endpoints {first}/{second} do not bracket a size {size} footprint");
            var center = (X: (first.X + second.X) / 2, Y: (first.Y + second.Y) / 2);
            (int X, int Y) Point(int depth, int side) => (center.X + dx * depth - dy * side, center.Y + dy * depth + dx * side);
            var buildings = GameBuildingManagerAPI.Instance;
            var walls = new HashSet<(int X, int Y)>();
            for (int side = -6; side <= 6; side++)
            {
                walls.Add(Point(9, side));
                if (Math.Abs(side) > size / 2) walls.Add(Point(0, side));
            }
            // Put the optional opening on the far side of the enclosure so the open gate
            // remains the shorter route for the control with the routing rule disabled.
            int bypassSide = Distance(Point(6, -6)) > Distance(Point(6, 6)) ? -6 : 6;
            for (int depth = 1; depth < 9; depth++)
            foreach (int side in new[] { -6, 6 })
                if (!bypass || side != bypassSide || depth < 4 || depth > 6)
                    walls.Add(Point(depth, side));
            var players = GamePlayerManagerAPI.Instance;
            const eGoods stone = eGoods.STORED_STONE_BLOCKS;
            int stock = players.GetGoodAmount(gateOwner, stone);
            if (stock < walls.Count) players.TryAddGood(gateOwner, stone, walls.Count - stock);
            Runner.Require(players.GetGoodAmount(gateOwner, stone) >= walls.Count, "gate enclosure needs native stone for all wall cells");
            foreach (var tile in walls) buildings.CreateWall(gateOwner, tile.X, tile.Y, tile.X, tile.Y, eMappers.MAPPER_WALL);
            var tiles = GameTileManagerAPI.Instance;
            var owners = tiles.GetWallOwnerLayer();
            var missing = new List<string>();
            foreach (var tile in walls)
            {
                int id = tiles.GetTileId(tile.X, tile.Y);
                TilePropertyFlag flags = tiles.GetTilePropertyFlag(id);
                if ((flags & TilePropertyFlag.IsWall) == 0 || (owners[id] & 7) + 1 != gateOwner)
                    missing.Add($"{tile}/{flags}/gateOwner={(owners[id] & 7) + 1}");
            }
            AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_GATE id={fixture.Gate}/{fixture.GateGlobal} " +
                $"outside={first} inside={second} walls={walls.Count - missing.Count}/{walls.Count} stone={stock}/{players.GetGoodAmount(gateOwner, stone)}");
            Runner.Require(missing.Count == 0, $"gate enclosure has {missing.Count} missing wall cells: " + string.Join(", ", missing.Take(12)));
            fixture.GateDepthDirection = (dx, dy);
            fixture.Start = Point(6, 0);
            fixture.Companion = Point(6, 1);
        }

        private static unsafe void VerifyLadderBarrier(LadderBarrierFixture fixture)
        {
            int start = RegressionRegion(fixture.Start), approach = RegressionRegion(fixture.Approach), crest = RegressionRegion(fixture.Crest);
            Runner.Require(start > 0 && approach > 0 && crest > 0 && start != approach && start != crest && approach != crest &&
                RegressionRegion(fixture.Companion) == start && IsFreeGround(fixture.Start.X, fixture.Start.Y) &&
                IsFreeGround(fixture.Companion.X, fixture.Companion.Y),
                $"{fixture.Kind} fixture did not isolate three valid components: start={start}, approach={approach}, crest={crest}");
            if (fixture.Kind == "moat")
                Runner.Require(RegressionRegion(fixture.NearShore) == approach && IsFreeGround(fixture.NearShore.X, fixture.NearShore.Y),
                    "straight moat control must end on free dry land in the same component as the ladder approach");
            if (fixture.Gate != 0 && !LadderBarrierGateConnects(fixture))
                throw new StepFailure("own enabled gate does not connect the two distinct dry components: " + DescribeLadderBarrierGate(fixture));
            if (regressionLadderId != 0)
                Runner.Require(RegressionLadderConnects((west, wallCenter.Y), approach, crest),
                    "own installed ladder must connect the far dry shore and the crest");
            AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_FIXTURE kind={fixture.Kind} gate={fixture.Gate}/{fixture.GateGlobal} " +
                $"ladder={regressionLadderId}/{regressionLadderGlobalId} start={fixture.Start}/{start} " +
                $"approach={fixture.Approach}/{approach} crest={fixture.Crest}/{crest}");
        }

        private static void LogLadderBarrierMoatEdges(LadderBarrierFixture fixture)
        {
            // Read the same tile-edge predicates as runtime routing, without advancing its cursor fields.
            var runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            var planner = runtime == null ? null : AccessTools.Field(runtime.GetType(), "weightedMoatRoutePlanner")?.GetValue(runtime);
            var edge = planner == null ? null : AccessTools.Method(planner.GetType(), "TryGetTraversalEdge");
            if (edge == null)
            {
                AcceptLog.Info("PATHFINDING_COMBINED_LADDER_EDGES unavailable");
                return;
            }
            var plannerType = planner.GetType();
            var rules = AccessTools.Field(plannerType, "edgeRejectionRule");
            var dx = (int[])AccessTools.Field(plannerType, "DirectionX").GetValue(null);
            var dy = (int[])AccessTools.Field(plannerType, "DirectionY").GetValue(null);
            int eastward = Enumerable.Range(0, dx.Length).Single(i => dx[i] == 1 && dy[i] == 0);
            object policy = Enum.Parse(edge.GetParameters()[10].ParameterType, "FriendlyOnly");
            var tiles = GameTileManagerAPI.Instance;
            var observations = new List<string>();
            int y = fixture.Start.Y;
            for (int x = fixture.Start.X; x < fixture.NearShore.X; x++)
            {
                int source = tiles.GetTileId(x, y), destination = tiles.GetTileId(x + 1, y);
                object[] args = { owner, x, y, source, x + 1, y, destination, eastward, false, false, policy, null, null };
                // In the native planner the policy follows both endpoint flags.
                bool allowed = (bool)edge.Invoke(planner, args);
                observations.Add($"{x}->{x + 1}={allowed}/{args[11]}/{rules?.GetValue(planner)} " +
                    $"height={tiles.GetTileHeight(source)}/{tiles.GetTileHeight(destination)}");
            }
            AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_EDGES start={fixture.Start} shore={fixture.NearShore} {string.Join(", ", observations)}");
        }

        private static IEnumerable<Wait> MoveAcrossLadderBarrier(Step step)
        {
            var fixture = ladderBarrier ?? throw new StepFailure("ladder barrier fixture not prepared");
            string test = step.Arg(0);
            bool near = test == "moat-near", held = test == "moat-held";
            bool ground = test == "ground" || near || held, attackFallback = test == "attack-fallback", mixed = test == "mixed";
            Runner.Require(ground || attackFallback || mixed || test == "single", $"unknown ladder barrier attempt {test}");
            string lead = step.Arg(1, "");
            var target = near ? fixture.NearShore : ground ? fixture.Approach : fixture.Crest;
            var tiles = GameTileManagerAPI.Instance;
            int targetId = tiles.GetTileId(target.X, target.Y);
            byte ReadDamage()
            {
                lock (WorldActions.Engine()) return tiles.GetDamageLayer()[targetId];
            }
            foreach (Wait wait in SettleLadderBarrierGate(fixture)) yield return wait;
            lock (WorldActions.Engine())
            {
                VerifyLadderBarrier(fixture);
                Runner.Require((regressionLadderId == 0) == (ground || attackFallback), $"unexpected ladder for {test} control");
                if (near) LogLadderBarrierMoatEdges(fixture);
            }
            var (actor, rider) = mixed ? SpawnRegressionPair(lead, fixture.Start, eChimps.CHIMP_TYPE_MACEMAN,
                fixture.Companion, eChimps.CHIMP_TYPE_ARAB_HORSEMAN) :
                (SpawnRegressionActor(owner, fixture.Start, eChimps.CHIMP_TYPE_MACEMAN), 0);
            uint global = ReadRegressionActorIdentity(actor), riderGlobal = mixed ? ReadRegressionActorIdentity(rider) : 0;
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            bool finished = false, damaged = false;
            byte originalDamage = attackFallback ? ReadDamage() : (byte)0;
            int groupAccepted = 0, unitAccepted = 0, firstBarrier = 0, approach = 0;
            int attackIssued = 0, attackAccepted = 0;
            Action<int> observe = _ => ObserveLadderBarrier(fixture, actor, global, ref firstBarrier, ref approach);
            var time = GameTimeManagerAPI.Instance;
            try
            {
                foreach (Wait wait in SelectRegressionPair(lead, actor, rider)) yield return wait;
                var riderBefore = mixed ? ReadRegressionOrder(rider, riderGlobal) : default;
                int tribe = RegressionTribe(actor);
                time.OnTick += observe;
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.ReturnValue == 1 && (args.TileX, args.TileY) == target)
                        Interlocked.Exchange(ref groupAccepted, 1);
                }))
                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.UnitId == actor && args.ReturnValue == 1 && (args.TileX, args.TileY) == target)
                        Interlocked.Exchange(ref unitAccepted, 1);
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.TribeId != tribe ||
                        args.AICommand != TribeAICommand.AttackWallTileId || args.TargetValue1 != targetId) return;
                    Interlocked.Exchange(ref attackIssued, 1);
                    if (args.ReturnValue == 1) Interlocked.Exchange(ref attackAccepted, 1);
                }))
                {
                    var click = held ? ClickHeldLadderMoatShore(target, actual => cursor = actual) :
                        RegressionClick(target, () => CursorMatchesTile(target), actual => cursor = actual);
                    foreach (Wait wait in click) yield return wait;
                    int clicked = Volatile.Read(ref FrameworkPlugin.Ticks);
                    if (attackFallback)
                    {
                        yield return new Until("Maceman damages the exact hostile wall or attack deadline", () =>
                            (damaged = ReadDamage() != originalDamage) || Volatile.Read(ref FrameworkPlugin.Ticks) >= clicked + 700);
                        bool attackCursor = cursor.File == 0x6B && cursor.Image == 0x20 && cursor.Command == 9 && cursor.Detail > 0;
                        Runner.Require(attackCursor && Volatile.Read(ref attackAccepted) != 0 && Volatile.Read(ref groupAccepted) == 0 &&
                            Volatile.Read(ref unitAccepted) == 0 && Volatile.Read(ref firstBarrier) != 0 &&
                            Volatile.Read(ref approach) != 0 && damaged && !IsOnWall(actor),
                            $"{fixture.Kind} without a ladder must offer AttackWall and reach its foot to damage the exact target");
                    }
                    else
                    {
                        int movementDeadline = clicked + (ground ? 700 : 1600);
                        yield return new Until("Maceman reaches destination or command deadline", () =>
                            ReadRegressionOrder(actor, global).Position == target || Volatile.Read(ref FrameworkPlugin.Ticks) >= movementDeadline);
                        if (!ground && Volatile.Read(ref groupAccepted) == 0 && Volatile.Read(ref unitAccepted) == 0)
                            LogFailedLadderProbe(fixture, actor, target);
                        Runner.Require(IsKeepMoveFeedback(cursor) && (Volatile.Read(ref groupAccepted) != 0 || Volatile.Read(ref unitAccepted) != 0) &&
                            Volatile.Read(ref firstBarrier) != 0 && (near || Volatile.Read(ref approach) != 0) &&
                            Volatile.Read(ref attackIssued) == 0 && ReadRegressionOrder(actor, global).Position == target && (ground || IsOnWall(actor)),
                            $"{fixture.Kind} {test} move must show Move/Climb, dispatch the exact target and cross the first barrier before arriving");
                        if (mixed)
                            Runner.Require(ReadRegressionOrder(rider, riderGlobal) == riderBefore, "ladder command changed the ineligible rider's previous order");
                    }
                    finished = true;
                }
            }
            finally
            {
                time.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_RESULT kind={fixture.Kind} test={test} lead={lead} finished={finished} " +
                    $"cursor={cursor} target={target} groupAccepted={groupAccepted} unitAccepted={unitAccepted} crossed={firstBarrier} " +
                    $"approach={approach} attackIssued={attackIssued} attackAccepted={attackAccepted} damaged={damaged} " +
                    $"actor={DescribeRegressionActor(actor)} rider={(mixed ? DescribeRegressionActor(rider) : "none")}");
                if (!finished && !ground && !attackFallback)
                    AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_STATE {ReadRegressionLadderAttackState(actor, global)}");
                RemoveRegressionActor(actor, global);
                if (mixed) RemoveRegressionActor(rider, riderGlobal);
            }
        }

        private static unsafe void LogFailedLadderProbe(LadderBarrierFixture fixture, int actor, (int X, int Y) target)
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var tile = tiles.GetTileId(target.X, target.Y);
                var flags = tiles.GetTilePropertyFlag(tile);
                string state = ReadRegressionLadderAttackState(actor, ReadRegressionActorIdentity(actor));
                object runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
                var type = runtime?.GetType();
                var segment = type == null ? null : AccessTools.Method(type, "RunLadderProbeSegment");
                var full = type == null ? null : AccessTools.Method(type, "ProbeNativeManualPath",
                    new[] { typeof(int), typeof(int), typeof(int), typeof(bool).MakeByRefType(), typeof(bool) });
                var macro = type == null ? null : AccessTools.Method(type, "QueryGroupRegionPreservingState",
                    new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool).MakeByRefType() });
                string macroState = "unavailable";
                if (macro != null && UnitAccess.TryGetById(actor, out GameUnit* unit, out _) && unit != null)
                {
                    int source = RegressionRegion((unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY));
                    object[] query = { owner, source, RegressionRegion(target), (int)unit->r_PathConnectionMode, false };
                    macroState = $"source={source} mode={unit->r_PathConnectionMode} next={macro.Invoke(runtime, query)} portals={query[4]}";
                }
                AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_PROBE_BEGIN kind={fixture.Kind} target={target} flags={flags} " +
                    $"damage={tiles.GetDamageLayer()[tile]} macro={macroState} state={state}");
                if (fixture.Gate != 0 && GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByBuildingId(fixture.Gate, out PathConnectionRecord* gate))
                    AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_GATE_STATE active={gate->r_IsActive} open={gate->r_IsEnabledOrOpen} " +
                        $"serial={gate->r_RecordGlobalId}/{gate->r_SubjectGlobalId} A={gate->r_PathComponentA} B={gate->r_PathComponentB} C={gate->r_PathComponentC}");
                if (segment == null || full == null) return;
                var observer = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(LogLadderProbeSegment));
                FrameworkPlugin.Harmony.Patch(segment, postfix: new HarmonyMethod(observer));
                try
                {
                    object[] args = { actor, target.X, target.Y, false, true };
                    AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_PROBE_RESULT accepted={full.Invoke(runtime, args)} usesLadder={args[3]}");
                }
                finally { FrameworkPlugin.Harmony.Unpatch(segment, observer); }
            }
        }

        private static unsafe void LogLadderProbeSegment(object __instance, int __2, int __3, int __4,
            int __5, int __6, int __7, bool __result)
        {
            if (!(AccessTools.Field(__instance.GetType(), "nativePathManager")?.GetValue(__instance) is IntPtr pointer) || pointer == IntPtr.Zero) return;
            byte* manager = (byte*)pointer;
            // The fixture ladder is slotless: Pathfinding's private record, no native portal record.
            string live = "slotless=[" + SlotlessLadderState.Describe(regressionLadderId, regressionLadderGlobalId) + "]";
            AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_PROBE_SEGMENT actor={__2} target=({__3},{__4}) mode={__5} tiles={__6}->{__7} " +
                $"result={__result} selected=({*(int*)(manager + 0x18)},{*(int*)(manager + 0x1C)}) portals={*(int*)(manager + 0xC0)} {live}");
        }

        private static IEnumerable<Wait> ClickHeldLadderMoatShore((int X, int Y) target,
            Action<(int File, int Image, int Command, int Detail)> recordCursor)
        {
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
            lock (WorldActions.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
            try
            {
                int start = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("native mouse reaches the requested dry shore", () =>
                {
                    lock (WorldActions.Engine()) return Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 4 && CursorMatchesTile(target);
                });
                var cold = ReadCursorFeedback();
                yield return new Until("stationary moat hover allows movement or reaches the comparison deadline", () =>
                    IsKeepMoveFeedback(ReadCursorFeedback()) || Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 240);
                lock (WorldActions.Engine()) Runner.Require(CursorMatchesTile(target), "held moat cursor left the verified shore tile");
                var cursor = ReadCursorFeedback();
                AcceptLog.Info($"PATHFINDING_COMBINED_LADDER_HELD target={target} first={cold} held={cursor} " +
                    $"ticks={Volatile.Read(ref FrameworkPlugin.Ticks) - start}");
                recordCursor(cursor);
                foreach (Wait wait in InputSteps.ClickTile(target.X, target.Y, !ConfigSettings.Settings_SH1RTSControls)) yield return wait;
            }
            finally { lock (WorldActions.Engine()) InputSteps.ClearMapHover(); }
        }

        private static unsafe void ObserveLadderBarrier(LadderBarrierFixture fixture, int id, uint global,
            ref int firstBarrier, ref int approach)
        {
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != global) return;
            var tiles = GameTileManagerAPI.Instance;
            var tile = (X: (int)unit->r_CurrentTilePositionX, Y: (int)unit->r_CurrentTilePositionY);
            int tileId = tiles.GetTileId(tile.X, tile.Y);
            bool onBarrier = fixture.Gate != 0 ? tiles.GetTileBuildingId(tileId) == fixture.Gate :
                (tiles.GetTilePropertyFlag(tileId) & TilePropertyFlag.IsMoat) != 0;
            if (onBarrier) Interlocked.Exchange(ref firstBarrier, 1);
            if (Volatile.Read(ref firstBarrier) != 0 && RegressionRegion(tile) == RegressionRegion(fixture.Approach) && !onBarrier)
                Interlocked.Exchange(ref approach, 1);
        }
    }
}
