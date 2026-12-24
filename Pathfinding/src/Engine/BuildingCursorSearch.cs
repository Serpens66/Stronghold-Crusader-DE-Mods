using System;
using System.Collections.Generic;

namespace Pathfinding.Engine
{
    internal sealed class BuildingCursorSearch
    {
        private const int NodesPerRun = 8192;
        private readonly FastRouteField ground, friendly;
        private long budgetRun;
        private int remaining;

        internal BuildingCursorSearch(int width, int height, MoatSearchEdge groundEdge, MoatSearchEdge friendlyEdge)
        {
            ground = new FastRouteField(width, height, groundEdge);
            friendly = new FastRouteField(width, height, friendlyEdge, trackMoat: true);
        }

        internal int Expanded => ground.Expanded + friendly.Expanded;
        internal bool HasDiscovered(int node) => ground.HasDiscovered(node) || friendly.HasDiscovered(node);

        internal void Reset(IList<int> roots)
        {
            ground.ResetRoots(roots);
            friendly.ResetRoots(roots);
        }

        internal FastRouteStatus Probe(int start, long run, bool finish, bool allowMoat,
            out bool usesMoat, out int distance)
        {
            usesMoat = false;
            distance = int.MaxValue;
            if (budgetRun != run)
            {
                budgetRun = run;
                remaining = NodesPerRun;
            }

            FastRouteStatus groundStatus = ground.Status(start, int.MaxValue);
            if (groundStatus == FastRouteStatus.Found)
            {
                distance = ground.Distance(start);
                return groundStatus;
            }

            FastRouteStatus friendlyStatus = allowMoat ? friendly.Status(start) : FastRouteStatus.NoRoute;
            if (friendlyStatus == FastRouteStatus.Found)
            {
                usesMoat = friendly.RouteUsesMoat(start);
                distance = friendly.Distance(start);
                return friendlyStatus;
            }

            // A legal wet route suffices for an eligible unit. Exhausting the dry
            // exterior before looking across a short moat can take many frames.
            bool wetPending = friendlyStatus == FastRouteStatus.Pending;
            int drySlice = wetPending ? remaining / 2 : remaining;
            groundStatus = Advance(ground, start, finish && !wetPending ? int.MaxValue : drySlice, int.MaxValue);
            if (groundStatus == FastRouteStatus.Found)
            {
                distance = ground.Distance(start);
                return groundStatus;
            }
            if (wetPending)
            {
                friendlyStatus = Advance(friendly, start, finish ? int.MaxValue : remaining, 2000);
                if (friendlyStatus == FastRouteStatus.Found)
                {
                    usesMoat = friendly.RouteUsesMoat(start);
                    distance = friendly.Distance(start);
                    return friendlyStatus;
                }
                if (friendlyStatus != FastRouteStatus.Pending && groundStatus == FastRouteStatus.Pending)
                {
                    groundStatus = Advance(ground, start, finish ? int.MaxValue : remaining, int.MaxValue);
                    if (groundStatus == FastRouteStatus.Found)
                    {
                        distance = ground.Distance(start);
                        return groundStatus;
                    }
                }
            }
            return groundStatus == FastRouteStatus.Pending ? groundStatus : friendlyStatus;
        }

        private FastRouteStatus Advance(FastRouteField field, int start, int budget, int maximumEdges)
        {
            int before = field.Expanded;
            FastRouteStatus status = field.Advance(start, budget, maximumEdges);
            int expanded = field.Expanded - before;
            remaining = Math.Max(0, remaining - expanded);
            return status;
        }
    }
}
