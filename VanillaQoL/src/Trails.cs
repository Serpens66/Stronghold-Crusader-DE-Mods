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
        private struct Segment
        {
            internal SpriteGeometry Shape;
            internal int Tick;
        }
        private sealed class Batch
        {
            internal int[] Indices = new int[256];
            internal int Count;
        }
        private static readonly Queue<Segment> history = new Queue<Segment>();
        private static Vector3[] vertices = new Vector3[256];
        private static Vector2[] uv = new Vector2[256];
        private static Color32[] colors = new Color32[256];
        private static int used, retired;
        private static readonly Dictionary<Sprite, SpriteGeometry> geometry = new Dictionary<Sprite, SpriteGeometry>();
        private static readonly List<Material> materials = new List<Material>();
        private static readonly List<Batch> batches = new List<Batch>();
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
            used = retired = 0;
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
                batches.Add(new Batch());
            }
            return geometry[sprite] = new SpriteGeometry { Positions = sprite.vertices, UV = sprite.uv,
                Indices = sprite.triangles, Batch = batch };
        }

        // Queue order also defines contiguous vertex ranges, even for non-quad sprites.
        private static void Expire() => retired += history.Dequeue().Shape.Positions.Length;

        private static void Append(ref Point point)
        {
            if (history.Count >= limit) Expire();
            var shape = point.Geometry;
            int end = used + shape.Positions.Length;
            if (end > vertices.Length)
            {
                int size = Math.Max(end, vertices.Length * 2);
                Array.Resize(ref vertices, size);
                Array.Resize(ref uv, size);
                Array.Resize(ref colors, size);
            }
            for (int i = 0; i < shape.Positions.Length; i++, used++)
            {
                vertices[used] = point.Matrix.MultiplyPoint3x4(shape.Positions[i]);
                uv[used] = shape.UV[i];
            }
            history.Enqueue(new Segment { Shape = shape, Tick = tick });
        }

        private static void Compact()
        {
            if (retired == 0) return;
            used -= retired;
            Array.Copy(vertices, retired, vertices, 0, used);
            Array.Copy(uv, retired, uv, 0, used);
            retired = 0;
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
                while (history.Count > 0 && tick - history.Peek().Tick >= length) Expire();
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
                        Append(ref prev);
                    }
                    previous[pair.Key] = new Point { Matrix = matrix, Geometry = Resolve(image), Owner = item, Tick = tick };
                }
                Compact();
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
                foreach (var group in batches) group.Count = 0;
                int start = 0;
                foreach (var segment in history)
                {
                    float fade = 1f - (float)(tick - segment.Tick) / length;
                    var tint = new Color32(255,255,255,(byte)(145 * fade));
                    var shape = segment.Shape;
                    var batch = batches[shape.Batch];
                    int end = batch.Count + shape.Indices.Length;
                    if (end > batch.Indices.Length)
                        Array.Resize(ref batch.Indices, Math.Max(end, batch.Indices.Length * 2));
                    foreach (var index in shape.Indices) batch.Indices[batch.Count++] = start + index;
                    int next = start + shape.Positions.Length;
                    while (start < next) colors[start++] = tint;
                }
                if (publishedMaterials != materials.Count)
                {
                    renderer.sharedMaterials = materials.ToArray();
                    publishedMaterials = materials.Count;
                }
                mesh.Clear();
                mesh.SetVertices(vertices, 0, used);
                mesh.SetUVs(0, uv, 0, used);
                mesh.SetColors(colors, 0, used);
                mesh.subMeshCount = batches.Count;
                for (int i = 0; i < batches.Count; i++)
                {
                    var batch = batches[i];
                    mesh.SetTriangles(batch.Indices, 0, batch.Count, i, false, 0);
                }
                mesh.RecalculateBounds();
                renderer.enabled = true;
            }
            catch (Exception ex) { failed = true; Reset(); Plugin.Log.LogError(ex); }
        }
    }
}
