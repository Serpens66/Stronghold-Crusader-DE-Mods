using System;
using System.Collections.Generic;
using CrusaderDE;
using UnityEngine;
using HarmonyLib;

public sealed partial class Probe
{
    static bool orders;
    static int waitBuildings,waitHud,step,until,wood,house;
    static int extraId,extraGlobal;
    static readonly Dictionary<int,int> hovelIdentities=new Dictionary<int,int>();
    static readonly Enums.eMappers[] extras={Enums.eMappers.MAPPER_GARDEN1,Enums.eMappers.MAPPER_GALLOWS,Enums.eMappers.MAPPER_DOG_CAGE,Enums.eMappers.MAPPER_KILLING_PIT};
    static Vector2Int origin;
    static List<int> targets=new List<int>();
    static object Call(string method,params object[] args) => AccessTools.Method(AccessTools.TypeByName("VanillaQoL.BuildingOrders"),method).Invoke(null,args);
    static object World(string method,params object[] args) => AccessTools.Method(AccessTools.TypeByName("VanillaQoL.WorldView"),method).Invoke(null,args);

    // Only the isolated in-game panel is populated. No gameplay or diplomacy data is changed.
    static object[] originalPanel;
    static void CheckDeliveryPanel(bool prepare=false)
    {
        var vm=MainViewModel.Instance;
        var panel=vm.HUDAlliesPanel;
        var deliveries=AccessTools.TypeByName("VanillaQoL.Deliveries");
        var rules=(System.Collections.IList)Field("Deliveries","rules");
        Check((prepare || panel.IsVisible) && vm.Allies_SendGoodsViewVis && rules.Count==0,"delivery panel ready");
        string[] fields={"curr_ally","num_allies","ally","selectedGoods","selectedGoodsAmount"};
        if(prepare) originalPanel=Array.ConvertAll(fields,f=>AccessTools.Field(panel.GetType(),f).GetValue(panel));
        object[] mock={0,1,new int[]{2,0,0,0,0,0},15,5};
        void Set(object[] values)
        {
            for(int i=0;i<fields.Length;i++) AccessTools.Field(panel.GetType(),fields[i]).SetValue(panel,values[i]);
        }
        // The footer is hidden until Noesis measures its children during layout.
        if(prepare)
        {
            Set(mock);
            // Populate AlliesGoodsSelected and the confirm state just as Vanilla does.
            AccessTools.Method(panel.GetType(),"UpdateGoods").Invoke(panel,null);
            Check(vm.AlliesGoodsSelected!=null,"missing vanilla goods icon");
            return;
        }
        try
        {
            Check(((int[])AccessTools.Field(panel.GetType(),"ally").GetValue(panel))[0]==2,"fixture ally");
            AccessTools.Method(deliveries,"Present").Invoke(null,null);
            var view=Field("Deliveries","view");
            var disclosure=(Noesis.Button)AccessTools.Field(view.GetType(),"disclosureButton").GetValue(view);
            Check(disclosure!=null && disclosure.IsVisible && disclosure.Name=="AutoSendDisclosureButton","disclosure in vanilla footer");
            if(disclosure.IsEnabled){
                disclosure.RaiseEvent(new Noesis.RoutedEventArgs(Noesis.Button.ClickEvent,disclosure));
                AccessTools.Method(deliveries,"Present").Invoke(null,null);
                var toggle=(Noesis.Button)AccessTools.Field(view.GetType(),"enabled").GetValue(view);
                Check(toggle!=null && toggle.Name=="AutoSendToggle" && toggle.Visibility==Noesis.Visibility.Visible,"delivery editor");
                foreach(var name in new[]{"minimum","maximum","interval","reserve"})
                    Check(AccessTools.Field(view.GetType(),name).GetValue(view)!=null,name);
                disclosure.RaiseEvent(new Noesis.RoutedEventArgs(Noesis.Button.ClickEvent,disclosure));
            }else Note("Recipient unavailable, editor interaction untested");
            Check(rules.Count==0,"opening delivery controls did not activate an order");
        }
        finally
        {
            rules.Clear();
            Set(originalPanel);
            AccessTools.Method(panel.GetType(),"UpdateGoods").Invoke(panel,null);
            vm.Allies_SendGoodsViewVis=false;
            vm.Allies_GoodsViewVis=false;
            vm.AlliesPanelVisible=false;
        }
    }

    static object requestedArea;
    static Vector2Int release;
    static int expiry,expected,nextStep,expectedId;
    static bool AllowAreaUpdate()=>requestedArea==null;
    static Vector2Int previewFirst,previewLast;
    static Vector3 TileCenter(Vector2Int p)
    {
        GameMap.instance.mapGameTileToTilemapCoord(p.x,p.y,out int x,out int y);
        var position=MainControls.instance.getCellCentre(x,y);
        position.y+=GameMap.instance.getLandHeight(x,y);
        return position;
    }
    static bool AwaitPreview(Vector2Int first,Vector2Int last,Vector2Int end,int count,int tick,int after,int id=0)
    {
        previewFirst=first;previewLast=last;
        CameraControls2D.instance.setNewPosition(TileCenter(first));
        requestedArea=new object();
        expectedId=id;release=end;expiry=tick+160;expected=count;nextStep=after;
        until=tick+6;
        return false;
    }
    static void ProjectPreview()
    {
        var a=Camera.main.WorldToScreenPoint(TileCenter(previewFirst));
        var b=Camera.main.WorldToScreenPoint(TileCenter(previewLast));
        Check(a.z>0 && b.z>0 && Camera.main.pixelRect.Contains(a) && Camera.main.pixelRect.Contains(b),"visible test targets");
        Check((bool)World("CaptureTerrain"),"terrain snapshot");
        var type=AccessTools.TypeByName("VanillaQoL.BuildingOrders").Assembly.GetType("BugfixesAndQoL.AreaDemolition.ScreenRect");
        requestedArea=AccessTools.Constructor(type,new[]{typeof(float),typeof(float),typeof(float),typeof(float)})
            .Invoke(new object[]{Math.Min(a.x,b.x)-2,Math.Min(a.y,b.y)-2,Math.Max(a.x,b.x)+2,Math.Max(a.y,b.y)+2});
    }

    // The limit counts preview tiles, including blocked footprints. Only green tiles become orders.
    static void CheckBuildPreview()
    {
        var grid=(System.Collections.IList)Field("BuildingOrders","grid");
        var ghosts=(System.Collections.IList)Field("BuildingOrders","ghosts");
        var pending=(System.Collections.IList)Field("BuildingOrders","pending");
        Check(grid.Count>64 && ghosts.Count==64,"large rectangle preview cap");
        var seen=new HashSet<Vector2Int>();
        int allowed=0;
        for(int i=0;i<ghosts.Count;i++)
        {
            var ghost=ghosts[i];
            var tile=AccessTools.Property(ghost.GetType(),"Cursor").GetValue(ghost);
            int x=(int)AccessTools.Property(tile.GetType(),"X").GetValue(tile);
            int y=(int)AccessTools.Property(tile.GetType(),"Y").GetValue(tile);
            Check(tile.Equals(grid[i]) && seen.Add(new Vector2Int(x,y)),"preview tile "+i);
            if(!(bool)AccessTools.Property(ghost.GetType(),"Buildable").GetValue(ghost))continue;
            Check(allowed<pending.Count,"missing build order at "+x+","+y);
            var order=pending[allowed++];
            Check((int)AccessTools.Field(order.GetType(),"X").GetValue(order)==x &&
                (int)AccessTools.Field(order.GetType(),"Y").GetValue(order)==y,"build order mismatch at "+x+","+y);
        }
        Check(allowed>0 && pending.Count==allowed,"unexpected or empty build order set");
        Note("PASS preview tiles="+ghosts.Count+" buildable="+allowed+" matching orders="+pending.Count);
    }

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
            if(requestedArea!=null)
            {
                Check(tick<expiry,"camera presentation deadline");
                ProjectPreview();
                Call("ShowArea",requestedArea);
                var receipt=Field("BuildingOrders","presented");
                if(receipt==null || !ReferenceEquals(receipt,Field("BuildingOrders","preview")))return false;
                Check(Count()==expected,"projected selection");
                if(expectedId!=0)
                {
                    var site=((System.Collections.IList)Field("BuildingOrders","pending"))[0];
                    Check((int)AccessTools.Field(site.GetType(),"Id").GetValue(site)==expectedId,"projected identity");
                }
                Call("Finish",release);
                requestedArea=null;
                Check(Count()==expected,"same selection accepted");
                Call("Pump");
                step=nextStep;until=tick+16;
                return false;
            }
            if(step==0)
            {
                InputCases(image);
                Check((bool)World("Fair",6,0,0,0,0) && !(bool)World("Fair",0,0,0,0,0) &&
                    !(bool)World("Fair",6,0,1,0,0) && !(bool)World("Fair",6,0,0,1,0) &&
                    !(bool)World("Fair",6,0,0,0,1) && !(bool)Call("Supported",Enums.eMappers.MAPPER_QUARRY),"pricing/mapper");
                var cards=AccessTools.TypeByName("VanillaQoL.TroopCards");
                void Card(string name,params object[] args)=>AccessTools.Method(cards,name).Invoke(null,args);
                Card("Clear");
                void AddCard(int type,int owner,int hp,int max,Enums.GM material=0)=>Card("Add",type,owner,hp,max,material);
                AddCard((int)Enums.eChimps.CHIMP_TYPE_LORD,1,100,100,Enums.GM.GM_BODY_LORD);
                AddCard((int)Enums.eChimps.CHIMP_TYPE_SPEARMAN,2,6,12);
                AddCard(24,2,4,12);
                Card("Display");
                var troopView=Field("TroopCards","view");
                object Part(string name)=>AccessTools.Field(troopView.GetType(),name).GetValue(troopView);
                Check(((System.Collections.IList)Part("visibleEntries")).Count==2,"grouping");
                Check(((Noesis.Canvas[])Part("slots")).Length==8,"eight original slots");
                for(int i=1;i<=9;i++) AddCard(i,1,1,2);
                Card("Display");
                var pager=(Noesis.Button)Part("next");
                pager.RaiseEvent(new Noesis.RoutedEventArgs(Noesis.Button.ClickEvent,pager));
                Check((int)Part("page")==1,"paging");
                Card("Clear");AddCard(24,2,4,12);Card("Display");
                Check((int)Part("page")==0,"page reset");
                Card("Hide");
                var view=Field("BuildingOrders","demolition");
                object Control(string name)=>AccessTools.Field(view.GetType(),name).GetValue(view);
                Check(Control("button") is Noesis.Button,"demolition HUD attachment");
                AccessTools.Method(view.GetType(),"SyncFilters").Invoke(view,null);
                var checks=(System.Collections.Generic.List<Noesis.CheckBox>)Control("filters");
                var names="Buildings Stockpiles Fortifications Walls PositiveFear NegativeFear DogCages KillingPits Pitch DugMoats Decorations".Split(' ');
                Check(checks.Count==names.Length,"demolition filter count");
                var all=(Noesis.CheckBox)Control("allFilters");
                for(int i=0;i<names.Length;i++) Check(checks[i].Tag.ToString()==names[i] && checks[i].IsChecked==(i==0),"initial filter "+names[i]);
                try {
                    all.IsChecked=true;
                    Check(checks.TrueForAll(c=>c.IsChecked==true),"all categories");
                    all.IsChecked=false;
                    Check(checks.TrueForAll(c=>c.IsChecked==false),"no categories");
                } finally {for(int i=0;i<checks.Count;i++) checks[i].IsChecked=i==0;}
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
                if(MainViewModel.Instance.BuildingHPText!="50/100" && waitHud++<8) { until=tick+4; return false; }
                Note("selected="+state.in_structure+" panel="+state.app_sub_mode+" repair="+panel.RefShowRepairPanel.Visibility+" active="+panel.RefButtonRepair.IsEnabled+" cost="+state.repair_wood_needed+" allowed="+state.can_do_repairs);
                Check((bool)World("RepairTypeLocked",Enums.eStructs.STRUCT_HOVEL) && !(bool)World("RepairTypeLocked",Enums.eStructs.STRUCT_GOODS_YARD),"repair type gating");
                Note("displayed HP="+MainViewModel.Instance.BuildingHPText);
                Check(MainViewModel.Instance.BuildingHPText=="50/100" && state.in_structure==targets[1] && panel.RefShowRepairPanel.Visibility==Noesis.Visibility.Visible && panel.RefButtonRepair.IsEnabled,"repair UI");
                // Synthetic enemy-list entry, restored before releasing the simulation lock.
                int count=0x379CE58+0x583C,index=0x38C19E8+20000,key=0x38ED908+40000;
                int unit=0x67E8A5C+9999*0x490;
                int[] offsets={count,index,key,unit+0x29C,unit+0x94,unit+0xC0,unit+0x354,unit+0x90,unit+0x328,unit+0x8A};
                int[] snapshot=Array.ConvertAll(offsets,Read);
                try
                {
                    int[] values={1,9999,123,0,123,0,0,2<<16,0,(int)Enums.eChimps.CHIMP_TYPE_SPEARMAN};
                    for(int i=0;i<values.Length;i++) *(int*)(image+offsets[i])=values[i];
                    int x=H(house,0xee),y=H(house,0xf0),limit=Read(0x8574B90)!=0?15:30;
                    for(int distance=limit+1;distance>=limit-1;distance--)
                    {
                        *(int*)(image+unit+0xC0)=(x+distance)|(y<<16);
                        Check((bool)World("BlockedLocked",1,x,y)==(distance<limit),"enemy range "+distance);
                    }
                    Call("RepairRequest",state.in_structure,state.in_structure_type,true);
                    // RepairRequest excludes the threatened house before Pump. Only the other
                    // repair may wait for a later tick, or Pump may have drained the queue.
                    var repairs=(System.Collections.IList)Field("BuildingOrders","pending");
                    Check(repairs.Count<=1,"unexpected repair count after threat filtering");
                    if(repairs.Count==1)
                    {
                        var repair=repairs[0];
                        Check((int)AccessTools.Field(repair.GetType(),"Id").GetValue(repair)==targets[0],
                            "blocked house left in repair queue");
                    }
                }
                finally { for(int i=0;i<offsets.Length;i++) *(int*)(image+offsets[i])=snapshot[i]; }
                step=-4;
                Note("queued="+Count());
            }
            if(step==-3 && Count()!=0) { until=tick+4; return false; }
            if(step==-3)
            {
                Note("repair selection expected="+house+" native="+Read(0x67e8394)+" hud="+GameData.Instance.lastGameState.in_structure);
                Check(Read(0x67e8394)==house && GameData.Instance.lastGameState.in_structure==house,"repair changed UI selection");
                int other=targets[0];
                Check(H(other,0x10c)==H(other,0x10e) && H(house,0x10c)==50 &&
                   Stock()==wood+Read(0x67E5B8C+20*H(house,0xd2))/2,"skip only blocked, no retry/debit");
                Call("RepairRequest",house,(int)Enums.eStructs.STRUCT_HOVEL,true);
                step=0;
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
                TerrainCases(image,origin.x,origin.y);
                EngineInterface.PlaceMapperItem((int)Enums.eMappers.MAPPER_HOVEL,origin.x,origin.y,0,1,true,true,0);
                Note("hover scale="+Read(0x60AD460));
                Call("Start",5,(int)Enums.eMappers.MAPPER_HOVEL,origin);
                var endField=AccessTools.Field(AccessTools.TypeByName("VanillaQoL.BuildingOrders"),"end");
                endField.SetValue(null,origin-new Vector2Int(48,48));
                var plan=(Action)Delegate.CreateDelegate(typeof(Action),AccessTools.Method(AccessTools.TypeByName("VanillaQoL.BuildingOrders"),"PlanLocked"));
                plan();
                var timer=System.Diagnostics.Stopwatch.StartNew();
                for(int trial=0;trial<5;trial++) plan();
                timer.Stop();
                CheckBuildPreview();
                Note("64-site preview mean ms="+timer.Elapsed.TotalMilliseconds/5);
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
                if(targets.Count!=2 && waitBuildings++<12) { until=tick+4; return false; }
                Check(targets.Count==2,"two hovels built");
                hovelIdentities.Clear();
                foreach(int id in targets) hovelIdentities.Add(id,Read(B(id)+0xd8));
                editor.placeBuildingInteraction(Enums.eMappers.MAPPER_DELETE);
            }
            if(step==4)
            {
                Call("Start",6,0,origin-new Vector2Int(2,2));
                var end=origin+new Vector2Int(5,1);
                AccessTools.Field(AccessTools.TypeByName("VanillaQoL.BuildingOrders"),"end").SetValue(null,end);
                var type=AccessTools.TypeByName("VanillaQoL.BuildingOrders");
                AccessTools.Field(type,"sameType").SetValue(null,true);
                int initial=(int)Field("BuildingOrders","firstType");
                Check(initial==(int)Enums.eStructs.STRUCT_HOVEL,"start type");
                AccessTools.Field(type,"firstType").SetValue(null,0);
                Call("PlanLocked");
                Check(Count()==0,"no fallback on empty shift origin");
                AccessTools.Field(type,"firstType").SetValue(null,initial);
                Call("PlanLocked");
                Check(((Array)Field("BuildingOrders","snapshot")).Length>=2,"shift candidates");
                Check(!(bool)World("BlockedLocked",1,origin.x,origin.y),"demolition footprint");
                return AwaitPreview(origin,origin+new Vector2Int(4,0),end,2,tick,5);
            }
            if(step==5) { Check(targets.TrueForAll(id=>H(id,0xd0)!=2 || Read(B(id)+0xd8)!=hovelIdentities[id]),"two hovels removed");
                Check((int)World("BuildingAt",origin.x,origin.y)==0 && (int)World("BuildingAt",origin.x+4,origin.y)==0,"both hovel centres cleared");
                editor.CancelPlacement();
                editor.placeBuilding(Enums.eMappers.MAPPER_TRADEPOST); }
            if(step==6) { EngineInterface.PlaceMapperItem((int)Enums.eMappers.MAPPER_TRADEPOST,origin.x,origin.y,0,1,true,false,1); }
            if(step==7) { editor.CancelPlacement(); EngineInterface.GameAction(Enums.GameActionCommand.SelectBuildingType,(int)Enums.eStructs.STRUCT_TRADEPOST,-1); }
            if(step==8) { Note("market="+GameData.Instance.lastGameState.in_structure_type+" app="+GameData.Instance.app_mode+" panel="+GameData.Instance.app_sub_mode);
                var order=(int[])Field("Market","order");
                Check(order.Length==20 && order[0]==(int)Enums.Goods.STORED_FOOD_MEAT,"HD order");
                MainViewModel.Instance.ButtonExtendedFeaturesFunction(order[0].ToString());
            }
            if(step==9) {
                var trade=GameData.Instance.lastGameState;
                var type=AccessTools.TypeByName("VanillaQoL.Market");
                foreach(var name in new[]{"Previous","Next"})
                {
                    int id=(short)AccessTools.Method(type,name).Invoke(null,new object[]{trade});
                    var model=MainViewModel.Instance;
                    int icon=(int)model.goodsSpriteEnumFromGoodsEnum((Enums.Goods)id);
                    Check(trade.trade_buy_amounts[id]>=0 && model.GameSprites[icon]!=null &&
                        Equals(name=="Previous"?model.TradePrevGoodsImage:model.TradeNextGoodsImage,model.GameSprites[icon]),"HD "+name);
                }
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
                editor.CancelPlacement();
            }
            if(step==100)
            {
                Check(H(extraId,0xd0)!=2 || Read(B(extraId)+0xd8)!=extraGlobal,"last extra removed");
                var vm=MainViewModel.Instance;
                vm.AlliesPanelVisible=true;
                vm.Allies_GoodsViewVis=true;
                vm.Allies_SendGoodsViewVis=true;
                CheckDeliveryPanel(true);
                step=101;
                until=tick+16;
                return false;
            }
            if(step==101)
            {
                CheckDeliveryPanel();
                editor.placeBuilding(Enums.eMappers.MAPPER_TOWER1);
                step=102;until=tick+16;return false;
            }
            if(step>=102) return More(image,tick);
            if(step>=12)
            {
                int i=(step-12)/4,phase=(step-12)%4;
                var mapper=extras[i];
                var point=origin+new Vector2Int(4,i*4);
                if(phase==0) editor.placeBuilding(mapper);
                if(phase==1)
                    EngineInterface.PlaceMapperItem((int)mapper,point.x,point.y,0,1,true,false,1);
                if(phase==2)
                {
                    extraId=(int)World("BuildingAt",point.x,point.y);
                    Note("probe "+mapper+" id="+extraId+" wood="+Stock());
                    Check(extraId>0 && extraId<4000,"placed "+mapper);
                    extraGlobal=Read(B(extraId)+0xd8);
                    {
                        Note("type="+H(extraId,0xd2)+" owner="+H(extraId,0xd6)+" hp="+H(extraId,0x10c)+"/"+H(extraId,0x10e)+" side="+Read(B(extraId)+0xf8));
                        Check((int)World("Category",(Enums.eStructs)H(extraId,0xd2))==i+1,"extra type");
                    }
                    editor.placeBuildingInteraction(Enums.eMappers.MAPPER_DELETE);
                }
                if(phase==3 && extraId>0 && extraId<4000)
                {
                    Call("Start",6,0,point);
                    var t=AccessTools.TypeByName("VanillaQoL.BuildingOrders");
                    var from=point-new Vector2Int(2,2);
                    var end=point+new Vector2Int(2,2);
                    AccessTools.Field(t,"start").SetValue(null,from);
                    AccessTools.Field(t,"end").SetValue(null,end);
                    AccessTools.Field(t,"sameType").SetValue(null,true);
                    Call("PlanLocked");
                    return AwaitPreview(point,point,end,1,tick,i==extras.Length-1?100:step+1);
                }
                if(phase==0 && i>0 && extraId>0)
                    Check(H(extraId,0xd0)!=2 || Read(B(extraId)+0xd8)!=extraGlobal,"removed "+extras[i-1]);
                if(i==extras.Length-1 && phase==3) step=99;
            }
            step++;
            until=tick+16;
            return false;
        }
        finally { World("End"); }
    }
}
