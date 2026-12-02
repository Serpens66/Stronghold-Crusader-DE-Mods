using APIShared;
using APIShared.Pathfinding;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private static bool traceNativeHover;
        private static int portalSoldier;
        private static (int X, int Y) portalGround;
        private static object gateHoverRuntime;
        private static MethodInfo gateCoverageGetter;
        private static PropertyInfo[] gateCoverageCounters;
        private static readonly string[] GateCoverageFields =
        {
            "CursorPclWrapperCalls", "CursorValidationRequests", "CursorNativeRefreshes",
            "CursorExactCacheHits", "CursorReferenceNoRoutes", "CursorProvenPolicyBlocks",
            "CursorReachable", "CursorResultForcedZero", "DirectCursorQueries",
            "CursorValidationTicks"
        };

        private enum HoverPath
        {
            SelectionAdapter, GroupQualification, TilePairE2CA0, AssassinBuilderD9C40,
            AssassinVanillaD9C40, GatePclPreview, GateValidatePreview, GateDirectDB650, Count
        }

        private sealed class NativeHoverCounts
        {
            private readonly int[] calls = new int[(int)HoverPath.Count];
            private readonly long[] ticks = new long[(int)HoverPath.Count];
            private readonly long[][] samples = Enumerable.Range(0, (int)HoverPath.Count).Select(_ => new long[4096]).ToArray();
            internal int Assassin400K;
            internal readonly int[] AdapterSites = new int[4];

            internal void Record(HoverPath path, long elapsed)
            {
                int index = (int)path;
                int sample = calls[index]++;
                ticks[index] += elapsed;
                if (sample < samples[index].Length) samples[index][sample] = elapsed;
            }

            internal void Log(string cohort, long[] gateBefore)
            {
                for (int i = 0; i < (int)HoverPath.Count; i++)
                {
                    if (calls[i] == 0) continue;
                    double summed = ticks[i] * 1000.0 / Stopwatch.Frequency;
                    AcceptLog.Info(FormattableString.Invariant(
                        $"PATHFINDING_NATIVE_HOVER cohort={cohort} path={(HoverPath)i} calls={calls[i]} sumMs={summed:F3} {HoverMeasurement.ReportTimes(samples[i], calls[i], "path")}"));
                }
                AcceptLog.Info($"PATHFINDING_NATIVE_HOVER_COUNTS cohort={cohort} " +
                    string.Join(" ", Enumerable.Range(0, (int)HoverPath.Count).Select(i => $"{(HoverPath)i}={calls[i]}")) +
                    $" assassinLimit400000={Assassin400K} adapter8D724={AdapterSites[0]} adapter8E2B8={AdapterSites[1]}" +
                    $" adapter8F325={AdapterSites[2]} adapterOther={AdapterSites[3]}");
                long[] end = GateHoverCounters();
                AcceptLog.Info($"PATHFINDING_NATIVE_HOVER_GATE cohort={cohort} " +
                    string.Join(" ", GateCoverageFields.Select((key, index) => $"{key}={end[index] - gateBefore[index]}")));
                if (cohort == "assassins")
                    Runner.Require(calls[(int)HoverPath.AssassinBuilderD9C40] > 0 &&
                        calls[(int)HoverPath.AssassinVanillaD9C40] > 0,
                        "the pure Assassin Keep hover did not exercise the native builder");
                if (cohort == "portal")
                {
                    int refresh = Array.IndexOf(GateCoverageFields, "CursorNativeRefreshes");
                    Runner.Require(calls[(int)HoverPath.GateValidatePreview] > 0 && end[refresh] > gateBefore[refresh],
                        "the portal ground hover did not exercise a native gate search");
                }
            }
        }

        private readonly struct HoverPathSample
        {
            internal HoverPathSample(NativeHoverCounts window, long started) { Window = window; Started = started; }
            internal NativeHoverCounts Window { get; }
            internal long Started { get; }
        }

        private static readonly Dictionary<MethodBase, HoverPath> NativeHoverMethods = new Dictionary<MethodBase, HoverPath>();

        private static void RegisterNativeHoverSteps()
        {
            Runner.Register("PathfindingHover.TraceNative", TraceNativeHover);
            Runner.Register("PathfindingHover.PortalFixture", PortalFixture);
        }

        private static IEnumerable<Wait> TraceNativeHover(Step step)
        {
            RequireCursorLayout();
            EnsureInstrumentation();
            var runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            Runner.Require(runtime != null, "live cursor runtime missing");
            var gate = GameSteps.ResolveStatic("Pathfinding.GateRouting.GateRoutingFeature::runtime");
            gateHoverRuntime = gate == null ? null : AccessTools.Field(gate.GetType(), "samePclRouteRuntime")?.GetValue(gate);
            Runner.Require(gateHoverRuntime != null, "live GateRouting runtime unavailable");
            var gateType = gateHoverRuntime.GetType();
            gateCoverageGetter = AccessTools.Method(gateType, "GetCoverageSnapshot");
            Runner.Require(gateCoverageGetter != null, "GateRouting coverage read unavailable");
            gateCoverageCounters = GateCoverageFields.Select(name => AccessTools.Property(gateCoverageGetter.ReturnType, name)).ToArray();
            Runner.Require(gateCoverageCounters.All(info => info != null), "GateRouting coverage shape changed");

            ObserveHoverBoundary(runtime.GetType(), "ObserveCursorTilePairFallbackSelection", HoverPath.SelectionAdapter, nameof(BeforeAdapterPath));
            ObserveHoverBoundary(runtime.GetType(), "TryQualifySelectedGroupCursorRoute", HoverPath.GroupQualification);
            ObserveHoverBoundary(runtime.GetType(), "AllowAttackCursorTilePairThroughCompletedMoat", HoverPath.TilePairE2CA0);
            ObserveHoverBoundary(typeof(AssassinPathAPI), "Build", HoverPath.AssassinBuilderD9C40, nameof(BeforeAssassinPath));
            ObserveHoverBoundary(typeof(AssassinPathAPI), "RunVanillaBuilder", HoverPath.AssassinVanillaD9C40);
            ObserveHoverBoundary(gateType, "FilterCursorPclDecision", HoverPath.GatePclPreview);
            ObserveHoverBoundary(gateType, "TryValidateCursorPreview", HoverPath.GateValidatePreview);
            ObserveHoverBoundary(gateType, "FilterDirectCursorSearch", HoverPath.GateDirectDB650);
            traceNativeHover = true;
            AcceptLog.Info("PATHFINDING_NATIVE_HOVER_HOOKS managed=" + NativeHoverMethods.Count + " nativeWrites=0");
            yield break;
        }

        private static void ObserveHoverBoundary(Type type, string name, HoverPath path, string before = nameof(BeforeHoverPath))
        {
            var method = AccessTools.Method(type, name);
            Runner.Require(method != null, $"native hover instrumentation method {type.Name}.{name} unavailable");
            NativeHoverMethods.Add(method, path);
            UiAcceptancePlugin.Harmony.Patch(method,
                prefix: new HarmonyMethod(typeof(PathfindingHoverSteps), before),
                finalizer: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(AfterHoverPath)));
        }

        private static void BeforeHoverPath(out HoverPathSample __state)
        {
            var window = measuringRun?.Native;
            __state = window == null ? default : new HoverPathSample(window, Stopwatch.GetTimestamp());
        }

        private static void BeforeAdapterPath(int __2, out HoverPathSample __state)
        {
            BeforeHoverPath(out __state);
            if (__state.Window == null) return;
            int index = __2 == 0x8D724 ? 0 : __2 == 0x8E2B8 ? 1 : __2 == 0x8F325 ? 2 : 3;
            __state.Window.AdapterSites[index]++;
        }

        private static void BeforeAssassinPath(int __5, out HoverPathSample __state)
        {
            BeforeHoverPath(out __state);
            if (__state.Window != null && __5 == 400000) __state.Window.Assassin400K++;
        }

        private static void AfterHoverPath(MethodBase __originalMethod, HoverPathSample __state)
        {
            if (__state.Window != null && NativeHoverMethods.TryGetValue(__originalMethod, out HoverPath path))
                __state.Window.Record(path, Stopwatch.GetTimestamp() - __state.Started);
        }

        private static long[] GateHoverCounters()
        {
            lock (HuntSteps.Engine())
            {
                object state = gateCoverageGetter.Invoke(gateHoverRuntime, null);
                return gateCoverageCounters.Select(info => (long)info.GetValue(state)).ToArray();
            }
        }

        private static IEnumerable<Wait> PortalFixture(Step step)
        {
            lock (HuntSteps.Engine()) PreparePortalFixture();
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("gate routing consumed fixture gate", () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 25);
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(portalGround.X, portalGround.Y));
            yield return new Delay(350);
        }

        private static unsafe void PreparePortalFixture()
        {
            var tiles = GameTileManagerAPI.Instance;
            var prior = GateIds();
            Runner.Require(HuntSteps.Place(enemy, keepTile.X, keepTile.Y, eMappers.MAPPER_GATE_STONE1A,
                eStructs.STRUCT_GATE_INNER, 26, out _, out _), "cannot place hostile portal on verified ground");
            int gateId = GateIds().Except(prior).Single();
            Runner.Require(BuildingAccess.TryGetById(gateId, out GameBuilding* gate, out _),
                "hostile portal missing building identity");
            int x = gate->r_TilePositionXBegin;
            int y = gate->r_TilePositionYBegin;
            int size = (int)gate->r_OccupyTileGridSize;
            Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
            var regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            for (int offset = 0; offset < size; offset++)
            {
                if (TryPortalSites(tiles, regions, gateId, (x + offset, y - 2), (x + offset, y + size + 1))) return;
                if (TryPortalSites(tiles, regions, gateId, (x - 2, y + offset), (x + size + 1, y + offset))) return;
            }
            throw new StepFailure("portal has no verified same-component ground pair");
        }

        private static unsafe HashSet<int> GateIds()
        {
            var ids = new HashSet<int>();
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
            for (int i = 0; i < buildings.Length; i++)
            {
                if (BuildingAccess.TryGetById(i + 1, out GameBuilding* building, out _) &&
                    building->r_PlayerIdOwner == enemy && building->r_BuildingType == eStructs.STRUCT_GATE_INNER)
                    ids.Add(i + 1);
            }
            return ids;
        }

        private static bool TryPortalSites(GameTileManagerAPI tiles, Span<ushort> regions, int gateId,
            (int X, int Y) from, (int X, int Y) to)
        {
            if (!IsFreeGround(from.X, from.Y) || !IsFreeGround(to.X, to.Y)) return false;
            ushort component = regions[tiles.GetTileId(from.X, from.Y)];
            if (component == 0 || component != regions[tiles.GetTileId(to.X, to.Y)]) return false;
            portalGround = to;
            portalSoldier = Spawn(from.X, from.Y, eChimps.CHIMP_TYPE_SPEARMAN);
            AcceptLog.Info($"PATHFINDING_NATIVE_HOVER_PORTAL gate={gateId} owner={enemy} soldier={portalSoldier} from={from} to={to} component={component}");
            return true;
        }
    }
}
