using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CrusaderDE;
using Noesis;
using UnityEngine;

namespace InGameTestFramework
{
    internal static class PingMinimapTransformSteps
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
        private const int MinimumRadarSize = 124;

        internal static void Register() => Runner.Register("PingTest.MinimapTransform", Verify);

        private static IEnumerable<Wait> Verify(Step step)
        {
            int x = step.Int(0), y = step.Int(1);
            string label = step.Arg(2);
            var runtime = PingTestSteps.Runtime();
            yield return new Until("live map-ping runtime", () => (bool)Read(runtime, "Ready"));
            Runner.Require((bool)Read(runtime, "Enabled") && Director.instance.SimRunning,
                "The minimap transform test requires enabled map pings and a live simulation");
            var map = GameMap.instance;
            var camera = CameraControls2D.instance;
            var main = MainViewModel.Instance;
            var view = Read(runtime, "view");
            var markers = (IList)Read(view, "markers");
            var projection = new DisplayedProjection(runtime);
            int originalSize = map.RadarMapWidth;
            Enums.Dircs originalRotation = map.CurrentRotation();
            int originalCentreX = -1, originalCentreY = -1;
            map.getRotationCentre(ref originalCentreX, ref originalCentreY);
            float originalCameraX = camera.getCameraXPos(), originalCameraY = camera.getCameraYPos();
            try
            {
                // The preceding Noesis click can keep the ping tooltip over the minimap.
                FatControler.instance.NGview.MouseMove(Screen.width / 2, Screen.height / 2);
                yield return new Delay(350);
                CenterOn(map, camera, x, y);
                while (map.RadarMapWidth > MinimumRadarSize)
                {
                    int previous = map.RadarMapWidth;
                    main.ButtonRadarZoomCommand.Execute("1");
                    Runner.Require(map.RadarMapWidth < previous, "Vanilla minimap zoom-in did not reduce the texture");
                }
                main.ButtonRadarZoomCommand.Execute("2");
                int wideSize = map.RadarMapWidth;
                Runner.Require(wideSize > MinimumRadarSize, "Fixture map is too small to test two minimap zoom sizes");
                yield return new Until("centered target in the larger displayed radar texture", () =>
                    projection.Refresh(wideSize) && InMiddle(projection.Point(x, y)));

                int player = main.IsMapEditorMode ? EditorDirector.instance.ActivePlayerID : GameData.Instance.playerID;
                int before = markers.Count;
                var show = runtime.GetType().GetMethod("Show", Instance);
                Runner.Require(show != null, "Map-ping display entry is unavailable");
                show.Invoke(runtime, new object[] { x, y, player });
                Runner.Require(markers.Count == before + 1, "The fixture tile did not produce one local marker");
                object marker = markers[before];
                var visual = new MarkerVisual(marker);
                yield return new Until("world and radar pulse aligned at the center", () =>
                    projection.Refresh(wideSize) && visual.Centered(projection.Point(x, y), WorldAnchor(map, x, y)));
                GameSteps.CaptureScreenshot(label + "-centered");
                yield return new Delay(350);

                double wideUnitsPerTile = projection.Axis(x, y).magnitude;
                main.ButtonRadarZoomCommand.Execute("1");
                yield return new Until("same marker in the zoomed-in displayed radar frame", () =>
                    projection.Refresh(MinimumRadarSize) && visual.Centered(projection.Point(x, y), WorldAnchor(map, x, y)));
                Vector2 beforeAxis = projection.Axis(x, y);
                Runner.Require(Math.Abs(beforeAxis.magnitude / wideUnitsPerTile - wideSize / (double)MinimumRadarSize) < 0.06,
                    "The visible ping did not scale with the live radar zoom");

                map.RotateMapRight();
                yield return new Until("same marker follows the completed Vanilla rotation", () =>
                    map.CurrentRotation() != originalRotation && projection.Refresh(MinimumRadarSize) &&
                    Vector2.Angle(beforeAxis, projection.Axis(x, y)) > 45 &&
                    visual.Centered(projection.Point(x, y), WorldAnchor(map, x, y)));
                GameSteps.CaptureScreenshot(label + "-rotated");
                yield return new Delay(350);

                foreach (var wait in PanTo(map, camera, projection, x, y, new Vector2(1f, 0.53f), 0.015f))
                    yield return wait;
                yield return new Until("partial edge glow across the clipped boundary", () =>
                    projection.Refresh(MinimumRadarSize) && visual.Edge(projection.Point(x, y), false));
                GameSteps.CaptureScreenshot(label + "-edge");
                yield return new Delay(180);

                foreach (var wait in PanTo(map, camera, projection, x, y, new Vector2(1.09f, 0.53f), 0.025f))
                    yield return wait;
                yield return new Until("fully shown right-edge hint with a clipped advancing wave", () =>
                    projection.Refresh(MinimumRadarSize) && visual.Edge(projection.Point(x, y), true));
                GameSteps.CaptureScreenshot(label + "-outside");
                yield return new Delay(350);

                CenterOn(map, camera, x, y);
                yield return new Until("same marker returns to the middle and drops the edge glow", () =>
                    projection.Refresh(MinimumRadarSize) && visual.Centered(projection.Point(x, y), WorldAnchor(map, x, y)));
                Runner.Require(markers.Contains(marker) && (int)Read(marker, "X") == x && (int)Read(marker, "Y") == y &&
                    (long)Read(marker, "Start") == visual.Start,
                    "The marker or its animation restarted while the views moved");
                GameSteps.CaptureScreenshot(label + "-returned");
                yield return new Delay(350);
                AcceptLog.Info($"PING_MINIMAP_TRANSFORM tile={x},{y} zoom={wideSize}->{MinimumRadarSize} " +
                    $"rotation={originalRotation}->{map.CurrentRotation()} clipping=True partialGlow=True exteriorGlow=True returned=True");
            }
            finally
            {
                if (ReferenceEquals(GameMap.instance, map))
                {
                    if (map.RadarMapWidth != originalSize)
                        map.changeRadarMapSize(originalSize - map.RadarMapWidth);
                    if (map.CurrentRotation() != originalRotation || map.PendingRotation() != originalRotation)
                        map.setMapRotation(originalRotation, originalCentreX, originalCentreY, force: true);
                    else
                        camera.setCameraPos(originalCameraX, originalCameraY);
                    map.PreCalcScreenCentre();
                }
            }
        }

        private static IEnumerable<Wait> PanTo(GameMap map, CameraControls2D camera, DisplayedProjection projection,
            int x, int y, Vector2 target, float tolerance)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                yield return new Until("a displayed projection for moving the camera", () => projection.Refresh(MinimumRadarSize));
                Vector2 current = projection.Point(x, y);
                Vector2 drift = current - target;
                if (Math.Abs(drift.x) <= tolerance && Math.Abs(drift.y) <= 0.08f) yield break;

                Vector2 xAxis = projection.Axis(x, y);
                Vector2 yAxis = projection.Point(x, y + 1) - current;
                double det = xAxis.x * yAxis.y - xAxis.y * yAxis.x;
                Runner.Require(Math.Abs(det) > 0.000001, "Displayed radar basis is degenerate");
                int centreX = -1, centreY = -1;
                map.getRotationCentre(ref centreX, ref centreY);
                Runner.Require(centreX >= 0 && centreY >= 0, "The current camera center has no valid map tile");
                int dx = (int)Math.Round((drift.x * yAxis.y - drift.y * yAxis.x) / det);
                int dy = (int)Math.Round((xAxis.x * drift.y - xAxis.y * drift.x) / det);
                CenterOn(map, camera, centreX + dx, centreY + dy);
                yield return new Delay(325);
            }
            Runner.Require(projection.Refresh(MinimumRadarSize) &&
                Math.Abs(projection.Point(x, y).x - target.x) <= tolerance &&
                Math.Abs(projection.Point(x, y).y - target.y) <= 0.08,
                $"Could not move fixture tile {x},{y} to the requested radar boundary {target}");
        }

        private static void CenterOn(GameMap map, CameraControls2D camera, int x, int y)
        {
            Vector3 world = WorldAnchor(map, x, y);
            camera.setCameraPos(world.x, world.y);
            map.PreCalcScreenCentre();
        }

        private static Vector3 WorldAnchor(GameMap map, int x, int y)
        {
            map.mapGameTileToTilemapCoord(x, y, out int cellX, out int cellY);
            GameMapTile tile = map.getMapTile(cellX, cellY);
            Runner.Require(tile != null && tile.gameMapX == x && tile.gameMapY == y,
                $"Fixture tile {x},{y} is unavailable; choose an interior map tile");
            float worldX = 0, worldY = 0;
            TilemapManager.instance.translateTileToScreenCoords(cellX, cellY, 1, ref worldX, ref worldY);
            return new Vector3(worldX, worldY + tile.testHeight, 0);
        }

        private static bool InMiddle(Vector2 point) =>
            point.x >= 0.25f && point.x <= 0.75f && point.y >= 0.25f && point.y <= 0.75f;

        private static object Read(object owner, string member) =>
            GameSteps.Read(owner.GetType(), owner, member, BindingFlags.Instance);

        private sealed class DisplayedProjection
        {
            private readonly MethodInfo get, normalized;
            private readonly FieldInfo width;
            private readonly object[] output = { null };

            internal DisplayedProjection(object runtime)
            {
                var assembly = runtime.GetType().Assembly;
                var capture = assembly.GetType("BugfixesAndQoL.MapPings.RadarCapture", true);
                var projection = assembly.GetType("BugfixesAndQoL.MapPings.RadarProjection", true);
                get = capture.GetMethod("TryGet", Static);
                normalized = projection.GetMethod("Normalized", Instance);
                width = projection.GetField("width", Instance);
                Runner.Require(get != null && normalized != null && width != null,
                    "Displayed radar projection contract is unavailable");
            }

            internal bool Refresh(int textureSize) => (bool)get.Invoke(null, output) && (int)width.GetValue(output[0]) == textureSize;

            internal Vector2 Point(int x, int y)
            {
                object point = normalized.Invoke(output[0], new object[] { (double)x, (double)y });
                return new Vector2((float)(double)Read(point, "X"), (float)(double)Read(point, "Y"));
            }

            internal Vector2 Axis(int x, int y) => Point(x + 1, y) - Point(x, y);
        }

        private sealed class MarkerVisual
        {
            private readonly Ellipse worldCore, radarCore, first, second, edgeCore, edgeGlow;
            internal readonly long Start;

            internal MarkerVisual(object marker)
            {
                object world = Read(marker, "World");
                object radar = Read(marker, "Radar");
                worldCore = (Ellipse)Read(world, "Core");
                radarCore = (Ellipse)Read(radar, "Core");
                first = (Ellipse)Read(radar, "firstRing");
                second = (Ellipse)Read(radar, "secondRing");
                edgeCore = (Ellipse)Read(marker, "EdgeCore");
                edgeGlow = (Ellipse)Read(marker, "EdgeGlow");
                Start = (long)Read(marker, "Start");
            }

            internal bool Centered(Vector2 target, Vector3 world)
            {
                if (!InMiddle(target) || !RadarMatches(target) || !worldCore.IsVisible || worldCore.Opacity <= 0.2 ||
                    edgeCore.Opacity >= 0.001 || edgeGlow.Opacity >= 0.001 || !(worldCore.Parent is Canvas canvas) || Camera.main == null)
                    return false;
                if (first.Width < 12 || second.Width < 12 || first.Opacity <= 0.1 || second.Opacity <= 0.1)
                    return false;
                Vector3 pixel = Camera.main.WorldToScreenPoint(world);
                Point expected = canvas.PointFromScreen(new Point(pixel.x, Screen.height - pixel.y));
                return pixel.z > 0 && Vector2.Distance(ShapeCenter(worldCore), new Vector2(expected.X, expected.Y)) < 0.25f;
            }

            internal bool Edge(Vector2 target, bool outside)
            {
                if (!RadarMatches(target) || edgeCore.Opacity <= 0 || edgeGlow.Opacity <= 0) return false;
                var canvas = (Canvas)radarCore.Parent;
                Vector2 center = ShapeCenter(radarCore);
                float distance = center.x - canvas.Width;
                if (outside ? distance < 4 || distance >= Math.Max(first.Width, second.Width) / 2 :
                    Math.Abs(distance) >= 3)
                    return false;

                Vector2 hint = ShapeCenter(edgeCore);
                float expectedY = canvas.Height / 2 + (center.y - canvas.Height / 2) *
                    (canvas.Width / 2) / (center.x - canvas.Width / 2);
                double phase = (first.Width - 4) / 56;
                double unfadedGlow = 0.55 + 0.45 * Math.Cos(phase * Math.PI * 2);
                double measuredBlend = edgeCore.Opacity / unfadedGlow;
                return Math.Abs(hint.x - canvas.Width) < 0.15 && Math.Abs(hint.y - expectedY) < 0.15 &&
                    (outside ? measuredBlend > 0.95 : measuredBlend > 0.08 && measuredBlend < 0.92);
            }

            private bool RadarMatches(Vector2 target)
            {
                if (!(radarCore.Parent is Canvas canvas) || !canvas.IsVisible || !canvas.ClipToBounds ||
                    !first.IsVisible || !second.IsVisible || first.Opacity <= 0 || second.Opacity <= 0)
                    return false;
                var expected = new Vector2(canvas.Width * target.x, canvas.Height * target.y);
                return Vector2.Distance(ShapeCenter(radarCore), expected) < 0.15 &&
                    Vector2.Distance(ShapeCenter(first), expected) < 0.15 &&
                    Vector2.Distance(ShapeCenter(second), expected) < 0.15;
            }

            private static Vector2 ShapeCenter(Ellipse shape) =>
                new Vector2(Canvas.GetLeft(shape) + shape.Width / 2, Canvas.GetTop(shape) + shape.Height / 2);
        }
    }
}
