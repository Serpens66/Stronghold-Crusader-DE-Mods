using System;
using System.Collections.Generic;

namespace EngineHarness
{
    public static class FastRouteFieldTests
    {
        private static int assertions;
        private static void Check(bool ok, string message)
        { assertions++; if (!ok) throw new Exception("Fast field: " + message); }

        public static void Run()
        {
            const int width = 17, height = 13, count = width * height;
            int[] dx = { 0, 1, 1, 1, 0, -1, -1, -1 }, dy = { -1, -1, 0, 1, 1, 1, 0, -1 };
            var random = new Random(940613);
            var edges = new bool[count, 8];
            bool Edge(int f, int t, int d, out bool moat, out bool structure)
            { moat = f % 4 == 0; structure = f % 11 == 0; return edges[f, d]; }
            var field = new FastRouteField(width, height, Edge);
            for (int revision = 0; revision < 100; revision++)
            {
                for (int f = 0; f < count; f++) for (int d = 0; d < 8; d++) edges[f, d] = random.Next(4) != 0;
                int target = random.Next(count);
                field.Reset(target);
                for (int start = 0; start < count; start++)
                {
                    // Independent forward BFS for each start; production searches in reverse.
                    var distance = new int[count]; Array.Fill(distance, -1);
                    var queue = new Queue<int>(); queue.Enqueue(start); distance[start] = 0;
                    while (queue.Count > 0 && distance[target] < 0)
                    {
                        int f = queue.Dequeue();
                        for (int d = 0; d < 8; d++)
                        {
                            int nx = f % width + dx[d], ny = f / width + dy[d];
                            if ((uint)nx >= width || (uint)ny >= height || !edges[f, d]) continue;
                            int to = ny * width + nx;
                            if (distance[to] >= 0) continue;
                            distance[to] = distance[f] + 1; queue.Enqueue(to);
                        }
                    }
                    FastRouteStatus before = field.Status(start);
                    Check(field.Advance(start, 0) == before, "zero slice changes no answer");
                    FastRouteStatus result;
                    do
                    {
                        int expanded = field.Expanded;
                        result = field.Advance(start, 1 + start % 7);
                        Check(field.Expanded - expanded <= 1 + start % 7, "slice bound");
                    } while (result == FastRouteStatus.Pending);
                    Check((result == FastRouteStatus.Found) == (distance[target] >= 0), "directed reachability");
                    Check(field.GetPath(start, out var path) == result, "stable result");
                    if (path != null)
                    {
                        Check(path.Length == distance[target] + 1 && path[0] == start && path[path.Length - 1] == target, "unweighted optimum and exact endpoints");
                        for (int i = 1; i < path.Length; i++)
                        {
                            int direction = -1;
                            for (int d = 0; d < 8; d++) if (path[i] % width - path[i - 1] % width == dx[d] && path[i] / width - path[i - 1] / width == dy[d]) direction = d;
                            Check(direction >= 0 && edges[path[i - 1], direction], "original directed edge, not its reverse");
                        }
                    }
                    // GRP-01: the field warmed by every earlier start answers like a cold field for this
                    // start alone, so a shared field cannot make a member's answer depend on the order.
                    var cold = new FastRouteField(width, height, Edge);
                    cold.Reset(target);
                    Check(cold.Advance(start, int.MaxValue) == result && cold.Distance(start) == field.Distance(start),
                        "warm shared field and cold field agree for every start");
                }
                Check(field.Expanded <= count, "whole group shares at most one expansion per tile");
                field.Cancel();
                Check(field.GetPath(target, out _) == FastRouteStatus.Cancelled, "cancel revokes even a ready path");
            }
            bool Open(int f, int t, int d, out bool m, out bool s) { m = s = false; return true; }
            var longField = new FastRouteField(2502, 1, Open); longField.Reset(2501);
            Check(longField.Advance(0, 10) == FastRouteStatus.Pending, "budget exhaustion is not NoRoute");
            Check(longField.Advance(0, 3000) == FastRouteStatus.TooLong, "native buffer boundary is distinct from NoRoute");
            Check(longField.GetPath(0, out var longPath, 3000) == FastRouteStatus.Found && longPath.Length == 2502, "field retains long route evidence");
            longField.Reset(0);
            Check(longField.GetPath(0, out var zero) == FastRouteStatus.Found && zero.Length == 1, "reset and zero-length route");
            var multi = new FastRouteField(9, 1, Open);
            multi.ResetRoots(new[] { 1, 7 });
            Check(multi.FindRoot(8, 8) == -1, "pending multi-root lookup cannot claim a contact");
            Check(multi.Advance(8, 9) == FastRouteStatus.Found && multi.FindRoot(8, 1) == 7 &&
                multi.FindRoot(8, 0) == -1, "lookup returns the reached contact and respects the route limit");
            Check(multi.Advance(0, 9) == FastRouteStatus.Found && multi.FindRoot(0, 1) == 1 &&
                multi.FindRoot(7, 0) == 7, "the same shared field distinguishes its contacts");
            TestBuildingCursorSearch();
            TestBuildingCursorEquivalentToSeparateSearches();
            TestRouteGraphMatchesDijkstra();
            TestRouteGraphObstacleOrders();
            Console.WriteLine($"PASS: {assertions} new Fast field assertions; directed BFS oracle, shared groups, deterministic slices, cancellation and route limits.");
        }

        // WEG-05: with portal edges the field is an exact Dijkstra over integer costs (tile step 1,
        // portal cost >= 1). Independent forward Dijkstra per start on random graphs and portal sets.
        private static void TestRouteGraphMatchesDijkstra()
        {
            const int width = 13, height = 9, count = width * height;
            int[] dx = { 0, 1, 1, 1, 0, -1, -1, -1 }, dy = { -1, -1, 0, 1, 1, 1, 0, -1 };
            var random = new Random(120626);
            var edges = new bool[count, 8];
            bool Edge(int f, int t, int d, out bool moat, out bool structure) { moat = structure = false; return edges[f, d]; }
            var field = new FastRouteField(width, height, Edge);
            for (int revision = 0; revision < 60; revision++)
            {
                for (int f = 0; f < count; f++) for (int d = 0; d < 8; d++) edges[f, d] = random.Next(3) == 0;
                var portals = new List<FastPortalEdge>();
                for (int i = 0; i < 6; i++) portals.Add(new FastPortalEdge(random.Next(count), random.Next(count), 1 + random.Next(20), i + 1));
                var set = new FastPortalEdges(portals);
                int target = random.Next(count);
                field.UsePortals(set); field.Reset(target);
                for (int start = 0; start < count; start++)
                {
                    var distance = new int[count]; Array.Fill(distance, int.MaxValue); distance[start] = 0;
                    var done = new bool[count];
                    while (true)
                    {
                        int node = -1;
                        for (int i = 0; i < count; i++) if (!done[i] && distance[i] != int.MaxValue && (node < 0 || distance[i] < distance[node])) node = i;
                        if (node < 0) break;
                        done[node] = true;
                        for (int d = 0; d < 8; d++)
                        {
                            int nx = node % width + dx[d], ny = node / width + dy[d];
                            if ((uint)nx >= width || (uint)ny >= height || !edges[node, d]) continue;
                            distance[ny * width + nx] = Math.Min(distance[ny * width + nx], distance[node] + 1);
                        }
                        foreach (var portal in portals)
                            if (portal.From == node) distance[portal.To] = Math.Min(distance[portal.To], distance[node] + portal.Cost);
                    }
                    FastRouteStatus status = field.Advance(start, int.MaxValue, int.MaxValue);
                    bool reachable = distance[target] != int.MaxValue;
                    Check(reachable == (status == FastRouteStatus.Found), $"portal field reachability equals Dijkstra (revision {revision}, start {start})");
                    if (!reachable) continue;
                    Check(field.Distance(start) == distance[target], $"portal field distance equals Dijkstra: {field.Distance(start)} vs {distance[target]}");
                    // The chain is a real route: tile steps on edges, portal hops on portal edges, ending at the target.
                    Check(field.GetPath(start, out int[] path, int.MaxValue) == FastRouteStatus.Found && path[0] == start && path[path.Length - 1] == target,
                        "portal field path runs from the start to the target");
                }
            }
        }

        // WEG-05 order independence by construction: one corridor per obstacle sequence. The executor
        // below is the production contract in miniature: take the first stage (WriteStage up to the first
        // portal), climb, and ask the SAME field again from the landing tile, without any chain state.
        // The identical code handles every order; only the terrain differs between the cases.
        private static void TestRouteGraphObstacleOrders()
        {
            var cases = new (string Name, string Obstacles)[] {
                ("dry", ""), ("moat only", "M"), ("moat -> ladder", "ML"), ("ladder -> moat (crest -> island)", "LM"),
                ("moat -> ladder -> moat", "MLM"), ("ladder -> ladder", "LL"), ("gate + moat", "GM"), ("moat + gate", "MG"),
                ("ladder -> gate -> moat -> ladder", "LGML") };
            foreach (var (name, obstacles) in cases)
            {
                int width = 2 + obstacles.Length * 4 + 3, height = 3, y = 1;
                var kind = new char[width];
                for (int x = 0; x < width; x++) kind[x] = 'g';
                var portals = new List<FastPortalEdge>();
                int cursor = 2, id = 0;
                foreach (char obstacle in obstacles)
                {
                    cursor += 2;
                    if (obstacle == 'M') kind[cursor] = 'm';
                    else if (obstacle == 'G') kind[cursor] = 'd'; // open own gate: a dry aperture
                    else
                    {
                        kind[cursor] = 'w'; // wall: no tile edge; a ladder joins its neighbours in both directions
                        portals.Add(new FastPortalEdge(y * width + cursor - 1, y * width + cursor + 1, 8, ++id));
                        portals.Add(new FastPortalEdge(y * width + cursor + 1, y * width + cursor - 1, 8, id));
                    }
                    cursor += 2;
                }
                bool Passable(int node, bool friendly) => node / width == y &&
                    (kind[node % width] == 'g' || kind[node % width] == 'd' || friendly && kind[node % width] == 'm');
                bool Friendly(int f, int t, int d, out bool moat, out bool structure)
                { structure = false; moat = kind[f % width] == 'm' || kind[t % width] == 'm'; return Passable(f, true) && Passable(t, true); }
                bool Ground(int f, int t, int d, out bool moat, out bool structure)
                { structure = false; moat = false; return Passable(f, false) && Passable(t, false); }
                int start = y * width + 1, target = y * width + width - 2;
                int ladders = obstacles.Split('L').Length - 1;
                bool hasMoat = obstacles.Contains('M');
                foreach (bool forward in new[] { true, false })
                {
                    int from = forward ? start : target, to = forward ? target : start;
                    var field = new FastRouteField(width, height, Friendly);
                    field.UsePortals(new FastPortalEdges(portals)); field.Reset(to);
                    int node = from, stages = 0, wetStages = 0;
                    while (true)
                    {
                        Check(field.Advance(node, int.MaxValue) == FastRouteStatus.Found, $"{name}: route from every landing tile ({(forward ? "forward" : "back")})");
                        var bytes = new byte[64];
                        Check(field.WriteStage(node, bytes, out int steps, out bool portal, out FastPortalEdge edge) == FastRouteStatus.Found,
                            $"{name}: first stage is writable");
                        int x = node % width; bool wet = false;
                        for (int i = 0; i < steps; i++) { x += FastRouteField.Dx[(bytes[i >> 1] >> ((i & 1) * 4)) & 15]; wet |= kind[x] == 'm'; }
                        stages++; if (wet) wetStages++;
                        if (!portal) { Check(y * width + x == to, $"{name}: the last stage ends on the target"); break; }
                        Check(y * width + x == edge.From && kind[(edge.From + edge.To) / 2 % width] == 'w', $"{name}: a stage ends at a ladder entry");
                        node = edge.To; // landing; the replan asks the same field again
                    }
                    Check(stages == ladders + 1, $"{name}: one stage per ladder plus the last ({stages})");
                    Check(hasMoat == (wetStages > 0), $"{name}: moat edges appear exactly in the stages crossing a moat");
                    // A unit the graph gives no ladder edge (enemy ladder owner, knight class): no route over a wall.
                    var noLadder = new FastRouteField(width, height, Friendly); noLadder.Reset(to);
                    Check((noLadder.Advance(from, int.MaxValue) == FastRouteStatus.Found) == (ladders == 0),
                        $"{name}: without ladder edges only wall-free corridors are reachable");
                    // A unit that may not cross moats (ground key): ladders yes, moat no.
                    var ground = new FastRouteField(width, height, Ground);
                    ground.UsePortals(new FastPortalEdges(portals)); ground.Reset(to);
                    Check((ground.Advance(from, int.MaxValue) == FastRouteStatus.Found) == !hasMoat,
                        $"{name}: the ground graph keeps ladder edges and refuses moat edges");
                }
            }
            // Load: of two ladders over one wall the field takes the cheaper edge (participants raise the cost).
            {
                const int width = 9, height = 5;
                bool Edge(int f, int t, int d, out bool moat, out bool structure)
                { moat = structure = false; return f % width != 4 && t % width != 4; }
                var field = new FastRouteField(width, height, Edge);
                field.UsePortals(new FastPortalEdges(new[] {
                    new FastPortalEdge(1 * width + 3, 1 * width + 5, 8 + 8 * 3, 1), new FastPortalEdge(3 * width + 3, 3 * width + 5, 8, 2) }));
                field.Reset(1 * width + 7);
                Check(field.Advance(1 * width + 1, int.MaxValue) == FastRouteStatus.Found &&
                    field.StageLength(1 * width + 1, out bool portal, out FastPortalEdge chosen) >= 0 && portal && chosen.Id == 2,
                    "the loaded ladder (3 participants) loses against the free one two rows away");
            }
        }

        private static void TestBuildingCursorEquivalentToSeparateSearches()
        {
            const int width = 8, height = 7, count = width * height;
            var random = new Random(71524);
            var groundEdges = new bool[count, 8];
            var friendlyEdges = new bool[count, 8];
            bool Ground(int from, int to, int direction, out bool moat, out bool structure)
            { moat = structure = false; return groundEdges[from, direction]; }
            bool Friendly(int from, int to, int direction, out bool moat, out bool structure)
            { moat = true; structure = false; return friendlyEdges[from, direction]; }
            var preview = new BuildingCursorSearch(width, height, Ground, Friendly);
            var ground = new FastRouteField(width, height, Ground);
            var friendly = new FastRouteField(width, height, Friendly);
            for (int revision = 1; revision <= 80; revision++)
            {
                for (int node = 0; node < count; node++)
                    for (int direction = 0; direction < 8; direction++)
                    {
                        groundEdges[node, direction] = random.Next(5) == 0;
                        friendlyEdges[node, direction] = random.Next(4) == 0;
                    }
                int[] roots = { random.Next(count), random.Next(count), random.Next(count) };
                preview.Reset(roots);
                for (int start = 0; start < count; start++)
                {
                    int groundDistance = int.MaxValue, friendlyDistance = int.MaxValue;
                    foreach (int candidate in roots)
                    {
                        ground.Reset(candidate);
                        if (ground.Advance(start, count, int.MaxValue) == FastRouteStatus.Found)
                            groundDistance = Math.Min(groundDistance, ground.Distance(start));
                        friendly.Reset(candidate);
                        if (friendly.Advance(start, count, 2000) == FastRouteStatus.Found)
                            friendlyDistance = Math.Min(friendlyDistance, friendly.Distance(start));
                    }
                    FastRouteStatus result = preview.Probe(start, revision, false, true, out bool wet, out int distance);
                    bool expectedWet = groundDistance == int.MaxValue && friendlyDistance < int.MaxValue;
                    int expectedDistance = expectedWet ? friendlyDistance : groundDistance;
                    Check(result == (expectedDistance == int.MaxValue ? FastRouteStatus.NoRoute : FastRouteStatus.Found) &&
                        wet == expectedWet && distance == expectedDistance,
                        "multi-root preview has the same directed witnesses as exact single-candidate fields");
                }
            }
        }

        private static void TestBuildingCursorSearch()
        {
            bool Forward(int from, int to, int direction, out bool moat, out bool structure)
            { moat = structure = false; return to == from + 1; }

            bool NoGround(int from, int to, int direction, out bool moat, out bool structure)
            { moat = structure = false; return false; }
            bool WetForward(int from, int to, int direction, out bool moat, out bool structure)
            { moat = true; structure = false; return to == from + 1; }

            var search = new BuildingCursorSearch(10000, 1, Forward, Forward);
            search.Reset(new[] { 9999, 9998 });
            Check(search.Probe(0, 1, false, false, out _, out _) == FastRouteStatus.Pending &&
                search.Expanded == 8192, "building preview has one bounded budget across both policies");
            Check(search.Probe(1, 1, false, false, out _, out _) == FastRouteStatus.Pending &&
                search.Expanded == 8192, "another member in the same run gets no extra budget");
            Check(search.Probe(0, 1, true, false, out bool wet, out int distance) == FastRouteStatus.Found &&
                !wet && distance == 9998, "release finishes pending search and sees the nearest directed root");
            search.Reset(new[] { 9999 });
            Check(search.Probe(0, 1, false, false, out _, out _) == FastRouteStatus.Pending &&
                search.Expanded == 0, "changing a root cannot replenish the current run budget");
            Check(search.Probe(0, 2, false, false, out _, out _) == FastRouteStatus.Pending &&
                search.Expanded == 8192, "next engine run resumes the building preview budget");
            Check(search.Probe(0, 3, false, false, out wet, out distance) == FastRouteStatus.Found &&
                !wet && distance == 9999, "later run finishes retained frontier without restarting");

            var separated = new BuildingCursorSearch(3000, 1, NoGround, WetForward);
            separated.Reset(new[] { 2999, 2000 });
            Check(separated.Probe(0, 1, false, true, out wet, out distance) == FastRouteStatus.Found &&
                wet && distance == 2000, "friendly route can use one of several roots at the length boundary");
            Check(separated.Probe(2001, 1, false, true, out wet, out distance) == FastRouteStatus.Found &&
                wet && distance == 998, "a root behind the unit does not confer reverse reachability");
            separated.Reset(new[] { 2999 });
            Check(separated.Probe(0, 2, false, true, out _, out _) == FastRouteStatus.TooLong,
                "friendly route retains the original length limit");
            separated.Reset(new[] { 0 });
            Check(separated.Probe(2999, 3, false, true, out _, out _) == FastRouteStatus.NoRoute,
                "a fully explored directed query can reject");

            const int wideRoot = 9999, moatStart = 19999;
            bool AcrossMoat(int from, int to, int direction, out bool moat, out bool structure)
            {
                moat = from == moatStart && to == wideRoot;
                structure = false;
                return moat || (from < wideRoot && to == from + 1);
            }
            var wideGround = new BuildingCursorSearch(10000, 2, Forward, AcrossMoat);
            wideGround.Reset(new[] { wideRoot });
            Check(wideGround.Probe(moatStart, 1, false, true, out wet, out distance) == FastRouteStatus.Found &&
                wet && distance == 1 && wideGround.Expanded < 8192,
                "the first hover finds a nearby legal wet route while the large dry exterior is still pending");
            int settled = wideGround.Expanded;
            Check(wideGround.Probe(moatStart, 2, false, true, out wet, out distance) == FastRouteStatus.Found &&
                wet && distance == 1 && wideGround.Expanded == settled, "stationary hover reuses the actual wet witness");
            Check(wideGround.Probe(moatStart, 2, false, false, out wet, out _) == FastRouteStatus.NoRoute && !wet,
                "a non-digger at the same start cannot use the retained wet witness");
        }
    }
}
