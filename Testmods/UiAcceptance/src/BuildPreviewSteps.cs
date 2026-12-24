using System;
using System.Collections.Generic;
using System.Text;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;

namespace InGameTestFramework
{
    internal static class BuildPreviewSteps
    {
        private const eMappers Mapper = eMappers.MAPPER_APPLEFARM;
        // Audited apple-farm footprint and the rendered ground-warning palette token.
        private const int HalfWidth = 5, GroundWarning = 60;
        private const string FullCoverage = "Vegetation: 100/100", NoCoverage = "Vegetation: 0/100";

        internal static void Register() => Runner.Register("BuildPreview.VerifyGround", Verify);

        private static IEnumerable<Wait> Verify(Step step)
        {
            Runner.Require(Runner.Active.Role == "sp" && FrameworkPlugin.Missions.Current?.IsEditor == false,
                "building preview needs a local skirmish");
            var players = GamePlayerManagerAPI.Instance;
            int owner = players.GetLocalPlayerId();
            Runner.Require(owner == EditorDirector.instance.ActivePlayerID && players.GetPlayerKeepId(owner) > 0,
                "the local player does not have the active view and a keep");
            var origin = players.GetPlayerKeepDoorPosition(owner);
            var gate = WorldActions.Engine();
            var tiles = GameTileManagerAPI.Instance;
            var camera = CameraControls2D.instance;
            bool cameraWasLocked = camera.isMapLocked(), cameraCouldMove = camera.AllowMove;
            float cameraX = camera.getCameraXPos(), cameraY = camera.getCameraYPos();
            var savedSoil = new Dictionary<int, TileType>();
            try
            {
                if (cameraWasLocked) camera.toggleMapLocked();
                camera.AllowMove = false;
                EditorDirector.instance.placeBuildingInteraction((Enums.eMappers)Mapper);
                Runner.Require(MainControls.instance.CurrentAction == 5 && MainControls.instance.CurrentSubAction == (int)Mapper,
                    "the apple-farm build interaction was not selected");
                (int X, int Y) grass, dirt;
                lock (gate)
                {
                    grass = FindSquare(tiles, origin.X, origin.Y, null);
                    dirt = FindSquare(tiles, origin.X, origin.Y, grass);
                    SetSoil(tiles, grass, TileType.OasisGrass, savedSoil);
                    SetSoil(tiles, dirt, TileType.NoneOrDirt, savedSoil);
                }

                foreach (bool blocked in new[] { false, true })
                {
                    var site = blocked ? dirt : grass;
                    string label = blocked ? "ground-blocked" : "ground-allowed";
                    string expected = blocked ? NoCoverage : FullCoverage;
                    string expectedGreen = blocked ? "Green: 0/50" : "Green: 100/50";
                    players.SetScreenCenterToTilePosition(new System.Numerics.Vector2(site.X, site.Y));
                    yield return new Delay(350);
                    GameMap.instance.mapGameTileToTilemapCoord(site.X, site.Y, out int x, out int y);
                    var tile = GameMap.instance.getMapTile(x, y);
                    Runner.Require(tile != null && tile.gameMapX == site.X && tile.gameMapY == site.Y,
                        "preview fixture is outside the live tile-map");
                    var center = GameMap.instance.getSpritePosVector(x, y);
                    center.y += tile.height;
                    var viewport = Camera.main.WorldToViewportPoint(center);
                    Runner.Require(viewport.x > .1f && viewport.x < .9f && viewport.y > .15f && viewport.y < .9f,
                        "preview fixture is outside the visible viewport: " + viewport);
                    lock (gate) InputSteps.HoverBuilding(site.X, site.Y, (int)Mapper, owner, synchronizeCursor: true);
                    // The hidden desktop can reset the synthetic cursor between render passes.
                    // Sample two distinct hover updates, one on each side of the capture.
                    string line = "";
                    for (int sample = 0; sample < 2; sample++)
                    {
                        int initialCalls = InputSteps.BuildingHoverCalls;
                        for (int attempt = 0; attempt < 30; attempt++)
                        {
                            yield return new Delay(100);
                            line = FindCoverage();
                            if (InputSteps.BuildingHoverCalls > initialCalls && line.Contains("/100")) break;
                        }
                        Runner.Require(InputSteps.BuildingHoverCalls > initialCalls &&
                            line.Contains(expected) && line.Contains(expectedGreen) &&
                            (tile.floatColour == GroundWarning) == blocked &&
                            (blocked || tile.constructionOrigImage != null),
                            $"expected {label} {expected} and {expectedGreen}, got palette {tile.floatColour} and '{line}'");
                        if (sample == 0)
                        {
                            GameSteps.CaptureScreenshot(label);
                            yield return new Delay(300);
                        }
                    }
                    AcceptLog.Info($"BUILD_PREVIEW tile=({site.X},{site.Y}) blocked={blocked} calls={InputSteps.BuildingHoverCalls} " +
                        $"status={InputSteps.BuildingHoverStatus} palette={tile.floatColour} tooltip={line}");
                    lock (gate) InputSteps.ClearHoverTile();
                }
                EditorDirector.instance.CancelPlacement();
                yield return new Until("placement tooltip and ground marks cleared", () =>
                    MainControls.instance.CurrentAction != 5 && !FindCoverage().Contains(NoCoverage) &&
                    RenderedTile(dirt.X, dirt.Y) is GameMapTile previous && previous.floatColour != GroundWarning);
                GameSteps.CaptureScreenshot("ground-cancelled");
                yield return new Delay(300);
            }
            finally
            {
                lock (gate)
                {
                    InputSteps.ClearHoverTile();
                    foreach (var old in savedSoil) tiles.SetTileType(old.Key, old.Value);
                }
                EditorDirector.instance.CancelPlacement();
                camera.AllowMove = cameraCouldMove;
                if (camera.isMapLocked() != cameraWasLocked) camera.toggleMapLocked();
                camera.setCameraPos(cameraX, cameraY);
                GameMap.instance.PreCalcScreenCentre();
            }
        }

        private static GameMapTile RenderedTile(int x, int y)
        {
            GameMap.instance.mapGameTileToTilemapCoord(x, y, out int mapX, out int mapY);
            return GameMap.instance.getMapTile(mapX, mapY);
        }

        private static string FindCoverage()
        {
            var nodes = new Stack<Noesis.DependencyObject>();
            var root = FatControler.instance.NGview.Content;
            if (root == null) return "";
            nodes.Push(root);
            while (nodes.Count > 0)
            {
                var node = nodes.Pop();
                if (node is Noesis.TextBlock text && text.IsVisible)
                {
                    var inlineText = new StringBuilder();
                    foreach (Noesis.Inline inline in text.Inlines)
                        if (inline is Noesis.Run run) inlineText.Append(run.Text);
                    string current = inlineText.Length > 0 ? inlineText.ToString() : text.Text;
                    if (current?.Contains("Vegetation: ") == true) return current;
                }
                for (int i = 0; i < Noesis.VisualTreeHelper.GetChildrenCount(node); i++)
                    nodes.Push(Noesis.VisualTreeHelper.GetChild(node, i));
            }
            return "";
        }

        private static (int X, int Y) FindSquare(GameTileManagerAPI tiles, int x, int y, (int X, int Y)? first)
        {
            for (int distance = 14; distance <= 44; distance += 3)
                foreach (var point in new[] { (X: x + distance, Y: y), (X: x - distance, Y: y),
                    (X: x, Y: y + distance), (X: x, Y: y - distance) })
                {
                    if (first.HasValue && Math.Abs(point.X - first.Value.X) < 2 * HalfWidth &&
                        Math.Abs(point.Y - first.Value.Y) < 2 * HalfWidth) continue;
                    if (ClearSquare(tiles, point.X, point.Y)) return point;
                }
            throw new StepFailure("no separate, level apple-farm footprint near the local keep");
        }

        private static bool ClearSquare(GameTileManagerAPI tiles, int x, int y)
        {
            if (!tiles.IsTileInsideMapBounds(x, y)) return false;
            int height = tiles.GetTileHeight(tiles.GetTileId(x, y));
            for (int dx = -HalfWidth; dx < HalfWidth; dx++)
                for (int dy = -HalfWidth; dy < HalfWidth; dy++)
                {
                    if (!tiles.IsTileInsideMapBounds(x + dx, y + dy)) return false;
                    int tile = tiles.GetTileId(x + dx, y + dy);
                    if (tiles.GetTileHeight(tile) != height || !tiles.IsTileWalkableAndUnoccupied(tile) ||
                        (tiles.GetTilePropertyFlag(tile) & ~TilePropertyFlag.IsLand) != TilePropertyFlag.None)
                        return false;
                }
            return true;
        }

        private static void SetSoil(GameTileManagerAPI tiles, (int X, int Y) site, TileType type, Dictionary<int, TileType> original)
        {
            for (int dx = -HalfWidth; dx < HalfWidth; dx++)
                for (int dy = -HalfWidth; dy < HalfWidth; dy++)
                {
                    int tile = tiles.GetTileId(site.X + dx, site.Y + dy);
                    original.Add(tile, tiles.GetTileType(tile));
                    tiles.SetTileType(tile, type);
                    Runner.Require(tiles.GetTileType(tile) == type, "could not set the fixture soil");
                }
        }
    }
}
