using Grid=Noesis.Grid;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Color = Noesis.Color;

namespace VanillaQoL
{
    internal static class RadarTools
    {
        private static long next;
        private static Texture2D texture;
        private static int x, y, zoom, width, height;
        private static Enums.Dircs rotation;
        private static int speech, videoSpeech;
        private static Uri video;
        private static AccessTools.FieldRef<MyAudioManager, AudioSource> source;
        private static AccessTools.FieldRef<MyAudioManager, bool> units;
        private static readonly List<Marker> markers = new List<Marker>();

        internal static void Install(bool suppressMessages)
        {
            if (suppressMessages) Plugin.Install("Lord videos", () => {
                Plugin.Patches.Patch(AccessTools.Method(typeof(SFXManager),"playBink"),
                    prefix: new HarmonyMethod(typeof(RadarTools), nameof(AllowVideo)));
            });
            Plugin.Install("Radar frames",RadarFrame.Install);
            Plugin.Install("Radar interval", () => {
                Plugin.Patches.Patch(AccessTools.Method(typeof(GameMap),"ApplyRadarMap"),
                    prefix: new HarmonyMethod(typeof(RadarTools), nameof(Refresh)));
            });
            Plugin.Install("Video skip", () => {
                source = AccessTools.FieldRefAccess<MyAudioManager, AudioSource>("speechSource1");
                units = AccessTools.FieldRefAccess<MyAudioManager, bool>("speech1Units");
                Plugin.Patches.Patch(AccessTools.Method(typeof(MyAudioManager),"PlaySpeech"),
                    prefix: new HarmonyMethod(typeof(RadarTools), suppressMessages ? nameof(FilterSpeech) : nameof(Speech)));
                Plugin.Patches.Patch(AccessTools.Method(typeof(SFXManager),"playBink"),
                    postfix: new HarmonyMethod(typeof(RadarTools), nameof(Video)));
            });
        }

        // Do not retain the old tick's pooled buffer if a newer frame is expected.
        private static bool Refresh(GameMap __instance, ref byte[] ___lastRadarMap)
        {
            if (___lastRadarMap == null || Director.instance == null || !Director.instance.SimRunning ||
                Director.instance.Paused || Director.instance.EngineFrameTime >= .1f) { RadarFrame.Upload(___lastRadarMap); return true; }
            var current = __instance.getRadarTexture();
            long now = Stopwatch.GetTimestamp();
            if (now < next && ReferenceEquals(texture, current) && rotation == __instance.CurrentRotation() &&
                zoom == __instance.RadarZoom && width == __instance.RadarMapWidth && height == __instance.RadarMapHeight &&
                x == __instance.ScreenCentreTileX && y == __instance.ScreenCentreTileY)
            {
                ___lastRadarMap = null;
                return false;
            }
            RadarFrame.Upload(___lastRadarMap);
            texture = current;
            rotation = __instance.CurrentRotation();
            zoom = __instance.RadarZoom;
            width = __instance.RadarMapWidth;
            height = __instance.RadarMapHeight;
            x = __instance.ScreenCentreTileX;
            y = __instance.ScreenCentreTileY;
            next = now + Stopwatch.Frequency / 10;
            return true;
        }

        internal static void Attach(MainHUD hud)
        {
            if (hud.RefRadarMapImage != null) hud.RefRadarMapImage.PreviewMouseDown += Mark;
            if (hud.RefRadarME != null) hud.RefRadarME.PreviewMouseDown += Skip;
        }

        private static bool InGame() => Director.instance != null && Director.instance.SimRunning &&
            MainViewModel.viewModelLoaded && MainViewModel.Instance != null && MainViewModel.Instance.Show_InGame &&
            !MainViewModel.Instance.IsMapEditorMode && !MainViewModel.Instance.Show_HUD_Briefing;

        internal static bool IsLordClip(string name, Dictionary<string,string> folders)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.IndexOf('*') >= 0) return name.IndexOf("*SK_", StringComparison.OrdinalIgnoreCase) >= 0;
            return folders != null && folders.TryGetValue(name.ToLowerInvariant().Replace(".bik",".webm"), out var folder)
                && folder == "Lords";
        }

        private static bool AllowVideo(string binkName, bool loop, Dictionary<string,string> ___binkFolders)
            => loop || !InGame() || !IsLordClip(binkName, ___binkFolders);

        private static bool FilterSpeech(int channel, string folder, bool unitsSpeech, bool force, int ___speechMode1)
        {
            if (channel == 1 && !unitsSpeech && (folder == "ai" || folder == "*") && InGame()) return false;
            Speech(channel, force, ___speechMode1);
            return true;
        }

        private static void Speech(int channel, bool force, int ___speechMode1)
        {
            if (channel == 1 && (force || ___speechMode1 == 0)) speech++;
        }

        private static void Video(SFXManager __instance, bool loop, bool waitForSpeech, bool __runOriginal)
        {
            if (!__runOriginal) return;
            video = !loop && waitForSpeech && __instance.binkWaitForSpeech ? __instance.requestBinkPlaybackURI : null;
            videoSpeech = speech;
        }

        private static void Skip(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Right || !MainViewModel.viewModelLoaded || video == null ||
                speech != videoSpeech || source == null || units == null) return;
            var vm = MainViewModel.Instance;
            var hud = vm?.HUDRoot;
            var sound = SFXManager.instance;
            var audio = MyAudioManager.Instance;
            if (hud == null || !ReferenceEquals(sender, hud.RefRadarME) || hud.RefRadarME.Opacity <= 0 ||
                vm.Show_HUD_Briefing || vm.Show_HUD_MissionOver || sound == null || audio == null || units(audio) ||
                !sound.binkIsPlaying || !Equals(video, hud.RefRadarME.Source) || !Equals(video, sound.requestBinkPlaybackURI)) return;
            var channel = source(audio);
            if (channel == null || !channel.isPlaying) return;
            video = null;
            e.Handled = true;
            channel.Stop(); // MonitorLoadedSounds owns clip cleanup.
            hud.RadarME_Ended();
        }

        private sealed class Marker
        {
            internal Grid Parent;
            internal Border Ring, Echo;
            internal Grid Radar;
            internal float End;
            internal GameMap Map;
            internal Enums.Dircs Rotation;
            internal int Zoom;
            internal bool World;
            internal int X,Y;
        }

        private static void Mark(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle || !MainViewModel.viewModelLoaded || GameMap.instance == null) return;
            var hud = MainViewModel.Instance?.HUDRoot;
            var grid = hud?.RefRadarMapGrid;
            if (grid == null || !ReferenceEquals(sender, hud.RefRadarMapImage)) return;
            var pt = e.GetPosition(grid);
            var image=hud.RefRadarMapImage;
            var pixel=e.GetPosition(image);
            var layer=LocalHud.Layer(hud);
            if(layer!=null && RadarFrame.Ready && image.ActualWidth>0 && image.ActualHeight>0 &&
                RadarFrame.Displayed.TryTile(pixel.X/image.ActualWidth,pixel.Y/image.ActualHeight,out int tx,out int ty))
                CreateMarker(layer,new Point(-30,-30),true,tx,ty);
            else CreateMarker(grid,pt,false,0,0);
            e.Handled = true;
        }

        internal static void MarkWorld()
        {
            var controls=MainControls.instance;
            var map=GameMap.instance;
            var vm=MainViewModel.Instance;
            if(controls==null || controls.isOffWorld() || map==null || FatControler.instance.overNoesisGUI() ||
                vm==null || !vm.Show_InGame || !vm.Show_InGameUI || vm.Show_HUD_Confirmation ||
                vm.Show_HUD_IngameMenu || vm.Show_HUD_Briefing || vm.Show_HUD_MissionOver) return;
            float x=0,y=0;
            controls.getMouseMapTilePosition(ref x,ref y);
            var tile=map.getMapTile((int)x,(int)y);
            var layer=LocalHud.Layer(vm.HUDRoot);
            if(layer!=null && tile!=null) CreateMarker(layer,new Point(-30,-30),true,tile.gameMapX,tile.gameMapY);
        }

        private static void CreateMarker(Grid grid,Point pt,bool world,int x,int y)
        {
            var ring = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(3), BorderBrush = new SolidColorBrush(Color.FromArgb(255,255,215,42)),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(pt.X-9,pt.Y-9,0,0), IsHitTestVisible = false };
            if (markers.Count == 8) Remove(0);
            grid.Children.Add(ring);
            markers.Add(new Marker { World=world, X=x, Y=y, Parent = grid, Ring = ring, End = Time.unscaledTime+4, Map = GameMap.instance,
                Rotation = GameMap.instance.CurrentRotation(), Zoom = GameMap.instance.RadarZoom });
            if (markers.Count == 1) Application.onBeforeRender += Render;
        }

        private static void Remove(int index)
        {
            var marker = markers[index];
            markers.RemoveAt(index);
            marker.Parent.Children.Remove(marker.Ring);
            if(marker.Echo!=null) marker.Radar.Children.Remove(marker.Echo);
        }

        private static void Echo(Marker p,float left)
        {
            if(p.Echo!=null) p.Echo.Opacity=0;
            var hud=MainViewModel.Instance?.HUDRoot;
            var image=hud?.RefRadarMapImage;
            var radar=hud?.RefRadarMapGrid;
            if(!RadarFrame.Ready || image==null || radar==null || !image.IsVisible ||
                image.ActualWidth<=0 || image.ActualHeight<=0 || SFXManager.instance?.binkIsPlaying==true) return;
            var uv=RadarFrame.Displayed.Normalized(p.X,p.Y);
            if(!(uv.X>=0 && uv.X<1 && uv.Y>=0 && uv.Y<1)) return;
            var pt=radar.PointFromScreen(image.PointToScreen(new Point((float)(uv.X*image.ActualWidth),(float)(uv.Y*image.ActualHeight))));
            if(p.Echo==null)
            {
                p.Radar=radar;
                p.Echo=new Border { Width=14,Height=14,CornerRadius=new CornerRadius(7),BorderThickness=new Thickness(2),
                    BorderBrush=p.Ring.BorderBrush,HorizontalAlignment=HorizontalAlignment.Left,
                    VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false };
                radar.Children.Add(p.Echo);
            }
            p.Echo.Margin=new Thickness(pt.X-7,pt.Y-7,0,0);
            p.Echo.Opacity=Mathf.Min(1,left);
        }

        private static void Render()
        {
            try
            {
                for (int i = markers.Count - 1; i >= 0; i--)
                {
                    var p = markers[i];
                    float left = p.End - Time.unscaledTime;
                    if (left<=0 || p.Map==null || p.Map!=GameMap.instance || !p.Parent.IsVisible ||
                        Director.instance==null || !Director.instance.SimRunning ||
                        (!p.World && (p.Map.CurrentRotation()!=p.Rotation || p.Map.RadarZoom!=p.Zoom)))
                    { Remove(i); continue; }
                    if(p.World)
                    {
                        Echo(p,left);
                        var camera=Camera.main;
                        p.Map.mapGameTileToTilemapCoord(p.X,p.Y,out int x,out int y);
                        if(camera==null || MainControls.instance==null || p.Map.getMapTile(x,y)==null)
                        { Remove(i); continue; }
                        var position=MainControls.instance.getCellCentre(x,y);
                        position.y+=p.Map.getLandHeight(x,y);
                        var pixel=camera.WorldToViewportPoint(position);
                        if(pixel.z<=0 || pixel.x<0 || pixel.x>1 || pixel.y<0 || pixel.y>1)
                        { p.Ring.Opacity=0; continue; }
                        Point point=p.Parent.PointFromScreen(new Point(pixel.x*Screen.width,(1-pixel.y)*Screen.height));
                        p.Ring.Margin=new Thickness(point.X-9,point.Y-9,0,0);
                    }
                    p.Ring.Opacity = Mathf.Min(1,left);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError(ex);
                while(markers.Count>0)
                {
                    try { Remove(markers.Count-1); }
                    catch(Exception cleanup){ Plugin.Log.LogWarning(cleanup.Message); }
                }
            }
            if (markers.Count == 0) Application.onBeforeRender -= Render;
        }
    }
}
