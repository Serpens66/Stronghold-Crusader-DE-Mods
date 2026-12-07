using Pathfinding.UnitCommands;
using static Pathfinding.UnitCommands.UnitCommandPathRuntime;
using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.Interop;

namespace Pathfinding.Engine
{
    internal sealed unsafe partial class FriendlyMoatTraversalProvider
    {
        private long fastVanillaBypasses, fastAnchorSkips;
        private IFastRouteField fastCandidateField;
        private MoatSearchEdge fastCandidateEdge;
        private bool fastCandidateBusy;
        private long fastMaximumSynchronousTicks, fastMaximumQueueWaitTicks;
        // Move capture support metric: 0 calls, 1 captured, 2 state, 3 queued flags, 4 target, 5 tribe,
        // 6 AI/invalid owner, 7 no members, 8 patrol, 9 no digger, 10 ground reachable,
        // 11 anchor mode (served at 11B520 instead), 12 exception.
        private readonly long[] fastCaptureCounts = new long[13];

        private static long StartFastMeasurement() => System.Diagnostics.Stopwatch.GetTimestamp();
        private void FinishFastMeasurement(long started)
        { fastMaximumSynchronousTicks = Math.Max(fastMaximumSynchronousTicks, System.Diagnostics.Stopwatch.GetTimestamp() - started); }

        // The exact candidate field of the interface is not used: candidates come from Fast's field.
        internal override int[] ResolveMovementCandidates(MoatCandidateField exact, IList<int> starts,
            IList<int> targets, MoatSearchEdge edge, MoatSearchEdge terminal, out int expanded)
        {
            if (fastCandidateBusy) throw new InvalidOperationException("Nested Fast candidate field lease.");
            fastCandidateBusy = true;
            try
            {
                fastCandidateEdge = edge;
                if (fastCandidateField == null)
                    fastCandidateField = new FastRouteField(MapWidth, MapWidth,
                        (int a, int b, int d, out bool wet, out bool structure) =>
                            fastCandidateEdge(b, a, (d + 4) & 7, out wet, out structure));
                fastCandidateField.ResetRoots(starts);
                var result = new int[targets.Count];
                for (int i = 0; i < targets.Count; i++)
                {
                    int target = targets[i], best = int.MaxValue;
                    if ((uint)target < MapWidth * MapWidth)
                    {
                        if (fastCandidateField.Advance(target, int.MaxValue) == FastRouteStatus.Found)
                            best = fastCandidateField.Distance(target);
                        for (int d = 0; d < 8; d++)
                        {
                            int x = target % MapWidth - WeightedMoatRoutePlanner.DirectionX[d];
                            int y = target / MapWidth - WeightedMoatRoutePlanner.DirectionY[d];
                            if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                            int from = y * MapWidth + x;
                            if (terminal(from, target, d, out _, out _) &&
                                fastCandidateField.Advance(from, int.MaxValue, 1999) == FastRouteStatus.Found)
                                best = Math.Min(best, fastCandidateField.Distance(from) + 1);
                        }
                    }
                    result[i] = best <= 2000 ? best : -1;
                }
                expanded = fastCandidateField.Expanded; fastNewExpanded += expanded;
                return result;
            }
            finally { fastCandidateEdge = null; fastCandidateBusy = false; }
        }

        internal override bool TryProbeFastCursorRoute(int playerId, int startTileId, int targetTileId,
            out RouteProbeSummary summary) =>
            TryProbeFastCursorRoute(playerId, startTileId, targetTileId, RouteSurfaceClass.Any, out summary);

        internal override bool TryProbeManualMoatLadderCursorRoute(int playerId, GameUnit* unit, int targetX, int targetY,
            ref int remaining)
        {
            GetNativeMovementStart(unit, out int x, out int y);
            if (remaining <= 0 || (uint)x >= MapWidth || (uint)y >= MapWidth ||
                (uint)targetX >= MapWidth || (uint)targetY >= MapWidth) return false;
            RouteSurfaceClass surface = runtime.ResolveMovementSurface(unit);
            FastRoutingState state = GetFastRouting(true);
            RefreshFastRouting(state);
            using var lease = state.Pool.Acquire(new FastFieldKey(playerId, targetY * MapWidth + targetX, false, surface: surface),
                enableReservedFields: true);
            if (lease?.Field is not FastRouteField field) return false;
            int start = y * MapWidth + x;
            long before = field.Work;
            FastRouteStatus status = field.Advance(start, remaining);
            remaining -= (int)Math.Max(1, field.Work - before);
            return status == FastRouteStatus.Found && field.RouteUsesMoat(start);
        }

        private bool TryProbeFastCursorRoute(int playerId, int startTileId, int targetTileId,
            RouteSurfaceClass surface, out RouteProbeSummary summary, bool allowWetWitness = false)
        {
            summary = new RouteProbeSummary(playerId);
            if (!IsValidTileId(startTileId) || !IsValidTileId(targetTileId)) return false;
            var a = GameTileManagerAPI.Instance.GetTileVectorFromId(startTileId);
            var b = GameTileManagerAPI.Instance.GetTileVectorFromId(targetTileId);
            int start = a.Y * MapWidth + a.X, target = b.Y * MapWidth + b.X;
            FastRoutingState state = GetFastRouting(true); RefreshFastRouting(state);
            summary.StartRegion = runtime.pathRegionGrid[startTileId];
            summary.TargetRegion = runtime.pathRegionGrid[targetTileId];
            if (allowWetWitness && TryProveShortMoatCursorRoute(playerId, start, target, surface, ref summary))
                return true;
            using (var ground = state.Pool.Acquire(new FastFieldKey(playerId, target, true, surface: surface)))
            {
                // Separate UI state cannot consume simulation budgets or seed its fields.
                const int cursorWork = 8192;
                int dryWork = allowWetWitness ? cursorWork / 2 : cursorWork;
                FastRouteStatus status = ground?.Field.Advance(start, dryWork, int.MaxValue) ?? FastRouteStatus.Pending;
                if (status == FastRouteStatus.Pending && !allowWetWitness) return false;
                summary.ReachedWithoutMoat = status == FastRouteStatus.Found;
                if (summary.ReachedWithoutMoat)
                { summary.AttackProbeEvaluated = summary.RouteFound = true; summary.RouteDistance = ground.Field.Distance(start); return true; }
                using var friendly = state.Pool.Acquire(new FastFieldKey(playerId, target, false, surface: surface));
                status = friendly?.Field.Advance(start, allowWetWitness ? cursorWork - dryWork : cursorWork) ?? FastRouteStatus.Pending;
                summary.AttackProbeEvaluated = status != FastRouteStatus.Pending;
                summary.RouteFound = status == FastRouteStatus.Found;
                summary.ReachedWithMoat = summary.RouteFound && ((FastRouteField)friendly.Field).RouteUsesMoat(start);
                summary.ReachedWithoutMoat = summary.RouteFound && !summary.ReachedWithMoat;
                summary.RouteDistance = summary.RouteFound ? friendly.Field.Distance(start) : int.MaxValue;
                summary.FriendlyMoatTiles = summary.ReachedWithMoat ? 1 : 0;
                return summary.RouteFound;
            }
        }

        private bool TryProveShortMoatCursorRoute(int player, int start, int target, RouteSurfaceClass surface,
            ref RouteProbeSummary summary)
        {
            if (!runtime.cursorTopologies.ContainsKey(player)) EnsureCursorTopology(player, false);
            Span<byte> packed = stackalloc byte[ShortMoatProbeEdges / 2];
            if (!TryTraceShortMoatRoute(player, start, target, surface, packed, out int steps, out int wet))
                return false;
            summary.AttackProbeEvaluated = summary.RouteFound = summary.ReachedWithMoat = true;
            summary.RouteDistance = steps;
            summary.FriendlyMoatTiles = wet;
            return true;
        }

        internal override void LogAndResetFastMoatMetrics()
        {
            LogAndResetAnchorMetrics();
            if (fastNewQueries == 0 && fastQueuedCommands == 0 && fastExecutedCommands == 0 && fastCommands.Commands.Count == 0 &&
                fastCaptureCounts[0] == 0) return;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
            Shared.DebugLogHelper.LogInfo(log, "Pathfinding stage=fast-performance " +
                $"queued={fastQueuedCommands} completed={fastExecutedCommands} pending={fastCommands.Commands.Count} " +
                $"captureCalls={fastCaptureCounts[0]} captured={fastCaptureCounts[1]} " +
                $"captureRejects(state,queuedFlags,target,tribe,owner,members,patrol,noDigger,ground,anchorMode,exception)=" +
                $"{fastCaptureCounts[2]},{fastCaptureCounts[3]},{fastCaptureCounts[4]},{fastCaptureCounts[5]},{fastCaptureCounts[6]}," +
                $"{fastCaptureCounts[7]},{fastCaptureCounts[8]},{fastCaptureCounts[9]},{fastCaptureCounts[10]},{fastCaptureCounts[11]},{fastCaptureCounts[12]} " +
                $"queries={fastNewQueries} anchorSkips={fastAnchorSkips} expanded={fastNewExpanded} tooLong={fastNewTooLong} " +
                $"retries={fastCommandRetries} topologyChanges={fastNewInvalidations} " +
                $"maxWaitTicks={fastMaximumQueueWaitTicks} maxSynchronousMs={fastMaximumSynchronousTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F3} " +
                $"fields={fastSimulationRouting?.Pool.Builds ?? 0} reused={fastSimulationRouting?.Pool.Hits ?? 0} " +
                $"fieldBytes={(fastSimulationRouting?.Pool.BufferBytes ?? 0) + (fastCandidateField?.BufferBytes ?? 0)}.");
            fastNewQueries = fastNewExpanded = fastNewTooLong = fastNewInvalidations = 0;
            fastQueuedCommands = fastExecutedCommands = fastCommandRetries = fastVanillaBypasses = fastAnchorSkips = 0;
            fastMaximumSynchronousTicks = fastMaximumQueueWaitTicks = 0;
            Array.Clear(fastCaptureCounts, 0, fastCaptureCounts.Length);
        }
    }
}
