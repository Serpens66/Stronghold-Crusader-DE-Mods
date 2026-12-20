using System;
using System.Collections.Generic;
using APIShared.Presentation;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Extensions;
using UnityEngine;

namespace Pathfinding.UnitCommands
{
    // Bridge art of a siege tower docked at a diagonal wall (option EnableDiagonalSiegeTowerDocking).
    // Vanilla draws a deploying tower as body (body_siege_tower images 1..8 = facing+1) plus bridge
    // (images 122..153 = 8 steps x 4 axis directions, final 81..84) and picks the bridge by facing/2,
    // so an odd (diagonal) facing shows an axis bridge. This replaces those bridge sprites with the 36
    // generated frames (tools/DiagonalSiegeBridge) through APIShared's shared SetBodySprite broker.
    // Presentation only: no simulation state is read or written, so every peer may draw differently.
    // The facing comes from the tower's own body sprite on the neighbouring layer: the bridge renderer
    // is either the chimp's main renderer (body on a child layer, view facings 0, 6, 7) or a child layer
    // (body on the parent's main renderer, facings 1..5).
    internal static class DiagonalSiegeBridgeArt
    {
        private const string AtlasPath = "Assets/DiagonalSiegeBridge/atlas.dds";
        private const string ManifestPath = "Assets/DiagonalSiegeBridge/atlas.json";
        private const string RegistrationId = "diagonal-siege-tower-bridge";
        private const global::Enums.GM TowerGm = global::Enums.GM.GM_BODY_SIEGE_TOWER;
        private const int Facings = 8, AxisDirections = 4, DeploySteps = 8, Steps = DeploySteps + 1;
        private const int FinalImage = 81, FirstDeployImage = 122, FirstBodyImage = 1;

        private static ManualLogSource log;
        private static Sprite[,] diagonalFrames;          // [odd facing / 2, step]
        private static Sprite[] bodySprites;              // Vanilla body sprite per facing
        private static Dictionary<Sprite, int> vanillaBridgeSteps; // Vanilla bridge sprite -> axis * Steps + step
        private static bool loadFailed, reported;

        internal static void Register(ManualLogSource logger)
        {
            log = logger;
            if (!PaintEvents.TryRegisterBodySprite(PathfindingPlugin.PluginGuid, RegistrationId, AfterBodyPaint,
                    out string reason, order: 0, files: new[] { (int)TowerGm }))
                Shared.DebugLogHelper.LogError(log, "Diagonal siege tower bridge art unavailable: " + reason);
        }

        private static void AfterBodyPaint(ref BodySpritePaint paint)
        {
            if (paint.IsClaimed || loadFailed) return;
            SpriteRenderer renderer = paint.Renderer;
            if (ReferenceEquals(renderer, null)) return;
            try
            {
                int image = paint.Image;
                if (image >= FirstBodyImage && image < FirstBodyImage + Facings)
                {
                    // Facing 7 draws the bridge on the main renderer, which is painted before the body layer
                    // exists on a new chimp: fix the parent's bridge once the odd body becomes known.
                    if (((image - FirstBodyImage) & 1) != 0 && TryLoad())
                        ReplaceBridge(renderer.transform.parent, image - FirstBodyImage);
                    return;
                }
                if (!IsBridgeImage(image, out _, out _) || !TryLoad()) return;
                int facing = FindBodyFacing(renderer.transform);
                if (facing < 0 || (facing & 1) == 0) return;
                if (!TryGetArt(renderer.sprite, facing, out Sprite art) || !paint.TryClaim()) return;
                renderer.sprite = art;
            }
            catch (Exception exception)
            {
                loadFailed = true;
                Shared.DebugLogHelper.LogError(log, "Diagonal siege tower bridge art disabled after an error: " + exception);
            }
        }

        // Replaces the bridge on another renderer of the same tower (outside its own paint, no claim exists).
        private static void ReplaceBridge(Transform target, int facing)
        {
            SpriteRenderer bridge = target != null ? target.GetComponent<SpriteRenderer>() : null;
            if (bridge != null && TryGetArt(bridge.sprite, facing, out Sprite art))
                bridge.sprite = art;
        }

        private static bool IsBridgeImage(int image, out int axis, out int step)
        {
            if (image >= FinalImage && image < FinalImage + AxisDirections)
            {
                axis = image - FinalImage;
                step = DeploySteps;
                return true;
            }
            if (image >= FirstDeployImage && image < FirstDeployImage + DeploySteps * AxisDirections)
            {
                axis = (image - FirstDeployImage) % AxisDirections;
                step = (image - FirstDeployImage) / AxisDirections;
                return true;
            }
            axis = step = -1;
            return false;
        }

        // Only an untouched Vanilla bridge sprite of the matching axis direction is replaced; another mod's art stays.
        private static bool TryGetArt(Sprite current, int facing, out Sprite art)
        {
            art = null;
            if (current == null || !vanillaBridgeSteps.TryGetValue(current, out int key)) return false;
            int axis = key / Steps, step = key % Steps;
            if (axis != facing / 2) return false;
            art = diagonalFrames[facing / 2, step];
            if (art != null && !reported)
            {
                reported = true;
                Shared.DebugLogHelper.LogInfo(log, $"Diagonal siege tower bridge art applied (facing {facing}, step {step}).");
            }
            return art != null;
        }

        private static int FindBodyFacing(Transform bridge)
        {
            for (int index = 0; index < bridge.childCount; index++)
            {
                int facing = FacingOf(bridge.GetChild(index));
                if (facing >= 0) return facing;
            }
            return FacingOf(bridge.parent);
        }

        private static int FacingOf(Transform candidate)
        {
            SpriteRenderer renderer = candidate != null ? candidate.GetComponent<SpriteRenderer>() : null;
            Sprite sprite = renderer != null ? renderer.sprite : null;
            if (sprite == null) return -1;
            for (int facing = 0; facing < Facings; facing++)
                if (ReferenceEquals(sprite, bodySprites[facing])) return facing;
            return -1;
        }

        private static bool TryLoad()
        {
            if (diagonalFrames != null) return true;
            if (loadFailed || spriteLoader.instance == null) return false;
            try
            {
                var bodies = new Sprite[Facings];
                for (int facing = 0; facing < Facings; facing++)
                    bodies[facing] = spriteLoader.instance.GetGMSprite(TowerGm, FirstBodyImage + facing - 1);
                var bridges = new Dictionary<Sprite, int>();
                for (int axis = 0; axis < AxisDirections; axis++)
                    for (int step = 0; step < Steps; step++)
                    {
                        int image = step == DeploySteps ? FinalImage + axis : FirstDeployImage + step * AxisDirections + axis;
                        Sprite vanilla = spriteLoader.instance.GetGMSprite(TowerGm, image - 1);
                        if (vanilla != null) bridges[vanilla] = axis * Steps + step;
                    }
                Sprite[,] frames = LoadAtlas();
                bodySprites = bodies;
                vanillaBridgeSteps = bridges;
                diagonalFrames = frames;
                Shared.DebugLogHelper.LogInfo(log, $"Diagonal siege tower bridge art loaded: {frames.Length} frames.");
                return true;
            }
            catch (Exception exception)
            {
                loadFailed = true;
                Shared.DebugLogHelper.LogError(log, "Diagonal siege tower bridge art could not be loaded; Vanilla bridges stay: " + exception.Message);
                return false;
            }
        }

        private static Sprite[,] LoadAtlas()
        {
            GameAssetManagerAPI assets = GameAssetManagerAPI.Instance;
            if (!assets.GetModFileBinaryContent(PathfindingPlugin.PluginGuid, AtlasPath, out byte[] bytes) || bytes == null)
                throw new InvalidOperationException("missing " + AtlasPath);
            if (!assets.GetModFileTextContent(PathfindingPlugin.PluginGuid, ManifestPath, out string json))
                throw new InvalidOperationException("missing " + ManifestPath);
            if (!TextureExtensions.IsDds(bytes)) throw new InvalidOperationException(AtlasPath + " is no DDS file");
            Texture2D texture = TextureExtensions.LoadDds(bytes) ?? throw new InvalidOperationException(AtlasPath + " could not be decoded");
            texture.name = "Pathfinding_DiagonalSiegeBridge";
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.hideFlags = HideFlags.HideAndDontSave;
            var manifest = Shared.DependencyFreeJson.Parse(json) as Dictionary<string, object>
                ?? throw new InvalidOperationException(ManifestPath + " is no JSON object");
            if (texture.width != ToInt(manifest["width"]) || texture.height != ToInt(manifest["height"]))
                throw new InvalidOperationException("atlas size differs from " + ManifestPath);
            float pixelsPerUnit = (float)Convert.ToDouble(manifest["pixelsPerUnit"], System.Globalization.CultureInfo.InvariantCulture);
            var frames = new Sprite[AxisDirections, Steps];
            foreach (object entry in (List<object>)manifest["frames"])
            {
                var frame = (Dictionary<string, object>)entry;
                int facing = ToInt(frame["facing"]), step = ToInt(frame["step"]);
                if ((facing & 1) == 0 || facing >= Facings || step < 0 || step >= Steps || frames[facing / 2, step] != null)
                    throw new InvalidOperationException("invalid frame " + frame["name"]);
                var rect = new Rect(ToInt(frame["x"]), ToInt(frame["y"]), ToInt(frame["w"]), ToInt(frame["h"]));
                if (rect.xMin < 0 || rect.yMin < 0 || rect.xMax > texture.width || rect.yMax > texture.height)
                    throw new InvalidOperationException("frame outside the atlas: " + frame["name"]);
                var pivot = new Vector2((float)Convert.ToDouble(frame["pivotX"], System.Globalization.CultureInfo.InvariantCulture),
                    (float)Convert.ToDouble(frame["pivotY"], System.Globalization.CultureInfo.InvariantCulture));
                Sprite sprite = Sprite.Create(texture, rect, pivot, pixelsPerUnit, 0, SpriteMeshType.FullRect);
                sprite.name = "Pathfinding_" + frame["name"];
                sprite.hideFlags = HideFlags.HideAndDontSave;
                frames[facing / 2, step] = sprite;
            }
            foreach (Sprite sprite in frames)
                if (sprite == null) throw new InvalidOperationException(ManifestPath + " lacks frames");
            return frames;
        }

        private static int ToInt(object value) => Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }
}
