// Vanilla HUD rows and tab from BugfixesAndQoL/src/Hud/ControlGroupOverlay.cs.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using APIShared;
using APIShared.Presentation;
using CrusaderDE;
using Noesis;
namespace VanillaQoL
{
    internal static class ControlGroupOverlay
    {
        private static readonly Row[] rows = new Row[10];
        private static readonly StackPanel[] columns = new StackPanel[2];
        private static MainViewModel main;
        private static HUD_ControlGroups source;
        private static Grid parent;
        static Button toggle,numbersButton;
        static readonly ControlGroupNumbers numbers=new ControlGroupNumbers();
        static bool showNumbers;
        internal static bool CanDrawNumbers=>showNumbers && main!=null && main.Show_InGameUI && ObserverPanel.Ready(main);
        static Border background;
        static bool enabled;
        static int mask;
        static Canvas placement;
        static float due;
        static readonly List<HudSlot> slots=new List<HudSlot>{new HudSlot(),new HudSlot()};
        private static string Text(string key) => SerpLocalization.Get("BugfixesAndQoL.Groups." + key);
        internal static void Reset(){Detach();enabled=showNumbers=false;due=0;}
        internal static void Tick()
        {
            if(main==null || due>UnityEngine.Time.unscaledTime)return;
            try{Refresh(main);}catch(Exception ex){Detach();Plugin.Log.LogError(ex);}
        }
        internal static void Refresh(MainViewModel view)
        {
            if(view?.HUDControlGroups==null || Blueprint.side==null)return;
            if(source!=view.HUDControlGroups || parent?.IsLoaded!=true)
            {
                Detach();
                if(!(VisualTreeHelper.GetParent(view.HUDControlGroups) is Grid host))return;
                Attach(view,host,Blueprint.side);
            }
            if(!enabled && !showNumbers)due=float.PositiveInfinity;
            toggle.Visibility=main.Show_HUD_ControlGroups?Visibility.Visible:Visibility.Collapsed;
            numbersButton.Visibility=toggle.Visibility;
            if((!enabled && !showNumbers) || !main.Show_InGameUI || !main.Show_InGame || GameData.Instance?.lastGameState==null)
            {placement.Visibility=Visibility.Collapsed;return;}
            if(UnityEngine.Time.unscaledTime<due)return;
            due=UnityEngine.Time.unscaledTime+.2f;
            if(showNumbers)numbers.Refresh();
            if(!enabled)return;
            if(!main.Show_HUD_ControlGroups)source.Update();
            int occupied=0;
            for(int i=0;i<rows.Length;i++)if(rows[i].Refresh())occupied|=1<<i;
            if(mask!=occupied)Reflow(occupied);
            placement.Visibility=Visibility.Visible;
            var popup=slots[0];var group=slots[1];
            float height=main.Show_HUD_Objectives?main.HUDObjectives?.RefRoot?.Height??0:
                main.Show_HUD_Goods?(main.HUDGoods?.FindName("LayoutRoot") as FrameworkElement)?.Height??0:0;
            popup.Eligible=height>0;popup.Opened=1;popup.Resize(1,height);
            group.Eligible=occupied!=0;group.Opened=2;
            group.Resize(background.ActualWidth,background.ActualHeight);
            HudStackLayout.Arrange(slots,placement.ActualWidth,placement.ActualHeight,
                HudExtrasButtonLayout.BaseBottom(main.Show_HUD_Extras_Button_Freebuild || main.Show_HUD_Extras_Button_Objectves)+Blueprint.side.ActualHeight);
            Canvas.SetLeft(background,group.Left);Canvas.SetBottom(background,group.Bottom);
            background.Opacity=group.Visible?1:0;
        }
        private static void Reflow(int occupied)
        {
            mask = occupied;
            foreach (var column in columns) column.Children.Clear();
            int n = 0;
            for (int i = 0; i < rows.Length; i++)
                if ((mask & (1 << i)) != 0) columns[n++ / 5].Children.Add(rows[i].Line);
            background.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private static void OnHud(object sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(main.Show_HUD_ControlGroups) ||
                args.PropertyName == nameof(main.Show_InGameUI) || args.PropertyName == nameof(main.Show_InGame))
                due=0;
        }

        private static void OnUnload(object sender, RoutedEventArgs args) => due=0;
        private static void Attach(MainViewModel view, Grid host, Grid anchor)
        {
            main = view; source = view.HUDControlGroups; parent = host;
            var body = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < columns.Length; i++) body.Children.Add(columns[i] = new StackPanel());
            for (int i = 0; i < rows.Length; i++) rows[i] = new Row((i + 1) % rows.Length);
            background = new Border
            {
                IsHitTestVisible = false, Visibility = Visibility.Collapsed, Child = body,
                Background = new SolidColorBrush(Color.FromRgb(96, 96, 96)) { Opacity = .5f },
                Padding = new Thickness(3, 1, 2, 1), CornerRadius = new CornerRadius(5)
            };
            placement=new Canvas{IsHitTestVisible=false};
            placement.Children.Add(background);
            ((Grid)((Grid)anchor.Parent).Parent).Children.Add(placement);
            // HUD_Troops reserves the entire rightmost cell in every row for Delete.
            // Anchor the tab just outside the right edge, within the minimap-side margin.
            toggle = CreateButton("M 4,0 L 14,0 14,2 12,2 12,8 16,11 16,12 10,12 9,18 8,12 2,12 2,11 6,8 6,2 4,2 Z", 0);
            numbersButton=CreateButton("F1 M 5,1 L 7,1 5,17 3,17 Z M 11,1 L 13,1 11,17 9,17 Z M 1,5 H 16 V 7 H 1 Z M 0,11 H 15 V 13 H 0 Z",30);
            numbersButton.Click+=ToggleNumbers;
            parent.Children.Add(numbersButton);
            toggle.Click += Toggle;
            parent.Children.Add(toggle);
            parent.Unloaded += OnUnload;
            main.PropertyChanged += OnHud;
            UpdateButton();
        }

        private static Button CreateButton(string path, float offset)
        {
            var margin = source.Margin;
            var button = (Button)GUI.ParseXaml(@"<Button xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Width='28' Height='26'
                HorizontalAlignment='Right' VerticalAlignment='Bottom' Visibility='Collapsed'>
                <Button.Template><ControlTemplate TargetType='{x:Type Button}'>
                 <Border CornerRadius='2' Background='#FFCBAB72' BorderBrush='#FF513719' BorderThickness='2'>
                  <Border BorderBrush='#FFE9D49E' BorderThickness='1'>
                   <Path Fill='{TemplateBinding Foreground}' HorizontalAlignment='Center' VerticalAlignment='Center'
                    Data='" + path + @"'/>
                  </Border>
                 </Border>
                </ControlTemplate></Button.Template></Button>");
            button.Margin = new Thickness(margin.Left, margin.Top, margin.Right - button.Width - 2,
                margin.Bottom + source.Height - button.Height - 8 - offset);
            return button;
        }

        private static void ToggleNumbers(object sender,RoutedEventArgs args)
        {
            args.Handled=true;
            showNumbers=!showNumbers;
            if(!showNumbers)numbers.Clear();
            UpdateButton();
            due=0;
        }
        private static void Toggle(object sender, RoutedEventArgs args)
        {
            args.Handled = true;
            enabled = !enabled;
            if (!enabled) placement.Visibility=Visibility.Collapsed;
            UpdateButton();
            due=0;
        }

        private static void UpdateButton()
        {
            if (toggle == null) return;
            StyleButton(numbersButton,showNumbers,showNumbers?"HideNumbers":"ShowNumbers");
            StyleButton(toggle,enabled,enabled?"Hide":"Show");
        }
        private static void StyleButton(Button button, bool active, string key)
        {
            button.Foreground = new SolidColorBrush(active ? Color.FromRgb(44, 104, 22) : Color.FromRgb(67, 45, 28));
            ToolTipService.SetShowDuration(button, Shared.MenuToolTip.Duration);
            ToolTipService.SetToolTip(button, Shared.MenuToolTip.Create(Text(key)));
        }

        internal static void Detach()
        {
            if (main == null) return;
            numbers.Clear();
            if(numbersButton!=null){numbersButton.Click-=ToggleNumbers;parent.Children.Remove(numbersButton);numbersButton=null;}
            main.PropertyChanged -= OnHud;
            parent.Unloaded -= OnUnload;
            if (toggle != null) { toggle.Click -= Toggle; parent.Children.Remove(toggle); }
            if(placement?.Parent is Panel host)host.Children.Remove(placement);
            placement=null;

            main = null; source = null; parent = null; toggle = null; background = null;
            mask = 0; due = 0;
            Array.Clear(rows, 0, rows.Length);
            Array.Clear(columns, 0, columns.Length);
        }

        private static TextBlock Label(string text) => new TextBlock
        {
            Text = text, FontSize = 16, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(255, 246, 209)),
            Effect = new DropShadowEffect { ShadowDepth = 1, BlurRadius = 1, Color = Color.FromRgb(0, 0, 0) },
            TextAlignment = TextAlignment.Center
        };

        // The frame follows the image aspect ratio. Only the outer stack grows
        // when the measured count is wider than its icon.
        private static StackPanel TroopCell(Image icon, TextBlock count)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 2, 0) };
            icon.Height = 38;
            icon.MaxWidth = 56;
            icon.Stretch = Stretch.Uniform;
            cell.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(245, 185, 175, 149)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(80, 62, 39)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2), Child = icon
            });
            count.HorizontalAlignment = HorizontalAlignment.Center;
            count.Margin = new Thickness(0, -2, 0, 0);
            cell.Children.Add(count);
            return cell;
        }

        // Bind once to the same named slots that HUD_ControlGroups.populate writes.
        private sealed class Row
        {
            internal readonly StackPanel Line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 0) };
            private readonly StackPanel[] cells = new StackPanel[4];
            private readonly Image[] sprites = new Image[4], icons = new Image[4];
            private readonly TextBlock[] counts = new TextBlock[5], labels = new TextBlock[5];
            internal Row(int number)
            {
                string prefix = "CG" + number + "_Troop";
                var badge = Label(number.ToString());
                badge.Foreground = new SolidColorBrush(Color.FromRgb(42, 29, 13));
                badge.Effect = null;
                Line.Children.Add(new Border
                {
                    Width = 19, Height = 20, Margin = new Thickness(0, 0, 2, 0),
                    CornerRadius = new CornerRadius(2), Child = badge,
                    Background = new SolidColorBrush(Color.FromRgb(232, 202, 144)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(80, 62, 39)),
                    BorderThickness = new Thickness(1)
                });
                for (int i = 0; i < icons.Length; i++)
                {
                    sprites[i] = (Image)source.FindName(prefix + "Image" + (i + 1));
                    counts[i] = (TextBlock)source.FindName(prefix + "Count" + (i + 1));
                    icons[i] = new Image();
                    labels[i] = Label("");
                    Line.Children.Add(cells[i] = TroopCell(icons[i], labels[i]));
                }
                counts[4] = (TextBlock)source.FindName(prefix + "Remainder");
                Line.Children.Add(labels[4] = Label(""));
            }

            internal bool Refresh()
            {
                bool occupied = false;
                for (int i = 0; i < counts.Length; i++)
                {
                    bool show = counts[i].Visibility == Visibility.Visible;
                    occupied |= show;
                    var visibility = show ? Visibility.Visible : Visibility.Collapsed;
                    FrameworkElement item = i < cells.Length ? (FrameworkElement)cells[i] : labels[i];
                    if (item.Visibility != visibility) item.Visibility = visibility;
                    if (show && labels[i].Text != counts[i].Text) labels[i].Text = counts[i].Text;
                    if (i == icons.Length) continue;
                    if (show && icons[i].Source != sprites[i].Source) icons[i].Source = sprites[i].Source;
                }
                return occupied;
            }
        }
    }
}

