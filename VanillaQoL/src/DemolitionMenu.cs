using System;
using BepInEx.Configuration;
using Noesis;
using CrusaderDE;
using S=Enums.eStructs;
using BugfixesAndQoL.AreaDemolition;

namespace VanillaQoL
{
    internal static partial class WorldView
    {
        internal static int Category(S type)
        {
            if(type==S.STRUCT_GRANARY || type==S.STRUCT_GOODS_YARD || type==S.STRUCT_ARMOURY) return Storage;
            if((type>=S.STRUCT_GATE_MAIN && type<=S.STRUCT_DRAWBRIDGE) ||
                (type>=S.STRUCT_TOWER1 && type<=S.STRUCT_TOWER5)) return Forts;
            if(Ordinary(type)) return 0;
            switch(type)
            {
                case S.STRUCT_MAYPOLE:case S.STRUCT_GARDEN:case S.STRUCT_GARDEN_SMALL:case S.STRUCT_GARDEN_MED:case S.STRUCT_GARDEN_LARGE:
                case S.STRUCT_STATUE:case S.STRUCT_SHRINE:case S.STRUCT_BEE_HIVE:case S.STRUCT_DANCING_BEAR:
                case S.STRUCT_POND:case S.STRUCT_POND_SMALL:case S.STRUCT_POND_LARGE:case S.STRUCT_POND5:case S.STRUCT_POND6:case S.STRUCT_POND7:case S.STRUCT_POND8:return 1;
                case S.STRUCT_GALLOWS:case S.STRUCT_STOCKS:case S.STRUCT_WITCH_HOIST:case S.STRUCT_CESS_PIT:case S.STRUCT_BURNING_STAKE:
                case S.STRUCT_GIBBET:case S.STRUCT_DUNGEON:case S.STRUCT_RACK_STRETCHING:case S.STRUCT_RACK_FLOGGING:
                case S.STRUCT_CHOPPING_BLOCK:case S.STRUCT_DUNKING_STOOL:case S.STRUCT_HEAD_ON_SPIKE:return 2;
                case S.STRUCT_DOG_CAGE:return 3;
                case S.STRUCT_KILLING_PIT:return 4;
                default:return -1;
            }
        }
        internal static int BuildingAt(int x,int y)
        {
            if(!PlayableLocked(x,y)) return -1;
            int index=I(0x402FF2C+y*12)+x;
            return (uint)index<320800 ? U(0x4B6AA50+2*index) : -1;
        }
    }

    internal static partial class BuildingOrders
    {
        private static ConfigEntry<bool> rectangle;
        private static readonly ConfigEntry<bool>[] filters=new ConfigEntry<bool>[11];
        private static readonly string[] labels={"Buildings","PositiveFear","NegativeFear","DogCages","KillingPits","Storage","Fortifications","Walls","Pitch","DugMoats","Decorations"};
        internal static DemolitionView demolition;
        private static DemolitionView CreateView()=>new DemolitionView(
            new DemolitionSettings(rectangle:()=>rectangle,filters:filters),Plugin.Log,
            ()=>MainViewModel.viewModelLoaded && Player()!=0,()=>captured && dragging,()=>{});
        private static bool sameType, forwarding;
        private static int firstType;
        private static void Configure(ConfigFile file)
        {
            demolition=CreateView();
            InstallRenderer();
            rectangle=file.Bind("Area demolition","Rectangle",true,"Drag to select. Shift: only the starting type.");
            for(int i=0;i<filters.Length;i++)
                filters[i]=file.Bind("Area demolition filters",labels[i],i==0,"Local rectangle selection");
        }
        internal static void Attach(HUD_Main hud)
        {
            if(hud!=null) demolition.RefreshHud();
        }
    }
}

namespace BugfixesAndQoL.AreaDemolition
{
    // Match VanillaQoL's existing config order, independent of the display order.
    internal enum TargetGroup:byte
    {
        Buildings,PositiveFear,NegativeFear,DogCages,KillingPits,Stockpiles,Fortifications,Walls,Pitch,DugMoats,Decorations
    }
    internal sealed class DemolitionSettings
    {
        readonly Func<ConfigEntry<bool>> rectangle;
        readonly ConfigEntry<bool>[] filters;
        internal DemolitionSettings(Func<ConfigEntry<bool>> rectangle,ConfigEntry<bool>[] filters)
        {
            this.rectangle=rectangle;
            this.filters=filters;
        }
        internal bool EnableRectangleSelection { get=>rectangle().Value;set=>rectangle().Value=value; }
        internal bool Get(TargetGroup group)=>filters[(int)group].Value;
        internal void Set(TargetGroup group,bool value)=>filters[(int)group].Value=value;
        internal void SetAll(bool value){foreach(var entry in filters) entry.Value=value;}
        internal bool AreAllEnabled=>Array.TrueForAll(filters,f=>f.Value);
    }
}
