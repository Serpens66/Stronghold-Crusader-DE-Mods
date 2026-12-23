using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using APIShared;
using APIShared.Presentation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using TilePosition = System.Numerics.Vector2;

namespace InGameTestFramework
{
    internal static class LordVariantTeamColourSteps
    {
        private const string StepName = "LordVariants.TeamColour";
        private const string Group = "anim_windmill";
        private const int FileId = (int)SHCDESE.Interop.GM.GM_WINDMILL_ANIMS;
        private const int ProbeId = 9_000_002;
        private const string Owner = FrameworkPlugin.Guid + ".variants.windmill";

        // Generated opaque fixture artwork. The atlas and mask have independently known pixel values.
        private const string AtlasPng = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAL0lEQVR4nO3OIQEAAAgDMIKQmTrEgxg3E/Or6b2kEhAQEBAQEBAQEBAQEBAQSAcesQiAiGO5ojUAAAAASUVORK5CYII=";
        private const string MaskPng = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAL0lEQVR4nO3OIQEAAAgDMNJQnJBIiHEzMb/a6UsqAQEBAQEBAQEBAQEBAQGBdOABytv8l3inLBIAAAAASUVORK5CYII=";

        private static Mill mill;
        private static Sample sample;
        private static bool requireVariant, controlled;
        private static GameMap probeMap;

        internal static void Register() => Runner.Register(StepName, Verify);

        private static IEnumerable<Wait> Verify(Step step)
        {
            var mission = FrameworkPlugin.LastContext;
            Runner.Require(mission != null && !mission.IsEditor && !mission.Mode.IsRealMultiplayer,
                "the windmill fixture requires a local skirmish");

            var site = Path.Combine(Path.GetDirectoryName(typeof(FrameworkPlugin).Assembly.Location),
                "LordVariantWindmill-" + Guid.NewGuid().ToString("N"));
            bool registered = false;
            try
            {
                WriteFixture(site);
                Runner.Require(LordGraphicVariants.TryRegisterPackageFolder(Owner, site, out string reason), reason);
                registered = true;
                Runner.Require(LordGraphicVariants.TrySetActive(Owner, false, out reason), reason);
                Runner.Require(PaintEvents.TryRegisterLayer(PaintLayer.BuildingAnim, FrameworkPlugin.Guid,
                    "lord-variant-windmill-observer", Observe, out reason, order: 900, files: new[] { FileId }), reason);

                Mill[] targets = PlaceMills();
                var nativeFrames = new int[targets.Length];
                var vanilla = new Sample[targets.Length];
                for (int i = 0; i < targets.Length; i++)
                {
                    foreach (var wait in WatchNative(targets[i])) yield return wait;
                    nativeFrames[i] = sample.Frame;
                    Runner.Require(sample.Material.shader != null && sample.Material.shader.name == "Unlit/TeamColour",
                        "vanilla windmill animation must use the team-colour shader");
                    AcceptLog.Info("LORD_VARIANT_WINDMILL_NATIVE player=" + targets[i].Player +
                        " image=" + sample.Frame + " drawColour=" + sample.DrawColour + " tint=" + sample.Colour);

                    // The natural windmill blades use colour 0 for both players. Exercise distinct
                    // palette inputs on the same live layer path using the frame observed at each mill.
                    PaintControlled(targets[i], nativeFrames[i], variant: false);
                    vanilla[i] = sample;
                    RemoveProbe();
                    AcceptLog.Info("LORD_VARIANT_WINDMILL_BASELINE player=" + targets[i].Player +
                        " image=" + sample.Frame + " drawColour=" + sample.DrawColour + " tint=" + sample.Colour);
                }
                Runner.Require(vanilla[0].DrawColour != vanilla[1].DrawColour &&
                    !vanilla[0].Colour.Equals(vanilla[1].Colour),
                    "the controlled vanilla draws did not use distinct palette colours");

                Runner.Require(LordGraphicVariants.TrySetActive(Owner, true, out reason), reason);
                for (int i = 0; i < targets.Length; i++)
                {
                    Mill target = targets[i];
                    CentreCamera(target);
                    yield return new Until("visible windmill animation row for player " + target.Player,
                        () => IsAnimationRowVisible(target));
                    PaintControlled(target, nativeFrames[i], variant: true);
                    var mask = sample.Material.GetTexture("_TeamMask") as Texture2D;
                    Runner.Require(sample.Material.shader != null && sample.Material.shader.name == "Unlit/TeamColour" &&
                        mask != null && mask.name == "LordVariant_atlas_m" && mask.width == 32 && mask.height == 32,
                        "the active windmill did not use the imported team-colour mask");
                    RequireGpuPixel(sample.Sprite.texture, new Color32(142, 28, 183, 255));
                    RequireGpuPixel(mask, new Color32(247, 163, 38, 255));
                    Runner.Require(sample.DrawColour == vanilla[i].DrawColour && sample.Colour.Equals(vanilla[i].Colour),
                        "the replacement changed the live vanilla player colour for player " + targets[i].Player);
                    AcceptLog.Info("LORD_VARIANT_WINDMILL_PASS player=" + targets[i].Player +
                        " image=" + sample.Frame + " drawColour=" + sample.DrawColour + " tint=" + sample.Colour +
                        " atlas=" + sample.Sprite.texture.name + " mask=" + mask.name);
                    GameSteps.CaptureScreenshot("lord-variant-windmill-" + targets[i].Player.ToString(CultureInfo.InvariantCulture));
                    yield return new Delay(500);
                    RemoveProbe();
                }
            }
            finally
            {
                RemoveProbe();
                mill = default;
                sample = null;
                if (registered) LordGraphicVariants.TrySetActive(Owner, false, out _);
                TryDeleteFixture(site);
            }
        }

        private static void RequireGpuPixel(Texture2D texture, Color32 expected)
        {
            Runner.Require(!texture.isReadable, texture.name + " still has a CPU pixel copy");
            // Some uploaded PNG formats can be sampled but cannot be read back directly.
            bool srgb = GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat);
            var previousTarget = RenderTexture.active;
            bool previousSrgbWrite = GL.sRGBWrite;
            var target = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32,
                srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            Texture2D pixel = null;
            try
            {
                GL.sRGBWrite = srgb && QualitySettings.activeColorSpace == ColorSpace.Linear;
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false, linear: !srgb);
                pixel.ReadPixels(new Rect(16, 16, 1, 1), 0, 0, false);
                Color32 actual = pixel.GetPixel(0, 0);
                Runner.Require(actual.Equals(expected), texture.name + " pixel was " + actual + ", expected " + expected);
            }
            finally
            {
                RenderTexture.active = previousTarget;
                GL.sRGBWrite = previousSrgbWrite;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(pixel);
            }
        }

        private static void WriteFixture(string site)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var rows = typeof(spriteLoader).GetField("gmSprites", flags)?.GetValue(spriteLoader.instance) as Sprite[][];
            Runner.Require(rows != null && FileId < rows.Length && rows[FileId] != null,
                "the live windmill animation atlas is unavailable");
            var frames = new List<string>();
            int logged = 0;
            Sprite[] source = rows[FileId];
            // Vanilla addGMFile(74, "anim_windmill", ..., dashFormat: true) installs names
            // anim_windmill-N in primary slot N. The importer accepts the canonical group + space form.
            for (int slot = 0; slot < source.Length; slot++)
            {
                Sprite frame = source[slot];
                if (frame == null) continue;
                if (logged++ < 3)
                    AcceptLog.Info("LORD_VARIANT_WINDMILL_SOURCE slot=" + slot + " name=" + frame.name);
                string number = slot.ToString(CultureInfo.InvariantCulture);
                if (!string.Equals(frame.name, Group + "-" + number, StringComparison.Ordinal)) continue;
                frames.Add("{\"name\":\"" + Group + " " + number + "\",\"rect\":{\"x\":0,\"y\":0,\"w\":32,\"h\":32}}");
            }
            Runner.Require(frames.Count > 1, "the live windmill atlas has no identifiable animation frames");

            string dir = Path.Combine(site, Group);
            Directory.CreateDirectory(dir);
            System.IO.File.WriteAllBytes(Path.Combine(dir, "atlas.png"), Convert.FromBase64String(AtlasPng));
            System.IO.File.WriteAllBytes(Path.Combine(dir, "atlas_m.png"), Convert.FromBase64String(MaskPng));
            System.IO.File.WriteAllText(Path.Combine(dir, "atlas.json"), "{\"pixelsPerUnit\":64,\"frames\":[" +
                string.Join(",", frames) + "]}");
            System.IO.File.WriteAllText(Path.Combine(site, "package.json"), "{\"allAi\":true,\"includeHumans\":true}");
        }

        private static void TryDeleteFixture(string site)
        {
            try { if (Directory.Exists(site)) Directory.Delete(site, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static unsafe Mill[] PlaceMills()
        {
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                int local = players.GetLocalPlayerId();
                Runner.Require(local > 0, "the local player is not ready");
                var nonlocal = new List<int>();
                for (int player = 1; player <= GamePlayerManagerAPI.MAX_PLAYERS; player++)
                    if (player != local && players.GetPlayerKeepId(player) > 0) nonlocal.Add(player);
                Runner.Require(nonlocal.Count == 1, "fixture requires exactly one opponent with a keep");
                return new[] { PlaceMill(local), PlaceMill(nonlocal[0]) };
            }
        }

        private static unsafe Mill PlaceMill(int player)
        {
            int id = GamePlayerManagerAPI.Instance.GetPlayerKeepId(player);
            Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* keep, out _) &&
                keep->r_PlayerIdOwner == player, "the player's keep is not available");
            Runner.Require(WorldActions.Place(player, keep->r_TilePositionXBegin, keep->r_TilePositionYBegin,
                eMappers.MAPPER_MILL, eStructs.STRUCT_MILL, 9, out int x, out int y),
                "unable to place the windmill for player " + player);
            var tiles = GameTileManagerAPI.Instance;
            Runner.Require(tiles.IsTileInsideMapBounds(x, y), "the placed windmill is outside the playable map");
            int buildingId = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
            Runner.Require(BuildingAccess.TryGetById(buildingId, out GameBuilding* placed, out _) &&
                placed->r_BuildingType == eStructs.STRUCT_MILL && placed->r_PlayerIdOwner == player,
                "the windmill placement did not create its expected building record");
            AcceptLog.Info("LORD_VARIANT_WINDMILL_SITE player=" + player + " building=" + buildingId + " at=" + x + "," + y);
            return new Mill(player, buildingId, x, y);
        }

        private static void Focus(Mill target)
        {
            CentreCamera(target);
            GameMap.instance.setMapRotation(Enums.Dircs.North, target.X, target.Y, force: true);
        }

        private static void CentreCamera(Mill target)
        {
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new TilePosition(target.X, target.Y));
            PerfectPixelWithZoom.instance.SetZoomImmediate(2f);
        }

        private static bool IsAnimationRowVisible(Mill target)
        {
            var map = GameMap.instance;
            var pool = ObjectPool.instance;
            if (map == null || pool == null) return false;
            map.mapGameTileToTilemapCoord(target.X, target.Y, out int x, out int y);
            // addUpdateBuildingAnim leases its renderer under this pool row. Setting the camera
            // queues a move, so a newly leased renderer can still be hidden by its parent.
            return pool.IsContainerActive(map.getRow(x, y, 0), map.getColumn(x, y));
        }

        private static IEnumerable<Wait> WatchNative(Mill target)
        {
            sample = null;
            requireVariant = false;
            controlled = false;
            mill = target;
            try
            {
                Focus(target);
                yield return new Until("vanilla windmill for player " + target.Player, () => sample != null);
            }
            finally { mill = default; }
        }

        private static void PaintControlled(Mill target, int frame, bool variant)
        {
            lock (WorldActions.Engine())
            {
                var map = GameMap.instance;
                var field = typeof(GameMap).GetField("buildingAnims", BindingFlags.Instance | BindingFlags.NonPublic);
                var anims = field?.GetValue(map) as Dictionary<int, BuildingAnim>;
                Runner.Require(anims != null && !anims.ContainsKey(ProbeId), "the controlled windmill draw ID is already in use");
                map.mapGameTileToTilemapCoord(target.X, target.Y, out int x, out int y);
                var tile = map.getMapTile(x, y);
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(tile != null && tiles.GetTileBuildingId(tiles.GetTileId(tile.gameMapX, tile.gameMapY)) == target.BuildingId,
                    "the controlled draw does not target the verified mill");
                sample = null;
                requireVariant = variant;
                controlled = true;
                mill = target;
                probeMap = map;
                try
                {
                    map.addUpdateBuildingAnim(ProbeId, x, y, 0, 0, 0, FileId, frame, target.Player, 0, 0);
                    Runner.Require(sample != null, (variant ? "patched" : "vanilla") +
                        " controlled windmill draw was not observed for player " + target.Player);
                }
                finally { mill = default; }
            }
        }

        private static void RemoveProbe()
        {
            var map = probeMap;
            probeMap = null;
            if (map != null && ReferenceEquals(map, GameMap.instance))
                map.deleteBuildingAnim(ProbeId);
        }


        private static void Observe(ref LayerPaint paint)
        {
            if (mill.Player == 0 || sample != null || controlled != (paint.ObjectId == ProbeId)) return;
            var tile = paint.Map?.getMapTile(paint.X, paint.Y);
            if (tile == null || Math.Abs(tile.gameMapX - mill.X) > 3 || Math.Abs(tile.gameMapY - mill.Y) > 3) return;
            var renderer = paint.Renderer;
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) return;
            var sprite = renderer.sprite;
            var material = renderer.sharedMaterial;
            if (sprite == null || sprite.texture == null || material == null) return;
            bool variant = sprite.texture.name == "LordVariant_atlas";
            if (variant != requireVariant) return;
            sample = new Sample(paint.Image, paint.Colour, renderer.color, sprite, material);
        }

        private readonly struct Mill
        {
            internal Mill(int player, int buildingId, int x, int y) { Player = player; BuildingId = buildingId; X = x; Y = y; }
            internal int Player { get; }
            internal int BuildingId { get; }
            internal int X { get; }
            internal int Y { get; }
        }

        private sealed class Sample
        {
            internal Sample(int frame, int drawColour, Color colour, Sprite sprite, Material material)
            {
                Frame = frame;
                DrawColour = drawColour;
                Colour = colour;
                Sprite = sprite;
                Material = material;
            }

            internal int Frame { get; }
            internal int DrawColour { get; }
            internal Color Colour { get; }
            internal Sprite Sprite { get; }
            internal Material Material { get; }
        }
    }
}
