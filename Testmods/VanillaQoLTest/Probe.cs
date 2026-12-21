using System;
using System.IO;
using BepInEx;
using CrusaderDE;
using UnityEngine;
using HarmonyLib;

[BepInPlugin("Serp.VanillaProbe", "SP Probe", "1.0.0")]
[BepInDependency("VanillaQoL_Serp", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Probe : BaseUnityPlugin
{
    static int stage, index, first, gc;
    static bool mod;
    static float[] samples;
    static void Note(string line) => File.AppendAllText(Path.Combine(Paths.GameRootPath,"probe.txt"),line+Environment.NewLine);
    void Awake()
    {
        if (!File.Exists(Path.Combine(Paths.GameRootPath,"probe.enabled"))) return;
        mod = File.Exists(Path.Combine(Paths.GameRootPath,"mod.enabled"));
        samples=new float[File.Exists(Path.Combine(Paths.GameRootPath,"long.enabled")) ? 24000 : 2400];
        Note("Boot mod="+mod);
        Application.runInBackground = true;
        Application.onBeforeRender += Run;
    }
    static void Check(bool ok,string msg) { if(!ok) throw new Exception(msg); }
    static object Field(string type,string field) => AccessTools.Field(AccessTools.TypeByName("VanillaQoL."+type),field).GetValue(null);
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
                }
                var path=Path.Combine(ConfigSettings.GetSavesPath(),"test_dustynoattack2.sav");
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
                QualitySettings.vSyncCount=0;
                Application.targetFrameRate=-1;
                first=state.game_time;
                stage++;
                return;
            }
            if(stage==2)
            {
                if(state.game_time-first<80) return;
                Note("cap="+Application.targetFrameRate+" vsync="+QualitySettings.vSyncCount);
                Note("Sampling "+Screen.width+"x"+Screen.height+" at "+state.game_time);
                first=state.game_time;
                gc=GC.CollectionCount(0);
                stage++;
                return;
            }
            samples[index++]=Time.unscaledDeltaTime*1000;
            if(index<samples.Length) return;
            int collections=GC.CollectionCount(0)-gc;
            Array.Sort(samples);
            Check(state.game_time>first && !view.Show_HUD_MissionOver && view.Show_InGame,"game not running");
            if(mod)
            {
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
            Note("PASS frames="+index+" medianMs="+samples[index/2]+" p95Ms="+samples[index*95/100]+" p99Ms="+samples[index*99/100]+" GC="+collections+" ticks="+(state.game_time-first));
        }
        catch(Exception ex){Note("FAIL "+ex);}
        Application.onBeforeRender-=Run;
        Application.Quit();
    }
}
