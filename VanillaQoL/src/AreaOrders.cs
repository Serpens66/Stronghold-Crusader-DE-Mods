using System;
using CrusaderDE;
using UnityEngine;
using M=Enums.eMappers;

namespace VanillaQoL
{
    internal static partial class BuildingOrders
    {
        private static bool moved;
        private static float nextPlan;
        private static readonly byte[] quality=new byte[Limit];
        private static bool SameTool() => MainControls.instance.CurrentAction==action &&
            (action==Delete || MainControls.instance.CurrentSubAction==tool);

        private static bool Supported(M m) =>
            m==M.MAPPER_HOVEL || m==M.MAPPER_BAKER || m==M.MAPPER_MILL || m==M.MAPPER_BREWER ||
            m==M.MAPPER_FLETCHER || m==M.MAPPER_POLETURNER || m==M.MAPPER_BLACKSMITH ||
            m==M.MAPPER_ARMOURER || m==M.MAPPER_TANNER || m==M.MAPPER_WOODSMAN ||
            m==M.MAPPER_HUNTER || m==M.MAPPER_OXENBASE || m==M.MAPPER_IRON_MINE ||
            m==M.MAPPER_PITCH_WORKINGS || m==M.MAPPER_WELL || m==M.MAPPER_WATERPOT ||
            m==M.MAPPER_STABLES || m==M.MAPPER_INN || m==M.MAPPER_HEALER ||
            (m>=M.MAPPER_WHEATFARM && m<=M.MAPPER_CATTLEFARM);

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
                        if(action==Delete && !moved && tile==start)
                        {
                            Cancel();
                            forwarding=true;
                            try { __instance.updateLeftMouseStateForEngine(1); }
                            finally { forwarding=false; }
                            return true;
                        }
                        if(action==Delete && sameType!=Shift) Cancel();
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
                moved=false;
                sameType=mode==Delete && Shift;
                firstType=0;
                if(mode==Delete)
                {
                    if(WorldView.Terrain(tile.x,tile.y,p,~0,out var terrain)) firstType=terrain.Type;
                    else if(WorldView.SiteLocked(WorldView.BuildingAt(tile.x,tile.y),p,false,out var first))
                        firstType=first.Type;
                }
                dragging=true;
                PlanLocked();
            }
            finally { WorldView.End(); }
        }

        private static void PlanLocked()
        {
            pending.Clear();
            if(!WorldView.PlayableLocked(end.x,end.y)) return;
            if(action==Delete)
            {
                if(start==end || (sameType && firstType==0)) return;
                int left=Math.Min(start.x,end.x),top=Math.Min(start.y,end.y);
                int right=Math.Max(start.x,end.x),bottom=Math.Max(start.y,end.y);
                if(!sameType || firstType>0)
                    for(int id=1;id<WorldView.BuildingLimit && pending.Count<Limit;id++)
                    {
                        if(!WorldView.SiteLocked(id,actor,false,out var site) ||
                            site.Type==(int)Enums.eStructs.STRUCT_DRAWBRIDGE) continue;
                        if(sameType ? site.Type!=firstType : !filters[site.Kind].Value) continue;
                        if(WorldView.Complete(ref site,actor,left,top,right,bottom)) pending.Add(site);
                    }
                int mask=0;
                for(int i=WorldView.Forts;i<filters.Length;i++)
                    if(sameType ? i==(firstType<=-100 ? WorldView.Decor : -firstType) : filters[i].Value) mask|=1<<i;
                WorldView.TerrainPlan(left,top,right,bottom,actor,mask,sameType?firstType:0,pending,Limit);
            }
            else
            {
                int dx=end.x-start.x,dy=end.y-start.y;
                for(int j=0;j<=Math.Abs(dy)/scale && pending.Count<Limit;j++)
                    for(int i=0;i<=Math.Abs(dx)/scale && pending.Count<Limit;i++)
                    {
                        int x=start.x+i*scale*Math.Sign(dx),y=start.y+j*scale*Math.Sign(dy);
                        if(!Footprint(x,y,scale)) continue;
                        byte grade=0;
                        if(dragging && WorldView.GroundLocked((M)tool,x,y,scale,out int n,out int g,out int need))
                            grade=(byte)(n>=need && (need<81 || g>=50) ? 1 : 2);
                        if(dragging)
                            for(int a=x-scale/2;a<x-scale/2+scale && grade!=2;a++)
                                for(int b=y-scale/2;b<y-scale/2+scale;b++)
                                    if(WorldView.BuildingAt(a,b)>0) { grade=2; break; }
                        quality[pending.Count]=grade;
                        pending.Add(new WorldView.Site{X=x,Y=y,Size=scale});
                    }
            }
        }

        private static void Finish(Vector2Int tile)
        {
            if(!dragging || Player()!=actor || map!=GameMap.instance || !SameTool() ||
               (action==Delete && tile!=end) || !WorldView.BeginInput()) { Cancel(); return; }
            try
            {
                dragging=false;
                if(action==Build) { end=tile; PlanLocked(); }
                if(pending.Count==0) Cancel();
            }
            finally { WorldView.End(); }
        }

        private static void Update(EditorDirector __instance,bool ___overNoesisUI)
        {
            if(PartyMenu.Blocks) { ground=null; if(dragging || Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)) Cancel(); return; }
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
                moved|=tile!=start;
                if((tile!=end || (action==Delete ? sameType!=Shift : Time.unscaledTime>=nextPlan)) && WorldView.Begin())
                {
                    try { nextPlan=Time.unscaledTime+.2f; sameType=action==Delete && Shift; end=tile; PlanLocked(); }
                    finally { WorldView.End(); }
                }
            }
            catch(Exception e) { Cancel(); Plugin.Log.LogError(e); }
        }

        private static void Outline(Camera camera)
        {
            int dx=end.x-start.x,dy=end.y-start.y;
            int steps=Math.Max(1,Math.Min(100,Math.Max(Math.Abs(dx),Math.Abs(dy))));
            for(int i=0;i<=steps;i++)
            {
                Dot(camera,map,start.x+i*dx/steps,start.y,Color.yellow);
                Dot(camera,map,start.x+i*dx/steps,end.y,Color.yellow);
                Dot(camera,map,start.x,start.y+i*dy/steps,Color.yellow);
                Dot(camera,map,end.x,start.y+i*dy/steps,Color.yellow);
            }
        }

        internal static void Preview()
        {
            if(Event.current.type!=EventType.Repaint) return;
            if(ground!=null) DrawGround();
            if(ground!=null) GUI.Box(new Rect((Screen.width-300)/2,128,300,26),ground);
            if(map==null || (!dragging && pending.Count==0) || PartyMenu.Blocks) return;
            bool de=FatControler.locale=="dede";
            string title=action==Delete ? (de?"Abriss":"Remove") : action==Build ? (de?"Bauplätze":"Sites") : (de?"Reparatur":"Repair");
            GUI.Box(new Rect((Screen.width-240)/2,100,240,26),title+"   "+(pending.Count-head)+"    ·    Esc");
            if(!dragging || Camera.main==null) return;
            var camera=Camera.main;
            if(action==Delete) Outline(camera);
            for(int i=0;i<pending.Count;i++)
            {
                var site=pending[i];
                int d=action==Delete ? site.Size/2 : 0;
                map.mapGameTileToTilemapCoord(site.X+d,site.Y+d,out int u,out int v);
                if(map.getMapTile(u,v)==null) continue;
                var position=MainControls.instance.getCellCentre(u,v);
                position.y+=map.getLandHeight(u,v);
                var p=camera.WorldToScreenPoint(position);
                if(p.z<=0) continue;
                var old=GUI.color;
                GUI.color=action==Delete || quality[i]==2 ? Color.red : quality[i]==1 ? Color.green : Color.yellow;
                GUI.Box(new Rect(p.x-12,Screen.height-p.y-12,24,24),action==Delete?"X":quality[i]==2?"×":quality[i]==1?"+":"?");
                GUI.color=old;
            }
        }
    }
}
