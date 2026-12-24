using System;
using System.Collections.Generic;
using System.Diagnostics;
using CrusaderDE;
using Noesis;
using Shared;
using UnityEngine;
using Color = Noesis.Color;
using Grid = Noesis.Grid;
using Object = UnityEngine.Object;

namespace BugfixesAndQoL.MapPings
{
    internal sealed class PingView
    {
        private const double Lifetime = 10;
        private readonly PingRuntime runtime;
        private readonly List<Marker> markers = new List<Marker>();
        private SolidColorBrush gold, light;
        private Canvas world, minimap, radarInput;
        private Border instruction;
        private Button local, chat, allies, minimapButton;
        private MainHUD minimapButtonHud;
        private FrameworkElement chatPanel, alliesPanel;
        private AudioSource audio;
        private AudioClip clip;
        private bool soundError;

        internal PingView(PingRuntime runtime) => this.runtime = runtime;

        internal bool MinimapButtonUnderPointer
        {
            get
            {
                if (minimapButton?.IsVisible != true) return false;
                Vector3 pointer = Input.mousePosition;
                Point localPoint = minimapButton.PointFromScreen(new Point(pointer.x, Screen.height - pointer.y));
                return localPoint.X >= 0 && localPoint.X < minimapButton.ActualWidth &&
                    localPoint.Y >= 0 && localPoint.Y < minimapButton.ActualHeight;
            }
        }

        internal void Add(int x, int y, int player)
        {
            long now = Stopwatch.GetTimestamp();
            EnsureBrushes();
            markers.Add(new Marker(x, y, now, PlayerBrush(player)));
            try { PlaySound(); }
            catch (Exception error)
            {
                if (!soundError) { soundError = true; runtime.Error("PING_AUDIO " + error); }
            }
        }

        internal void Render(MainViewModel main, bool multiplayer, bool armed, bool localPanel, bool modal)
        {
            long now = Stopwatch.GetTimestamp();
            for (int i = markers.Count - 1; i >= 0; i--)
                if (Age(markers[i], now) >= Lifetime) RemoveAt(i);

            if (main.HUDRoot?.Content is Panel hud)
            {
                EnsureHud(hud);
                local.Visibility = localPanel ? Visibility.Visible : Visibility.Collapsed;
            }
            if (main.HUDRoot != null && VisualTreeHelper.GetParent(main.HUDRoot) is Grid mainHud &&
                VisualTreeHelper.GetParent(mainHud) is Grid viewport)
            {
                EnsureWorld(viewport);
                instruction.Visibility = armed ? Visibility.Visible : Visibility.Collapsed;
                if (armed && instruction.Child is TextBlock hint)
                {
                    string message = TargetInstruction();
                    if (hint.Text != message) hint.Text = message;
                }
                world.Visibility = modal ? Visibility.Collapsed : Visibility.Visible;
            }
            // The chat surface can also be opened in a local skirmish.
            if (main.MPChatVisible) EnsureChat(main.HUDMPChatPanel);
            if (!multiplayer && main.AlliesPanelVisible)
            {
                EnsureAllies(main.HUDAlliesPanel);
                if (allies != null)
                    allies.Visibility = main.Allies_MainViewVis || main.Allies_NoAlliesViewVis
                        ? Visibility.Visible : Visibility.Collapsed;
            }

            Image radarImage = RadarImage(main);
            Panel radarHost = radarImage == null ? null : VisualTreeHelper.GetParent(radarImage) as Panel;
            bool radarVisible = !modal && radarHost != null;
            UpdateMinimapButton(main.HUDRoot, radarVisible && !main.MPChatVisible && !main.AlliesPanelVisible);
            if (radarVisible && (armed || markers.Count != 0)) EnsureMinimap(radarImage, radarHost);
            if (radarInput != null) radarInput.Visibility = radarVisible && armed ? Visibility.Visible : Visibility.Collapsed;
            bool radarReady = RadarCapture.TryGet(out var projection) && radarVisible &&
                minimap != null && minimap.Width > 0 && minimap.Height > 0 && markers.Count != 0;
            if (minimap != null) minimap.Visibility = radarReady ? Visibility.Visible : Visibility.Collapsed;
            if (markers.Count == 0) return;

            Camera camera = Camera.main;
            foreach (Marker marker in markers)
            {
                double age = Age(marker, now);
                double fade = Math.Min(1, Lifetime - age);
                if (!modal && world != null)
                    DrawWorld(marker, camera, age, fade);
                if (radarReady)
                    DrawRadar(marker, projection, age, fade);
            }
        }

        private void EnsureHud(Panel hud)
        {
            if (local != null && ReferenceEquals(local.Parent, hud)) return;
            Remove(local);
            local = ButtonFor(hud, false, 150);
            local.HorizontalAlignment = HorizontalAlignment.Center;
            local.VerticalAlignment = VerticalAlignment.Top;
            local.Margin = new Thickness(0, 60, 0, 0);
            hud.Children.Add(local);
        }

        private void EnsureWorld(Grid viewport)
        {
            if (world != null && ReferenceEquals(world.Parent, viewport)) return;
            EnsureBrushes();
            Remove(world);
            Remove(instruction);
            world = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            SpanViewport(viewport, world);
            foreach (Marker marker in markers) marker.AttachWorld(world);
            instruction = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(225, 22, 18, 12)),
                BorderBrush = gold,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 6, 12, 6),
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 60, 0, 0),
                Child = new TextBlock { Foreground = light, FontSize = 17 }
            };
            SpanViewport(viewport, instruction);
        }

        private static void SpanViewport(Grid viewport, FrameworkElement element)
        {
            Grid.SetRowSpan(element, Math.Max(1, viewport.RowDefinitions.Count));
            Grid.SetColumnSpan(element, Math.Max(1, viewport.ColumnDefinitions.Count));
            viewport.Children.Add(element);
        }

        private void EnsureBrushes()
        {
            if (gold != null) return;
            gold = new SolidColorBrush(Color.FromArgb(255, 255, 216, 92));
            light = new SolidColorBrush(Color.FromArgb(255, 255, 249, 216));
        }

        private void EnsureChat(HUD_MPChatPanel panel)
        {
            if (panel == null || ReferenceEquals(panel, chatPanel)) return;
            if (!(panel.FindName("MPChatSend") is Button send) || !(VisualTreeHelper.GetParent(send) is Panel host)) return;
            Remove(chat);
            chat = ButtonFor(host, true, 150);
            chat.HorizontalAlignment = send.HorizontalAlignment;
            chat.VerticalAlignment = send.VerticalAlignment;
            var margin = send.Margin;
            chat.Margin = new Thickness(margin.Left, margin.Top, margin.Right + send.Width + 10, margin.Bottom);
            host.Children.Add(chat);
            chatPanel = panel;
            runtime.Info("PING_CHAT_BUTTON_ATTACHED");
        }

        private void EnsureAllies(HUD_AlliesPanel panel)
        {
            if (panel == null || ReferenceEquals(panel, alliesPanel)) return;
            if (!(panel.FindName("LayoutRoot") is Panel host)) return;
            Remove(allies);
            allies = ButtonFor(host, false, 150);
            allies.HorizontalAlignment = HorizontalAlignment.Center;
            allies.VerticalAlignment = VerticalAlignment.Bottom;
            allies.Margin = new Thickness(0, 0, 0, 15);
            host.Children.Add(allies);
            alliesPanel = panel;
        }

        private Button ButtonFor(FrameworkElement resources, bool fromChat, float width)
        {
            string label = SerpLocalization.Get("BugfixesAndQoL.PlaceMapPing");
            var button = new Button { Width = width, Content = label, Focusable = false };
            if (resources.TryFindResource("BTN_SH_GlowS") is Style style)
            {
                button.Style = style;
                PropEx.SetTextCentre(button, label);
            }
            button.Click += (_, __) => runtime.Arm(fromChat);
            return button;
        }

        private void UpdateMinimapButton(MainHUD hud, bool visible)
        {
            if (!ReferenceEquals(minimapButtonHud, hud))
            {
                DetachMinimapButton();
                minimapButtonHud = hud;
                minimapButton = hud?.FindName("SerpSendMapPing") as Button;
                if (minimapButton != null)
                {
                    string title = SerpLocalization.Get("BugfixesAndQoL.SendMapPing");
                    string help = SerpLocalization.Get("BugfixesAndQoL.SendMapPingHelp");
                    minimapButton.ToolTip = MenuToolTip.Create(title + "\n" + help);
                    ToolTipService.SetShowDuration(minimapButton, MenuToolTip.Duration);
                    minimapButton.Click += OnMinimapButtonClick;
                }
            }
            if (minimapButton != null)
            {
                var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (minimapButton.Visibility != visibility) minimapButton.Visibility = visibility;
            }
        }

        private void OnMinimapButtonClick(object sender, RoutedEventArgs args)
        {
            args.Handled = true;
            runtime.ArmFromMinimap();
        }

        private void DetachMinimapButton()
        {
            if (minimapButton != null)
            {
                minimapButton.Click -= OnMinimapButtonClick;
                minimapButton.Visibility = Visibility.Collapsed;
                minimapButton.ToolTip = null;
            }
            minimapButton = null;
            minimapButtonHud = null;
        }

        private void EnsureMinimap(Image image, Panel host)
        {
            if (minimap == null || !ReferenceEquals(minimap.Parent, host))
            {
                Remove(minimap);
                Remove(radarInput);
                minimap = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
                // This sibling receives the Noesis hit while aiming. The normal
                // Image/MediaElement drag handlers do not receive that gesture.
                radarInput = new Canvas { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
                int imageIndex = host.Children.IndexOf(image);
                host.Children.Insert(imageIndex + 1, minimap);
                host.Children.Add(radarInput);
                foreach (Marker marker in markers) marker.AttachRadar(minimap);
            }
            AlignWithImage(minimap, image);
            AlignWithImage(radarInput, image);
        }

        private static void AlignWithImage(Canvas canvas, Image image)
        {
            canvas.HorizontalAlignment = image.HorizontalAlignment;
            canvas.VerticalAlignment = image.VerticalAlignment;
            canvas.Width = image.ActualWidth;
            canvas.Height = image.ActualHeight;
            canvas.Margin = image.Margin;
            canvas.RenderTransform = image.RenderTransform;
            canvas.RenderTransformOrigin = image.RenderTransformOrigin;
        }

        private static Image RadarImage(MainViewModel main)
        {
            var image = main?.HUDRoot?.RefRadarMapImage;
            if (image == null || !main.RadarLoaded || !image.IsVisible) return null;

            var media = main.HUDRoot.RefRadarME;
            // The notification player starts at opacity 1. Only live Vanilla playback covers the radar.
            if (media != null && media.IsVisible && media.Opacity > 0 &&
                SFXManager.instance?.binkIsPlaying == true && !string.IsNullOrEmpty(media.Source?.OriginalString))
                return null;
            return image;
        }

        internal static bool TryRadarPointer(MainViewModel main, Vector3 pointer, out PingPoint uv)
        {
            uv = default;
            Image image = RadarImage(main);
            if (image == null || image.ActualWidth <= 0 || image.ActualHeight <= 0) return false;
            Point location = image.PointFromScreen(new Point(pointer.x, Screen.height - pointer.y));
            uv = new PingPoint(location.X / image.ActualWidth, location.Y / image.ActualHeight);
            return uv.X >= 0 && uv.X < 1 && uv.Y >= 0 && uv.Y < 1;
        }

        private static SolidColorBrush PlayerBrush(int player)
        {
            // Same material-palette remap as Vanilla's in-game chat labels.
            if (player > 0 && player < HUD_MPChatMessages.MPTeamColours.Length)
            {
                int slot = SpriteMapping.RemapMPLoadedColour(player);
                if ((uint)slot < SpriteMapping.remapColours.Length)
                {
                    int colour = SpriteMapping.remapColours[slot];
                    if (colour > 0 && colour < HUD_MPChatMessages.MPTeamColours.Length)
                        return new SolidColorBrush(HUD_MPChatMessages.MPTeamColours[colour]);
                }
            }
            return new SolidColorBrush(Color.FromArgb(255, 255, 216, 92));
        }

        private void DrawWorld(Marker marker, Camera camera, double age, double fade)
        {
            if (marker.World.Core.Parent == null) marker.AttachWorld(world);
            if (camera == null || TilemapManager.instance == null ||
                !PingRuntime.TryTile(marker.X, marker.Y, out int x, out int y, out GameMapTile tile))
            {
                marker.World.Hide();
                return;
            }
            float worldX = 0, worldY = 0;
            TilemapManager.instance.translateTileToScreenCoords(x, y, 1, ref worldX, ref worldY);
            Vector3 pixel = camera.WorldToScreenPoint(new Vector3(worldX, worldY + tile.testHeight, 0));
            if (pixel.z <= 0 || pixel.x < 0 || pixel.x >= Screen.width || pixel.y < 0 || pixel.y >= Screen.height)
            {
                marker.World.Hide();
                return;
            }
            Point point = world.PointFromScreen(new Point(pixel.x, Screen.height - pixel.y));
            marker.World.Draw(point.X, point.Y, 14, age, fade);
        }

        private void DrawRadar(Marker marker, RadarProjection projection, double age, double fade)
        {
            if (marker.Radar.Core.Parent == null) marker.AttachRadar(minimap);
            PingPoint uv = projection.Normalized(marker.X, marker.Y);
            double width = minimap.Width, height = minimap.Height;
            var center = new PingPoint(uv.X * width, uv.Y * height);
            double edgeOpacity = RadarProjection.EdgeOpacity(center, width, height);
            marker.Radar.Draw(center.X, center.Y, 6, age, fade);
            PingPoint edge = RadarProjection.Edge(center, width, height);
            double glow = fade * edgeOpacity * (0.55 + 0.45 * Math.Cos(age * Math.PI * 2 / 1.2));
            Circle(marker.EdgeGlow, edge.X, edge.Y, 20, glow * 0.32);
            Circle(marker.EdgeCore, edge.X, edge.Y, 9, glow);
        }

        private static void Circle(Ellipse shape, double x, double y, double diameter, double opacity)
        {
            shape.Width = shape.Height = (float)diameter;
            Canvas.SetLeft(shape, (float)(x - diameter / 2));
            Canvas.SetTop(shape, (float)(y - diameter / 2));
            shape.Opacity = (float)opacity;
        }

        private void PlaySound()
        {
            float volume = Mathf.Clamp01(ConfigSettings.Settings_SFXVolume * MyAudioManager.GetMasterVolume());
            if (volume <= 0) return;
            if (clip == null)
                clip = CreateHornExcerpt();
            if (audio == null)
            {
                var sound = new GameObject("BugfixesAndQoL map ping audio");
                audio = sound.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 0;
            }
            audio.PlayOneShot(clip, volume);
        }

        private static AudioClip CreateHornExcerpt()
        {
            const double duration = 1.512;
            const double fadeDuration = 0.050;
            var source = UnityEngine.Resources.Load<AudioClip>("fx/battlehorn");
            if (source == null)
                throw new InvalidOperationException("The game's battlehorn audio clip is missing.");

            int frames = (int)Math.Round(source.frequency * duration);
            int fadeFrames = (int)Math.Round(source.frequency * fadeDuration);
            int channels = source.channels;
            if (channels <= 0 || frames > source.samples || fadeFrames < 2)
                throw new InvalidOperationException("The battlehorn clip is too short or has an invalid sample format.");

            var samples = new float[frames * channels];
            if (!source.GetData(samples, 0))
                throw new InvalidOperationException("The battlehorn samples are unavailable.");

            for (int frame = 0; frame < fadeFrames; frame++)
            {
                float gain = (float)(0.5 + 0.5 * Math.Cos(Math.PI * frame / (fadeFrames - 1)));
                int offset = (frames - fadeFrames + frame) * channels;
                for (int channel = 0; channel < channels; channel++)
                    samples[offset + channel] *= gain;
            }

            var excerpt = AudioClip.Create("Map ping battlehorn", frames, channels, source.frequency, false);
            if (excerpt.SetData(samples, 0)) return excerpt;
            Object.Destroy(excerpt);
            throw new InvalidOperationException("The battlehorn excerpt could not be initialized.");
        }

        private static string TargetInstruction() => SerpLocalization.Get(ConfigSettings.Settings_SH1RTSControls
            ? "BugfixesAndQoL.MapPingTargetClassic" : "BugfixesAndQoL.MapPingTargetModern");

        private static double Age(Marker marker, long now) => (now - marker.Start) / (double)Stopwatch.Frequency;

        private static void Remove(FrameworkElement element)
        {
            if (element?.Parent is Panel host) host.Children.Remove(element);
        }

        private void RemoveAt(int index)
        {
            markers[index].Detach();
            markers.RemoveAt(index);
        }

        internal void Clear()
        {
            DetachMinimapButton();
            for (int i = markers.Count - 1; i >= 0; i--) RemoveAt(i);
            Remove(world); Remove(minimap); Remove(radarInput); Remove(instruction); Remove(local); Remove(chat); Remove(allies);
            world = minimap = radarInput = null;
            local = chat = allies = null;
            instruction = null;
            chatPanel = alliesPanel = null;
            if (audio != null) Object.Destroy(audio.gameObject);
            if (clip != null) Object.Destroy(clip);
            audio = null;
            clip = null;
        }

        private sealed class Marker
        {
            internal readonly int X, Y;
            internal readonly long Start;
            internal readonly Pulse World, Radar;
            internal readonly Ellipse EdgeGlow, EdgeCore;

            internal Marker(int x, int y, long start, Brush player)
            {
                X = x; Y = y; Start = start;
                World = new Pulse(player, expansionScale: 3, strokeScale: 2);
                Radar = new Pulse(player, expansionScale: 1, strokeScale: 1);
                EdgeGlow = Dot(player, player);
                EdgeCore = Dot(player, Brushes.Black);
            }

            internal void AttachWorld(Canvas host) => World.Attach(host);
            internal void AttachRadar(Canvas host)
            {
                Radar.Attach(host);
                Attach(host, EdgeGlow);
                Attach(host, EdgeCore);
            }
            internal void Detach()
            {
                World.Detach(); Radar.Detach(); Remove(EdgeGlow); Remove(EdgeCore);
            }
        }

        private sealed class Pulse
        {
            internal readonly Ellipse Core;
            private readonly Ellipse firstRing, secondRing;
            private readonly double diameterGrowth;

            internal Pulse(Brush player, double expansionScale, float strokeScale)
            {
                diameterGrowth = 56 * expansionScale;
                Core = Dot(player, Brushes.Black);
                firstRing = new Ellipse { Stroke = player, StrokeThickness = 2 * strokeScale, Opacity = 0 };
                secondRing = new Ellipse { Stroke = player, StrokeThickness = 1.5f * strokeScale, Opacity = 0 };
            }

            internal void Draw(double x, double y, double coreDiameter, double age, double fade)
            {
                double first = age % 1.2 / 1.2;
                double second = (first + 0.5) % 1;
                Circle(Core, x, y, coreDiameter, fade);
                Circle(firstRing, x, y, 4 + first * diameterGrowth, fade * (1 - first));
                Circle(secondRing, x, y, 4 + second * diameterGrowth, fade * (1 - second));
            }

            internal void Hide() => Core.Opacity = firstRing.Opacity = secondRing.Opacity = 0;
            internal void Attach(Canvas host)
            {
                PingView.Attach(host, firstRing);
                PingView.Attach(host, secondRing);
                PingView.Attach(host, Core);
            }
            internal void Detach() { Remove(firstRing); Remove(secondRing); Remove(Core); }
        }

        private static Ellipse Dot(Brush fill, Brush stroke) =>
            new Ellipse { Fill = fill, Stroke = stroke, StrokeThickness = 1, Opacity = 0 };

        private static void Attach(Canvas host, Ellipse shape)
        {
            Remove(shape);
            host.Children.Add(shape);
        }
    }
}
