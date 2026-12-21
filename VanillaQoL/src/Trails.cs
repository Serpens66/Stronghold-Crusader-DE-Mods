using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace VanillaQoL
{
    // One dynamic mesh. Only sample projectiles already presented by the game.
    internal static class Trails
    {
        private enum Missile { Arrow = 1, Crossbow = 7, Missile24 = 24 }
        private sealed class SpriteGeometry
        {
            internal Vector2[] Positions, UV;
            internal ushort[] Indices;
            internal int Batch;
        }
        private struct Point
        {
            internal Matrix4x4 Matrix;
            internal SpriteGeometry Geometry;
            internal Fly Owner;
            internal int Tick;
        }
        private static readonly Dictionary<int, Point> previous = new Dictionary<int, Point>();
        private static readonly Queue<Point> history = new Queue<Point>();
        private static readonly List<Vector3> vertices = new List<Vector3>();
        private static readonly List<Vector2> uv = new List<Vector2>();
        private static readonly List<Color32> colors = new List<Color32>();
        private static readonly Dictionary<Sprite, SpriteGeometry> geometry = new Dictionary<Sprite, SpriteGeometry>();
        private static readonly List<Material> materials = new List<Material>();
        private static readonly List<List<int>> batches = new List<List<int>>();
        private static Mesh mesh;
        private static MeshRenderer renderer;
        private static int publishedMaterials;
        private static int length, limit, tick;
        private static Enums.Dircs rotation;
        private static bool failed;

        internal static void Install(ConfigFile config)
        {
            length = config.Bind("Display", "TrailLength", 5, new ConfigDescription("Projectile history in display updates.",
                new AcceptableValueRange<int>(0,10))).Value;
            limit = config.Bind("Display", "TrailMaximum", 10000, new ConfigDescription("Maximum visible segments.",
                new AcceptableValueRange<int>(0,60000))).Value;
            if (length == 0 || limit == 0) return;
            foreach (var name in new[] {"newMapLoaded", "setMapRotation"})
                Plugin.Patches.Patch(AccessTools.Method(typeof(GameMap), name),
                    prefix: new HarmonyMethod(typeof(Trails), nameof(Reset)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director), "stopSimThread"),
                postfix: new HarmonyMethod(typeof(Trails), nameof(Reset)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(GameMap), "processTestMap"),
                postfix: new HarmonyMethod(typeof(Trails), nameof(Draw)));
        }

        private static void Reset()
        {
            previous.Clear();
            history.Clear();
            if (renderer != null) renderer.enabled = false;
            geometry.Clear();
            foreach (var mat in materials) if (mat != null) UnityEngine.Object.Destroy(mat);
            materials.Clear();
            batches.Clear();
            publishedMaterials = 0;
        }

        private static SpriteGeometry Resolve(Sprite sprite)
        {
            if (geometry.TryGetValue(sprite, out var cached)) return cached;
            var texture = sprite.texture;
            int batch = 0;
            while (batch < materials.Count && materials[batch].mainTexture != texture) batch++;
            if (batch == materials.Count)
            {
                materials.Add(new Material(Shader.Find("Sprites/Default")) { mainTexture = texture });
                batches.Add(new List<int>());
            }
            return geometry[sprite] = new SpriteGeometry { Positions = sprite.vertices, UV = sprite.uv,
                Indices = sprite.triangles, Batch = batch };
        }

        private static void Draw(GameMap __instance, Dictionary<int,Fly> ___flies)
        {
            if (failed || ___flies == null) return;
            if (___flies.Count == 0 && history.Count == 0)
            {
                if (previous.Count != 0) previous.Clear();
                return;
            }
            try
            {
                if (rotation != __instance.CurrentRotation())
                {
                    Reset();
                    rotation = __instance.CurrentRotation();
                }
                tick++;
                while (history.Count > 0 && tick - history.Peek().Tick >= length) history.Dequeue();
                SpriteRenderer visible = null;
                foreach (var pair in ___flies)
                {
                    var item = pair.Value;
                    if (item == null || pair.Key < 0 || pair.Key >= 10000) continue;
                    var kind = (Missile)item.gameObjectType;
                    if (kind != Missile.Arrow && kind != Missile.Crossbow && kind != Missile.Missile24) continue;
                    var sprite = item.sprRenderer;
                    if (sprite == null || !sprite.isVisible || sprite.color.a <= 0) continue;
                    visible = sprite;
                    var image = sprite.sprite;
                    if (image == null) continue;
                    var matrix = sprite.localToWorldMatrix;
                    if (sprite.flipX || sprite.flipY)
                        matrix *= Matrix4x4.Scale(new Vector3(sprite.flipX ? -1 : 1, sprite.flipY ? -1 : 1, 1));
                    if (previous.TryGetValue(pair.Key, out var prev) && prev.Tick == tick - 1 &&
                        ReferenceEquals(prev.Owner, item) && (matrix.GetColumn(3) - prev.Matrix.GetColumn(3)).sqrMagnitude > 0.00001f)
                    {
                        if (history.Count >= limit) history.Dequeue();
                        prev.Tick = tick;
                        history.Enqueue(prev);
                    }
                    previous[pair.Key] = new Point { Matrix = matrix, Geometry = Resolve(image), Owner = item, Tick = tick };
                }
                if (history.Count == 0)
                {
                    if (renderer != null) renderer.enabled = false;
                    if (visible == null) previous.Clear();
                    return;
                }
                if (renderer == null)
                {
                    if (visible == null) return;
                    if (mesh == null)
                    {
                        mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
                        mesh.MarkDynamic();
                    }
                    var root = new GameObject("Vanilla QoL projectile trails") { layer = visible.gameObject.layer };
                    root.AddComponent<MeshFilter>().sharedMesh = mesh;
                    renderer = root.AddComponent<MeshRenderer>();
                    publishedMaterials = 0;
                    renderer.sortingLayerID = visible.sortingLayerID;
                    renderer.sortingOrder = visible.sortingOrder - 1;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
                vertices.Clear();
                colors.Clear();
                uv.Clear();
                foreach (var group in batches) group.Clear();
                foreach (var segment in history)
                {
                    float fade = 1f - (float)(tick - segment.Tick) / length;
                    var tint = new Color32(255,255,255,(byte)(145 * fade));
                    var shape = segment.Geometry;
                    int start = vertices.Count;
                    for (int i = 0; i < shape.Positions.Length; i++)
                    {
                        vertices.Add(segment.Matrix.MultiplyPoint3x4(shape.Positions[i]));
                        uv.Add(shape.UV[i]);
                        colors.Add(tint);
                    }
                    var indices = batches[shape.Batch];
                    foreach (var index in shape.Indices) indices.Add(start + index);
                }
                if (publishedMaterials != materials.Count)
                {
                    renderer.sharedMaterials = materials.ToArray();
                    publishedMaterials = materials.Count;
                }
                mesh.Clear();
                mesh.SetVertices(vertices);
                mesh.SetUVs(0,uv);
                mesh.SetColors(colors);
                mesh.subMeshCount = batches.Count;
                for (int i = 0; i < batches.Count; i++) mesh.SetTriangles(batches[i], i, false);
                mesh.RecalculateBounds();
                renderer.enabled = true;
            }
            catch (Exception ex) { failed = true; Reset(); Plugin.Log.LogError(ex); }
        }
    }
}
