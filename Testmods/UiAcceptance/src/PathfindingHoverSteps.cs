using APIShared;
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
using System.Runtime.InteropServices;
using System.Threading;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        // FBCB9319, 8C5F0 building branch. Stores survive the render tail, which clears cursor kind.
        private const int CursorFile = 0x60AD54C, CursorImage = 0x60AD548;
        private const int CursorCommand = 0x60AD55C, CursorDetail = 0x60AD560;

        private static int owner, enemy, keepId, soldierId, laterSoldierId;
        private static readonly int[] OutsideAssassins = new int[8];
        private static readonly int[] InsideAssassins = new int[8];
        private static uint keepGlobal;
        private static (int X, int Y) keepTile, source;
        private static int west, east, north, south;
        private static IDisposable orders;
        private static int acceptedOrders;
        private delegate int BuildingCursorQuery(IntPtr manager, int buildingId, int unitId);

        private static bool instrumented;
        private static BuildingCursorQuery directQuery;
        private static HoverMeasurement measurement;
        [ThreadStatic] private static HoverMeasurement measuringThread;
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
            var probe = runtime == null ? null : AccessTools.Method(runtime, "ProbeNativeManualPath",
                new[] { typeof(int), typeof(int), typeof(int) });
            Runner.Require(cursor != null && probe != null, "Pathfinding cursor instrumentation target unavailable");
            // Use the live process-owned runtime for the companion query. This does
            // not rebind or write the published native entry.
            object instance = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            Runner.Require(instance != null && runtime.IsInstanceOfType(instance), "live Pathfinding command runtime missing");
            directQuery = (BuildingCursorQuery)Delegate.CreateDelegate(typeof(BuildingCursorQuery), instance, cursor);
            UiAcceptancePlugin.Harmony.Patch(cursor,
                prefix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(BeforeBuildingCursor)),
                finalizer: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(AfterBuildingCursor)));
            UiAcceptancePlugin.Harmony.Patch(probe,
                prefix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(BeforeFullProbe)));
            var engine = AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.run), new[] { typeof(bool) });
            Runner.Require(engine != null, "EngineInterface.run timing target unavailable");
            UiAcceptancePlugin.Harmony.Patch(engine,
                prefix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(BeforeEngineRun)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(AfterEngineRun)) { priority = Priority.Last });
            instrumented = true;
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

        private static void BeforeFullProbe()
        {
            if (measuringThread != null) measuringThread.FullProbes++;
            if (measuringRun != null) Interlocked.Increment(ref measuringRun.EngineFullProbes);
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
            Runner.Register("PathfindingHover.Fixture", Fixture);
            Runner.Register("PathfindingHover.Measure", Measure);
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

            int wallTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("published wall geometry", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= wallTick + 20);
            CheckWalls();
            yield return new Until("wall ring and isolated Keep approach published", IsRingReady);
            SpawnUnits();
            yield return new Until("fixture troops spawned", () =>
            {
                lock (HuntSteps.Engine())
                    return IsAlive(soldierId) && IsAlive(laterSoldierId) &&
                        OutsideAssassins.All(IsAlive) && InsideAssassins.All(IsAlive);
            });
        }

        internal static void ReadEffectiveSettings(bool moats)
        {
            object model = GameSteps.ResolveStatic("Pathfinding.PathfindingPlugin::processRoot.Settings");
            Type type = model.GetType();
            var expected = new Dictionary<string, bool>
            {
                ["EnableMod"] = true,
                ["EnableImprovedManualUnitCommands"] = true,
                ["EnableFriendlyMoatTraversal"] = moats,
                ["EnableImprovedAssassinPathfinding"] = true,
                ["EnablePathfindingCore"] = true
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
            lock (HuntSteps.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                owner = HuntSteps.Local();
                enemy = Enumerable.Range(1, 8).FirstOrDefault(id => id != owner && players.GetPlayerKeepId(id) > 0);
                Runner.Require(enemy > 0 && !players.IsPlayerAlliedTo(owner, enemy), "fixture requires a hostile Keep");
                var tiles = GameTileManagerAPI.Instance;
                // The coordinates are the accepted enemy wall fixture in
                // AiGroupAdmissionTest/Fixture.EngageWall.cs on 4spielerkarte.map.
                west = 394; east = 417; north = 269; south = 291;
                keepId = players.GetPlayerKeepId(enemy);
                keepGlobal = 0;
                GameBuilding* keep = GetKeep();
                keepGlobal = keep->r_GlobalId;
                int width = (int)keep->r_OccupyTileGridSize;
                int x = keep->r_TilePositionXBegin, y = keep->r_TilePositionYBegin;
                Runner.Require(width > 1 && x > west && x + width - 1 < east && y > north && y + width - 1 < south,
                    $"the actual enemy Keep footprint {x},{y}+{width} is outside the verified enclosure");
                keepTile = (x + width / 2, y + width / 2);
                Runner.Require(tiles.GetTileBuildingId(tiles.GetTileId(keepTile.X, keepTile.Y)) == keepId,
                    "fixture center is outside the actual enemy Keep");
                source = FindSource();
                BuildWallRing();
                AcceptLog.Info($"PATHFINDING_HOVER_FIXTURE map={tiles.GetCurrentMapSize()} keep={keepId}/{keepGlobal} enemy={enemy} tile={keepTile} ring={west},{north}..{east},{south} source={source}");
            }
        }

        private static void SpawnUnits()
        {
            lock (HuntSteps.Engine())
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

        private static void BuildWallRing()
        {
            var buildings = GameBuildingManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            int before = players.GetGoodAmount(enemy, eGoods.STORED_STONE_BLOCKS);
            for (int i = 0; i < 15; i++) players.TryAddGood(enemy, eGoods.STORED_STONE_BLOCKS, 25);
            int after = players.GetGoodAmount(enemy, eGoods.STORED_STONE_BLOCKS);
            Runner.Require(after >= 2 * (east - west + south - north), $"wall owner lacks stone, before={before} after={after}");
            buildings.CreateWall(enemy, west, south, east, south, eMappers.MAPPER_WALL);
            buildings.CreateWall(enemy, west, north, east, north, eMappers.MAPPER_WALL);
            buildings.CreateWall(enemy, west, north, west, south, eMappers.MAPPER_WALL);
            buildings.CreateWall(enemy, east, north, east, south, eMappers.MAPPER_WALL);
            AcceptLog.Info($"PATHFINDING_HOVER_WALLS owner={enemy} stone={before}/{after}/{players.GetGoodAmount(enemy, eGoods.STORED_STONE_BLOCKS)}");
        }

        private static void CheckWalls()
        {
            lock (HuntSteps.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var failures = new List<string>();
                foreach (var point in RingTiles())
                {
                    int tile = tiles.GetTileId(point.X, point.Y);
                    TilePropertyFlag flags = tiles.GetTilePropertyFlag(tile);
                    int ownerAtTile = (tiles.GetWallOwnerLayer()[tile] & 7) + 1;
                    if ((flags & TilePropertyFlag.IsWall) != 0 && ownerAtTile == enemy) continue;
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
            lock (HuntSteps.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var components = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                int start = tiles.GetTileId(source.X, source.Y);
                var entrance = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(enemy);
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
                keep->r_PlayerIdOwner != enemy || (keepGlobal != 0 && keep->r_GlobalId != keepGlobal))
                throw new StepFailure("fixture Keep identity changed");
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
            int selectedAt = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(selection.ToList()), "fixture selection refused");
            yield return new Until("fixture selection confirmed", () =>
                Volatile.Read(ref UiAcceptancePlugin.Ticks) >= selectedAt + 4 &&
                LocalSelectionAPI.TryCapture(owner, out var current) && current.Count == selection.Length &&
                Enumerable.Range(0, current.Count).All(index => selection.Contains(current[index].UnitId)));

            Runner.Require(LocalSelectionAPI.TryCapture(owner, out var actual), "selection disappeared before hover");
            string actualOrder = string.Join(",", Enumerable.Range(0, actual.Count).Select(index => actual[index].UnitId));
            var observed = new HoverMeasurement();
            lock (HuntSteps.Engine())
            {
                RequireKeep();
                Volatile.Write(ref measurement, observed);
                InputSteps.HoverMapTile(keepTile.X, keepTile.Y);
            }
            try
            {
                yield return new Until("native cursor picked the Keep", () =>
                {
                    lock (HuntSteps.Engine()) return GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keepId;
                });
                int start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                AcceptLog.Info($"PATHFINDING_HOVER_BEGIN cohort={cohort} tick={start} target={keepId}/{keepGlobal} requested={string.Join(",", selection)} actual={actualOrder}");
                yield return new Until("stationary world hover ticks", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= start + count);

                bool observedAttack;
                lock (HuntSteps.Engine())
                {
                    Volatile.Write(ref measurement, null);
                    RequireKeep();
                    var (file, sprite, command, detail) = ReadCursorFeedback();
                    observedAttack = file == 0x6B && sprite == 0x20 && command == 9 && detail == 1;
                    AcceptLog.Info($"PATHFINDING_HOVER_END cohort={cohort} tick={Volatile.Read(ref UiAcceptancePlugin.Ticks)} target={GamePlayerManagerAPI.Instance.GetHoveredBuildingId()} file={file} image={sprite} command={command} detail={detail} attack={observedAttack}");
                    Runner.Require(GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keepId,
                        "native hover lost the Keep target for " + cohort);
                }

                observed.Log(cohort);
                Runner.Require(!mustReject || !observedAttack, "ordinary soldier was offered attack through the closed ring");
                if (cohort == "soldier" || cohort == "outside-mixed")
                    foreach (Wait wait in DirectSamples(cohort, selection)) yield return wait;

                if (!click) yield break;
                if (!observedAttack)
                {
                    AcceptLog.Info($"PATHFINDING_HOVER_CLICK_SKIPPED cohort={cohort} native attack cursor unavailable");
                    yield break;
                }
                Volatile.Write(ref acceptedOrders, 0);
                orders = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.AICommand == TribeAICommand.AttackBuilding &&
                        args.TargetValue1 == keepId && unchecked((uint)args.TargetValue2) == keepGlobal)
                        Interlocked.Increment(ref acceptedOrders);
                });
                foreach (var wait in InputSteps.ClickTile(keepTile.X, keepTile.Y, !ConfigSettings.Settings_SH1RTSControls))
                    yield return wait;
                yield return new Until("native building attack command delivered", () => Volatile.Read(ref acceptedOrders) != 0);
                AcceptLog.Info($"PATHFINDING_HOVER_CLICK orders={Volatile.Read(ref acceptedOrders)} target={keepId}");
            }
            finally
            {
                orders?.Dispose();
                orders = null;
                lock (HuntSteps.Engine())
                {
                    Volatile.Write(ref measurement, null);
                    InputSteps.ClearMapHover();
                }
            }
        }

        // This is a measurement of one direct call per fresh tick to the same
        // production helper. The normal native cursor windows end before it begins.
        private static IEnumerable<Wait> DirectSamples(string cohort, int[] selected)
        {
            const int sampleCount = 40;
            var durations = new long[sampleCount];
            int allowed = 0, rejected = 0;
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            for (int i = 0; i < durations.Length; i++)
            {
                yield return new Until("fresh simulation tick for direct building probe", () =>
                    Volatile.Read(ref UiAcceptancePlugin.Ticks) > tick);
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
            lock (HuntSteps.Engine())
            {
                RequireKeep();
                Runner.Require(GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keepId &&
                    LocalSelectionAPI.TryCapture(owner, out var selection) && selection.Count == selected.Length &&
                    Enumerable.Range(0, selection.Count).All(index => selected.Contains(selection[index].UnitId)) &&
                    IsAlive(soldierId), "the direct benchmark lost its actual hover or selection");
                IntPtr manager = (IntPtr)GameBuildingManagerAPI.Instance.GetBuildingManager().Pointer;
                Runner.Require(manager != IntPtr.Zero, "building manager unavailable");
                int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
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
