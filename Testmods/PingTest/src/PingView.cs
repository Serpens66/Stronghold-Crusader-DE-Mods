using System;
using System.Collections.Generic;
using System.Diagnostics;
using CrusaderDE;
using Noesis;
using UnityEngine;
using Color = Noesis.Color;
using Object = UnityEngine.Object;

namespace PingTest
{
    internal sealed class PingView
    {
        private const double Lifetime = 10;
        private readonly PingRuntime runtime;
        private readonly List<Marker> markers = new List<Marker>();
        private SolidColorBrush gold, light;
        private Canvas world, minimap;
        private Border instruction;
        private Button local, chat, allies;
        private FrameworkElement chatPanel, alliesPanel;
        private AudioSource audio;
        private AudioClip clip;
        private bool soundError;

        internal PingView(PingRuntime runtime) => this.runtime = runtime;

        internal void Add(int x, int y)
        {
            long now = Stopwatch.GetTimestamp();
            EnsureBrushes();
            markers.Add(new Marker(x, y, now, gold, light));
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
                instruction.Visibility = armed ? Visibility.Visible : Visibility.Collapsed;
                world.Visibility = modal ? Visibility.Collapsed : Visibility.Visible;
            }
            if (multiplayer && main.MPChatVisible) EnsureChat(main.HUDMPChatPanel);
            if (!multiplayer && main.AlliesPanelVisible)
            {
                EnsureAllies(main.HUDAlliesPanel);
                if (allies != null)
                    allies.Visibility = main.Allies_MainViewVis || main.Allies_NoAlliesViewVis
                        ? Visibility.Visible : Visibility.Collapsed;
            }

            if (markers.Count == 0) return;
            Image radarImage = main.HUDRoot?.RefRadarMapImage;
            bool radarReady = RadarCapture.TryGet(out var projection) && main.RadarLoaded && !modal &&
                radarImage != null && radarImage.IsVisible && main.HUDRoot.RefRadarME?.Opacity == 0;
            if (radarReady && VisualTreeHelper.GetParent(radarImage) is Panel radarHost)
            {
                EnsureMinimap(radarImage, radarHost);
                radarReady = minimap.Width > 0 && minimap.Height > 0;
            }
            else radarReady = false;
            if (minimap != null) minimap.Visibility = radarReady ? Visibility.Visible : Visibility.Collapsed;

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
            if (world != null && ReferenceEquals(world.Parent, hud)) return;
            EnsureBrushes();
            Remove(world);
            Remove(local);
            Remove(instruction);
            world = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            hud.Children.Add(world);
            foreach (Marker marker in markers) marker.AttachWorld(world);
            local = ButtonFor(hud, false, 150);
            local.HorizontalAlignment = HorizontalAlignment.Center;
            local.VerticalAlignment = VerticalAlignment.Top;
            local.Margin = new Thickness(0, 60, 0, 0);
            hud.Children.Add(local);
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
                Child = new TextBlock { Foreground = light, FontSize = 17, Text = German
                    ? "Karte anklicken · Esc oder Rechtsklick zum Abbrechen"
                    : "Click the map · Esc or right-click to cancel" }
            };
            hud.Children.Add(instruction);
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
            string label = German ? "Ping setzen" : "Place ping";
            var button = new Button { Width = width, Content = label, Focusable = false };
            if (resources.TryFindResource("BTN_SH_GlowS") is Style style)
            {
                button.Style = style;
                PropEx.SetTextCentre(button, label);
            }
            button.Click += (_, __) => runtime.Arm(fromChat);
            return button;
        }

        private void EnsureMinimap(Image image, Panel host)
        {
            if (minimap == null || !ReferenceEquals(minimap.Parent, host))
            {
                Remove(minimap);
                minimap = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
                int imageIndex = host.Children.IndexOf(image);
                host.Children.Insert(imageIndex + 1, minimap);
                foreach (Marker marker in markers) marker.AttachRadar(minimap);
            }
            minimap.HorizontalAlignment = image.HorizontalAlignment;
            minimap.VerticalAlignment = image.VerticalAlignment;
            minimap.Width = image.ActualWidth;
            minimap.Height = image.ActualHeight;
            minimap.Margin = image.Margin;
            minimap.RenderTransform = image.RenderTransform;
            minimap.RenderTransformOrigin = image.RenderTransformOrigin;
        }

        private void DrawWorld(Marker marker, Camera camera, double age, double fade)
        {
            if (marker.WorldCore.Parent == null) marker.AttachWorld(world);
            if (camera == null || TilemapManager.instance == null ||
                !PingRuntime.TryTile(marker.X, marker.Y, out int x, out int y, out GameMapTile tile))
            {
                marker.WorldCore.Opacity = marker.WorldRing.Opacity = 0;
                return;
            }
            float worldX = 0, worldY = 0;
            TilemapManager.instance.translateTileToScreenCoords(x, y, 1, ref worldX, ref worldY);
            Vector3 pixel = camera.WorldToScreenPoint(new Vector3(worldX, worldY + tile.testHeight, 0));
            if (pixel.z <= 0 || pixel.x < 0 || pixel.x >= Screen.width || pixel.y < 0 || pixel.y >= Screen.height)
            {
                marker.WorldCore.Opacity = marker.WorldRing.Opacity = 0;
                return;
            }
            Point point = world.PointFromScreen(new Point(pixel.x, Screen.height - pixel.y));
            double pulse = age % 1;
            Circle(marker.WorldRing, point.X, point.Y, 16 + pulse * 34, fade * (1 - pulse));
            Circle(marker.WorldCore, point.X, point.Y, 10, fade);
        }

        private void DrawRadar(Marker marker, RadarProjection projection, double age, double fade)
        {
            if (marker.RadarCore.Parent == null) marker.AttachRadar(minimap);
            PingPoint uv = projection.Normalized(marker.X, marker.Y);
            double width = minimap.Width, height = minimap.Height;
            var center = new PingPoint(uv.X * width, uv.Y * height);
            double edgeOpacity = RadarProjection.EdgeOpacity(center, width, height);
            double first = age % 1.2 / 1.2;
            double second = (first + 0.5) % 1;
            Circle(marker.RadarCore, center.X, center.Y, 4, fade);
            Circle(marker.RadarRing, center.X, center.Y, 4 + first * 56, fade * (1 - first));
            Circle(marker.RadarSecond, center.X, center.Y, 4 + second * 56, fade * (1 - second));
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
            if (audio == null)
            {
                const int rate = 22050;
                var samples = new float[rate / 5];
                for (int i = 0; i < samples.Length; i++)
                {
                    double time = (double)i / rate;
                    double noteTime = time % 0.1;
                    double envelope = Math.Sin(Math.PI * noteTime / 0.1);
                    double phase = (time < 0.1 ? 660 : 880) * 2 * Math.PI * noteTime;
                    samples[i] = (float)(0.26 * envelope * envelope * (Math.Sin(phase) + 0.22 * Math.Sin(2 * phase)));
                }
                clip = AudioClip.Create("PingTest chime", samples.Length, 1, rate, false);
                clip.SetData(samples, 0);
                var sound = new GameObject("PingTest audio");
                audio = sound.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 0;
            }
            audio.PlayOneShot(clip, volume);
        }

        private static bool German => FatControler.locale == Translate.locale_german;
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
            for (int i = markers.Count - 1; i >= 0; i--) RemoveAt(i);
            Remove(world); Remove(minimap); Remove(instruction); Remove(local); Remove(chat); Remove(allies);
            world = minimap = null;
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
            internal readonly Ellipse WorldCore, WorldRing, RadarCore, RadarRing, RadarSecond, EdgeGlow, EdgeCore;

            internal Marker(int x, int y, long start, Brush gold, Brush light)
            {
                X = x; Y = y; Start = start;
                WorldCore = Dot(light, gold);
                WorldRing = Ring(gold, 3);
                RadarCore = Dot(light, gold);
                RadarRing = Ring(gold, 1.5f);
                RadarSecond = Ring(light, 1);
                EdgeGlow = Dot(gold, gold);
                EdgeCore = Dot(light, gold);
            }

            private static Ellipse Dot(Brush fill, Brush stroke) =>
                new Ellipse { Fill = fill, Stroke = stroke, StrokeThickness = 1, Opacity = 0 };

            private static Ellipse Ring(Brush stroke, float width) =>
                new Ellipse { Stroke = stroke, StrokeThickness = width, Opacity = 0 };

            internal void AttachWorld(Canvas host) => Attach(host, WorldRing, WorldCore);
            internal void AttachRadar(Canvas host) => Attach(host, RadarRing, RadarSecond, RadarCore, EdgeGlow, EdgeCore);
            private static void Attach(Canvas host, params Ellipse[] shapes)
            {
                foreach (var shape in shapes) { Remove(shape); host.Children.Add(shape); }
            }
            internal void Detach()
            {
                Remove(WorldCore); Remove(WorldRing); Remove(RadarCore); Remove(RadarRing);
                Remove(RadarSecond); Remove(EdgeGlow); Remove(EdgeCore);
            }
        }
    }
}
