using APIShared.Presentation;
using BepInEx.Logging;
using SHCDESE.API;

namespace BugfixesAndQoL.MapPings
{
    // Unity-only projection cache. The shared radar service owns the native tile samples and the
    // corresponding image through the actual texture upload.
    internal static class RadarCapture
    {
        private const int PackedTileCount = 320800;
        private static long sequence;
        private static bool hasProjection;
        private static RadarProjection cached;
        private static RadarRefreshRegistration observation;
        private static bool demand;
        internal static bool Demand
        {
            get => demand;
            set
            {
                if (demand == value) return;
                demand = value;
                observation?.SetProjectionObservation(value);
            }
        }

        internal static void Install(ManualLogSource log)
        {
            if (!RadarPresentation.TryRegister(BugfixesAndQoLPlugin.PluginGuid, "map-pings-projection", out observation, out string reason))
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/MapPings/RadarCapture", "PING_RADAR_UNAVAILABLE " + reason);
        }

        internal static bool TryGet(out RadarProjection projection)
        {
            projection = default;
            if (!Demand || !RadarPresentation.TryGetDisplayedProjection(out var frame)) return false;
            if (sequence != frame.Sequence)
            {
                sequence = frame.Sequence;
                hasProjection = TryFit(frame, out cached);
            }
            projection = cached;
            return hasProjection;
        }

        private static unsafe bool TryFit(RadarProjectionSamples frame, out RadarProjection projection)
        {
            projection = default;
            var tiles = GameTileManagerAPI.Instance;
            if (tiles == null || tiles.MapColumnLookupTable == null || tiles.MapRowLookupTable == null) return false;
            int width = frame.Width;
            int left = width / 8 * 2, right = width * 3 / 8 * 2;
            int top = width / 4 & ~1, bottom = width * 3 / 4 & ~1;
            if (!TryPoint(frame.TopLeft, tiles, out PingPoint a) || !TryPoint(frame.TopRight, tiles, out PingPoint b) ||
                !TryPoint(frame.BottomLeft, tiles, out PingPoint c) || !TryPoint(frame.BottomRight, tiles, out PingPoint d) ||
                !TryPoint(frame.OddRowCenter, tiles, out PingPoint oddRowTile) ||
                !RadarProjection.TryFit(a, b, c, left + 1, top, right - left, bottom - top, width, width, out var fitted))
                return false;
            PingPoint bottomRight = fitted.Pixel(d.X, d.Y);
            return System.Math.Abs(bottomRight.X - (right + 1)) <= 0.01 && System.Math.Abs(bottomRight.Y - bottom) <= 0.01 &&
                fitted.TryAlignPixelCenters(oddRowTile, width / 4 * 2, width / 2 | 1, out projection);
        }

        private static bool TryPoint(int tileId, GameTileManagerAPI tiles, out PingPoint point)
        {
            point = default;
            if (tileId <= 0 || tileId >= PackedTileCount) return false;
            var tile = tiles.GetTileVectorFromId(tileId);
            if (tile.X >= 800 || tile.Y >= 800 || tiles.GetTileId(tile.X, tile.Y) != tileId) return false;
            point = new PingPoint(tile.X, tile.Y);
            return true;
        }

        internal static void Reset()
        {
            Demand = false;
            sequence = 0;
            hasProjection = false;
        }
    }
}
