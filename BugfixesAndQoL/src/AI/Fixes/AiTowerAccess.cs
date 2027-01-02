using System;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Post = SHCDESE.Interop.Enums.AIDefensivePositionClass;

namespace BugfixesAndQoL
{
    internal static unsafe partial class AiCastleLogistics
    {
        private const int StairLength = 6;

        // Only revisit roofs with actual AIV posts. No remembered coordinates or private timers
        // survive destruction, loading, ownership changes or a multiplayer resync.
        private static void CheckTowerAccess(int player, int turn)
        {
            var pm = GamePlayerManagerAPI.Instance;
            if (!IsAi(player) || !pm.TryGetPlayerResourcesById(player, out GamePlayerResources* r) ||
                r->r_AILastStandPhase != 0 || r->r_TotalGoodsStoneBlocks < 4) return;

            var map = GameTileManagerAPI.Instance;
            const int slots = GameAIDefensivePositionTileIdTable.SlotsPerClass;
            Span<int> roofs = stackalloc int[(classes.Length + 2) * slots];
            int count = 0;
            for (int k = 0; k < classes.Length + 2; k++)
            {
                var kind = k == 0 ? Post.Ballista : k == 1 ? Post.Mangonel : classes[k-2].Kind;
                int n = pm.GetAIDefensivePositionCount(player, kind);
                if (n <= 0 || n > slots) continue;
                var tiles = pm.GetAIDefensivePositionTileIds(player, kind);
                if (n > tiles.Length) continue;
                for (int i = 0; i < n; i++)
                {
                    int tile = (int)tiles[i];
                    if (tile <= 0 || !map.IsValidTileId(tile) || !map.HasTilePropertyFlag(tile, TilePropertyFlag.IsElevated)) continue;
                    int id = map.GetTileBuildingId(tile);
                    if (id <= 0 || !APIShared.BuildingAccess.TryGetById(id, out GameBuilding* b, out _) ||
                        b->r_PlayerIdOwner != player || b->r_CurrentHealth <= 0 || b->r_AliveState != AliveState.IsAlive ||
                        b->r_BuildingType < eStructs.STRUCT_TOWER1 || b->r_BuildingType > eStructs.STRUCT_TOWER5) continue;
                    int j = 0;
                    while (j < count && map.GetTileBuildingId(roofs[j]) != id) j++;
                    if (j == count) roofs[count++] = tile;
                }
            }
            if (count == 0) return;

            int post = roofs[turn % count];
            int tower = map.GetTileBuildingId(post);
            if (!APIShared.BuildingAccess.TryGetById(tower, out GameBuilding* building, out _)) return;
            int size = (int)building->r_OccupyTileGridSize;
            int x = building->r_TilePositionXBegin, y = building->r_TilePositionYBegin;
            var door = pm.GetPlayerKeepDoorPosition(player);
            var path = GamePathingManagerAPI.Instance;
            if (size < 3 || size > 6 || !map.IsTileInsideMapBounds(door.X, door.Y) ||
                !path.TryGetPathComponentId(door.X, door.Y, out ushort home) || home == 0 ||
                !path.TryGetPathComponentIdByTileId(post, out ushort roof) || roof == 0 ||
                path.ArePathComponentsConnected(player, home, roof)) return;

            // Prefer a surviving wall stub, then the side closest to the keep. Require a clear
            // landing on the keep's own ground component. Do not bridge a moat or an outer wall.
            int best = int.MaxValue, bx = 0, by = 0, dx = 0, dy = 0;
            bool reuse = false;
            for (int side = 0; side < 4; side++)
            for (int offset = 1; offset < size-1; offset++)
            {
                int a = side == 0 ? 1 : side == 1 ? -1 : 0;
                int b = side == 2 ? 1 : side == 3 ? -1 : 0;
                int sx = x + (a > 0 ? size : a < 0 ? -1 : offset);
                int sy = y + (b > 0 ? size : b < 0 ? -1 : offset);
                if (map.GetTileBuildingId(map.GetTileId(sx-a, sy-b)) != tower ||
                    !StairSite(player, home, sx, sy, a, b, out bool stub)) continue;
                int distance = Math.Abs(sx-door.X) + Math.Abs(sy-door.Y);
                if (best != int.MaxValue && (reuse && !stub || reuse == stub && distance >= best)) continue;
                best = distance;
                reuse = stub;
                bx = sx; by = sy; dx = a; dy = b;
            }
            if (best == int.MaxValue) return;
            var bm = GameBuildingManagerAPI.Instance;
            int anchor = map.GetTileId(bx, by);
            if (!reuse) bm.CreateWall(player, bx, by, bx, by, eMappers.MAPPER_WALL);
            if (!OwnHighWall(player, anchor)) return;
            bm.CreateWall(player, bx+dx, by+dy, bx+StairLength*dx, by+StairLength*dy, eMappers.MAPPER_STAIR);
        }

        private static bool OwnHighWall(int player, int tile)
        {
            var map = GameTileManagerAPI.Instance;
            var flags = map.GetTilePropertyFlag(tile);
            return (flags & (TilePropertyFlag.IsWall | TilePropertyFlag.IsStairs | TilePropertyFlag.IsLowWall)) ==
                TilePropertyFlag.IsWall && (map.GetTilePlayerOwnerId(tile) & 7) + 1 == player &&
                map.GetTileHeight(tile) > map.GetTileDefaultHeight(tile);
        }

        private static bool StairSite(int player, ushort home, int x, int y, int dx, int dy, out bool stub)
        {
            var map = GameTileManagerAPI.Instance;
            var path = GamePathingManagerAPI.Instance;
            stub = false;
            int height = -1;
            for (int i = 0; i <= StairLength+1; i++)
            {
                int tx = x+i*dx, ty = y+i*dy;
                if (!map.IsTileInsideMapBounds(tx, ty)) return false;
                int tile = map.GetTileId(tx, ty);
                if (!map.IsValidTileId(tile) || map.GetTileBuildingId(tile) != 0 ||
                    map.GetTileUnitId(tile) != 0 || map.GetTileVegetationId(tile) != 0) return false;
                if (i == 0 && OwnHighWall(player, tile)) { stub = true; continue; }
                int h = map.GetTileHeight(tile);
                if (map.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand || !map.IsTileWalkableAndUnoccupied(tile) ||
                    h != map.GetTileDefaultHeight(tile) || (height >= 0 && h != height) ||
                    path.GetPathComponentIdByTileId(tile) != home) return false;
                height = h;
            }
            return true;
        }
    }
}
