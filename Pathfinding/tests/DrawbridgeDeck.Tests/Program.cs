using APIShared.Pathfinding;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pathfinding.DrawbridgeDeck.Tests
{
    // Behaviour tests for the production deck closure core on a synthetic rectangular grid.
    // Regression classes: a window that does not restore the native direction grid exactly,
    // a deck that still connects its surroundings, a gate link in the wrong direction and a
    // wrong landing region for the portal endpoint.
    internal static class Program
    {
        private static int failures, checks;

        private static int Main()
        {
            CutSeparatesDeckAndRestoresExactly();
            LinkJoinsDeckWithGateCorridorOnly();
            JournalKeepsFirstOriginalAcrossRepeatedWrites();
            LandingUsesCentreThenSides();
            AbutmentRowJoinsDeckAndGate();
            LandingRegionsFollowPhysicalEdges();
            PortalKeepsEveryRepresentableRegion();
            GroundCrossingsKeepWitnessesBeyondPortalCapacity();
            SlotlessAperturesConnectAcrossNativeFlood();
            Console.WriteLine(failures == 0 ? "Drawbridge deck closure tests passed: " + checks + " checks." : "Drawbridge deck closure tests FAILED: " + failures + " of " + checks);
            return failures == 0 ? 0 : 1;
        }

        private static void GroundCrossingsKeepWitnessesBeyondPortalCapacity()
        {
            var grid = new Grid();
            int support = grid.T(10, 11), deck = grid.T(10, 10), deckSide = grid.T(10, 9);
            int west = grid.T(9, 10), east = grid.T(11, 10), north = grid.T(10, 8);
            int otherDeck = grid.T(9, 9), oneWay = grid.T(11, 9), noRegion = grid.T(9, 8);
            var footprint = new HashSet<int> { support, deck, deckSide };
            var regions = new Dictionary<int, int>
            {
                [support] = 8, [deck] = 9, [deckSide] = 9,
                [west] = 10, [east] = 11, [north] = 12, [otherDeck] = 13, [oneWay] = 14
            };
            void Open(int a, int b, bool reciprocal = true)
            {
                grid.TryGetCoordinates(a, out int x, out int y);
                grid.TryGetCoordinates(b, out int bx, out int by);
                int direction = PathTileDirections.FromDelta(bx - x, by - y);
                grid.Directions[a] |= PathTileDirections.Bit[direction];
                if (reciprocal) grid.Directions[b] |= PathTileDirections.Bit[PathTileDirections.Opposite(direction)];
            }
            Open(support, deck);
            Open(deck, deckSide);
            Open(deck, west);
            Open(deck, east);
            Open(deckSide, north);
            Open(deckSide, otherDeck);
            Open(deckSide, oneWay, false);
            Open(deckSide, noRegion);
            Span<int> queue = stackalloc int[25];
            Span<BridgeGroundCrossing> crossings = stackalloc BridgeGroundCrossing[25 * 8];
            int count = DrawbridgeTopology.CollectGroundCrossings(grid, support, footprint.Contains,
                tile => tile == deck || tile == deckSide, tile => tile == otherDeck,
                tile => regions.TryGetValue(tile, out int region) ? region : 0, queue, crossings);
            var actual = new HashSet<(int, int)>();
            for (int i = 0; i < count; i++)
            {
                BridgeGroundCrossing edge = crossings[i];
                actual.Add((Math.Min(edge.From, edge.To), Math.Max(edge.From, edge.To)));
            }
            Check(count == 4 && actual.SetEquals(new[] { (deck, support), (west, deck), (deck, east), (north, deckSide) }),
                "retains reciprocal rim and support witnesses for five regions, omitting a foreign deck, a one-way edge and region zero");
        }

        private static void SlotlessAperturesConnectAcrossNativeFlood()
        {
            var grid = new Grid();
            int first = grid.T(7, 10), firstFloor = grid.T(8, 10);
            int second = grid.T(10, 10), secondFloor = grid.T(9, 10);
            grid.Build((x, y) => y == 10 && x >= 7 && x <= 10);
            byte[] open = (byte[])grid.Directions.Clone();
            Cut(grid, first, firstFloor);
            Cut(grid, second, secondFloor);
            int[] regions = grid.Components();
            Check(regions[first] != regions[second] && regions[firstFloor] == regions[secondFloor],
                "closing the real apertures during the ordinary flood separates both land regions from the corridor");
            Check(!DrawbridgeTopology.TryGetApertureCrossing(grid, first, firstFloor, tile => regions[tile], out _),
                "a closed aperture does not provide a supplemental route");
            Array.Copy(open, grid.Directions, open.Length);
            Check(DrawbridgeTopology.TryGetApertureCrossing(grid, first, firstFloor, tile => regions[tile], out var firstEdge) &&
                firstEdge.From == first && firstEdge.To == firstFloor &&
                firstEdge.Reverse().From == firstFloor && firstEdge.Reverse().To == first,
                "entry aperture provides both actual tile orders");
            Check(DrawbridgeTopology.TryGetApertureCrossing(grid, second, secondFloor, tile => regions[tile], out var secondEdge) &&
                secondEdge.From == second && secondEdge.To == secondFloor &&
                secondEdge.Reverse().From == secondFloor && secondEdge.Reverse().To == second,
                "exit aperture provides both actual tile orders");
            Check(!DrawbridgeTopology.TryGetApertureCrossing(grid, firstFloor, secondFloor, tile => regions[tile], out _),
                "an edge already in one native region needs no supplemental portal");
            grid.Directions[secondFloor] &= unchecked((byte)~PathTileDirections.Bit[2]);
            Check(!DrawbridgeTopology.TryGetApertureCrossing(grid, second, secondFloor, tile => regions[tile], out _),
                "a blocked reciprocal edge removes the slotless crossing");
        }

        private static void Check(bool condition, string name)
        {
            checks++;
            if (!condition) { failures++; Console.WriteLine("FAIL: " + name); }
        }

        // 20x20 grid. Row 10 is a moat except the deck columns 9..11 (rows 8..12 form the
        // 5x3 deck). Gate corridor tile at (10,13), a closed gate with walls beside it.
        // Interior (rows 14+) is additionally reachable laterally from deck row 12 via (8,12)
        // and (12,12), reproducing the sideways crossing.
        private sealed class Grid : IPathDirectionGrid
        {
            internal const int W = 20, H = 20;
            internal readonly byte[] Directions = new byte[W * H];
            internal readonly bool[] Walkable = new bool[W * H];
            public byte GetDirections(int tile) => Directions[tile];
            public void SetDirections(int tile, byte value) => Directions[tile] = value;
            public bool TryGetCoordinates(int tile, out int x, out int y) { x = tile % W; y = tile / W; return tile >= 0 && tile < W * H; }
            public bool TryGetTile(int x, int y, out int tile) { tile = y * W + x; return x >= 0 && y >= 0 && x < W && y < H; }
            internal int T(int x, int y) => y * W + x;

            internal void Build(Func<int, int, bool> walkable)
            {
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) Walkable[T(x, y)] = walkable(x, y);
                for (int t = 0; t < W * H; t++)
                {
                    byte bits = 0;
                    if (Walkable[t])
                        for (int d = 0; d < 8; d++)
                        {
                            TryGetCoordinates(t, out int x, out int y);
                            int dx = PathTileDirections.Dx[d], dy = PathTileDirections.Dy[d];
                            if (!TryGetTile(x + dx, y + dy, out int n) || !Walkable[n]) continue;
                            // Diagonals need both orthogonal corners walkable.
                            if (dx != 0 && dy != 0 && (!TryGetTile(x + dx, y, out int c1) || !Walkable[c1] || !TryGetTile(x, y + dy, out int c2) || !Walkable[c2])) continue;
                            bits |= PathTileDirections.Bit[d];
                        }
                    Directions[t] = bits;
                }
            }

            // Directed flood over outgoing bits, seeded in scan order like 0xE49D0.
            internal int[] Components()
            {
                var label = new int[W * H];
                int next = 1;
                for (int seed = 0; seed < W * H; seed++)
                {
                    if (!Walkable[seed] || label[seed] != 0) continue;
                    var queue = new Queue<int>(); queue.Enqueue(seed); label[seed] = next;
                    while (queue.Count > 0)
                    {
                        int t = queue.Dequeue(); TryGetCoordinates(t, out int x, out int y);
                        for (int d = 0; d < 8; d++)
                            if ((Directions[t] & PathTileDirections.Bit[d]) != 0 && TryGetTile(x + PathTileDirections.Dx[d], y + PathTileDirections.Dy[d], out int n) && label[n] == 0)
                            { label[n] = next; queue.Enqueue(n); }
                    }
                    next++;
                }
                return label;
            }
        }

        // Rows 8..12: moat, bridged by the deck columns 9..11; lateral land (8,12)/(12,12).
        // Row 13: wall line with the gate corridor tile (10,13) and lateral land columns 8/12.
        private static Grid Layout(out List<int> deck, out int front, out int gate)
        {
            var g = new Grid();
            g.Build((x, y) =>
            {
                if (y >= 8 && y <= 12) return (x >= 9 && x <= 11) || ((x == 8 || x == 12) && y == 12);
                if (y == 13) return x == 8 || x == 10 || x == 12;
                return true;
            });
            front = g.T(10, 12); gate = g.T(10, 13);
            // Closed gate (as inside a 0xC4BF0(1) window): both corridor apertures are cut.
            Cut(g, front, gate);
            for (int x = 9; x <= 11; x++) Cut(g, gate, g.T(x, 14));
            deck = new List<int>();
            for (int y = 8; y <= 12; y++) for (int x = 9; x <= 11; x++) deck.Add(g.T(x, y));
            return g;
        }

        private static void Cut(Grid g, int a, int b)
        {
            g.TryGetCoordinates(a, out int ax, out int ay); g.TryGetCoordinates(b, out int bx, out int by);
            int d = PathTileDirections.FromDelta(bx - ax, by - ay);
            g.Directions[a] = (byte)(g.Directions[a] & ~PathTileDirections.Bit[d]);
            g.Directions[b] = (byte)(g.Directions[b] & ~PathTileDirections.Bit[PathTileDirections.Opposite(d)]);
        }

        private static void CutSeparatesDeckAndRestoresExactly()
        {
            var g = Layout(out var deck, out int front, out int gate);
            var deckSet = new HashSet<int>(deck);
            byte[] original = (byte[])g.Directions.Clone();
            var before = g.Components();
            int outside = g.T(10, 2), inside = g.T(10, 18), lateral = g.T(8, 13);
            Check(before[outside] == before[inside], "lateral deck crossing connects outside and inside before the cut");

            var journal = new PathDirectionJournal(Grid.W * Grid.H);
            int removed = DrawbridgeTopology.CutDeck(g, deck, deckSet.Contains, journal);
            Check(removed > 0, "cut removes edges");
            for (int i = 0; i < g.Directions.Length; i++)
            {
                if (deckSet.Contains(i)) continue;
                g.TryGetCoordinates(i, out int x, out int y);
                for (int d = 0; d < 8; d++)
                    if (g.TryGetTile(x + PathTileDirections.Dx[d], y + PathTileDirections.Dy[d], out int n) && deckSet.Contains(n))
                        Check((g.Directions[i] & PathTileDirections.Bit[d]) == 0, "no edge into the deck from " + x + "/" + y);
            }
            foreach (int cell in deck)
            {
                g.TryGetCoordinates(cell, out int x, out int y);
                for (int d = 0; d < 8; d++)
                    if (g.TryGetTile(x + PathTileDirections.Dx[d], y + PathTileDirections.Dy[d], out int n))
                        Check(deckSet.Contains(n) ? (g.Directions[cell] & PathTileDirections.Bit[d]) == (original[cell] & PathTileDirections.Bit[d])
                                                  : (g.Directions[cell] & PathTileDirections.Bit[d]) == 0, "deck edge rule at " + x + "/" + y + " dir " + d);
            }
            var after = g.Components();
            Check(after[outside] != after[inside], "cut separates outside from inside");
            Check(after[deck[0]] != after[outside] && after[deck[0]] != after[inside] && after[deck[0]] != 0, "deck forms its own island");
            Check(after[lateral] == after[inside], "lateral land stays with the interior");

            journal.Restore(g);
            Check(g.Directions.SequenceEqual(original), "restore returns every direction byte exactly");
            Check(journal.Count == 0, "journal empty after restore");
        }

        private static void LinkJoinsDeckWithGateCorridorOnly()
        {
            var g = Layout(out var deck, out int front, out int gate);
            var deckSet = new HashSet<int>(deck);
            byte[] original = (byte[])g.Directions.Clone();
            var journal = new PathDirectionJournal(Grid.W * Grid.H);
            DrawbridgeTopology.CutDeck(g, deck, deckSet.Contains, journal);
            int added = DrawbridgeTopology.Link(g, front, gate, true, true, journal);
            Check(added == 2, "both aperture directions linked");
            Check((g.Directions[front] & PathTileDirections.Bit[4]) != 0 && (g.Directions[gate] & PathTileDirections.Bit[0]) != 0, "link uses the front->gate (south) and gate->front (north) bits");
            var c = g.Components();
            Check(c[front] == c[gate], "deck joins the gate corridor component");
            Check(c[front] != c[g.T(10, 2)], "deck stays separated from the outside");
            Check(DrawbridgeTopology.Link(g, front, gate, false, false, journal) == 0, "closed aperture adds nothing");
            journal.Restore(g);
            Check(g.Directions.SequenceEqual(original), "link is restored exactly");
        }

        private static void JournalKeepsFirstOriginalAcrossRepeatedWrites()
        {
            var g = new Grid();
            g.Directions[5] = 0xAA;
            var journal = new PathDirectionJournal(Grid.W * Grid.H);
            journal.Write(g, 5, 0x0F); journal.Write(g, 5, 0x00); journal.Write(g, 5, 0xFF);
            Check(journal.Count == 1, "one tile recorded once");
            journal.Restore(g);
            Check(g.Directions[5] == 0xAA, "first original value restored");
            journal.Write(g, 5, 0x11);
            journal.Restore(g);
            Check(g.Directions[5] == 0xAA, "second window records afresh");
        }

        // Game layout seen in test_gates_bridge.sav: the 5x5 bridge footprint has an abutment row
        // (land) between gate and the 3-row moat deck. Footprint rows 8..12 at columns 8..12,
        // deck rows 9..11, abutment row 12 (in front of the gate) and row 8 (far end).
        private static void AbutmentRowJoinsDeckAndGate()
        {
            var g = new Grid();
            g.Build((x, y) =>
            {
                if (y >= 9 && y <= 11) return x >= 8 && x <= 12;     // deck over the moat
                if (y == 12) return x >= 6 && x <= 14;                // abutment row plus a short berm
                if (y == 13) return x == 10;                          // gate corridor in the wall line
                return y < 9 || y > 13;
            });
            int front = g.T(10, 12), gate = g.T(10, 13);
            Cut(g, front, gate);
            for (int x = 9; x <= 11; x++) Cut(g, gate, g.T(x, 14));
            var deck = new List<int>();
            for (int y = 9; y <= 11; y++) for (int x = 8; x <= 12; x++) deck.Add(g.T(x, y));
            var deckSet = new HashSet<int>(deck);
            Func<int, bool> onBridge = t => { g.TryGetCoordinates(t, out int x, out int y); return x >= 8 && x <= 12 && y >= 8 && y <= 12; };
            byte[] original = (byte[])g.Directions.Clone();

            Check(DrawbridgeTopology.FindNearDeck(g, front, gate, deckSet.Contains, onBridge, out int abutment, out int near), "near deck found across the abutment row");
            Check(abutment == front && near == g.T(10, 11), "abutment is the front tile, near deck the next axis tile");
            Check(!DrawbridgeTopology.FindNearDeck(g, g.T(10, 2), gate, deckSet.Contains, onBridge, out _, out _), "no deck from an unrelated tile");
            g.TryGetCoordinates(near, out int nx, out int ny);
            int d = PathTileDirections.FromDelta(0, 1);
            bool nearToAb = (g.Directions[near] & PathTileDirections.Bit[d]) != 0, abToNear = (g.Directions[abutment] & PathTileDirections.Bit[PathTileDirections.Opposite(d)]) != 0;

            var journal = new PathDirectionJournal(Grid.W * Grid.H);
            DrawbridgeTopology.CutDeck(g, deck, deckSet.Contains, journal);
            DrawbridgeTopology.Link(g, front, gate, true, true, journal);
            DrawbridgeTopology.Link(g, near, abutment, nearToAb, abToNear, journal);
            var c = g.Components();
            Check(c[near] == c[front] && c[front] == c[gate], "deck, abutment and gate corridor form one region");
            Check(c[g.T(10, 7)] != c[near], "far landing is separated from the deck");
            Check(c[g.T(6, 12)] == c[front], "berm beside the abutment stays with the abutment");
            Check(DrawbridgeTopology.FindLanding(g, front, gate, onBridge, t => c[t]) == c[g.T(10, 7)], "landing lies beyond the whole footprint");
            journal.Restore(g);
            Check(g.Directions.SequenceEqual(original), "abutment layout restored exactly");
        }

        private static void LandingUsesCentreThenSides()
        {
            var g = Layout(out var deck, out int front, out int gate);
            var deckSet = new HashSet<int>(deck);
            var comps = new int[Grid.W * Grid.H];
            comps[g.T(10, 7)] = 42;
            Check(DrawbridgeTopology.FindLanding(g, front, gate, deckSet.Contains, t => comps[t]) == 42, "landing is the centre tile beyond the far deck end");
            comps[g.T(10, 7)] = 0; comps[g.T(11, 7)] = 43;
            Check(DrawbridgeTopology.FindLanding(g, front, gate, deckSet.Contains, t => comps[t]) == 43, "side landing used when the centre is not walkable");
            comps[g.T(11, 7)] = 0;
            Check(DrawbridgeTopology.FindLanding(g, front, gate, deckSet.Contains, t => comps[t]) == 0, "no walkable landing keeps the endpoint");
            Check(DrawbridgeTopology.FindLanding(g, front, g.T(11, 13), deckSet.Contains, t => comps[t]) == 0, "diagonal gate offset is rejected");
        }

        private static void LandingRegionsFollowPhysicalEdges()
        {
            var g = new Grid();
            g.Build((x, y) => false);
            int front = g.T(10, 12), gate = g.T(10, 13), deck = g.T(10, 11), farDeck = g.T(10, 10);
            int side = g.T(11, 10), sameRegion = g.T(11, 11), support = g.T(10, 9);
            int blocked = g.T(9, 10), isolated = g.T(13, 10), isolatedExit = g.T(14, 10);
            var bridge = new HashSet<int> { front, deck, farDeck, support, isolated };
            var deckSet = new HashSet<int> { deck, farDeck, isolated };
            var components = new int[Grid.W * Grid.H];
            foreach (int tile in new[] { front, gate, deck, farDeck, isolated }) components[tile] = 11;
            components[side] = components[sameRegion] = 14;
            components[support] = 20;
            components[blocked] = 22;
            components[isolatedExit] = 23;
            var journal = new PathDirectionJournal(Grid.W * Grid.H);
            foreach (var edge in new[] { (front, gate), (front, deck), (deck, farDeck), (farDeck, side),
                (deck, sameRegion), (farDeck, support), (isolated, isolatedExit) })
                DrawbridgeTopology.Link(g, edge.Item1, edge.Item2, true, true, journal);
            DrawbridgeTopology.Link(g, farDeck, blocked, true, false, journal);

            var footprint = new int[25];
            var regions = new int[2];
            var other = new HashSet<int> { gate };
            bool Collect() => DrawbridgeTopology.CollectLandingRegions(g, front, gate, 11, bridge.Contains,
                deckSet.Contains, other.Contains, tile => components[tile], footprint, regions);
            Check(Collect() && regions.SequenceEqual(new[] { 14, 20 }), "finds side and support regions, excluding duplicate, one-way and disconnected exits");
            other.Add(side);
            Check(!Collect(), "a path through a different bridge or gate is ambiguous");
            other.Remove(side);
            DrawbridgeTopology.Link(g, farDeck, blocked, true, true, journal);
            Check(!Collect(), "a third land region exceeds capacity on one side");
            Cut(g, front, deck);
            Check(!Collect(), "an isolated near abutment cannot publish deck regions");
        }

        private static void PortalKeepsEveryRepresentableRegion()
        {
            Check(DrawbridgeTopology.TryFitPortalRegions(new[] { 11, 0 }, new[] { 14, 20 }, 11, out int a, out int b, out int c) &&
                (a, b, c) == (11, 14, 20), "AIV case uses duplicate corridor field for the second landing");
            Check(DrawbridgeTopology.TryFitPortalRegions(new[] { 12, 0 }, new[] { 14, 0 }, 11, out a, out b, out c) &&
                (a, b, c) == (12, 14, 11), "two distinct landings preserve the corridor in C");
            Check(DrawbridgeTopology.TryFitPortalRegions(new[] { 14, 20 }, new[] { 14, 20 }, 11, out a, out b, out c) &&
                (a, b, c) == (14, 20, 11), "two bridges can cover their shared landings in A and B");
            Check(!DrawbridgeTopology.TryFitPortalRegions(new[] { 12, 0 }, new[] { 14, 20 }, 11, out _, out _, out _),
                "a fourth region cannot displace the corridor or an existing side");
            Check(!DrawbridgeTopology.TryFitPortalRegions(new[] { 0, 0 }, new[] { 14, 20 }, 11, out _, out _, out _),
                "an absent aperture cannot take the corridor's place");
            Check(DrawbridgeTopology.TryFitPortalRegions(new[] { 12 }, new[] { 14 }, 11, out a, out b, out c) &&
                (a, b, c) == (12, 14, 11), "single landing spans do not require padding");
            Check(!DrawbridgeTopology.TryFitPortalRegions(Array.Empty<int>(), new[] { 14 }, 11, out _, out _, out _),
                "an empty landing span cannot supply an aperture");
        }
    }
}
