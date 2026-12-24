using System;
using System.ComponentModel;
using System.Threading;
using APIShared;
using APIShared.Presentation;
using BepInEx.Logging;
using CrusaderDE;
using Noesis;
using SHCDESE.API;

namespace BugfixesAndQoL
{
    // Recreate visuals for each HUD. Both choices survive until the game exits.
    internal static class ControlGroupOverlay
    {
        private const string Owner = BugfixesAndQoLPlugin.PluginGuid;
        private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);
        private static readonly Row[] rows = new Row[10];
        private static readonly StackPanel[] columns = new StackPanel[2];
        private static BugfixesAndQoLViewModel settings;
        private static MainViewModel main;
        private static HUD_ControlGroups source;
        private static Grid parent;
        private static Button toggle, numbersButton;
        private static bool showNumbers;
        private static ControlGroupNumbers numbers;
        internal static bool CanDrawNumbers => showNumbers && main != null && main.Show_InGame && main.Show_InGameUI &&
            !main.Show_HUD_IngameMenu && !main.Show_HUD_Briefing && !main.Show_HUD_MissionOver &&
            attachedSession != 0 && attachedSession == Interlocked.Read(ref session);
        private static Border background;
        private static HudOverlay placement;
        private static IUiFrameWorkRegistration work;
        private static bool enabled;
        private static long session;
        private static int mask;
        private static string Text(string key) => SerpLocalization.Get("BugfixesAndQoL.Groups." + key);

        internal static void Start(BugfixesAndQoLViewModel preferences, ManualLogSource log)
        {
            settings = preferences;
            ApiShared.ForMod(Owner).WhenReady(client =>
            {
                if (!client.Ui.TryRegisterBeforeRender("control-groups/update", Refresh, out work, out string reason))
                { log.LogError(reason); return; }
                placement = HudOverlay.Register(Owner, "control-groups", 200, () => Text("Title"), OnLayout);
                if (!client.TryGetMissionLifecycle(out var lifecycle, out var diagnostic) ||
                    !lifecycle.TryRegisterObserver("control-groups/lifecycle", start =>
                    {
                        Interlocked.Exchange(ref session, start.Context.SessionId);
                        work.Request();
                    }, end =>
                    {
                        Interlocked.Exchange(ref session, 0);
                        work.Request();
                    }, null, out diagnostic)) log.LogError(diagnostic.Reason);
                settings.PropertyChanged += OnSetting;
                try
                {
                    if (client.TryGetUnitHudPresentation(out var capability, out var failure))
                        numbers = new ControlGroupNumbers(client, capability);
                    else log.LogError(failure.Reason);
                }
                catch (Exception ex) { log.LogError("Control group numbers unavailable: " + ex); }
            });
        }

        private static void OnSetting(object sender, PropertyChangedEventArgs args)
        {
            if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(settings.EnableClientFeatures)
                || args.PropertyName == nameof(settings.EnableControlGroupOverlay)) work.Request();
        }

        private static void OnLayout(HudOverlayState state)
        {
            if (state != HudOverlayState.Closed) return;
            enabled = false;
            UpdateButton();
        }

        private static void Refresh()
        {
            long current = Interlocked.Read(ref session);
            if (current == 0 || !settings.EnableClientFeatures || !settings.EnableControlGroupOverlay)
            { Detach(); return; }
            var view = MainViewModel.viewModelLoaded ? MainViewModel.Instance : null;
            if (view?.HUDmain == null || view.HUDControlGroups == null)
            { Detach(); work.RequestAfter(Interval); return; }
            if (source != view.HUDControlGroups || attachedSession != current || parent?.IsLoaded != true)
            {
                Detach();
                if (!(VisualTreeHelper.GetParent(view.HUDControlGroups) is Grid host) ||
                    !(GameXAMLManagerAPI.Instance.FindGlobalElement("APISharedHudExtrasButtonsHost") is Grid anchor))
                { work.RequestAfter(Interval); return; }
                Attach(view, host, anchor);
                attachedSession = current;
            }
            toggle.Visibility = main.Show_HUD_ControlGroups ? Visibility.Visible : Visibility.Collapsed;
            if (numbersButton != null) numbersButton.Visibility = toggle.Visibility;
            if (!main.Show_InGameUI || !main.Show_InGame || (!enabled && !showNumbers))
            { numbers?.Clear(); return; }

            // There is no change event for casualties or group edits. Use the existing
            // managed row presenter, including registered HUD categories, at bounded demand.
            work.RequestAfter(Interval);
            if (GameData.Instance?.lastGameState == null) return;
            if (showNumbers) numbers.Refresh();
            if (!enabled) return;
            if (!main.Show_HUD_ControlGroups) source.Update();
            int occupied = 0;
            for (int i = 0; i < rows.Length; i++)
                if (rows[i].Refresh()) occupied |= 1 << i;
            if (mask != occupied) Reflow(occupied);
            if (!placement.IsOpen) placement.Show(occupied == 0);
        }

        private static long attachedSession;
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
                work.Request();
        }

        private static void OnUnload(object sender, RoutedEventArgs args) => work.Request();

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
            placement.Attach(anchor, background).IsHitTestVisible = false;
            // HUD_Troops reserves the entire rightmost cell in every row for Delete.
            // Anchor the tab just outside the right edge, within the minimap-side margin.
            toggle = CreateButton("M 4,0 L 14,0 14,2 12,2 12,8 16,11 16,12 10,12 9,18 8,12 2,12 2,11 6,8 6,2 4,2 Z", 0);
            if (numbers != null)
            {
                numbersButton = CreateButton("F1 M 5,1 L 7,1 5,17 3,17 Z M 11,1 L 13,1 11,17 9,17 Z M 1,5 H 16 V 7 H 1 Z M 0,11 H 15 V 13 H 0 Z", 30);
                numbersButton.Click += ToggleNumbers;
                parent.Children.Add(numbersButton);
            }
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

        private static void ToggleNumbers(object sender, RoutedEventArgs args)
        {
            args.Handled = true;
            showNumbers = !showNumbers;
            if (!showNumbers) numbers.Clear();
            UpdateButton();
            work.Request();
        }

        private static void Toggle(object sender, RoutedEventArgs args)
        {
            args.Handled = true;
            enabled = !enabled;
            if (!enabled) placement.Hide();
            UpdateButton();
            work.Request();
        }

        private static void UpdateButton()
        {
            if (toggle == null) return;
            StyleButton(toggle, enabled, enabled ? "Hide" : "Show");
            if (numbersButton != null) StyleButton(numbersButton, showNumbers, showNumbers ? "HideNumbers" : "ShowNumbers");
        }

        private static void StyleButton(Button button, bool active, string key)
        {
            button.Foreground = new SolidColorBrush(active ? Color.FromRgb(44, 104, 22) : Color.FromRgb(67, 45, 28));
            ToolTipService.SetShowDuration(button, Shared.MenuToolTip.Duration);
            ToolTipService.SetToolTip(button, Shared.MenuToolTip.Create(Text(key)));
        }

        private static void Detach()
        {
            if (main == null) return;
            main.PropertyChanged -= OnHud;
            parent.Unloaded -= OnUnload;
            if (toggle != null) { toggle.Click -= Toggle; parent.Children.Remove(toggle); }
            if (numbersButton != null)
            {
                numbersButton.Click -= ToggleNumbers;
                parent.Children.Remove(numbersButton);
                numbersButton = null;
            }
            numbers?.Clear();
            placement.Detach();
            main = null; source = null; parent = null; toggle = null; background = null;
            mask = 0; attachedSession = 0;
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
