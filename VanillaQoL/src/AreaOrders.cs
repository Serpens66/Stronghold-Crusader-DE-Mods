using System;
using BugfixesAndQoL.AreaDemolition;
using BugfixesAndQoL.AreaConstruction;
using CrusaderDE;
using UnityEngine;
using M=Enums.eMappers;

namespace VanillaQoL
{
    internal static partial class BuildingOrders
    {
        private static float nextPlan;
        private static bool SameTool() => MainControls.instance.CurrentAction==action &&
            (action==Delete || MainControls.instance.CurrentSubAction==tool);

        private static bool Supported(M m) =>
            m==M.MAPPER_HOVEL || m==M.MAPPER_BAKER || m==M.MAPPER_MILL || m==M.MAPPER_BREWER ||
            m==M.MAPPER_FLETCHER || m==M.MAPPER_POLETURNER || m==M.MAPPER_BLACKSMITH ||
            m==M.MAPPER_ARMOURER || m==M.MAPPER_TANNER || m==M.MAPPER_WOODSMAN ||
            m==M.MAPPER_HUNTER || m==M.MAPPER_OXENBASE || m==M.MAPPER_IRON_MINE ||
            m==M.MAPPER_PITCH_WORKINGS || m==M.MAPPER_WELL || m==M.MAPPER_WATERPOT ||
            m==M.MAPPER_STABLES || m==M.MAPPER_INN || m==M.MAPPER_HEALER ||
            (m>=M.MAPPER_CHURCH1 && m<=M.MAPPER_CHURCH3) ||
            (m>=M.MAPPER_GARDEN1 && m<=M.MAPPER_GARDEN12) ||
            (m>=M.MAPPER_STATUE1 && m<=M.MAPPER_STATUE5) ||
            (m>=M.MAPPER_SHRINE1 && m<=M.MAPPER_SHRINE5) ||
            (m>=M.MAPPER_CESS_PIT1 && m<=M.MAPPER_CESS_PIT4) ||
            m==M.MAPPER_MAYPOLE || m==M.MAPPER_DOG_CAGE || m==M.MAPPER_DANCING_BEAR ||
            m==M.MAPPER_GALLOWS || m==M.MAPPER_STOCKS || m==M.MAPPER_GIBBET ||
            m==M.MAPPER_BURNING_STAKE || m==M.MAPPER_DUNGEON || m==M.MAPPER_DUNKING_STOOL ||
            m==M.MAPPER_RACK_STRETCHING || m==M.MAPPER_CHOPPING_BLOCK ||
            (m>=M.MAPPER_WHEATFARM && m<=M.MAPPER_CATTLEFARM);

        // Only reject known invalid footprints. Vanilla remains authoritative for
        // cost exceptions, mission restrictions, collisions and final placement.
        static bool ClearSite(M mapper,int x,int y,int size)
        {
            if(!Footprint(x,y,size))return false;
            if(WorldView.GroundLocked(mapper,x,y,size,out int n,out int g,out int need) &&
                (n<need || (need>=81 && g<50))) return false;
            int left=x-size/2,top=y-size/2;
            for(int row=top;row<top+size;row++)
                for(int col=left;col<left+size;col++)
                    if(WorldView.BuildingAt(col,row)!=0)return false;
            return true;
        }

        private static bool Footprint(int x,int y,int size)
        {
            x-=size/2; y-=size/2;
            int d=size-1;
            return WorldView.PlayableLocked(x,y) && WorldView.PlayableLocked(x+d,y) &&
                WorldView.PlayableLocked(x,y+d) && WorldView.PlayableLocked(x+d,y+d);
        }

        private static bool Mouse(EditorDirector __instance,int __0,bool ___overNoesisUI)
        {
            try
            {
                if(forwarding) return true;
                if(PartyMenu.Blocks)
                {
                    if(dragging) Cancel();
                    bool owned=captured;
                    captured=false;
                    return !owned && (__0==3 || __0==0);
                }
                if(__0==1)
                {
                    captured=false;
                    if(dragging) Cancel();
                    if(___overNoesisUI || MainControls.instance==null || !MainViewModel.viewModelLoaded ||
                        MainViewModel.Instance==null || MainViewModel.Instance.IsMapEditorMode) return true;
                    int mode=MainControls.instance.CurrentAction,mapper=MainControls.instance.CurrentSubAction;
                    if(mode==Delete ? !rectangle.Value : (!Shift || mode!=Build || !Supported((M)mapper))) return true;
                    if(pending.Count==0 && !___overNoesisUI)
                    {
                        Start(mode,mapper,__instance.GetMapMousePos());
                    }
                    captured=true;
                    return false;
                }
                if(!captured) return true;
                if(__0==3 || __0==0)
                {
                    captured=false;
                    if(dragging && __0==3 && !___overNoesisUI && Application.isFocused && SameTool() && Player()==actor && map==GameMap.instance && (action==Delete || Shift))
                    {
                        var tile=__instance.GetMapMousePos();
                        if(action==Delete)MovePointer();
                        var releaseKind=action==Delete ? gesture.Release(false) : GestureRelease.None;
                        if(action==Delete && releaseKind!=GestureRelease.Area)
                        {
                            if(releaseKind!=GestureRelease.Single || tile!=start){Cancel();return false;}
                            Cancel();
                            forwarding=true;
                            try { __instance.updateLeftMouseStateForEngine(1); }
                            finally { forwarding=false; }
                            return true;
                        }
                        if(action==Delete)
                        {
                            if(!gesture.IsViewCurrent(EngineInterface.FlattenedLandscape) || sameType!=Shift)
                            {Cancel();return false;}
                            end=tile;
                            if(snapshot==null)
                            {
                                if(!WorldView.BeginInput()){Cancel();return false;}
                                try{PlanLocked();}finally{WorldView.End();}
                            }
                            if(snapshot==null){Cancel();return false;}
                            finalArea=gesture.Area;
                            releaseDeadline=Time.unscaledTime+2;
                            CommitArea();
                        }
                        else Finish(tile);
                    }
                    else if(dragging) Cancel();
                }
                return false;
            }
            catch(Exception e) { Cancel(); Plugin.Log.LogError(e); return false; }
        }

        private static void Start(int mode,int mapper,Vector2Int tile)
        {
            int p=Player();
            if(p==0 || pending.Count!=0 || (mode!=Delete && (mode!=Build || !Supported((M)mapper))) ||
                !WorldView.BeginInput()) return;
            try
            {
                if(!WorldView.ActorLocked(p) || !WorldView.PlayableLocked(tile.x,tile.y)) return;
                int size=mode==Build ? WorldView.ScaleLocked(mapper) : 1;
                if(size<=0 || size>32) return;
                actor=p;
                action=mode;
                tool=mapper;
                scale=size;
                map=GameMap.instance;
                start=end=tile;
                sameType=mode==Delete && Shift;
                firstType=0;
                if(mode==Delete)
                {
                    var mouse=Input.mousePosition;
                    gesture.Begin(mouse.x,mouse.y,new SelectionSpec(0,sameType,null),EngineInterface.FlattenedLandscape);
                    if(WorldView.Terrain(tile.x,tile.y,p,~0,out var terrain)) firstType=terrain.Type;
                    else if(WorldView.SiteLocked(WorldView.BuildingAt(tile.x,tile.y),p,false,out var first))
                        firstType=first.Type;
                }
                dragging=true;
                if(mode==Build)PlanLocked();
            }
            finally { WorldView.End(); }
        }

        private static bool MatchesType(int type,int kind,int first)=>
            type==first || ((kind==1 || kind==2) && WorldView.Category((Enums.eStructs)first)==kind);
        private static void PlanLocked()
        {
            pending.Clear();
            if(action==Delete)ClearPreview();
            if(!WorldView.PlayableLocked(end.x,end.y)) return;
            if(action==Delete)
            {
                if(sameType && firstType==0) return;
                const int left=0,top=0,right=799,bottom=799;
                if(!sameType || firstType>0)
                    for(int id=1;id<WorldView.BuildingLimit;id++)
                    {
                        if(!WorldView.SiteLocked(id,actor,false,out var site) ||
                            site.Type==(int)Enums.eStructs.STRUCT_DRAWBRIDGE) continue;
                        if(sameType ? !MatchesType(site.Type,site.Kind,firstType) : !filters[site.Kind].Value) continue;
                        if(WorldView.Complete(ref site,actor,left,top,right,bottom)) pending.Add(site);
                    }
                int mask=0;
                for(int i=WorldView.Forts;i<filters.Length;i++)
                    if(sameType ? i==(firstType<=-100 ? WorldView.Decor : -firstType) : filters[i].Value) mask|=1<<i;
                WorldView.TerrainPlan(left,top,right,bottom,actor,mask,sameType?firstType:0,pending,int.MaxValue);
                PreparePreviewLocked();
            }
            else
            {
                var from=new Tile(start.x,start.y);
                var to=new Tile(end.x,end.y);
                if(NativePlacement.IsFarm((M)tool))StorageGrid.Fill(grid,from,to,scale,scale,800);
                else AreaGrid.Fill(grid,from,to,scale,scale,800);
                ghosts.Clear();
                dirty=true;
                int frame=dragging?NativePlacement.Frame((M)tool,actor):0;
                int visited=0;
                foreach(var tile in grid)
                    {
                        if(visited++>=Limit)break;
                        int x=tile.X,y=tile.Y;
                        bool allowed=ClearSite((M)tool,x,y,scale);
                        if(dragging)ghosts.Add(new Site(tile,allowed,frame));
                        if(allowed)pending.Add(new WorldView.Site{X=x,Y=y,Size=scale});
                    }
            }
        }

        private static void Finish(Vector2Int tile)
        {
            if(!dragging || Player()!=actor || map!=GameMap.instance || !SameTool() ||
               (action==Delete && (tile!=end || !ViewCurrent() || presented==null || !ReferenceEquals(preview,presented))) || !WorldView.BeginInput()) { Cancel(); return; }
            try
            {
                finalArea=null;
                ClearPreview();
                ghostView.Hide();
                dragging=false;
                if(action==Build && tile!=end) { end=tile; PlanLocked(); }
                if(pending.Count==0) Cancel();
            }
            finally { WorldView.End(); }
        }

        private static void Update(EditorDirector __instance,bool ___overNoesisUI)
        {
            bool blocked=PartyMenu.Blocks;
            if(demolition.IsMenuOpen && (Input.GetKeyDown(KeyCode.Escape) || !Application.isFocused)) demolition.CloseMenu();
            demolition.AfterInputFrame();
            if(blocked) { ground=false; if(dragging || Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)) Cancel(); return; }
            Ground(__instance,___overNoesisUI);
            if(!dragging && pending.Count==0) return;
            try
            {
                if(Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape) || !Application.isFocused ||
                    Player()!=actor || map!=GameMap.instance || (action!=Repair && !SameTool()))
                { Cancel(); return; }
                if(!dragging) { Pump(); return; }
                if((action==Build && !Shift) || ___overNoesisUI) { Cancel(); return; }
                var tile=__instance.GetMapMousePos();
                if(action==Delete)
                {
                    if(!gesture.IsViewCurrent(EngineInterface.FlattenedLandscape)){Cancel();return;}
                    if(finalArea.HasValue){CommitArea();return;}
                    MovePointer();
                    if(gesture.Stage!=GestureStage.Dragging)return;
                    end=tile;
                }
                if((action==Delete ? sameType!=Shift || (snapshot==null && (!Shift || firstType!=0)) : tile!=end || Time.unscaledTime>=nextPlan) && WorldView.Begin())
                {
                    try { nextPlan=Time.unscaledTime+.2f; sameType=action==Delete && Shift; end=tile; PlanLocked(); }
                    finally { WorldView.End(); }
                }
                if(action==Build) BuildSprites(__instance);
                else RefreshPreview();
            }
            catch(Exception e) { Cancel(); Plugin.Log.LogError(e); }
        }

    }
}
