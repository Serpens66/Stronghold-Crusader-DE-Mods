using System;
using System.Collections.Generic;

namespace Pathfinding.Engine
{
    // One directed non-tile edge of the route graph (a slotless ladder climb, foot -> crest or
    // crest -> foot). From/To are field nodes (y * width + x). Cost is in field distance units
    // (one tile step = 1). Id names the portal for the executor (the ladder's unit id).
    internal readonly struct FastPortalEdge : IEquatable<FastPortalEdge>
    {
        internal FastPortalEdge(int from, int to, int cost, int id)
        {
            if (cost < 1) throw new ArgumentOutOfRangeException(nameof(cost));
            From = from; To = to; Cost = cost; Id = id;
        }
        internal int From { get; }
        internal int To { get; }
        internal int Cost { get; }
        internal int Id { get; }
        public bool Equals(FastPortalEdge other) => From == other.From && To == other.To && Cost == other.Cost && Id == other.Id;
        public override bool Equals(object value) => value is FastPortalEdge edge && Equals(edge);
        public override int GetHashCode() => unchecked(((From * 397 ^ To) * 397 ^ Cost) * 397 ^ Id);
    }

    // Immutable portal edge set of one field key (player, surface, unit capabilities). The route
    // graph has one edge definition: tile edges come from the Fast traversal words, portal edges
    // only from here. Free of game types so the offline route tests compile it directly.
    // Edges are kept sorted (To, From, Id): the reverse expansion visits them in a fixed order,
    // independent of how the caller collected them (deterministic in multiplayer).
    internal sealed class FastPortalEdges
    {
        internal static readonly FastPortalEdges Empty = new FastPortalEdges(Array.Empty<FastPortalEdge>());
        private readonly Dictionary<int, FastPortalEdge[]> incoming = new Dictionary<int, FastPortalEdge[]>();

        internal FastPortalEdges(IEnumerable<FastPortalEdge> edges)
        {
            var all = new List<FastPortalEdge>(edges ?? throw new ArgumentNullException(nameof(edges)));
            all.Sort((a, b) => a.To != b.To ? a.To.CompareTo(b.To) : a.From != b.From ? a.From.CompareTo(b.From) : a.Id.CompareTo(b.Id));
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < all.Count;)
            {
                int to = all[i].To, first = i;
                while (i < all.Count && all[i].To == to) i++;
                var group = new FastPortalEdge[i - first];
                for (int k = first; k < i; k++)
                {
                    group[k - first] = all[k];
                    hash = Mix(Mix(Mix(Mix(hash, (uint)all[k].From), (uint)all[k].To), (uint)all[k].Cost), (uint)all[k].Id);
                }
                incoming.Add(to, group);
            }
            Count = all.Count;
            Fingerprint = Mix(hash, (uint)Count);
        }

        internal int Count { get; }
        // Equal fingerprints mean equal edge sets (a field built for one stays valid for the other).
        internal ulong Fingerprint { get; }

        internal bool TryGetIncoming(int node, out FastPortalEdge[] edges) => incoming.TryGetValue(node, out edges);

        private static ulong Mix(ulong hash, uint value) => unchecked((hash ^ value) * 1099511628211UL);
    }
}
