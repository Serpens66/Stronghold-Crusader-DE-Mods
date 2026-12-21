using System;
using System.IO;
using System.Diagnostics;
using BepInEx;
using HarmonyLib;
using CrusaderDE;

// Probe only. Prefix/postfix pairs in processTestMap bracket the other Harmony
// patches. Do not retain game objects or access the simulation from these hooks.
public sealed partial class Probe
{
    static bool uncached;
    static long probeTime;
    static readonly System.Collections.Generic.Dictionary<string,System.Reflection.FieldInfo> sampleFields=
        new System.Collections.Generic.Dictionary<string,System.Reflection.FieldInfo>();
    static object SampleField(string type,string field)
    {
        if(uncached) return Field(type,field=="trailMesh"?"mesh":field);
        return sampleFields[field].GetValue(null);
    }
    static long mapStart,mapBody,mapEnd,stamp,firstStamp,dirStart,dirTime,drawTime,bodyTime,prepTime,hpTime;
    static int priorGC,measured;
    struct Timing
    {
        internal double probe,elapsed,body,draw,prepare,hp,director;
        internal bool collection;
        internal int tick;
    }
    static readonly Timing[] timings=new Timing[120000];
    static void StartDirector()=>dirStart=Stopwatch.GetTimestamp();
    static void EndDirector()=>dirTime+=Stopwatch.GetTimestamp()-dirStart;
    static void StartMap()=>mapStart=Stopwatch.GetTimestamp();
    static void BodyMap(){mapBody=Stopwatch.GetTimestamp();prepTime+=mapBody-mapStart;}
    static void EndMap(){mapEnd=Stopwatch.GetTimestamp();bodyTime+=mapEnd-mapBody;}
    static void AfterMap()=>drawTime+=Stopwatch.GetTimestamp()-mapEnd;
    // Optional diagnostic pass, separate from the FPS comparison.
    static long longestCall;
    static System.Reflection.MethodBase longestMethod;
    static void StartCall(out long __state) => __state=Stopwatch.GetTimestamp();
    static void EndCall(long __state,System.Reflection.MethodBase __originalMethod)
    {
        if(stamp==0) return;
        long elapsed=Stopwatch.GetTimestamp()-__state;
        if(elapsed>longestCall) { longestCall=elapsed; longestMethod=__originalMethod; }
    }
    static long pipMax,meritMax,achMax,runMax,runEnd,meritEnd;
    static int pipCount,meritCount,achCount;
    static void NestedEnd(long __state,System.Reflection.MethodBase __originalMethod)
    {
        if(System.Threading.Interlocked.Read(ref stamp)==0) return;
        long now=Stopwatch.GetTimestamp(),elapsed=now-__state;
        switch(__originalMethod.Name)
        {
            case "run": if(elapsed>runMax) {runMax=elapsed;runEnd=now;} break;
            case "ShowAlliesPip": pipCount++; pipMax=Math.Max(pipMax,elapsed); break;
            case "GetMeritData": meritCount++; if(elapsed>meritMax){meritMax=elapsed;meritEnd=now;} break;
            case "SetAchData": achCount++; achMax=Math.Max(achMax,elapsed); break;
        }
    }
    static void TimeFrames()
    {
        uncached=File.Exists(Path.Combine(Paths.GameRootPath,"uncached.enabled"));
        Note("package="+File.ReadAllText(Path.Combine(Paths.GameRootPath,"package.txt"))+" uncached="+uncached);
        if(mod && !uncached)
        {
            foreach(string name in new[]{"active","mesh","history"})
                sampleFields[name]=AccessTools.Field(AccessTools.TypeByName("VanillaQoL."+(name=="history"?"Trails":"HealthDisplay")),name);
            sampleFields["trailMesh"]=AccessTools.Field(AccessTools.TypeByName("VanillaQoL.Trails"),"mesh");
        }
        if(!volley) return;
        var patch=new Harmony("Serp.VanillaProbe.FrameTiming");
        HarmonyMethod At(string name,int priority)=>new HarmonyMethod(typeof(Probe),name){priority=priority};
        if(File.Exists(Path.Combine(Paths.GameRootPath,"trace-director.enabled")))
        {
            foreach(string name in new[]{"CrusaderDE.HUD_AlliesPanel:ShowAlliesPip","EngineInterface:GetMeritData",
                "EngineInterface:SetAchData","EngineInterface:run"})
                patch.Patch(AccessTools.Method(name),At(nameof(StartCall),Priority.First),At(nameof(NestedEnd),Priority.Last));
            foreach(string name in new[]{"Director:monitorCursors","GameMap:PreCalcScreenCentre",
                "TilemapManager:startTileRefresh","MemoryBuffers:getNextBufferToRender",
                "GameMap:ApplyRadarMap","GameMap:experimentalRowManager","TilemapManager:endTileRefresh",
                "FatControler:NoesisGUIUpdateChecksInGame","FatControler:NoesisGUIUpdateChecksComplete"})
                patch.Patch(AccessTools.Method(name),At(nameof(StartCall),Priority.First),At(nameof(EndCall),Priority.Last));
        }
        var map=AccessTools.Method(typeof(GameMap),"processTestMap");
        patch.Patch(map,At(nameof(StartMap),Priority.First),At(nameof(EndMap),Priority.First));
        patch.Patch(map,At(nameof(BodyMap),Priority.Last),At(nameof(AfterMap),Priority.Last));
        patch.Patch(AccessTools.Method(typeof(Director),"Update"),At(nameof(StartDirector),Priority.First),At(nameof(EndDirector),Priority.Last));
    }
    static void SampleTiming()
    {
        long now=Stopwatch.GetTimestamp();
        int collections=GC.CollectionCount(0);
        double ms=1000.0/Stopwatch.Frequency;
        if(stamp==0) firstStamp=now;
        else timings[measured++]=new Timing{tick=GameData.Instance.lastGameState.game_time,probe=probeTime*ms,elapsed=(now-stamp)*ms,body=bodyTime*ms,draw=drawTime*ms,
            prepare=prepTime*ms,hp=hpTime*ms,director=dirTime*ms,collection=collections!=priorGC};
        priorGC=collections;
        stamp=now;
        probeTime=dirTime=bodyTime=drawTime=prepTime=hpTime=0;
    }
    // After sampling only. Force contention on the real monitor and verify
    // both indicator states survive, then let Vanilla perform the due refresh.
    static void VerifyPip()
    {
        var view=MainViewModel.Instance;
        var panel=view.HUDAlliesPanel;
        Check(view.SkirmishModeVisAlly && !view.AlliesPanelVisible,"closed allies panel required");
        var gate=AccessTools.Field(typeof(EngineInterface),"threadLock").GetValue(null);
        var due=AccessTools.Field(typeof(HUD_AlliesPanel),"lastAlliesPipTime");
        var last=AccessTools.Field(typeof(HUD_AlliesPanel),"lastAlliesPip");
        var oldTime=due.GetValue(panel);
        var oldValue=last.GetValue(panel);
        using(var ready=new System.Threading.ManualResetEvent(false))
        using(var release=new System.Threading.ManualResetEvent(false))
        {
            var owner=new System.Threading.Thread(()=>{
                if(!System.Threading.Monitor.TryEnter(gate,2000)) return;
                try { ready.Set(); release.WaitOne(500); }
                finally { System.Threading.Monitor.Exit(gate); }
            }) { IsBackground=true };
            int reads=meritCount;
            owner.Start();
            try
            {
                try
                {
                    Check(ready.WaitOne(2500),"test lock unavailable");
                    due.SetValue(panel,DateTime.MinValue);
                    foreach(bool value in new[]{true,false})
                    {
                        last.SetValue(panel,value);
                        Check(panel.ShowAlliesPip()==value && (DateTime)due.GetValue(panel)==DateTime.MinValue &&
                            meritCount==reads && owner.IsAlive,"busy indicator changed or blocked");
                    }
                }
                finally { release.Set(); Check(owner.Join(3000),"test lock release"); }
                lock(gate)
                {
                    panel.ShowAlliesPip();
                    Check(meritCount==reads+1 && (DateTime)due.GetValue(panel)>DateTime.UtcNow,"missed deferred read");
                    panel.ShowAlliesPip();
                    Check(meritCount==reads+1,"duplicate refresh");
                }
                Check(!System.Threading.Monitor.IsEntered(gate),"leaked monitor");
                Note("Indicator busy true/false, retry, cooldown and release OK");
            }
            finally { due.SetValue(panel,oldTime); last.SetValue(panel,oldValue); }
        }
    }
    static void ReportTiming()
    {
        if(mod)
        {
            var bars=(UnityEngine.Mesh)SampleField("HealthDisplay","mesh");
            Check(bars!=null && bars.vertexCount>0 && bars.vertexCount%8==0,"bar mesh");
            int[] pattern={0,1,2,0,2,3};
            var indices=bars.triangles;
            Check(indices.Length==bars.vertexCount/4*6,"bar index count");
            for(int i=0;i<indices.Length;i++) Check(indices[i]==i/6*4+pattern[i%6],"bar topology");
            if(mesh!=null && history!=null && history.Count>0)
            {
                int n=mesh.vertexCount;
                Check(n>=3*history.Count && mesh.uv.Length==n && mesh.colors32.Length==n,"trail attributes");
                var triangles=mesh.triangles;
                Check(triangles.Length>=3*history.Count,"trail index count");
                foreach(int i in triangles) Check(i>=0 && i<n,"trail index");
                foreach(var c in mesh.colors32) Check(c.a>0 && c.a<=145,"fade");
                Note($"mesh OK bars={bars.vertexCount} trails={n} segments={history.Count} indices={triangles.Length}");
            }
        }
        double seconds=(stamp-firstStamp)/(double)Stopwatch.Frequency;
        Check(measured>100 && seconds>0,"timing window");
        Note($"wall={seconds:F3} fps={measured/seconds:F2} ticksPerSecond={(GameData.Instance.lastGameState.game_time-first)/seconds:F2}");
        int maxIndex=0,over16=0,over33=0;
        for(int i=0;i<measured;i++)
        {
            if(timings[i].elapsed>timings[maxIndex].elapsed) maxIndex=i;
            if(timings[i].elapsed>16.667) over16++;
            if(timings[i].elapsed>33.333) over33++;
        }
        double scale=1000.0/Stopwatch.Frequency;
        if(longestMethod!=null) Note($"pip={pipCount}/{pipMax*scale:F3} merit={meritCount}/{meritMax*scale:F3} ach={achCount}/{achMax*scale:F3} run={runMax*scale:F3} endDelta={(meritEnd-runEnd)*scale:F3}");
        if(longestMethod!=null) Note($"longest={longestMethod.DeclaringType.Name}.{longestMethod.Name} elapsedMs={longestCall*1000.0/Stopwatch.Frequency:F2}");
        var worst=timings[maxIndex];
        Note($"worstTick={worst.tick} director={worst.director:F2} body={worst.body:F2} draw={worst.draw:F2} hp={worst.hp:F2} probe={worst.probe:F2} gc={worst.collection}");
        Array.Sort(timings,0,measured,System.Collections.Generic.Comparer<Timing>.Create((a,b)=>a.elapsed.CompareTo(b.elapsed)));
        int top=measured*99/100,maps=0,slowMap=0,slowGC=0,slowHP=0;
        double probe=0,gcMs=0,slowProbe=0,gcMax=0;
        double draw=0,body=0,prep=0,hp=0,slowDir=0,slowDraw=0,slowBody=0,slowElapsed=0,slowHPms=0;
        for(int i=0;i<measured;i++)
        {
            var t=timings[i];
            if(t.body>0) maps++;
            probe+=t.probe;
            if(t.collection) {gcMs+=t.elapsed;gcMax=Math.Max(gcMax,t.elapsed);}
            draw+=t.draw; body+=t.body; prep+=t.prepare; hp+=t.hp;
            if(i<top) continue;
            if(t.body>0) slowMap++;
            if(t.collection) slowGC++;
            if(t.hp>0) slowHP++;
            slowProbe+=t.probe;slowDir+=t.director;slowBody+=t.body;slowDraw+=t.draw;slowElapsed+=t.elapsed;slowHPms+=t.hp;
        }
        if(mod && longestMethod!=null && AccessTools.TypeByName("VanillaQoL.AlliesPip")!=null) VerifyPip();
        Check(maps>500 && draw>=0 && body>0 && prep>=0,"map timings");
        int slowCount=measured-top;
        Note($"maxFrameIndex={maxIndex} totalAbove16Ms={over16} totalAbove33Ms={over33}");
        Note($"probeMs={probe:F2} slowProbeMs={slowProbe:F2} GCframesMs={gcMs:F2} maxGCFrame={gcMax:F2} maxMs={timings[measured-1].elapsed:F2} wallP99={timings[top].elapsed:F3}");
        Note($"maps={maps} bodyMs={body:F2} prepMs={prep:F2} drawMs={draw:F2} hpMs={hp:F2}");
        Note($"slow={slowCount} withMap={slowMap} withGC={slowGC} withHP={slowHP} totalMs={slowElapsed:F2} directorMs={slowDir:F2} bodyMs={slowBody:F2} drawMs={slowDraw:F2} hpMs={slowHPms:F2}");
    }
}
