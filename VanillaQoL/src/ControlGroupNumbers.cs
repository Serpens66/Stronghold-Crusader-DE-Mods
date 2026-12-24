using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;
using Object = UnityEngine.Object;

namespace VanillaQoL
{
    // One world-space mesh behind the UI. No input, per-unit objects or changes to game sprites.
    internal sealed class ControlGroupNumbers
    {
        private static readonly FieldInfo Drawn = typeof(GameMap).GetField("chimps", BindingFlags.Instance | BindingFlags.NonPublic);
        private bool continuous;
        private readonly Dictionary<int, Member> members = new Dictionary<int, Member>();
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector2> uv = new List<Vector2>();
        private readonly List<int> indices = new List<int>();
        private Mesh mesh;
        private Material material;
        private Texture2D digits;
        private MeshRenderer surface;
        private int player;
        private bool unavailable;

        private struct Member
        {
            internal int Type, Mask;
        }

        static int LocalPlayer()=>GameData.Instance?.lastGameState?.spectatorMode==0?GameData.Instance.playerID:0;
        internal void Refresh()
        {
            if(unavailable)return;
            members.Clear();
            player=LocalPlayer();
            if(player>0)WorldView.ReadGroups(player,Add);
            if(continuous!=(members.Count!=0))
            {
                continuous=members.Count!=0;
                if(continuous) Application.onBeforeRender+=OnRender;
                else Application.onBeforeRender-=OnRender;
            }
            if(!continuous && surface!=null)surface.enabled=false;
        }

        void Add(int id,int type,int group)
        {
            members.TryGetValue(id,out var member);
            member.Type=type;
            member.Mask|=1<<group;
            members[id]=member;
        }

        void OnRender()
        {
            try{Draw();}
            catch(Exception e){unavailable=true;Clear();Plugin.Log.LogError(e);}
        }

        internal void Clear()
        {
            if(continuous)Application.onBeforeRender-=OnRender;
            continuous=false;
            members.Clear();
            if (surface != null) { surface.enabled = false; Object.Destroy(surface.gameObject); }
            if (mesh != null) Object.Destroy(mesh);
            if (material != null) Object.Destroy(material);
            if (digits != null) Object.Destroy(digits);
            surface = null;
            mesh = null;
            material = null;
            digits = null;
        }

        private void Draw()
        {
            if (surface != null) surface.enabled = false;
            if (members.Count == 0 || !ControlGroupOverlay.CanDrawNumbers || GameMap.instance == null ||
                player != LocalPlayer()) return;
            var camera = Camera.main;
            if (camera == null || !camera.orthographic || camera.pixelHeight <= 0 ||
                !(Drawn.GetValue(GameMap.instance) is Dictionary<int, Chimp> sprites)) return;
            float pixel = 2 * camera.orthographicSize / camera.pixelHeight;
            float scale = 1.5f * pixel * Mathf.Clamp(camera.pixelHeight / 800f, 1.25f, 2.25f);
            vertices.Clear();
            uv.Clear();
            foreach (var pair in members)
            {
                if (!sprites.TryGetValue(pair.Key, out var sprite) || sprite == null ||
                    sprite.gameObjectType != pair.Value.Type || !Visible(sprite.sprRenderer)) continue;
                var body = sprite.sprRenderer.bounds;
                // Bow and weapon frames change the bounds asymmetrically. Keep the
                // horizontal anchor on the moving unit until a bar supplies its own.
                var anchor = sprite.sprRenderer.transform.position;
                anchor.y = body.max.y;
                if (sprite.image5 > 0 && Visible(sprite.sprRenderer5))
                {
                    var bar = sprite.sprRenderer5.bounds;
                    anchor.x = bar.center.x;
                    anchor.y = bar.max.y;
                }
                if (sprite.image6 > 0 && Visible(sprite.sprRenderer6))
                    anchor.y = Mathf.Max(anchor.y, sprite.sprRenderer6.bounds.max.y);
                anchor.y += pixel;
                Append(anchor, scale, pair.Value.Mask);
            }
            if (vertices.Count == 0) return;
            if (surface == null)
            {
                try { CreateSurface(); }
                catch
                {
                    unavailable = true;
                    Clear();
                    throw;
                }
            }
            int count = vertices.Count / 4 * 6;
            while (indices.Count < count)
            {
                int n = indices.Count / 6 * 4;
                indices.Add(n); indices.Add(n+1); indices.Add(n+2);
                indices.Add(n); indices.Add(n+2); indices.Add(n+3);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(indices, 0, count, 0);
            surface.enabled = true;
        }

        private static bool Visible(SpriteRenderer renderer) => renderer != null && renderer.isVisible &&
            renderer.enabled && renderer.sprite != null && renderer.color.a > 0 && renderer.gameObject.activeInHierarchy;

        private void Append(Vector3 anchor, float scale, int mask)
        {
            int length = 0;
            for (int bits = mask; bits != 0; bits &= bits - 1) length++;
            float x = anchor.x - length * 7 * scale / 2;
            float y = anchor.y, z = anchor.z;
            for (int i = 1; i <= 10; i++)
            {
                int digit = i % 10;
                if ((mask & (1 << digit)) == 0) continue;
                float u = digit * .1f;
                vertices.Add(new Vector3(x, y, z)); uv.Add(new Vector2(u, 0));
                vertices.Add(new Vector3(x, y + 9 * scale, z)); uv.Add(new Vector2(u, 1));
                x += 7 * scale;
                vertices.Add(new Vector3(x, y + 9 * scale, z)); uv.Add(new Vector2(u + .1f, 1));
                vertices.Add(new Vector3(x, y, z)); uv.Add(new Vector2(u + .1f, 0));
            }
        }

        private void CreateSurface()
        {
            if (mesh == null)
            {
                digits = Atlas();
                mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                mesh.MarkDynamic();
                material = new Material(Shader.Find("Sprites/Default")) { mainTexture = digits };
            }
            var root = new GameObject("Control group numbers");
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            surface = root.AddComponent<MeshRenderer>();
            surface.sharedMaterial = material;
            surface.sortingOrder = short.MaxValue;
        }

        // Match the first font FatControler.LoadFonts registers for the current locale.
        private static string NumberFont()
        {
            switch (FatControler.locale)
            {
                case "zhcn": return "NotoSansSC-Regular";
                case "zhhk": return "NotoSansTC-Regular";
                case "jajp": return "NotoSansJP-Regular";
                case "kokr": return "NotoSansKR-Regular";
                case "ruru": case "ukua": return "NotoSerif-Regular";
                default: return "JunicodeTwoBeta-Medium";
            }
        }

        // Render the game's font once, with enough resolution for smooth curves at all zoom levels.
        // This Unity version exposes the byte-buffer overload internally. Validate its exact signature.
        private static Texture2D Atlas()
        {
            const int cell = 112, height = 128, width = cell * 10;
            var font = Resources.Load<NoesisFont>(NumberFont());
            var render = typeof(FontEngine).GetMethod("RenderGlyphsToTexture",
                BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(List<Glyph>),
                    typeof(int), typeof(GlyphRenderMode), typeof(byte[]), typeof(int), typeof(int) }, null);
            if (font == null || render == null || render.ReturnType != typeof(FontEngineError) ||
                FontEngine.InitializeFontEngine() != FontEngineError.Success ||
                FontEngine.LoadFontFace(font.content, 80) != FontEngineError.Success)
                throw new InvalidOperationException("Cannot load the HUD number font.");
            var glyphs = new List<Glyph>(10);
            for (int i = 0; i < 10; i++)
            {
                if (!FontEngine.TryGetGlyphWithUnicodeValue((uint)('0' + i), GlyphLoadFlags.LOAD_RENDER, out var glyph))
                    throw new InvalidOperationException("Missing HUD digit " + i);
                var rect = glyph.glyphRect;
                if (rect.width <= 0 || rect.width > cell || rect.height <= 0 || rect.height > height)
                    throw new InvalidOperationException("Unexpected HUD digit bounds.");
                glyph.glyphRect = new GlyphRect(i * cell, 0, rect.width, rect.height);
                glyphs.Add(glyph);
            }
            var alpha = new byte[width * height];
            if ((FontEngineError)render.Invoke(null, new object[] {glyphs, 0, GlyphRenderMode.SMOOTH, alpha, width, height})
                != FontEngineError.Success) throw new InvalidOperationException("Cannot rasterize HUD numbers.");

            const int w = 56, h = 72;
            var pixels = new Color32[10 * w * h];
            bool painted = false;
            var fill = new Color32(255, 255, 255, 255);
            var border = new Color32(0, 0, 0, 255);
            for (int digit = 0; digit < 10; digit++)
            {
                var rect = glyphs[digit].glyphRect;
                float scale = Mathf.Min(40f / rect.width, 56f / rect.height);
                for (int y = 0; y < rect.height; y++)
                for (int x = 0; x < rect.width; x++)
                {
                    if (alpha[y * width + digit * cell + x] < 96) continue;
                    painted = true;
                    int cx = (int)(w / 2 + (x + .5f - rect.width * .5f) * scale);
                    int cy = (int)(h / 2 + (y + .5f - rect.height * .5f) * scale);
                    for (int dy = -7; dy <= 7; dy++)
                    for (int dx = -7; dx <= 7; dx++)
                    {
                        int distance = dx * dx + dy * dy;
                        if (distance > 49) continue;
                        int index = (cy + dy) * w * 10 + digit * w + cx + dx;
                        if (distance <= 2) pixels[index] = fill;
                        else if (pixels[index].a == 0) pixels[index] = border;
                    }
                }
            }
            if (!painted) throw new InvalidOperationException("Empty HUD font atlas.");
            var texture = new Texture2D(10 * w, h, TextureFormat.RGBA32, true)
                { filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }
    }

    internal static partial class WorldView
    {
        // Same 10 banks of 10,000 (slot,global ID) records as the vanilla display pass at 0x186300.
        internal static unsafe void ReadGroups(int player,Action<int,int,int> add)
        {
            if(!Begin())return;
            try
            {
                if(!ActorLocked(player))return;
                int* records=(int*)(image+0x36D78D0);
                for(int i=0;i<100000;i++)
                {
                    int slot=records[i*2];
                    if(slot<=0 || slot>=10000)continue;
                    int global=records[i*2+1],unit=Units+slot*0x490;
                    if(global!=0 && I(unit+0x94)==global && U(unit+0x88)==Alive &&
                        U(unit+0x29C)==0 && U(unit+0x92)==player)
                        add(slot,U(unit+0x8A),i/10000);
                }
            }
            finally{End();}
        }
    }
}
