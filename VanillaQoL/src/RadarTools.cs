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


        internal static void Install(bool suppressMessages)
        {
            if (suppressMessages) Plugin.Install("Lord videos", () => {
                Plugin.Patches.Patch(AccessTools.Method(typeof(SFXManager),"playBink"),
                    prefix: new HarmonyMethod(typeof(RadarTools), nameof(AllowVideo)));
            });
            Plugin.Install("Radar frames",RadarFrame.Install);
            Plugin.Install("Local map pings",BugfixesAndQoL.MapPings.PingRuntime.Install);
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

        private static void Mark(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle || !MainViewModel.viewModelLoaded || GameMap.instance == null) return;
            var hud = MainViewModel.Instance?.HUDRoot;
            var grid = hud?.RefRadarMapGrid;
            if (grid == null || !ReferenceEquals(sender, hud.RefRadarMapImage)) return;

            var image=hud.RefRadarMapImage;
            var pixel=e.GetPosition(image);
            var layer=LocalHud.Layer(hud);
            if(layer!=null && RadarFrame.Ready && image.ActualWidth>0 && image.ActualHeight>0 &&
                RadarFrame.Displayed.TryTile(pixel.X/image.ActualWidth,pixel.Y/image.ActualHeight,out int tx,out int ty))
                ShowMarker(tx,ty);
            else return;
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
            if(layer!=null && tile!=null) ShowMarker(tile.gameMapX,tile.gameMapY);
        }

        internal static void ShowMarker(int x,int y)=>
            BugfixesAndQoL.MapPings.PingRuntime.Instance.Show(x,y,GameData.Instance.playerID);
    }
}
