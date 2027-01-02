using System;
using System.Collections.Generic;

namespace Pathfinding.UnitCommands
{
    // Diagonal siege-tower docking (host option, default off). FBCB9319 audit of 0x181E30:
    // Vanilla offers four axis docks two tiles in front of the wall tile and accepts N/S only when
    // (x-1,y)/(x+1,y) carry wall bit 0x100 and E/W only when (x,y-1)/(x,y+1) carry it. A diagonal wall
    // consists of diagonally adjacent tiles only, so every Vanilla candidate fails there. This policy
    // adds the four diagonal docks, used only when Vanilla returned 0. Each check mirrors 0x181E30:
    // the reachability query 0xE2610 (mode 0) per candidate in fixed order, the cell test (map-active
    // byte gates the test, bit 0x100, mask 0x4A5014B1, building other than type 0x43) and the nearest
    // candidate by 0x79C0's max(|dx|,|dy|) with strict "<" (first wins on ties, first threshold 100000).
    //
    // Reach (user decision 19.12.2026): the bridge falls straight onto the wall, so the wall tiles under the
    // tower's width are walkable. Perpendicular to the wall the 3x3 square spans five screen columns
    // (centre +-2) and neighbouring diagonal wall tiles lie two columns apart, so exactly T(-1), T(0), T(1)
    // (T(j) = T + j*W, W = (sx,-sy) the wall direction) lie under the bridge. The square touches only T(0),
    // diagonally at its corner, so a diagonal dock adds two deck tiles F(j) = T + j*W + (sx,0), j = -1..0,
    // in front of the corner: F(-1) touches T(-1) and T(0), F(0) touches T(0) and T(1). Square and deck
    // tiles pass the same cell test; a crenel row on the deck tiles rejects the candidate like an axis
    // footprint that overlaps one. Reachability and tile reads come from the caller, so the policy is deterministic
    // and testable without the game.
    internal static class DiagonalSiegeDockPolicy
    {
        internal const uint WallFlag = 0x100;
        internal const uint BlockingFootprintMask = 0x4A5014B1;
        internal const int PassableFootprintBuildingType = 0x43;
        internal const int ActiveGridWidth = 800;
        internal const int FirstDistanceThreshold = 100000;
        internal const int DeckTileCount = 2;

        // Dock direction (dx,dy) from the wall tile; the wall must run perpendicular to it:
        // NE/SW docks need walls at (x+1,y+1) and (x-1,y-1), SE/NW docks at (x+1,y-1) and (x-1,y+1).
        internal static readonly int[] DockDx = { 2, 2, -2, -2 };
        internal static readonly int[] DockDy = { -2, 2, 2, -2 };

        internal interface ITiles
        {
            bool IsInside(int x, int y);
            bool IsActive(int x, int y);
            uint Flags(int x, int y);
            // Building layer value of the tile (0 = none) and the type of that building record.
            int BuildingId(int x, int y);
            int BuildingType(int buildingId);
            bool IsReachable(int x, int y);
        }

        internal static bool IsDiagonalDock(int wallX, int wallY, int dockX, int dockY) =>
            Math.Abs(dockX - wallX) == 2 && Math.Abs(dockY - wallY) == 2;

        // Deck tiles of a diagonal dock, in the order j = -1..0.
        internal static IEnumerable<(int X, int Y)> DeckTiles(int wallX, int wallY, int dockX, int dockY)
        {
            int sx = Math.Sign(dockX - wallX), sy = Math.Sign(dockY - wallY);
            int wx = sx, wy = -sy;
            for (int j = -1; j <= 0; j++)
                yield return (wallX + j * wx + sx, wallY + j * wy);
        }

        // Wall tiles under the bridge, reached through the deck and the square's corner: T(-1)..T(1).
        internal static IEnumerable<(int X, int Y)> ContactTiles(int wallX, int wallY, int dockX, int dockY)
        {
            int wx = Math.Sign(dockX - wallX), wy = -Math.Sign(dockY - wallY);
            for (int j = -1; j <= 1; j++)
                yield return (wallX + j * wx, wallY + j * wy);
        }

        // Deck tile at (dx,dy) from the dock centre: F - C = j*W + (sx,0) - 2n with n = (sx,sy) and W = (sx,-sy), so
        // dot(F - C, n) = -3. For a longer deck a second diagonal would also give -3 at its ends ((-3,0) for n = (1,1)
        // and (1,-1)); the true n is the one whose wall direction W leads to another deck tile of the same tower. The
        // tile behind the contact row is F - n.
        internal static bool TryGetDeckBehind(int dx, int dy, Func<int, int, bool> isDeckAtOffset, out int behindDx, out int behindDy)
        {
            behindDx = behindDy = 0;
            int found = 0;
            for (int i = 0; i < 4; i++)
            {
                int nx = Math.Sign(DockDx[i]), ny = Math.Sign(DockDy[i]);
                if (dx * nx + dy * ny != -3) continue;
                int wx = nx, wy = -ny;
                if (!isDeckAtOffset(dx + wx, dy + wy) && !isDeckAtOffset(dx - wx, dy - wy)) continue;
                behindDx = -nx;
                behindDy = -ny;
                found++;
            }
            return found == 1;
        }

        // Contact tiles are the only exits. Edges into a second wall row are removed by the deck hook.
        // Occupants are transient and never count as a permanent ban on the wall section.
        internal const uint HighCrenel = 0x00400000;
        internal static bool HasLanding(ITiles tiles, int x, int y, int sx, int sy)
        {
            if (tiles == null || (sx != 1 && sx != -1) || (sy != 1 && sy != -1)) return false;
            bool exit = false;
            for (int j = -1; j <= 1; j++)
            {
                int tx = x + j * sx, ty = y - j * sy;
                if (!IsWall(tiles, tx, ty) || !tiles.IsActive(tx, ty)) return false;
                if ((tiles.Flags(tx, ty) & HighCrenel) == 0) exit = true;
            }
            return exit;
        }

        // A siege row belongs to one specific side. The opposite side must not validate its approach.
        internal static bool CanPlanSide(ITiles tiles, int x, int y, int sx, int sy)
        {
            if (!HasLanding(tiles, x, y, sx, sy)) return false;
            int cx = x + 2 * sx, cy = y + 2 * sy;
            return tiles.IsInside(cx, cy) && tiles.IsReachable(cx, cy) &&
                ClearBridge(tiles, x, y, cx, cy);
        }

        private static bool ClearBridge(ITiles tiles, int x, int y, int cx, int cy) =>
            IsFootprintFree(tiles, cx, cy) && IsDeckFree(tiles, x, y, cx, cy);

        internal static bool TryChoose(ITiles tiles, int wallX, int wallY, int unitX, int unitY,
            out int dockX, out int dockY)
        {
            dockX = dockY = 0;
            if (tiles == null || !tiles.IsInside(wallX, wallY)) return false;
            // The wall pairs come first: AI towers ask 0x181E30 every 8 ticks while moving with wall tile 0
            // (+0xA00 unset on the AI path), and without a diagonal wall no reachability query is needed. Vanilla
            // already ran its own queries before this fallback; every peer skips the same ones.
            bool wallNeSw = HasLanding(tiles, wallX, wallY, 1, -1);
            bool wallSeNw = HasLanding(tiles, wallX, wallY, 1, 1);
            if (!wallNeSw && !wallSeNw) return false;
            Span<bool> candidate = stackalloc bool[4];
            for (int i = 0; i < 4; i++)
                candidate[i] = ((i & 1) == 0 ? wallNeSw : wallSeNw) &&
                    tiles.IsInside(wallX + DockDx[i], wallY + DockDy[i]) && tiles.IsReachable(wallX + DockDx[i], wallY + DockDy[i]);
            int best = FirstDistanceThreshold;
            bool found = false;
            for (int i = 0; i < 4; i++)
            {
                if (!candidate[i]) continue;
                int cx = wallX + DockDx[i], cy = wallY + DockDy[i];
                if (!ClearBridge(tiles, wallX, wallY, cx, cy)) continue;
                int distance = Math.Max(Math.Abs(cx - unitX), Math.Abs(cy - unitY));
                if (distance >= best) continue;
                best = distance;
                dockX = cx;
                dockY = cy;
                found = true;
            }
            return found;
        }

        private static bool IsWall(ITiles tiles, int x, int y) =>
            tiles.IsInside(x, y) && (tiles.Flags(x, y) & WallFlag) != 0;

        // The 3x3 footprint 15ECE0 later places as building 0x5E at (dock-1, dock-1).
        internal static bool IsFootprintFree(ITiles tiles, int centerX, int centerY)
        {
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (!IsCellFree(tiles, centerX + dx, centerY + dy)) return false;
            return true;
        }

        internal static bool IsDeckFree(ITiles tiles, int wallX, int wallY, int dockX, int dockY)
        {
            int sx = Math.Sign(dockX - wallX), sy = Math.Sign(dockY - wallY);
            return IsCellFree(tiles, wallX, wallY + sy) && IsCellFree(tiles, wallX + sx, wallY);
        }

        // One cell of 0x181E30's footprint loop.
        private static bool IsCellFree(ITiles tiles, int x, int y)
        {
            // The added bridge writes tile layers. Every square and deck tile must exist on this map.
            if (!tiles.IsInside(x, y) || !tiles.IsActive(x, y)) return false;
            uint flags = tiles.Flags(x, y);
            if ((flags & WallFlag) != 0 || (flags & BlockingFootprintMask) != 0) return false;
            int building = tiles.BuildingId(x, y);
            return building == 0 || tiles.BuildingType(building) == PassableFootprintBuildingType;
        }
    }
}
