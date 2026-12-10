using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using APIShared.GameModes;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class PairedResyncSteps
    {
        private const int WallReproLength = 6;
        private static readonly Regex WallReproRepair = new Regex(@"\bRESYNC_DATA_COMPLETED\b");
        private static long wallReproOrigin;

        private static void RegisterWallResync()
        {
            Runner.Register("WallRepro.Ready", WallReproReady);
            Runner.Register("WallRepro.Exercise", ExerciseWallResync);
            Runner.Register("WallRepro.Replay", ReplayExistingDefences);
            Runner.Register("WallRepro.BuildReplay", ReplayWallBuild);
            Runner.Register("WallRepro.Observe", ObserveWallReplay);
        }

        private static IEnumerable<Wait> WallReproReady(Step step)
        {
            yield return new Until("confirmed two-player loaded Koop-Trail", () =>
            {
                var mission = UiAcceptancePlugin.Missions.Current;
                return mission?.Mode.Kind == GameModeKind.CoopTrail && mission.Mode.IsRealMultiplayer &&
                    mission.Mode.RealNetworkGameMembers == 2 && mission.IsSave;
            });
            wallReproOrigin = AcceptLog.Position;
            AcceptLog.Info("WALL_REPRO_READY tick=" + Volatile.Read(ref UiAcceptancePlugin.Ticks));
        }

        private static IEnumerable<Wait> ExerciseWallResync(Step step)
        {
            RequireRole(host: false);
            if (AcceptLog.Count(wallReproOrigin, WallReproRepair) != 0)
            {
                AcceptLog.Info("WALL_REPRO_DONE result=repair-during-idle");
                yield break;
            }
            var players = GamePlayerManagerAPI.Instance;
            int player = UiAcceptancePlugin.Missions.Current.LocalPlayerId ?? 0;
            Runner.Require(player > 0 && players.GetPlayerKeepId(player) > 0, "client has no live Keep");
            object runtime = ConstructionFeature("AreaDemolition.AreaDemolitionFeature", "runtime");
            object native = ReadConstruction(runtime, "native");
            Runner.Require(native != null && (bool)ReadConstruction(runtime, "LocalEnabled"), "production area demolition unavailable");

            var keep = players.GetPlayerKeepPosition(player);
            int rounds = step.Int(0, 3);
            AcceptLog.Info($"WALL_REPRO_IDLE_END player={player} keep={keep.X},{keep.Y} tick={Volatile.Read(ref UiAcceptancePlugin.Ticks)}");
            for (int round = 1; round <= rounds; round++)
            {
                var tiles = GameTileManagerAPI.Instance;
                int stone = players.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS);
                for (int purchase = 0; stone < WallReproLength && purchase < 2; purchase++)
                {
                    // A normal purchase reaches both simulations through the game's trade chore.
                    int before = stone;
                    int amount = EngineInterface.GameAction(Enums.GameActionCommand.BuyGoods, -1, (int)Enums.Goods.STORED_STONE_BLOCKS);
                    Runner.Require(amount > 0, "client is short of stone and the game declined the synchronized purchase");
                    yield return new Until("stone reaches the client stockpile", () =>
                        (stone = players.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS)) > before);
                    AcceptLog.Info($"WALL_REPRO_STONE player={player} before={before} after={stone}");
                }
                Runner.Require(stone >= WallReproLength, "client has fewer than six stone blocks");
                (int X, int Y)[] line;
                lock (Gate())
                {
                    line = FindWallReproLine(tiles, keep.X, keep.Y);
                    AcceptLog.Info($"WALL_REPRO_BUILD round={round} stone={stone} player={player} tick={Volatile.Read(ref UiAcceptancePlugin.Ticks)} " +
                        "tiles=" + string.Join(";", line.Select(p => $"{p.X},{p.Y}")));
                    BuildWallReproLine(player, line);
                }
                yield return new Until("all six new tiles have the client's wall flag and owner", () =>
                {
                    lock (Gate()) return line.All(point =>
                    {
                        int id = tiles.GetTileId(point.X, point.Y);
                        return tiles.HasTilePropertyFlag(id, TilePropertyFlag.IsWall) &&
                            (tiles.GetWallOwnerLayer()[id] & 7) + 1 == player;
                    });
                });
                AcceptLog.Info($"WALL_REPRO_BUILT round={round} count={line.Length} tick={Volatile.Read(ref UiAcceptancePlugin.Ticks)}");

                foreach (var point in line)
                {
                    int id = tiles.GetTileId(point.X, point.Y);
                    lock (Gate())
                    {
                        Runner.Require(tiles.HasTilePropertyFlag(id, TilePropertyFlag.IsWall) &&
                            (tiles.GetWallOwnerLayer()[id] & 7) + 1 == player && tiles.GetStructureLayer()[id] == 0,
                            $"selected tile {point.X},{point.Y} is no longer a free-standing wall owned by the client");
                        Runner.Require((bool)InvokeConstruction(native, "VanillaSingle", point.X, point.Y, player, 0, 0, 0, false,
                            (Action)(() => EngineInterface.DeleteBuilding(point.X, point.Y, player, true, 1))),
                            $"single demolition unavailable at {point.X},{point.Y}");
                    }
                    yield return new Until("native Chore 41 removes wall tile", () =>
                    {
                        lock (Gate()) return !tiles.HasTilePropertyFlag(id, TilePropertyFlag.IsWall);
                    });
                }
                AcceptLog.Info($"WALL_REPRO_REMOVED round={round} count={line.Length} tick={Volatile.Read(ref UiAcceptancePlugin.Ticks)}");
                DateTime until = DateTime.UtcNow.AddSeconds(round == rounds ? 45 : 20);
                yield return new Until("observe a repair or reach the end of the observation window", () =>
                    DateTime.UtcNow >= until || AcceptLog.Count(wallReproOrigin, WallReproRepair) != 0);
                if (AcceptLog.Count(wallReproOrigin, WallReproRepair) != 0) break;
            }
            int manualSeconds = step.Int(1, 0);
            if (manualSeconds > 0 && AcceptLog.Count(wallReproOrigin, WallReproRepair) == 0)
            {
                AcceptLog.Info($"WALL_REPRO_MANUAL_READY seconds={manualSeconds} tick={Volatile.Read(ref UiAcceptancePlugin.Ticks)}");
                DateTime until = DateTime.UtcNow.AddSeconds(manualSeconds);
                yield return new Until("manual follow-up or repair completion", () =>
                    DateTime.UtcNow >= until || AcceptLog.Count(wallReproOrigin, WallReproRepair) != 0);
            }
            AcceptLog.Info("WALL_REPRO_DONE tick=" + Volatile.Read(ref UiAcceptancePlugin.Ticks));
        }

        private static (int X, int Y)[] FindWallReproLine(GameTileManagerAPI tiles, int keepX, int keepY)
        {
            var candidates = new List<(int X, int Y)>();
            for (int dy = -22; dy <= 22; dy++)
                for (int dx = -22; dx <= 22; dx++)
                    candidates.Add((keepX + dx, keepY + dy));

            // Prefer the area used in the original 6.0 reproduction when it is near this Keep.
            foreach (var start in candidates.OrderBy(p => Math.Abs(p.X - 434) + Math.Abs(p.Y - 504)))
            {
                var line = Enumerable.Range(0, WallReproLength).Select(i => (X: start.X + i, Y: start.Y)).ToArray();
                if (!line.All(p => tiles.IsTileInsideMapBounds(p.X, p.Y))) continue;
                var ids = line.Select(p => tiles.GetTileId(p.X, p.Y)).ToArray();
                if (!ids.All(tiles.IsValidTileId)) continue;
                int height = tiles.GetTileHeight(ids[0]);
                if (ids.All(id => tiles.GetTilePropertyFlag(id) == TilePropertyFlag.IsLand && tiles.GetTileHeight(id) == height &&
                    tiles.GetStructureLayer()[id] == 0 && tiles.GetOrganismLayer()[id] == 0 && tiles.GetChimpLayer()[id] == 0))
                    return line;
            }
            throw new StepFailure("no free line of six tiles near the client's Keep");
        }

        // Optional setup for the paired attack scenario. As in WallRepro and Construction,
        // only the owning peer submits Vanilla mapper commands.
        internal static void PrepareAttackHereTargets((int X, int Y) building, (int X, int Y) wall, int player,
            ref bool hutSubmitted, ref bool wallSubmitted)
        {
            var players = GamePlayerManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            bool hutWasSubmitted = hutSubmitted, wallWasSubmitted = wallSubmitted;
            lock (Gate())
            {
                if (!hutSubmitted && IsClearPad(building, grass: false) &&
                    players.GetGoodAmount(player, eGoods.STORED_WOOD_PLANKS) >=
                    GameBuildingManagerAPI.Instance.GetWoodCost(eStructs.STRUCT_WOODCUTTERS_HUT))
                {
                    PlaceMapper(eMappers.MAPPER_WOODSMAN, building.X, building.Y, player);
                    hutSubmitted = true;
                }

                if (!wallSubmitted && players.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS) >= WallReproLength)
                {
                    var line = Enumerable.Range(0, WallReproLength).Select(i => (X: wall.X + i, Y: wall.Y)).ToArray();
                    if (!line.All(p => tiles.IsTileInsideMapBounds(p.X, p.Y))) return;
                    var ids = line.Select(p => tiles.GetTileId(p.X, p.Y)).ToArray();
                    if (ids.All(tiles.IsValidTileId) && ids.All(id =>
                        tiles.GetTilePropertyFlag(id) == TilePropertyFlag.IsLand &&
                        tiles.GetTileHeight(id) == tiles.GetTileHeight(ids[0]) &&
                        tiles.GetStructureLayer()[id] == 0 && tiles.GetOrganismLayer()[id] == 0 &&
                        tiles.GetChimpLayer()[id] == 0))
                    {
                        BuildWallReproLine(player, line);
                        wallSubmitted = true;
                    }
                }
            }
            if (hutWasSubmitted != hutSubmitted || wallWasSubmitted != wallSubmitted)
                AcceptLog.Info($"ATTACK_HERE_MP_SETUP hutSubmitted={hutSubmitted} wallSubmitted={wallSubmitted}");
        }

        private static void BuildWallReproLine(int player, (int X, int Y)[] line)
        {
            const int mapper = (int)eMappers.MAPPER_WALL;
            Runner.Require(EngineInterface.StartMapperItem(mapper) == mapper, "native wall mapper was declined");
            try
            {
                EngineInterface.PlaceMapperItem(mapper, line[0].X, line[0].Y, 0, player, true, true, 0);
                EngineInterface.PlaceMapperItem(mapper, line[0].X, line[0].Y, 0, player, true, true, 1);
                for (int i = 1; i < line.Length; i++)
                    EngineInterface.PlaceMapperItem(mapper, line[i].X, line[i].Y, 0, player, true, true, 2);
                var end = line[line.Length - 1];
                EngineInterface.PlaceMapperItem(mapper, end.X, end.Y, 0, player, true, true, 3);
            }
            finally { EngineInterface.StartMapperItem((int)eMappers.MAPPER_NULL); }
        }
    }
}
