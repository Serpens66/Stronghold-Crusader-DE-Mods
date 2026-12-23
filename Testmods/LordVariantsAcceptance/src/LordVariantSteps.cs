using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using APIShared;
using APIShared.Presentation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.API.Components.Sprite;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;
using ExtenderGM = SHCDESE.Interop.GM;

namespace InGameTestFramework
{
    internal static class LordVariantSteps
    {
        internal const string VerifyStep = "LordVariants.Verify";
        private const string Group = "tile_buildings2";
        internal const int FileId = (int)ExtenderGM.GM_BUILDINGS2;
        // The three well frames have the same slots in each map rotation in this game build.
        internal const int AtlasFrame = 1001, SingleFrame = 1002, VanillaFrame = 1003;
        private const string DefaultOwner = FrameworkPlugin.Guid + ".variants.default";
        private const string OptInOwner = FrameworkPlugin.Guid + ".variants.optin";

        // Generated opaque 32x32 test swatches, one independent colour per provider.
        private const string AtlasPng = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAL0lEQVR4nO3OIQEAAAgDMIKQmTrEgxg3E/Or6b2kEhAQEBAQEBAQEBAQEBAQSAcesQiAiGO5ojUAAAAASUVORK5CYII=";
        private const string SinglePng = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAL0lEQVR4nO3OIQEAAAgDMNJQnJBIiHEzMb/a6UsqAQEBAQEBAQEBAQEBAQGBdOABytv8l3inLBIAAAAASUVORK5CYII=";
        private const string DefaultPng = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAMElEQVR4nO3OIQEAAAgDMHLQXxCCbhDjZmJ+1bOXVAICAgICAgICAgICAgICAunAA33C9IjNakxlAAAAAElFTkSuQmCC";
        private const string OptInPng = "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAYAAABzenr0AAAAL0lEQVR4nO3OIQEAAAgDMPLQg860gxg3E/Or3rmkEhAQEBAQEBAQEBAQEBAQSAceh2eYed/rl5wAAAAASUVORK5CYII=";
        private static readonly int[] Frames = { AtlasFrame, SingleFrame, VanillaFrame };
        private static readonly Dictionary<int, Sprite> Observed = new Dictionary<int, Sprite>();
        private static readonly Dictionary<int, Sprite> Sources = new Dictionary<int, Sprite>();
        private static string fixtureRoot;
        private static int owner, wellX, wellY;
        private static bool observing;
        private static Enums.Dircs expectedRotation;

        internal static void Register()
        {
            Runner.Register(VerifyStep, Verify);
            Runner.Register("LordVariants.Save", Save);
            Runner.Register("LordVariants.Reload", Reload);
        }

        // Called only for the explicit scenario, before the Extender runs its sprite-loading integration.
        // The installed test package owns this directory, so the runner's package rollback also covers crashes.
        internal static void ConfigureStartup(string pluginFolder)
        {
            fixtureRoot = Path.Combine(pluginFolder, "LordVariantFixture-" + Guid.NewGuid().ToString("N"));
            Application.quitting += CleanupFixture;
            string extender = Path.Combine(fixtureRoot, "Extender");
            WriteAtlas(Path.Combine(extender, "Atlas", Group), AtlasPng, new[] { AtlasFrame });
            string singles = Path.Combine(extender, "Sprites");
            Directory.CreateDirectory(singles);
            File.WriteAllBytes(Path.Combine(singles, FrameName(SingleFrame) + ".png"), Convert.FromBase64String(SinglePng));
            GameAssetManagerAPI.Instance.RegisterAssetProvider(FrameworkPlugin.Guid, extender);

            RegisterPackage("Default", DefaultOwner, DefaultPng, false);
            RegisterPackage("OptIn", OptInOwner, OptInPng, true);
            SetPackages(false);
            Runner.Require(PaintEvents.TryRegisterTileGraphic(FrameworkPlugin.Guid, "lord-variants-observer",
                ObserveTile, out string reason, order: 900, files: new[] { FileId }), reason);
        }

        private static void RegisterPackage(string directory, string guid, string png, bool optIn)
        {
            string path = Path.Combine(fixtureRoot, directory);
            WriteAtlas(Path.Combine(path, Group), png, Frames);
            string manifest = optIn
                ? @"{ ""allAi"": true, ""includeHumans"": true, ""replaceExtenderOverrides"": true }"
                : @"{ ""allAi"": true, ""includeHumans"": true }";
            File.WriteAllText(Path.Combine(path, "package.json"), manifest);
            Runner.Require(LordGraphicVariants.TryRegisterPackageFolder(guid, path, out string reason), reason);
        }

        internal static void SetPackages(bool optIn, bool active = true)
        {
            Runner.Require(LordGraphicVariants.TrySetActive(DefaultOwner, active && !optIn, out string reason), reason);
            Runner.Require(LordGraphicVariants.TrySetActive(OptInOwner, active && optIn, out reason), reason);
        }

        private static void WriteAtlas(string directory, string png, int[] frames)
        {
            var descriptions = new string[frames.Length];
            for (int i = 0; i < frames.Length; i++)
                descriptions[i] = "{\"name\":\"" + FrameName(frames[i]) + "\",\"rect\":{\"x\":0,\"y\":0,\"w\":32,\"h\":32}}";
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "atlas.png"), Convert.FromBase64String(png));
            File.WriteAllText(Path.Combine(directory, "atlas.json"), "{\"pixelsPerUnit\":64,\"frames\":[" +
                string.Join(",", descriptions) + "]}");
        }

        private static string FrameName(int image) => Group + " " + image.ToString(CultureInfo.InvariantCulture);

        private static void CleanupFixture()
        {
            try { Directory.Delete(fixtureRoot, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static IEnumerable<Wait> Verify(Step step)
        {
            var mission = FrameworkPlugin.LastContext;
            Runner.Require(mission != null && !mission.IsEditor && !mission.Mode.IsRealMultiplayer,
                "the variant fixture requires a local skirmish");
            CaptureSources();
            PlaceWell();
            FocusWell();

            foreach (Wait wait in CheckPaint("default", Enums.Dircs.North, false)) yield return wait;
            SetPackages(true);
            foreach (Enums.Dircs rotation in new[] { Enums.Dircs.North, Enums.Dircs.East, Enums.Dircs.South, Enums.Dircs.West })
                foreach (Wait wait in CheckPaint("opt-in", rotation, true)) yield return wait;
            GameSteps.CaptureScreenshot("lord-variants-opt-in");
            yield return new Delay(500);
            SetPackages(false);
            foreach (Wait wait in CheckPaint("restored", Enums.Dircs.North, false)) yield return wait;
        }

        private static unsafe void PlaceWell()
        {
            lock (WorldActions.Engine())
            {
                owner = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
                Runner.Require(owner > 0, "the local player is not ready");
                Runner.Require(BuildingAccess.TryGetById(GamePlayerManagerAPI.Instance.GetPlayerKeepId(owner),
                    out GameBuilding* keep, out _) && keep != null, "the local keep is not ready");
                Runner.Require(WorldActions.Place(owner, keep->r_TilePositionXBegin, keep->r_TilePositionYBegin, eMappers.MAPPER_WELL,
                    eStructs.STRUCT_WELL, 9, out wellX, out wellY), "unable to place the well by the test keep");
                VerifyWell();
            }
        }

        private static unsafe void VerifyWell()
        {
            var tiles = GameTileManagerAPI.Instance;
            int id = tiles.GetTileBuildingId(tiles.GetTileId(wellX, wellY));
            Runner.Require(id > 0 && BuildingAccess.TryGetById(id, out GameBuilding* building, out _) &&
                building->r_BuildingType == eStructs.STRUCT_WELL && building->r_PlayerIdOwner == owner,
                "the fixture tile does not belong to the local well");
            AcceptLog.Info("LORD_VARIANT_WELL player=" + owner + " building=" + id + " at=" + wellX + "," + wellY);
        }

        private static void FocusWell()
        {
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(wellX, wellY));
            PerfectPixelWithZoom.instance.SetZoomImmediate(2f);
        }

        private static void CaptureSources()
        {
            const BindingFlags staticPublic = BindingFlags.Static | BindingFlags.Public;
            const BindingFlags instancePublic = BindingFlags.Instance | BindingFlags.Public;
            var type = typeof(GamePlayerManagerAPI).Assembly.GetType("SHCDESE.API.GameSpriteManagerAPI");
            var instance = type?.GetProperty("Instance", staticPublic)?.GetValue(null);
            var get = type?.GetMethod("TryGetCustomMaterials", instancePublic, null,
                new[] { typeof(int), typeof(Material[]).MakeByRefType(), typeof(SpriteMaterialMode).MakeByRefType() }, null);
            Runner.Require(instance != null && get != null && spriteLoader.instance != null, "missing live sprite loader or Extender material registry");
            foreach (int image in Frames)
            {
                Sprite sprite = spriteLoader.instance.GetGMSprite(Enums.GM.GM_BUILDINGS2, image);
                Runner.Require(sprite != null && sprite.name == FrameName(image), "unexpected source sprite at well frame " + image);
                object[] lookup = { sprite.GetInstanceID(), null, SpriteMaterialMode.Auto };
                bool registered = (bool)get.Invoke(instance, lookup);
                Runner.Require(registered == (image != VanillaFrame), "unexpected Extender ownership for well frame " + image);
                Sources[image] = sprite;
                AcceptLog.Info("LORD_VARIANT_SOURCE image=" + image + " extender=" + registered + " texture=" + sprite.texture.name);
            }
        }

        private static IEnumerable<Wait> CheckPaint(string phase, Enums.Dircs rotation, bool optIn)
        {
            Observed.Clear();
            expectedRotation = rotation;
            observing = true;
            try
            {
                GameMap.instance.setMapRotation(rotation, wellX, wellY, force: true);
                yield return new Until("visible well frames in " + rotation + " (" + phase + ")", () => Observed.Count == Frames.Length);
            }
            finally { observing = false; }
            foreach (int image in Frames)
            {
                Sprite actual = Observed[image];
                bool changed = optIn || image == VanillaFrame;
                bool isVariant = actual != null && actual.texture != null &&
                    actual.texture.name.StartsWith("LordVariant_", StringComparison.Ordinal);
                Runner.Require(changed ? isVariant && !ReferenceEquals(actual, Sources[image]) : ReferenceEquals(actual, Sources[image]),
                    "unexpected paint for frame " + image + " in " + rotation + " (" + phase + ")");
            }
            AcceptLog.Info("LORD_VARIANT_PAINT phase=" + phase + " rotation=" + rotation +
                " atlas=" + (optIn ? "replaced" : "preserved") + " individual=" + (optIn ? "replaced" : "preserved") +
                " vanilla=replaced");
        }

        private static void ObserveTile(ref TileGraphicPaint paint)
        {
            if (!observing || paint.Pass != TileGraphicPass.VisibleTile || GameMap.instance.CurrentRotation() != expectedRotation) return;
            if (paint.Image < AtlasFrame || paint.Image > VanillaFrame || paint.Tile == null) return;
            if (Math.Abs(paint.Tile.gameMapX - wellX) > 3 || Math.Abs(paint.Tile.gameMapY - wellY) > 3) return;
            Observed[paint.Image] = paint.Tile.tileImage;
        }

        private static string SavePath()
        {
            Runner.Require(Guid.TryParseExact(AcceptLog.RunId, "N", out Guid id) && id != Guid.Empty,
                "the test runner must assign a nonempty GUID to own its save");
            return Path.Combine(ConfigSettings.GetSavesPath(), "SerpAcceptance-" + id.ToString("N") + ".sav");
        }

        private static IEnumerable<Wait> Save(Step step)
        {
            string path = SavePath();
            Runner.Require(!File.Exists(path), "the fixture save already exists");
            yield return new Until("game safe to save", () => Director.instance.SafeToSave());
            var camera = CameraControls2D.instance;
            var screen = camera.getScreenXYForSaveCentring(1, 1);
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, centreX, centreY, false, false, false),
                "the game rejected the well fixture save");
            yield return new Until("well fixture save written", () => File.Exists(path) && new FileInfo(path).Length > 0);
        }

        private static IEnumerable<Wait> Reload(Step step)
        {
            foreach (Wait wait in GameSteps.LoadSave(new Step { Args = new[] { SavePath() } })) yield return wait;
            lock (WorldActions.Engine()) VerifyWell();
            FocusWell();
            SetPackages(true);
            foreach (Wait wait in CheckPaint("reloaded", Enums.Dircs.North, true)) yield return wait;
        }
    }
}
