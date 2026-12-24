using System.Collections.Generic;
using APIShared.WorldMutations;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private static TerrainCellEditRegistration foreignTerrain;
        private static int watchedTile = -1, observedPaint;

        private static IEnumerable<Wait> RegisterForeignTerrain(Step step)
        {
            Runner.Require(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("BugfixesAndQoL_Serp", out var mod),
                "BugfixesAndQoL is missing");
            var settings = mod.Instance.GetType().GetProperty("Settings")?.GetValue(mod.Instance);
            Runner.Require(settings != null, "BugfixesAndQoL settings are unavailable");
            foreach (string name in new[] { "EnableMod", "EnableMoatTerrainRestoration" })
            {
                var property = settings.GetType().GetProperty(name);
                Runner.Require(property?.PropertyType == typeof(bool) && property.CanWrite, "setting contract differs: " + name);
                property.SetValue(settings, true);
                Runner.Require((bool)property.GetValue(settings), "setting was not enabled: " + name);
            }
            Runner.Require(TerrainCellEditBroker.TryRegister("InGameTestFramework_Serp", "foreign-terrain",
                10, ObserveForeignTerrainPaint, null, out foreignTerrain, out string why),
                "a second terrain consumer can join the shared hook: " + why);
            foreignTerrain.SetEnabled(true);
            yield break;
        }

        private static void ObserveForeignTerrainPaint(in TerrainCellEdit edit)
        {
            if (edit.Kind == TerrainCellEditKind.Paint && edit.TileId == watchedTile) observedPaint++;
        }

        private static IEnumerable<Wait> ForeignTerrainMoatRoundTrip(Step step)
        {
            Runner.Require(FrameworkPlugin.Missions.Current?.IsEditor == true && foreignTerrain != null,
                "the terrain round trip requires the editor and a second subscriber");
            try
            {
                var tiles = GameTileManagerAPI.Instance;
                int player = EditorDirector.instance.ActivePlayerID;
                int x = 0, y = 0;
                lock (Gate())
                {
                    bool found = false;
                    for (int row = 350; row <= 450 && !found; row += 4)
                        for (int column = 350; column <= 450 && !found; column += 4)
                            if (CanUseTerrainPatch(tiles, column, row))
                            { found = true; x = column; y = row; }
                    Runner.Require(found, "no empty, flat non-grass editor patch");
                    watchedTile = tiles.GetTileId(x, y);
                    observedPaint = 0;
                    PlaceEditorTerrain(eMappers.MAPPER_GRASS, x, y, player, size: 1);
                }
                yield return new Until("Vanilla paint ran and the foreign subscriber saw the shared hook", () =>
                {
                    lock (Gate()) return observedPaint > 0;
                });
                lock (Gate())
                {
                    // The foreign mod writes its chosen soil through the tile API. Set the
                    // nine exact bytes independently of Vanilla's visual brush radius.
                    for (int row = y - 1; row <= y + 1; row++)
                        for (int column = x - 1; column <= x + 1; column++)
                            tiles.SetTileType(tiles.GetTileId(column, row), TileType.OasisGrass);
                    AcceptLog.Info($"TERRAIN_BROKER_PAINT callbacks={observedPaint} x={x} y={y}");
                    PlaceEditorTerrain(eMappers.MAPPER_DUGMOAT, x, y, player, size: 3);
                }
                yield return new Until("nine grass tiles were dug", () =>
                {
                    lock (Gate()) return TerrainMatches((x, y), dug: true, vacancy: false);
                });
                lock (Gate()) PlaceEditorTerrain(eMappers.MAPPER_UNDUGMOAT, x, y, player, size: 3);
                yield return new Until("removing the moat restores the foreign mod's nine grass tiles", () =>
                {
                    lock (Gate()) return TerrainMatches((x, y), dug: false, vacancy: false);
                });
                AcceptLog.Info($"TERRAIN_BROKER_ROUND_TRIP paintCallbacks={observedPaint} x={x} y={y} restoredGrass=9");
            }
            finally
            {
                foreignTerrain.Dispose();
                foreignTerrain = null;
                watchedTile = -1;
            }
        }

        private static void PlaceEditorTerrain(eMappers brush, int x, int y, int player, int size)
        {
            int mapper = (int)brush;
            Runner.Require(EngineInterface.StartMapperItem(mapper) == mapper, "Vanilla declined " + brush);
            try
            {
                EngineInterface.PlaceMapperItem(mapper, x, y, size, player,
                    inGameNotEditor: false, constructingOnly: false, mouseState: 2);
            }
            finally { EngineInterface.StartMapperItem((int)eMappers.MAPPER_NULL); }
        }

        private static bool CanUseTerrainPatch(GameTileManagerAPI tiles, int x, int y)
        {
            for (int row = y - 1; row <= y + 1; row++)
                for (int column = x - 1; column <= x + 1; column++)
                {
                    if (!tiles.IsTileInsideMapBounds(column, row)) return false;
                    int tile = tiles.GetTileId(column, row);
                    if (tiles.GetHeightLayer()[tile] != 8 || tiles.GetLogicLayer()[tile] != (uint)TilePropertyFlag.IsLand ||
                        (tiles.GetTileType(tile) & TileType.OasisGrass) != 0 || !tiles.IsTileWalkableAndUnoccupied(tile))
                        return false;
                }
            return true;
        }
    }
}
