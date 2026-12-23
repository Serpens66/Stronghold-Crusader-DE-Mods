using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    // Real AI siege against diagonal walls (Pathfinding EnableDiagonalSiegeTowerDocking with the AI target rows
    // after 0x10DF60). The local player's Keep gets a closed diamond of diagonal walls; the opponent (fixture lord
    // DiagTowerSiege: siege machines = towers only, sieges early) must dock a tower diagonally on its own.
    internal static partial class PathfindingHoverSteps
    {
        private static int diagonalSiegeRingRadius;

        private static void RegisterDiagonalTowerAiSteps()
        {
            Runner.Register("DiagonalTowerAi.Fortify", DiagonalTowerAiFortify);
            Runner.Register("DiagonalTowerAi.Observe", DiagonalTowerAiObserve);
        }

        // args: [radius] - diamond |dx|+|dy| = radius around the local Keep; cells that are not free ground stay open.
        private static IEnumerable<Wait> DiagonalTowerAiFortify(Step step)
        {
            int radius = int.Parse(step.Arg(0, "16"), System.Globalization.CultureInfo.InvariantCulture);
            int local = WorldActions.Local(), opponent = local == 1 ? 2 : 1;
            int placed = 0, skipped = 0;
            lock (WorldActions.Engine())
            {
                BindDiagonalFixtureKeep(local);
                var players = GamePlayerManagerAPI.Instance;
                var tiles = GameTileManagerAPI.Instance;
                var cells = new List<(int X, int Y)>();
                for (int k = 0; k < radius; k++)
                {
                    cells.Add((keepTile.X + k, keepTile.Y - radius + k));
                    cells.Add((keepTile.X + radius - k, keepTile.Y + k));
                    cells.Add((keepTile.X - k, keepTile.Y + radius - k));
                    cells.Add((keepTile.X - radius + k, keepTile.Y - k));
                }
                WithLadderBarrierBuildRange(() =>
                {
                    foreach (var p in cells)
                    {
                        if (!tiles.IsTileInsideMapBounds(p.X, p.Y) || !IsFreeGround(p.X, p.Y)) { skipped++; continue; }
                        for (int i = 0; i < 4 && players.GetGoodAmount(local, eGoods.STORED_STONE_BLOCKS) < 20; i++)
                            players.TryAddGood(local, eGoods.STORED_STONE_BLOCKS, 25);
                        GameBuildingManagerAPI.Instance.CreateWall(local, p.X, p.Y, p.X, p.Y, eMappers.MAPPER_WALL);
                        if (IsStressWall(tiles, p.X, p.Y, local)) placed++; else skipped++;
                    }
                });
                // The opponent needs money for engineers and towers early.
                players.AddPlayerGold(opponent, 20000);
                diagonalSiegeRingRadius = radius;
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_AI_RING keep={keepTile} radius={radius} placed={placed} open={skipped} opponent={opponent}");
            }
            Runner.Require(placed >= radius * 3, $"the diagonal ring around the Keep has too many gaps ({placed} placed, {skipped} open)");
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("ring processed", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 20);
        }

        // args: [maxTicks] - waits until an opponent siege tower building stands docked with a diagonal deck at the ring.
        private static IEnumerable<Wait> DiagonalTowerAiObserve(Step step)
        {
            int limit = int.Parse(step.Arg(0, "60000"), System.Globalization.CultureInfo.InvariantCulture);
            int local = WorldActions.Local(), opponent = local == 1 ? 2 : 1;
            int start = Volatile.Read(ref FrameworkPlugin.Ticks), lastLog = start, lastScan = start, found = 0;
            string seen = "";
            yield return new Until("an AI siege tower docked diagonally at the ring", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                Runner.Require(now < start + limit, $"no AI siege tower docked at the diagonal ring within {limit} ticks (last towers: {seen})");
                if (now - lastScan < 50) return false;
                lastScan = now;
                lock (WorldActions.Engine())
                {
                    var towers = OpponentTowerBuildings(opponent);
                    seen = string.Join(" ", towers.Select(b => b.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                    foreach (int building in towers)
                    {
                        string dock = DescribeDiagonalDock(building);
                        bool diagonal = TowerTilesAround(building, diagonalTowerDock).Count > 9;
                        if (now - lastLog >= 500) AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_AI_SEEN tick={now - start} building={building} diagonal={diagonal} {dock.Split(new[] { " touchedWalls=" }, StringSplitOptions.None)[0]}");
                        if (diagonal && diagonalTowerReachable.Count > 0) { found = building; break; }
                    }
                    if (now - lastLog >= 500) { lastLog = now; AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_AI_WAIT tick={now - start} towers=[{seen}]"); }
                }
                return found != 0;
            });
            diagonalTowerCentre = diagonalTowerDock; // Views centres the camera on the docked tower.
            AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_AI_DOCKED building={found} dock={diagonalTowerDock} reachable=[{string.Join(" ", diagonalTowerReachable)}]");
        }

        // Deployed siege tower buildings (type 0x45) of the opponent within the ring's square.
        private static unsafe List<int> OpponentTowerBuildings(int opponent)
        {
            var result = new List<int>();
            var tiles = GameTileManagerAPI.Instance;
            int r = diagonalSiegeRingRadius + 6;
            for (int y = keepTile.Y - r; y <= keepTile.Y + r; y++)
            for (int x = keepTile.X - r; x <= keepTile.X + r; x++)
            {
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int building = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
                if (building == 0 || result.Contains(building)) continue;
                if (APIShared.BuildingAccess.TryGetById(building, out GameBuilding* entry, out _) && entry != null &&
                    entry->r_BuildingType == eStructs.STRUCT_SIEGE_TOWER && entry->r_PlayerIdOwner == opponent &&
                    entry->r_AliveState == AliveState.IsAlive)
                    result.Add(building);
            }
            return result;
        }
    }
}
