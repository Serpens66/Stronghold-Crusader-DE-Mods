using System;
using System.IO;
using System.Collections.Generic;
using BepInEx;
using CrusaderDE;
using UnityEngine;
using HarmonyLib;

[BepInPlugin("Serp.VanillaProbe", "SP Probe", "1.0.0")]
[BepInDependency("VanillaQoL_Serp", BepInDependency.DependencyFlags.SoftDependency)]
public sealed partial class Probe : BaseUnityPlugin
{
    static int markerFrame;
    static int stage, index, first, gc;
    static bool mod;
    static string battle;
    static bool plannerLoad;
    static void CheckPlannerLoad(bool open)
    {
        var bp=AccessTools.TypeByName("VanillaQoL.Blueprint");
        if(open)
        {
            AccessTools.Method(bp,"Discover").Invoke(null,null);
            var catalog=(List<string>)Field("Blueprint","catalog");
            var name=catalog.Find(f=>f=="Vanilla Rat 1");
            Check(name!=null,"missing fixed Rat blueprint");
            AccessTools.Field(bp,"chosen").SetValue(null,name);
            AccessTools.Method(bp,"Request").Invoke(null,null);
            AccessTools.Method(bp,"InputStep").Invoke(null,null);
            int x=-1,y=-1;
            var map=GameMap.instance;
            map.getRotationCentre(ref x,ref y);
            Check(x>0 && y>0,"planner anchor");
            AccessTools.Field(bp,"originX").SetValue(null,x);
            AccessTools.Field(bp,"originY").SetValue(null,y);
            AccessTools.Method(bp,"Render").Invoke(null,new object[]{map});
            AccessTools.Method(bp,"Menu").Invoke(null,null);
            Note("Rat preview at "+x+","+y);
        }
        var hud=Field("Blueprint","hud");
        var result=Field("Blueprint","result");
        var tiles=(int)AccessTools.Property(result.GetType(),"RenderedTiles").GetValue(result);
        var visible=(bool)AccessTools.Property(hud.GetType(),"SettingsPanelVisible").GetValue(hud);
        Note("Planner open="+visible+" tiles="+tiles);
        Check(visible && tiles>=400,"planner load");
        if(!open) Check(((Noesis.FrameworkElement)Field("Blueprint","panel")).IsVisible,"hidden planner");
    }
    static bool volley,placed;
    static void PlaceForces()
    {
        var state=GameData.Instance.lastGameState;
        int a=0,b=0;
        Note("player="+GameData.Instance.playerID+" teams="+string.Join(",",state.teams)+" ai="+string.Join(",",state.computer_register));
        for(int p=1;p<=8;p++) if(state.is_human_or_skirmish_player(p)){a=p;break;}
        Check(a!=0,"player");
        for(int p=1;p<=8;p++)
            if(p!=a && state.is_human_or_skirmish_player(p) && (state.teams[a]==0 || state.teams[a]!=state.teams[p])){b=p;break;}
        Check(b!=0,"enemy");
        int x=-1,y=-1;
        var map=GameMap.instance;
        map.getRotationCentre(ref x,ref y);
        Check(x>20 && y>20,"centre");
        Note("volley at "+x+","+y+" players="+a+","+b);
        for(int side=-1;side<=1;side+=2)
            for(int depth=4;depth<16;depth++)
                for(int row=-14;row<=14;row++)
                {
                    int tx=x+side*depth,ty=y+row;
                    map.mapGameTileToTilemapCoord(tx,ty,out int u,out int v);
                    var cell=map.getMapTile(u,v);
                    if(cell==null || cell.gameMapX!=tx || cell.gameMapY!=ty) continue;
                    EngineInterface.PlaceMapperItem((int)Enums.eMappers.MAPPER_PEOPLE_ARCHERS,tx,ty,0,side<0?a:b,false,false,3);
                }
    }
    // Stopwatch surrounds only the display sampling and mesh construction, never the simulation.
    static readonly long[] costs=new long[2048];
    static int costCount,heldFrames;
    static long begin;
    static void BeginSample() { begin=System.Diagnostics.Stopwatch.GetTimestamp(); }
    static void EndMesh(bool ___keepMesh)
    {
        if(___keepMesh) heldFrames++;
        if(stage==3 && index>0 && costCount<costs.Length)
            hpTime+=(costs[costCount++]=System.Diagnostics.Stopwatch.GetTimestamp()-begin);
    }
    static double Cost(int percentile) => costs[(costCount-1)*percentile/100]*1000.0/System.Diagnostics.Stopwatch.Frequency;
    static int alphaChanged,alphaMin=32,gateMatches;
    static void CheckAlpha(short raw,short __result)
    {
        if(__result<raw){alphaChanged++; alphaMin=Math.Min(alphaMin,(int)__result);}
    }
    static bool CheckGates()
    {
        var world=AccessTools.TypeByName("VanillaQoL.WorldView");
        var marker=AccessTools.Method(world,"Marker");
        var read=(Func<int,int>)Delegate.CreateDelegate(typeof(Func<int,int>),AccessTools.Method(world,"U"));
        if(!(bool)AccessTools.Method(world,"Begin").Invoke(null,null)) return false;
        var tiles=new List<Vector2Int>();
        try
        {
            for(int id=1;id<4000;id++){
                int b=0x64CCC0C+id*0x32C;
                if(read(b+0xD0)!=2 || (read(b+0xD2)!=45 && read(b+0xD2)!=46)) continue;
                int x=read(b+0xEE),y=read(b+0xF0);
                for(int dx=0;dx<5;dx++) for(int dy=0;dy<5;dy++)
                    if(x+dx<800 && y+dy<800) tiles.Add(new Vector2Int(x+dx,y+dy));
            }
        }
        finally { AccessTools.Method(world,"End").Invoke(null,null); }
        var map=GameMap.instance;
        foreach(var tile in tiles){
            map.mapGameTileToTilemapCoord(tile.x,tile.y,out int x,out int y);
            if(map.getMapTile(x,y)==null) continue;
            object[] args={map,x,y,12,-6,107,82,false};
            marker.Invoke(null,args);
            if((int)args[4]!=14) continue;
            gateMatches++;
            args[4]=-6; args[7]=true;
            marker.Invoke(null,args);
            Check((int)args[4]==-6,"elevated marker changed");
            args[7]=false; args[3]=10; args[6]=100;
            marker.Invoke(null,args);
            if((int)args[4]==14) break;
            gateMatches--;
        }
        Note("Gate candidates="+tiles.Count+" matched="+gateMatches);
        return gateMatches>0;
    }
    static int hpVertices,hpReads,hpBars;
    static int peak, total, count, peakAll, peakUnits, last, start, segmentPeak;
    static Dictionary<int,Fly> flies;
    static Dictionary<int,Chimp> chimps;
    static UnityEngine.Mesh mesh;
    static System.Collections.ICollection history;
    static float[] samples;
    static void Note(string line) => File.AppendAllText(Path.Combine(Paths.GameRootPath,"probe.txt"),line+Environment.NewLine);
    void Awake()
    {
        if (!File.Exists(Path.Combine(Paths.GameRootPath,"probe.enabled"))) return;
        orders=File.Exists(Path.Combine(Paths.GameRootPath,"orders.enabled"));
        mod = File.Exists(Path.Combine(Paths.GameRootPath,"mod.enabled"));
        samples=new float[File.Exists(Path.Combine(Paths.GameRootPath,"long.enabled")) ? 24000 : 2400];
        var file=Path.Combine(Paths.GameRootPath,"battle.txt");
        if(File.Exists(file)){
            plannerLoad=File.Exists(Path.Combine(Paths.GameRootPath,"planner.enabled"));
            volley=File.Exists(Path.Combine(Paths.GameRootPath,"volley.enabled"));
            battle=File.ReadAllText(file);
            samples=new float[120000];
            Note(battle);
            TimeFrames();
            if(mod){
                var patch=new Harmony("Serp.VanillaProbe.DisplayTiming");
                if(orders && battle=="test_gerber.sav")
                    patch.Patch(AccessTools.Method(AccessTools.TypeByName("VanillaQoL.BuildingOrders"),"Update"),prefix:new HarmonyMethod(typeof(Probe),nameof(AllowAreaUpdate)));
                if(battle=="test_gerber.sav")
                    patch.Patch(AccessTools.Method(AccessTools.TypeByName("VanillaQoL.WorldView"),"TannerLocked"),postfix:new HarmonyMethod(typeof(Probe),nameof(CheckAlpha)));
                var display=AccessTools.TypeByName("VanillaQoL.HealthDisplay");
                patch.Patch(AccessTools.Method(display,"Sample"),prefix:new HarmonyMethod(typeof(Probe),nameof(BeginSample)));
                patch.Patch(AccessTools.Method(display,"Rebuild"),postfix:new HarmonyMethod(typeof(Probe),nameof(EndMesh)));
            }
        }
        Note("Boot mod="+mod);
        Application.runInBackground = true;
        Application.onBeforeRender += Run;
    }
    static void Check(bool ok,string msg) { if(!ok) throw new Exception(msg); }
    static object Field(string type,string field) => AccessTools.Field(AccessTools.TypeByName("VanillaQoL."+type),field).GetValue(null);
    static void Inspect(Noesis.DependencyObject node,int level)
    {
        if(node==null || level>22) return;
        int n=Noesis.VisualTreeHelper.GetChildrenCount(node);
        if(level<2) Note(node.GetType().Name+" count="+n);
        for(int i=0;i<n;i++){
            var child=Noesis.VisualTreeHelper.GetChild(node,i);
            if(child is Noesis.Button button){
                if(button.CommandParameter is string k && k.StartsWith("X")){
                    string details="";
                    for(int j=i+1;j<n;j++)
                        if(Noesis.VisualTreeHelper.GetChild(node,j) is Noesis.TextBlock t){details=t.Text;break;}
                    Note(k+" label="+details);
                }
            } else if(child is Noesis.ContentControl control && control.Content is Noesis.DependencyObject content) Inspect(content,level+1);
            else Inspect(child,level+1);
        }
    }
    // Exercise the real frontend trees without creating a Steam lobby or changing any slots.
    static void CheckLobbyElements(MainViewModel view)
    {
        var lobby=AccessTools.Field(typeof(MainViewModel),"FRONTMultiplayer").GetValue(view) as FRONT_Multiplayer;
        Check(lobby!=null,"lobby view");
        var custom=Field("CustomLordListEnhancementHook","instance");
        AccessTools.Method(custom.GetType(),"Inject").Invoke(custom,new object[]{lobby});
        Check(lobby.FindName("CustomLordSearchBox") is Noesis.TextBox,"custom lord search");
        Note("Custom lord list and columns mounted");
        var choices=AccessTools.TypeByName("VanillaQoL.LordChoices");
        var add=AccessTools.Method(AccessTools.Inner(choices,"RandomFilters"),"Add");
        foreach(var pair in new[]{new[]{"RandomAI7","RandomLordFiltersSimple"},new[]{"AIMax_Slider","RandomLordFiltersAdvanced"}})
        {
            var args=new object[]{lobby,pair[0],pair[1]};
            add.Invoke(null,args);
            add.Invoke(null,args);
            var anchor=(Noesis.FrameworkElement)lobby.FindName(pair[0]);
            var children=((Noesis.Panel)anchor.Parent).Children;
            var filter=(Noesis.FrameworkElement)children[children.IndexOf(anchor)+1];
            Check(filter.Name==pair[1] && filter.DataContext!=null,pair[1]);
        }
        Note("Both random lord filters mounted");
        // Instance looks up the visible window. The lobby is still hidden at this point.
        var ai=(FRONT_Multiplayer_AISettings)AccessTools.Field(typeof(FRONT_Multiplayer_AISettings),"instance1").GetValue(null);
        Check(ai!=null,"AI settings view");
        var type=AccessTools.Inner(choices,"Presets");
        var presets=AccessTools.Constructor(type,new[]{typeof(FRONT_Multiplayer_AISettings)}).Invoke(new object[]{ai});
        AccessTools.Method(type,"BuildLists").Invoke(presets,null);
        foreach(var name in new[]{"aivSearchBox","aicSearchBox","aicDropdownPopup","button","dialog"})
            Check(AccessTools.Field(type,name).GetValue(presets)!=null,name);
        Note("AIC/AIV search, dropdown, preset button and dialog mounted");
    }
    static void Run()
    {
        try
        {
            if(!MainViewModel.viewModelLoaded) return;
            var view=MainViewModel.Instance;
            var d=Director.instance;
            if(view==null || d==null) return;
            if(stage==0)
            {
                if(FatControler.currentScene!=Enums.SceneIDS.FrontEnd || !view.Show_Frontend_MainMenu ||
                    view.Show_IntroSequence || view.HUDmain==null || view.HUDIngameMenu==null || EditorDirector.instance==null) return;
                stage++;
                int hooks=0;
                foreach(var method in Harmony.GetAllPatchedMethods())
                    if(Harmony.GetPatchInfo(method).Owners.Contains("VanillaQoL_Serp")) hooks++;
                Note("Menu hooks="+hooks);
                Check(mod ? hooks>25 : hooks==0,"plugin mismatch");
                if(mod)
                {
                    int count=0;
                    foreach(int sprite in new[]{109,354,362,465})
                    {
                        var bitmap=view.GameSprites[sprite] as Noesis.CroppedBitmap;
                        Check(bitmap!=null && bitmap.Source is Noesis.TextureSource && bitmap.SourceRect.X==count*128,"shield "+sprite);
                        count++;
                    }
                    Check((bool)Field("Market","active"),"market inactive");
                    Note("Four atlas regions and market active");
                    if(battle==null) CheckLobbyElements(view);
                }
                var path=Path.Combine(ConfigSettings.GetSavesPath(),battle ?? "test_dustynoattack2.sav");
                if(File.Exists(Path.Combine(Paths.GameRootPath,"roundtrip.sav"))) path=Path.Combine(Paths.GameRootPath,"roundtrip.sav");
                var header=MapFileManager.Instance.GetFileInfoFromFileName(path,path,0,true);
                Check(header!=null,"save header");
                Platform_Multiplayer.Instance.gameMembers=null;
                view.InitNewScene(Enums.SceneIDS.MainGame);
                d.SetPausedState(false);
                EditorDirector.instance.stopGameSim();
                EditorDirector.instance.loadSaveGame(path,header.standAlone_filename,header);
                view.InitObjectiveGoodsPanelDelayed();
                Note("Loaded");
                return;
            }
            Check(!d.MultiplayerGame,"unexpected multiplayer");
            var state=GameData.Instance?.lastGameState;
            if(!d.SimRunning || state==null || FatControler.currentScene!=Enums.SceneIDS.ActualMainGame) return;
            if(stage==1)
            {
                Note("SP at "+state.game_time+" paused="+d.Paused);
                d.SetPausedState(false);
                d.SetEngineFrameRate(40);
                if(mod)
                {
                    d.IncreaseFrameRate();
                    Check(Math.Round(1/d.EngineFrameTime)==45,"speed up");
                    d.DecreaseFrameRate();
                    Check(Math.Round(1/d.EngineFrameTime)==40,"speed down");
                }
                if(mod && AccessTools.TypeByName("VanillaQoL.LocalHud") is Type hud){
                    AccessTools.Method(hud,"BindAmounts").Invoke(null,new object[]{view.HUDAlliesPanel});
                    var count=((System.Collections.IDictionary)Field("LocalHud","amounts")).Count;
                    var root=AccessTools.Method(hud,"Layer").Invoke(null,new object[]{view.HUDRoot});
                    if(count==0) Inspect(view.HUDAlliesPanel.Content as Noesis.DependencyObject,0);
                    Check(count==5 && root!=null,"missing labels/layer");
                    Note("HUD root="+view.HUDRoot.Content.GetType().Name+" layer="+(root!=null)+" amounts="+count+" spectator="+state.spectatorMode+" active="+EditorDirector.instance.ActivePlayerID);
                }
                QualitySettings.vSyncCount=0;
                Application.targetFrameRate=-1;
                first=state.game_time;
                stage++;
                return;
            }
            if(stage==2)
            {
                if(orders){
                    if(state.game_time-first<40 || !Orders(state.game_time)) return;
                    Note("PASS paid repairs and construction/demolition");
                    Application.onBeforeRender-=Run;
                    Application.Quit();
                    return;
                }
                if(volley && !placed && state.game_time-first>=40){
                    placed=true;
                    PerfectPixelWithZoom.instance.SetZoomImmediate(.5f);
                    PlaceForces();
                    if(plannerLoad) CheckPlannerLoad(true);
                }
                if(state.game_time-first<80) return;
                if(battle=="test_gates_vanilla.sav" && !CheckGates()){
                    Check(state.game_time-first<120,"no gate available over 40 ticks");
                    return;
                }
                Note("cap="+Application.targetFrameRate+" vsync="+QualitySettings.vSyncCount);
                Note("Sampling "+Screen.width+"x"+Screen.height+" at "+state.game_time);
                start=first;
                if(battle!=null){
                    flies=(Dictionary<int,Fly>)AccessTools.Field(typeof(GameMap),"flies").GetValue(GameMap.instance);
                    chimps=(Dictionary<int,Chimp>)AccessTools.Field(typeof(GameMap),"chimps").GetValue(GameMap.instance);
                    Note("camera="+GameMap.instance.ScreenCentreTileX+","+GameMap.instance.ScreenCentreTileY+" zoom="+PerfectPixelWithZoom.instance.getZoom());
                }
                first=state.game_time;
                gc=GC.CollectionCount(0);
                stage++;
                return;
            }
            if(stage==4 && Time.frameCount-markerFrame<3) return;
            if(stage==4)
            {
                var api=AccessTools.TypeByName("VanillaQoL.LocalHud");
                var box=Field("LocalHud","input") as Noesis.TextBox;
                Check(box!=null && box.IsKeyboardFocused && FatControler.instance.NoesisHasKeyboard,"chat focus");
                AccessTools.Method(api,"Close").Invoke(null,null);
                Check(!FatControler.instance.NoesisHasKeyboard,"chat focus leaked");
                var layer=(Noesis.Grid)Field("LocalHud","overlay");
                var ping=AccessTools.Field(AccessTools.TypeByName("BugfixesAndQoL.MapPings.PingRuntime"),"Instance").GetValue(null);
                object Get(object obj,string key)=>AccessTools.Field(obj.GetType(),key).GetValue(obj);
                var markers=(System.Collections.IList)Get(Get(ping,"view"),"markers");
                Check(markers.Count==1,"world marker");
                var ring=(Noesis.Ellipse)Get(Get(markers[0],"World"),"Core");
                var echo=(Noesis.Ellipse)Get(Get(markers[0],"Radar"),"Core");
                var screen=ring.PointToScreen(new Noesis.Point(7,7));
                Note("marker screen="+screen.X+","+screen.Y+" HUD="+layer.ActualWidth+"x"+layer.ActualHeight);
                Check(ring.Opacity>0 && ring.Width==14 && Math.Abs(screen.X/Screen.width-.5)<.05 && Math.Abs(screen.Y/Screen.height-.5)<.05,"world marker projection");
                Check(echo.Parent!=null && echo.Opacity>0 && echo.Width==6,"world to radar projection");
                Check(view.HUDRoot.FindName("SerpSendMapPing") is Noesis.Button,"original map ping button");
                var projection=Field("RadarFrame","Displayed");
                int mx=-1,my=-1;
                GameMap.instance.getRotationCentre(ref mx,ref my);
                var uv=AccessTools.Method(projection.GetType(),"Normalized").Invoke(projection,new object[]{(double)mx,(double)my});
                object[] inverse={AccessTools.Field(uv.GetType(),"X").GetValue(uv),AccessTools.Field(uv.GetType(),"Y").GetValue(uv),0,0};
                Check((bool)AccessTools.Method(projection.GetType(),"TryTile").Invoke(projection,inverse) &&
                    Math.Abs((int)inverse[2]-mx)<=1 && Math.Abs((int)inverse[3]-my)<=1,"radar inverse");
                Note("World marker, radar inverse and local chat focus passed");
                stage++;
            }
            if(stage==3 && mod && battle==null && index==300)
            {
                markerFrame=Time.frameCount;
                stage++;
                var api=AccessTools.TypeByName("VanillaQoL.LocalHud");
                AccessTools.Method(api,"Open").Invoke(null,new object[]{view});
                int x=-1,y=-1;
                GameMap.instance.getRotationCentre(ref x,ref y);
                AccessTools.Method(AccessTools.TypeByName("VanillaQoL.RadarTools"),"ShowMarker")
                    .Invoke(null,new object[]{x,y});
                return;
            }
            if(volley) SampleTiming();
            samples[index++]=Time.unscaledDeltaTime*1000;
            if(battle!=null){
                if(state.game_time!=last){
                    long beforeProbe=System.Diagnostics.Stopwatch.GetTimestamp();
                    last=state.game_time;
                    int visible=0,all=0;
                    foreach(var fly in flies.Values){
                        if(fly==null || (fly.gameObjectType!=1 && fly.gameObjectType!=7 && fly.gameObjectType!=24)) continue;
                        all++;
                        if(fly.sprRenderer!=null && fly.sprRenderer.isVisible && fly.sprRenderer.color.a>0) visible++;
                    }
                    if(mod && count%20==0){
                        var health=SampleField("HealthDisplay","active");
                        if(health!=null){
                            var hpMesh=(Mesh)SampleField("HealthDisplay","mesh");
                            if(hpMesh!=null) hpVertices=Math.Max(hpVertices,hpMesh.vertexCount);
                            hpReads=Math.Max(hpReads,(int)AccessTools.Field(health.GetType(),"readCount").GetValue(health));
                            hpBars=Math.Max(hpBars,((System.Collections.ICollection)AccessTools.Field(health.GetType(),"troops").GetValue(health)).Count);
                        }
                    }
                    peakUnits=Math.Max(peakUnits,chimps.Count);
                    peakAll=Math.Max(peakAll,all);
                    peak=Math.Max(peak,visible);
                    total+=visible;
                    count++;
                    if(mod && mesh==null && count%40==0) mesh=(Mesh)SampleField("Trails","trailMesh");
                    if(mesh!=null){
                        if(history==null) history=(System.Collections.ICollection)SampleField("Trails","history");
                        if(mesh.vertexCount>0) segmentPeak=Math.Max(segmentPeak,history.Count);
                    }
                    probeTime+=System.Diagnostics.Stopwatch.GetTimestamp()-beforeProbe;
                }
                if(state.game_time-start<880 && index<samples.Length) return;
                Check(state.game_time-start>=880,"sample buffer");
                if(volley) Check(peak>=200 && peakUnits>=800 && total/count>=50,"insufficient projectile load");
                if(mod){
                    if(battle=="test_gerber.sav"){
                        Note("Tanner changes="+alphaChanged+" min="+alphaMin);
                        Check(alphaChanged>0,"tanner not observed");
                    }
                    if(battle=="test_gates_vanilla.sav") Check(gateMatches>0,"gate not observed");
                    Array.Sort(costs,0,costCount);
                    Check(costCount>5,"no display timing");
                    Note("Display runs="+costCount+" held="+heldFrames+" medianMs="+Cost(50)+" p95Ms="+Cost(95)+" maxMs="+Cost(100));
                    Note("Native unit records="+hpReads+" damaged bars="+hpBars+" vertices="+hpVertices);
                    Check(!(bool)Field("HealthDisplay","failed") && (!volley || hpReads>0) && (!volley || hpVertices>0) && !(bool)Field("MapGraphics","failed"),"health view");
                }
                Note("samples="+count+" chimpsPeak="+peakUnits+" missilesPeak="+peakAll+" visiblePeak="+peak+" visibleMean="+((double)total/count)+" segmentsPeak="+segmentPeak);
            }
            else if(index<samples.Length) return;
            int collections=GC.CollectionCount(0)-gc;
            if(volley) ReportTiming();
            if(plannerLoad) CheckPlannerLoad(false);
            Array.Sort(samples,0,index);
            Check(state.game_time>first && !view.Show_HUD_MissionOver && view.Show_InGame,"game not running");
            if(mod && battle==null)
            {
                Check((IntPtr)Field("WorldView","image")!=IntPtr.Zero && !(bool)Field("HealthDisplay","failed"),"native read layer");
                var binding=Field("HealthDisplay","toggle");
                var keyCode=(KeyCode)AccessTools.Property(binding.GetType(),"MainKey").GetValue(binding);
                bool muted=File.Exists(Path.Combine(Paths.GameRootPath,"mute.enabled"));
                bool resuming=File.Exists(Path.Combine(Paths.GameRootPath,"roundtrip.sav"));
                Check(keyCode==(muted?KeyCode.None:resuming?KeyCode.F8:KeyCode.H),"health binding");
                Check(((System.Collections.IList)Field("Deliveries","rules")).Count==0 &&
                    ((System.Collections.IList)Field("BuildingOrders","pending")).Count==0,"fresh session");
                Note("Health key="+keyCode+" no active deliveries/orders");
                var world=AccessTools.TypeByName("VanillaQoL.WorldView");
                int keeps=0;
                var sync=Field("WorldView","sync");
                Check(System.Threading.Monitor.TryEnter(sync,1000),"keep fixture lock");
                try {
                for(int player=1;player<=8;player++){
                    object[] keep={player,-1,-1,0};
                    if((bool)AccessTools.Method(world,"Keep").Invoke(null,keep)){
                        Note("Keep "+player+" "+keep[1]+","+keep[2]);
                        keeps++;
                    }
                }
                } finally { System.Threading.Monitor.Exit(sync); }
                Check(keeps>0,"no keep found");
                var limit=AccessTools.Method(world,"BelowLimit");
                Check(!(bool)limit.Invoke(null,new object[]{1,15,2,1}),"recipient limit");
                Check(!(bool)limit.Invoke(null,new object[]{0,15,1,1}),"recipient id");
                Check(!(bool)Field("MapGraphics","failed"),"map graphics");
                var policy=AccessTools.TypeByName("VanillaQoL.GatehouseTargetMarkerHeightPolicy");
                foreach(int image in new[]{82,89,90,105}){
                    object[] args={true,107,image,image<90?12:10,false,true,false,true,0x100u,45,-6};
                    var adjust=AccessTools.Method(policy,"TryAdjust");
                    Check((bool)adjust.Invoke(null,args) && (int)args[10]==14,"marker height");
                    args[8]=0x10000100u;
                    Check(!(bool)adjust.Invoke(null,args) && (int)args[10]==14,"elevated marker");
                }
                var choices=AccessTools.TypeByName("VanillaQoL.LordChoices");
                var prefs=AccessTools.Field(choices,"saved");
                var backup=prefs.GetValue(null);
                Check(backup!=null,"AI preferences not loaded");
                try{
                    var slot=new FRONT_Multiplayer.MPAIVInfo();
                    slot.Init(0,"");
                    var key=(string)AccessTools.Method(choices,"Key").Invoke(null,new object[]{slot});
                    var pool=AccessTools.Field(choices,"pool");
                    var profile=AccessTools.Field(choices,"profile");
                    var avoid=AccessTools.Field(choices,"avoidDuplicates");
                    var beforePool=pool.GetValue(null);
                    var beforeProfile=profile.GetValue(null);
                    var beforeAvoid=avoid.GetValue(null);
                    try {
                        var parse=AccessTools.Method(choices,"ParsePool");
                        Check(parse.Invoke(null,new object[]{"0,29"})==null,"invalid DLC selector");
                        var allowed=(int[])parse.Invoke(null,new object[]{"0,1,1"});
                        Check(allowed.Length==2,"pool deduplication");
                        pool.SetValue(null,allowed);
                        avoid.SetValue(null,true);
                        Check((int)AccessTools.Method(choices,"Pick").Invoke(null,new object[]{new[]{slot}})==1,"repeat AI opponent");
                        profile.SetValue(null,"Profile/test/");
                        Check((string)AccessTools.Method(choices,"Key").Invoke(null,new object[]{slot})!=key,"AI profile collision");
                        Note("AI profile and filter passed");
                    }
                    finally { pool.SetValue(null,beforePool); profile.SetValue(null,beforeProfile); avoid.SetValue(null,beforeAvoid); }
                    var values=new List<object>{"builtin","3",""};
                    prefs.SetValue(null,new Dictionary<string,object>{{key,values}});
                    var restore=AccessTools.Method(choices,"Restore");
                    Check((bool)restore.Invoke(null,new object[]{slot}) && slot.rotation==3,"AI memory");
                    values[0]="list"; values[1]="1"; values.Add("missing");
                    Check(!(bool)restore.Invoke(null,new object[]{slot}) && slot.rotation==3 && slot.builtIn,"missing AI asset changed slot");
                    Note("AI rotation and missing file passed");
                } finally {prefs.SetValue(null,backup);}
                Check((bool)Field("SavegameMissingMap.SavegameFix","Enabled"),"recovery not installed");
                var fixture=new HUD_IngameMenu.RestartSkirmishMapInfo
                {
                    selectedHeader=new FileHeader { fileName="Missing-VanillaQoL-Probe-8f4107.map" },
                    MPsetupData=new EngineInterface.MultiplayerSetupData(),
                    aivs=Array.Empty<FRONT_Multiplayer.MPAIVInfo>()
                };
                byte[] original=fixture.encode();
                var recovered=HUD_IngameMenu.RestartSkirmishMapInfo.decode(original,false);
                Check(recovered!=null && recovered.selectedHeader==null,"missing map");
                Check(System.Linq.Enumerable.SequenceEqual(original,recovered.encode()),"restart metadata changed");
                Note("Missing map roundtrip passed");
                Check(Field("LocalHud","plan")!=null,"HUD tools");
                var panel=AccessTools.TypeByName("VanillaQoL.ObserverPanel");
                if(state.spectatorMode!=0 && EditorDirector.instance.ActivePlayerID<=0)
                {
                    var observer=Field("ObserverPanel","instance");
                    Check(observer!=null && Field("LocalHud","crown")!=null,"spectator HUD missing");
                    var matrix=new int[81];
                    matrix[1]=7; matrix[10]=20; matrix[19]=3;
                    Check((long)AccessTools.Method(panel,"Losses").Invoke(null,new object[]{matrix,1})==10,"environment losses");
                    var columns=AccessTools.Method(panel,"Columns");
                    Check(columns.Invoke(null,new object[]{"Army,Wood,Army,Fear"})==null,"duplicate metric");
                    Check(columns.Invoke(null,new object[]{"Gold,Unknown,Food,Army"})==null,"unknown metric");
                    var custom=AccessTools.Field(panel,"custom");
                    var savedColumns=custom.GetValue(null);
                    custom.SetValue(null,columns.Invoke(null,new object[]{"Losses,Food,Army,Merit"}));
                    for(int i=0;i<6;i++){
                        AccessTools.Field(panel,"page").SetValue(null,i);
                        AccessTools.Method(panel,"ReadScores").Invoke(observer,null);
                        int rows=((System.Collections.ICollection)AccessTools.Field(panel,"rows").GetValue(observer)).Count;
                        Note("Statistics page="+i+" rows="+rows);
                        Check(rows>0,"empty scores");
                        if(i==5){
                            var firstRow=((System.Collections.IList)AccessTools.Field(panel,"rows").GetValue(observer))[0];
                            int id=(int)AccessTools.Field(firstRow.GetType(),"Number").GetValue(firstRow);
                            var amount=(string)AccessTools.Field(firstRow.GetType(),"B").GetValue(firstRow);
                            Check(amount==EngineInterface.GetMPScoreData().food_produced[id].ToString(),"custom metric");
                        }
                    }
                    custom.SetValue(null,savedColumns);
                    AccessTools.Method(panel,"ReadScores").Invoke(observer,null);
                    var mood=(int?[])AccessTools.Field(panel,"fear").GetValue(observer);
                    Check(mood[1].HasValue && mood[1]>=-5 && mood[1]<=5,"fear range");
                    Note("Custom columns, losses and fear passed");
                }
                var bp=AccessTools.TypeByName("VanillaQoL.Blueprint");
                AccessTools.Method(bp,"Request").Invoke(null,null);
                AccessTools.Method(bp,"InputStep").Invoke(null,null);
                int RenderedTiles()
                {
                    var render=Field("Blueprint","result");
                    return (int)AccessTools.Property(render.GetType(),"RenderedTiles").GetValue(render);
                }
                Check(RenderedTiles()>0,"blueprint");
                Note("Blueprint tiles="+RenderedTiles());
                var catalog=(List<string>)Field("Blueprint","catalog");
                int selected=(int)Field("Blueprint","selected");
                catalog.Insert(selected,Path.Combine(Paths.GameRootPath,"missing.aivjson"));
                Check((bool)AccessTools.Method(bp,"LoadPlan").Invoke(null,new object[]{1}) &&
                    (int)Field("Blueprint","selected")==selected+1,"missing plan skip");
                Note("Missing plan skipped");
                AccessTools.Method(bp,"Menu").Invoke(null,null);
                var plannerPanel=(Noesis.FrameworkElement)Field("Blueprint","panel");
                var planner=Field("Blueprint","hud");
                var visible=AccessTools.Property(planner.GetType(),"SettingsPanelVisible");
                Check((bool)visible.GetValue(planner) && plannerPanel.FindName("CastlePlannerCastleSearchTextBox") is Noesis.TextBox &&
                    plannerPanel.FindName("CastlePlannerBlueprintDragHandle") is Noesis.Border,"blueprint controls");
                AccessTools.Method(bp,"Menu").Invoke(null,null);
                Check(!(bool)visible.GetValue(planner),"close blueprint panel");
                int builtin=catalog.FindIndex(f=>f.StartsWith("Vanilla Rat "));
                Check(builtin>=0,"built-in list");
                AccessTools.Field(bp,"chosen").SetValue(null,catalog[builtin]);
                AccessTools.Method(bp,"Request").Invoke(null,null);
                AccessTools.Method(bp,"InputStep").Invoke(null,null);
                Check((int)Field("Blueprint","selected")==builtin && RenderedTiles()>0,"built-in plan");
                Note("Built-in "+catalog[builtin]+" tiles="+RenderedTiles()+" plans="+catalog.Count);
                AccessTools.Method(bp,"Close").Invoke(null,null);
                Check((int)Field("RadarRebindOptimization","skipLogged")==1,"radar did not skip");
                Check(!(bool)Field("Trails","failed"),"trails fault");
                var pivot=(Vector2)AccessTools.Method(typeof(GameMap),"getPivotOffset",new[]{typeof(int)})
                    .Invoke(GameMap.instance,new object[]{(int)Enums.eChimps.CHIMP_TYPE_ARAB_BALLISTA});
                Check(pivot==new Vector2(-1f/32,12f/32),"ballista");
                if(File.Exists(Path.Combine(Paths.GameRootPath,"mute.enabled")))
                {
                    var filter=AccessTools.Method(AccessTools.TypeByName("VanillaQoL.RadarTools"),"FilterSpeech");
                    Check(!(bool)filter.Invoke(null,new object[]{1,"ai",false,true,0}),"AI speech");
                    Check((bool)filter.Invoke(null,new object[]{2,"troops",true,false,0}),"troop speech");
                    Note("AI filter passed");
                }
                d.SetPausedState(true);
                Check(d.Paused,"pause");
                d.SetPausedState(false);
                Check(!d.Paused,"resume");
                Note("Radar, ballista and pause passed");
                d.SetEngineFrameRate(90);
                d.IncreaseFrameRate();
                Check(Math.Round(1/d.EngineFrameTime)==95,"extended speed");
                d.SetEngineFrameRate(40);
                var type=AccessTools.TypeByName("VanillaQoL.Autosave");
                Func<string,bool> writer=file=>EngineInterface.SaveSaveGame(file,-1,-1,-1,-1);
                var saved=AccessTools.Method(type,"WriteSaveFile").Invoke(null,new object[]{Paths.GameRootPath,writer});
                Check((bool)saved,"save failed");
                Note("Extended speed and save passed");
            }
            if(mod && volley && (int)Field("Trails","length")>0) Check(segmentPeak>100,"insufficient segments");
            if(mod && battle!=null) Check(!(bool)Field("Trails","failed"),"trails fault");
            Note("PASS frames="+index+" medianMs="+samples[index/2]+" p95Ms="+samples[index*95/100]+" p99Ms="+samples[index*99/100]+" GC="+collections+" ticks="+(state.game_time-first));
        }
        catch(Exception ex){Note("FAIL "+ex);}
        Application.onBeforeRender-=Run;
        Application.Quit();
    }
}
