using System;
using System.Collections.Generic;

namespace BugfixesAndQoL.AreaConstruction
{
    internal readonly struct Tile : IEquatable<Tile>
    {
        internal Tile(int x, int y) { X = x; Y = y; }

        internal int X { get; }
        internal int Y { get; }

        public bool Equals(Tile other) => X == other.X && Y == other.Y;
        public override bool Equals(object other) => other is Tile tile && Equals(tile);
        public override int GetHashCode() => unchecked(X * 397 ^ Y);
    }

    internal static class AreaGrid
    {
        // Tile coordinates denote the same footprint reference for all candidates.
        // Enumeration is nearest block first, independent of the final drag extent.
        internal static void Fill(List<Tile> result, Tile start, Tile end, int width, int height, int mapSize,
            bool spaceEveryPlacement = false)
        {
            result.Clear();
            if (width <= 0 || height <= 0 || mapSize <= 0 || !Inside(start, mapSize))
                return;

            Tile delta = ClampedDelta(start, end, mapSize);
            int blockSize = spaceEveryPlacement ? 1 : 2;
            // An axis that has not reached another footprint stays at its anchor.
            int columns = LastIndex(delta.X, width, blockSize);
            int rows = LastIndex(delta.Y, height, blockSize);
            int directionX = delta.X < 0 ? -1 : 1;
            int directionY = delta.Y < 0 ? -1 : 1;
            int blocksX = columns / blockSize;
            int blocksY = rows / blockSize;

            for (int ring = 0; ring <= Math.Max(blocksX, blocksY); ring++)
            {
                if (ring <= blocksY)
                {
                    for (int blockX = 0; blockX <= Math.Min(ring, blocksX); blockX++)
                        AddBlock(blockX, ring);
                }

                if (ring <= blocksX)
                {
                    for (int blockY = 0; blockY < Math.Min(ring, blocksY + 1); blockY++)
                        AddBlock(ring, blockY);
                }
            }

            void AddBlock(int blockX, int blockY)
            {
                int firstX = blockX * blockSize;
                int firstY = blockY * blockSize;
                for (int y = firstY; y <= Math.Min(rows, firstY + blockSize - 1); y++)
                {
                    for (int x = firstX; x <= Math.Min(columns, firstX + blockSize - 1); x++)
                        result.Add(new Tile(
                            start.X + directionX * (x * width + x / blockSize),
                            start.Y + directionY * (y * height + y / blockSize)));
                }
            }
        }

        internal static Tile ClampedDelta(Tile start, Tile end, int mapSize) => new Tile(
            Math.Max(0, Math.Min(end.X, mapSize - 1)) - start.X,
            Math.Max(0, Math.Min(end.Y, mapSize - 1)) - start.Y);

        private static int LastIndex(int delta, int size, int blockSize)
        {
            int distance = Math.Abs(delta);
            long stride = (long)blockSize * size + 1;
            return (int)(distance / stride) * blockSize + Math.Min(blockSize - 1, (int)(distance % stride) / size);
        }

        private static bool Inside(Tile tile, int mapSize) =>
            (uint)tile.X < (uint)mapSize && (uint)tile.Y < (uint)mapSize;
    }
}
