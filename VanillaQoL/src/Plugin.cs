using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using HarmonyLib;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace VanillaQoL
{
    [BepInPlugin(PluginGuid, "Vanilla QoL", "0.7.0")]
    [BepInIncompatibility("000shcdese")]
    [BepInIncompatibility("APIShared_Serp")]
    [BepInIncompatibility("SerpsMods_Serp")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "VanillaQoL_Serp";
        private static readonly List<object> roots = new List<object>();
        internal static readonly Harmony Patches = new Harmony(PluginGuid);
        internal static ManualLogSource Log;
        private static SteamLobbyInvitePrompt invites;
        private static bool initialized;

        private void Awake()
        {
            if (initialized) return;
            initialized = true;
            Log = Logger;
            var options = new LocalOptions();
            LocalControls.Install(Config.Bind("Display", "HoldVideoFrame", false,
                "Keep the radar video visible until speech ends.").Value);
            Presentation.Install();
            Install("Local input",LocalInputSites.Install);
            Install("Ally indicator", AlliesPip.Install);
            Install("Rankings", AlliesPip.InstallRanking);
            Install("Map graphics", MapGraphics.Install);
            Install("Gate markers", WorldView.Install);
            Install("Building orders",() => BuildingOrders.Install(Config));
            Install("Health", () => HealthDisplay.Install(Config));
            Install("Local HUD",LocalHud.Install);
            RadarTools.Install(Config.Bind("Local","SuppressMessages",false,
                "Hide identified lord subtitles and silence AI lord speech and non-looping lord videos during play.").Value);
            Install("Deliveries", () => Deliveries.Install(Config));
            Install("HD Market", () => Market.Install(Config));
            Install("Trails", () => Trails.Install(Config));
            Install("Blueprint", () => Blueprint.Install(Config));
            Install("Spectator", () => ObserverPanel.Install(Config));
            Install("Statistics", () => Statistics.Install(Config));
            Install("Autosave", () => Autosave.Install(Config.Bind("Local", "AutosaveMinutes", 0,
                new BepInEx.Configuration.ConfigDescription("Single player only. 0 disables autosave.",
                    new BepInEx.Configuration.AcceptableValueRange<int>(0,1440))).Value));
            Install("UI startup", () => Keep(new StartupUiReadinessGuardHook(Log)));
            Install("Resolution", () => Keep(new DisplayResolutionPersistenceHook(Log, options)));
            Install("Camera", () => Keep(new CameraMovementModifierHook(Log, options)));
            Install("Zoom", () => Keep(new ResolutionAwareZoomHook(Log, options)));
            Install("Radar", () => {
                Keep(new MinimapInputFeature(Log, options));
                Patches.Patch(AccessTools.Constructor(typeof(MainHUD), Type.EmptyTypes),
                    postfix: new HarmonyMethod(typeof(Plugin), nameof(AttachRadar)));
            });
            Install("Placement cancel", () => new PlacementCancelMoveSuppressionFeature(Log, options).Install());
            Install("Pages", () => TroopPanelPageCountFix.Install(Log, options));
            Install("Lord speech", () => CustomLordNervousSpeechFix.Install(Log, options));
            Install("Auto sell", () => Keep(new AutoTradeSellZeroHook(Log, options)));
            Install("Custom trail gold", () => Keep(new CustomTrailExtremeGoldFixHook(Log, options)));
            Install("Editor", () => Keep(new VanillaMapEditorHook(Log, options)));
            Install("Local trails", () => {
                Keep(new TrailDeletionViewModel(Log, options));
                Patches.Patch(AccessTools.Constructor(typeof(FRONT_ManageTrail), Type.EmptyTypes),
                    postfix: new HarmonyMethod(typeof(TrailDeletionViewModel), nameof(TrailDeletionViewModel.Attach)));
            });
            Install("Save recovery", () => SavegameMissingMap.SavegameMissingMapFeature.Initialize(Log,
                () => Director.instance == null || !Director.instance.MultiplayerGame));
            Install("AI preferences", () => LordChoices.Install(Config));
            Install("Custom lords", () => Keep(new CustomLordListEnhancementHook(Log,options)));
            Install("Maps", () => Keep(new MapOriginSortHook(Log, options)));
            Install("Loading", () => LobbySaveLoadingFeature.Initialize(Log, options));
            Install("Workshop selection", () => Keep(new WorkshopUploadLordSelectionFix(Log, options)));
            Install("Chat", () => { var chat = new CompactLobbyChatFeature(Log, options); Keep(chat); chat.ApplySetting(); });
            Install("Sprite sheets",()=> {
                var mode=Config.Bind("Display","SpriteSheetMerge",BugfixesAndQoL.SpriteSheetMergeMode.Automatic,
                    "Automatic requires D3D11 and 8 GiB VRAM. Off retains the original textures. Restart required.");
                BugfixesAndQoL.VanillaPerformance.SpriteSheetMergeOptimization.Arm(Log,()=>mode.Value);
            });
            Install("Radar cache", () => { RadarRebindOptimization.Install(Log); RadarRebindOptimization.SetEnabled(true); });
            Install("Lobby contrast", () => { var contrast = new LobbyYellowContrastFeature(Log, options); Keep(contrast); contrast.ApplySetting(); });
            Install("Invites", () => {
                var store = new SteamInviteBlacklistStore(SteamInviteBlacklistStore.GetDefaultPath(), null, msg => Log.LogWarning(msg));
                invites = new SteamLobbyInvitePrompt(Log, options, store);
            });
            Install("Menu", () => Patches.Patch(AccessTools.Method(typeof(FrontendMenus), "OpenFrontEndMenus", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(Menu))));
            Install("Ballista", () => Patches.Patch(AccessTools.Method(typeof(GameMap), "getPivotOffset", new[]{ typeof(int) }),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(Ballista))));
            Log.LogInfo("Vanilla QoL initialized.");
        }

        internal static void Keep(object instance) => roots.Add(instance);
        internal static void Install(string name, Action action)
        {
            try { action(); }
            catch (Exception ex) { Log.LogError(DateTime.Now.ToString("HH:mm:ss.fff") + " " + name + ": " + ex); }
        }

        private static void Menu(ref bool ___sh4Shown)
        {
            ___sh4Shown = true;
            Log.LogInfo("Vanilla QoL frontend active");
            Install("Subscriptions", Presentation.UpdateSubscriptions);
            if (invites != null) Install("Steam callbacks", invites.TryInitialize);
        }

        // GameMap's sprite type, verified against eChimps.CHIMP_TYPE_ARAB_BALLISTA.
        private const int ArabBallista = (int)Enums.eChimps.CHIMP_TYPE_ARAB_BALLISTA;
        private static void Ballista(int __0, ref Vector2 __result)
        {
            if (__0 == ArabBallista) __result = new Vector2(-1f / 32, 12f / 32);
        }

        private static void AttachRadar(MainHUD __instance)
        {
            Install("Radar gestures", () => {
                RadarTools.Attach(__instance);
                MinimapInputBehavior.Attach(__instance.RefRadarME);
                MinimapInputBehavior.Attach(__instance.RefRadarMapImage);
                Log.LogInfo("Vanilla QoL HUD active");
            });
        }
    }

    internal sealed class RenderWork : APIShared.Presentation.IUiFrameWorkRegistration
    {
        private readonly Action render;
        private bool scheduled;
        internal RenderWork(Action callback) => render = callback;
        public void SetContinuous(bool active)
        {
            if (scheduled == active) return;
            scheduled = active;
            if (active) Application.onBeforeRender += Render;
            else Application.onBeforeRender -= Render;
        }
        internal void CancelPending() => SetContinuous(false);
        private void Render() => render();
    }

    internal sealed class LocalOptions
    {
        internal static bool InEditor => MainViewModel.viewModelLoaded && MainViewModel.Instance.IsMapEditorMode;
        internal static bool CanUseMarket => MainViewModel.viewModelLoaded && MainViewModel.Instance != null && !InEditor;
        internal const int MapWidthLimit = 800;
        internal event Action<string> SettingChanged;
        internal bool AllowCameraMovementWithModifiers => true;
        internal bool AllowMinimapWhilePlacingBuilding => true;
        internal bool EnableAutoTradeSellZeroFix => true;
        internal bool EnableClientFeatures => true;
        internal bool EnableCompactLobbyChat => true;
        internal bool EnableCustomLordNervousSpeechFix => true;
        internal bool EnableCustomTrailExtremeGoldFix => true;
        internal bool EnableIngameSteamInvitePrompt => true;
        internal bool EnableLordAndMapListEnhancements => true;
        internal bool EnableMinimapCursorFollowFix => true;
        internal bool EnableMod => true;
        internal bool EnableResolutionAwareExtendedZoom => true;
        internal bool EnableSoloMultiplayerSaveLoading => true;
        internal bool EnableTroopPanelPageCountFix => true;
        internal bool EnableWorkshopUploadLordSelectionFix => true;
        internal bool FixSkirmishLoadButtonVisibility => true;
        internal bool ImproveYellowLobbyContrast => true;
        internal bool PreserveDisplayResolution => true;
        internal bool PreventMoveOrderOnPlacementCancel => true;
    }

    internal static class SerpLocalization
    {
        internal static string Get(string key, string field, string name)
        {
            bool de = FatControler.locale == "dede";
            if (key.EndsWith("ErrorMessage")) return (de ? "Löschen fehlgeschlagen – " : "Deletion failed – ") + name;
            return de ? "„" + name + "“ endgültig löschen? Es wird keine Sicherung erstellt." :
                "Permanently delete “" + name + "”? No backup will be created.";
        }

        internal static string Get(string key)
        {
            bool de = FatControler.locale == "dede";
            if (key.EndsWith("ConfirmTitle")) return de ? "Löschen bestätigen" : "Confirm deletion";
            if (key.EndsWith("ErrorTitle")) return de ? "Fehler" : "Error";
            if (key.EndsWith("UnknownName")) return "?";
            switch (key)
            {
                case "VanillaQoL.SteamInvitePrompt": return de ? "Spiel von {0} beitreten?" : "Join {0}'s game?";
                case "VanillaQoL.SteamInviteNeverAskAgain": return de ? "Für diesen Spieler nicht mehr fragen" : "Never ask again for this player";
                default: return de ? "Steam-Nutzer" : "Steam user";
            }
        }
    }
}
