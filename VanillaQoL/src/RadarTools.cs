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
        internal static bool HoldFrame;
        static bool holding, waiting, holdReady;
        static long started;
        static MainHUD videoHud;
        static MyAudioManager narrator;
        private static Uri video;
        private static AccessTools.FieldRef<MyAudioManager, AudioSource> source;
        private static AccessTools.FieldRef<MyAudioManager, bool> units;


        internal static void Install(bool suppressMessages)
        {
            if (suppressMessages) Plugin.Install("Lord videos", () => {
                Plugin.Patches.Patch(AccessTools.Method(typeof(SFXManager),"playBink"),
                    prefix: new HarmonyMethod(typeof(RadarTools), nameof(AllowVideo)));
            });
            if(suppressMessages) Plugin.Install("Lord subtitles",()=>Plugin.Patches.Patch(
                AccessTools.PropertySetter(typeof(MainViewModel),"OST_Message_Bar_Text"),
                postfix:new HarmonyMethod(typeof(RadarTools),nameof(FilterSubtitle))));
            Plugin.Install("Radar frames",RadarFrame.Install);
            Plugin.Install("Local map pings",BugfixesAndQoL.MapPings.PingRuntime.Install);
            Plugin.Install("Radar interval", () => {
                Plugin.Patches.Patch(AccessTools.Method(typeof(GameMap),"ApplyRadarMap"),
                    prefix: new HarmonyMethod(typeof(RadarTools), nameof(Refresh)));
            });
            if(HoldFrame)Plugin.Install("Last video frame",()=>{
                Plugin.Patches.Patch(AccessTools.Method(typeof(FatControler),"NoesisGUIUpdateChecksInGame"),
                    postfix:new HarmonyMethod(typeof(RadarTools),nameof(CompleteVideo)));
                Plugin.Patches.Patch(AccessTools.Method(typeof(MainHUD),"RadarME_Ended",new[]{typeof(object),typeof(RoutedEventArgs)}),
                    prefix:new HarmonyMethod(typeof(RadarTools),nameof(Ended)));
                holdReady=true;
            });
            Plugin.Install("Video skip", () => {
                source = AccessTools.FieldRefAccess<MyAudioManager, AudioSource>("speechSource1");
                units = AccessTools.FieldRefAccess<MyAudioManager, bool>("speech1Units");
                Plugin.Patches.Patch(AccessTools.Method(typeof(MyAudioManager),"PlaySpeech"),
                    prefix: new HarmonyMethod(typeof(RadarTools), suppressMessages ? nameof(FilterSpeech) : nameof(Speech)));
                Plugin.Patches.Patch(AccessTools.Method(typeof(SFXManager),"playBink"),
                    prefix: new HarmonyMethod(typeof(RadarTools), nameof(BeforeVideo)),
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
            if(hud.FindName("OST_Message_Bar") is TextBlock bar)
            {
                bar.PreviewMouseDown-=SkipText;
                bar.PreviewMouseDown+=SkipText;
            }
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

        // updateOST selects the custom lord branch for non-positive section IDs.
        // Leave event texts, briefings, the engine queue and speech timers intact.
        internal static bool LordSection(int section) =>
            section<=0 || section==(int)Enums.eTextSections.TEXT_SKIRMISH_SPEECH;

        static void FilterSubtitle(MainViewModel __instance)
        {
            if(!__instance.OST_Message_Bar_Vis || !InGame() || __instance.Show_HUD_MissionOver ||
                !ReferenceEquals(__instance,MainViewModel.Instance))return;
            DismissText(__instance,true);
        }

        static void SkipText(object sender,MouseButtonEventArgs e)
        {
            if(e.Handled || e.ChangedButton!=MouseButton.Right || e.ClickCount!=1 || !InGame())return;
            var vm=MainViewModel.Instance;
            if(vm.Show_HUD_MissionOver || !vm.OST_Message_Bar_Vis ||
                !ReferenceEquals(vm.HUDRoot?.FindName("OST_Message_Bar"),sender))return;
            if(DismissText(vm,false))e.Handled=true;
        }

        static bool DismissText(MainViewModel vm,bool onlyLords)
        {
            bool off=false,changed=false;
            var message=OnScreenText.Instance?.getOST(Enums.eOnScreenText.OST_MESSAGE_BAR,ref off,ref changed,false);
            if(message==null || off || (onlyLords && !LordSection(message.data1)))return false;
            vm.OST_Message_Bar_Vis=false;
            return true;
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

        static void BeforeVideo(SFXManager __instance,out Uri __state) => __state=__instance.requestBinkPlaybackURI;

        internal static Uri NonLooping(Uri uri)
        {
            string path=uri?.OriginalString;
            if(string.IsNullOrEmpty(path) || path.EndsWith("*",StringComparison.Ordinal))return uri;
            return new Uri(path+"**",uri.IsAbsoluteUri?UriKind.Absolute:UriKind.Relative);
        }

        static void ForgetVideo()
        {
            holding=waiting=false;
            videoHud=null;
            narrator=null;
            video=null;
        }

        private static void Video(SFXManager __instance, bool loop, bool waitForSpeech, bool __runOriginal,Uri __state)
        {
            if(!__runOriginal || ReferenceEquals(__state,__instance.requestBinkPlaybackURI))return;
            ForgetVideo();
            if(loop || !waitForSpeech || !__instance.binkWaitForSpeech)return;
            videoSpeech=speech;
            video=__instance.requestBinkPlaybackURI;
            if(!holdReady || video==null || !MainViewModel.viewModelLoaded)return;
            var hud=MainViewModel.Instance?.HUDRoot;
            if(hud?.RefRadarME==null)return;
            var uri=NonLooping(video);
            if(ReferenceEquals(uri,video))return;
            video=__instance.requestBinkPlaybackURI=uri;
            videoHud=hud;
            narrator=MyAudioManager.Instance;
            started=Stopwatch.GetTimestamp();
            waiting=true;
        }

        static bool CurrentClip() => videoHud!=null && MainViewModel.viewModelLoaded &&
            ReferenceEquals(MainViewModel.Instance?.HUDRoot,videoHud) && SFXManager.instance!=null &&
            ReferenceEquals(video,SFXManager.instance.requestBinkPlaybackURI);
        static bool Waiting() => waiting=waiting && speech==videoSpeech && narrator!=null &&
            ReferenceEquals(narrator,MyAudioManager.Instance) && Stopwatch.GetTimestamp()-started<=20L*Stopwatch.Frequency &&
            narrator.isSpeechPlaying(1);

        static bool Ended(MainHUD __instance,object __0)
        {
            if(!CurrentClip() || !ReferenceEquals(__instance,videoHud))return true;
            var media=__instance.RefRadarME;
            if(media==null || !ReferenceEquals(media,__0) || !Equals(media.Source,video))return false;
            if(SFXManager.instance.requestBinkPlayState!=1)return true;
            if(Waiting()){holding=true;media.Pause();}
            else {ForgetVideo();__instance.RadarME_Ended();}
            return false;
        }

        static void CompleteVideo()
        {
            if(videoHud==null)return;
            if(!CurrentClip() || SFXManager.instance.requestBinkPlayState==0){ForgetVideo();return;}
            var hud=videoHud;
            var media=hud.RefRadarME;
            if(media==null || !Equals(media.Source,video))return;
            bool active=Waiting();
            if(!holding)return;
            if(active)media.Pause();
            else {ForgetVideo();hud.RadarME_Ended();}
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
            ForgetVideo();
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
