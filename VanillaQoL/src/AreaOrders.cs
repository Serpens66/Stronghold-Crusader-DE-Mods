using System;
using CrusaderDE;
using UnityEngine;
using M=Enums.eMappers;

namespace VanillaQoL
{
    internal static partial class BuildingOrders
    {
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
                if(__0==1)
                {
                    captured=false;
                    if(dragging) Cancel();
                    if(!Shift || MainControls.instance==null || !MainViewModel.viewModelLoaded ||
                        MainViewModel.Instance==null || MainViewModel.Instance.IsMapEditorMode) return true;
                    int mode=MainControls.instance.CurrentAction,mapper=MainControls.instance.CurrentSubAction;
                    if(mode!=Delete && (mode!=Build || !Supported((M)mapper))) return true;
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
                    if(dragging && __0==3 && !___overNoesisUI && Shift)
                        Finish(__instance.GetMapMousePos());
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
                if(start==end) return;
                for(int id=1;id<WorldView.BuildingLimit && pending.Count<Limit;id++)
                {
                    if(!WorldView.SiteLocked(id,actor,false,out var site)) continue;
                    if(site.X>=Math.Min(start.x,end.x) && site.Y>=Math.Min(start.y,end.y) &&
                        site.X+site.Size-1<=Math.Max(start.x,end.x) && site.Y+site.Size-1<=Math.Max(start.y,end.y))
                        pending.Add(site);
                }
            }
            else
            {
                int dx=end.x-start.x,dy=end.y-start.y;
                for(int j=0;j<=Math.Abs(dy)/scale && pending.Count<Limit;j++)
                    for(int i=0;i<=Math.Abs(dx)/scale && pending.Count<Limit;i++)
                    {
                        int x=start.x+i*scale*Math.Sign(dx),y=start.y+j*scale*Math.Sign(dy);
                        if(Footprint(x,y,scale)) pending.Add(new WorldView.Site{X=x,Y=y,Size=scale});
                    }
            }
        }

        private static void Finish(Vector2Int tile)
        {
            if(!dragging || Player()!=actor || map!=GameMap.instance || !SameTool() ||
               (action==Delete && tile!=end) || !WorldView.BeginInput()) { Cancel(); return; }
            try
            {
                if(action==Build) { end=tile; PlanLocked(); }
                dragging=false;
                if(pending.Count==0) Cancel();
            }
            finally { WorldView.End(); }
        }

        private static void Update(EditorDirector __instance,bool ___overNoesisUI)
        {
            Ground(__instance,___overNoesisUI);
            if(!dragging && pending.Count==0) return;
            try
            {
                if(Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape) || !Application.isFocused ||
                    Player()!=actor || map!=GameMap.instance || (action!=Repair && !SameTool()))
                { Cancel(); return; }
                if(!dragging) { Pump(); return; }
                if(!Shift || ___overNoesisUI) { Cancel(); return; }
                var tile=__instance.GetMapMousePos();
                if(tile!=end && WorldView.Begin())
                {
                    try { end=tile; PlanLocked(); }
                    finally { WorldView.End(); }
                }
            }
            catch(Exception e) { Cancel(); Plugin.Log.LogError(e); }
        }

        internal static void Preview()
        {
            if(ground!=null) GUI.Box(new Rect((Screen.width-300)/2,128,300,26),ground);
            if(map==null || Event.current.type!=EventType.Repaint || pending.Count==0) return;
            bool de=FatControler.locale=="dede";
            string title=action==Delete ? (de?"Abriss":"Remove") : action==Build ? (de?"Bauplätze":"Sites") : (de?"Reparatur":"Repair");
            GUI.Box(new Rect((Screen.width-240)/2,100,240,26),title+"   "+(pending.Count-head)+"    ·    Esc");
            if(!dragging || Camera.main==null) return;
            var camera=Camera.main;
            foreach(var site in pending)
            {
                int d=action==Delete ? site.Size/2 : 0;
                map.mapGameTileToTilemapCoord(site.X+d,site.Y+d,out int u,out int v);
                if(map.getMapTile(u,v)==null) continue;
                var position=MainControls.instance.getCellCentre(u,v);
                position.y+=map.getLandHeight(u,v);
                var p=camera.WorldToScreenPoint(position);
                if(p.z>0) GUI.Box(new Rect(p.x-12,Screen.height-p.y-12,24,24),action==Delete?"X":"+");
            }
        }
    }
}
