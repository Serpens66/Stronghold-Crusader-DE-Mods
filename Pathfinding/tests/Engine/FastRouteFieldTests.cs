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
            Console.WriteLine($"PASS: {assertions} new Fast field assertions; directed BFS oracle, shared groups, deterministic slices, cancellation and route limits.");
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
