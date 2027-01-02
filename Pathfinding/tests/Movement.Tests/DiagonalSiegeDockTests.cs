using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Pathfinding.UnitCommands;

namespace Pathfinding.Movement.Tests
{
    // Model of the diagonal siege-tower dock (DiagonalSiegeDockPolicy) against the FBCB9319 rules of 0x181E30.
    internal static class DiagonalSiegeDockTests
    {
        private sealed class Map : DiagonalSiegeDockPolicy.ITiles
        {
            internal readonly Dictionary<(int, int), uint> flags = new Dictionary<(int, int), uint>();
            internal readonly Dictionary<(int, int), int> buildings = new Dictionary<(int, int), int>();
            internal readonly Dictionary<int, int> types = new Dictionary<int, int>();
            internal readonly HashSet<(int, int)> inactive = new HashSet<(int, int)>();
            internal readonly HashSet<(int, int)> unreachable = new HashSet<(int, int)>();
            internal readonly List<(int, int)> reachabilityAsked = new List<(int, int)>();
            public bool IsInside(int x, int y) => x >= 0 && y >= 0 && x < 800 && y < 800;
            public bool IsActive(int x, int y) => !inactive.Contains((x, y));
            public uint Flags(int x, int y) => flags.TryGetValue((x, y), out uint f) ? f : 0;
            public int BuildingId(int x, int y) => buildings.TryGetValue((x, y), out int b) ? b : 0;
            public int BuildingType(int id) => types.TryGetValue(id, out int t) ? t : 0;
            public bool IsReachable(int x, int y) { reachabilityAsked.Add((x, y)); return !unreachable.Contains((x, y)); }
            // Diagonal wall through (x0,y0) along (+1,-1), the screen-horizontal wall of the report.
            internal Map DiagonalWall(int x0, int y0, int length)
            {
                for (int k = -length; k <= length; k++) flags[(x0 + k, y0 - k)] = DiagonalSiegeDockPolicy.WallFlag;
                return this;
            }
        }

        internal static void Run(Action<bool, string> check, string projectDirectory)
        {
            var map = new Map().DiagonalWall(100, 100, 5);
            bool ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out int x, out int y);
            check(ok && x == 102 && y == 102, "diagonal wall: nearest free diagonal dock in front (SE)");
            check(map.reachabilityAsked.Count == 2 && map.reachabilityAsked[0] == (102, 102) &&
                map.reachabilityAsked[1] == (98, 98), "diagonal dock: reachability asked only for the two candidates on the wall's sides, in fixed order");
            var open = new Map();
            check(!DiagonalSiegeDockPolicy.TryChoose(open, 100, 100, 110, 110, out _, out _) && open.reachabilityAsked.Count == 0,
                "no diagonal wall (AI tower asking with tile 0): no reachability query");

            map = new Map().DiagonalWall(100, 100, 5);
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 90, 90, out x, out y);
            check(ok && x == 98 && y == 98, "diagonal wall: other side chooses NW dock");

            map = new Map().DiagonalWall(100, 100, 5);
            map.buildings[(103, 103)] = 7; map.types[7] = 0x20;
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out x, out y);
            check(ok && x == 98 && y == 98, "diagonal dock: building in the 3x3 footprint rejects the candidate");

            map = new Map().DiagonalWall(100, 100, 5);
            map.buildings[(103, 103)] = 7; map.types[7] = DiagonalSiegeDockPolicy.PassableFootprintBuildingType;
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out x, out y);
            check(ok && x == 102 && y == 102, "diagonal dock: building type 0x43 stays passable as in Vanilla");

            map = new Map().DiagonalWall(100, 100, 5);
            map.flags[(101, 101)] = 0x10;
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out x, out y);
            check(ok && x == 98 && y == 98, "diagonal dock: blocking mask 0x4A5014B1 rejects the footprint");

            map = new Map().DiagonalWall(100, 100, 5);
            map.flags[(101, 101)] = 0x10; map.inactive.Add((101, 101));
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out x, out y);
            check(ok && x == 98 && y == 98, "diagonal extension must never write an inactive cell");

            map = new Map().DiagonalWall(100, 100, 5);
            map.unreachable.Add((102, 102));
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out x, out y);
            check(ok && x == 98 && y == 98, "diagonal dock: unreachable candidate is excluded");

            map = new Map().DiagonalWall(100, 100, 5);
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 100, 100, out x, out y);
            check(ok && x == 102 && y == 102, "diagonal dock: equal distance keeps the first candidate (strict <)");

            map = new Map();
            for (int k = -5; k <= 5; k++) map.flags[(100 + k, 100)] = DiagonalSiegeDockPolicy.WallFlag;
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 100, 110, out _, out _);
            check(!ok, "axis wall: no diagonal dock (Vanilla's own axis docks stay responsible)");

            map = new Map();
            map.flags[(100, 100)] = DiagonalSiegeDockPolicy.WallFlag;
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out _, out _);
            check(!ok, "single wall tile: no diagonal dock");

            // Deck geometry for all four diagonal docks: two tiles outside the 3x3 square, each axis-adjacent to
            // exactly two wall tiles, together touching exactly T(-1)..T(1) (the wall under the bridge), and both
            // axis-adjacent to the square's corner.
            for (int i = 0; i < 4; i++)
            {
                int dx = DiagonalSiegeDockPolicy.DockDx[i], dy = DiagonalSiegeDockPolicy.DockDy[i];
                var deck = new List<(int X, int Y)>(DiagonalSiegeDockPolicy.DeckTiles(100, 100, 100 + dx, 100 + dy));
                var contact = new HashSet<(int, int)>(DiagonalSiegeDockPolicy.ContactTiles(100, 100, 100 + dx, 100 + dy));
                var touched = new HashSet<(int, int)>();
                bool axisPairs = true, outside = true;
                foreach (var t in deck)
                {
                    outside &= Math.Max(Math.Abs(t.X - (100 + dx)), Math.Abs(t.Y - (100 + dy))) > 1;
                    int pairs = 0;
                    foreach (var c in contact)
                        if (Math.Abs(c.Item1 - t.X) + Math.Abs(c.Item2 - t.Y) == 1) { pairs++; touched.Add(c); }
                    axisPairs &= pairs == 2;
                }
                var corner = (X: 100 + Math.Sign(dx), Y: 100 + Math.Sign(dy));
                int linked = deck.Count(t => Math.Abs(t.X - corner.X) + Math.Abs(t.Y - corner.Y) == 1);
                check(deck.Count == 2 && contact.Count == 3 && outside && axisPairs && touched.SetEquals(contact) && linked == 2 &&
                    contact.Contains((100, 100)), $"diagonal dock {dx},{dy}: deck reaches exactly the three wall tiles under the bridge");
            }

            // Behind direction of every deck tile is the wall side -n, also at the ambiguous deck ends.
            for (int i = 0; i < 4; i++)
            {
                int dx = DiagonalSiegeDockPolicy.DockDx[i], dy = DiagonalSiegeDockPolicy.DockDy[i];
                var deck = new HashSet<(int, int)>(DiagonalSiegeDockPolicy.DeckTiles(100, 100, 100 + dx, 100 + dy)
                    .Select(t => (t.X - (100 + dx), t.Y - (100 + dy))));
                bool all = true;
                foreach (var (fx, fy) in deck)
                    all &= DiagonalSiegeDockPolicy.TryGetDeckBehind(fx, fy, (ox, oy) => deck.Contains((ox, oy)), out int bx, out int by) &&
                        bx == -Math.Sign(dx) && by == -Math.Sign(dy);
                check(all, $"diagonal dock {dx},{dy}: deck edge correction points behind the contact row");
            }

            map = new Map().DiagonalWall(100, 100, 5);
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out x, out y);
            var seDeck = new List<(int X, int Y)>(DiagonalSiegeDockPolicy.DeckTiles(100, 100, 102, 102));
            check(ok && seDeck.SequenceEqual(new[] { (100, 101), (101, 100) }), "SE dock deck tiles in front of the corner");

            // Crenel row in front of the wall (cardinally supported): attacking the wall behind puts the deck on the
            // crenels, so that candidate fails like an axis footprint overlapping a crenel row; the crenel itself docks.
            map = new Map().DiagonalWall(100, 100, 5);
            for (int k = -5; k <= 5; k++) map.flags[(101 + k, 100 - k)] = DiagonalSiegeDockPolicy.WallFlag | 0x200;
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out x, out y);
            check(ok && x == 98 && y == 98, "wall behind crenels: front dock rejected, the free back side docks");
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 101, 100, 110, 110, out x, out y);
            check(ok && x == 103 && y == 102, "crenel row: dock in front of the crenels");

            map = new Map().DiagonalWall(100, 100, 5);
            map.buildings[(100, 101)] = 9; map.types[9] = 0x20;
            ok = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, 110, 110, out x, out y);
            check(ok && x == 98 && y == 98, "a blocked deck tile rejects the candidate");

            for (int direction = 0; direction < 4; direction++)
            {
                int sx = Math.Sign(DiagonalSiegeDockPolicy.DockDx[direction]);
                int sy = Math.Sign(DiagonalSiegeDockPolicy.DockDy[direction]);
                int cx = 100 + 2 * sx, cy = 100 + 2 * sy;
                map = new Map();
                for (int mask = 0; mask < 8; mask++)
                {
                    for (int j = -1; j <= 1; j++)
                        map.flags[(100 + j * sx, 100 - j * sy)] = DiagonalSiegeDockPolicy.WallFlag |
                            ((mask & (1 << (j + 1))) == 0 ? 0u : DiagonalSiegeDockPolicy.HighCrenel);
                    bool planned = DiagonalSiegeDockPolicy.CanPlanSide(map, 100, 100, sx, sy);
                    bool live = DiagonalSiegeDockPolicy.TryChoose(map, 100, 100, cx, cy, out x, out y);
                    check(planned == (mask != 7) && planned == live && (!live || (x == cx && y == cy)),
                        $"dock {direction}, exit pattern {mask}: plan and deployment agree");
                }
                map.flags[(100, 100)] = DiagonalSiegeDockPolicy.WallFlag;
                map.unreachable.Add((cx, cy));
                check(!DiagonalSiegeDockPolicy.CanPlanSide(map, 100, 100, sx, sy) &&
                    DiagonalSiegeDockPolicy.CanPlanSide(map, 100, 100, -sx, -sy), "opposite dock cannot admit this approach");
                map.unreachable.Clear();
                map.inactive.Add((100 + sx, 100));
                check(!DiagonalSiegeDockPolicy.CanPlanSide(map, 100, 100, sx, sy), "inactive bridge panel");
                map.inactive.Clear();
                map.buildings[(100, 100 + sy)] = 9;
                map.types[9] = 0x20;
                check(!DiagonalSiegeDockPolicy.CanPlanSide(map, 100, 100, sx, sy), "blocked bridge panel");
                map.buildings.Clear();
                check(DiagonalSiegeDockPolicy.CanPlanSide(map, 100, 100, sx, sy), "free again without timeout");
                map.flags.Remove((100, 100));
                check(!DiagonalSiegeDockPolicy.CanPlanSide(map, 100, 100, sx, sy), "destroyed wall centre");
            }

            string source = File.ReadAllText(Path.Combine(projectDirectory, "src", "UnitCommands", "Siege", "DiagonalSiegeTowerDock.cs"));
            check(source.Contains("int native = siegeTowerDockDetour.Original(unitManager, unitId, wallTile);") &&
                source.Contains("if (native != 0 || !DiagonalSiegeTowerDockingEnabled) return native;"),
                "diagonal dock: Vanilla runs first and its answer is kept unless it found nothing and the option is on");
        }
    }
}
