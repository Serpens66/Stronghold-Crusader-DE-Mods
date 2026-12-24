using System;
using Noesis;
using CrusaderDE;
using APIShared.Presentation;
using BugfixesAndQoL.BuildPreview;
using M=Enums.eMappers;
using S=Enums.eStructs;
using HarmonyLib;

namespace BugfixesAndQoL.BuildPreview
{
    internal readonly struct GroundCounts
    {
        internal readonly int Coverage,Green,Resource;
        internal GroundCounts(int count,int green,bool farm)
        {Coverage=farm?count:0;Green=green;Resource=farm?0:count;}
    }
}

namespace APIShared.Presentation
{
    internal static class TooltipRegistry
    {
        internal readonly struct Block
        {
            internal readonly TooltipPlacement Placement;
            internal readonly TooltipLine Line;
            internal Block(TooltipLine line){Line=line;Placement=TooltipPlacement.BeforeMainLine;}
        }
    }
    internal static class TooltipPresentation
    {
        internal static TooltipRegistry.Block[] content=Array.Empty<TooltipRegistry.Block>();
        internal static TooltipTarget target;
        internal static void RetireHud()=>content=Array.Empty<TooltipRegistry.Block>();
        internal static TooltipRegistry.Block[] GetContent(TooltipTarget id)=>id==target?content:Array.Empty<TooltipRegistry.Block>();
        internal static void Report(string context,Exception error)=>VanillaQoL.Plugin.Log.LogError(context+" "+error);
    }
}
namespace VanillaQoL
{
    internal static partial class BuildingOrders
    {
        static MainHUD tooltipHud;
        static int valueCount,greenCount;
        static (M mapper,int? count,int? green,string locale) painted;
        static TextBlock Detailed(FrameworkElement node)
        {
            if(node is TextBlock text && text.Name!="GameHoverText")
                foreach(var inline in text.Inlines)
                    if(inline is Run run && BindingOperations.GetBinding(run,Run.TextProperty)?.Path?.Path=="RollOverText_AmountReq1")return text;
            if(node is Panel panel)
                foreach(var child in panel.Children)
                    if(child is FrameworkElement element && Detailed(element) is TextBlock result)return result;
            if(node is Border border && border.Child is FrameworkElement inner)return Detailed(inner);
            if(node is ContentControl host && host.Content is FrameworkElement content)return Detailed(content);
            return null;
        }
        static void UpdateTooltip(int ___HoverStruct,string ___HoverString,int ___SelectedStruct,string ___SelectedString,
            bool ___OtherVisible,bool ___OtherHighestPri)
        {
            if(!MainViewModel.viewModelLoaded || MainViewModel.Instance?.HUDRoot==null)return;
            var vm=MainViewModel.Instance;
            bool detailed=vm.RolloverBuilding_TooltipVis;
            int id=BuildingTooltipSelection.Resolve(___HoverStruct,___HoverString,___SelectedStruct,___SelectedString,
                ___OtherVisible,___OtherHighestPri,detailed,out bool hover);
            M mapper;
            switch((S)id)
            {
                case S.STRUCT_WHEATFARM:mapper=M.MAPPER_WHEATFARM;break;
                case S.STRUCT_HOPSFARM:mapper=M.MAPPER_HOPSFARM;break;
                case S.STRUCT_APPLEFARM:mapper=M.MAPPER_APPLEFARM;break;
                case S.STRUCT_CATTLEFARM:mapper=M.MAPPER_CATTLEFARM;break;
                case S.STRUCT_QUARRY:mapper=M.MAPPER_QUARRY;break;
                case S.STRUCT_PITCH_DIGGER:mapper=M.MAPPER_PITCH_WORKINGS;break;
                case S.STRUCT_IRON_MINE:mapper=M.MAPPER_IRON_MINE;break;
                default:
                    if(TooltipPresentation.content.Length>0){TooltipPresentation.RetireHud();TooltipAnchor.ClearAll();}
                    return;
            }
            try
            {
                if(tooltipHud!=vm.HUDRoot)
                {
                    var compact=(TextBlock)vm.HUDRoot.FindName("GameHoverText");
                    var expanded=Detailed((FrameworkElement)vm.HUDRoot.Content);
                    if(compact==null || expanded==null)throw new InvalidOperationException("Building rollover anchors");
                    TooltipAnchor.SetAnchor(compact,"BuildingCompact");
                    TooltipAnchor.SetAnchor(expanded,"BuildingDetailed");
                    tooltipHud=vm.HUDRoot;
                }
                bool valid=!hover && ground && mapper==last && MainControls.instance!=null &&
                    MainControls.instance.CurrentAction==Build && MainControls.instance.CurrentSubAction==(int)mapper &&
                    EditorDirector.instance!=null && EditorDirector.instance.GetMapMousePos()==location;
                bool farm=BugfixesAndQoL.AreaConstruction.NativePlacement.IsFarm(mapper);
                int minimum=farm?(mapper<=M.MAPPER_HOPSFARM?81:100):mapper==M.MAPPER_QUARRY?8:mapper==M.MAPPER_IRON_MINE?4:1;
                int? count=valid?(int?)valueCount:null,green=valid && farm?(int?)greenCount:null;
                string locale=FatControler.locale;
                TooltipPresentation.target=detailed?TooltipTarget.BuildingDetailed:TooltipTarget.BuildingCompact;
                if(TooltipPresentation.content.Length==0 || painted!=(mapper,count,green,locale))
                {
                    painted=(mapper,count,green,locale);
                    TooltipText Segment(string prefix,string label,int? current,int need)=>new TooltipText(
                        prefix+GroundTooltipModel.Value(SerpLocalization.Get(label),current,need,locale?.StartsWith("ar")==true),
                        current<need?0xFFFF5555u:0xFFEFF3C6u);
                    var first=Segment("",farm?"Ground.Coverage":GroundTooltipModel.LabelKey(mapper),count,minimum);
                    TooltipSegment[] segments=farm?new[]{first,Segment(" · ","Ground.Green",green,50)}:new[]{first};
                    TooltipPresentation.content=new[]{new TooltipRegistry.Block(new TooltipLine(true,segments))};
                }
                TooltipAnchor.RefreshAll();
            }
            catch(Exception e)
            {
                TooltipPresentation.RetireHud();
                TooltipAnchor.ClearAll();
                if(tooltipHud!=vm.HUDRoot)tooltipHud=vm.HUDRoot;
                Plugin.Log.LogError(e);
            }
        }
    }
}
