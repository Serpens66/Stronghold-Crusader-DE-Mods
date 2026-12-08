using System;
using System.Collections.Generic;

namespace BugfixesAndQoL.AreaConstruction
{
    internal static class StorageGrid
    {
        internal static void Fill(List<Tile> result, Tile start, Tile end, int width, int height, int mapSize)
        {
            result.Clear();
            if (width <= 0 || height <= 0 || mapSize <= 0 ||
                (uint)start.X >= (uint)mapSize || (uint)start.Y >= (uint)mapSize)
                return;

            Tile delta = AreaGrid.ClampedDelta(start, end, mapSize);
            int columns = Math.Abs(delta.X) / width;
            int rows = Math.Abs(delta.Y) / height;
            int stepX = delta.X < 0 ? -width : width;
            int stepY = delta.Y < 0 ? -height : height;
            for (int y = 0; y <= rows; y++)
                for (int x = 0; x <= columns; x++)
                    result.Add(new Tile(start.X + x * stepX, start.Y + y * stepY));
        }

        // Eligibility can reserve budget. Visit each site once, and only once it has
        // an eligible cardinal neighbor. The sole exception is the Vanilla-valid anchor.
        internal static void CollectConnected(IReadOnlyList<Tile> candidates, int width, int height,
            Func<Tile, Tile?, bool> isEligible, List<Tile> accepted, HashSet<Tile> unvisited = null)
        {
            accepted.Clear();
            if (candidates.Count == 0 || width <= 0 || height <= 0 || !isEligible(candidates[0], null))
                return;

            unvisited = unvisited ?? new HashSet<Tile>();
            unvisited.Clear();
            for (int index = 1; index < candidates.Count; index++)
                unvisited.Add(candidates[index]);

            accepted.Add(candidates[0]);
            for (int index = 0; index < accepted.Count; index++)
            {
                Tile current = accepted[index];
                Visit(new Tile(current.X + width, current.Y), current);
                Visit(new Tile(current.X, current.Y + height), current);
                Visit(new Tile(current.X - width, current.Y), current);
                Visit(new Tile(current.X, current.Y - height), current);
            }
            unvisited.Clear();

            void Visit(Tile candidate, Tile neighbor)
            {
                if (unvisited.Remove(candidate) && isEligible(candidate, neighbor))
                    accepted.Add(candidate);
            }
        }
    }
}
