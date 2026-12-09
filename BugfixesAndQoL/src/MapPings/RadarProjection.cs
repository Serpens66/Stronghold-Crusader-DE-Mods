using System;

namespace BugfixesAndQoL.MapPings
{
    internal readonly struct PingPoint
    {
        internal readonly double X, Y;
        internal PingPoint(double x, double y) { X = x; Y = y; }
        public static PingPoint operator -(PingPoint a, PingPoint b) => new PingPoint(a.X - b.X, a.Y - b.Y);
        public static PingPoint operator +(PingPoint a, PingPoint b) => new PingPoint(a.X + b.X, a.Y + b.Y);
        public static PingPoint operator *(PingPoint a, double s) => new PingPoint(a.X * s, a.Y * s);
    }

    internal readonly struct RadarProjection
    {
        private readonly PingPoint origin, pixelOrigin, horizontal, vertical;
        private readonly double determinant;
        private readonly int width, height;

        private RadarProjection(PingPoint origin, PingPoint pixelOrigin, PingPoint horizontal, PingPoint vertical,
            double determinant, int width, int height)
        {
            this.origin = origin;
            this.pixelOrigin = pixelOrigin;
            this.horizontal = horizontal;
            this.vertical = vertical;
            this.determinant = determinant;
            this.width = width;
            this.height = height;
        }

        internal static bool TryFit(PingPoint a, PingPoint b, PingPoint c, int left, int top, int across,
            int down, int width, int height, out RadarProjection projection)
        {
            projection = default;
            if (across <= 0 || down <= 0 || width <= 0 || height <= 0) return false;
            PingPoint h = (b - a) * (1.0 / across);
            PingPoint v = (c - a) * (1.0 / down);
            double determinant = Cross(h, v);
            // A valid radar table walks an isometric grid in all view rotations.
            if (!(Math.Abs(determinant) >= 0.1 && Math.Abs(determinant) <= 2)) return false;
            projection = new RadarProjection(a, new PingPoint(left, top), h, v, determinant, width, height);
            return true;
        }

        internal bool TryAlignPixelCenters(PingPoint oddRowTile, int pairLeft, int row, out RadarProjection aligned)
        {
            aligned = default;
            PingPoint predicted = Pixel(oddRowTile.X, oddRowTile.Y);
            double offset = predicted.X - (pairLeft + 1);
            // The native renderer offsets every other row by one pixel. An odd-row
            // sample tells us whether the three even-row anchors needed that offset.
            if (Math.Abs(predicted.Y - row) > 0.01 || Math.Abs(Math.Abs(offset) - 1) > 0.01) return false;
            aligned = new RadarProjection(origin, pixelOrigin + new PingPoint(offset < 0 ? 1 : 0, 0.5),
                horizontal, vertical, determinant, width, height);
            return true;
        }

        internal PingPoint Pixel(double x, double y)
        {
            PingPoint offset = new PingPoint(x, y) - origin;
            return pixelOrigin + new PingPoint(Cross(offset, vertical), Cross(horizontal, offset)) * (1 / determinant);
        }

        internal PingPoint Normalized(double x, double y)
        {
            PingPoint pixel = Pixel(x, y);
            return new PingPoint(pixel.X / width, pixel.Y / height);
        }

        internal bool TryTile(double u, double v, out int x, out int y)
        {
            x = y = 0;
            if (!(u >= 0 && u < 1 && v >= 0 && v < 1) || width < 2 || height < 1) return false;
            int row = (int)(v * height);
            int shift = (((int)pixelOrigin.X - 1) ^ row) & 1;
            // Alternating rows start one pixel later. Vanilla draws the first
            // tile into the spare edge pixel and clips the last pair.
            int pair = Math.Max(0, (int)Math.Floor((u * width - shift) / 2));
            var pixel = new PingPoint(2 * pair + shift + 1, row + 0.5);
            PingPoint offset = pixel - pixelOrigin;
            PingPoint tile = origin + horizontal * offset.X + vertical * offset.Y;
            x = (int)Math.Round(tile.X);
            y = (int)Math.Round(tile.Y);
            return Math.Abs(tile.X - x) < 0.01 && Math.Abs(tile.Y - y) < 0.01;
        }

        private static double Cross(PingPoint a, PingPoint b) => a.X * b.Y - a.Y * b.X;

        internal static double EdgeOpacity(PingPoint center, double width, double height)
        {
            double distance = Math.Min(Math.Min(center.X, width - center.X), Math.Min(center.Y, height - center.Y));
            double blend = Math.Max(0, Math.Min(1, (4 - distance) / 8));
            return blend * blend * (3 - 2 * blend);
        }

        internal static PingPoint Edge(PingPoint center, double width, double height)
        {
            var middle = new PingPoint(width / 2, height / 2);
            PingPoint direction = center - middle;
            double scale = Math.Max(Math.Abs(direction.X) / middle.X, Math.Abs(direction.Y) / middle.Y);
            return scale > 0 ? middle + direction * (1 / scale) : middle;
        }
    }
}
