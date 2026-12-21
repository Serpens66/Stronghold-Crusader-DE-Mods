using System;
using System.Collections.Generic;
using CrusaderDE;
using UnityEngine;
using HarmonyLib;

public sealed partial class Probe
{
    static bool orders;
    static int step,until,wood,house;
    static Vector2Int origin;
    static List<int> targets=new List<int>();
    static object Call(string method,params object[] args) => AccessTools.Method(AccessTools.TypeByName("VanillaQoL.BuildingOrders"),method).Invoke(null,args);
    static object World(string method,params object[] args) => AccessTools.Method(AccessTools.TypeByName("VanillaQoL.WorldView"),method).Invoke(null,args);

    // In-memory damage fixture, only in the isolated SP process on the hash-checked gerber save.
    static unsafe bool Orders(int tick)
    {
        if(tick<until || !(bool)World("Begin")) return false;
        try
        {
            Check(!Director.instance.MultiplayerGame && battle=="test_gerber.sav" && mod,"SP fixture only");
            byte* image=(byte*)(IntPtr)Field("WorldView","image");
            int Read(int p)=>*(int*)(image+p);
            int B(int id)=>0x64CCC0C+id*0x32C;
            short H(int id,int off)=>*(short*)(image+B(id)+off);
            int Stock()=>Read(0x379B2A8+0x583C);
            int Count()=>((System.Collections.IList)Field("BuildingOrders","pending")).Count;
            var editor=EditorDirector.instance;
            var c=MainControls.instance;
            Note("step="+step+" tick="+tick+" player="+Call("Player")+" actor="+Read(0x88E3D70)+" kind="+Read(0x3665F28)+" wood="+Stock()+" focus="+Application.isFocused+" mode="+c.CurrentAction+" native="+Read(0x60AD45C)+" scale="+Read(0x60AD460)+" pending="+Count());
            Check((int)Call("Player")==1,"local role");
            if(step==0)
            {
                Check((bool)World("Fair",6,0,0,0,0) && !(bool)World("Fair",0,0,0,0,0) &&
                    !(bool)World("Fair",6,0,1,0,0) && !(bool)World("Fair",6,0,0,1,0) &&
                    !(bool)World("Fair",6,0,0,0,1) && !(bool)Call("Supported",Enums.eMappers.MAPPER_QUARRY),"pricing/mapper");
                var cards=AccessTools.TypeByName("VanillaQoL.TroopCards");
                void Card(string name,params object[] args)=>AccessTools.Method(cards,name).Invoke(null,args);
                Card("Clear");
                Card("Add",(int)Enums.eChimps.CHIMP_TYPE_LORD,1,100,100);
                Card("Add",(int)Enums.eChimps.CHIMP_TYPE_SPEARMAN,2,6,12);
                Card("Add",24,2,4,12);
                Card("Display");
                Check((int)Field("TroopCards","shown")==2,"grouping");
                var list=(System.Collections.IList)Field("TroopCards","cards");
                foreach(var o in list)
                {
                    var icon=(Noesis.Image)AccessTools.Field(o.GetType(),"Icon").GetValue(o);
                    var label=(Noesis.TextBlock)AccessTools.Field(o.GetType(),"Label").GetValue(o);
                    Check(icon.Source!=null,"missing portrait");
                    Note("card="+label.Text+" icon="+(icon.Source!=null));
                }
                Card("Hide");
                int keep=Read(0x37A060C+0x94);
                Note("keep="+H(keep,0xee)+","+H(keep,0xf0));
                for(int id=1;id<4000;id++)
                {
                    if(H(id,0xD0)!=2 || H(id,0xD6)!=1) continue;
                    int type=H(id,0xd2);
                    if(targets.Count<2 && (bool)World("RepairTypeLocked",(Enums.eStructs)type) &&
                       (bool)World("Ordinary",(Enums.eStructs)type) && Read(0x67E5B8C+20*type)>0)
                    {
                        Note("target="+id+" type="+type+" x="+H(id,0xee)+" y="+H(id,0xf0)+" cost="+Read(0x67E5B8C+20*type));
                        targets.Add(id);
                    }
                }
                Check(targets.Count==2,"two targets");
                Check((bool)World("RoomLocked"),"free vanilla queue slots");
                foreach(var mapper in new[]{Enums.eMappers.MAPPER_QUARRY,Enums.eMappers.MAPPER_IRON_MINE,Enums.eMappers.MAPPER_PITCH_WORKINGS,Enums.eMappers.MAPPER_WHEATFARM,Enums.eMappers.MAPPER_APPLEFARM})
                {
                    bool farm=mapper==Enums.eMappers.MAPPER_WHEATFARM || mapper==Enums.eMappers.MAPPER_APPLEFARM;
                    int side=farm ? (mapper==Enums.eMappers.MAPPER_WHEATFARM?9:10) : mapper==Enums.eMappers.MAPPER_QUARRY ? 6:4;
                    object[] args={mapper,620,417,side,0,0,0};
                    Check((bool)World("GroundLocked",args),"ground");
                    Note("terrain "+mapper+" "+args[4]+"/"+args[6]+" green="+args[5]);
                    if(farm) Check((int)args[4]>=side*side && (int)args[5]>=50,"cattle farm ground");
                    args[1]=0;
                    Check(!(bool)World("GroundLocked",args),"edge rejection");
                }
                int cost=0;
                foreach(int id in targets)
                {
                    int max=H(id,0x10e);
                    Check(max>1 && H(id,0x10c)==max,"healthy before damage");
                    *(short*)(image+B(id)+0x10c)=(short)(max/2);
                    cost+=Math.Max(1,(max-max/2)*Read(0x67E5B8C+20*H(id,0xd2))/max);
                }
                house=targets[1];
                wood=Stock()-cost;
                Note("expected wood="+wood);
                EngineInterface.GameAction(Enums.GameActionCommand.SelectBuildingType,(int)Enums.eStructs.STRUCT_HOVEL,-1);
                step=-2;
            }
            if(step==-1)
            {
                var state=GameData.Instance.lastGameState;
                var panel=MainViewModel.Instance.HUDBuildingPanel;
                Note("selected="+state.in_structure+" panel="+state.app_sub_mode+" repair="+panel.RefShowRepairPanel.Visibility+" active="+panel.RefButtonRepair.IsEnabled+" cost="+state.repair_wood_needed+" allowed="+state.can_do_repairs);
                Check((bool)World("RepairTypeLocked",Enums.eStructs.STRUCT_HOVEL) && !(bool)World("RepairTypeLocked",Enums.eStructs.STRUCT_GOODS_YARD),"repair type gating");
                Note("displayed HP="+MainViewModel.Instance.BuildingHPText);
                Check(MainViewModel.Instance.BuildingHPText=="50/100" && state.in_structure==targets[1] && panel.RefShowRepairPanel.Visibility==Noesis.Visibility.Visible && panel.RefButtonRepair.IsEnabled,"repair UI");
                Call("RepairRequest",state.in_structure,state.in_structure_type,true);
                step=0;
                Note("queued="+Count());
            }
            if(step==1)
            {
                foreach(int id in targets) Note("hp="+H(id,0x10c)+"/"+H(id,0x10e));
                Check(targets.TrueForAll(id=>H(id,0x10c)==H(id,0x10e)) && Stock()==wood,"repair debit");
                editor.placeBuilding(Enums.eMappers.MAPPER_HOVEL);
            }
            if(step==2)
            {
                int keep=Read(0x37A060C+0x94);
                origin=new Vector2Int(H(keep,0xee)+15,H(keep,0xf0)+10);
                EngineInterface.PlaceMapperItem((int)Enums.eMappers.MAPPER_HOVEL,origin.x,origin.y,0,1,true,true,0);
                Note("hover scale="+Read(0x60AD460));
                Call("Start",5,(int)Enums.eMappers.MAPPER_HOVEL,origin);
                Call("Finish",origin+new Vector2Int(4,0));
                Check(Count()==2,"two hovel slots");
                Call("Pump");
            }
            if(step==3)
            {
                targets.Clear();
                for(int id=1;id<4000;id++)
                    if(H(id,0xd0)==2 && H(id,0xd6)==1 && H(id,0xd2)==(int)Enums.eStructs.STRUCT_HOVEL)
                    {
                        Note("hovel="+id+" x="+H(id,0xee)+" y="+H(id,0xf0));
                        if(H(id,0xf0)==origin.y-2 && (H(id,0xee)==origin.x-2 || H(id,0xee)==origin.x+2)) targets.Add(id);
                    }
                Check(targets.Count==2,"two hovels built");
                editor.placeBuildingInteraction(Enums.eMappers.MAPPER_DELETE);
            }
            if(step==4)
            {
                Call("Start",6,0,origin-new Vector2Int(2,2));
                var end=origin+new Vector2Int(5,1);
                AccessTools.Field(AccessTools.TypeByName("VanillaQoL.BuildingOrders"),"end").SetValue(null,end);
                Call("PlanLocked");
                Call("Finish",end);
                Note("delete targets="+Count()+" cursor="+Read(0x3A11E0C)+","+Read(0x3A11E1C)+","+Read(0x3A11E04)+","+Read(0x3A11DF0));
                Check(Count()==2 && !(bool)World("BlockedLocked",1,origin.x,origin.y),"demolition footprint");
                Call("Pump");
            }
            if(step==5) { Check(targets.TrueForAll(id=>H(id,0xd0)!=2),"two hovels removed");
                editor.CancelPlacement();
                editor.placeBuilding(Enums.eMappers.MAPPER_TRADEPOST); }
            if(step==6) { EngineInterface.PlaceMapperItem((int)Enums.eMappers.MAPPER_TRADEPOST,origin.x,origin.y,0,1,true,false,1); }
            if(step==7) { editor.CancelPlacement(); EngineInterface.GameAction(Enums.GameActionCommand.SelectBuildingType,(int)Enums.eStructs.STRUCT_TRADEPOST,-1); }
            if(step==8) { Note("market="+GameData.Instance.lastGameState.in_structure_type+" app="+GameData.Instance.app_mode+" panel="+GameData.Instance.app_sub_mode);
                var buttons=(System.Collections.IList)Field("Market","shortcuts");
                Check(buttons.Count==20 && ((Noesis.Button)buttons[0]).IsEnabled,"trade row");
                var firstButton=(Noesis.Button)buttons[0];
                Check(((Noesis.Image)firstButton.Content).Source!=null,"trade icon");
                firstButton.RaiseEvent(new Noesis.RoutedEventArgs(Noesis.Button.ClickEvent,firstButton));
            }
            if(step==9) {
                Check(GameData.Instance.lastGameState.trading_current_goods==(int)Enums.Goods.STORED_FOOD_MEAT && GameData.Instance.app_sub_mode==57,"market choice");
                Check(H(house,0xd0)==2 && H(house,0xd2)==(int)Enums.eStructs.STRUCT_HOVEL && H(house,0x10c)==100,"house preserved");
                *(short*)(image+B(house)+0x10c)=99;
                EngineInterface.GameAction(Enums.GameActionCommand.SelectBuildingType,(int)Enums.eStructs.STRUCT_HOVEL,-1);
            }
            if(step==10)
            {
                Check(GameData.Instance.lastGameState.in_structure==house && H(house,0x10c)==99,"selected single repair");
                var panel=MainViewModel.Instance.HUDBuildingPanel;
                Check(panel.RefButtonRepair.IsEnabled && panel.RefShowRepairPanel.Visibility==Noesis.Visibility.Visible,"enabled hammer");
                wood=Stock();
                var command=MainViewModel.Instance.ButtonRepairCommand;
                Check(command.CanExecute(null),"hammer command");
                command.Execute(null);
            }
            if(step==11)
            {
                Note("single repair HP="+H(house,0x10c)+" wood before="+wood+" after="+Stock());
                Check(H(house,0x10c)==100 && Stock()==wood-1,"single repair minimum debit");
                Call("RepairRequest",house,(int)Enums.eStructs.STRUCT_HOVEL,true);
                Check(Count()==0,"no duplicate repair at full health");
                return true;
            }
            step++;
            until=tick+16;
            return false;
        }
        finally { World("End"); }
    }
}
