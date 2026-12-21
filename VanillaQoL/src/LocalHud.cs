using System;
using System.Collections.Generic;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using UnityEngine;
using Panel = Noesis.Panel;

namespace VanillaQoL
{
    internal static class LocalHud
    {
        private static readonly Dictionary<int,TextBlock> amounts = new Dictionary<int,TextBlock>();
        private static HUD_AlliesPanel current;
        private static int mode = -1;
        private static TextBox input;
        private static Grid overlay;
        private static Button crown, plan, auto;
        private static MainHUD owner;

        internal static void Install()
        {
            Plugin.Patches.Patch(AccessTools.Method(typeof(HUD_AlliesPanel),"UpdateGoods"),
                postfix:new HarmonyMethod(typeof(LocalHud),nameof(BindAmounts)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director),"stopSimThread"),
                prefix:new HarmonyMethod(typeof(LocalHud),nameof(Reset)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(KeyManager),"Update"),
                postfix:new HarmonyMethod(typeof(LocalHud),nameof(Update)));
        }

        private static void Reset()
        {
            Close();
            HideButtons();
            PartyMenu.Close();
            if(mode>0) foreach(var pair in amounts) pair.Value.Text=pair.Key.ToString();
            amounts.Clear();
            current=null;
            mode=-1;
        }

        private static void BindAmounts(HUD_AlliesPanel __instance)
        {
            if(ReferenceEquals(current,__instance)) return;
            current=__instance;
            amounts.Clear();
            mode=-1;
            try
            {
                Collect((DependencyObject)__instance.Content);
                if(amounts.Count!=5) Plugin.Log.LogWarning("Goods labels found: "+amounts.Count);
                Refresh();
            }
            catch(Exception e){ amounts.Clear(); Plugin.Log.LogError(e); }
        }

        private static void Collect(DependencyObject node)
        {
            int n=VisualTreeHelper.GetChildrenCount(node);
            for(int i=0;i<n;i++)
            {
                var child=VisualTreeHelper.GetChild(node,i);
                if(child is Button b && b.CommandParameter is string key && key.StartsWith("X",StringComparison.Ordinal)
                    && int.TryParse(key.Substring(1),out int amount) && amount>0)
                {
                    for(int j=i+1;j<n;j++)
                        if(VisualTreeHelper.GetChild(node,j) is TextBlock label)
                        {
                            if(int.TryParse(label.Text,out int original) && original==amount) amounts[amount]=label;
                            break;
                        }
                }
                else if(child is ContentControl control && control.Content is DependencyObject content) Collect(content);
                else if(!(child is Button)) Collect(child);
            }
        }

        private static void Refresh()
        {
            bool shift=Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift);
            bool ctrl=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl);
            int next=shift==ctrl ? 0 : shift ? 1 : 2;
            if(next==mode) return;
            mode=next;
            foreach(var pair in amounts)
                pair.Value.Text=LocalControls.Adjust(0,pair.Key,false,shift,ctrl).ToString();
        }

        private static void Update()
        {
            PartyMenu.Tick();
            if(auto!=null)
            {
                bool show=plan!=null && plan.Visibility==Visibility.Visible && MainViewModel.viewModelLoaded &&
                    MainViewModel.Instance.Allies_SendGoodsViewVis && current!=null && current.IsVisible &&
                    GameData.Instance?.lastGameState?.spectatorMode==0;
                if((auto.Visibility==Visibility.Visible)!=show) auto.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            }
            if(PartyMenu.Blocks) return;
            if(amounts.Count!=0 && current!=null && current.IsVisible)
            {
                try { Refresh(); }
                catch(Exception e){ amounts.Clear(); Plugin.Log.LogError(e); }
            }
            if(input==null && Input.GetKeyDown(KeyCode.P) && MainViewModel.viewModelLoaded &&
                FatControler.instance!=null && !FatControler.instance.NoesisHasKeyboard &&
                (Input.GetKey(KeyCode.LeftAlt)||Input.GetKey(KeyCode.RightAlt)))
            {
                try { RadarTools.MarkWorld(); }
                catch(Exception e){ Plugin.Log.LogError(e); }
            }
            if(input==null && !Input.GetKeyDown(KeyCode.T)) return;
            var d=Director.instance;
            var vm=MainViewModel.viewModelLoaded ? MainViewModel.Instance : null;
            if(d==null || d.MultiplayerGame || !d.SimRunning || vm==null || !vm.Show_InGame ||
                !vm.Show_InGameUI || vm.IsMapEditorMode || vm.Show_HUD_Briefing || vm.Show_HUD_IngameMenu ||
                vm.Show_HUD_MissionOver || vm.Show_HUD_LoadSaveRequester || vm.Show_HUD_Confirmation)
            { Close(); return; }
            if(input!=null || FatControler.instance.NoesisHasKeyboard ||
                !(Input.GetKey(KeyCode.LeftAlt)||Input.GetKey(KeyCode.RightAlt))) return;
            try { Open(vm); }
            catch(Exception e){ Close(); Plugin.Log.LogError(e); }
        }

        internal static Grid Layer(MainHUD hud)
        {
            if(ReferenceEquals(owner,hud) && overlay!=null) return overlay;
            if(hud==null) return null;
            var root=MainViewModel.Instance.GlobalUIRoot?.Content as Grid ?? hud.Content as Grid;
            if(root==null) return null;
            if(overlay!=null && overlay.Parent is Panel old) old.Children.Remove(overlay);
            var grid=new Grid();
            if(root is Grid layout)
            {
                Grid.SetColumnSpan(grid,Math.Max(1,layout.ColumnDefinitions.Count));
                Grid.SetRowSpan(grid,Math.Max(1,layout.RowDefinitions.Count));
            }
            root.Children.Add(grid);
            crown=plan=auto=null;
            owner=hud;
            return overlay=grid;
        }

        private static Button AddTool(Grid grid,string caption,int offset,Action action)
        {
            var button=new Button { Content=caption, Width=56, Height=26, FontSize=14,
                VerticalAlignment=VerticalAlignment.Top, HorizontalAlignment=HorizontalAlignment.Right,
                Margin=new Thickness(0,52,offset,0) };
            button.Click+=(sender,args)=> { args.Handled=true; action(); };
            grid.Children.Add(button);
            return button;
        }

        internal static void HideButtons()
        {
            if(auto!=null) auto.Visibility=Visibility.Collapsed;
            if(crown!=null) crown.Visibility=Visibility.Collapsed;
            if(plan!=null) plan.Visibility=Visibility.Collapsed;
        }

        internal static void Tools(MainViewModel vm,bool viewer)
        {
            var grid=Layer(vm.HUDRoot);
            if(grid==null) return;
            if(crown==null) crown=AddTool(grid,"♛ L",72,ObserverPanel.Toggle);
            if(plan==null)
            {
                plan=AddTool(grid,"AIV",12,Blueprint.Menu);
                plan.VerticalAlignment=VerticalAlignment.Bottom;
                plan.HorizontalAlignment=HorizontalAlignment.Left;
                plan.Margin=new Thickness(10,0,0,185);
            }
            if(auto==null) auto=AddTool(grid,"Auto",134,()=>Deliveries.Menu(current));
            auto.Visibility=!viewer && vm.Allies_SendGoodsViewVis && current!=null && current.IsVisible ? Visibility.Visible : Visibility.Collapsed;
            crown.Visibility=viewer ? Visibility.Visible : Visibility.Collapsed;
            plan.Visibility=Blueprint.Available ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void Open(MainViewModel vm)
        {
            var layer=Layer(vm.HUDRoot);
            if(layer==null || vm.HUDMPChatMessages==null || input!=null) return;
            input=new TextBox { MaxLength=160, Width=420, Height=34, FontSize=18,
                VerticalAlignment=VerticalAlignment.Top, HorizontalAlignment=HorizontalAlignment.Center,
                Margin=new Thickness(0,100,0,0), Foreground=new SolidColorBrush(Colors.White),
                Background=new SolidColorBrush(Noesis.Color.FromArgb(235,30,24,16)) };
            input.Loaded+=FocusOnLoad;
            input.KeyDown+=KeyDown;
            input.IsKeyboardFocusedChanged+=Focus;
            layer.Children.Add(input);
        }

        private static void FocusOnLoad(object sender, RoutedEventArgs args)
        {
            if(ReferenceEquals(input,sender)) input.Focus();
        }

        private static void Focus(object sender,DependencyPropertyChangedEventArgs e)
        {
            if((bool)e.NewValue) MainViewModel.Instance.SetNoesisKeyboardState(true);
            else Close();
        }

        private static void KeyDown(object sender,KeyEventArgs e)
        {
            if(input==null || (e.Key!=Key.Return && e.Key!=Key.Escape)) return;
            e.Handled=true;
            var text=input.Text.Trim();
            Close();
            if(e.Key==Key.Return && text.Length!=0 && Director.instance!=null && !Director.instance.MultiplayerGame)
            {
                int player=GameData.Instance.playerID;
                MainViewModel.Instance.HUDMPChatMessages.recieveIngameChat(
                    FatControler.locale=="dede" ? "Lokal" : "Local",player>=1 && player<=8 ? player : 1,text);
            }
        }

        private static void Close()
        {
            var box=input;
            if(box==null) return;
            input=null;
            box.Loaded-=FocusOnLoad;
            box.KeyDown-=KeyDown;
            box.IsKeyboardFocusedChanged-=Focus;
            if(box.IsKeyboardFocused) box.Keyboard.ClearFocus();
            overlay?.Children.Remove(box);
            if(MainViewModel.viewModelLoaded && MainViewModel.Instance!=null)
                MainViewModel.Instance.SetNoesisKeyboardState(false);
        }
    }
}
