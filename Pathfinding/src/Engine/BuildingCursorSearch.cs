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
            friendly = new FastRouteField(width, height, friendlyEdge);
        }

        internal int Expanded => ground.Expanded + friendly.Expanded;
        internal bool HasDiscovered(int node) => ground.HasDiscovered(node) || friendly.HasDiscovered(node);

        internal void Reset(IList<int> roots)
        {
            ground.ResetRoots(roots);
            friendly.ResetRoots(roots);
        }

        internal FastRouteStatus Probe(int start, long run, bool finish, out bool usesMoat, out int distance)
        {
            usesMoat = false;
            distance = int.MaxValue;
            if (budgetRun != run)
            {
                budgetRun = run;
                remaining = NodesPerRun;
            }

            FastRouteStatus groundStatus = Advance(ground, start, finish, int.MaxValue);
            if (groundStatus == FastRouteStatus.Pending) return groundStatus;
            if (groundStatus == FastRouteStatus.Found)
            {
                distance = ground.Distance(start);
                return groundStatus;
            }

            FastRouteStatus friendlyStatus = Advance(friendly, start, finish, 2000);
            if (friendlyStatus == FastRouteStatus.Found)
            {
                usesMoat = true;
                distance = friendly.Distance(start);
            }
            return friendlyStatus;
        }

        private FastRouteStatus Advance(FastRouteField field, int start, bool finish, int maximumEdges)
        {
            int before = field.Expanded;
            FastRouteStatus status = field.Advance(start, finish ? int.MaxValue : remaining, maximumEdges);
            int expanded = field.Expanded - before;
            remaining = Math.Max(0, remaining - expanded);
            return status;
        }
    }
}
