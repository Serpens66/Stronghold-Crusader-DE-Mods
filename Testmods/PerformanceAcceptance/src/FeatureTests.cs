using System;
using System.Collections.Generic;
using System.Diagnostics;
using APIShared;
using APIShared.Presentation;
using SHCDESE.API;
using SHCDESE.Interop;

namespace InGameTestFramework
{
    public sealed partial class TestModule
    {
        // Count the union of the game's refresh rectangles using four writes per
        // change. Compute coverage only after the frame timer has stopped.
        private sealed class Coverage
        {
            private readonly int[,] delta = new int[802,402];
            private int l=-1, r=-1, t=-1, b=-1;
            public int Changes;
            public void Include(int left, int right, int top, int bottom)
            {
                if (left==l && right==r && top==t && bottom==b) return;
                l=left; r=right; t=top; b=bottom;
                Changes++;
                int x = Math.Max(1, left), y = Math.Max(1, Math.Min(top,bottom));
                int endX = Math.Min(400,right)+1, endY = Math.Min(800,Math.Max(top,bottom))+1;
                if (x>=endX || y>=endY) return;
                delta[y,x]++; delta[y,endX]--; delta[endY,x]--; delta[endY,endX]++;
            }
            public int Count()
            {
                int count=0;
                for (int y=1; y<=800; y++)
                for (int x=1; x<=400; x++)
                {
                    delta[y,x] += delta[y-1,x]+delta[y,x-1]-delta[y-1,x-1];
                    if (delta[y,x]>0) count++;
                }
                return count;
            }
        }

        // GameMap.createRowsAndTiles: each pair of display rows advances both
        // tile coordinates by one. A horizontal column advances x and reduces y.
        private static (float X, float Y) Point(int col, int pair)
        {
            float x=0,y=0;
            TilemapManager.instance.translateTileToScreenCoords(pair+col,399+pair-col,1,ref x,ref y);
            return (x,y);
        }

        private sealed class Route
        {
            private readonly (float X,float Y) origin=Point(8,10), right=Point(392,10), bottom=Point(8,390);
            public void Position(double progress, bool sweep)
            {
                double col, row;
                if (sweep)
                {
                    // Twenty alternating traversals, with a continuous vertical
                    // link at each end. One row pair is half a column in pixels.
                    double distance = progress * (20 * 384 + 19 * 10);
                    int lane = Math.Min(19,(int)(distance / 394));
                    double local = distance - 394*lane;
                    col = Math.Min(1,local/384);
                    if ((lane & 1)!=0) col=1-col;
                    row = (lane + Math.Max(0,local-384)/10)/19;
                }
                else
                {
                    col = Math.Abs(2*progress-1);
                    row = 0.5;
                }
                CameraControls2D.instance.setCameraPos(
                    (float)(origin.X+(right.X-origin.X)*col+(bottom.X-origin.X)*row),
                    (float)(origin.Y+(right.Y-origin.Y)*col+(bottom.Y-origin.Y)*row));
                GameMap.instance.PreCalcScreenCentre();
            }
        }

        private static IEnumerable<Wait> Sample(int mask, string label, double duration, Route route=null,
            bool sweep=false, int selected=0, bool withZone=false)
        {
            var w=new Window { Area = new Coverage(), MinCount=int.MaxValue };
            int n=0, over8=0, over16=0, over33=0, over50=0, moves=0;
            int minX=800, maxX=0, minY=800, maxY=0;
            var map=GameMap.instance;
            int lastX=map.ScreenCentreTileX, lastY=map.ScreenCentreTileY;
            Runner.Require(RadarPresentation.TryGetDisplayedProjection(out var before),"No initial projection");
            int gc=GC.CollectionCount(0), begin=Ticks;
            long start=Stopwatch.GetTimestamp(), previous=start;
            current=w;
            try
            {
                while (true)
                {
                    double fraction=(previous-start)*TickMs/(1000*duration);
                    route?.Position(Math.Min(1,fraction),sweep);
                    yield return NextFrame.Instance;
                    long now=Stopwatch.GetTimestamp();
                    double ms=(now-previous)*TickMs;
                    if (n>=Frames.Length) throw new StepFailure("Frame sample limit exceeded");
                    Frames[n++]=ms;
                    if(ms>8.33333) over8++;
                    if(ms>16.66667) over16++;
                    if(ms>33.33333) over33++;
                    if(ms>50) over50++;
                    int x=map.ScreenCentreTileX, y=map.ScreenCentreTileY;
                    if (x!=lastX || y!=lastY) moves++;
                    lastX=x; lastY=y;
                    minX=Math.Min(minX,x); maxX=Math.Max(maxX,x);
                    minY=Math.Min(minY,y); maxY=Math.Max(maxY,y);
                    previous=now;
                    if (fraction>=1) break;
                }
            }
            finally { current=null; }
            int ticks=Ticks-begin, collections=GC.CollectionCount(0)-gc;
            double seconds=(previous-start)*TickMs/1000;
            Runner.Require(RadarPresentation.TryGetDisplayedProjection(out var after),"Missing final projection");
            Array.Sort(Frames,0,n);
            int covered=w.Area.Count();
            AcceptLog.Info(FormattableString.Invariant($"FOCUS_RESULT mask={mask} phase={label} sec={seconds:F3} ticks={ticks} tps={ticks/seconds:F2} frames={n} fps={n/seconds:F2} p50={Frames[n/2]:F3} p95={Frames[n*95/100]:F3} p99={Frames[n*99/100]:F3} p999={Frames[n*999/1000]:F3} max={Frames[n-1]:F3} over8={over8} over16={over16} over33={over33} over50={over50} gc={collections} copies={w.Copies} compact={w.Compact} saved={w.PayloadSaved} minN={w.MinCount} maxN={w.MaxCount} wrong={w.Wrong} scans={w.Scans} skips={w.Skips} scanUs={w.Trigger*TickMs*1000/(w.Scans+w.Skips):F2} tileMs={w.Tile*TickMs/n:F5} prepared={w.Prepared} draws={after.Sequence-before.Sequence} moves={moves} rects={w.Area.Changes} covered={covered} minX={minX} maxX={maxX} minY={minY} maxY={maxY}"));
            Runner.Require(ticks>0 && w.Copies>0 && w.Wrong==0 && w.MinCount==selected && w.MaxCount==selected &&
                w.Compact==((mask&2)==0?0:w.Copies),"Unexpected selection in "+label);
            bool skip=(mask&1)!=0 && !withZone;
            Runner.Require((skip?w.Skips:w.Scans)>0 && (skip?w.Scans:w.Skips)==0,"Trigger mismatch in "+label);
            Runner.Require(!TileLookahead.Failed && w.TileCalls>0 && ((mask&4)!=0 || w.Prepared==0),"Tile failure");
            Runner.Require(after.Sequence>before.Sequence && after.Width==before.Width,"Radar stalled");
            Runner.Require(route==null ? moves<5 : moves>100,"Unexpected camera motion in "+label);
            if(sweep) Runner.Require(covered>=300000 && maxX-minX>710 && maxY-minY>710,"Map bounds not reached");
        }

        // SP fixture: the stress save has no eligible local army. Use a fixed
        // skirmish, create the same cohort on the simulation thread and check
        // the native selection before timing each real PlayState copy.
        private static IEnumerable<Wait> SelectionTest(Step step)
        {
            Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer == false &&
                WorldActions.Local() == 1 && GameTriggerManager.Instance.GetAllTriggers().Length == 0,
                "Selection fixture needs a local player in the fixed skirmish");
            string profile=step.Arg(0,"original");
            bool joined=profile!="original";
            if(joined) VerifyOwners();
            else triggers.SetValue(null,false);
            TileLookahead.Enabled=false;
            radar.SetInterval(100);
            radar.SetPanInterval(joined?33:0);
            var ids=new List<int>(128);
            Exception failure=null;
            int state=0;
            unsafe void Spawn(int tick)
            {
                if (System.Threading.Interlocked.CompareExchange(ref state,1,0)!=0) return;
                try
                {
                    const int owner=1; // Lobby.StartPositions assigns the local slot first.
                    var keep=GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(owner);
                    var tiles=GameTileManagerAPI.Instance;
                    for(int dy=3;dy<=32 && ids.Count<128;dy++)
                    for(int dx=-16;dx<=16 && ids.Count<128;dx++)
                    {
                        int x=keep.X+dx, y=keep.Y+dy;
                        if(!tiles.IsTileInsideMapBounds(x,y)) continue;
                        int tile=tiles.GetTileId(x,y);
                        if(!tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileBuildingId(tile)!=0) continue;
                        int id=checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner,owner,x,y,
                            tiles.GetTileHeight(tile),eChimps.CHIMP_TYPE_ARCHER));
                        Runner.Require(id>0 && UnitAccess.TryGetById(id,out var unit,out _) &&
                            unit->r_UnitChimp==eChimps.CHIMP_TYPE_ARCHER && unit->r_ControllableForPlayerId==owner &&
                            unit->r_CurrentTilePositionX==x && unit->r_CurrentTilePositionY==y && !ids.Contains(id),
                            "Archer creation or position mismatch");
                        ids.Add(id);
                    }
                }
                catch(Exception ex) { failure=ex; }
                finally { System.Threading.Volatile.Write(ref state,2); }
            }
            GameTimeManagerAPI.Instance.OnTick+=Spawn;
            try { yield return new Until("selection army",()=>System.Threading.Volatile.Read(ref state)==2); }
            finally { GameTimeManagerAPI.Instance.OnTick-=Spawn; }
            Runner.Require(failure==null && ids.Count==128, failure?.ToString() ?? "Need 128 archers, got "+ids.Count);
            AcceptLog.Info("FOCUS_TROOPS count="+ids.Count);
            int start=Ticks;
            while(Ticks-start<90) yield return NextFrame.Instance;
            bool previous=joined && (bool)spectatorOnly.GetValue(null);
            try
            {
                if (profile=="reuse") spectatorOnly.SetValue(null,false);
                if (joined)
                {
                    Director.instance.SetEngineFrameRate(profile=="normal"?90:900);
                    yield return new Delay(1000);
                    Runner.Require(SinglePlayerTickScheduling.IsAccelerated(Director.instance)==(profile!="normal"),
                        "Unexpected speed path for "+profile);
                }
                foreach(var wait in SelectionRounds(ids,profile,joined)) yield return wait;
            }
            finally
            {
                if(joined)
                {
                    Director.instance.SetEngineFrameRate(90);
                    spectatorOnly.SetValue(null,previous);
                }
            }
        }

        private static IEnumerable<Wait> SelectionRounds(List<int> ids,string profile,bool joined)
        {
            foreach(int compact in new[]{0,2,2,0})
            {
                int mask=compact+(joined?9:0);
                selection.SetValue(null,compact==2);
                foreach(int count in new[]{0,1,ids.Count,0})
                {
                    var requested=ids.GetRange(0,count);
                    Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(requested),"Selection refused");
                    int tick=Ticks;
                    // Wait for the completed play state. The live native selection
                    // and the UI snapshot have different publication points.
                    LocalSelectionSnapshot actual=null;
                    do
                    {
                        yield return NextFrame.Instance;
                        if (Ticks-tick>=10 && LocalSelectionAPI.TryCapture(WorldActions.Local(),out actual) &&
                            actual.Count==count) break;
                    } while(Ticks-tick<180);
                    AcceptLog.Info($"FOCUS_SELECTED requested={count} actual={actual?.Count} ticks={Ticks-tick} native={GamePlayerManagerAPI.Instance.GetSelectedChimps().Length}");
                    Runner.Require(actual!=null && actual.Count==count,"Selection count mismatch");
                    var expected=new HashSet<int>(requested);
                    for(int i=0;i<actual.Count;i++) Runner.Require(expected.Remove(actual[i].UnitId),"Selection identity");
                    long b=joined?ReadLong(built):0, r=joined?ReadLong(reused):0;
                    foreach(var wait in Sample(mask,"units"+count,joined?3:6,selected:count)) yield return wait;
                    if(joined) AcceptLog.Info($"JOIN_COPY profile={profile} mask={mask} units={count} built={ReadLong(built)-b} reused={ReadLong(reused)-r}");
                }
            }
        }

        private static IEnumerable<Wait> Focus(Step step)
        {
            int mask=step.Int(0);
            string kind=step.Arg(1);
            int start=Ticks;
            while(Ticks-start<90) yield return NextFrame.Instance;
            Runner.Require(zoneFailure==null && zonePhase==0 && GameTriggerManager.Instance.GetAllTriggers().Length==0 &&
                GameMap.tilemapSize==800 && GameMap.instance.RadarMapWidth==796,"Unexpected fixture");
            if(kind=="zones")
            {
                foreach(var wait in Sample(mask,"empty",8)) yield return wait;
                callsWithZone=0;
                zonePhase=3;
                yield return new Until("live zone",()=>zoneFailure!=null || (zonePhase==4 && callsWithZone>3));
                Runner.Require(zoneFailure==null && GameTriggerManager.Instance.GetAllTriggers().Length==1,"Missing zone");
                foreach(var wait in Sample(mask,"active",8,withZone:true)) yield return wait;
                zonePhase=5;
                yield return new Until("zone removal",()=>zonePhase==0);
                Runner.Require(zoneFailure==null && GameTriggerManager.Instance.GetAllTriggers().Length==0,"Zone removal");
                yield return new Delay(350);
                foreach(var wait in Sample(mask,"removed",8)) yield return wait;
            }
            else
            {
                bool full=kind=="tiles";
                var path=new Route();
                path.Position(0,full);
                yield return new Delay(800);
                foreach(var wait in Sample(mask,"still",10)) yield return wait;
                if(full)
                {
                    foreach(var wait in Sample(mask,"first",39.35,path,true)) yield return wait;
                    path.Position(0,true);
                    yield return new Delay(700);
                    foreach(var wait in Sample(mask,"repeat",39.35,path,true)) yield return wait;
                }
                else
                {
                    foreach(var wait in Sample(mask,"slow",16,path)) yield return wait;
                    foreach(var wait in Sample(mask,"fast",4,path)) yield return wait;
                    yield return new Delay(350);
                    foreach(var wait in Sample(mask,"stop",5)) yield return wait;
                }
            }
        }
    }
}
