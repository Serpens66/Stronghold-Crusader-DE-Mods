using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using APIShared.Presentation;
using HarmonyLib;
using SHCDESE.API;

namespace InGameTestFramework
{
    // One measurement per fresh load. Bits 1/2/4/8: triggers, arrays, tiles, radar.
    public sealed partial class TestModule : ITestModule
    {
        private static readonly double TickMs = 1000.0 / Stopwatch.Frequency;
        private static readonly double[] Frames = new double[50000];
        private static volatile Window current;
        private static Func<long> allocated;
        private static RadarRefreshRegistration radar;
        private static FieldInfo triggers, selection;
        private static int focus;
        private static volatile int zonePhase;
        private static int zoneHandle, callsWithZone;
        private static string zoneFailure;

        private static void ZoneCheck(int tick)
        {
            if (zonePhase == 0) return;
            try
            {
                if (zonePhase == 1 || zonePhase == 3)
                {
                    zoneHandle = GameTriggerManager.Instance.AddRectTrigger(focus, focus, 4, 4);
                    if (zoneHandle <= 0) throw new InvalidOperationException("Cannot create fixture zone");
                    zonePhase = zonePhase == 3 ? 4 : 2;
                }
                else if (zonePhase == 5 || (zonePhase == 2 && callsWithZone > 0))
                {
                    if (!GameTriggerManager.Instance.RemoveTrigger(zoneHandle)) throw new InvalidOperationException("Cannot remove zone");
                    zonePhase = 0;
                }
            }
            catch (Exception ex) { zoneFailure = ex.ToString(); zonePhase = 0; }
        }
        private sealed class Window
        {
            public long Busy, Bytes, Trigger, Tile, PayloadSaved;
            public int Runs, Scans, Skips, Copies, Wrong, TileCalls, Compact;
            public int Prepared, MinCount, MaxCount;
            public Coverage Area;
        }

        public void Register(Scenario s, string directory)
        {
            Runner.Register("Perf.Install", step => GameSteps.Do(Install));
            Runner.Register("Perf.Configure", Configure);
            Runner.Register("Perf.Measure", Measure);
            Runner.Register("Perf.Focus", Focus);
            Runner.Register("Perf.Owners", step => GameSteps.Do(VerifyOwners));
            Runner.Register("Perf.PairedPan", PairedPan);
            Runner.Register("Perf.Selection", SelectionTest);
        }

        private static FieldInfo Flag(string name, string field = "Enabled") =>
            AccessTools.Field(AccessTools.TypeByName("BugfixesAndQoL.VanillaPerformance." + name), field)
            ?? throw new StepFailure("Missing " + name + "." + field);

        private static void Install()
        {
            triggers = AccessTools.Field(typeof(RadarPresentation).Assembly.GetType("APIShared.ScriptExtenderFixes.IdleTriggerScan"), "enabled");
            selection = Flag("SelectionStorage");
            // The release default avoids installing this opt-in patch. Exercise the
            // same installer once for all variants so that their overhead is equal.
            if (Runner.Active.Role == "sp") AccessTools.Method(selection.DeclaringType, "Install").Invoke(null, new object[] { FrameworkPlugin.Log });
            if (Runner.Active.Role == "sp") TileLookahead.Install(FrameworkPlugin.Log);
            radar = (RadarRefreshRegistration)Flag("MinimapRefreshThrottle", "refresh").GetValue(null);
            Runner.Require(radar != null && (bool)triggers.GetValue(null), "Missing active radar / trigger hooks");
            radar.SetProjectionObservation(true);
            GameTimeManagerAPI.Instance.OnTick += ZoneCheck;
            var counter = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            if (counter != null) allocated = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), counter);
            var h = new Harmony("Serp.PerformanceAcceptance");
            void Watch(Type owner, string method, string start, string end)
            {
                h.Patch(AccessTools.Method(owner, method),
                    prefix: start == null ? null : new HarmonyMethod(typeof(TestModule), start) { priority = Priority.First },
                    postfix: new HarmonyMethod(typeof(TestModule), end) { priority = Priority.Last });
            }
            if (Runner.Active.Role == "sp") h.Patch(AccessTools.Method(typeof(TileLookahead), "Warm"),
                transpiler: new HarmonyMethod(typeof(TestModule), nameof(CountPrepared)));
            Watch(typeof(EngineInterface), "run", nameof(BeginRun), nameof(EndRun));
            Watch(typeof(GameTriggerManager), "Update", nameof(Start), nameof(EndScan));
            Watch(typeof(TilemapManager), "endTileRefresh", nameof(Start), nameof(EndTiles));
            Watch(typeof(EngineInterface), "CopyPlayStateStruct", null, nameof(CheckSelection));
        }

        // Count only dirty entries actually cleared by the lookahead.
        private static IEnumerable<CodeInstruction> CountPrepared(IEnumerable<CodeInstruction> body)
        {
            int matches = 0;
            foreach (var instruction in body)
            {
                yield return instruction;
                if (instruction.operand is MethodInfo m && m.Name == "Set" && m.DeclaringType == typeof(int[,]))
                {
                    matches++;
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TestModule), nameof(Prepared)));
                }
            }
            if (matches != 1) throw new InvalidOperationException("Unexpected dirty tile write count");
        }

        private static void Prepared()
        {
            var w = current;
            if (w != null) w.Prepared++;
        }

        private static void Start(out long __state) => __state = Stopwatch.GetTimestamp();

        private static void EndScan(long __state, bool __runOriginal)
        {
            if ((zonePhase == 2 || zonePhase == 4) && __runOriginal) callsWithZone++;
            var w = current;
            if (w == null) return;
            w.Trigger += Stopwatch.GetTimestamp() - __state;
            if (__runOriginal) w.Scans++; else w.Skips++;
        }

        private static void EndTiles(long __state, int ___leftBounds, int ___rightBounds, int ___topBounds, int ___bottomBounds)
        {
            var w = current;
            if (w == null) return;
            w.Tile += Stopwatch.GetTimestamp() - __state;
            w.TileCalls++;
            w.Area?.Include(___leftBounds, ___rightBounds, ___topBounds, ___bottomBounds);
        }

        private static void BeginRun(out (long Time, long Bytes) __state) =>
            __state = (Stopwatch.GetTimestamp(), allocated?.Invoke() ?? 0);

        private static void EndRun((long Time, long Bytes) __state)
        {
            var w = current;
            if (w == null) return;
            w.Busy += Stopwatch.GetTimestamp() - __state.Time;
            w.Bytes += (allocated?.Invoke() ?? 0) - __state.Bytes;
            w.Runs++;
        }

        private static void CheckSelection(EngineInterface.PlayState __result, int[] __1)
        {
            var w = current;
            if (w == null || __result == null) return;
            int n = __result.numSelectedChimps;
            w.MinCount = Math.Min(w.MinCount, n);
            w.MaxCount = Math.Max(w.MaxCount, n);
            w.PayloadSaved += 8L * (10000 - __result.selectedChimps.Length);
            if (__result.selectedChimps.Length == n && __result.selectedChimpTypes.Length == n) w.Compact++;
            if (__result.selectedChimps.Length < n || __result.selectedChimpTypes.Length < n) w.Wrong++;
            else for (int i = 0; i < n; i++)
                if (__result.selectedChimps[i] != __1[i*2] || __result.selectedChimpTypes[i] != __1[i*2+1]) w.Wrong++;
            w.Copies++;
        }

        private static IEnumerable<Wait> Configure(Step step)
        {
            int mask = step.Int(0);
            Runner.Require(GamePlayerManagerAPI.Instance.IsLocalPaused(), "Fixture not paused");
            triggers.SetValue(null, (mask & 1) != 0);
            selection.SetValue(null, (mask & 2) != 0);
            TileLookahead.Enabled = (mask & 4) != 0;
            radar.SetInterval(100);
            radar.SetPanInterval((mask & 8) == 0 ? 0 : 33);
            Runner.Require(GameTriggerManager.Instance.GetAllTriggers().Length == 0, "Expected empty zone set");
            int size = Math.Min(800, GameMap.tilemapSize - 4);
            Runner.Require(size >= 390, "Requires a large map");
            if (GameMap.instance.RadarMapWidth != size) GameMap.instance.SetRadarTexturePixelSize(size);
            PerfectPixelWithZoom.instance.SetZoomImmediate(0.7f);
            focus = GameMap.tilemapSize / 2;
            if ((mask & 1) != 0) { callsWithZone = 0; zonePhase = 1; }
            var create = AccessTools.Method(selection.DeclaringType, "Create");
            foreach (int count in new[] { 0, 1, 128, 9999, 10000 })
            {
                var state = (EngineInterface.PlayState)create.Invoke(null, new object[] { count });
                int expected = (mask & 2) != 0 ? count : 10000;
                Runner.Require(state.selectedChimps.Length == expected && state.selectedChimpTypes.Length == expected &&
                    new EngineInterface.PlayState().selectedChimps.Length == 10000, "Selection allocation scope for " + count);
            }
            Move(0);
            yield return new Delay(450);
            AcceptLog.Info($"PERF_SETUP mask={mask} map={GameMap.tilemapSize} radar={GameMap.instance.RadarMapWidth} zoom={PerfectPixelWithZoom.instance.getZoom()} display={UnityEngine.Screen.width}x{UnityEngine.Screen.height}");
        }

        private static void Move(int offset)
        {
            var map = GameMap.instance;
            map.mapGameTileToTilemapCoord(focus + offset, focus - offset, out int x, out int y);
            float wx = 0, wy = 0;
            TilemapManager.instance.translateTileToScreenCoords(x, y, 1, ref wx, ref wy);
            CameraControls2D.instance.setCameraPos(wx, wy + map.getMapTile(x,y).testHeight);
            map.PreCalcScreenCentre();
        }

        private static int Ticks => Volatile.Read(ref FrameworkPlugin.Ticks);

        private static IEnumerable<Wait> Measure(Step step)
        {
            int mask = step.Int(0), target = step.Int(1);
            int warm = Ticks;
            while (Ticks - warm < 90) yield return NextFrame.Instance;
            Runner.Require(zoneFailure == null && zonePhase == 0 && GameTriggerManager.Instance.GetAllTriggers().Length == 0,
                zoneFailure ?? "Trigger did not resume after zone registration");
            int begin = Ticks, n = 0, changes = 0, longFrames = 0, lastX = -1, lastY = -1;
            Runner.Require(RadarPresentation.TryGetDisplayedProjection(out var before), "No initial uploaded projection");
            int gc = GC.CollectionCount(0);
            var w = new Window();
            long start = Stopwatch.GetTimestamp(), last = start;
            current = w;
            try
            {
                while (Ticks - begin < target)
                {
                    int phase = (Ticks - begin) % 180;
                    Move(phase < 45 ? phase : phase < 135 ? 90 - phase : phase - 180);
                    int x = GameMap.instance.ScreenCentreTileX, y = GameMap.instance.ScreenCentreTileY;
                    if (x != lastX || y != lastY) changes++;
                    lastX = x;
                    lastY = y;
                    yield return NextFrame.Instance;
                    long now = Stopwatch.GetTimestamp();
                    double ms = (now - last) * TickMs;
                    if (ms > 50) longFrames++;
                    if (n == Frames.Length) throw new StepFailure("Frame sample limit exceeded");
                    Frames[n++] = ms;
                    last = now;
                }
            }
            finally { current = null; }
            int ticks = Ticks - begin, collections = GC.CollectionCount(0) - gc;
            double seconds = (last - start) * TickMs / 1000;
            Array.Sort(Frames, 0, n);
            Runner.Require(RadarPresentation.TryGetDisplayedProjection(out var after), "No final uploaded projection");
            AcceptLog.Info(FormattableString.Invariant($"PERF_RESULT mask={mask} ticks={ticks} sec={seconds:F3} tps={ticks/seconds:F2} frames={n} fps={n/seconds:F2} p50={Frames[n/2]:F3} p95={Frames[n*95/100]:F3} p99={Frames[n*99/100]:F3} max={Frames[n-1]:F3} over50={longFrames} gc={collections} runs={w.Runs} busyMs={w.Busy*TickMs/ticks:F4} alloc={(allocated == null ? -1 : w.Bytes/ticks)} scans={w.Scans} skips={w.Skips} scanMs={w.Trigger*TickMs/ticks:F5} copies={w.Copies} compact={w.Compact} payloadSaved={w.PayloadSaved} wrong={w.Wrong} prepared={w.Prepared} tileCalls={w.TileCalls} tileMs={w.Tile*TickMs/n:F5} moves={changes} draws={after.Sequence-before.Sequence}"));
            Runner.Require(changes > target/5 && after.Sequence > before.Sequence && before.Width == after.Width, "Camera or radar stalled");
            Runner.Require(w.Copies > 0 && w.Wrong == 0 && w.Compact == ((mask & 2) == 0 ? 0 : w.Copies), "Selection copy mismatch");
            Runner.Require(((mask & 1) == 0 ? w.Scans : w.Skips) > 0, "Trigger treatment not observed");
            Runner.Require(w.TileCalls > 0 && !TileLookahead.Failed && ((mask & 4) != 0 || w.Prepared == 0), "Tile hook failed");
        }
    }
}
