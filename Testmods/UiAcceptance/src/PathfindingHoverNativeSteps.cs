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
            internal int ManualProbesWithAssassinBuilder;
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
                    $" assassinLimit400000={Assassin400K} manualProbesWithAssassinBuilder={ManualProbesWithAssassinBuilder}" +
                    $" adapter8D724={AdapterSites[0]} adapter8E2B8={AdapterSites[1]}" +
                    $" adapter8F325={AdapterSites[2]} adapterOther={AdapterSites[3]}");
                long[] end = GateHoverCounters();
                AcceptLog.Info($"PATHFINDING_NATIVE_HOVER_GATE cohort={cohort} " +
                    string.Join(" ", GateCoverageFields.Select((key, index) => $"{key}={end[index] - gateBefore[index]}")));
            }

            internal void CheckSearchCoverage(string cohort, int exactProbes, long[] gateBefore)
            {
                if (cohort == "assassins")
                {
                    int cursorDecisions = AdapterSites[2];
                    // D9C40 can run inside the manual path probe. Count each builder
                    // call and each manual probe that did not already run that builder.
                    int fullSearches = calls[(int)HoverPath.AssassinBuilderD9C40] +
                        exactProbes - ManualProbesWithAssassinBuilder;
                    Runner.Require(cursorDecisions > 0 && fullSearches <= cursorDecisions,
                        $"pure Assassin Keep hover used {fullSearches} full searches for {cursorDecisions} cursor decisions");
                }
                if (cohort == "portal")
                {
                    int refresh = Array.IndexOf(GateCoverageFields, "CursorNativeRefreshes");
                    Runner.Require(calls[(int)HoverPath.GateValidatePreview] > 0 && GateHoverCounters()[refresh] > gateBefore[refresh],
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
            UiAcceptancePlugin.Harmony.Patch(AccessTools.Method(runtime.GetType(), "ObserveCursorTilePairFallbackSelection"),
                postfix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(ObserveWallSelection)));
            UiAcceptancePlugin.Harmony.Patch(ResolveManualPathProbe(runtime.GetType()),
                postfix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(ObserveWallNativePath)));
            UiAcceptancePlugin.Harmony.Patch(AccessTools.Method(runtime.GetType().Assembly.GetType("Pathfinding.AssassinPathfindingRuntime"),
                "RejectUnreachableCursorClimb"), postfix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(ObserveWallField)));
            string qualifier = AccessTools.Method(runtime.GetType(), "TryQualifyCapturedGroupCursorRoute") != null
                ? "TryQualifyCapturedGroupCursorRoute" : "TryQualifySelectedGroupCursorRoute";
            ObserveHoverBoundary(runtime.GetType(), qualifier, HoverPath.GroupQualification);
            UiAcceptancePlugin.Harmony.Patch(AccessTools.Method(runtime.GetType(), qualifier),
                prefix: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(ObserveGroupCandidate)));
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

        private sealed class WallCursorTrace
        {
            internal int Calls, Permission, Representative, NativePathCalls, NativePathUnit, FieldCalls, FieldRejected;
            internal long Original, Effective;
            internal bool NativePathReached;
            internal string Candidate, TargetState;
        }

        private static volatile WallCursorTrace wallCursorTrace;

        private static void ObserveGroupCandidate(object __0)
        {
            var trace = wallCursorTrace;
            if (trace == null || __0 == null) return;
            var t = __0.GetType();
            trace.Candidate = string.Join("/", new[] { "TargetX", "TargetY", "FallbackKind", "FriendlyGroundMove", "FriendlyUnitId" }
                .Select(name => t.GetProperty(name)?.GetValue(__0)));
        }

        private static unsafe void ObserveWallSelection(object __instance, long __1, int __2, int __3, int __4, long __result)
        {
            var trace = wallCursorTrace;
            if (trace == null || __2 != 0x8F325) return;
            trace.Calls++;
            trace.Original = __1;
            trace.Permission = __3;
            trace.Representative = __4;
            trace.Effective = __result;
            var runtimeType = __instance.GetType();
            int x = *(int*)Pointer.Unbox(AccessTools.Field(runtimeType, "cursorTargetX").GetValue(__instance));
            int y = *(int*)Pointer.Unbox(AccessTools.Field(runtimeType, "cursorTargetY").GetValue(__instance));
            var cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
            var tiles = GameTileManagerAPI.Instance;
            int occupant = tiles.IsTileInsideMapBounds(x, y) ? tiles.GetTileUnitId(tiles.GetTileId(x, y)) : -1;
            trace.TargetState = $"{x},{y} tileUnit={occupant} rawUnit={cursor->r_HoverOverUnitId} rawWall={cursor->r_HoveringOverWall}";
            if (occupant > 0 && UnitAccess.TryGetById(occupant, out GameUnit* unit, out _) && unit != null)
                trace.TargetState += $" record={unit->r_GlobalId}/{unit->r_AliveState}/{unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}";
        }

        private static void ObserveWallNativePath(int __0, bool __result)
        {
            var trace = wallCursorTrace;
            if (trace == null) return;
            trace.NativePathCalls++;
            trace.NativePathUnit = __0;
            trace.NativePathReached = __result;
        }

        private static void ObserveWallField(bool __result)
        {
            var trace = wallCursorTrace;
            if (trace == null) return;
            trace.FieldCalls++;
            if (__result) trace.FieldRejected++;
        }

        private static unsafe void DispatchWallFormation(int unitId, int count, (int X, int Y) destination)
        {
            lock (HuntSteps.Engine())
            {
                Runner.Require(UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) &&
                    unit != null && UnitAccess.IsReallyAlive(unit), "formation actor missing");
                int tribe = unit->r_TribeId;
                var commands = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
                object formations = AccessTools.Field(commands.GetType(), "formationRuntime").GetValue(commands);
                var type = formations.GetType();
                Runner.Require((bool)AccessTools.Property(type, "Enabled").GetValue(formations), "formation runtime disabled");
                var units = (Array)AccessTools.Method(type, "CaptureOrderedGroupUnits").Invoke(formations, new object[] { tribe });
                Runner.Require(units.Length == count, "native formation tribe differs from selected group");
                var hashMethod = type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                    .Single(m => m.Name == "ComputeSelectionHash" && m.GetParameters()[0].ParameterType.IsInstanceOfType(units));
                object packet = Activator.CreateInstance(type.Assembly.GetType("Pathfinding.UnitCommands.FormationOrderPacket"), true);
                void Set(string name, object value) => packet.GetType().GetField(name).SetValue(packet, value);
                Set("ProtocolVersion", AccessTools.Field(type, "ProtocolVersion").GetRawConstantValue());
                Set("OperationId", 1);
                Set("TribeId", tribe);
                Set("TargetX", destination.X);
                Set("TargetY", destination.Y);
                Set("IsNewOrder", 1);
                Set("MoveType", (int)TribeMoveType.DefaultInSync);
                Set("Density", (byte)1);
                Set("UnitCount", checked((ushort)count));
                Set("SelectionHash", hashMethod.Invoke(null, new object[] { units }));
                bool consumed = (bool)AccessTools.Method(type, "ApplyPacket").Invoke(formations, new[] { packet, "singleplayer" });
                Runner.Require(consumed, "formation packet was not consumed");
                AcceptLog.Info($"PATHFINDING_WALL_FORMATION tribe={tribe} selected={count} target={destination}");
            }
        }

        private static void BeforeAssassinPath(int __5, out HoverPathSample __state)
        {
            BeforeHoverPath(out __state);
            if (__state.Window != null && __5 == 400000) __state.Window.Assassin400K++;
            if (__state.Window != null && measuredNativeProbeDepth > 0) measuredNativeProbeBuiltAssassinField = true;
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
