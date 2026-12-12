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

namespace UiAcceptance
{
    // GRP-01 cost estimates (wip/group-rules, measured on the Release build without DevDiag):
    //  1. wet-ladder rebind in the native 196280 region callback (TryRebindWetLadder),
    //  2. Assassin climber slot proofs (TryAcceptMemberSlot -> ProbeMoveMemberNative, at most 32 per command),
    //  3. cursor witness of a pure digger group behind an own moat with a far target (sliced moat field).
    // Timing: step-scoped Harmony wrappers around the named Pathfinding methods (keyed by the nearest
    // wrapped caller), Unity frame intervals (static onBeforeRender) and simulation tick intervals.
    // No contract exists for these costs: limits only flag values. A step fails only when the measured
    // path was not exercised, the order was not delivered or the test world could not be built.
    internal static partial class PathfindingHoverSteps
    {
        private static readonly string[] PerfMethods =
        {
            "BeginManualGroupAdmission", "EvaluateMoveMembersByRule", "PrepareDefaultGroupDestinations", "TryAcceptMemberSlot",
            "ProbeMoveMemberNative", "RejectUnreachableCursorClimb", "TryAllowUnitMoveRegion", "TryRebindWetLadder",
            "TryPrepareShortManualMoatRoute", "ClassifyManualMoatRoute", "ClassifyMoveMemberMoat", "TryQualifyMoveWitness"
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

        private sealed class PerfInjection
        {
            internal int Tribe, Count, Slot, LadderUnit, Removed;
            internal uint RecordIdentity;
            internal bool Armed, Applied, Restored;
            internal string Reason = "not-reached", RestoredBy = "none";
            internal List<(int Id, uint Global)> Dummies = new List<(int Id, uint Global)>();
            internal readonly Dictionary<int, uint> AdmittedRecords = new Dictionary<int, uint>();
        }

        private static readonly object perfGate = new object();
        private static readonly Dictionary<string, PerfStat> perfStats = new Dictionary<string, PerfStat>(StringComparer.Ordinal);
        private static bool perfActive;
        private static List<(MethodBase Target, MethodInfo Prefix, MethodInfo Postfix)> perfPatches;
        [ThreadStatic] private static List<string> perfStack;
        private static PerfWindow perfWindow;
        private static PerfInjection perfInjection;
        private static MethodBase perfInjectionTarget;
        private static (int X, int Y) perfIsland;
        private static (int X, int Y) perfRing;
        private static int perfRingRadius;

        private static void RegisterGroupPerfSteps()
        {
            Runner.Register("PathfindingGroupPerf.FarMoatIsland", PerfFarMoatIsland);
            Runner.Register("PathfindingGroupPerf.Rebind", PerfRebind);
            Runner.Register("PathfindingGroupPerf.ClimberSlots", PerfClimberSlots);
            Runner.Register("PathfindingGroupPerf.DiggerRing", PerfDiggerRing);
            Runner.Register("PathfindingGroupPerf.DiggerCursor", PerfDiggerCursor);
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

        private static void BeginGroupPerf()
        {
            Runner.Require(perfPatches == null && perfWindow == null, "group perf instrumentation is already active");
            var prefix = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPrefix));
            var plain = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPostfix));
            var flag = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPostfixBool));
            var targets = PerfResolveMethods(PerfMethods);
            var missing = PerfMethods.Where(name => targets.All(method => method.Name != name)).ToList();
            Runner.Require(missing.Count == 0, $"Pathfinding build lacks the measured methods: {string.Join(", ", missing)}");
            lock (perfGate) { perfStats.Clear(); perfActive = true; }
            perfPatches = new List<(MethodBase, MethodInfo, MethodInfo)>();
            try
            {
                lock (HuntSteps.Engine())
                    foreach (MethodInfo method in targets)
                    {
                        MethodInfo postfix = method.ReturnType == typeof(bool) ? flag : plain;
                        UiAcceptancePlugin.Harmony.Patch(method, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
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
            lock (HuntSteps.Engine())
                foreach (var patch in patches)
                {
                    UiAcceptancePlugin.Harmony.Unpatch(patch.Target, patch.Prefix);
                    UiAcceptancePlugin.Harmony.Unpatch(patch.Target, patch.Postfix);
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

        private static (double FrameMax, double TickMax) LogGroupPerfWindow(string label, string phase)
        {
            var (frames, ticks) = perfWindow.Cut();
            AcceptLog.Info($"PATHFINDING_GROUP_PERF_FRAMES case={label} phase={phase} {PerfTimes(frames, "frame")} {PerfTimes(ticks, "tick")}");
            return (frames.Count == 0 ? 0 : PerfMs(frames.Max()), ticks.Count == 0 ? 0 : PerfMs(ticks.Max()));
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

        private static int PerfManhattan((int X, int Y) a, (int X, int Y) b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

        private static List<(int Id, uint Global)> PerfSpawn(IEnumerable<(int X, int Y)> tiles, eChimps type) =>
            tiles.Select(tile => SpawnRegressionActor(owner, tile, type)).ToList()
                .Select(id => (id, ReadRegressionActorIdentity(id))).ToList();

        private static IEnumerable<Wait> PerfRemove(List<(int Id, uint Global)> actors)
        {
            foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            yield return new Until("measured actors retired", () =>
            {
                lock (HuntSteps.Engine()) return actors.All(actor => RegressionIdentityRemoved(actor.Id, actor.Global));
            });
        }

        // Hover (cursor witness with the group selected), click, then a settle window. Frames and ticks of
        // the click window include the click tick; method costs are logged per phase.
        private sealed class PerfClick
        {
            internal (int File, int Image, int Command, int Detail) Cursor;
            internal long ClickStamp, PreStamp, OuterPost, OuterResult, LastPost, LastResult;
            internal int ClickTick, Depth;
            internal Dictionary<string, PerfStat> Hover, Click;
            internal (double FrameMax, double TickMax) HoverWindow, ClickWindow;
            // The outermost Post closes the clicked order; nested same-tribe orders post earlier. Without a
            // balanced outer Post (a skipped nested Pre emits none) the last observed Post stands in.
            internal long PostStamp => OuterPost != 0 ? OuterPost : LastPost;
            internal long Result => OuterPost != 0 ? OuterResult : LastResult;
            internal bool Delivered => PostStamp != 0 && Result > 0;
        }

        private static IEnumerable<Wait> PerfHoverAndClick(string label, (int X, int Y) target, Func<bool> hover, int tribe,
            int hoverFrames, int settleTicks, PerfClick click)
        {
            int armed = 0;
            using var orders = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.TribeId != tribe || Volatile.Read(ref armed) == 0) return;
                if (args.Phase == EventHookPhase.Pre)
                {
                    if (Interlocked.Increment(ref click.Depth) == 1)
                        Interlocked.CompareExchange(ref click.PreStamp, Stopwatch.GetTimestamp(), 0);
                    return;
                }
                long now = Stopwatch.GetTimestamp();
                Volatile.Write(ref click.LastResult, args.ReturnValue);
                Volatile.Write(ref click.LastPost, now);
                if (Interlocked.Decrement(ref click.Depth) <= 0 && Interlocked.CompareExchange(ref click.OuterPost, now, 0) == 0)
                {
                    Volatile.Write(ref click.OuterResult, args.ReturnValue);
                    // After the native dispatch of the clicked order: drop the injected registrations.
                    RestorePerfInjection("post");
                }
            });
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
            lock (HuntSteps.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
            try
            {
                int hoverTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("native hover resolved the measured target", () =>
                {
                    lock (HuntSteps.Engine())
                    {
                        Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < hoverTick + 240, "native hover did not resolve the target within 240 ticks");
                        return Volatile.Read(ref UiAcceptancePlugin.Ticks) >= hoverTick + 4 && hover();
                    }
                });
                perfWindow.Cut();
                lock (perfGate) perfStats.Clear();
                int sampled = perfWindow.FrameCount;
                yield return new Until("hover frames sampled", () => perfWindow.FrameCount >= sampled + hoverFrames);
                click.Cursor = ReadCursorFeedback();
                click.HoverWindow = LogGroupPerfWindow(label, "hover");
                click.Hover = LogGroupPerfMethods(label, "hover");
                Volatile.Write(ref armed, 1);
                if (perfInjection != null) perfInjection.Armed = perfInjection.Count > 0;
                click.ClickStamp = Stopwatch.GetTimestamp();
                click.ClickTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                foreach (Wait wait in InputSteps.ClickTile(target.X, target.Y, !ConfigSettings.Settings_SH1RTSControls)) yield return wait;
                yield return new Until("the measured order reached its native Post or 60 ticks passed", () =>
                    Volatile.Read(ref click.OuterPost) != 0 || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= click.ClickTick + 60);
                yield return new Until("click settle window sampled", () =>
                    Volatile.Read(ref UiAcceptancePlugin.Ticks) >= click.ClickTick + settleTicks);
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
                lock (HuntSteps.Engine()) InputSteps.ClearMapHover();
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

        // ---- Case 1: wet-ladder rebind -----------------------------------------------------------------

        // Own moat island far from both ladder feet: every wet member is more than 48 Manhattan tiles
        // (ShortMoatProbeEdges) away from any ladder entrance, so a rebind cannot use the short trace and
        // must expand the alternative entrance's reverse moat field. args: min=<manhattan, default 52>
        private static IEnumerable<Wait> PerfFarMoatIsland(Step step)
        {
            var args = PerfArgs(step);
            int minimum = PerfInt(args, "min", 52);
            Runner.Require(minimum > 48, "the far island must lie beyond the 48-edge short moat trace");
            (int X, int Y) site;
            List<(int X, int Y)> feet;
            perfIsland = default;
            lock (HuntSteps.Engine())
            {
                VerifyGroupLadders();
                Runner.Require(groupLadderId != 0, "the rebind case needs two own ladders (PathfindingGroupRules.SecondLadder)");
                int approach = RegressionRegion((west - 4, wallCenter.Y + 1));
                feet = new List<(int X, int Y)> { PerfLadderFoot(regressionLadderId, regressionLadderGlobalId, approach),
                    PerfLadderFoot(groupLadderId, groupLadderGlobal, approach) };
                // Interior tiles lie within 3 of the site, so site distance minimum + 6 keeps every member beyond minimum.
                site = FindPerfSite(approach, 6, center => feet.All(foot => PerfManhattan(center, foot) >= minimum + 6), true);
                var fixture = new LadderBarrierFixture { Kind = "moat" };
                WithLadderBarrierBuildRange(() => PlaceLadderBarrierMoat(fixture, site));
            }
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("the far own moat island is published", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 23);
            lock (HuntSteps.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                VerifyLadderBarrierMoat(site);
                int island = RegressionRegion(site), approach = RegressionRegion((west - 4, wallCenter.Y + 1));
                int outside = RegressionRegion((site.X + 6, site.Y)); // inside the clear 13x13 patch, outside the brushes
                Runner.Require(island > 0 && approach > 0 && island != approach && outside == approach,
                    $"far moat island did not separate from the ladder approach: island={island} approach={approach} outside={outside}");
                var interior = PerfIslandTiles(site);
                int nearest = interior.Min(tile => feet.Min(foot => PerfManhattan(tile, foot)));
                Runner.Require(nearest > 48, $"far island interior is only {nearest} Manhattan tiles from a ladder foot");
                perfIsland = site;
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_FAR_ISLAND site={site} interior={interior.Count} components={island}/{approach} " +
                    $"feet=[{string.Join(" ", feet)}] nearestManhattan={nearest} ownKeep={GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(owner)}");
            }
        }

        private static unsafe (int X, int Y) PerfLadderFoot(int unit, uint global, int approach)
        {
            Runner.Require(GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByUnitId(unit, out PathConnectionRecord* record) &&
                record != null && record->r_SubjectGlobalId == global && record->r_ConnectionClass == PathConnectionClass.LadderClimb,
                $"ladder {unit}/{global} has no live ladder record");
            var entry = ((int)record->r_EntryTilePositionX, (int)record->r_EntryTilePositionY);
            var exit = ((int)record->r_ExitTilePositionX, (int)record->r_ExitTilePositionY);
            if (RegressionRegion(entry) == approach) return entry;
            Runner.Require(RegressionRegion(exit) == approach, $"ladder {unit} has no end in the approach component {approach}");
            return exit;
        }

        private static unsafe string PerfDescribeLadder(int unit, uint global)
        {
            return GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByUnitId(unit, out PathConnectionRecord* record) && record != null
                ? $"{unit}/{global} record={record->r_RecordGlobalId} registered={record->r_RegisteredUnitCount} " +
                  $"ends=({record->r_EntryTilePositionX},{record->r_EntryTilePositionY})/({record->r_ExitTilePositionX},{record->r_ExitTilePositionY})"
                : $"{unit}/{global} record=missing";
        }

        private static List<(int X, int Y)> PerfIslandTiles((int X, int Y) site)
        {
            int region = RegressionRegion(site);
            return GroupSquare(site, 3).Where(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == region)
                .OrderBy(p => PerfChebyshev(p, site)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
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
                if (perfIsland != default && PerfChebyshev(site, perfIsland) <= radius + 10) continue;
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

        // args: wet=<n> dry=<n> inject=<k|auto> observe=<ticks> hover=<frames> settle=<ticks>
        // inject>0 adds k registrations of idle own Macemen to the ladder the admission chose for the most
        // wet members, after admission and before the native dispatch (the "extra live registrations after
        // admission" case). DF720 then ranks that ladder worse than admission did, so the members admitted to
        // it reach 196280 with a different live choice and take TryRebindWetLadder. Restored at the order's Post.
        private static IEnumerable<Wait> PerfRebind(Step step)
        {
            var args = PerfArgs(step);
            int wet = PerfInt(args, "wet", 1), dry = PerfInt(args, "dry", 4), observe = PerfInt(args, "observe", 0);
            int inject = args.TryGetValue("inject", out string injectText) && injectText != "auto"
                ? int.Parse(injectText, CultureInfo.InvariantCulture) : dry + 4;
            int hoverFrames = PerfInt(args, "hover", 90), settle = PerfInt(args, "settle", 120);
            string label = step.Id;
            Runner.Require(wet > 0 && dry >= 0 && inject >= 0 && inject <= 20, "rebind case needs wet>0, dry>=0 and 0<=inject<=20");
            GroupTarget target;
            List<(int X, int Y)> wetPool, dryPool;
            lock (HuntSteps.Engine())
            {
                VerifyGroupLadders();
                Runner.Require(groupLadderId != 0, "the rebind case needs two own ladders (PathfindingGroupRules.SecondLadder)");
                Runner.Require(perfIsland != default, "the far own moat island is missing (PathfindingGroupPerf.FarMoatIsland)");
                VerifyLadderBarrierMoat(perfIsland);
                target = ResolveGroupTarget("crest");
                wetPool = PerfIslandTiles(perfIsland);
                dryPool = GroupStartPool("dry");
            }
            Runner.Require(wetPool.Count >= wet, $"far island offers {wetPool.Count} tiles for {wet} wet members");
            Runner.Require(dryPool.Count >= dry + inject, $"dry pool offers {dryPool.Count} tiles for {dry} members and {inject} registrants");
            // Dry members first: with fresh IDs they precede the wet members in the native roster (logged below).
            var dryActors = PerfSpawn(dryPool.Take(dry), eChimps.CHIMP_TYPE_MACEMAN);
            var wetActors = PerfSpawn(wetPool.Take(wet), eChimps.CHIMP_TYPE_MACEMAN);
            var dummies = PerfSpawn(Enumerable.Range(0, inject).Select(i => dryPool[dryPool.Count - 1 - i]), eChimps.CHIMP_TYPE_MACEMAN);
            var members = dryActors.Concat(wetActors).ToList();
            var observed = wetActors.Select(actor => new GroupActor { Id = actor.Id, Global = actor.Global, Type = eChimps.CHIMP_TYPE_MACEMAN, Capable = true }).ToList();
            var click = new PerfClick();
            var problems = new List<string>();
            var flags = new List<string>();
            Dictionary<string, PerfStat> stats = null;
            bool finished = false, injectionPatched = false;
            var time = GameTimeManagerAPI.Instance;
            Action<int> onTick = _ =>
            {
                perfWindow?.Tick();
                // OnTick never interleaves with a dispatch, so a still injected record is restored here at the latest.
                RestorePerfInjection("tick");
                ObserveGroupActors(observed, target);
            };
            try
            {
                foreach (Wait wait in SelectRegressionActors(members.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(members[0].Id);
                perfInjection = new PerfInjection { Tribe = tribe, Count = inject, Dummies = dummies };
                lock (HuntSteps.Engine())
                    AcceptLog.Info($"PATHFINDING_GROUP_PERF_REBIND_SETUP case={label} target={target.Tile} tribe={tribe} " +
                        $"leader={GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe)} wet=[{string.Join(",", wetActors.Select(a => a.Id))}] " +
                        $"dry=[{string.Join(",", dryActors.Select(a => a.Id))}] inject={inject} island={perfIsland} " +
                        $"ladders=[{PerfDescribeLadder(regressionLadderId, regressionLadderGlobalId)}; {PerfDescribeLadder(groupLadderId, groupLadderGlobal)}]");
                BeginGroupPerf();
                if (inject > 0)
                {
                    perfInjectionTarget = PerfFindMethod("EvaluateMoveMembersByRule");
                    lock (HuntSteps.Engine())
                        UiAcceptancePlugin.Harmony.Patch(perfInjectionTarget, postfix: new HarmonyMethod(
                            AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfInjectAfterAdmission))) { priority = Priority.Last });
                    injectionPatched = true;
                }
                time.OnTick += onTick;
                foreach (Wait wait in PerfHoverAndClick(label, target.Tile, target.Hover, tribe, hoverFrames, settle, click)) yield return wait;
                stats = click.Click;
                if (!click.Delivered) problems.Add($"the group Move was not delivered (post={click.PostStamp != 0} result={click.Result})");
                var injection = perfInjection;
                var rebind = PerfAll(stats, "TryRebindWetLadder");
                var field = PerfFind(stats, "ClassifyManualMoatRoute<TryRebindWetLadder");
                var shortRoute = PerfFind(stats, "TryPrepareShortManualMoatRoute<TryRebindWetLadder");
                if (inject > 0)
                {
                    if (!injection.Applied) problems.Add($"extra registrations not applied: {injection.Reason}");
                    else if (!injection.Restored || injection.Removed != inject)
                        problems.Add($"extra registrations not fully restored: restored={injection.Restored} removed={injection.Removed}/{inject}");
                    if (rebind.Calls == 0) problems.Add("the forced divergence did not reach TryRebindWetLadder");
                    if (rebind.Calls > 0 && field.Calls == 0) flags.Add("rebind-without-field-expansion");
                }
                double rebindMax = PerfMaxAll(stats, "TryRebindWetLadder");
                if (rebindMax > 40) flags.Add("rebind-above-estimate-40ms");
                flags.AddRange(PerfFlags(click));
                if (observe > 0 && click.Delivered)
                {
                    foreach (Wait wait in PerfObserveClimbs(label, observed, click.ClickTick, observe)) yield return wait;
                }
                AcceptLog.Info(
                    $"PATHFINDING_GROUP_PERF_REBIND case={label} wet={wet} dry={dry} inject={inject} applied={injection.Applied} " +
                    $"injectReason={injection.Reason} injectedLadder={injection.LadderUnit}/slot{injection.Slot}/record{injection.RecordIdentity} " +
                    $"restoredBy={injection.RestoredBy} removed={injection.Removed} rebindCalls={rebind.Calls} rebindTrue={rebind.True} " +
                    $"rebindMaxMs={PerfF(rebindMax, "F3")} rebindTotalMs={PerfF(PerfSum(stats, "TryRebindWetLadder"), "F3")} shortRouteTrue={shortRoute.True}/{shortRoute.Calls} " +
                    $"fieldCalls={field.Calls} fieldMaxMs={PerfF(PerfMax(stats, "ClassifyManualMoatRoute<TryRebindWetLadder"), "F3")} " +
                    $"admitted=[{string.Join(" ", injection.AdmittedRecords.Select(pair => $"{pair.Key}:{pair.Value}"))}]");
                finished = true;
            }
            finally
            {
                time.OnTick -= onTick;
                lock (HuntSteps.Engine()) RestorePerfInjection("finally");
                if (injectionPatched) lock (HuntSteps.Engine()) UiAcceptancePlugin.Harmony.Unpatch(perfInjectionTarget,
                    AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfInjectAfterAdmission)));
                perfInjectionTarget = null;
                EndGroupPerf();
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"flags=[{string.Join(",", flags)}] problems=[{string.Join("; ", problems)}] members={DescribeGroupActors(observed)}");
                perfInjection = null;
                foreach (var actor in members.Concat(dummies)) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in PerfRemove(members.Concat(dummies).ToList())) yield return wait;
            Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
        }

        private static MethodBase PerfFindMethod(string name)
        {
            var methods = PerfResolveMethods(new[] { name });
            Runner.Require(methods.Count == 1, $"the Pathfinding build declares {methods.Count} methods named {name}");
            return methods[0];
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

        private static IEnumerable<Wait> PerfObserveClimbs(string label, List<GroupActor> observed, int clickTick, int ticks)
        {
            int lastLog = clickTick;
            yield return new Until("wet members climbed a ladder or the observation window closed", () =>
            {
                int now = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                if (now - lastLog >= 500)
                {
                    lastLog = now;
                    AcceptLog.Info($"PATHFINDING_GROUP_PERF_CLIMB_PROGRESS case={label} tick={now - clickTick} {DescribeGroupActors(observed)}");
                }
                return observed.All(actor => Volatile.Read(ref actor.Climbed) != 0) || now >= clickTick + ticks;
            });
            AcceptLog.Info($"PATHFINDING_GROUP_PERF_CLIMBS case={label} climbed={observed.Count(actor => actor.Climbed != 0)}/{observed.Count} " +
                $"members={DescribeGroupActors(observed)}");
        }

        // Postfix of the click admission (simulation thread, engine lock held by the native order).
        private static void PerfInjectAfterAdmission(object[] __args)
        {
            PerfInjection injection = perfInjection;
            if (injection == null || !injection.Armed || injection.Applied || __args == null || __args.Length == 0 || __args[0] == null) return;
            try
            {
                object batch = __args[0];
                if (!(AccessTools.Field(batch.GetType(), "Tribe")?.GetValue(batch) is int tribe) || tribe != injection.Tribe) return;
                injection.Armed = false;
                if (!(AccessTools.Field(batch.GetType(), "MoatRoutes")?.GetValue(batch) is IDictionary routes) || routes.Count == 0)
                {
                    injection.Reason = "no admitted moat route";
                    return;
                }
                var bySlot = new Dictionary<(int Slot, uint Identity), int>();
                foreach (DictionaryEntry entry in routes)
                {
                    object ladder = entry.Value == null ? null : AccessTools.Property(entry.Value.GetType(), "WetLadder")?.GetValue(entry.Value);
                    if (ladder == null) continue;
                    int slot = (int)AccessTools.Property(ladder.GetType(), "Slot").GetValue(ladder);
                    uint identity = (uint)AccessTools.Property(ladder.GetType(), "RecordIdentity").GetValue(ladder);
                    injection.AdmittedRecords[(int)entry.Key] = identity;
                    bySlot[(slot, identity)] = bySlot.TryGetValue((slot, identity), out int count) ? count + 1 : 1;
                }
                if (bySlot.Count == 0)
                {
                    injection.Reason = "no wet ladder plan admitted";
                    return;
                }
                var chosen = bySlot.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.Slot).First().Key;
                ApplyPerfInjection(injection, chosen.Slot, chosen.Identity);
            }
            catch (Exception error)
            {
                injection.Reason = "exception " + error.GetType().Name + ": " + error.Message;
            }
        }

        private static unsafe void ApplyPerfInjection(PerfInjection injection, int slot, uint identity)
        {
            var pathing = GamePathingManagerAPI.Instance;
            foreach (var ladder in new[] { (Id: regressionLadderId, Global: regressionLadderGlobalId), (Id: groupLadderId, Global: groupLadderGlobal) })
            {
                if (!pathing.TryGetPathConnectionRecordByUnitId(ladder.Id, out PathConnectionRecord* record) || record == null ||
                    record->r_RecordGlobalId != identity || record->r_SubjectGlobalId != ladder.Global) continue;
                int count = record->r_RegisteredUnitCount;
                // Keep room below the native capacity (50) for the measured members' own registrations.
                if (count < 0 || count + injection.Count > 30)
                {
                    injection.Reason = $"ladder {ladder.Id} already holds {count} registrations";
                    return;
                }
                for (int i = 0; i < injection.Count; i++)
                {
                    record->r_RegisteredUnitIds[count + i] = injection.Dummies[i].Id;
                    record->r_RegisteredUnitGlobalIds[count + i] = injection.Dummies[i].Global;
                }
                record->r_RegisteredUnitCount = count + injection.Count;
                injection.Slot = slot;
                injection.RecordIdentity = identity;
                injection.LadderUnit = ladder.Id;
                injection.Applied = true;
                injection.Reason = $"applied at count {count}";
                return;
            }
            injection.Reason = $"admitted record {slot}/{identity} is neither fixture ladder";
        }

        // Removes exactly the injected registrations and keeps the order of every native registration.
        private static unsafe void RestorePerfInjection(string by)
        {
            PerfInjection injection = perfInjection;
            if (injection == null || !injection.Applied || injection.Restored) return;
            lock (injection)
            {
                if (injection.Restored) return;
                injection.Restored = true;
                injection.RestoredBy = by;
                uint ladderGlobal = injection.LadderUnit == regressionLadderId ? regressionLadderGlobalId : groupLadderGlobal;
                if (!GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByUnitId(injection.LadderUnit, out PathConnectionRecord* record) ||
                    record == null || record->r_RecordGlobalId != injection.RecordIdentity || record->r_SubjectGlobalId != ladderGlobal)
                {
                    injection.RestoredBy = by + "/record-gone";
                    return;
                }
                var pending = new List<(int Id, uint Global)>(injection.Dummies.Take(injection.Count));
                int count = Math.Min(record->r_RegisteredUnitCount, 50), kept = 0;
                for (int i = 0; i < count; i++)
                {
                    int id = record->r_RegisteredUnitIds[i];
                    uint global = record->r_RegisteredUnitGlobalIds[i];
                    int match = pending.IndexOf((id, global));
                    if (match >= 0) { pending.RemoveAt(match); continue; }
                    record->r_RegisteredUnitIds[kept] = id;
                    record->r_RegisteredUnitGlobalIds[kept] = global;
                    kept++;
                }
                for (int i = kept; i < count; i++)
                {
                    record->r_RegisteredUnitIds[i] = 0;
                    record->r_RegisteredUnitGlobalIds[i] = 0;
                }
                record->r_RegisteredUnitCount = kept;
                injection.Removed = injection.Count - pending.Count;
            }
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
            lock (HuntSteps.Engine())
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
                    $"admissionProbes={PerfFind(stats, "ProbeMoveMemberNative<EvaluateMoveMembersByRule").Calls}");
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
            lock (HuntSteps.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                owner = HuntSteps.Local();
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
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("the digger moat ring is published", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 23);
            lock (HuntSteps.Engine())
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
            lock (HuntSteps.Engine())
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
                lock (HuntSteps.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
                int hoverTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("native cursor published the far target", () =>
                {
                    lock (HuntSteps.Engine())
                    {
                        Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < hoverTick + 240, "native cursor did not reach the far target");
                        return CursorMatchesTile(target);
                    }
                });
                // Pending window: from the first published hover until the witness allows the Move.
                perfWindow.Cut();
                lock (perfGate) perfStats.Clear();
                int startFrames = perfWindow.FrameCount, startTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                long started = Stopwatch.GetTimestamp();
                bool positive = false;
                yield return new Until("digger cursor witness turned positive or the frame limit passed", () =>
                {
                    lock (HuntSteps.Engine())
                    {
                        Runner.Require(CursorMatchesTile(target), "the far hover left its target during sampling");
                        feedback = ReadCursorFeedback();
                    }
                    positive = IsKeepMoveFeedback(feedback);
                    return positive || perfWindow.FrameCount - startFrames >= maxFrames;
                });
                pendingFrames = perfWindow.FrameCount - startFrames;
                pendingTicks = Volatile.Read(ref UiAcceptancePlugin.Ticks) - startTick;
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
                int fields = PerfFind(pending, "ClassifyManualMoatRoute<ClassifyMoveMemberMoat").Calls;
                if (pendingWindow.FrameMax > 100 || positiveWindow.FrameMax > 100) flags.Add("frame-over-100ms");
                else if (pendingWindow.FrameMax > 50 || positiveWindow.FrameMax > 50) flags.Add("frame-over-50ms");
                if (PerfMaxAll(pending, "TryQualifyMoveWitness") > 16.7) flags.Add("witness-over-one-60fps-frame");
                AcceptLog.Info(
                    $"PATHFINDING_GROUP_PERF_DIGGER case={label} diggers={count} positive={positive} feedback={feedback} " +
                    $"framesUntilPositive={pendingFrames} ticksUntilPositive={pendingTicks} msUntilPositive={PerfF(pendingMs, "F3")} " +
                    $"witnessCalls={witness.Calls} witnessTrue={witness.True} witnessMaxMs={PerfF(PerfMaxAll(pending, "TryQualifyMoveWitness"), "F3")} " +
                    $"probesPerWitness={PerfF((witness.Calls == 0 ? 0 : probes / (double)witness.Calls), "F2")} fieldCallsPerWitness={PerfF((witness.Calls == 0 ? 0 : fields / (double)witness.Calls), "F2")} " +
                    $"pendingFrameMaxMs={PerfF(pendingWindow.FrameMax, "F3")} positiveFrameMaxMs={PerfF(positiveWindow.FrameMax, "F3")} " +
                    $"positiveWitnessMaxMs={PerfF(PerfMaxAll(settled, "TryQualifyMoveWitness"), "F3")}");
                finished = true;
            }
            finally
            {
                time.OnTick -= onTick;
                lock (HuntSteps.Engine()) InputSteps.ClearMapHover();
                EndGroupPerf();
                AcceptLog.Info($"PATHFINDING_GROUP_PERF_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"flags=[{string.Join(",", flags)}] problems=[{string.Join("; ", problems)}]");
                foreach (var actor in diggers) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in PerfRemove(diggers)) yield return wait;
            Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
        }
    }
}
