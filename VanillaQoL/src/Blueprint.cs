using CrusaderDE;
using CastlePlanner;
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
        private static int selected, originX, originY, quarter;
        private static Enums.Dircs camera;
        private static BlueprintRenderer renderer;
        private static BlueprintBuildingImageLibrary images;
        private static BlueprintBuildingSizeCalibration calibration;
        private static BlueprintRenderResult result;
        private static CastlePlanner.AivJsonDocument document;
        private static bool flat;
        private static int processedFrame=-1;
        private static float scale, opacity;
        private static KeyCode toggle;
        private static string preferred;
        private static bool retryTerrain;
        private static bool requested;
        internal static bool Available => true;
        internal static void Request() => requested=true;


        internal static void Install(ConfigFile config)
        {
            var size = config.Bind("Blueprint","Scale",1f,new ConfigDescription("Tile marker scale",
                new AcceptableValueRange<float>(.05f,1)));
            var alpha = config.Bind("Blueprint","Opacity",.3f,new ConfigDescription("Tile marker opacity",
                new AcceptableValueRange<float>(0,1)));
            settings=new CastlePlanner.CastlePlannerSettingsViewModel(config,size,alpha,path=>{
                if(string.IsNullOrEmpty(path) || catalog.IndexOf(path)<0)return;
                preferred=null;
                selected=catalog.IndexOf(path);
                if(plan!=null){chosen=path;Request();}
            },()=>redrawPending=true);
            Redraw();
            toggle = config.Bind("Blueprint","ToggleWithAlt",KeyCode.B,"Key combined with Alt. None disables the shortcut.").Value;
            preferred=config.Bind("Blueprint","PreferredFile","","Optional initial AIV filename including .aivjson.").Value;

            Plugin.Patches.Patch(AccessTools.Method(typeof(CameraControls2D),"Update"),
                prefix: new HarmonyMethod(typeof(Blueprint), nameof(CameraUpdate)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(GameMap),"newMapLoaded"),
                prefix: new HarmonyMethod(typeof(Blueprint), nameof(ResetMap)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"stopSimThread"),
                prefix: new HarmonyMethod(typeof(Blueprint), nameof(ResetMap)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(EditorDirector),"Update"),
                postfix: new HarmonyMethod(typeof(Blueprint), nameof(InputStep)));
        }

        private static void CameraUpdate(CameraControls2D __instance)
        {
            if(hud?.SettingsPanelVisible==true && hud.ShouldSuppressMapZoom()) __instance.AllowZoom=false;
        }

        private static void ResetMap()
        {
            anchored=false;
            builtin.Clear();
            builtinKeys.Clear();
            Close();
            hud?.ResetForMapLifecycle();
        }

        private static void Close()
        {
            requested=false;
            redrawPending=false;
            chosen=null;
            retryTerrain=false;
            WorldView.InvalidateTerrain();
            plan = null;
            document=null;
            renderer?.Clear();
            Status();
        }

        static void ScanFolder(string dir)
        {
            try
            {
                if((Shared.RuntimeFiles.GetAttributes(dir)&FileAttributes.ReparsePoint)==0)
                    catalog.AddRange(Shared.RuntimeFiles.GetFiles(dir,"*.aivjson"));
            }
            catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
            { Plugin.Log.LogWarning("Skipping AIV folder: "+e.Message); }
        }

        private static void Discover()
        {
            string previous=selected>=0 && selected<catalog.Count?catalog[selected]:null;
            catalog.Clear();
            string root = Path.Combine(Application.persistentDataPath, "CustomLords");
            if (Shared.RuntimeFiles.DirectoryExists(root))
            {
                try
                {
                    if((Shared.RuntimeFiles.GetAttributes(root)&FileAttributes.ReparsePoint)==0)
                    {
                        ScanFolder(root);
                        foreach(string dir in Shared.RuntimeFiles.GetDirectories(root))ScanFolder(dir);
                    }
                }
                catch(Exception e) when(e is IOException || e is UnauthorizedAccessException)
                { Plugin.Log.LogWarning("Skipping CustomLords: "+e.Message); }
                catalog.RemoveAll(file => !Readable(file));
                catalog.Sort(StringComparer.OrdinalIgnoreCase);
            }
            AddBuiltin();
            selected=Math.Max(0,catalog.IndexOf(previous));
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
                    var source=builtin.TryGetValue(path,out var data) ? AivSpawnPlan.Decode(data) :
                        ConvertDocument(AivJsonReader.Parse(Shared.RuntimeFiles.ReadAllText(path)));
                    var frames=source.frames.ConvertAll(f=>new AivJsonFrame{itemType=f.itemType,tilePositionOfsets=f.tilePositionOfsets});
                    plan=ParseFrames(frames,out keep,null);
                    document=source;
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

        internal static bool IsPlanFile(string path)=>AIVParser.Core.AivJsonFileLoader.IsPlanFile(path);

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
            if(processedFrame!=Time.frameCount)
            {
                processedFrame=Time.frameCount;
                try
                {
                    PanelInput();
                    Shared.UnityMainThreadDispatch.Drain();
                    if(images!=null && images.HasCompletedDepthRead && images.ProcessOnePendingDepthLoad()) Status();
                }
                catch(Exception ex){Plugin.Log.LogError(ex);}
            }
            if(PartyMenu.Open) return;
            bool fromHud=requested;
            requested=false;
            if (!fromHud && plan == null && (toggle==KeyCode.None || !Input.GetKeyDown(toggle))) return;
            var map = GameMap.instance;
            if (map == null || !MainViewModel.viewModelLoaded || MainViewModel.Instance == null || MainControls.instance == null) return;
            var vm = MainViewModel.Instance;
            if ((!vm.Show_InGame && !vm.IsMapEditorMode) || vm.Show_HUD_MissionOver) { if (plan != null) Close(); return; }
            if (vm.Show_HUD_IngameMenu || vm.Show_HUD_Briefing || vm.Show_HUD_Options || vm.Show_HUD_LoadSaveRequester ||
                vm.Show_HUD_LoadSaveRequesterMP || vm.Show_HUD_OptionsMP || vm.MPChatVisible || vm.Show_HUD_Confirmation) return;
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
                    if(vm.IsMapEditorMode || GameData.Instance?.lastGameState?.spectatorMode!=0)
                        map.getRotationCentre(ref originX, ref originY);
                    else if(WorldView.Keep(GameData.Instance.playerID,out originX,out originY,out int keepDirection))quarter=keepDirection/2;
                    else {anchored=false;Status();Plugin.Log.LogWarning("No verified castle anchor");return;}
                    anchored=true;
                    if (originX < 0 || originY < 0) return;
                }
                bool next = alt && Input.GetKeyDown(KeyCode.N);
                bool move = alt && Input.GetKeyDown(KeyCode.M);
                bool turn = alt && Input.GetKeyDown(KeyCode.R);
                if (!retryTerrain && !start && !next && !turn && !move && map.CurrentRotation() == camera &&
                    flat==EngineInterface.FlattenedLandscape && !calibration.Tick()) return;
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
                settings.Sync(path);
                Status();
                Render(map);
            }
            catch (Exception ex)
            {
                Close();
                if (catalog.Count > 0) selected = (selected + 1) % catalog.Count;
                Plugin.Log.LogError(ex);
                Inform("AIV: " + ex.Message);
            }
        }

        private static void Inform(string value)=>Plugin.Log.LogWarning(value);

        private static CastlePlanner.AivJsonDocument ConvertDocument(AivJsonDocument local) =>
            new CastlePlanner.AivJsonDocument {
                frames=local.frames.ConvertAll(f=>new CastlePlanner.AivJsonFrame{
                    itemType=f.itemType,tilePositionOfsets=f.tilePositionOfsets,shouldPause=f.shouldPause}),
                miscItems=local.miscItems?.ConvertAll(i=>new CastlePlanner.AivJsonMiscItem{
                    itemType=i.itemType,positionOfset=i.positionOfset,number=i.number})??new List<CastlePlanner.AivJsonMiscItem>()
            };

        private static void Render(GameMap map)
        {
            if(document==null) return;
            retryTerrain=!WorldView.CaptureTerrain();
            if(retryTerrain)return;
            if(renderer==null)
            {
                calibration=new BlueprintBuildingSizeCalibration(Plugin.Log);
                images=new BlueprintBuildingImageLibrary(Plugin.Log);
                renderer=new BlueprintRenderer(Plugin.Log,calibration,images);
            }
            camera=map.CurrentRotation();
            flat=EngineInterface.FlattenedLandscape;
            filters=Filters();
            scale=(float)settings.BlueprintIconScale;
            opacity=(float)settings.BlueprintIconAlpha;
            var filtered=AivSpawnPlan.Filter(document,new AivSpawnOptions{
                SpawnBuildings=settings.BlueprintShowBuildings,
                SpawnFortifications=settings.BlueprintShowFortifications,
                SpawnDefensiveGroundFeatures=settings.BlueprintShowDefensiveGroundFeatures,
                SpawnFearFactorBuildings=settings.BlueprintShowFearFactorBuildings
            });
            var layout=BlueprintLayoutBuilder.Build(filtered,originX,originY,(AIVParser.Core.AivRotation)(90*quarter),
                BlueprintProjectionMode.NativeFixedGridAlignedToKeep);
            result=renderer.Render(layout,scale,opacity);
            Status();
        }
    }

}
