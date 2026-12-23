using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using CastlePlanner;
using CrusaderDE;
using System.Linq;

namespace VanillaQoL
{
    internal static partial class Blueprint
    {
        private static readonly Dictionary<string,short[]> builtin=new Dictionary<string,short[]>();
        private static readonly string[] lords="Rat Snake Pig Wolf Saladin Caliph Sultan Richard Frederick Phillip Wazir Emir Nizar Sheriff Marshal Abbot Jewel Sentinel Nomad Kahinah Canary Trader Sergeant Lioness Croc Baldwin Bullseye Surgeon Baibars".Split(' ');

        private static string chosen;
        static bool redrawPending;
        static readonly List<string> builtinKeys=new List<string>();


        private static void AddBuiltin()
        {
            if(builtinKeys.Count>0){catalog.AddRange(builtinKeys);return;}
            builtin.Clear();
            for(int i=0;i<lords.Length;i++)
            {
                if(!LordChoices.Owned(i)) continue;
                for(int slot=0;slot<8;slot++)
                {
                    short[] raw;
                    try { raw=AIVLoader.getAIVData(i,slot,false,false); }
                    catch(IndexOutOfRangeException) { break; }
                    if(raw==null || raw.Length<6) continue;
                    string key="Vanilla "+lords[i]+" "+(slot+1);
                    builtin.Add(key,raw);
                    builtinKeys.Add(key);
                    catalog.Add(key);
                }
            }
        }

        internal static Noesis.FrameworkElement panel;
        private static BlueprintHudViewModel hud;
        private static CastlePlannerSettingsViewModel settings;
        private static Noesis.Button trigger;
        private static Noesis.FrameworkElement panelHost;
        private static bool occupied;
        internal static Noesis.Grid side;
        internal static void Visibility(bool show)
        {
            if(side!=null)side.Visibility=show?Noesis.Visibility.Visible:Noesis.Visibility.Collapsed;
        }

        internal static Noesis.Button Attach(Noesis.Grid layer,MainViewModel vm)
        {
            var root=vm.HUDRoot;
            var button=new Noesis.Button { Width=36,Height=34,Style=root.TryFindResource("BTN_Building") as Noesis.Style,
                HorizontalAlignment=Noesis.HorizontalAlignment.Left,VerticalAlignment=Noesis.VerticalAlignment.Bottom };
            var normal=root.TryFindResource("UI-Buildings A001") as Noesis.ImageSource;
            var highlight=root.TryFindResource("UI-Buildings A002") as Noesis.ImageSource;
            if(normal==null || highlight==null || button.Style==null) throw new InvalidOperationException("Blueprint HUD resources");
            PropEx.SetSprite1(button,normal); PropEx.SetSprite2(button,highlight);
            PropEx.SetSprite3(button,highlight); PropEx.SetSprite4(button,normal);
            var view=OriginalUi.Element("Planner","CastlePlannerBlueprintHud",root);
            if(hud==null)hud=new BlueprintHudViewModel(Request,settings,new FreeCastlePreviewRuntime(),()=>true);
            hud.ResetForMapLifecycle();
            panel=view;
            panel.DataContext=hud;
            trigger=button;
            trigger.Click+=(sender,args)=>{args.Handled=true;Menu();};
            var extras=(Noesis.Grid)vm.IngameUI.FindName("HUD_ObjectivesPanel");
            if(side?.Parent is Noesis.Panel previous)previous.Children.Remove(side);
            if(panelHost!=null && panelHost.Parent is Noesis.Panel oldParent)oldParent.Children.Remove(panelHost);
            side=(Noesis.Grid)OriginalUi.Element("Side","APISharedHudExtrasButtonsHost",root);
            side.Height=APIShared.HudExtrasButtonLayout.Height;
            var container=new Noesis.Grid{Width=36,Height=34,HorizontalAlignment=Noesis.HorizontalAlignment.Left,VerticalAlignment=Noesis.VerticalAlignment.Bottom};
            container.Children.Add(trigger);
            side.Children.Add(container);
            extras.Children.Add(side);
            var tip=new Noesis.ToolTip{Style=side.TryFindResource("APISharedHudExtrasTooltipStyle") as Noesis.Style,
                Content="Blueprints",IsHitTestVisible=false};
            APIShared.ModSettings.SharedToolTipSizing.SetEnabled(tip,true);
            Noesis.ToolTipService.SetToolTip(trigger,tip);
            Noesis.ToolTipService.SetShowDuration(trigger,60000);
            ((Noesis.Grid)vm.IngameUI.Content).Children.Add(view);
            panelHost=view;
            Anchor(vm);
            return button;
        }

        static void Anchor(MainViewModel vm)
        {
            occupied=vm.Show_HUD_Extras_Button_Objectves || vm.Show_HUD_Extras_Button_Freebuild;
            side.Margin=new Noesis.Thickness(0,0,0,APIShared.HudExtrasButtonLayout.BaseBottom(occupied));
            hud.UpdateVanillaPanelAnchor(occupied);
        }
        internal static void Hide()
        {
            Visibility(false);
            if(hud!=null && hud.HudVisible) hud.Update(false,false,false,false,false,0,0);
        }
        static bool anchored;
        static float nextAnchorCheck;
        static void CheckAnchor()
        {
            nextAnchorCheck=Time.unscaledTime+0.5f;
            var data=GameData.Instance;
            anchored=MainViewModel.Instance.IsMapEditorMode || data?.lastGameState?.spectatorMode>0 ||
                (data!=null && WorldView.Keep(data.playerID,out _,out _,out _));
            Status();
        }
        static void Status()
        {
            if(panel!=null && side.Visibility==Noesis.Visibility.Visible)
                hud.Update(true,true,anchored,anchored && catalog.Count>0,plan!=null,renderer?.CompletedDepthCaptureCount??0,renderer?.RequestedDepthCaptureCount??0);
        }
        internal static void Menu()
        {
            try
            {
                if(panel==null) return;
                if(!hud.SettingsPanelVisible)
                {
                    Discover();
                    settings.Catalog(catalog,catalog.Count==0?"":catalog[selected]);
                    CheckAnchor();
                }
                hud.ToggleSettingsPanelCommand.Execute(trigger);
            }
            catch(Exception e) { Plugin.Log.LogError(e); }
        }
        private static void PanelInput()
        {
            if(trigger==null || side.Visibility!=Noesis.Visibility.Visible || !MainViewModel.viewModelLoaded) return;
            var vm=MainViewModel.Instance;
            if(occupied!=(vm.Show_HUD_Extras_Button_Objectves || vm.Show_HUD_Extras_Button_Freebuild)) Anchor(vm);
            if(hud.SettingsPanelVisible && !anchored && Time.unscaledTime>=nextAnchorCheck) CheckAnchor();
            if(redrawPending){redrawPending=false;Redraw();}
            if(!hud.RequiresFrameInput) return;
            if(!Application.isFocused) hud.CloseSearchPopupForApplicationFocusLoss();
            hud.UpdateViewportSize(MainViewModel.iUIScaleValueWidth,MainViewModel.iUIScaleValueHeight);
            hud.EnsureInteractiveElementsAttached();
            hud.CompleteCastleSearchOpeningClick();
            hud.ProcessOpenDropDownWheel();
        }
        static int filters;
        static int Filters()=>(settings.BlueprintShowBuildings?1:0) | (settings.BlueprintShowFortifications?2:0) |
            (settings.BlueprintShowDefensiveGroundFeatures?4:0) | (settings.BlueprintShowFearFactorBuildings?8:0);
        private static void Redraw()
        {
            bool visual=scale!=(float)settings.BlueprintIconScale || opacity!=(float)settings.BlueprintIconAlpha;
            scale=(float)settings.BlueprintIconScale;
            opacity=(float)settings.BlueprintIconAlpha;
            if(plan==null || GameMap.instance==null) return;
            if(filters!=Filters())Render(GameMap.instance);
            else if(visual)renderer?.UpdateVisualSettings(scale,opacity);
        }
    }
}
