using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using APIShared;
using APIShared.Presentation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;

namespace InGameTestFramework
{
    internal static class LordVariantPerfSteps
    {
        internal const string MeasureStep = "LordVariants.Performance";
        private const int RowSize = 5, WellCount = RowSize * RowSize, Spacing = 4, Footprint = 3;
        private const int WarmupTurns = 4, MeasuredTurns = 16;
        // CreatePrefab's automatic variation, as used by WorldActions.Place.
        private const int AutomaticVariation = 0x0F;
        private static readonly Dictionary<(int x, int y), int> Tiles = new Dictionary<(int x, int y), int>();
        private static readonly List<(int x, int y)> WellCentres = new List<(int x, int y)>(WellCount);
        private static readonly int[] PaintedFrames = new int[WellCount];
        private static int centreX, centreY;
        private static bool sampling, expectVariants, incorrectPaint;
        private static Enums.Dircs expectedRotation;

        internal static void Register() => Runner.Register(MeasureStep, Measure);

        private static IEnumerable<Wait> Measure(Step step)
        {
            Runner.Require(FrameworkPlugin.LastContext?.Mode.IsRealMultiplayer == false, "measurement requires a local mission");
            LordVariantSteps.SetPackages(false, active: false);
            BuildCluster();
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(centreX, centreY));
            PerfectPixelWithZoom.instance.SetZoomImmediate(1f);
            Runner.Require(PaintEvents.TryRegisterTileGraphic(FrameworkPlugin.Guid, "lord-variants-measurement",
                ObserveTile, out string reason, order: 900, files: new[] { LordVariantSteps.FileId }), reason);
            yield return new Delay(750);
            AcceptLog.Info("LORD_VARIANT_PERF_FIXTURE wells=" + WellCount + " centre=" + centreX + "," + centreY +
                " size=" + Screen.width + "x" + Screen.height + " zoom=" + PerfectPixelWithZoom.instance.getZoom() +
                " warmupTurns=" + WarmupTurns + " measuredTurns=" + MeasuredTurns);

            for (int phase = 0; phase < 3; phase++)
            {
                bool active = phase == 1;
                LordVariantSteps.SetPackages(optIn: active, active: active);
                var frames = new List<double>(MeasuredTurns * 8);
                var turns = new List<double>(MeasuredTurns);
                for (int turn = 0; turn < WarmupTurns + MeasuredTurns; turn++)
                {
                    Enums.Dircs rotation = turn % 2 == 0 ? Enums.Dircs.East : Enums.Dircs.North;
                    bool collect = turn >= WarmupTurns;
                    foreach (Wait wait in CaptureTurn(rotation, active, collect ? frames : null, collect ? turns : null))
                        yield return wait;
                }
                frames.Sort();
                turns.Sort();
                AcceptLog.Info(string.Format(CultureInfo.InvariantCulture,
                    "LORD_VARIANT_PERF phase={0} enabled={1} wells={2} frames={3} frameP50ms={4:F2} frameP95ms={5:F2} turns={6} turnP50ms={7:F2} turnP95ms={8:F2}",
                    phase + 1, active, WellCount, frames.Count, Quantile(frames, 0.5), Quantile(frames, 0.95),
                    turns.Count, Quantile(turns, 0.5), Quantile(turns, 0.95)));
                if (active) GameSteps.CaptureScreenshot("lord-variants-perf-on");
                yield return new Delay(500);
            }
        }

        private static IEnumerable<Wait> CaptureTurn(Enums.Dircs rotation, bool active, List<double> frames, List<double> turns)
        {
            Array.Clear(PaintedFrames, 0, PaintedFrames.Length);
            incorrectPaint = false;
            expectedRotation = rotation;
            expectVariants = active;
            sampling = true;
            long start = Stopwatch.GetTimestamp(), previous = start;
            try
            {
                GameMap.instance.setMapRotation(rotation, centreX, centreY, force: true);
                int frameCount = 0;
                do
                {
                    yield return NextFrame.Instance;
                    long now = Stopwatch.GetTimestamp();
                    frames?.Add(ToMilliseconds(now - previous));
                    previous = now;
                    Runner.Require(++frameCount <= 60, "rotation did not repaint every fixture frame within 60 rendered frames");
                }
                while (Array.Exists(PaintedFrames, mask => mask != 7));
            }
            finally { sampling = false; }
            turns?.Add(ToMilliseconds(previous - start));
            Runner.Require(!incorrectPaint, "a measured well drew an unexpected package state");
            VerifyViewport();
        }

        private static void ObserveTile(ref TileGraphicPaint paint)
        {
            if (!sampling || paint.Pass != TileGraphicPass.VisibleTile || GameMap.instance.CurrentRotation() != expectedRotation) return;
            int frame = paint.Image - LordVariantSteps.AtlasFrame;
            if ((uint)frame >= 3 || paint.Tile == null || !Tiles.TryGetValue((paint.Tile.gameMapX, paint.Tile.gameMapY), out int well)) return;
            Sprite sprite = paint.Tile.tileImage;
            bool replaced = sprite != null && sprite.texture != null &&
                sprite.texture.name.StartsWith("LordVariant_", StringComparison.Ordinal);
            if (replaced != expectVariants) incorrectPaint = true;
            PaintedFrames[well] |= 1 << frame;
        }

        private static unsafe void BuildCluster()
        {
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                var tiles = GameTileManagerAPI.Instance;
                int owner = players.GetLocalPlayerId();
                Runner.Require(owner > 0, "the local player is not ready");
                Runner.Require(BuildingAccess.TryGetById(players.GetPlayerKeepId(owner), out GameBuilding* keep, out _) &&
                    keep != null, "the local keep is not ready");
                Runner.Require(FindFlatCluster(tiles, keep->r_TilePositionXBegin, keep->r_TilePositionYBegin, out int anchorX, out int anchorY),
                    "no empty flat 5x5 well cluster within 40 tiles of the verified keep");
                centreX = anchorX + (RowSize - 1) * Spacing / 2 + Footprint / 2;
                centreY = anchorY + (RowSize - 1) * Spacing / 2 + Footprint / 2;
                int scale = BuildingScales.GetScale(eMappers.MAPPER_WELL);
                for (int row = 0; row < RowSize; row++)
                    for (int column = 0; column < RowSize; column++)
                    {
                        int x = anchorX + column * Spacing, y = anchorY + row * Spacing;
                        GameBuildingManagerAPI.Instance.CreatePrefab(owner, x, y, eMappers.MAPPER_WELL, scale, AutomaticVariation, true, false);
                        int id = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
                        Runner.Require(id > 0 && BuildingAccess.TryGetById(id, out GameBuilding* well, out _) &&
                            well->r_BuildingType == eStructs.STRUCT_WELL && well->r_PlayerIdOwner == owner,
                            "well construction rejected at " + x + "," + y);
                        int index = WellCentres.Count;
                        WellCentres.Add((x + Footprint / 2, y + Footprint / 2));
                        for (int dy = 0; dy < Footprint; dy++)
                            for (int dx = 0; dx < Footprint; dx++)
                            {
                                Runner.Require(tiles.GetTileBuildingId(tiles.GetTileId(x + dx, y + dy)) == id, "well footprint differs");
                                Tiles.Add((x + dx, y + dy), index);
                            }
                    }
            }
        }

        private static bool FindFlatCluster(GameTileManagerAPI tiles, int originX, int originY, out int x, out int y)
        {
            for (int radius = 12; radius <= 40; radius++)
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;
                        x = originX + dx;
                        y = originY + dy;
                        if (IsFlatSite(tiles, x, y)) return true;
                    }
            x = y = 0;
            return false;
        }

        private static bool IsFlatSite(GameTileManagerAPI tiles, int anchorX, int anchorY)
        {
            if (!tiles.IsTileInsideMapBounds(anchorX, anchorY)) return false;
            int height = tiles.GetTileHeight(tiles.GetTileId(anchorX, anchorY));
            int extent = (RowSize - 1) * Spacing + Footprint;
            for (int dy = 0; dy < extent; dy++)
                for (int dx = 0; dx < extent; dx++)
                {
                    int x = anchorX + dx, y = anchorY + dy;
                    if (!tiles.IsTileInsideMapBounds(x, y)) return false;
                    int id = tiles.GetTileId(x, y);
                    if (tiles.GetTileHeight(id) != height || !tiles.IsTileWalkableAndUnoccupied(id)) return false;
                }
            return true;
        }

        private static void VerifyViewport()
        {
            Camera camera = Camera.main;
            GameMap map = GameMap.instance;
            foreach (var centre in WellCentres)
            {
                map.mapGameTileToTilemapCoord(centre.x, centre.y, out int x, out int y);
                Vector3 point = camera.WorldToViewportPoint(map.getSpritePosVector(x, y));
                Runner.Require(point.z > 0f && point.x > 0.05f && point.x < 0.95f && point.y > 0.05f && point.y < 0.95f,
                    "well cluster crossed the measured viewport at " + centre.x + "," + centre.y);
            }
        }

        private static double ToMilliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        private static double Quantile(List<double> values, double q) => values[(int)Math.Ceiling(values.Count * q) - 1];
    }
}
