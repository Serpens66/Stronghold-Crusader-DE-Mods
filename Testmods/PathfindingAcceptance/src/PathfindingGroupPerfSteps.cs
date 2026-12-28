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
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace InGameTestFramework
{
    // GRP-01 / WEG-05 cost estimates (measured on the Release build without DevDiag):
    //  2. Assassin climber slot proofs (TryAcceptMemberSlot -> ProbeMoveMemberNative, at most 32 per command) and
    //     the member rule of the click (ClassifyMemberRoute over the route graph),
    //  3. cursor witness of a pure digger group behind an own moat with a far target (sliced route field),
    //  4. ladder traffic: hover and click of a group onto a target behind a ladder while another group climbs it.
    //     Every confirmed or released ladder participation changes the ladder edge cost and rebuilds the
    //     ladder-capable route fields (FastRoutePool.Acquire -> FastRouteField.Reset); compared with a control
    //     hover/click of the same group without traffic (LEI-01: no extra work per unit and hover frame).
    // (Case 1, the WetLadder rebind, was removed with the WetLadder mechanism.)
    // Timing: step-scoped Harmony wrappers around the named Pathfinding methods (keyed by the nearest
    // wrapped caller), Unity frame intervals (static onBeforeRender) and simulation tick intervals.
    // No contract exists for these costs: limits only flag values. A step fails only when the measured
    // path was not exercised, the order was not delivered or the test world could not be built.
    internal static partial class PathfindingHoverSteps
    {
        private static readonly string[] PerfMethods =
        {
            "BeginManualGroupAdmission", "EvaluateMoveMembersByRule", "PrepareDefaultGroupDestinations", "TryAcceptMemberSlot",
            "ProbeMoveMemberNative", "RejectUnreachableCursorClimb", "TryAllowUnitMoveRegion", "TryPrepareShortManualMoatRoute",
            "ClassifyManualMoatRoute", "ClassifyMoveMemberRoute", "ClassifyMemberRoute", "ClassifyManualRoute", "TrySelectLadder",
            "TryQualifyMoveWitness"
        };

        private sealed class PerfStat
        {
            internal int Calls, True;
            internal readonly List<long> Samples = new List<long>();
        }

        private struct PerfFrame
        {
            internal long Start;
            internal int Depth;
        }

        private sealed class PerfWindow
        {
            private readonly object gate = new object();
            private List<long> frames = new List<long>(4096), ticks = new List<long>(8192);
            private int lastFrame = -1;
            private long lastFrameStamp, lastTickStamp;

            internal void Frame()
            {
                int frame = Time.frameCount;
                long now = Stopwatch.GetTimestamp();
                lock (gate)
                {
                    if (frame == lastFrame) return;
                    if (lastFrameStamp != 0 && frames.Count < 200000) frames.Add(now - lastFrameStamp);
                    lastFrame = frame;
                    lastFrameStamp = now;
                }
            }

            internal void Tick()
            {
                long now = Stopwatch.GetTimestamp();
                lock (gate)
                {
                    if (lastTickStamp != 0 && ticks.Count < 400000) ticks.Add(now - lastTickStamp);
                    lastTickStamp = now;
                }
            }

            internal int FrameCount { get { lock (gate) return frames.Count; } }

            // Starts a new phase; the interval that spans the phase boundary belongs to the new phase.
            internal (List<long> Frames, List<long> Ticks) Cut()
            {
                lock (gate)
                {
                    var result = (frames, ticks);
                    frames = new List<long>(4096);
                    ticks = new List<long>(8192);
                    return result;
                }
            }
        }

        private static readonly object perfGate = new object();
        private static readonly Dictionary<string, PerfStat> perfStats = new Dictionary<string, PerfStat>(StringComparer.Ordinal);
        private static bool perfActive;
        private static List<(MethodBase Target, MethodInfo Prefix, MethodInfo Postfix)> perfPatches;
        [ThreadStatic] private static List<string> perfStack;
        private static PerfWindow perfWindow;
        private static (int X, int Y) perfRing;
        private static int perfRingRadius;

        private static void RegisterGroupPerfSteps()
        {
            Runner.Register("PathfindingGroupPerf.ClimberSlots", PerfClimberSlots);
            Runner.Register("PathfindingGroupPerf.DiggerRing", PerfDiggerRing);
            Runner.Register("PathfindingGroupPerf.DiggerCursor", PerfDiggerCursor);
            Runner.Register("PathfindingGroupPerf.LadderTraffic", PerfLadderTraffic);
        }

        // ---- Instrumentation -------------------------------------------------------------------------

        private static void PerfPrefix(MethodBase __originalMethod, out PerfFrame __state)
        {
            var stack = perfStack ??= new List<string>();
            __state = new PerfFrame { Depth = stack.Count, Start = Stopwatch.GetTimestamp() };
            stack.Add(__originalMethod.Name);
        }

        private static void PerfPostfix(MethodBase __originalMethod, PerfFrame __state) => PerfRecord(__originalMethod, __state, null);

        private static void PerfPostfixBool(MethodBase __originalMethod, PerfFrame __state, bool __result) =>
            PerfRecord(__originalMethod, __state, __result);

        private static void PerfRecord(MethodBase method, PerfFrame state, bool? result)
        {
            long elapsed = Stopwatch.GetTimestamp() - state.Start;
            var stack = perfStack;
            string parent = stack != null && state.Depth > 0 && state.Depth <= stack.Count ? stack[state.Depth - 1] : "-";
            // A wrapped method that threw skipped its postfix; the caller's postfix drops that stale entry.
            if (stack != null && stack.Count > state.Depth) stack.RemoveRange(state.Depth, stack.Count - state.Depth);
            string key = method.Name + "<" + parent;
            lock (perfGate)
            {
                if (!perfActive) return;
                if (!perfStats.TryGetValue(key, out PerfStat stat)) perfStats.Add(key, stat = new PerfStat());
                stat.Calls++;
                if (result == true) stat.True++;
                if (stat.Samples.Count < 65536) stat.Samples.Add(elapsed);
            }
        }

        private static void PerfFrameHook() => perfWindow?.Frame();

        private static void BeginGroupPerf(string[] methods = null)
        {
            Runner.Require(perfPatches == null && perfWindow == null, "group perf instrumentation is already active");
            var prefix = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPrefix));
            var plain = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPostfix));
            var flag = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPostfixBool));
            methods ??= PerfMethods;
            var targets = PerfResolveMethods(methods);
            var missing = methods.Where(name => targets.All(method => method.Name != name)).ToList();
            Runner.Require(missing.Count == 0, $"Pathfinding build lacks the measured methods: {string.Join(", ", missing)}");
            lock (perfGate) { perfStats.Clear(); perfActive = true; }
            perfPatches = new List<(MethodBase, MethodInfo, MethodInfo)>();
            try
            {
                lock (WorldActions.Engine())
                    foreach (MethodInfo method in targets)
                    {
                        MethodInfo postfix = method.ReturnType == typeof(bool) ? flag : plain;
                        FrameworkPlugin.Harmony.Patch(method, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
                        perfPatches.Add((method, prefix, postfix));
                    }
            }
            catch
            {
                EndGroupPerf();
                throw;
            }
            perfWindow = new PerfWindow();
            Application.onBeforeRender += PerfFrameHook;
            AcceptLog.Info($"PATHFINDING_GROUP_PERF_PROBE patched={targets.Count} " +
                $"methods=[{string.Join(" ", targets.Select(method => method.DeclaringType.Name + "." + method.Name))}]");
        }

        private static void EndGroupPerf()
        {
            Application.onBeforeRender -= PerfFrameHook;
            perfWindow = null;
            lock (perfGate) { perfActive = false; perfStats.Clear(); }
            var patches = perfPatches;
            perfPatches = null;
            if (patches == null) return;
            lock (WorldActions.Engine())
                foreach (var patch in patches)
                {
                    FrameworkPlugin.Harmony.Unpatch(patch.Target, patch.Prefix);
                    FrameworkPlugin.Harmony.Unpatch(patch.Target, patch.Postfix);
                }
        }

        private static Dictionary<string, PerfStat> LogGroupPerfMethods(string label, string phase)
        {
            Dictionary<string, PerfStat> copy;
            lock (perfGate)
            {
                copy = new Dictionary<string, PerfStat>(perfStats, StringComparer.Ordinal);
                perfStats.Clear();
            }
            foreach (var pair in copy.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_METHOD case={label} phase={phase} method={pair.Key} calls={pair.Value.Calls} " +
                    $"true={pair.Value.True} {PerfTimes(pair.Value.Samples, "")}");
            return copy;
        }

        private static double PerfMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        private static string PerfF(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

        private static string PerfTimes(List<long> samples, string scope)
        {
            if (samples.Count == 0) return $"{scope}n=0";
            long[] sorted = samples.ToArray();
            Array.Sort(sorted);
            long At(double quantile) => sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(quantile * (sorted.Length - 1)))];
            return
                $"{scope}n={sorted.Length} {scope}firstMs={PerfF(PerfMs(samples[0]), "F3")} {scope}p50Ms={PerfF(PerfMs(At(0.5)), "F3")} " +
                $"{scope}p95Ms={PerfF(PerfMs(At(0.95)), "F3")} {scope}p99Ms={PerfF(PerfMs(At(0.99)), "F3")} {scope}maxMs={PerfF(PerfMs(sorted[sorted.Length - 1]), "F3")} " +
                $"{scope}totalMs={PerfF(PerfMs(sorted.Sum()), "F3")} {scope}over50={sorted.Count(value => PerfMs(value) > 50)} " +
                $"{scope}over100={sorted.Count(value => PerfMs(value) > 100)}";
        }

        private static (double FrameMax, double TickMax, double FrameP95) LogGroupPerfWindow(string label, string phase)
        {
            var (frames, ticks) = perfWindow.Cut();
            AcceptLog.Info($"PATHFINDING_GROUP_PERF_FRAMES case={label} phase={phase} {PerfTimes(frames, "frame")} {PerfTimes(ticks, "tick")}");
            return (frames.Count == 0 ? 0 : PerfMs(frames.Max()), ticks.Count == 0 ? 0 : PerfMs(ticks.Max()), PerfQuantileMs(frames, 0.95));
        }

        // Same quantile rule as PerfTimes.
        private static double PerfQuantileMs(List<long> samples, double quantile)
        {
            if (samples.Count == 0) return 0;
            long[] sorted = samples.ToArray();
            Array.Sort(sorted);
            return PerfMs(sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(quantile * (sorted.Length - 1)))]);
        }

        private static PerfStat PerfFind(Dictionary<string, PerfStat> stats, string key) =>
            stats.TryGetValue(key, out PerfStat stat) ? stat : new PerfStat();

        // One method over all of its wrapped callers.
        private static PerfStat PerfAll(Dictionary<string, PerfStat> stats, string method)
        {
            var total = new PerfStat();
            foreach (var pair in stats.Where(pair => pair.Key.StartsWith(method + "<", StringComparison.Ordinal)))
            {
                total.Calls += pair.Value.Calls;
                total.True += pair.Value.True;
                total.Samples.AddRange(pair.Value.Samples);
            }
            return total;
        }

        private static double PerfMaxAll(Dictionary<string, PerfStat> stats, string method)
        {
            var all = PerfAll(stats, method);
            return all.Samples.Count == 0 ? 0 : PerfMs(all.Samples.Max());
        }

        private static double PerfSum(Dictionary<string, PerfStat> stats, string method) =>
            stats.Where(pair => pair.Key.StartsWith(method + "<", StringComparison.Ordinal)).Sum(pair => PerfMs(pair.Value.Samples.Sum()));

        private static double PerfMax(Dictionary<string, PerfStat> stats, string key) =>
            stats.TryGetValue(key, out PerfStat stat) && stat.Samples.Count > 0 ? PerfMs(stat.Samples.Max()) : 0;

        private static Dictionary<string, string> PerfArgs(Step step)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string arg in step.Args)
            {
                int separator = arg.IndexOf('=');
                Runner.Require(separator > 0 && !result.ContainsKey(arg.Substring(0, separator)), $"argument {arg} is not a unique key=value pair");
                result.Add(arg.Substring(0, separator), arg.Substring(separator + 1));
            }
            return result;
        }

        private static int PerfInt(Dictionary<string, string> args, string key, int fallback) =>
            args.TryGetValue(key, out string value) ? int.Parse(value, CultureInfo.InvariantCulture) : fallback;

        private static int PerfChebyshev((int X, int Y) a, (int X, int Y) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        private static List<(int Id, uint Global)> PerfSpawn(IEnumerable<(int X, int Y)> tiles, eChimps type) =>
            tiles.Select(tile => SpawnRegressionActor(owner, tile, type)).ToList()
                .Select(id => (id, ReadRegressionActorIdentity(id))).ToList();

        private static IEnumerable<Wait> PerfRemove(List<(int Id, uint Global)> actors)
        {
            foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            yield return new Until("measured actors retired", () =>
            {
                lock (WorldActions.Engine()) return actors.All(actor => RegressionIdentityRemoved(actor.Id, actor.Global));
            });
        }

        // Hover (cursor witness with the group selected), click, then a settle window. Frames and ticks of
        // the click window include the click tick; method costs are logged per phase.
        private sealed class PerfClick
        {
            internal (int File, int Image, int Command, int Detail) Cursor;
            internal long ClickStamp, PreStamp, OuterPost, OuterResult, LastPost, LastResult;
            internal int HoverTick, ClickTick, Depth, HoverFramesSampled;
            internal bool HoverExtensionMet = true;
            internal Action CaptureOuterPost;
            internal Dictionary<string, PerfStat> Hover, Click;
            internal (double FrameMax, double TickMax, double FrameP95) HoverWindow, ClickWindow;
            // The outermost Post closes the clicked order; nested same-tribe orders post earlier. Without a
            // balanced outer Post (a skipped nested Pre emits none) the last observed Post stands in.
            internal long PostStamp => OuterPost != 0 ? OuterPost : LastPost;
            internal long Result => OuterPost != 0 ? OuterResult : LastResult;
            internal bool Delivered => PostStamp != 0 && Result > 0;
        }

        // hoverUntil (optional): the hover window lasts at least hoverFrames and then until hoverUntil(hoverTick) holds,
        // at most maxHoverFrames frames or maxHoverTicks ticks; click.HoverExtensionMet reports whether it held.
        private static IEnumerable<Wait> PerfHoverAndClick(string label, (int X, int Y) target, Func<bool> hover, int tribe,
            int hoverFrames, int settleTicks, PerfClick click, Func<int, bool> hoverUntil = null, int maxHoverFrames = 0, int maxHoverTicks = 0,
            int building = 0, uint buildingGlobal = 0, int formationHold = -1)
        {
            int armed = 0;
            void RecordOrder(EventHookPhase phase, long result)
            {
                if (Volatile.Read(ref armed) == 0) return;
                if (phase == EventHookPhase.Pre)
                {
                    if (Interlocked.Increment(ref click.Depth) == 1)
                        Interlocked.CompareExchange(ref click.PreStamp, Stopwatch.GetTimestamp(), 0);
                    return;
                }
                long now = Stopwatch.GetTimestamp();
                Volatile.Write(ref click.LastResult, result);
                Volatile.Write(ref click.LastPost, now);
                if (Interlocked.Decrement(ref click.Depth) <= 0 && Interlocked.CompareExchange(ref click.OuterPost, now, 0) == 0)
                {
                    Volatile.Write(ref click.OuterResult, result);
                    click.CaptureOuterPost?.Invoke();
                }
            }
            using var moves = building == 0 ? TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.TribeId == tribe) RecordOrder(args.Phase, args.ReturnValue);
            }) : null;
            using var attacks = building != 0 ? TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (args.TribeId == tribe && args.AICommand == TribeAICommand.AttackBuilding && args.TargetValue1 == building &&
                    unchecked((uint)args.TargetValue2) == buildingGlobal) RecordOrder(args.Phase, args.ReturnValue);
            }) : null;
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
            lock (WorldActions.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
            try
            {
                int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("native hover resolved the measured target", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < hoverTick + 240, "native hover did not resolve the target within 240 ticks");
                        return Volatile.Read(ref FrameworkPlugin.Ticks) >= hoverTick + 4 && hover();
                    }
                });
                perfWindow.Cut();
                lock (perfGate) perfStats.Clear();
                int sampled = perfWindow.FrameCount;
                click.HoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("hover frames sampled", () =>
                {
                    int frames = perfWindow.FrameCount - sampled;
                    if (frames < hoverFrames) return false;
                    if (hoverUntil == null || hoverUntil(click.HoverTick)) return true;
                    return frames >= maxHoverFrames || Volatile.Read(ref FrameworkPlugin.Ticks) >= click.HoverTick + maxHoverTicks;
                });
                click.HoverFramesSampled = perfWindow.FrameCount - sampled;
                click.HoverExtensionMet = hoverUntil == null || hoverUntil(click.HoverTick);
                click.Cursor = ReadCursorFeedback();
                click.HoverWindow = LogGroupPerfWindow(label, "hover");
                click.Hover = LogGroupPerfMethods(label, "hover");
                Volatile.Write(ref armed, 1);
                click.ClickStamp = Stopwatch.GetTimestamp();
                click.ClickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                var gesture = formationHold < 0 ? InputSteps.ClickTile(target.X, target.Y, !ConfigSettings.Settings_SH1RTSControls)
                    : EditorFormationClick(target, formationHold);
                foreach (Wait wait in gesture) yield return wait;
                yield return new Until("the measured order reached its native Post or 60 ticks passed", () =>
                    Volatile.Read(ref click.OuterPost) != 0 || Volatile.Read(ref FrameworkPlugin.Ticks) >= click.ClickTick + 60);
                yield return new Until("click settle window sampled", () =>
                    Volatile.Read(ref FrameworkPlugin.Ticks) >= click.ClickTick + settleTicks);
                click.ClickWindow = LogGroupPerfWindow(label, "click");
                click.Click = LogGroupPerfMethods(label, "click");
                AcceptLog.Info(
                    $"PATHFINDING_GROUP_PERF_CLICK case={label} target={target} cursor={click.Cursor} delivered={click.Delivered} result={click.Result} " +
                    $"clickToPreMs={PerfF((click.PreStamp == 0 ? -1 : PerfMs(click.PreStamp - click.ClickStamp)), "F3")} " +
                    $"preToPostMs={PerfF((click.PreStamp == 0 || click.PostStamp == 0 ? -1 : PerfMs(click.PostStamp - click.PreStamp)), "F3")} " +
                    $"clickToPostMs={PerfF((click.PostStamp == 0 ? -1 : PerfMs(click.PostStamp - click.ClickStamp)), "F3")} " +
                    $"admissionMs={PerfF(PerfSum(click.Click, "BeginManualGroupAdmission"), "F3")} slotsMs={PerfF(PerfSum(click.Click, "PrepareDefaultGroupDestinations"), "F3")} " +
                    $"regionCallbacksMs={PerfF(PerfSum(click.Click, "TryAllowUnitMoveRegion"), "F3")} clickTickMaxMs={PerfF(click.ClickWindow.TickMax, "F3")} " +
                    $"clickFrameMaxMs={PerfF(click.ClickWindow.FrameMax, "F3")} clickSimUpperMs={PerfF(PerfClickSimulationMs(click), "F3")} " +
                    $"outerPost={click.OuterPost != 0}");
            }
            finally
            {
                Volatile.Write(ref armed, 0);
                lock (WorldActions.Engine()) InputSteps.ClearMapHover();
            }
        }

        // Upper bound of the click's simulation cost: if this observer's Pre runs before Pathfinding's Pre
        // handlers, Pre->Post already contains admission and slots and they are counted twice.
        private static double PerfClickSimulationMs(PerfClick click) =>
            PerfSum(click.Click, "BeginManualGroupAdmission") + PerfSum(click.Click, "PrepareDefaultGroupDestinations") +
            (click.PreStamp != 0 && click.PostStamp != 0 ? PerfMs(click.PostStamp - click.PreStamp) : 0);

        private static List<string> PerfFlags(PerfClick click)
        {
            var flags = new List<string>();
            double simulation = PerfClickSimulationMs(click);
            // performance.md counts frames and tick gaps above 50/100 ms as lags; no command contract exists.
            if (simulation > 100) flags.Add("click-over-100ms");
            else if (simulation > 50) flags.Add("click-over-50ms");
            if (click.ClickWindow.FrameMax > 100 || click.HoverWindow.FrameMax > 100) flags.Add("frame-over-100ms");
            if (click.ClickWindow.TickMax > 100) flags.Add("tick-gap-over-100ms");
            return flags;
        }

        // A flat, clear land square of the given radius in one component, away from the other fixtures.
        // Sites inside the own Keep build range come first; beyond it the placement runs under the
        // test's build-range override and the moat verification decides.
        private static (int X, int Y) FindPerfSite(int component, int radius, Func<(int X, int Y), bool> accept, bool avoidLadderFixtures)
        {
            var tiles = GameTileManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            var keepPosition = players.GetPlayerKeepPosition(owner);
            var keep = (X: (int)keepPosition.X, Y: (int)keepPosition.Y);
            int map = tiles.GetCurrentMapSize();
            int range = buildings.KeepProximityOverride.GetValue();
            if (range <= 0) range = buildings.GetKeepProximityRange(map);
            var lord = PathfindingShiftOrders.Tile(players.GetLordUnitId(enemy));
            var hostileKeepPosition = players.GetPlayerKeepPosition(enemy);
            var hostileKeep = (X: (int)hostileKeepPosition.X, Y: (int)hostileKeepPosition.Y);
            bool liveLadderFixture = avoidLadderFixtures && regressionLadderId != 0 && IsRegressionActorAlive(regressionLadderId, regressionLadderGlobalId);
            foreach (bool inRange in new[] { true, false })
            for (int distance = 8; distance <= (inRange ? range - radius - 1 : map / 2); distance += 2)
            for (int dy = -distance; dy <= distance; dy += 2)
            for (int dx = -distance; dx <= distance; dx += 2)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != distance) continue;
                if (!inRange && distance + radius + 1 <= range) continue;
                var site = (X: keep.X + dx, Y: keep.Y + dy);
                if (PerfChebyshev(site, lord) <= radius + 17 || PerfChebyshev(site, hostileKeep) <= radius + 17) continue;
                if (liveLadderFixture && (PerfChebyshev(site, wallCenter) <= radius + 14 ||
                    ladderBarrier != null && PerfChebyshev(site, ladderBarrier.Start) <= radius + 10)) continue;
                if (perfRing != default && PerfChebyshev(site, perfRing) <= radius + perfRingRadius + 4) continue;
                if (!IsFreeGround(site.X, site.Y) || RegressionRegion(site) != component || !accept(site)) continue;
                int elevation = tiles.GetTileHeight(tiles.GetTileId(site.X, site.Y));
                bool clear = true;
                for (int y = site.Y - radius; y <= site.Y + radius && clear; y++)
                for (int x = site.X - radius; x <= site.X + radius && clear; x++)
                {
                    if (!IsFreeGround(x, y)) { clear = false; break; }
                    int id = tiles.GetTileId(x, y);
                    clear = tiles.GetTileHeight(id) == elevation && tiles.GetTilePropertyFlag(id) == TilePropertyFlag.IsLand;
                }
                if (!clear) continue;
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_SITE site={site} radius={radius} ownKeep={keep} keepDistance={distance} " +
                    $"buildRange={range} inBuildRange={inRange}");
                return site;
            }
            throw new StepFailure($"no clear level site of radius {radius} in component {component} around the own Keep {keep} (build range {range})");
        }

        // Every non-abstract method body with one of the names in the live Pathfinding assembly.
        private static List<MethodInfo> PerfResolveMethods(string[] names)
        {
            object runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            Runner.Require(runtime != null, "live Pathfinding command runtime missing");
            var targets = new List<MethodInfo>();
            foreach (Type type in AccessTools.GetTypesFromAssembly(runtime.GetType().Assembly))
            {
                if (type.ContainsGenericParameters) continue;
                foreach (MethodInfo method in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static |
                             BindingFlags.Public | BindingFlags.NonPublic))
                    if (Array.IndexOf(names, method.Name) >= 0 && !method.IsAbstract && !method.ContainsGenericParameters &&
                        method.GetMethodBody() != null)
                        targets.Add(method);
            }
            return targets;
        }

        // Member rule over the route graph (WEG-05): calls and time of ClassifyMemberRoute, its field searches
        // (Traversal.ClassifyManualRoute) and ladder choices (SlotlessLadderRuntime.TrySelectLadder).
        private static string PerfMemberRule(Dictionary<string, PerfStat> stats)
        {
            var rule = PerfAll(stats, "ClassifyMemberRoute");
            var fields = PerfFind(stats, "ClassifyManualRoute<ClassifyMemberRoute");
            return $"memberRuleCalls={rule.Calls} memberRuleMs={PerfF(PerfSum(stats, "ClassifyMemberRoute"), "F3")} " +
                $"memberRuleMaxMs={PerfF(PerfMaxAll(stats, "ClassifyMemberRoute"), "F3")} memberFieldCalls={fields.Calls} " +
                $"memberFieldMs={PerfF(PerfMs(fields.Samples.Sum()), "F3")} ladderChoices={PerfAll(stats, "TrySelectLadder").Calls}";
        }

        // ---- Case 2: climber slot proofs ---------------------------------------------------------------

        // args: assassins=<n> ordinary=<n> min=<Chebyshev distance from the crest> hover=<frames> settle=<ticks>
        private static IEnumerable<Wait> PerfClimberSlots(Step step)
        {
            var args = PerfArgs(step);
            int assassins = PerfInt(args, "assassins", 40), ordinary = PerfInt(args, "ordinary", 8), minimum = PerfInt(args, "min", 40);
            int hoverFrames = PerfInt(args, "hover", 90), settle = PerfInt(args, "settle", 120);
            string label = step.Id;
            Runner.Require(assassins >= 33, "the climber case needs more Assassins than the 32 slot proofs per command");
            GroupTarget target;
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine())
            {
                VerifyGroupLadders();
                target = ResolveGroupTarget("crest");
                int approach = RegressionRegion((west - 4, wallCenter.Y + 1));
                pool = GroupSquare(target.Tile, minimum + 30)
                    .Where(p => PerfChebyshev(p, target.Tile) >= minimum && IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) &&
                        RegressionRegion(p) == approach)
                    .OrderBy(p => PerfChebyshev(p, target.Tile)).ThenBy(p => p.Y).ThenBy(p => p.X).Take(assassins + ordinary).ToList();
            }
            Runner.Require(pool.Count == assassins + ordinary, $"only {pool.Count} free approach tiles at distance >= {minimum} from the crest");
            var ordinaryActors = PerfSpawn(pool.Take(ordinary), eChimps.CHIMP_TYPE_MACEMAN);
            var climbers = PerfSpawn(pool.Skip(ordinary), eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            var members = ordinaryActors.Concat(climbers).ToList();
            var click = new PerfClick();
            var problems = new List<string>();
            var flags = new List<string>();
            bool finished = false;
            var time = GameTimeManagerAPI.Instance;
            Action<int> onTick = _ => perfWindow?.Tick();
            try
            {
                foreach (Wait wait in SelectRegressionActors(members.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(members[0].Id);
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_CLIMBER_SETUP case={label} target={target.Tile} tribe={tribe} assassins={assassins} " +
                    $"ordinary={ordinary} distance={PerfChebyshev(pool[0], target.Tile)}..{PerfChebyshev(pool[pool.Count - 1], target.Tile)}");
                BeginGroupPerf();
                time.OnTick += onTick;
                foreach (Wait wait in PerfHoverAndClick(label, target.Tile, target.Hover, tribe, hoverFrames, settle, click)) yield return wait;
                var stats = click.Click;
                if (!click.Delivered) problems.Add($"the group Move was not delivered (post={click.PostStamp != 0} result={click.Result})");
                var slots = PerfFind(stats, "TryAcceptMemberSlot<PrepareDefaultGroupDestinations");
                var proofs = PerfFind(stats, "ProbeMoveMemberNative<TryAcceptMemberSlot");
                var climbRejects = PerfFind(stats, "RejectUnreachableCursorClimb<ProbeMoveMemberNative");
                // The first slot may be the clicked tile itself (no proof); every further climber pays one proof up to 32.
                if (proofs.Calls < 31) problems.Add($"only {proofs.Calls} climber slot proofs ran (expected 31-32)");
                if (proofs.Calls > 32) problems.Add($"{proofs.Calls} climber slot proofs exceed the bound of 32");
                flags.AddRange(PerfFlags(click));
                AcceptLog.Info(
                    $"PATHFINDING_GROUP_PERF_CLIMBERS case={label} slotCalls={slots.Calls} slotTrue={slots.True} " +
                    $"slotsMs={PerfF(PerfSum(stats, "PrepareDefaultGroupDestinations"), "F3")} proofs={proofs.Calls} proofsTrue={proofs.True} " +
                    $"proofMaxMs={PerfF(PerfMax(stats, "ProbeMoveMemberNative<TryAcceptMemberSlot"), "F3")} " +
                    $"proofTotalMs={PerfF(PerfMs(proofs.Samples.Sum()), "F3")} climbRejectCalls={climbRejects.Calls} " +
                    $"admissionProbes={PerfFind(stats, "ProbeMoveMemberNative<EvaluateMoveMembersByRule").Calls} " +
                    $"{PerfMemberRule(stats)}");
                finished = true;
            }
            finally
            {
                time.OnTick -= onTick;
                EndGroupPerf();
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"flags=[{string.Join(",", flags)}] problems=[{string.Join("; ", problems)}]");
                foreach (var actor in members) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in PerfRemove(members)) yield return wait;
            Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
        }

        // ---- Case 3: pure digger cursor with a far target ----------------------------------------------

        // Closed own moat ring (3x3 dug-moat brushes, 3 apart) around a square interior of half width
        // radius-2. args: radius=<r1,r2,...> (each a multiple of 3; the first that fits is used)
        private static IEnumerable<Wait> PerfDiggerRing(Step step)
        {
            var args = PerfArgs(step);
            int[] radii = (args.TryGetValue("radius", out string text) ? text : "9")
                .Split(',').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
            Runner.Require(radii.All(r => r >= 6 && r % 3 == 0), "ring radii must be multiples of 3 and at least 6");
            RequireCursorLayout();
            ReadEffectiveSettings(moats: true);
            (int X, int Y) site = default;
            int radius = 0;
            perfRing = default;
            perfRingRadius = 0;
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                owner = WorldActions.Local();
                enemy = Enumerable.Range(1, GamePlayerManagerAPI.MAX_PLAYERS)
                    .FirstOrDefault(id => id != owner && players.GetPlayerKeepId(id) > 0 && !players.IsPlayerAlliedTo(owner, id));
                Runner.Require(enemy > 0, "the match has no hostile Keep");
                var door = players.GetPlayerKeepDoorPosition(owner);
                var near = GroupSquare((door.X, door.Y), 4).FirstOrDefault(p => IsFreeGround(p.X, p.Y));
                Runner.Require(near != default, "no free ground at the own Keep door");
                int component = RegressionRegion(near);
                Exception last = null;
                foreach (int candidate in radii)
                {
                    try
                    {
                        site = FindPerfSite(component, candidate + 2, _ => true, true);
                        radius = candidate;
                        break;
                    }
                    catch (StepFailure failure) { last = failure; }
                }
                if (radius == 0) throw last ?? new StepFailure("no ring radius given");
                int brush = (int)eMappers.MAPPER_DUGMOAT;
                var placedSite = site;
                int placedRadius = radius;
                WithLadderBarrierBuildRange(() =>
                {
                    Runner.Require(EngineInterface.StartMapperItem(brush) == brush, "completed moat brush unavailable");
                    try
                    {
                        foreach (var cell in PerfRingBrushes(placedSite, placedRadius))
                            EngineInterface.PlaceMapperItem(brush, cell.X, cell.Y, 0, owner, true, false, 1);
                    }
                    finally { EngineInterface.StartMapperItem(0); }
                });
            }
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the digger moat ring is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 23);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                PerfVerifyRing(site, radius);
                int inside = RegressionRegion(site), outside = RegressionRegion((site.X + radius + 2, site.Y));
                Runner.Require(inside > 0 && outside > 0 && inside != outside,
                    $"the digger ring did not separate its interior: inside={inside} outside={outside}");
                perfRing = site;
                perfRingRadius = radius;
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_RING site={site} radius={radius} interior={PerfRingInterior().Count} " +
                    $"components={inside}/{outside} map={GameTileManagerAPI.Instance.GetCurrentMapSize()} owner={owner} enemy={enemy}");
            }
        }

        private static IEnumerable<(int X, int Y)> PerfRingBrushes((int X, int Y) site, int radius)
        {
            for (int d = -radius; d <= radius; d += 3)
            {
                yield return (site.X + d, site.Y - radius);
                yield return (site.X + d, site.Y + radius);
                if (Math.Abs(d) == radius) continue;
                yield return (site.X - radius, site.Y + d);
                yield return (site.X + radius, site.Y + d);
            }
        }

        private static unsafe void PerfVerifyRing((int X, int Y) site, int radius)
        {
            var tiles = GameTileManagerAPI.Instance;
            var missing = new List<string>();
            foreach (var cell in PerfRingBrushes(site, radius))
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cell.X + dx, y = cell.Y + dy;
                bool moat = (tiles.GetTilePropertyFlag(tiles.GetTileId(x, y)) & TilePropertyFlag.IsMoat) != 0;
                bool task = tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) && !work.IsNull;
                if (!moat || !task || work.Pointer->r_OwnerPlayerId != owner) missing.Add($"({x},{y})");
            }
            Runner.Require(missing.Count == 0, $"the digger ring lacks {missing.Count} completed own moat tiles: {string.Join(" ", missing.Take(12))}");
        }

        private static List<(int X, int Y)> PerfRingInterior()
        {
            int region = RegressionRegion(perfRing);
            return GroupSquare(perfRing, perfRingRadius - 2)
                .Where(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == region)
                .OrderBy(p => PerfChebyshev(p, perfRing)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
        }

        // args: count=<diggers, capped to the interior> frames=<max frames until positive> after=<frames>
        private static IEnumerable<Wait> PerfDiggerCursor(Step step)
        {
            var args = PerfArgs(step);
            int requested = PerfInt(args, "count", 200), maxFrames = PerfInt(args, "frames", 1200), after = PerfInt(args, "after", 60);
            string label = step.Id;
            List<(int X, int Y)> interior;
            (int X, int Y) target = default;
            lock (WorldActions.Engine())
            {
                Runner.Require(perfRing != default, "the digger moat ring is missing (PathfindingGroupPerf.DiggerRing)");
                PerfVerifyRing(perfRing, perfRingRadius);
                interior = PerfRingInterior();
                int outside = RegressionRegion((perfRing.X + perfRingRadius + 2, perfRing.Y));
                int map = GameTileManagerAPI.Instance.GetCurrentMapSize(), best = -1;
                // The farthest free ground of the ring's outer component: its reverse moat field spans the map.
                for (int y = 0; y < map; y += 4)
                for (int x = 0; x < map; x += 4)
                {
                    int distance = PerfChebyshev((x, y), perfRing);
                    if (distance <= best || !IsFreeGround(x, y) || IsGroupMoatTile(x, y) || RegressionRegion((x, y)) != outside) continue;
                    best = distance;
                    target = (x, y);
                }
                Runner.Require(best > 0, "no free ground in the ring's outer component");
            }
            int count = Math.Min(requested, interior.Count);
            Runner.Require(count >= 50, $"the ring interior holds only {interior.Count} free tiles");
            var flags = new List<string>();
            if (count < requested) flags.Add($"count-capped-{count}");
            var diggers = PerfSpawn(interior.Take(count), eChimps.CHIMP_TYPE_MACEMAN);
            var problems = new List<string>();
            bool finished = false;
            var time = GameTimeManagerAPI.Instance;
            Action<int> onTick = _ => perfWindow?.Tick();
            int pendingFrames = 0, pendingTicks = 0;
            double pendingMs = 0;
            (int File, int Image, int Command, int Detail) feedback = default;
            try
            {
                foreach (Wait wait in SelectRegressionActors(diggers.Select(actor => actor.Id).ToArray())) yield return wait;
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_DIGGER_SETUP case={label} diggers={count} ring={perfRing}/{perfRingRadius} target={target} " +
                    $"distance={PerfChebyshev(target, perfRing)} map={GameTileManagerAPI.Instance.GetCurrentMapSize()}");
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
                yield return new Delay(350);
                BeginGroupPerf();
                time.OnTick += onTick;
                lock (WorldActions.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
                int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("native cursor published the far target", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < hoverTick + 240, "native cursor did not reach the far target");
                        return CursorMatchesTile(target);
                    }
                });
                // Pending window: from the first published hover until the witness allows the Move.
                perfWindow.Cut();
                lock (perfGate) perfStats.Clear();
                int startFrames = perfWindow.FrameCount, startTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                long started = Stopwatch.GetTimestamp();
                bool positive = false;
                yield return new Until("digger cursor witness turned positive or the frame limit passed", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(CursorMatchesTile(target), "the far hover left its target during sampling");
                        feedback = ReadCursorFeedback();
                    }
                    positive = IsKeepMoveFeedback(feedback);
                    return positive || perfWindow.FrameCount - startFrames >= maxFrames;
                });
                pendingFrames = perfWindow.FrameCount - startFrames;
                pendingTicks = Volatile.Read(ref FrameworkPlugin.Ticks) - startTick;
                pendingMs = PerfMs(Stopwatch.GetTimestamp() - started);
                var pendingWindow = LogGroupPerfWindow(label, "pending");
                var pending = LogGroupPerfMethods(label, "pending");
                if (!positive) problems.Add($"cursor witness stayed {feedback} for {pendingFrames} frames");
                int steady = perfWindow.FrameCount;
                yield return new Until("positive cursor frames sampled", () => perfWindow.FrameCount >= steady + after);
                var positiveWindow = LogGroupPerfWindow(label, "positive");
                var settled = LogGroupPerfMethods(label, "positive");
                var witness = PerfAll(pending, "TryQualifyMoveWitness");
                int probes = PerfFind(pending, "ProbeMoveMemberNative<TryQualifyMoveWitness").Calls;
                // Route graph searches of the witness (WEG-05: ClassifyMemberRoute -> Traversal.ClassifyManualRoute).
                int fields = PerfFind(pending, "ClassifyManualRoute<ClassifyMemberRoute").Calls;
                if (pendingWindow.FrameMax > 100 || positiveWindow.FrameMax > 100) flags.Add("frame-over-100ms");
                else if (pendingWindow.FrameMax > 50 || positiveWindow.FrameMax > 50) flags.Add("frame-over-50ms");
                if (PerfMaxAll(pending, "TryQualifyMoveWitness") > 16.7) flags.Add("witness-over-one-60fps-frame");
                AcceptLog.Info(
                    $"PATHFINDING_GROUP_PERF_DIGGER case={label} diggers={count} positive={positive} feedback={feedback} " +
                    $"framesUntilPositive={pendingFrames} ticksUntilPositive={pendingTicks} msUntilPositive={PerfF(pendingMs, "F3")} " +
                    $"witnessCalls={witness.Calls} witnessTrue={witness.True} witnessMaxMs={PerfF(PerfMaxAll(pending, "TryQualifyMoveWitness"), "F3")} " +
                    $"probesPerWitness={PerfF((witness.Calls == 0 ? 0 : probes / (double)witness.Calls), "F2")} fieldCallsPerWitness={PerfF((witness.Calls == 0 ? 0 : fields / (double)witness.Calls), "F2")} " +
                    $"pendingFrameMaxMs={PerfF(pendingWindow.FrameMax, "F3")} positiveFrameMaxMs={PerfF(positiveWindow.FrameMax, "F3")} " +
                    $"positiveWitnessMaxMs={PerfF(PerfMaxAll(settled, "TryQualifyMoveWitness"), "F3")} " +
                    $"pendingFieldMs={PerfF(PerfSum(pending, "ClassifyManualRoute"), "F3")} pending{PerfMemberRule(pending)}");
                finished = true;
            }
            finally
            {
                time.OnTick -= onTick;
                lock (WorldActions.Engine()) InputSteps.ClearMapHover();
                EndGroupPerf();
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"flags=[{string.Join(",", flags)}] problems=[{string.Join("; ", problems)}]");
                foreach (var actor in diggers) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in PerfRemove(diggers)) yield return wait;
            Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
        }

        // ---- Case 4: route graph under ladder traffic --------------------------------------------------

        // args: climbers=<n, 40-64> group=<n> hover=<min frames> changes=<min load changes in the hover>
        //       maxframes=<hover frame limit> maxticks=<hover tick limit> settle=<ticks> wait=<ticks until the first release>
        // The climbers get a regular Move onto the crest (one click; the member rule binds each to a ladder and adds
        // its participation). A participation is released only when its climb ends (SlotlessLadderRuntime.Release),
        // so the measurement starts after the first release, and the measured group's hover lasts until it contains
        // at least `changes` ladder load changes (limit maxframes/maxticks, else a test failure with diagnosis).
        // Each load change changes the ladder edge cost (SlotlessLadderEdgeCost) and so the portal fingerprint of
        // every ladder-capable route field; those fields restart from their target (FastRouteField.Reset).
        // Afterwards all traffic is removed and the same group composition on the same tiles hovers equally long
        // and clicks as control. Logged: hover frame p95/max, click cost, member rule cost, field resets and load
        // changes per phase. Flags only (LEI-01 has no numeric budget; performance.md lag limits 50/100 ms).
        private static IEnumerable<Wait> PerfLadderTraffic(Step step)
        {
            var args = PerfArgs(step);
            int climberCount = PerfInt(args, "climbers", 48), groupCount = PerfInt(args, "group", 12);
            int hoverFrames = PerfInt(args, "hover", 180), minChanges = PerfInt(args, "changes", 3);
            int maxFrames = PerfInt(args, "maxframes", 1500), maxTicks = PerfInt(args, "maxticks", 3000);
            int settle = PerfInt(args, "settle", 120), maxWait = PerfInt(args, "wait", 3000);
            string label = step.Id;
            Runner.Require(climberCount >= 1 && climberCount <= 100 && groupCount >= 1 && minChanges >= 1 && maxFrames >= hoverFrames,
                "ladder traffic needs climbers, a group, changes>=1 and maxframes>=hover");
            GroupTarget crest, inside;
            List<(int X, int Y)> climberTiles, groupTiles;
            lock (WorldActions.Engine())
            {
                VerifyGroupLadders();
                crest = ResolveGroupTarget("crest");
                inside = ResolveGroupTarget("inside");
                int approach = RegressionRegion((west - 4, wallCenter.Y + 1));
                var pool = GroupSquare(crest.Tile, 40)
                    .Where(p => PerfChebyshev(p, crest.Tile) >= 4 && IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == approach)
                    .OrderBy(p => PerfChebyshev(p, crest.Tile)).ThenBy(p => p.Y).ThenBy(p => p.X).Take(climberCount + groupCount).ToList();
                Runner.Require(pool.Count == climberCount + groupCount, $"only {pool.Count} free approach tiles for {climberCount} climbers and {groupCount} group members");
                // Climbers nearest to the ladders, the measured group behind them.
                climberTiles = pool.Take(climberCount).ToList();
                groupTiles = pool.Skip(climberCount).ToList();
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_TRAFFIC_SETUP case={label} crest={crest.Tile} inside={inside.Tile} climbers={climberCount} " +
                    $"group={groupCount} ladders=[{string.Join("; ", SlotlessLadderState.Read())}]");
            }
            var problems = new List<string>();
            var flags = new List<string>();
            bool finished = false;
            var time = GameTimeManagerAPI.Instance;
            // Simulation tick: ladder load changes, releases (total participants fell) and climbs of the traffic.
            var loadChanges = new List<int>();
            var releases = new List<int>();
            var climbed = new HashSet<int>();
            List<(int Id, uint Global)> climbers = null, group = null;
            string lastLoad = null, loadNow = "";
            int lastTotal = -1;
            Action<int> onTick = _ =>
            {
                perfWindow?.Tick();
                try
                {
                    int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                    var ladders = SlotlessLadderState.Read();
                    string load = string.Join(",", ladders.Select(ladder => ladder.Id + ":" + ladder.Participants));
                    int total = ladders.Sum(ladder => ladder.Participants);
                    lock (loadChanges)
                    {
                        if (lastLoad != null && load != lastLoad) loadChanges.Add(now);
                        if (lastTotal >= 0 && total < lastTotal) releases.Add(now);
                        lastLoad = load;
                        lastTotal = total;
                        loadNow = load;
                    }
                    var current = climbers;
                    if (current == null) return;
                    foreach (var actor in current)
                        if (PerfIsClimbing(actor.Id, actor.Global))
                            lock (climbed) climbed.Add(actor.Id);
                }
                catch (Exception error) { AcceptLog.Warn("PATHFINDING_GROUP_PERF_TRAFFIC_OBSERVE_ERROR " + error.Message); }
            };
            int LoadChanges(int from, int to) { lock (loadChanges) return loadChanges.Count(tick => tick >= from && tick < to); }
            int Releases(int from, int to) { lock (loadChanges) return releases.Count(tick => tick >= from && tick < to); }
            string Load() { lock (loadChanges) return loadNow; }
            int Climbed() { lock (climbed) return climbed.Count; }
            var control = new PerfClick();
            var measured = new PerfClick();
            List<(int Id, uint Global)> All() =>
                (climbers ?? new List<(int Id, uint Global)>()).Concat(group ?? new List<(int Id, uint Global)>()).ToList();
            try
            {
                BeginGroupPerf();
                PerfPatchFieldResets();
                time.OnTick += onTick;

                // Traffic: the climbers' regular Move onto the crest.
                climbers = PerfSpawn(climberTiles, eChimps.CHIMP_TYPE_MACEMAN);
                foreach (Wait wait in SelectRegressionActors(climbers.Select(actor => actor.Id).ToArray())) yield return wait;
                var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
                foreach (Wait wait in RegressionClick(crest.Tile, crest.Hover, actual => cursor = actual)) yield return wait;
                int ordered = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the first climber finished its transit (ladder load fell) or the wait limit passed", () =>
                    Releases(ordered, int.MaxValue) > 0 || Volatile.Read(ref FrameworkPlugin.Ticks) >= ordered + maxWait);
                int bound;
                lock (WorldActions.Engine()) bound = climbers.Count(actor => SlotlessLadderState.TryGetApproach(actor.Id, actor.Global, out _));
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_TRAFFIC_STARTED case={label} cursor={cursor} ticks={Volatile.Read(ref FrameworkPlugin.Ticks) - ordered} " +
                    $"climbed={Climbed()}/{climbers.Count} boundOrClimbing={bound} loadChanges={LoadChanges(ordered, int.MaxValue)} " +
                    $"releases={Releases(ordered, int.MaxValue)} load=[{Load()}]");
                if (Releases(ordered, int.MaxValue) == 0)
                    problems.Add($"no climber finished its transit within {maxWait} ticks: climbed={Climbed()}/{climbers.Count} " +
                        $"bound={bound} load=[{Load()}] cursor={cursor}");
                else
                    foreach (Wait wait in PerfMeasureTraffic()) yield return wait;
                finished = true;
            }
            finally
            {
                time.OnTick -= onTick;
                EndGroupPerf();
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"flags=[{string.Join(",", flags)}] problems=[{string.Join("; ", problems)}]");
                foreach (var actor in All()) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in PerfRemove(All())) yield return wait;
            Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));

            // Measured hover/click during the traffic, then the equally long control without traffic.
            IEnumerable<Wait> PerfMeasureTraffic()
            {
                group = PerfSpawn(groupTiles, eChimps.CHIMP_TYPE_MACEMAN);
                foreach (Wait wait in SelectRegressionActors(group.Select(actor => actor.Id).ToArray())) yield return wait;
                int climbedBefore = Climbed();
                foreach (Wait wait in PerfHoverAndClick(label, inside.Tile, inside.Hover, RegressionTribe(group[0].Id),
                    hoverFrames, settle, measured, hoverTick => LoadChanges(hoverTick, int.MaxValue) >= minChanges, maxFrames, maxTicks)) yield return wait;
                int climbedAfter = Climbed();
                int hoverChanges = LoadChanges(measured.HoverTick, measured.ClickTick);
                int hoverReleases = Releases(measured.HoverTick, measured.ClickTick);
                int clickChanges = LoadChanges(measured.ClickTick, measured.ClickTick + settle);
                int hoverTicks = measured.ClickTick - measured.HoverTick;
                if (!measured.Delivered) problems.Add($"the measured Move was not delivered (result={measured.Result})");
                if (!measured.HoverExtensionMet)
                    problems.Add($"only {hoverChanges} of {minChanges} ladder load changes ({hoverReleases} releases) in the measured hover " +
                        $"after {measured.HoverFramesSampled} frames/{hoverTicks} ticks (limits {maxFrames}/{maxTicks}): climbed={climbedAfter}/{climbers.Count} load=[{Load()}]");

                // Control: no traffic, same group composition and tiles, same hover length.
                foreach (Wait wait in PerfRemove(All())) yield return wait;
                climbers = group = null;
                int quiet = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("released ladders settled before the control", () =>
                    Volatile.Read(ref FrameworkPlugin.Ticks) >= quiet + 10);
                string controlLoad = Load();
                group = PerfSpawn(groupTiles, eChimps.CHIMP_TYPE_MACEMAN);
                foreach (Wait wait in SelectRegressionActors(group.Select(actor => actor.Id).ToArray())) yield return wait;
                foreach (Wait wait in PerfHoverAndClick(label + "-control", inside.Tile, inside.Hover, RegressionTribe(group[0].Id),
                    Math.Max(hoverFrames, measured.HoverFramesSampled), settle, control)) yield return wait;
                if (!control.Delivered) problems.Add($"the control Move was not delivered (result={control.Result})");
                int controlHoverChanges = LoadChanges(control.HoverTick, control.ClickTick);

                int controlResets = PerfAll(control.Hover, "Reset").Calls, hoverResets = PerfAll(measured.Hover, "Reset").Calls;
                // The cursor pool holds three fields; beyond those per load change the hover rebuilt per frame.
                if (hoverResets > 3 * (hoverChanges + 1)) flags.Add("hover-field-resets-beyond-ladder-changes");
                if (measured.HoverWindow.FrameP95 > 1.5 * control.HoverWindow.FrameP95 && measured.HoverWindow.FrameP95 - control.HoverWindow.FrameP95 > 2)
                    flags.Add("traffic-hover-p95-above-control");
                if (measured.HoverWindow.FrameMax > 100) flags.Add("hover-frame-over-100ms");
                else if (measured.HoverWindow.FrameMax > 50) flags.Add("hover-frame-over-50ms");
                flags.AddRange(PerfFlags(measured));
                AcceptLog.Info(
                    $"PATHFINDING_GROUP_PERF_TRAFFIC case={label} climbedBefore={climbedBefore} climbedAfter={climbedAfter} " +
                    $"hoverFrames={measured.HoverFramesSampled} hoverTicks={hoverTicks} controlHoverFrames={control.HoverFramesSampled} " +
                    $"hoverP95Ms={PerfF(measured.HoverWindow.FrameP95, "F3")} controlHoverP95Ms={PerfF(control.HoverWindow.FrameP95, "F3")} " +
                    $"hoverMaxMs={PerfF(measured.HoverWindow.FrameMax, "F3")} controlHoverMaxMs={PerfF(control.HoverWindow.FrameMax, "F3")} " +
                    $"hoverLoadChanges={hoverChanges} hoverReleases={hoverReleases} controlHoverLoadChanges={controlHoverChanges} controlLoad=[{controlLoad}] " +
                    $"hoverFieldResets={hoverResets} controlHoverFieldResets={controlResets} " +
                    $"hoverResetMs={PerfF(PerfSum(measured.Hover, "Reset"), "F3")} hoverWitness={PerfAll(measured.Hover, "TryQualifyMoveWitness").Calls}/" +
                    $"{PerfF(PerfSum(measured.Hover, "TryQualifyMoveWitness"), "F3")}ms hover{PerfMemberRule(measured.Hover)} " +
                    $"clickSimUpperMs={PerfF(PerfClickSimulationMs(measured), "F3")} controlClickSimUpperMs={PerfF(PerfClickSimulationMs(control), "F3")} " +
                    $"clickLoadChanges={clickChanges} clickFieldResets={PerfAll(measured.Click, "Reset").Calls} " +
                    $"controlClickFieldResets={PerfAll(control.Click, "Reset").Calls} click{PerfMemberRule(measured.Click)} " +
                    $"controlClick{PerfMemberRule(control.Click)}");
            }
        }

        private static unsafe bool PerfIsClimbing(int id, uint global) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global &&
            SlotlessLadderState.TryGetClimb(unit, out _);

        // FastRouteField.Reset is the restart of a route field (new build or invalidation); timed with the same
        // wrappers and unpatched by EndGroupPerf.
        private static void PerfPatchFieldResets()
        {
            Type field = GameSteps.FindType("Pathfinding.Engine.FastRouteField") ?? throw new StepFailure("Pathfinding has no FastRouteField");
            MethodInfo reset = AccessTools.Method(field, "Reset", new[] { typeof(int) }) ?? throw new StepFailure("FastRouteField.Reset(int) is missing");
            var prefix = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPrefix));
            var postfix = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPostfix));
            lock (WorldActions.Engine())
                FrameworkPlugin.Harmony.Patch(reset, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
            perfPatches.Add((reset, prefix, postfix));
        }
    }
}
