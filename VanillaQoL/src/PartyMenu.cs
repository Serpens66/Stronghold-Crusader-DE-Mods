using System;
using CrusaderDE;
using Noesis;
using UnityEngine;
using Color=Noesis.Color;

namespace VanillaQoL
{
    internal static class PartyMenu
    {
        private static Border window;
        private static Grid parent;
        private static StackPanel contents;
        private static Action draw;
        private static int shield=-1;
        internal static bool Open => draw!=null;
        internal static bool Blocks => Open || Time.frameCount==shield;
        internal static string T(string de,string en) => FatControler.locale=="dede"?de:en;
        internal static void Close()
        {
            if(!Open) return;
            shield=Time.frameCount;
            draw=null;
            window.Visibility=Visibility.Collapsed;
        }
        internal static void Tick()
        {
            if(!Open) return;
            if(!MainViewModel.viewModelLoaded || !ObserverPanel.Ready(MainViewModel.Instance) ||
                !MainViewModel.Instance.Show_InGameUI || UnityEngine.Input.GetKeyDown(KeyCode.Escape) ||
                UnityEngine.Input.GetMouseButtonDown(1) && shield!=Time.frameCount) Close();
        }
        internal static void Show(Action build)
        {
            var grid=LocalHud.Layer(MainViewModel.Instance.HUDRoot);
            if(grid==null) return;
            if(window==null || !ReferenceEquals(grid,parent))
            {
                parent=grid;
                contents=new StackPanel();
                window=new Border {Width=320,Padding=new Thickness(10),Child=contents,
                    Background=new SolidColorBrush(Color.FromArgb(248,44,32,22)),
                    BorderBrush=new SolidColorBrush(Color.FromArgb(255,201,158,92)),BorderThickness=new Thickness(2),
                    VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
                grid.Children.Add(window);
                Noesis.Panel.SetZIndex(window,200);
            }
            shield=Time.frameCount;
            draw=build;
            Refresh();
        }
        internal static void Refresh()
        {
            if(!Open) return;
            contents.Children.Clear();
            window.Visibility=Visibility.Visible;
            draw();
            if(Open) Item(T("Schließen","Close")+"   Esc",Close);
        }
        internal static void Title(string text)
        {
            contents.Children.Add(new TextBlock{Text=text,FontSize=16,Foreground=new SolidColorBrush(Colors.White),
                Margin=new Thickness(3),TextWrapping=TextWrapping.Wrap});
        }
        internal static void Item(string text,Action click)
        {
            var button=new Button{Content=text,Height=27,Margin=new Thickness(1),FontSize=14};
            button.Click+=(sender,args)=>{
                args.Handled=true;
                if(!Open) return;
                try { click(); }
                catch(Exception e){Close();Plugin.Log.LogError(e);}
            };
            contents.Children.Add(button);
        }
    }
}
