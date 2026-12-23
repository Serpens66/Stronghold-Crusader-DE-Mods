using CrusaderDE;
using HarmonyLib;
using Noesis;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace VanillaQoL
{
    internal static class Presentation
    {
        private static bool checkedSubscriptions;
        private static FieldInfo sprites;
        private static FieldInfo[] buttons;

        internal static void Install()
        {
            Plugin.Install("Troop camera", () => {
                sprites = AccessTools.Field(typeof(GameMap), "chimps");
                if (sprites?.FieldType != typeof(Dictionary<int, Chimp>))
                    throw new MissingFieldException("GameMap.chimps");
                buttons = Array.FindAll(typeof(HUD_Troops).GetFields(BindingFlags.Instance | BindingFlags.NonPublic),
                    f => f.FieldType == typeof(Button) && f.Name.StartsWith("RefSel", StringComparison.Ordinal));
                if (buttons.Length == 0) throw new MissingFieldException("HUD_Troops.RefSel");
                Plugin.Patches.Patch(AccessTools.Method(typeof(MainViewModel),"ButtonTroopPanelMouseEnter",new[]{typeof(object)}),
                    prefix:new HarmonyMethod(typeof(Presentation),nameof(PatrolTooltip)));
                Plugin.Patches.Patch(AccessTools.Constructor(typeof(HUD_Troops), Type.EmptyTypes),
                    postfix: new HarmonyMethod(typeof(Presentation), nameof(Attach)));
            });
            Plugin.Install("Briefing", () => Plugin.Patches.Patch(AccessTools.Method(typeof(MainViewModel),
                "ButtonGotoBriefing"), postfix: new HarmonyMethod(typeof(Presentation), nameof(Gold))));
            Plugin.Install("Objectives", () => Plugin.Patches.Patch(AccessTools.PropertySetter(typeof(MainViewModel),
                nameof(MainViewModel.ObjectiveTimerText)), prefix: new HarmonyMethod(typeof(Presentation), nameof(Timer))));
            Plugin.Install("Popularity", () => Plugin.Patches.Patch(AccessTools.Method(typeof(GameMap), "addUpdateFly"),
                prefix: new HarmonyMethod(typeof(Presentation), nameof(Mask))));
        }

        // GameMap.addUpdateFly displays the mask in the second sprite, digits from infoData.
        private const int PopularityIndicator = 0x29;
        private const int Good = 128, Neutral = 129, Poor = 130;
        private static void Mask(int _gameObjectType, ref int _infoType, int _infoData)
        {
            if (_gameObjectType == PopularityIndicator && _infoType >= Good && _infoType <= Poor)
                _infoType = _infoData < 40 ? Poor : _infoData < 60 ? Neutral : Good;
        }

        private static void Gold(MainViewModel __instance)
        {
            if (!__instance.Show_HUD_Briefing || !__instance.BriefingSkirmishVis || __instance.IsMapEditorMode) return;
            try
            {
                var options = EngineInterface.getMultiplayerStartingData();
                if (options == null || options.advanced_skirmish_options <= 0 || options.advopt_nogold <= 0) return;
                int count = Math.Min(__instance.SkirmishBriefingGold.Count, Math.Min(__instance.AlliesHumanFaceVis.Count,
                    __instance.SkirmishBriefingAlly.Count));
                for (int i = 0; i < count; i++)
                    if (__instance.SkirmishBriefingAlly[i] && __instance.AlliesHumanFaceVis[i])
                        __instance.SkirmishBriefingGold[i] = "0";
            }
            catch (Exception ex) { Plugin.Log.LogError(ex); }
        }

        private static void Timer(ref string __0)
        {
            if (string.IsNullOrEmpty(__0) || GameData.scenario == null) return;
            int start = 0, current = 0, end = 0;
            if (GameData.scenario.getWinTimer(ref start, ref current, ref end) == __0 && end > start)
                __0 += "  " + TimerCountdownPolicy.FormatTicks((long)end - current);
        }

        private static void PatrolTooltip(ref object __0)
        {
            if(__0 as string=="UnitPatrolActive")__0="UnitPatrol";
        }

        private static void Attach(HUD_Troops __instance)
        {
            hovered=null;
            foreach (var field in buttons)
                if (field.GetValue(__instance) is Button button)
                {
                    button.PreviewMouseDown -= Jump;
                    button.PreviewMouseDown += Jump;
                    button.MouseEnter -= EnterType;
                    button.MouseEnter += EnterType;
                    button.MouseLeave -= LeaveType;
                    button.MouseLeave += LeaveType;
                }
        }

        private static Button hovered;
        private static void EnterType(object sender,MouseEventArgs e) => hovered=sender as Button;
        private static void LeaveType(object sender,MouseEventArgs e)
        {
            if(ReferenceEquals(hovered,sender)) hovered=null;
        }

        internal static int HoveredType()
        {
            if(hovered!=null && hovered.IsVisible && hovered.IsMouseOver &&
                hovered.CommandParameter is string key && Enum.TryParse(key,out Enums.eChimps type))
                return (int)type;
            return 0;
        }

        internal static Dictionary<int,Chimp> Sprites(GameMap map) => sprites?.GetValue(map) as Dictionary<int,Chimp>;

        internal static void Jump(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle || e.ClickCount != 1 || !(sender is Button button) ||
                !(button.CommandParameter is string key) || !Enum.TryParse(key, out Enums.eChimps type) ||
                GameMap.instance == null || CameraControls2D.instance == null) return;
            var state = GameData.Instance?.lastGameState;
            if (state?.selectedChimps == null || state.selectedChimpTypes == null) return;
            var visible = (Dictionary<int, Chimp>)sprites.GetValue(GameMap.instance);
            int count = Math.Min(state.numSelectedChimps, Math.Min(state.selectedChimps.Length, state.selectedChimpTypes.Length));
            for (int i = 0; i < count; i++)
            {
                if (state.selectedChimpTypes[i] != (int)type || !visible.TryGetValue(state.selectedChimps[i], out var sprite)
                    || sprite == null || sprite.gameObjectType != (int)type) continue;
                CameraControls2D.instance.setNewPosition(sprite.position);
                e.Handled = true;
                return;
            }
            int player=GameData.Instance.playerID;
            if(player<1 || player>8 || state.spectatorMode!=0 || !WorldView.Begin()) return;
            WorldView.Unit target=default;
            bool found=false;
            try
            {
                for(int i=0;i<count;i++)
                    if(state.selectedChimpTypes[i]==(int)type &&
                        WorldView.UnitLocked(state.selectedChimps[i],(int)type,out target) && target.Owner==player)
                    { found=true; break; }
            }
            finally { WorldView.End(); }
            if(!found || target.X>=LocalOptions.MapWidthLimit || target.Y>=LocalOptions.MapWidthLimit || MainControls.instance==null) return;
            var map=GameMap.instance;
            map.mapGameTileToTilemapCoord(target.X,target.Y,out int x,out int y);
            if(map.getMapTile(x,y)==null) return;
            var center=MainControls.instance.getCellCentre(x,y);
            center.y+=map.getLandHeight(x,y);
            CameraControls2D.instance.setNewPosition(center);
            e.Handled=true;
        }

        internal static void UpdateSubscriptions()
        {
            if (checkedSubscriptions || !SteamManager.Initialized || Director.instance?.SimRunning == true) return;
            checkedSubscriptions = true;
            uint count = SteamUGC.GetNumSubscribedItems();
            if (count == 0) return;
            var items = new PublishedFileId_t[count];
            uint received = SteamUGC.GetSubscribedItems(items, count);
            for (int i = 0; i < received && i < items.Length; i++)
            {
                var state = (EItemState)SteamUGC.GetItemState(items[i]);
                const EItemState required = EItemState.k_EItemStateSubscribed | EItemState.k_EItemStateNeedsUpdate;
                const EItemState pending = EItemState.k_EItemStateDownloading | EItemState.k_EItemStateDownloadPending;
                if ((state & required) == required && (state & pending) == 0 && !SteamUGC.DownloadItem(items[i], false))
                    Plugin.Log.LogWarning("Steam deferred Workshop update " + items[i]);
            }
        }
    }
}
