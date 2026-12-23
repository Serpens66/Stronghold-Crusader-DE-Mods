using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CrusaderDE;
using HarmonyLib;
using UnityEngine;
using S=Enums.eStructs;

namespace VanillaQoL
{
    internal static partial class WorldView
    {
        internal struct Site
        {
            internal int Id,Global,Type,X,Y,Size,Wood,Stone,Hp,Max,Kind,Slot;
            internal List<int> Parts;
        }

        internal static bool Ordinary(S type) =>
            type==S.STRUCT_HOVEL || type==S.STRUCT_WOODCUTTERS_HUT || type==S.STRUCT_OXEN_BASE ||
            type==S.STRUCT_IRON_MINE || type==S.STRUCT_PITCH_DIGGER || type==S.STRUCT_HUNTERS_HUT ||
            (type>=S.STRUCT_FLETCHERS_WORKSHOP && type<=S.STRUCT_BREWERS_WORKSHOP) ||
            type==S.STRUCT_INN || type==S.STRUCT_HEALER || type==S.STRUCT_WELL || type==S.STRUCT_WATERPOT ||
            (type>=S.STRUCT_WHEATFARM && type<=S.STRUCT_STABLES);

        internal static bool RepairTypeLocked(S type)
        {
            if(!(Ordinary(type) || type==S.STRUCT_TRADEPOST || type==S.STRUCT_BARRACKS_STONE ||
                type==S.STRUCT_BARRACKS_WOOD || type==S.STRUCT_QUARRY || type==S.STRUCT_GRANARY ||
                type==S.STRUCT_ARMOURY || (type>=S.STRUCT_GATE_MAIN && type<=S.STRUCT_GATE_POSTERN) ||
                (type>=S.STRUCT_TOWER1 && type<=S.STRUCT_TOWER5))) return false;
            int row=0x67E5B8C+20*(int)type;
            return I(0x2E6710+4*(int)type)!=0 && Fair(I(row),I(row+4),I(row+8),I(row+12),I(row+16));
        }

        internal static bool Fair(int wood,int stone,int iron,int pitch,int gold) =>
            (uint)wood<=32767 && (uint)stone<=32767 && (wood>0 || stone>0) && iron==0 && pitch==0 && gold==0;

        internal static bool SiteLocked(int id,int actor,bool repair,out Site site)
        {
            site=default;
            if(id<=0 || id>=BuildingLimit || actor<1 || actor>8) return false;
            int b=Buildings+id*0x32C;
            if(U(b+0xD0)!=Alive || U(b+0xD6)!=actor) return false;
            S type=(S)U(b+0xD2);
            int hp=(short)U(b+0x10C), max=(short)U(b+0x10E);
            if(repair ? (hp<=0 || hp>max || !RepairTypeLocked(type)) : Category(type)<0) return false;
            site=new Site{Kind=Category(type),Id=id,Global=I(b+0xD8),Type=(int)type,X=U(b+0xEE),Y=U(b+0xF0),Size=I(b+0xF8),Hp=hp,Max=max};
            if(site.Global==0 || site.Size<1 || site.Size>32 || !PlayableLocked(site.X,site.Y)) return false;
            if(!repair || hp==max) return true;
            int cost=0x67E5B8C+20*site.Type;
            int wood=I(cost),stone=I(cost+4);
            site.Wood=wood==0 ? 0 : Math.Max(1,(max-hp)*wood/max);
            site.Stone=stone==0 ? 0 : Math.Max(1,(max-hp)*stone/max);
            return site.Wood+site.Stone>0;
        }

        internal static bool PlayableLocked(int x,int y) => (uint)x<800 && (uint)y<800 &&
            Marshal.ReadByte(image,0x3A11EA4+y*800+x)!=0;
        internal static bool RoomLocked()
        {
            // Reserve room for ordinary input. The vanilla allocator reuses a live slot on overflow.
            if(I(0x8574B90)!=0)
            {
                int cursor=I(0xA98690);
                if(cursor<4 || cursor>1000000-4096) return false;
            }
            int free=0;
            for(int i=0;i<500;i++)
            {
                int state=(sbyte)Marshal.ReadByte(image,0x8574320+0xB0C01+i*0x500);
                if((state==0 || state>=10) && ++free>=16) return true;
            }
            return false;
        }

        internal static bool ActorLocked(int actor) => actor>=1 && actor<=8 && I(0x88E3D70)==actor &&
            I(0x366A0F8)==0 && I(0x3665F28)!=1 && I(0x3665F28)!=6;
        internal static int ScaleLocked(int tool) => I(0x60AD45C)==tool ? I(0x60AD460) : 0;

        // GameAction 3EA stores its argument in the current HUD building field.
        // Chore 68 has already copied its own target and global ID on return.
        internal readonly struct RepairSelection : IDisposable
        {
            private const int SelectedBuilding=0x67E8394;
            private readonly int selected;
            private RepairSelection(int id) { selected=id; }
            internal static RepairSelection Capture() => new RepairSelection(I(SelectedBuilding));
            public void Dispose()
            {
                if(I(SelectedBuilding)!=selected) Marshal.WriteInt32(image,SelectedBuilding,selected);
            }
        }

        // Mirror the read-only test in 0xEE640 with its zero final argument.
        internal static bool BlockedLocked(int actor,int x,int y)
        {
            if(!PlayableLocked(x,y) || actor<1 || actor>8) return false;
            int index=I(0x402FF2C+y*12)+x;
            if((uint)index>=320800) return false;
            int id=U(0x4B6AA50+2*index);
            if(id>0 && id<BuildingLimit)
            {
                int b=Buildings+id*0x32C;
                x=U(b+0xEE); y=U(b+0xF0);
            }
            if(!PlayableLocked(x,y)) return false;
            int count=I(0x379CE58+actor*0x583C);
            if((uint)count>10000) return false;
            bool reduced=I(0x8574B90)!=0;
            int range=reduced ? 15 : 30;
            for(int i=0;i<count;i++)
            {
                int slot=U(0x38C19E8+actor*20000+2*i);
                if(slot<1 || slot>=10000) continue;
                int u=Units+slot*0x490;
                if(U(u+0x29C)!=0 || I(u+0x94)!=I(0x38ED908+actor*40000+4*i)) continue;
                int dx=x-(short)U(u+0xC0),dy=y-(short)U(u+0xC2);
                if(dx*dx+dy*dy>=range*range || U(u+0x354)!=0 || U(u+0x90)==1 ||
                    Marshal.ReadByte(image,u+0x328)!=0 || U(u+0x92)==0) continue;
                int type=U(u+0x8A);
                if(type!=(int)Enums.eChimps.CHIMP_TYPE_ARAB_ASSASIN && type!=(int)Enums.eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER) return true;
                if((uint)(U(u+0x2BC)-106)<2) return true;
                int delay=I(u+0x434),timer=(short)U(u+0x440);
                if(type==(int)Enums.eChimps.CHIMP_TYPE_ARAB_ASSASIN ? delay<161 || (!reduced && timer>2400) : delay<81 || timer<121) return true;
            }
            return false;
        }

    }

    internal static partial class BuildingOrders
    {
        private const int Build=5,Delete=6,Repair=0,Limit=64;
        private static readonly List<WorldView.Site> pending=new List<WorldView.Site>(Limit);
        private static int actor,action,tool,scale,head,lastTick=-1;
        private static GameMap map;
        private static bool captured,dragging;
        private static Vector2Int start,end;
        private static bool Shift => Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift);
        internal static void Install(BepInEx.Configuration.ConfigFile config)
        {
            Configure(config);
            Plugin.Patches.Patch(AccessTools.Method(typeof(HUD_Main),"UpdateRollover"),
                postfix:new HarmonyMethod(typeof(BuildingOrders),nameof(UpdateTooltip)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"setCursor",new[]{typeof(int),typeof(bool)}),
                prefix:new HarmonyMethod(typeof(BuildingOrders),nameof(Cursor)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(MainViewModel),"ButtonRepairFunction"),
                prefix:new HarmonyMethod(typeof(BuildingOrders),nameof(Hammer)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(MainViewModel),"setUpInbuilding"),
                postfix:new HarmonyMethod(typeof(BuildingOrders),nameof(Show)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(EditorDirector),"updateLeftMouseStateForEngine"),
                prefix:new HarmonyMethod(typeof(BuildingOrders),nameof(Mouse)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(EditorDirector),"Update"),
                postfix:new HarmonyMethod(typeof(BuildingOrders),nameof(Update)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"stopSimThread"),
                prefix:new HarmonyMethod(typeof(BuildingOrders),nameof(Reset)));
        }

        private static void Reset()
        {
            Cancel();
            ground=false;
            demolition?.Reset();
            captured=false;
            lastTick=-1;
        }
        private static void Cancel()
        {
            gesture.Reset();
            finalArea=null;
            ghostView.Hide();
            ClearPreview();
            dragging=false;
            pending.Clear();
            head=0;
            map=null;
        }

        private static int Player()
        {
            var data=GameData.Instance;
            var vm=MainViewModel.Instance;
            if(Director.instance==null || !Director.instance.SimRunning || !ObserverPanel.Ready(vm) ||
                !vm.Show_InGameUI || EditorDirector.instance==null || MainControls.instance==null ||
                GameMap.instance==null || data?.lastGameState==null || data.lastGameState.spectatorMode!=0 ||
                GameData.scenario==null || GameData.scenario.InGameoverSituation ||
                FatControler.instance==null || FatControler.instance.NoesisHasKeyboard) return 0;
            int id=EditorDirector.instance.ActivePlayerID;
            return id>=1 && id<=8 && id==data.playerID ? id : 0;
        }

        private static void Cursor(ref int __0)
        {
            if(__0!=2 || MainControls.instance==null || MainControls.instance.CurrentAction!=Delete) return;
            int player=Player();
            if(player==0 || !WorldView.Begin()) return;
            try
            {
                var point=EditorDirector.instance.GetMapMousePos();
                if(WorldView.BlockedLocked(player,point.x,point.y)) __0=3;
            }
            finally { WorldView.End(); }
        }

        private static void Show(MainViewModel __instance)
        {
            if(MainViewModel.viewModelLoaded && !__instance.IsMapEditorMode) RefreshHammer(__instance);
        }

        private static bool Fort(S type) => (type>=S.STRUCT_GATE_MAIN && type<=S.STRUCT_GATE_POSTERN) ||
            (type>=S.STRUCT_TOWER1 && type<=S.STRUCT_TOWER5);

        internal static void RefreshHammer(MainViewModel vm)
        {
            var data=GameData.Instance;
            var state=data?.lastGameState;
            if(state==null || data.app_mode!=16 || state.in_structure<=0 || Fort((S)state.in_structure_type) ||
                vm.HUDBuildingPanel?.RefShowRepairPanel==null || state.app_sub_mode!=data.app_sub_mode) return;
            int panel=data.app_sub_mode;
            if((panel>=53 && panel<=57) || (panel>=66 && panel<=79) ||
               (state.in_structure_type==(int)S.STRUCT_TRADEPOST && panel!=25)) return;
            int player=Player();
            if(player==0 || !WorldView.Begin()) return;
            bool valid,enabled;
            WorldView.Site site;
            try
            {
                valid=WorldView.SiteLocked(state.in_structure,player,true,out site) && site.Type==state.in_structure_type;
                enabled=valid && site.Hp<site.Max && (Shift || !WorldView.BlockedLocked(player,site.X,site.Y));
            }
            finally { WorldView.End(); }
            var holder=vm.HUDBuildingPanel.RefShowRepairPanel;
            var expected=valid ? Noesis.Visibility.Visible : Noesis.Visibility.Hidden;
            if(holder.Visibility!=expected) holder.Visibility=expected;
            if(!valid) return;
            vm.HUDBuildingPanel.RefButtonRepair.IsEnabled=enabled;
            vm.BuildingHPText=site.Hp+"/"+site.Max;
            vm.BuildingRepairHPWidth=60*site.Hp/site.Max;
            if(vm.HUDBuildingPanel.RefButtonRepair.IsMouseOver) Tip(vm,site);
        }

        private static void Tip(MainViewModel vm,WorldView.Site site)
        {
            string wood=FatControler.locale=="dede" ? " Holz, " : " wood, ";
            string stone=FatControler.locale=="dede" ? " Stein" : " stone";
            vm.HUDmain.SetRolloverOtherString(site.Wood+wood+site.Stone+stone,-1,-1,
                FatControler.locale=="dede" ? "Shift für Sammelreparatur" : "Shift to repair all");
        }

        private static bool Hammer()
        {
            var state=GameData.Instance?.lastGameState;
            if(state==null) return false;
            var type=(S)state.in_structure_type;
            if(Fort(type) && (!Shift || Player()==0)) return true;
            RepairRequest(state.in_structure,state.in_structure_type,Shift);
            return false;
        }

        private static void RepairRequest(int id,int type,bool all)
        {
            int player=Player();
            if(player==0 || pending.Count!=0 || dragging || !WorldView.BeginInput()) return;
            try
            {
                if(!WorldView.ActorLocked(player) || !WorldView.SiteLocked(id,player,true,out var target) || target.Type!=type || target.Hp==target.Max) return;
                actor=player;
                map=GameMap.instance;
                action=Repair;
                pending.Add(target);
                if(all)
                    for(int i=1;i<WorldView.BuildingLimit && pending.Count<Limit;i++)
                        if(i!=id && WorldView.SiteLocked(i,actor,true,out var item) && item.Hp<item.Max) pending.Add(item);
            }
            finally { WorldView.End(); }
            Pump();
        }

        private static void Pump()
        {
            if(head>=pending.Count) return;
            if(Player()!=actor || map!=GameMap.instance || (action!=Repair && !SameTool())) { Cancel(); return; }
            int tick=GameData.Instance.lastGameState.game_time;
            if(Director.instance.Paused || (lastTick>=0 && tick-lastTick<4) || !WorldView.Begin()) return;
            try
            {
                if(!WorldView.ActorLocked(actor) || !WorldView.RoomLocked()) { Cancel(); return; }
                var item=pending[head++];
                lastTick=tick;
                if(action==Build)
                {
                    if(WorldView.ScaleLocked(tool)!=scale || !Footprint(item.X,item.Y,scale)) { Cancel(); return; }
                    EngineInterface.PlaceMapperItem(tool,item.X,item.Y,0,actor,true,false,1);
                }
                else if((action==Repair ? WorldView.SiteLocked(item.Id,actor,true,out var live) :
                    WorldView.Current(item,actor,0,0,799,799,out live)) &&
                    live.Global==item.Global && live.Type==item.Type && live.X==item.X && live.Y==item.Y && live.Size==item.Size)
                {
                    if(action==Repair && !WorldView.BlockedLocked(actor,live.X,live.Y) && live.Hp<live.Max && live.Wood<=item.Wood && live.Stone<=item.Stone)
                        using(WorldView.RepairSelection.Capture())
                            EngineInterface.GameAction(Enums.GameActionCommand.RepairBuilding,live.Id,0);
                    else if(action==Delete && !WorldView.BlockedLocked(actor,live.X,live.Y) && WorldView.DeleteLocked(live,out int x,out int y))
                        using(new WorldView.CursorScope(live)) EngineInterface.DeleteBuilding(x,y,actor,true,1);
                }
                if(head>=pending.Count) Cancel();
            }
            catch(Exception e) { Cancel(); Plugin.Log.LogError(e); }
            finally { WorldView.End(); }
        }
    }
}
