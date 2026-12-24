using Pathfinding.UnitCommands;
using System;
using System.Collections.Generic;

namespace Pathfinding.Engine
{
    internal readonly struct FastFieldKey : IEquatable<FastFieldKey>
    {
        internal FastFieldKey(int player, int target, bool ground, bool reserved = false, RouteSurfaceClass surface = RouteSurfaceClass.Any,
            int portals = 0)
        { Player = player; Target = target; Ground = ground; Reserved = reserved; Surface = surface; Portals = portals; }
        internal int Player { get; }
        internal int Target { get; }
        internal bool Ground { get; }
        internal bool Reserved { get; }
        internal RouteSurfaceClass Surface { get; }
        // Portal capability class of the searching unit (0: tile edges only). The pool's portal
        // resolver turns it into the edge set; equal keys always share one edge definition.
        internal int Portals { get; }
        public bool Equals(FastFieldKey other) => Player == other.Player && Target == other.Target &&
            Ground == other.Ground && Reserved == other.Reserved && Surface == other.Surface && Portals == other.Portals;
        public override bool Equals(object value) => value is FastFieldKey key && Equals(key);
        public override int GetHashCode() => unchecked((((Player * 397 ^ Target) * 397 ^ (int)Surface) * 397 ^ Portals) * 397 ^
            (Ground ? 2 : 0) ^ (Reserved ? 1 : 0));
    }

    internal sealed class FastFieldLease : IDisposable
    {
        private readonly FastRoutePool owner;
        internal FastRoutePool.Entry Entry;
        internal FastFieldLease(FastRoutePool owner, FastRoutePool.Entry entry)
        { this.owner = owner; Entry = entry; entry.Pins++; }
        internal IFastRouteField Field => Entry?.Field;
        public void Dispose()
        { if (Entry != null) { owner.Release(Entry); Entry = null; } }
    }

    // Eviction is permitted only for unowned results. Pending command frontiers stay
    // pinned. Selection uses a deterministic access sequence, never wall-clock LRU.
    internal sealed class FastRoutePool
    {
        internal sealed class Entry
        {
            internal FastFieldKey Key;
            internal IFastRouteField Field;
            internal MoatSearchEdge Resolve;
            internal int Pins;
            internal long Use;
        }
        private readonly int width, height, capacity;
        private readonly int initialCapacity;
        private int activeCapacity;
        private readonly Func<FastFieldKey, MoatSearchEdge> edges;
        private readonly List<Entry> entries = new List<Entry>();
        private long use;
        private readonly long fieldBytes;
        private readonly Func<Func<FastFieldKey>, MoatSearchEdge, IFastRouteField> factory;
        // Portal edges of a key (null or Empty: none). Read at every Acquire: a field whose portal set
        // changed (a ladder placed, removed or loaded) restarts from its target with the new set.
        internal Func<FastFieldKey, FastPortalEdges> PortalEdges { get; set; }
        internal int PendingGroupCapacity => Math.Max(1, (capacity - 2) / 2);
        internal FastRoutePool(int width, int height, long budget, Func<FastFieldKey, MoatSearchEdge> edges,
            Func<Func<FastFieldKey>, MoatSearchEdge, IFastRouteField> factory = null, long fieldBytes = 0, int reservedFields = 0)
        {
            if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(width));
            this.width = width; this.height = height; this.edges = edges ?? throw new ArgumentNullException(nameof(edges));
            this.fieldBytes = fieldBytes == 0 ? (long)width * height * 9 : fieldBytes;
            this.factory = factory ?? ((key, edge) => new FastRouteField(width, height, edge));
            capacity = (int)Math.Min(int.MaxValue, budget / this.fieldBytes);
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(budget));
            if (reservedFields < 0 || reservedFields >= capacity) throw new ArgumentOutOfRangeException(nameof(reservedFields));
            activeCapacity = initialCapacity = capacity - reservedFields;
        }
        internal long BufferBytes => (long)entries.Count * fieldBytes;
        internal long Builds { get; private set; }
        internal long Hits { get; private set; }
        internal long Invalidations { get; private set; }

        internal FastFieldLease Acquire(FastFieldKey key, bool enableReservedFields = false)
        {
            if (enableReservedFields) activeCapacity = capacity;
            FastPortalEdges portals = key.Portals == 0 ? FastPortalEdges.Empty : PortalEdges?.Invoke(key) ?? FastPortalEdges.Empty;
            Entry oldest = null;
            foreach (Entry entry in entries)
            {
                if (entry.Key.Equals(key))
                {
                    Hits++; entry.Use = ++use;
                    if (entry.Field.Portals.Fingerprint != portals.Fingerprint)
                    {
                        // Unpinned or not: the old set's answers are no route of the current graph.
                        entry.Field.UsePortals(portals); entry.Field.Reset(key.Target); Invalidations++;
                    }
                    return new FastFieldLease(this, entry);
                }
                if (entry.Pins == 0 && (oldest == null || entry.Use < oldest.Use)) oldest = entry;
            }
            if (entries.Count < activeCapacity)
            {
                oldest = new Entry();
                // The delegate closes over its pooled entry, not a previous request key.
                Entry captured = oldest;
                oldest.Field = factory(() => captured.Key,
                    (int a, int b, int direction, out bool wet, out bool structure) =>
                        captured.Resolve(a, b, direction, out wet, out structure));
                entries.Add(oldest);
            }
            if (oldest == null) return null;
            oldest.Key = key; oldest.Resolve = edges(key); oldest.Use = ++use;
            oldest.Field.UsePortals(portals); oldest.Field.Reset(key.Target); Builds++;
            return new FastFieldLease(this, oldest);
        }

        internal void Release(Entry entry)
        { if (entry.Pins <= 0) throw new InvalidOperationException("Fast lease released twice."); entry.Pins--; }

        internal void Invalidate(int player, IReadOnlyCollection<int> changed, bool all = false)
        {
            foreach (Entry entry in entries)
            {
                if (entry.Key.Player != player) continue;
                bool affected = all;
                foreach (int node in changed)
                {
                    // A reverse expansion reads incoming edges from neighboring sources,
                    // including rejected sources. Include those blocked frontier reads.
                    int x = node % width, y = node / width;
                    for (int dy = -1; dy <= 1 && !affected; dy++)
                        for (int dx = -1; dx <= 1 && !affected; dx++)
                            if ((uint)(x + dx) < width && (uint)(y + dy) < height)
                                affected = entry.Field.HasDiscovered((y + dy) * width + x + dx);
                    if (affected) break;
                }
                if (affected) { entry.Field.Reset(entry.Key.Target); Invalidations++; }
            }
        }

        internal void InvalidateSurface(RouteSurfaceClass surface)
        {
            foreach (Entry entry in entries)
                if (entry.Key.Surface == surface) { entry.Field.Reset(entry.Key.Target); Invalidations++; }
        }

        internal void Clear()
        {
            foreach (Entry entry in entries)
            {
                if (entry.Pins != 0) throw new InvalidOperationException("Owned Fast field cleared.");
                entry.Field.Cancel();
            }
            entries.Clear(); use = 0; activeCapacity = initialCapacity;
        }
    }
}
