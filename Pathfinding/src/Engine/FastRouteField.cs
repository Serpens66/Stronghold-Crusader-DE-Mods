using System;
using System.Collections.Generic;

namespace Pathfinding.Engine
{
    internal enum FastRouteStatus
    {
        Pending,
        Found,
        NoRoute,
        TooLong,
        Cancelled,
        InvalidQuery
    }

    // One reverse directed search serves every start for this destination. Tile edges have
    // cost 1; portal edges (FastPortalEdges, e.g. slotless ladders) carry their own integer cost,
    // so the expansion is a Dial search: tile steps keep the FIFO order and a portal predecessor
    // waits in a pending list until the frontier reaches its distance. Without portals it is the
    // former unweighted BFS, node for node. The caller owns an immutable traversal revision until
    // Reset/Cancel. No native state, unit pointers, timers or publication side effects belong here.
    internal sealed class FastRouteField : IFastRouteField
    {
        private const byte MoatOnRoute = 0x80;
        // The node's next hop is the portal edge in portalNext, not a direction.
        private const byte PortalHop = 0x40;
        internal static readonly int[] Dx = { 0, 1, 1, 1, 0, -1, -1, -1 };
        internal static readonly int[] Dy = { -1, -1, 0, 1, 1, 1, 0, -1 };
        private readonly int width, height;
        private readonly MoatSearchEdge edge;
        private readonly bool trackMoat;
        private readonly int[] distances, queue;
        private readonly byte[] nextDirections;
        private readonly Dictionary<int, FastPortalEdge> portalNext = new Dictionary<int, FastPortalEdge>();
        // Portal predecessors waiting for the frontier: (node, encoded distance, edge), insertion order.
        private readonly List<(int Node, int Encoded, FastPortalEdge Edge)> pending = new List<(int, int, FastPortalEdge)>();
        private FastPortalEdges portals = FastPortalEdges.Empty;
        private int head, tail, destination = -1;
        private bool cancelled;

        internal FastRouteField(int width, int height, MoatSearchEdge edge, bool trackMoat = false)
        {
            if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(width));
            this.width = width; this.height = height;
            this.edge = edge ?? throw new ArgumentNullException(nameof(edge));
            this.trackMoat = trackMoat;
            distances = new int[width * height];
            queue = new int[distances.Length];
            nextDirections = new byte[distances.Length];
        }

        public int Expanded => head;
        public long Work => head;
        internal int Discovered => tail;
        public long BufferBytes => (long)distances.Length * 9;
        public bool HasDiscovered(int node) => (uint)node < distances.Length && distances[node] != 0;
        // Weighted route cost (tile steps plus portal costs); equal to the step count without portals.
        public int Distance(int node) => HasDiscovered(node) ? distances[node] - 1 : -1;
        internal bool RouteUsesMoat(int node) => HasDiscovered(node) && (nextDirections[node] & MoatOnRoute) != 0;
        public bool Exhausted => destination >= 0 && head == tail && pending.Count == 0 && !cancelled;
        public FastPortalEdges Portals => portals;

        // Takes effect at the next Reset/ResetRoots; a field never mixes two portal sets.
        public void UsePortals(FastPortalEdges edges) => portals = edges ?? FastPortalEdges.Empty;

        private int Next(int node)
        {
            if ((nextDirections[node] & PortalHop) != 0) return portalNext[node].To;
            int direction = nextDirections[node] & 7;
            return node + Dy[direction] * width + Dx[direction];
        }

        // Native low-nibble-first format, without allocating an intermediate node path. A route
        // with a portal hop has no packed form (InvalidQuery); WriteStage returns its first part.
        public FastRouteStatus WritePacked(int start, byte[] buffer, out int count, int maximumEdges = 2000)
        {
            count = 0;
            FastRouteStatus status = Status(start, maximumEdges);
            if (status != FastRouteStatus.Found) return status;
            int length = StageLength(start, out bool portal, out _);
            if (portal) return FastRouteStatus.InvalidQuery;
            if (buffer == null || buffer.Length < (length + 1) / 2)
                return FastRouteStatus.InvalidQuery;
            Array.Clear(buffer, 0, (length + 1) / 2);
            int node = start;
            for (int i = 0; i < length; i++)
            {
                int direction = nextDirections[node] & 7;
                buffer[i >> 1] |= (byte)(direction << ((i & 1) * 4));
                node += Dy[direction] * width + Dx[direction];
            }
            if (distances[node] != 1) throw new InvalidOperationException("Fast packed chain changed.");
            count = length;
            return FastRouteStatus.Found;
        }

        // The tile steps from a discovered start up to the first portal hop or the destination.
        // portal: the route continues over portalEdge from the stage's last node (portalEdge.From).
        public int StageLength(int start, out bool portal, out FastPortalEdge portalEdge)
        {
            portal = false; portalEdge = default;
            if (!HasDiscovered(start)) return -1;
            int node = start, length = 0;
            while (distances[node] > 1)
            {
                if ((nextDirections[node] & PortalHop) != 0)
                {
                    portal = true; portalEdge = portalNext[node];
                    return length;
                }
                int direction = nextDirections[node] & 7;
                node += Dy[direction] * width + Dx[direction];
                if (++length > distances.Length) throw new InvalidOperationException("Fast stage chain changed.");
            }
            return length;
        }

        // Packed first stage (same format as WritePacked). Found also for a zero-length stage
        // (the start is the portal's own entry).
        public FastRouteStatus WriteStage(int start, byte[] buffer, out int count, out bool portal, out FastPortalEdge portalEdge,
            int maximumEdges = 2000)
        {
            count = 0; portal = false; portalEdge = default;
            FastRouteStatus status = Status(start, int.MaxValue);
            if (status != FastRouteStatus.Found) return status;
            int length = StageLength(start, out portal, out portalEdge);
            if (length > maximumEdges) return FastRouteStatus.TooLong;
            if (buffer == null || buffer.Length < (length + 1) / 2) return FastRouteStatus.InvalidQuery;
            Array.Clear(buffer, 0, (length + 1) / 2);
            int node = start;
            for (int i = 0; i < length; i++)
            {
                int direction = nextDirections[node] & 7;
                buffer[i >> 1] |= (byte)(direction << ((i & 1) * 4));
                node += Dy[direction] * width + Dx[direction];
            }
            count = length;
            return FastRouteStatus.Found;
        }

        public void Reset(int target)
        {
            if ((uint)target >= distances.Length) throw new ArgumentOutOfRangeException(nameof(target));
            // Clear only cells touched by the preceding command, including its frontier.
            for (int i = 0; i < tail; i++) distances[queue[i]] = 0;
            head = tail = 0; cancelled = false; destination = target;
            pending.Clear(); portalNext.Clear();
            distances[target] = 1;
            nextDirections[target] = 0;
            queue[tail++] = target;
        }

        public void ResetRoots(IEnumerable<int> roots)
        {
            if (roots == null) throw new ArgumentNullException(nameof(roots));
            for (int i = 0; i < tail; i++) distances[queue[i]] = 0;
            head = tail = 0; cancelled = false; destination = -1;
            pending.Clear(); portalNext.Clear();
            foreach (int root in roots)
            {
                if ((uint)root >= distances.Length) throw new ArgumentOutOfRangeException(nameof(roots));
                if (distances[root] != 0) continue;
                if (destination < 0) destination = root;
                nextDirections[root] = 0;
                distances[root] = 1; queue[tail++] = root;
            }
        }

        public void Cancel() { cancelled = true; }

        public FastRouteStatus Status(int start, int maximumEdges = 2000)
        {
            if ((uint)start >= distances.Length || maximumEdges < 0 || destination < 0)
                return FastRouteStatus.InvalidQuery;
            if (cancelled) return FastRouteStatus.Cancelled;
            if (distances[start] != 0)
                return distances[start] - 1 > maximumEdges ? FastRouteStatus.TooLong : FastRouteStatus.Found;
            return head == tail && pending.Count == 0 ? FastRouteStatus.NoRoute : FastRouteStatus.Pending;
        }

        // Moves every waiting portal predecessor with an encoded distance up to `limit` into the
        // frontier. Called before a node of encoded distance limit - 1 is expanded, i.e. while the
        // queue's tail holds distance `limit`, so FIFO order stays nondecreasing (exact Dijkstra for
        // integer costs). A node already reached by a cheaper route keeps it.
        private void FlushPending(int limit)
        {
            if (pending.Count == 0) return;
            int kept = 0;
            for (int i = 0; i < pending.Count; i++)
            {
                var entry = pending[i];
                if (entry.Encoded > limit) { pending[kept++] = entry; continue; }
                if (distances[entry.Node] != 0) continue;
                distances[entry.Node] = entry.Encoded;
                nextDirections[entry.Node] = (byte)(PortalHop | (trackMoat ? nextDirections[entry.Edge.To] & MoatOnRoute : 0));
                portalNext[entry.Node] = entry.Edge;
                queue[tail++] = entry.Node;
            }
            pending.RemoveRange(kept, pending.Count - kept);
        }

        private int MinimumPending()
        {
            int minimum = int.MaxValue;
            foreach (var entry in pending) if (entry.Encoded < minimum) minimum = entry.Encoded;
            return minimum;
        }

        // Budget limits this slice, not the lifetime of a command. A zero slice never
        // claims that a still-unexplored start is unreachable. Ordering is tick-neutral.
        public FastRouteStatus Advance(int start, int maximumExpanded, int maximumEdges = 2000)
        {
            if (maximumExpanded < 0) throw new ArgumentOutOfRangeException(nameof(maximumExpanded));
            FastRouteStatus status = Status(start, maximumEdges);
            if (status != FastRouteStatus.Pending) return status;
            int expanded = 0;
            while (expanded < maximumExpanded)
            {
                if (head == tail)
                {
                    // The tile frontier is empty: continue at the cheapest waiting portal.
                    if (pending.Count == 0) break;
                    FlushPending(MinimumPending());
                    status = Status(start, maximumEdges);
                    if (status != FastRouteStatus.Pending) return status;
                    continue;
                }
                // Finish all neighbors before consuming this queue entry. A throwing
                // predicate can be retried without losing the unexplored directions.
                int node = queue[head], x = node % width, y = node / width;
                FlushPending(distances[node] + 1);
                for (int d = 0; d < 8; d++)
                {
                    int nx = x + Dx[d], ny = y + Dy[d];
                    if ((uint)nx >= width || (uint)ny >= height) continue;
                    int predecessor = ny * width + nx;
                    if (distances[predecessor] != 0) continue;
                    int originalDirection = (d + 4) & 7;
                    if (!edge(predecessor, node, originalDirection, out bool moat, out _)) continue;
                    distances[predecessor] = distances[node] + 1;
                    nextDirections[predecessor] = trackMoat
                        ? (byte)(originalDirection | (moat ? MoatOnRoute : nextDirections[node] & MoatOnRoute))
                        : (byte)originalDirection;
                    queue[tail++] = predecessor;
                }
                if (portals.Count != 0 && portals.TryGetIncoming(node, out FastPortalEdge[] incoming))
                    foreach (FastPortalEdge portal in incoming)
                        if ((uint)portal.From < distances.Length && distances[portal.From] == 0)
                            pending.Add((portal.From, distances[node] + portal.Cost, portal));
                head++; expanded++;
                status = Status(start, maximumEdges);
                if (status != FastRouteStatus.Pending) return status;
            }
            return Status(start, maximumEdges);
        }

        internal int FindRoot(int start, int maximumEdges)
        {
            if (Status(start, maximumEdges) != FastRouteStatus.Found) return -1;
            int node = start;
            while (distances[node] > 1) node = Next(node);
            return node;
        }

        // Every node on the route, portal hops included (a hop joins two non-adjacent nodes).
        public FastRouteStatus GetPath(int start, out int[] path, int maximumEdges = 2000)
        {
            path = null;
            FastRouteStatus status = Status(start, maximumEdges);
            if (status != FastRouteStatus.Found) return status;
            var result = new List<int>();
            int node = start;
            result.Add(node);
            while (distances[node] > 1)
            {
                node = Next(node);
                result.Add(node);
                if (result.Count > distances.Length) throw new InvalidOperationException("Fast field parent chain changed.");
            }
            path = result.ToArray();
            return FastRouteStatus.Found;
        }
    }
}
