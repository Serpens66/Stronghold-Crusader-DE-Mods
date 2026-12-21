using CrusaderDE;
using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace VanillaQoL
{
    internal static partial class Blueprint
    {
        private const int Size = 100;
        private static readonly List<string> catalog = new List<string>();
        private static Dictionary<int,AivMapperInfo> plan;
        private static int selected, anchor, originX, originY, quarter;
        private static Enums.Dircs camera;
        private static MeshRenderer renderer;
        private static Mesh mesh;
        private static Material material;
        private static float scale, opacity;
        private static KeyCode toggle;
        private static string caption, preferred;
        private static bool requested;
        internal static bool ShowingCaption => plan!=null && Time.unscaledTime<until;
        internal static bool Available => true;
        internal static void Request() => requested=true;
        private static float until;

        internal static void Install(ConfigFile config)
        {
            scale = config.Bind("Blueprint","Scale",1f,new ConfigDescription("Tile marker scale",
                new AcceptableValueRange<float>(0,2))).Value;
            opacity = config.Bind("Blueprint","Opacity",.3f,new ConfigDescription("Tile marker opacity",
                new AcceptableValueRange<float>(0,1))).Value;
            toggle = config.Bind("Blueprint","ToggleWithAlt",KeyCode.B,"Key combined with Alt. None disables the shortcut.").Value;
            preferred=config.Bind("Blueprint","PreferredFile","","Optional initial AIV filename including .aivjson.").Value;

            Plugin.Patches.Patch(AccessTools.Method(typeof(GameMap),"newMapLoaded"),
                prefix: new HarmonyMethod(typeof(Blueprint), nameof(Close)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"stopSimThread"),
                prefix: new HarmonyMethod(typeof(Blueprint), nameof(Close)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(EditorDirector),"Update"),
                postfix: new HarmonyMethod(typeof(Blueprint), nameof(InputStep)));
        }

        private static void Close()
        {
            requested=false;
            chosen=null;
            until=0;
            plan = null;
            if (renderer != null) renderer.enabled = false;
        }

        private static void Discover()
        {
            catalog.Clear();
            string root = Path.Combine(Application.persistentDataPath, "CustomLords");
            if (Directory.Exists(root))
            {
                foreach (string dir in Directory.GetDirectories(root))
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                        catalog.AddRange(Directory.GetFiles(dir, "*.aivjson"));
                catalog.AddRange(Directory.GetFiles(root, "*.aivjson"));
                catalog.RemoveAll(file => !Readable(file));
                catalog.Sort(StringComparer.OrdinalIgnoreCase);
            }
            AddBuiltin();
        }

        private static bool Readable(string path)
        {
            try { return IsPlanFile(path); }
            catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
            {
                Plugin.Log.LogWarning("Skipping "+Path.GetFileName(path)+": "+e.Message);
                return false;
            }
        }

        private static bool LoadPlan(int direction)
        {
            int remaining=catalog.Count;
            while(remaining-->0)
            {
                string path=catalog[selected];
                try
                {
                    int keep;
                    if(!builtin.ContainsKey(path) && !IsPlanFile(path)) throw new IOException("Unsupported blueprint file");
                    accents.Clear();
                    var frames=builtin.TryGetValue(path,out var data) ? Decode(data) : AivJsonReader.Parse(File.ReadAllText(path)).frames;
                    var parsed=ParseFrames(frames,out keep,accents);
                    anchor=keep;
                    plan=parsed;
                    return true;
                }
                catch(Exception e) when(e is IOException || e is UnauthorizedAccessException || e is FormatException || e is OverflowException)
                {
                    Plugin.Log.LogWarning("Skipping "+Path.GetFileName(path)+": "+e.Message);
                    selected=(selected+catalog.Count+direction)%catalog.Count;
                }
            }
            return false;
        }

        internal static bool IsPlanFile(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 8*1024*1024 || (file.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            using (var stream = File.OpenRead(path))
                return !(stream.ReadByte() == 'P' && stream.ReadByte() == 'K');
        }

        internal static Dictionary<int,AivMapperInfo> Parse(string json, out int keep)
        {
            return ParseFrames(AivJsonReader.Parse(json).frames,out keep,null);
        }

        private static Dictionary<int,AivMapperInfo> ParseFrames(List<AivJsonFrame> frames,out int keep,HashSet<int> marks)
        {
            if(frames==null) throw new FormatException("No frames");
            keep=-1;
            var result=new Dictionary<int,AivMapperInfo>();
            foreach (var frame in frames)
            {
                if (frame.tilePositionOfsets == null) continue;
                var type = AivMapperCatalog.Resolve(frame.itemType);
                foreach (int pos in frame.tilePositionOfsets)
                {
                    if (pos < 0 || pos >= Size*Size) throw new FormatException("AIV position");
                    if (frame.itemType == 0) { result.Remove(pos); continue; }
                    if (AivMapperCatalog.IsKeep(frame.itemType))
                    {
                        if (keep >= 0) throw new FormatException("Multiple keeps");
                        keep = pos;
                    }
                    int side = type.Category == AivItemCategory.Building || type.Category == AivItemCategory.Keep
                        ? type.FootprintSize ?? 1 : 1;
                    if(type.IsKnown && (type.Category==AivItemCategory.Building || type.Category==AivItemCategory.Keep))
                        marks?.Add(pos-Math.Min(pos/Size,side/2)*Size+Math.Min(Size-1-pos%Size,side/2));
                    for (int dy = 0; dy < side && dy <= pos / Size; dy++)
                        for (int dx = 0; dx < side && dx + pos % Size < Size; dx++)
                            result[pos - dy*Size + dx] = type;
                }
            }
            if (keep < 0) throw new FormatException("Missing keep");
            return result;
        }

        private static void InputStep()
        {
            if(PartyMenu.Open) return;
            bool fromHud=requested;
            requested=false;
            if (!fromHud && plan == null && (toggle==KeyCode.None || !Input.GetKeyDown(toggle))) return;
            var map = GameMap.instance;
            if (map == null || !MainViewModel.viewModelLoaded || MainViewModel.Instance == null || MainControls.instance == null) return;
            var vm = MainViewModel.Instance;
            if ((!vm.Show_InGame && !vm.IsMapEditorMode) || vm.Show_HUD_MissionOver) { if (plan != null) Close(); return; }
            if (vm.Show_HUD_IngameMenu || vm.Show_HUD_Briefing || vm.Show_HUD_Options || vm.Show_HUD_LoadSaveRequester) return;
            bool alt = !FatControler.instance.NoesisHasKeyboard && (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt));
            bool start = fromHud || (alt && toggle!=KeyCode.None && Input.GetKeyDown(toggle));
            if (start && plan != null && chosen==null) { Close(); return; }
            if (!start && plan == null) return;
            try
            {
                if (start)
                {
                    if(chosen==null) Discover();
                    else { selected=Math.Max(0,catalog.IndexOf(chosen)); chosen=null; preferred=null; }
                    if (catalog.Count == 0) { Inform("CustomLords – 0 AIV"); return; }
                    selected %= catalog.Count;
                    if(!string.IsNullOrWhiteSpace(preferred))
                    {
                        int initial=catalog.FindIndex(f=>string.Equals(Path.GetFileName(f),preferred,StringComparison.OrdinalIgnoreCase));
                        if(initial>=0) selected=initial;
                        preferred=null;
                    }
                    quarter = 0;
                    originX = originY = -1;
                    if(vm.IsMapEditorMode || GameData.Instance?.lastGameState?.spectatorMode!=0 ||
                        !WorldView.Keep(GameData.Instance.playerID,out originX,out originY))
                        map.getRotationCentre(ref originX, ref originY);
                    if (originX < 0 || originY < 0) return;
                }
                bool next = alt && Input.GetKeyDown(KeyCode.N);
                bool move = alt && Input.GetKeyDown(KeyCode.M);
                bool turn = alt && Input.GetKeyDown(KeyCode.R);
                if (!start && !next && !turn && !move && map.CurrentRotation() == camera) return;
                if(move)
                {
                    int x=-1,y=-1;
                    map.getRotationCentre(ref x,ref y);
                    if(x>=0 && y>=0){ originX=x; originY=y; }
                }
                int direction=next && (Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift)) ? -1 : 1;
                if(next) selected=(selected+catalog.Count+direction)%catalog.Count;
                if(turn) quarter=(quarter+1)%4;
                if((start || next) && !LoadPlan(direction))
                {
                    Close();
                    Inform("CustomLords – 0 AIV");
                    return;
                }
                string path=catalog[selected];
                Render(map);
                Inform(Path.GetFileNameWithoutExtension(path) + "   " + quarter*90 + "°    Alt+N / Alt+R / Alt+M");
            }
            catch (Exception ex)
            {
                Close();
                if (catalog.Count > 0) selected = (selected + 1) % catalog.Count;
                Plugin.Log.LogError(ex);
                Inform("AIV: " + ex.Message);
            }
        }

        private static void Inform(string value)
        {
            caption = value;
            until = Time.unscaledTime + 4;
            if (GameMap.instance.GetComponent<BlueprintLabel>() == null)
                GameMap.instance.gameObject.AddComponent<BlueprintLabel>();
        }

        internal static void Label()
        {
            if (Event.current.type == EventType.Repaint && Time.unscaledTime < until)
                GUI.Box(new Rect(Screen.width/2-210,40,420,26),caption);
        }

        private static Color Shade(AivMapperInfo type)
        {
            if (!type.IsKnown) return Color.magenta;
            if (type.Category == AivItemCategory.Keep) return Color.white;
            if (type.Category == AivItemCategory.MoatPath || type.Category == AivItemCategory.PitchDitchPath ||
                type.Category == AivItemCategory.Trap) return Color.red;
            if (type.VisualGroup == AivVisualGroup.PositiveFear || type.VisualGroup == AivVisualGroup.NegativeFear) return Color.yellow;
            return type.Category != AivItemCategory.Building || type.VisualGroup == AivVisualGroup.Defense ? Color.cyan : Color.green;
        }

        private static void Render(GameMap map)
        {
            camera = map.CurrentRotation();
            if (renderer == null)
            {
                if (mesh == null) mesh = new Mesh { indexFormat=UnityEngine.Rendering.IndexFormat.UInt32 };
                if (material == null) material = new Material(Shader.Find("Sprites/Default"));
                var root = new GameObject("Vanilla QoL blueprint");
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = root.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.sortingOrder = short.MaxValue;
            }
            var vertices = new List<Vector3>(4*plan.Count);
            var colors = new List<Color>(4*plan.Count);
            var indices = new List<int>(6*plan.Count);
            foreach (var item in plan)
            {
                int dx = item.Key%Size - anchor%Size, dy = anchor/Size - item.Key/Size;
                for (int i = 0; i < quarter; i++) { int temp = dx; dx = dy; dy = -temp; }
                map.mapGameTileToTilemapCoord(originX+dx,originY+dy,out int x,out int y);
                if (map.getMapTile(x,y) == null) continue;
                Vector3 center = MainControls.instance.getCellCentre(x,y);
                center.y += map.getLandHeight(x,y);
                int start = vertices.Count;
                vertices.Add(center + Vector3.up*.23f*scale);
                vertices.Add(center + Vector3.right*.46f*scale);
                vertices.Add(center + Vector3.down*.23f*scale);
                vertices.Add(center + Vector3.left*.46f*scale);
                Color color = Shade(item.Value);
                color.a = opacity;
                for (int i = 0; i < 4; i++) colors.Add(color);
                indices.Add(start); indices.Add(start+1); indices.Add(start+2);
                indices.Add(start); indices.Add(start+2); indices.Add(start+3);
                if(accents.Contains(item.Key)) Symbol(center,item.Value,vertices,colors,indices);
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            renderer.enabled = true;
        }
    }

    public sealed class BlueprintLabel : MonoBehaviour
    {
        private void OnGUI() => Blueprint.Label();
    }
}
