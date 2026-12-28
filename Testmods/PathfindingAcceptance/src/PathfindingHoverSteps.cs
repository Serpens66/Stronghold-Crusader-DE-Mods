using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        // FBCB9319, 8C5F0 building branch. Stores survive the render tail, which clears cursor kind.
        private const int CursorFile = 0x60AD54C, CursorImage = 0x60AD548;
        private const int CursorCommand = 0x60AD55C, CursorDetail = 0x60AD560;

        private static int owner, enemy, keepOwner, keepId, soldierId, laterSoldierId;
        private static readonly int[] OutsideAssassins = new int[8];
        private static readonly int[] InsideAssassins = new int[8];
        private static uint keepGlobal;
        private static (int X, int Y) keepTile, source, wallCenter;
        private static int west, east, north, south;
        private delegate int BuildingCursorQuery(IntPtr manager, int buildingId, int unitId);

        private static bool instrumented;
        private static BuildingCursorQuery directQuery;
        private static HoverMeasurement measurement;
        [ThreadStatic] private static HoverMeasurement measuringThread;
        [ThreadStatic] private static int measuredNativeProbeDepth;
        [ThreadStatic] private static bool measuredNativeProbeBuiltAssassinField;
        [ThreadStatic] private static HoverMeasurement measuringRun;

        private struct EngineRunObservation
        {
            internal HoverMeasurement Previous, Window;
            internal long Started;
        }

        private sealed class HoverMeasurement
        {
            internal readonly long[] CallTimes = new long[2048];
            private readonly long[] runTimes = new long[2048];
            private int runs;
            internal int Calls, FullProbes, EngineFullProbes;
            internal NativeHoverCounts Native;

            internal void RecordRun(long elapsed)
            {
                lock (runTimes)
                {
                    if (runs < runTimes.Length) runTimes[runs] = elapsed;
                    runs++;
                }
            }

            internal void Log(string cohort)
            {
                string cursorTimes = ReportTimes(CallTimes, Calls, "cursor");
                lock (runTimes)
                {
                    string engineTimes = ReportTimes(runTimes, runs, "engineRun");
                    AcceptLog.Info($"PATHFINDING_HOVER_TIMING cohort={cohort} calls={Calls} fullProbes={FullProbes} engineRuns={runs} engineFullProbes={EngineFullProbes} {cursorTimes} {engineTimes}");
                }
            }

            internal static string ReportTimes(long[] times, int count, string scope)
            {
                if (count < 1 || count > times.Length) return $"{scope}SampleStatus={(count == 0 ? "none" : "overflow")}";
                double milliseconds = 1000.0 / Stopwatch.Frequency;
                string first = FormattableString.Invariant($"{scope}FirstMs={times[0] * milliseconds:F3}");
                if (count == 1) return first + $" {scope}StationarySampleStatus=none";
                Array.Sort(times, 1, count - 1);
                int p95 = (int)Math.Ceiling((count - 1) * 0.95);
                int p99 = (int)Math.Ceiling((count - 1) * 0.99);
                return first + FormattableString.Invariant($" {scope}StationaryP95Ms={times[p95] * milliseconds:F3} {scope}StationaryP99Ms={times[p99] * milliseconds:F3}");
            }
        }

        private static void EnsureInstrumentation()
        {
            if (instrumented) return;
            bool found = BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("Pathfinding_Serp", out var pathfinding);
            Type runtime = found ? pathfinding.Instance?.GetType().Assembly.GetType("Pathfinding.UnitCommands.UnitCommandPathRuntime") : null;
            var cursor = runtime == null ? null : AccessTools.Method(runtime, "AllowBuildingCursorThroughCompletedMoat",
                new[] { typeof(IntPtr), typeof(int), typeof(int) });
            var probe = runtime == null ? null : ResolveManualPathProbe(runtime);
            Runner.Require(cursor != null && probe != null, "Pathfinding cursor instrumentation target unavailable");
            // Use the live process-owned runtime for the companion query. This does
            // not rebind or write the published native entry.
            object instance = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            Runner.Require(instance != null && runtime.IsInstanceOfType(instance), "live Pathfinding command runtime missing");
            directQuery = (BuildingCursorQuery)Delegate.CreateDelegate(typeof(BuildingCursorQuery), instance, cursor);
            FrameworkPlugin.Harmony.Patch(cursor,
                prefix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(BeforeBuildingCursor)),
                finalizer: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(AfterBuildingCursor)));
            FrameworkPlugin.Harmony.Patch(probe,
                prefix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(BeforeFullProbe)),
                finalizer: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(AfterFullProbe)));
            var engine = AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.run), new[] { typeof(bool) });
            Runner.Require(engine != null, "EngineInterface.run timing target unavailable");
            FrameworkPlugin.Harmony.Patch(engine,
                prefix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(BeforeEngineRun)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(AfterEngineRun)) { priority = Priority.Last });
            instrumented = true;
        }

        private static MethodInfo ResolveManualPathProbe(Type runtime)
        {
            // Count the implementation once, even when the four-argument overload forwards to it.
            return AccessTools.Method(runtime, "ProbeNativeManualPath",
                new[] { typeof(int), typeof(int), typeof(int), typeof(bool).MakeByRefType(), typeof(bool), typeof(int), typeof(int) }) ??
                AccessTools.Method(runtime, "ProbeNativeManualPath",
                    new[] { typeof(int), typeof(int), typeof(int), typeof(bool).MakeByRefType(), typeof(bool) }) ??
                AccessTools.Method(runtime, "ProbeNativeManualPath", new[] { typeof(int), typeof(int), typeof(int), typeof(bool) });
        }

        private static void BeforeBuildingCursor(int __1, out long __state)
        {
            __state = 0;
            if (__1 != keepId || measurement == null || measuringThread != null) return;
            measuringThread = measurement;
            __state = Stopwatch.GetTimestamp();
        }

        private static void AfterBuildingCursor(long __state)
        {
            if (__state == 0) return;
            long elapsed = Stopwatch.GetTimestamp() - __state;
            HoverMeasurement observed = measuringThread;
            measuringThread = null;
            int index = observed.Calls++;
            if (index < observed.CallTimes.Length) observed.CallTimes[index] = elapsed;
        }

        private static void BeforeFullProbe(out NativeHoverCounts __state)
        {
            if (measuringThread != null) measuringThread.FullProbes++;
            if (measuringRun != null) Interlocked.Increment(ref measuringRun.EngineFullProbes);
            __state = measuringRun?.Native;
            if (__state != null && measuredNativeProbeDepth++ == 0)
                measuredNativeProbeBuiltAssassinField = false;
        }

        private static void AfterFullProbe(NativeHoverCounts __state)
        {
            if (__state != null && --measuredNativeProbeDepth == 0 && measuredNativeProbeBuiltAssassinField)
                __state.ManualProbesWithAssassinBuilder++;
        }

        private static void BeforeEngineRun(out EngineRunObservation __state)
        {
            var active = Volatile.Read(ref measurement);
            __state = new EngineRunObservation { Previous = measuringRun, Window = active };
            measuringRun = active;
            if (active != null) __state.Started = Stopwatch.GetTimestamp();
        }

        private static void AfterEngineRun(EngineRunObservation __state)
        {
            measuringRun = __state.Previous;
            if (__state.Started == 0 || !ReferenceEquals(Volatile.Read(ref measurement), __state.Window)) return;
            __state.Window.RecordRun(Stopwatch.GetTimestamp() - __state.Started);
        }

        internal static void Register()
        {
            Runner.Register("PathfindingHover.RatEight", RatEight);
            Runner.Register("PathfindingHover.RatWallHover", RatWallHover);
            Runner.Register("PathfindingHover.Fixture", Fixture);
            Runner.Register("PathfindingHover.Measure", Measure);
            Runner.Register("PathfindingHover.ClosedWallFixture", ClosedWallFixture);
            Runner.Register("PathfindingHover.GroundBehindWall", GroundBehindWall);
            Runner.Register("PathfindingHover.ShiftWall", ShiftWall);
            Runner.Register("PathfindingHover.KeepMoat", KeepMoat);
            Runner.Register("PathfindingHover.KeepWallMoat", KeepWallMoat);
            RegisterCommandRegressions();
            RegisterStressSteps();
        }

        private static IEnumerable<Wait> Fixture(Step step)
        {
            RequireCursorLayout();
            Runner.Require(APIShared.Simulation.PeaceTimeState.TryGetActive(out bool peace) && !peace,
                "enemy Keep hover scenario requires peace time disabled");
            EnsureInstrumentation();
            ReadEffectiveSettings(step.Arg(0, "") == "moats");
            PrepareFixture();
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(keepTile.X, keepTile.Y));
            yield return new Delay(350);
            AcceptLog.Info($"PATHFINDING_HOVER_VIEW center={GameMap.instance.ScreenCentreTileX},{GameMap.instance.ScreenCentreTileY} zoom={PerfectPixelWithZoom.instance.getZoom():F2}");

            int wallTick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("published wall geometry", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= wallTick + 20);
            CheckWalls(enemy);
            yield return new Until("wall ring and isolated Keep approach published", IsRingReady);
            SpawnUnits();
            yield return new Until("fixture troops spawned", () =>
            {
                lock (WorldActions.Engine())
                    return IsAlive(soldierId) && IsAlive(laterSoldierId) &&
                        OutsideAssassins.All(IsAlive) && InsideAssassins.All(IsAlive);
            });
        }

        internal static void ReadEffectiveSettings(bool moats, bool manualCommands = true, bool core = true)
        {
            object model = GameSteps.ResolveStatic("Pathfinding.PathfindingPlugin::processRoot.Settings");
            Type type = model.GetType();
            var expected = new Dictionary<string, bool>
            {
                ["EnableMod"] = true,
                ["EnableImprovedManualUnitCommands"] = manualCommands,
                ["EnableFriendlyMoatTraversal"] = moats,
                ["EnableImprovedAssassinPathfinding"] = true,
                ["EnablePathfindingCore"] = core
            };
            foreach (var setting in expected)
            {
                object value = type.GetProperty(setting.Key)?.GetValue(model, null);
                Runner.Require(Equals(value, setting.Value), $"unexpected effective {setting.Key}={value}");
            }
            AcceptLog.Info("PATHFINDING_HOVER_SETTINGS " + string.Join(" ", expected.Select(s => $"{s.Key}={s.Value}")));
        }

        private static unsafe void PrepareFixture()
        {
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                owner = WorldActions.Local();
                enemy = Enumerable.Range(1, 8).FirstOrDefault(id => id != owner && players.GetPlayerKeepId(id) > 0);
                Runner.Require(enemy > 0 && !players.IsPlayerAlliedTo(owner, enemy), "fixture requires a hostile Keep");
                var tiles = GameTileManagerAPI.Instance;
                // The coordinates are the accepted enemy wall fixture in
                // AiGroupAdmissionTest/Fixture.EngageWall.cs on 4spielerkarte.map.
                west = 394; east = 417; north = 269; south = 291;
                GameBuilding* keep = BindFixtureKeep(enemy);
                int width = (int)keep->r_OccupyTileGridSize;
                int x = keep->r_TilePositionXBegin, y = keep->r_TilePositionYBegin;
                Runner.Require(width > 1 && x > west && x + width - 1 < east && y > north && y + width - 1 < south,
                    $"the actual enemy Keep footprint {x},{y}+{width} is outside the verified enclosure");
                source = FindSource();
                BuildWallRing(enemy);
                AcceptLog.Info($"PATHFINDING_HOVER_FIXTURE map={tiles.GetCurrentMapSize()} keep={keepId}/{keepGlobal} enemy={enemy} tile={keepTile} ring={west},{north}..{east},{south} source={source}");
            }
        }

        private static void SpawnUnits()
        {
            lock (WorldActions.Engine())
            {
                soldierId = Spawn(source.X, source.Y, eChimps.CHIMP_TYPE_SPEARMAN);
                for (int i = 0; i < OutsideAssassins.Length; i++)
                    OutsideAssassins[i] = Spawn(source.X + i % 3, source.Y + 1 + i / 3, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                var innerTiles = InteriorGround().Take(InsideAssassins.Length).ToArray();
                Runner.Require(innerTiles.Length == InsideAssassins.Length, "Keep compound lacks free interior Assassin starting tiles");
                for (int i = 0; i < innerTiles.Length; i++)
                    InsideAssassins[i] = Spawn(innerTiles[i].X, innerTiles[i].Y, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                laterSoldierId = Spawn(source.X + 2, source.Y + 3, eChimps.CHIMP_TYPE_SPEARMAN);
            }
        }

        private static void BuildWallRing(int wallOwner)
        {
            var buildings = GameBuildingManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            int before = players.GetGoodAmount(wallOwner, eGoods.STORED_STONE_BLOCKS);
            for (int i = 0; i < 15; i++) players.TryAddGood(wallOwner, eGoods.STORED_STONE_BLOCKS, 25);
            int after = players.GetGoodAmount(wallOwner, eGoods.STORED_STONE_BLOCKS);
            Runner.Require(after >= 2 * (east - west + south - north), $"wall owner lacks stone, before={before} after={after}");
            buildings.CreateWall(wallOwner, west, south, east, south, eMappers.MAPPER_WALL);
            buildings.CreateWall(wallOwner, west, north, east, north, eMappers.MAPPER_WALL);
            buildings.CreateWall(wallOwner, west, north, west, south, eMappers.MAPPER_WALL);
            buildings.CreateWall(wallOwner, east, north, east, south, eMappers.MAPPER_WALL);
            AcceptLog.Info($"PATHFINDING_HOVER_WALLS owner={wallOwner} stone={before}/{after}/{players.GetGoodAmount(wallOwner, eGoods.STORED_STONE_BLOCKS)}");
        }

        private static void CheckWalls(int wallOwner)
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var failures = new List<string>();
                foreach (var point in RingTiles())
                {
                    int tile = tiles.GetTileId(point.X, point.Y);
                    TilePropertyFlag flags = tiles.GetTilePropertyFlag(tile);
                    int ownerAtTile = (tiles.GetWallOwnerLayer()[tile] & 7) + 1;
                    if ((flags & TilePropertyFlag.IsWall) != 0 && ownerAtTile == wallOwner) continue;
                    failures.Add($"{point.X},{point.Y}/id={tile}/flags={flags}/owner={ownerAtTile}/height={tiles.GetTileHeight(tile)}/building={tiles.GetTileBuildingId(tile)}");
                }
                Runner.Require(failures.Count == 0,
                    $"wall enclosure has {failures.Count} gaps after publication: {string.Join(";", failures.Take(12))}");
            }
        }

        private static IEnumerable<(int X, int Y)> RingTiles()
        {
            for (int x = west; x <= east; x++)
            {
                yield return (x, north);
                yield return (x, south);
            }
            for (int y = north + 1; y < south; y++)
            {
                yield return (west, y);
                yield return (east, y);
            }
        }

        private static IEnumerable<(int X, int Y)> InteriorGround()
        {
            for (int y = north + 1; y < south; y++)
            for (int x = west + 1; x < east; x++)
            {
                if (IsFreeGround(x, y)) yield return (x, y);
            }
        }

        private static (int X, int Y) FindSource()
        {
            // 8C5F0 allows some failed building probes within its 2916 squared-distance
            // allowance. Every selected member starts far enough away to test reachability.
            for (int distance = 64; distance <= 96; distance += 4)
            foreach (var direction in new[] { (X: -1, Y: 0), (X: 1, Y: 0), (X: 0, Y: -1), (X: 0, Y: 1) })
            {
                int x = keepTile.X + direction.X * distance, y = keepTile.Y + direction.Y * distance;
                if (Enumerable.Range(0, 12).All(i => IsFreeGround(x + i % 3, y + i / 3)))
                    return (x, y);
            }
            throw new StepFailure("no valid troop source beyond the dispatcher distance allowance");
        }

        private static bool IsFreeGround(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(x, y)) return false;
            int tile = tiles.GetTileId(x, y);
            return tiles.IsTileWalkableAndUnoccupied(tile) && tiles.GetTileBuildingId(tile) == 0 &&
                (tiles.GetTilePropertyFlag(tile) & (TilePropertyFlag.IsBuilding | TilePropertyFlag.IsWall |
                    TilePropertyFlag.IsElevated | TilePropertyFlag.GoodsyardRelated)) == 0;
        }

        private static bool IsRingReady()
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var components = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                int start = tiles.GetTileId(source.X, source.Y);
                var entrance = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(keepOwner);
                int approach = tiles.GetTileId(entrance.X, entrance.Y);
                return entrance.X > west && entrance.X < east && entrance.Y > north && entrance.Y < south &&
                    (uint)start < (uint)components.Length && (uint)approach < (uint)components.Length &&
                    components[start] > 0 && components[approach] > 0 && components[start] != components[approach];
            }
        }

        private static unsafe int Spawn(int x, int y, eChimps type)
        {
            var tiles = GameTileManagerAPI.Instance;
            int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, x, y,
                tiles.GetTileHeight(tiles.GetTileId(x, y)), type));
            Runner.Require(id > 0 && UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                unit->r_UnitChimp == type && unit->r_CurrentTilePositionX == x && unit->r_CurrentTilePositionY == y,
                "fixture creation projected or skipped " + type);
            return id;
        }

        private static unsafe bool IsAlive(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit);

        private static unsafe GameBuilding* GetKeep()
        {
            if (!BuildingAccess.TryGetById(keepId, out GameBuilding* keep, out _) || keep == null ||
                keep->r_PlayerIdOwner != keepOwner || (keepGlobal != 0 && keep->r_GlobalId != keepGlobal))
                throw new StepFailure("fixture Keep identity changed");
            return keep;
        }

        private static unsafe GameBuilding* BindFixtureKeep(int player)
        {
            keepOwner = player;
            keepId = GamePlayerManagerAPI.Instance.GetPlayerKeepId(player);
            keepGlobal = 0;
            GameBuilding* keep = GetKeep();
            keepGlobal = keep->r_GlobalId;
            int width = checked((int)keep->r_OccupyTileGridSize);
            Runner.Require(keepGlobal != 0 && width > 1, "the native Keep fixture needs a living building identity");
            keepTile = (keep->r_TilePositionXBegin + width / 2, keep->r_TilePositionYBegin + width / 2);
            var tiles = GameTileManagerAPI.Instance;
            Runner.Require(tiles.GetTileBuildingId(tiles.GetTileId(keepTile.X, keepTile.Y)) == keepId,
                "fixture center is outside the actual Keep");
            return keep;
        }

        private static unsafe void RequireKeep() => GetKeep();

        private static IEnumerable<Wait> Measure(Step step)
        {
            string cohort = step.Arg(0);
            int count = step.Int(1, 100);
            bool click = step.Arg(2, "") == "click";
            bool mustReject = cohort == "soldier";
            int[] selection;
            switch (cohort)
            {
                case "soldier": selection = new[] { soldierId }; break;
                case "outside-mixed": selection = new[] { soldierId }.Concat(OutsideAssassins).ToArray(); break;
                case "assassins": selection = InsideAssassins; break;
                case "soldier-first": selection = new[] { soldierId }.Concat(InsideAssassins).ToArray(); break;
                case "assassins-first": selection = InsideAssassins.Concat(new[] { laterSoldierId }).ToArray(); break;
                default: throw new StepFailure("unknown hover cohort " + cohort);
            }
            int selectedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(selection.ToList()), "fixture selection refused");
            yield return new Until("fixture selection confirmed", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= selectedAt + 4 &&
                LocalSelectionAPI.TryCapture(owner, out var current) && current.Count == selection.Length &&
                Enumerable.Range(0, current.Count).All(index => selection.Contains(current[index].UnitId)));

            Runner.Require(LocalSelectionAPI.TryCapture(owner, out var actual), "selection disappeared before hover");
            string actualOrder = string.Join(",", Enumerable.Range(0, actual.Count).Select(index => actual[index].UnitId));
            var observed = new HoverMeasurement();
            lock (WorldActions.Engine())
            {
                RequireKeep();
                Volatile.Write(ref measurement, observed);
                InputSteps.HoverMapTile(keepTile.X, keepTile.Y);
            }
            try
            {
                yield return new Until("native cursor picked the Keep", () =>
                {
                    lock (WorldActions.Engine()) return GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keepId;
                });
                int start = Volatile.Read(ref FrameworkPlugin.Ticks);
                AcceptLog.Info($"PATHFINDING_HOVER_BEGIN cohort={cohort} tick={start} target={keepId}/{keepGlobal} requested={string.Join(",", selection)} actual={actualOrder}");
                yield return new Until("stationary world hover ticks", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= start + count);

                bool observedMove, observedReject;
                (int X, int Y) destination;
                lock (WorldActions.Engine())
                {
                    Volatile.Write(ref measurement, null);
                    RequireKeep();
                    var (file, sprite, command, detail) = ReadCursorFeedback();
                    observedMove = IsKeepMoveFeedback((file, sprite, command, detail));
                    observedReject = (file, sprite, command, detail) == (0xAC, 0x41, 0x11, -10);
                    destination = ReadKeepMoveDestination();
                    AcceptLog.Info($"PATHFINDING_HOVER_END cohort={cohort} tick={Volatile.Read(ref FrameworkPlugin.Ticks)} target={GamePlayerManagerAPI.Instance.GetHoveredBuildingId()} file={file} image={sprite} command={command} detail={detail} move={observedMove} destination={destination}");
                    Runner.Require(GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keepId,
                        "native hover lost the Keep target for " + cohort);
                }

                observed.Log(cohort);
                Runner.Require(mustReject ? observedReject : observedMove,
                    $"incorrect Keep movement cursor for {cohort}: expectedMove={!mustReject}");
                if (cohort == "soldier" || cohort == "outside-mixed")
                    foreach (Wait wait in DirectSamples(cohort, selection)) yield return wait;

                if (!click) yield break;
                Runner.Require(observedMove && destination.X > west && destination.X < east &&
                    destination.Y > north && destination.Y < south,
                    $"Keep movement target must be inside the verified ring: {destination}");
                int[] eligible = cohort == "outside-mixed" ? OutsideAssassins : InsideAssassins;
                if (cohort == "outside-mixed")
                    Runner.Require(eligible.All(id => !IsInsideWall(id)),
                        "the outside Keep cohort already passed the wall");
                int excluded = selection.Contains(soldierId) ? soldierId : laterSoldierId;
                var excludedStart = PathfindingShiftOrders.Tile(excluded);
                var starts = eligible.Select(PathfindingShiftOrders.Tile).ToArray();
                int acceptedOrders = 0;
                var unitOrders = new List<string>();
                var groupPhases = new List<string>();
                var acceptedMembers = new HashSet<int>();
                var unitStates = new List<string>();
                using var observedUnits = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (!selection.Contains(args.UnitId)) return;
                    lock (unitOrders)
                    {
                        if (args.Phase == EventHookPhase.Post && args.ReturnValue != 0 &&
                            (args.TileX, args.TileY) == destination)
                            acceptedMembers.Add(args.UnitId);
                        if (unitOrders.Count < selection.Length * 4)
                            unitOrders.Add($"{args.Phase}:{args.UnitId}@{args.TileX},{args.TileY}" +
                                $" result={args.ReturnValue} skip={args.SkipOriginalFunction}");
                    }
                });
                unitStates.Add(CaptureKeepMoveState(cohort, "before-click", selection));
                lock (WorldActions.Engine())
                {
                    var tiles = GameTileManagerAPI.Instance;
                    int tile = tiles.GetTileId(destination.X, destination.Y);
                    var regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                    AcceptLog.Info($"PATHFINDING_KEEP_DESTINATION cohort={cohort} tile={tile} " +
                        $"flags={tiles.GetTilePropertyFlag(tile)} pcl={regions[tile]} " +
                        $"height={tiles.GetTileHeight(tile)} building={tiles.GetTileBuildingId(tile)}");
                }
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if ((args.TileX, args.TileY) != destination || args.TribeId != KeepActorTribe(eligible[0])) return;
                    lock (unitOrders)
                        if (groupPhases.Count < 8)
                            groupPhases.Add($"{args.Phase} result={args.ReturnValue} skip={args.SkipOriginalFunction}");
                    if (args.Phase == EventHookPhase.Post && args.ReturnValue != 0)
                        Interlocked.Increment(ref acceptedOrders);
                }))
                {
                    bool completed = false;
                    try
                    {
                        foreach (var wait in InputSteps.ClickTile(keepTile.X, keepTile.Y, !ConfigSettings.Settings_SH1RTSControls))
                            yield return wait;
                        yield return new Until("native Keep movement command delivered", () => Volatile.Read(ref acceptedOrders) != 0);
                        unitStates.Add(CaptureKeepMoveState(cohort, "group-accepted", selection));
                        int nextSample = Volatile.Read(ref FrameworkPlugin.Ticks) + 100;
                        yield return new Until("an Assassin reaches the anchored Keep destination", () =>
                        {
                            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                            if (tick >= nextSample)
                            {
                                unitStates.Add(CaptureKeepMoveState(cohort, "in-motion", selection));
                                nextSample = tick + 100;
                            }
                            return eligible.Select(PathfindingShiftOrders.Tile).Where((point, index) => point != starts[index]).Any(point =>
                                Math.Abs(point.X - destination.X) + Math.Abs(point.Y - destination.Y) <= 3);
                        });
                        Runner.Require(PathfindingShiftOrders.Tile(excluded) == excludedStart,
                            "the outside soldier accepted an unreachable Keep movement");
                        lock (unitOrders)
                            AcceptLog.Info($"PATHFINDING_HOVER_CLICK cohort={cohort} orders={Volatile.Read(ref acceptedOrders)} " +
                                $"target={keepId} destination={destination} units={acceptedMembers.Count}/{selection.Length}");
                        completed = true;
                    }
                    finally
                    {
                        if (!completed)
                        {
                            unitStates.Add(CaptureKeepMoveState(cohort, "after-click", selection));
                            foreach (string state in unitStates) AcceptLog.Info(state);
                            lock (unitOrders)
                                AcceptLog.Info($"PATHFINDING_KEEP_UNIT_ORDERS cohort={cohort} " +
                                    $"orders={Volatile.Read(ref acceptedOrders)} destination={destination} " +
                                    $"group={string.Join("; ", groupPhases)} units={string.Join("; ", unitOrders)}");
                        }
                    }
                }
            }
            finally
            {
                lock (WorldActions.Engine())
                {
                    Volatile.Write(ref measurement, null);
                    InputSteps.ClearMapHover();
                }
            }
        }

        private static bool IsKeepMoveFeedback((int File, int Image, int Command, int Detail) feedback) =>
            feedback == (0x6B, 0, 1, 0) || feedback == (0x6B, 0x20, 9, 0) ||
            feedback == (0xAC, 0xB5, 1, -1);

        private static unsafe (int X, int Y) ReadKeepMoveDestination()
        {
            var cursor = GamePlayerManagerAPI.Instance.GetCursorManager();
            return (unchecked((int)cursor.Pointer->r_MouseTileX), unchecked((int)cursor.Pointer->r_MouseTileY));
        }

        private static unsafe int KeepActorTribe(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit)
                ? unit->r_TribeId : 0;

        private static unsafe string CaptureKeepMoveState(string cohort, string phase, int[] selection)
        {
            lock (WorldActions.Engine())
            {
                var observations = new List<string>(selection.Length);
                foreach (int id in selection)
                {
                    if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null) continue;
                    observations.Add($"{id}/{unit->r_GlobalId} tribe={unit->r_TribeId} alive={unit->r_AliveState} " +
                        $"tile={unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY},{unit->r_HeightElevation} " +
                        $"next={unit->r_NextTilePositionX2},{unit->r_NextTilePositionY2} " +
                        $"target={unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2} " +
                        $"path={unit->r_CurrentPathPlanIndex}/{unit->r_PathPlanLength}/{unit->r_PathPlanStateBitFlags} " +
                        $"move={unit->r_MovementSubstep} mode={unit->r_PathConnectionMode} " +
                        $"ai={unit->r_AIState}/{unit->r_AI_LastIssuedTribeCommand}");
                }
                return $"PATHFINDING_KEEP_UNIT_STATE cohort={cohort} phase={phase} " +
                    $"tick={Volatile.Read(ref FrameworkPlugin.Ticks)} {string.Join("; ", observations)}";
            }
        }

        private static IEnumerable<Wait> ClosedWallFixture(Step step) => ClosedWallFixture(ReadLocalEngineTick);

        private static int ReadLocalEngineTick() => Volatile.Read(ref FrameworkPlugin.Ticks);

        private static IEnumerable<Wait> ClosedWallFixture(Func<int> tickSource)
        {
            var tiles = GameTileManagerAPI.Instance;
            lock (WorldActions.Engine())
            {
                const int half = 6;
                var centers = Enumerable.Range(32, 24).SelectMany(distance => new[]
                {
                    (X: keepTile.X + distance, Y: keepTile.Y), (X: keepTile.X - distance, Y: keepTile.Y),
                    (X: keepTile.X, Y: keepTile.Y + distance), (X: keepTile.X, Y: keepTile.Y - distance)
                });
                wallCenter = centers.FirstOrDefault(center => Enumerable.Range(center.Y - half - 2, 2 * half + 5)
                    .All(y => Enumerable.Range(center.X - half - 2, 2 * half + 5).All(x =>
                        IsFreeGround(x, y) && tiles.GetTileHeight(tiles.GetTileId(x, y)) == 8)));
                Runner.Require(wallCenter != default, "no clear flat site for the independent wall fixture");
                west = wallCenter.X - half; east = wallCenter.X + half;
                north = wallCenter.Y - half; south = wallCenter.Y + half;
                BuildWallRing(enemy);
                foreach (var point in RingTiles())
                    if (!IsStressWall(tiles, point.X, point.Y))
                        GameBuildingManagerAPI.Instance.CreateWall(enemy, point.X, point.Y, point.X, point.Y, eMappers.MAPPER_WALL);
            }
            int tick = tickSource();
            yield return new Until("independent wall geometry published", () => tickSource() >= tick + 20);
            CheckWalls(enemy);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(force: true, out _, out string reason), reason);
                var regions = tiles.GetPathConnectionLayer();
                int inside = regions[tiles.GetTileId(wallCenter.X, wallCenter.Y)];
                int outside = regions[tiles.GetTileId(west - 1, wallCenter.Y)];
                Runner.Require(inside > 0 && outside > 0 && inside != outside,
                    $"independent wall did not separate ground components: inside={inside} outside={outside}");
            }
        }

        private static IEnumerable<Wait> GroundBehindWall(Step step)
        {
            string cohort = step.Arg(0);
            bool followUp = cohort == "wall-follow-up";
            bool formation = cohort == "formation-mounted";
            bool occupiedTarget = cohort == "occupied-mounted";
            bool wallTop = cohort == "wall-top" || followUp;
            int offset = cohort == "assassin" ? 2 : 4;
            (int X, int Y) destination;
            int assassin, companion = 0, occupant = 0;
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                int Region(int x, int y) => tiles.GetPathConnectionLayer()[tiles.GetTileId(x, y)];
                int targetRegion = Region(wallCenter.X, wallCenter.Y);
                if (wallTop)
                    destination = (west, wallCenter.Y + step.Int(1, 0));
                else if (occupiedTarget || formation)
                {
                    int targetY = wallCenter.Y + step.Int(1, 0);
                    var candidates = InteriorGround().Where(p => p.X >= west + offset && p.X < east - 1 &&
                        p.Y > north + 1 && p.Y < south - 1 && Region(p.X, p.Y) == targetRegion &&
                        tiles.GetTileUnitId(tiles.GetTileId(p.X, p.Y)) == 0);
                    if (occupiedTarget) candidates = candidates.Where(p => p.Y == targetY);
                    var vacant = candidates.OrderBy(p => Math.Abs(p.Y - targetY)).FirstOrDefault();
                    Runner.Require(vacant != default, $"no vacant interior target for {cohort} near row {targetY}");
                    destination = vacant;
                }
                else
                    destination = InteriorGround().First(p => p.X >= west + offset &&
                        p.X < east - 1 && p.Y > north + 1 && p.Y < south - 1 && Region(p.X, p.Y) == targetRegion);
                const int searchRadius = 20;
                var approaches = Enumerable.Range(north - searchRadius, south - north + 2 * searchRadius + 1)
                    .SelectMany(y => Enumerable.Range(west - searchRadius, east - west + 2 * searchRadius + 1).Select(x => (X: x, Y: y)))
                    .Where(p => (p.X < west || p.X > east || p.Y < north || p.Y > south) &&
                        IsFreeGround(p.X, p.Y) && Region(p.X, p.Y) != 0 && Region(p.X, p.Y) != targetRegion)
                    .OrderBy(p => Math.Abs(destination.X - p.X) + Math.Abs(destination.Y - p.Y)).Take(2).ToArray();
                Runner.Require(approaches.Length == 2, $"wall test needs two distinct exterior starts separated from PCL {targetRegion}");
                AcceptLog.Info($"PATHFINDING_WALL_SETUP cohort={cohort} target={destination}/{targetRegion} starts={string.Join(", ", approaches.Select(p => $"{p}/{Region(p.X, p.Y)}"))}");
                if (occupiedTarget) occupant = Spawn(destination.X, destination.Y, eChimps.CHIMP_TYPE_SPEARMAN);
                if (cohort != "assassin") companion = Spawn(approaches[0].X, approaches[0].Y,
                    cohort == "mounted" || formation || occupiedTarget || wallTop ? eChimps.CHIMP_TYPE_ARAB_HORSEMAN : eChimps.CHIMP_TYPE_SPEARMAN);
                assassin = Spawn(approaches[1].X, approaches[1].Y, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            }
            int[] selected = companion > 0 ? new[] { companion, assassin } : new[] { assassin };
            int[] actors = occupant > 0 ? new[] { companion, assassin, occupant } : selected;
            uint[] globals = actors.Select(WallUnitGlobalId).ToArray();
            int selectedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(selected.ToList()), "wall test selection refused");
            yield return new Until("wall test selection published", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= selectedAt + 4 &&
                LocalSelectionAPI.TryCapture(owner, out var units) && units.Count == selected.Length &&
                Enumerable.Range(0, units.Count).All(index => selected.Contains(units[index].UnitId)));

            var trace = new WallCursorTrace();
            wallCursorTrace = trace;
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(destination.X, destination.Y));
            lock (WorldActions.Engine()) InputSteps.HoverMapTile(destination.X, destination.Y);
            int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
            try
            {
                yield return new Until("ground target behind enemy wall published", () =>
                {
                    lock (WorldActions.Engine()) return CursorMatchesTile(destination) &&
                        GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                        (GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0 ||
                         GamePlayerManagerAPI.Instance.GetHoveredUnitId() == occupant) &&
                        Volatile.Read(ref FrameworkPlugin.Ticks) >= hoverTick + 3;
                });
                if (occupiedTarget)
                {
                    lock (WorldActions.Engine())
                    {
                        var tiles = GameTileManagerAPI.Instance;
                        int tile = tiles.GetTileId(destination.X, destination.Y);
                        Runner.Require(tiles.GetTileUnitId(tile) == occupant && IsInsideWall(occupant),
                            "the intended friendly unit must occupy the wall test target");
                    }
                }
                var feedback = ReadCursorFeedback();
                AcceptLog.Info($"PATHFINDING_WALL_GROUND cohort={cohort} target={destination} feedback={feedback} " +
                    $"units={companion}/{assassin} selectionCalls={trace.Calls} permission={trace.Permission} representative={trace.Representative} " +
                    $"selectionResult={trace.Original}->{trace.Effective} fieldRejects={trace.FieldRejected}/{trace.FieldCalls} " +
                    $"nativePathCalls={trace.NativePathCalls} lastNativePath={trace.NativePathUnit}/{trace.NativePathReached} candidate={trace.Candidate} {trace.TargetState}");
                Runner.Require(feedback == (0x6B, 0, 1, 0) || feedback == (0x6B, 0x20, 9, 0) ||
                    (wallTop && feedback == (0xAC, 181, 1, -1)),
                    "Assassin could not receive a move command at the wall test target");
                if (formation)
                    DispatchWallFormation(assassin, selected.Length, destination);
                else
                    foreach (Wait wait in InputSteps.ClickTile(destination.X, destination.Y, !ConfigSettings.Settings_SH1RTSControls))
                        yield return wait;
                yield return new Until(wallTop ? "Assassin reaches the wall top" : "Assassin arrives inside the enclosure",
                    () => wallTop ? IsOnWall(assassin) : IsInsideWall(assassin));
                if (companion > 0)
                    Runner.Require(!IsInsideWall(companion) && !IsOnWall(companion), "companion climbed the closed wall");
                if (followUp)
                {
                    (int X, int Y) inside;
                    lock (WorldActions.Engine())
                    {
                        inside = InteriorGround().First(p => p.X == west + 2 && p.Y == destination.Y);
                        InputSteps.HoverMapTile(inside.X, inside.Y);
                    }
                    int secondHoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("follow-up target inside the wall published", () =>
                    {
                        lock (WorldActions.Engine()) return CursorMatchesTile(inside) &&
                            GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                            GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0 &&
                            Volatile.Read(ref FrameworkPlugin.Ticks) >= secondHoverTick + 3;
                    });
                    var secondFeedback = ReadCursorFeedback();
                    AcceptLog.Info($"PATHFINDING_WALL_FOLLOW_UP target={inside} feedback={secondFeedback} onWall={IsOnWall(assassin)}");
                    Runner.Require(IsOnWall(assassin), "Assassin left the wall before the second command");
                    Runner.Require(secondFeedback == (0x6B, 0, 1, 0) || secondFeedback == (0x6B, 0x20, 9, 0),
                        "mixed group cannot issue a follow-up move from the wall");
                    foreach (Wait wait in InputSteps.ClickTile(inside.X, inside.Y, !ConfigSettings.Settings_SH1RTSControls))
                        yield return wait;
                    yield return new Until("Assassin reaches ground inside after the second command", () => IsInsideWall(assassin));
                    Runner.Require(!IsInsideWall(companion) && !IsOnWall(companion), "rider crossed the wall on the follow-up move");
                }
            }
            finally
            {
                wallCursorTrace = null;
                lock (WorldActions.Engine())
                {
                    InputSteps.ClearMapHover();
                    for (int i = 0; i < actors.Length; i++)
                        DeleteWallActor(actors[i], globals[i]);
                }
            }
            int cleanupTick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("wall test actors cleared", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= cleanupTick + 10 &&
                !actors.Where((id, i) => WallUnitGlobalId(id) == globals[i] && globals[i] != 0).Any());
        }

        private static IEnumerable<Wait> ShiftWall(Step step)
        {
            var top = (X: west, Y: wallCenter.Y);
            var inside = (X: west + 3, Y: wallCenter.Y);
            var outside = (X: west - 4, Y: wallCenter.Y + 4);
            int[] units;
            lock (WorldActions.Engine())
            {
                var approaches = Enumerable.Range(wallCenter.Y - 5, 11)
                    .SelectMany(y => Enumerable.Range(west - 7, 6).Select(x => (X: x, Y: y)))
                    .Where(p => p != outside && IsFreeGround(p.X, p.Y))
                    .OrderBy(p => Math.Abs(top.X - p.X) + Math.Abs(top.Y - p.Y)).Take(4).ToArray();
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(approaches.Length == 4 && IsFreeGround(inside.X, inside.Y) &&
                    IsFreeGround(outside.X, outside.Y) && IsStressWall(tiles, top.X, top.Y),
                    "wall waypoint setup needs an exterior, a wall top and an interior");
                var kinds = new[] { eChimps.CHIMP_TYPE_ARAB_HORSEMAN, eChimps.CHIMP_TYPE_ARAB_ASSASIN,
                    eChimps.CHIMP_TYPE_SPEARMAN, eChimps.CHIMP_TYPE_ARAB_SLAVE };
                units = approaches.Select((p, index) => Spawn(p.X, p.Y, kinds[index])).ToArray();
            }
            using var queue = new PathfindingShiftOrders(units, top, inside, outside);
            foreach (var wait in queue.SelectAndEnqueue(owner, viaMouse: step.Arg(0, "") == "mouse", traceNativeMoves: true)) yield return wait;
            uint[] globals = units.Select(WallUnitGlobalId).ToArray();
            var start = queue.InitialTiles;
            yield return new Until("wall top, interior and return waypoints were executed", () => queue.Count >= 3);
            queue.Starts(0, top);
            var afterTop = queue.Starts(1, inside);
            var afterInside = queue.Starts(2, outside);
            var tilesAfter = GameTileManagerAPI.Instance;
            Runner.Require(IsStressWall(tilesAfter, afterTop[1].X, afterTop[1].Y) &&
                afterInside[1].X > west && afterInside[1].X < east &&
                afterInside[1].Y > north && afterInside[1].Y < south,
                $"Assassin must reach the wall and then the interior: wall={afterTop[1]} inside={afterInside[1]}");
            foreach (int i in new[] { 0, 2, 3 })
                Runner.Require(afterTop[i] == start[i] && afterInside[i] == start[i],
                    $"ineligible actor {units[i]} moved during the queued wall commands");
            yield return new Until("all four units reach the exterior rally after the wall commands",
                () => units.Select(PathfindingShiftOrders.Tile).All(tile =>
                    tile.X < west && Math.Abs(tile.X - outside.X) + Math.Abs(tile.Y - outside.Y) <= 4));
            yield return new Until("the completed waypoint queue is empty", () => queue.Finished);
            Runner.Require(queue.Count == 3, "a queued wall command ran more than once");
            AcceptLog.Info($"PATHFINDING_SHIFT_WALL completed={queue.Count} sequence=wall,interior,exterior " +
                $"final={string.Join(", ", units.Select(PathfindingShiftOrders.Tile))}");
            lock (WorldActions.Engine())
                for (int i = 0; i < units.Length; i++)
                    DeleteWallActor(units[i], globals[i]);
            yield return new Until("wall waypoint actors removed before the next selection", () =>
                !units.Where((id, i) => WallUnitGlobalId(id) == globals[i] && globals[i] != 0).Any());
        }

        private static unsafe void DeleteWallActor(int id, uint globalId)
        {
            if (globalId != 0 && UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                UnitAccess.IsReallyAlive(unit) && unit->r_GlobalId == globalId)
                unit->r_AliveState = AliveState.MarkedForDeletion;
        }

        private static unsafe uint WallUnitGlobalId(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) ? unit->r_GlobalId : 0;

        private static unsafe bool IsInsideWall(int unitId)
        {
            lock (WorldActions.Engine())
            {
                return UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    unit->r_CurrentTilePositionX > west && unit->r_CurrentTilePositionX < east &&
                    unit->r_CurrentTilePositionY > north && unit->r_CurrentTilePositionY < south;
            }
        }

        private static unsafe bool IsOnWall(int unitId)
        {
            lock (WorldActions.Engine())
            {
                if (!UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit)) return false;
                return IsStressWall(GameTileManagerAPI.Instance, unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
            }
        }

        // This is a measurement of one direct call per fresh tick to the same
        // production helper. The normal native cursor windows end before it begins.
        private static IEnumerable<Wait> DirectSamples(string cohort, int[] selected)
        {
            const int sampleCount = 40;
            var durations = new long[sampleCount];
            int allowed = 0, rejected = 0;
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            for (int i = 0; i < durations.Length; i++)
            {
                yield return new Until("fresh simulation tick for direct building probe", () =>
                    Volatile.Read(ref FrameworkPlugin.Ticks) > tick);
                var sample = DirectSample(selected);
                tick = sample.Tick;
                durations[i] = sample.Elapsed;
                if (sample.Result > 0) allowed++;
                else if (sample.Result == 0) rejected++;
            }
            string timing = HoverMeasurement.ReportTimes(durations, durations.Length, "directCursor");
            AcceptLog.Info($"PATHFINDING_HOVER_DIRECT cohort={cohort} target={keepId}/{keepGlobal} representative={soldierId} allow={allowed} deny={rejected} other={sampleCount - allowed - rejected} {timing}");
        }

        private static unsafe (int Tick, int Result, long Elapsed) DirectSample(int[] selected)
        {
            lock (WorldActions.Engine())
            {
                RequireKeep();
                Runner.Require(GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keepId &&
                    LocalSelectionAPI.TryCapture(owner, out var selection) && selection.Count == selected.Length &&
                    Enumerable.Range(0, selection.Count).All(index => selected.Contains(selection[index].UnitId)) &&
                    IsAlive(soldierId), "the direct benchmark lost its actual hover or selection");
                IntPtr manager = (IntPtr)GameBuildingManagerAPI.Instance.GetBuildingManager().Pointer;
                Runner.Require(manager != IntPtr.Zero, "building manager unavailable");
                int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                long started = Stopwatch.GetTimestamp();
                int result = directQuery(manager, keepId, soldierId);
                return (tick, result, Stopwatch.GetTimestamp() - started);
            }
        }

        internal static void RequireCursorLayout() =>
            Runner.Require(string.Equals(Shared.DebugLogHelper.InstalledNativeSha256(), NativeHash, StringComparison.OrdinalIgnoreCase),
                "unrecognized native cursor dispatcher");

        internal static (int File, int Image, int Command, int Detail) ReadCursorFeedback()
        {
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            Runner.Require(image != IntPtr.Zero, "native cursor dispatcher unavailable");
            return (Marshal.ReadInt32(image, CursorFile), Marshal.ReadInt32(image, CursorImage),
                Marshal.ReadInt32(image, CursorCommand), Marshal.ReadInt32(image, CursorDetail));
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);
    }
}
