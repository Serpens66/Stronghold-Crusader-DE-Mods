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
        private struct Point
        {
            internal Vector3 Position;
            internal Fly Owner;
            internal int Tick;
        }
        private struct Segment
        {
            internal Vector3 A, B;
            internal int Tick;
        }
        private static readonly Dictionary<int, Point> previous = new Dictionary<int, Point>();
        private static readonly Queue<Segment> history = new Queue<Segment>();
        private static readonly List<Vector3> vertices = new List<Vector3>();
        private static readonly List<Color32> colors = new List<Color32>();
        private static readonly List<int> indices = new List<int>();
        private static Mesh mesh;
        private static MeshRenderer renderer;
        private static Material material;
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
                    Vector3 pos = sprite.transform.position;
                    if (previous.TryGetValue(pair.Key, out var prev) && prev.Tick == tick - 1 &&
                        ReferenceEquals(prev.Owner, item) && (pos - prev.Position).sqrMagnitude > 0.00001f)
                    {
                        if (history.Count >= limit) history.Dequeue();
                        history.Enqueue(new Segment { A = prev.Position, B = pos, Tick = tick });
                    }
                    previous[pair.Key] = new Point { Position = pos, Owner = item, Tick = tick };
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
                    if (material == null) material = new Material(Shader.Find("Sprites/Default"));
                    if (mesh == null)
                    {
                        mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
                        mesh.MarkDynamic();
                    }
                    var root = new GameObject("Vanilla QoL projectile trails") { layer = visible.gameObject.layer };
                    root.AddComponent<MeshFilter>().sharedMesh = mesh;
                    renderer = root.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.sortingLayerID = visible.sortingLayerID;
                    renderer.sortingOrder = visible.sortingOrder - 1;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
                vertices.Clear();
                colors.Clear();
                indices.Clear();
                foreach (var segment in history)
                {
                    float fade = 1f - (float)(tick - segment.Tick) / length;
                    var dir = segment.B - segment.A;
                    var side = new Vector3(-dir.y, dir.x, 0).normalized * (0.024f * fade);
                    var tint = new Color32(255,230,174,(byte)(145 * fade));
                    int start = vertices.Count;
                    vertices.Add(segment.A - side);
                    vertices.Add(segment.A + side);
                    vertices.Add(segment.B + side);
                    vertices.Add(segment.B - side);
                    for (int i = 0; i < 4; i++) colors.Add(tint);
                    indices.Add(start); indices.Add(start+1); indices.Add(start+2);
                    indices.Add(start); indices.Add(start+2); indices.Add(start+3);
                }
                mesh.Clear();
                mesh.SetVertices(vertices);
                mesh.SetColors(colors);
                mesh.SetTriangles(indices, 0);
                renderer.enabled = true;
            }
            catch (Exception ex) { failed = true; Reset(); Plugin.Log.LogError(ex); }
        }
    }
}
