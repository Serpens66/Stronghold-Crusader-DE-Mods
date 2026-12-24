using System;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Shared;

namespace RandomEvents
{
    internal static class FortificationApproach
    {
        internal static ushort ComponentAt(int x, int y)
        {
            GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(x, y))
                return 0;
            int tileId = tiles.GetTileId(x, y);
            Span<ushort> components = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            return (uint)tileId < (uint)components.Length ? components[tileId] : (ushort)0;
        }

        internal static bool IsUsable(int player, ushort component, int x, int y)
        {
            GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
            if (component == 0 || ComponentAt(x, y) != component ||
                !tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(x, y)))
                return false;

            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (Math.Abs(dx) + Math.Abs(dy) == 1 && IsOwnedWall(tiles, player, x + dx, y + dy))
                        return true;
            return false;
        }

        internal static bool TryFind(int player, ushort component, out int x, out int y, bool includeBuildings = false)
        {
            x = y = 0;
            if (component == 0 || !ScenarioSignpostRegistry.TryGetPlayerAnchor(
                    player, out double anchorX, out double anchorY, out _, out _))
                return false;

            GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
            Span<ushort> components = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            int center = GameTileManagerAPI.MAX_WIDTH / 2;
            int radius = tiles.GetCurrentMapSize() / 2;
            double bestDistance = double.PositiveInfinity;
            int bestTileId = int.MaxValue;
            int bestX = 0;
            int bestY = 0;
            for (int tileY = Math.Max(0, center - radius); tileY <= Math.Min(GameTileManagerAPI.MAX_HEIGHT - 1, center + radius); tileY++)
            {
                int halfWidth = radius - Math.Abs(tileY - center);
                for (int tileX = Math.Max(0, center - halfWidth); tileX <= Math.Min(GameTileManagerAPI.MAX_WIDTH - 1, center + halfWidth); tileX++)
                {
                    if (!IsOwnedWall(tiles, player, tileX, tileY))
                        continue;
                    Consider(tileX - 1, tileY, components);
                    Consider(tileX + 1, tileY, components);
                    Consider(tileX, tileY - 1, components);
                    Consider(tileX, tileY + 1, components);
                }
            }
            if (bestTileId == int.MaxValue && includeBuildings)
            {
                Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                foreach (ref GameBuilding building in buildings)
                {
                    if (building.r_PlayerIdOwner != player || building.r_AliveState != AliveState.IsAlive ||
                        building.r_GlobalId == 0 || !BanditTargetEligibility.IsEligibleStructureType(building.r_BuildingType) ||
                        !GameBuildingFootprint.TryGetBounds(ref building, out GameBuildingFootprintBounds bounds))
                        continue;
                    for (int tileY = bounds.MinY - 1; tileY <= bounds.MaxY + 1; tileY++)
                        for (int tileX = bounds.MinX - 1; tileX <= bounds.MaxX + 1; tileX++)
                            Consider(tileX, tileY, components);
                }
            }
            if (bestTileId == int.MaxValue)
                return false;
            x = bestX;
            y = bestY;
            return true;

            void Consider(int candidateX, int candidateY, Span<ushort> grid)
            {
                if (!tiles.IsTileInsideMapBounds(candidateX, candidateY))
                    return;
                int id = tiles.GetTileId(candidateX, candidateY);
                if ((uint)id >= (uint)grid.Length || grid[id] != component || !tiles.IsTileWalkableAndUnoccupied(id))
                    return;
                double dx = candidateX - anchorX;
                double dy = candidateY - anchorY;
                double distance = dx * dx + dy * dy;
                if (distance < bestDistance || distance == bestDistance && id < bestTileId)
                {
                    bestDistance = distance;
                    bestTileId = id;
                    bestX = candidateX;
                    bestY = candidateY;
                }
            }
        }

        private static bool IsOwnedWall(GameTileManagerAPI tiles, int player, int x, int y)
        {
            if (!tiles.IsTileInsideMapBounds(x, y))
                return false;
            int tile = tiles.GetTileId(x, y);
            return TryGetWallOwner(tiles, tile, out int owner) && owner == player;
        }

        internal static bool TryGetWallOwner(GameTileManagerAPI tiles, int tile, out int owner)
        {
            owner = 0;
            if (!tiles.IsValidTileId(tile) ||
                (tiles.GetTilePropertyFlag(tile) & (TilePropertyFlag.IsWall | TilePropertyFlag.GoodsyardRelated)) != TilePropertyFlag.IsWall)
                return false;
            // The wall layer stores playerId - 1 in the low three bits, including zero for player 1.
            owner = (tiles.GetTilePlayerOwnerId(tile) & 7) + 1;
            return true;
        }
    }
}
