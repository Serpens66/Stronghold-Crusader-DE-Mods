using APIShared.ModSettings;
using APIShared.Units.AiMilitary;
// Feature: Plugin bootstrap for the Bugfixes and QoL mod.
using BepInEx;
using BepInEx.Bootstrap;
using R3;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using System;
using System.Reflection;

namespace BugfixesAndQoL
{
    [BepInDependency(ScriptExtenderGuid, "2.14.4")]
    [BepInDependency(ApiSharedGuid, "0.127.5")]
    [BepInDependency("ActiveAIVDetector_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("ExtraFeatures_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("PingTest_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(LegacySomeSettingsGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("fixes", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("SavegameMissingMapFixTest_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("AIKeepRangeLimitTest_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInIncompatibility(PreplacedTestGuid)]
    [BepInIncompatibility("GatehouseLivingCaptureTest_Serp")]
    [BepInIncompatibility("DrawbridgeDestructionFixTest_Serp")]
    [BepInIncompatibility("LordTeleportGuardTest_Serp")]
    [BepInIncompatibility("PitchStairsTest_Serp")]
    [BepInIncompatibility("PitchMoatLineTest_Serp")]
    [BepInIncompatibility("AreaDemolitionTest_Serp")]
    [BepInIncompatibility("AreaConstructionTest_Serp")]
    [BepInIncompatibility("AutoSendTest_Serp")]
    [BepInIncompatibility("AIMarketOverbuyDiagnostic_Serp")]
    [BepInDependency("SerpsMods_Serp", BepInDependency.DependencyFlags.SoftDependency)]

    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class BugfixesAndQoLPlugin : BaseUnityPlugin
    {
        private const string ScriptExtenderGuid = "000shcdese";
        private const string ApiSharedGuid = "APIShared_Serp";
        private const string LegacySomeSettingsGuid = "SomeSettings_Serp";
        private const string PreplacedTestGuid = "PreplacedTest_Serp";

        public const string PluginGuid = "BugfixesAndQoL_Serp";
        public const string PluginName = "Bugfixes and QoL";
        public const string PluginVersion = "1.0.289";

        private static DisplayResolutionPersistenceHook displayResolutionPersistenceHook;
        private static DamagedHealthBarsRuntime damagedHealthBarsRuntime;
        private static WallDeposits.DepositRestorationRuntime wallDeposits;
        private static Crenels.CrenelRuntime crenels;
        private static StartupUiReadinessGuardHook startupUiReadinessGuardHook;
        private static ResolutionAwareZoomHook resolutionAwareZoomHook;
        private static SteamLobbyInvitePrompt steamLobbyInvitePrompt;
        private static SteamInviteBlacklistStore steamInviteBlacklist;
        private static IDisposable gameplaySessionSubscription;
        private static IDisposable nativePatchRecheckSubscription;
        private static SkirmishGameOptionsRuntime skirmishGameOptionsRuntime;
        private static SkirmishGameOptionsAccessViewModel skirmishGameOptionsAccess;
        private static VanillaPeaceTimeGameplayPatch vanillaPeaceTimeGameplayPatch;
        private static PeaceTimeCivilianProximityFeature peaceTimeCivilianProximityFeature;
        private static TimerCountdownFeature timerCountdownFeature;
        private static TrailDeletionViewModel trailDeletionViewModel;
        private static NoDogsNativePatch noDogsNativePatch;
        private static bool skirmishGameOptionsCompatible;
        private BugfixesAndQoLRuntime runtime;
        private static StatisticsTeamBadges statisticsTeamBadges;
        private bool marketGoodsVisualRefreshFailureLogged;

        public BugfixesAndQoLViewModel Settings { get; private set; }

        /// <summary>Read-only next-game capability, including installation and classification failures.</summary>
        public static bool TryGetLobbyAIKeepRangeBypass(out bool bypass) =>
            BugfixesAndQoLRuntime.TryGetLobbyAIKeepRangeBypass(out bypass);

        // The try blocks of the start path stay written out. Several catch blocks have side effects
        // or return early, so a shared helper would only save about 33 lines.
        private void Awake()
        {
            Shared.DebugLogHelper.InitializeDiagnostics(Config, Logger);
            Shared.UnityMainThreadDispatch.InitializeForCurrentThread();

            APIShared.Multiplayer.SimulationAgreement.Register(PluginGuid, "keep-flag-rotation", true,
                BugfixesAndQoLRuntime.IsKeepFlagCanonicalizationReady, BugfixesAndQoLRuntime.SetKeepFlagCanonicalizationActive);
            AreaDemolition.OccupiedWallDemolition.RegisterAgreement();
            AreaConstruction.AreaConstructionFeature.RegisterAgreement();
            AiEngagePhaseSixFixRuntime.RegisterAgreement();
            AiRaidRetargetFixRuntime.RegisterAgreement();
            BugfixesAndQoLRuntime.RegisterEngageWallAgreement();
            BugfixesAndQoLRuntime.RegisterOutpostDefenseAgreement();
            BugfixesAndQoLRuntime.RegisterGatehouseCaptureAgreement();
            FixesCompatibility.FixesSiegeCaptureAgreement.Register();
            TrappedUnitRescue.TrappedUnitRescueFeature.RegisterAgreement();
            SiegeCrew.FixesSiegeTentDirectionCorrection.RegisterAgreement();
            FixesCompatibility.FixesBuildingEntranceCorrection.RegisterAgreement();
            TrailCustomizationLaunchOriginApi.RegisterModeProvider();
            Shared.CrashBreadcrumbDiagnostics.Initialize(Logger, PluginGuid, PluginName, PluginVersion);
            var startupUiReadinessGuard = Config.Bind("Startup", "EnableStartupUiReadinessGuard", true,
                "Keep the Vanilla UI update dormant until its required roots exist. A restart is required.");
            try
            {
                if (startupUiReadinessGuard.Value && startupUiReadinessGuardHook == null)
                    startupUiReadinessGuardHook = new StartupUiReadinessGuardHook(Logger);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/Awake.startup-ui-readiness-guard", $"Bugfixes and QoL startup UI-readiness guard could not be initialized; Vanilla behavior remains active: {ex}");
            }
            bool legacySomeSettingsLoaded = Chainloader.PluginInfos.ContainsKey(LegacySomeSettingsGuid);
            if (legacySomeSettingsLoaded)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/Awake.obsolete-mod-loaded-together", $"The obsolete mod '{LegacySomeSettingsGuid}' is loaded together with {PluginName}. " +
                    "Uninstall it to avoid duplicate or conflicting features.");
            }

            // Pass the startup result into the view model so the warning occupies no UI space otherwise.
            steamInviteBlacklist = new SteamInviteBlacklistStore(
                SteamInviteBlacklistStore.GetDefaultPath(), SteamInviteBlacklistStore.GetLegacyPath(),
                message => Shared.DebugLogHelper.LogWarningLimited(Logger, "invite-blacklist-storage", message));
            Settings = new BugfixesAndQoLViewModel(legacySomeSettingsLoaded, steamInviteBlacklist, Logger,
                startupUiReadinessGuard);
            AiStableAccessRuntime.Initialize(Settings, Logger);
            RegisterRaidTunnelers(Settings, Logger);
            Multiplayer.SaveLoading.IngameSaveLoadFeature.InitializeEarly(Logger, Settings);
            try { wallDeposits = new WallDeposits.DepositRestorationRuntime(Settings, Logger); }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(Logger, "Wall deposit agreement registration failed: " + ex);
            }
            try { crenels = new Crenels.CrenelRuntime(Settings, Logger); }
            catch (Exception ex) { Shared.DebugLogHelper.LogError(Logger, "Crenel checkerboard agreement registration failed: " + ex); }
            try { ProjectileTrails.ProjectileTrailRuntime.Configure(Logger, Settings); }
            catch (Exception ex) { Shared.DebugLogHelper.LogError(Logger, "Projectile trails could not register multiplayer admission. " + ex); }
            if (Chainloader.PluginInfos.TryGetValue("fixes", out PluginInfo fixes) && fixes.Instance != null)
            {
                FixesSuppressMessagesSync.SetEnabled(Settings.KeepFixesSuppressMessagesLocal);
                FixesSuppressMessagesSync.Initialize(Logger, fixes.Instance.GetType().Assembly);
                var settings = Settings;
                settings.SettingChanged += property =>
                {
                    if (property == nameof(BugfixesAndQoLViewModel.KeepFixesSuppressMessagesLocal))
                        FixesSuppressMessagesSync.SetEnabled(settings.KeepFixesSuppressMessagesLocal);
                };
                SiegeCrew.FixesHarassmentOrderCorrection.ApplyInitialSettings(fixes, Settings.FixesModCorrectionsEnabled, Logger);
                SiegeCrew.FixesSiegeTentDirectionCorrection.Initialize(fixes, Logger);
                FixesCompatibility.FixesCaptureTribeCorrection.Initialize(fixes.Instance.GetType().Assembly, Logger);
                FixesCompatibility.FixesKeepLookupCorrection.Initialize(fixes.Instance.GetType().Assembly, Logger, Settings.FixesModCorrectionsEnabled);
                FixesCompatibility.FixesSiegeCaptureAgreement.Configure(fixes);
            }
            LobbySaveLoadingFeature.Initialize(Logger, Settings);
            BuildPreview.BuildPreviewRuntime.Configure(Logger, Settings);
            PitchMoatLines.PitchMoatLinesFeature.Configure(Logger, Settings);
            AreaDemolition.AreaDemolitionFeature.Configure(Logger, Settings, Config);
            AreaConstruction.AreaConstructionFeature.Configure(Logger, Settings);
            ArabianIdleSoundRuntime.Configure(Logger, Settings);
            skirmishGameOptionsCompatible = !HasLegacyExtraFeaturesPeaceTimeSetting();
            skirmishGameOptionsAccess = new SkirmishGameOptionsAccessViewModel(
                Settings,
                skirmishGameOptionsCompatible,
                Logger);
            if (skirmishGameOptionsCompatible)
            {
                skirmishGameOptionsRuntime = new SkirmishGameOptionsRuntime(Logger, Settings);
            }
            else
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/Awake.skirmish-game-options-disabled", "BUGFIXES_AND_QOL_SKIRMISH_GAME_OPTIONS_DISABLED_LEGACY_EXTRAFEATURES: " +
                    "the installed ExtraFeatures still owns the synchronized Peace Time setting. " +
                    "Update ExtraFeatures before enabling the integrated Singleplayer Game Options dialog.");
            }
            try
            {
                if (resolutionAwareZoomHook == null)
                    resolutionAwareZoomHook = new ResolutionAwareZoomHook(Logger, Settings);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/Awake.resolution-aware-extended-zoom", $"Bugfixes and QoL resolution-aware extended zoom could not be initialized; Vanilla zoom remains active: {ex}");
            }
            try
            {
                // Install before FatControler.Start loads settings.cfg and begins screen monitoring.
                displayResolutionPersistenceHook =
                    new DisplayResolutionPersistenceHook(Logger, Settings);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/Awake.display-resolution-persistence-could", $"Bugfixes and QoL display-resolution persistence could not be initialized; Vanilla behavior remains active: {ex}");
            }
            runtime = new BugfixesAndQoLRuntime(Logger, Settings);
            ControlGroupOverlay.Start(Settings, Logger);
            CrusaderLibrary.Instance.LibraryLoaded += OnCrusaderLibraryLoaded;
        }

        private static void RegisterRaidTunnelers(BugfixesAndQoLViewModel settings, BepInEx.Logging.ManualLogSource log)
        {
            if (!AiRaidAdmission.TryRegister(PluginGuid, "raid-tunnelers", SHCDESE.Interop.eChimps.CHIMP_TYPE_TUNNELER,
                    AiRaidProfile.Melee, () => settings.EnableMod && settings.EnableAiRaidTunnelers, out string reason))
                Shared.DebugLogHelper.LogError(log, "AI raid tunneler registration failed: " + reason);
        }

        // Optional integration for CastlePlanner's file-free built-in AIV preview.
        public static short[] GetBuiltInAivCorrection(int lord, int variant) =>
            BugfixesAndQoLRuntime.GetBuiltInAivCorrection(lord, variant);

        private void InitializePersistentUiAndMapCallbacks()
        {
            // These publishers outlive the BepInEx component and retain the callbacks for the process lifetime.
            try
            {
                SHCDESE.BepInEx.Bootstrap.Plugin.ModSettingsHubViewModel.PropertyChanged +=
                    (_, __) =>
                    {
                        // The game fills MainViewModel.GameSprites after the script extender loads.
                        // A hub change, including opening the settings, is the safe point to retry visuals.
                        try
                        {
                            Settings.RefreshStatisticsTeamBadgePreviewVisual();
                            Settings.RefreshMarketGoodsOrderVisuals();
                        }
                        catch (Exception ex)
                        {
                            // A visual retry must never escape through PropertyChanged and abort tab registration.
                            if (!marketGoodsVisualRefreshFailureLogged)
                            {
                                marketGoodsVisualRefreshFailureLogged = true;
                                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializePersistentUiAndMapCallbacks.market-goods-visual-refresh", $"Bugfixes and QoL market-goods visual refresh failed; text controls remain usable: {ex}");
                            }
                        }
                    };
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializePersistentUiAndMapCallbacks.market-goods-visual-callback", $"Bugfixes and QoL market-goods visual callback could not be registered; other callbacks continue: {ex}");
            }

            try
            {
                if (gameplaySessionSubscription == null)
                {
                    gameplaySessionSubscription = Shared.GameplaySessionLifecycle.SubscribeStarted(
                        Logger,
                        _ => steamLobbyInvitePrompt?.TryInitialize());
                }
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializePersistentUiAndMapCallbacks.steam-invite-map-callback", $"Bugfixes and QoL Steam invite map callback could not be registered; other callbacks continue: {ex}");
            }
        }

        private void OnCrusaderLibraryLoaded(CrusaderLibraryLoadContext context)
        {
            using (Shared.CrashBreadcrumbScope diagnostic =
                Shared.CrashBreadcrumbDiagnostics.Enter("LibraryLoaded"))
            {
            // Load snapshot for the foreign-patch check of every hook (AGENTS/native-hooks.md#fremde-patches-erkennen).
            Shared.NativePatchGuard.Bind(context, Logger);
            FixesCompatibility.FixesSiegeCaptureAgreement.Initialize(context, Logger);
            SubscribeNativePatchRecheck();
            // Initial native installation window (HookInstallPhase, AuditedEntryDetour): no thread suspension.
            bool completed;
            using (Shared.StartupPatchWindow.Open(Logger))
                completed = InitializeLibraryRuntime(context);
            // A fail-closed stop inside the runtime initialization leaves the breadcrumb incomplete, as before.
            if (!completed) return;
            diagnostic.Complete();
            }
        }

        // Mods loaded after us can overwrite a published span; compare them again at every mission and
        // editor start. The adapter publisher roots this subscription for the process lifetime.
        private void SubscribeNativePatchRecheck()
        {
            if (nativePatchRecheckSubscription != null) return;
            var log = Logger; // The callback outlives this destroyed plugin component.
            try
            {
                Shared.MissionEvents.SetOwner(PluginGuid);
                nativePatchRecheckSubscription = Shared.MissionEvents.Started.Subscribe(_ =>
                {
                    try { Shared.NativePatchGuard.Recheck(); }
                    catch (Exception ex)
                    {
                        Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLPlugin/NativePatchRecheck.failed", "Bugfixes and QoL native foreign-patch recheck failed: " + ex);
                    }
                });
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/NativePatchRecheck.subscribe", "Bugfixes and QoL native foreign-patch recheck is unavailable; later foreign patches stay unreported: " + ex);
            }
        }

        // Runs inside the initial native installation window; false = stopped fail-closed.
        private bool InitializeLibraryRuntime(CrusaderLibraryLoadContext context)
        {
            if (!APIShared.Maps.MapLoadPolicy.TryRegister(PluginGuid, LongMapFileNames.Decide, out string mapPolicyReason) ||
                !string.IsNullOrEmpty(mapPolicyReason))
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL.MapLoadPolicy", mapPolicyReason);
            try
            {
                // The remaining legacy packet IDs must be assigned before optional
                // feature initialization or persisted settings can vary between peers.
                APIShared.ApiShared.ForMod(PluginGuid).Network.ReservePacketTypes(
                    typeof(QuarryPileRelocationPacket),
                    typeof(MultiplayerGameSpeedChangePacket));
            }
            catch (Exception error)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/network-reservation",
                    "Bugfixes and QoL packet reservation failed; gameplay runtime stopped: " + error);
                return false;
            }
            // Register even when local controls or the optional native adapter are unavailable.
            AreaDemolition.AreaDemolitionFeature.RegisterNetwork();
            AreaConstruction.AreaConstructionFeature.RegisterNetwork();
            // Register packet types immediately after Script Extender and before settings can vary.
            try
            {
                runtime.InitializeNetwork();
                runtime.InitializeMapPings(context);
                runtime.InitializeSurrenderNetwork();
                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "BugfixesAndQoLAivSyncStatusHost",
                    runtime.MultiplayerAivSyncUi);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.chore-registration-failed-synchronized", $"Bugfixes and QoL Chore registration failed; synchronized game-speed changes remain unavailable: {ex}");
            }

            // Construct the editor rows before subscribing to hub changes, so even an early
            // settings event can only refresh an already complete 20-item collection.
            try
            {
                Settings.InitializeMarketGoodsOrderEditor(Logger);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.market-order-editor-initialization", $"Bugfixes and QoL market-order editor initialization failed: {ex}");
            }

            try
            {
                APIShared.ModSettings.LobbyModSettingsPresetRegistration.Register(
                    this,
                    Shared.DebugLogHelper.ForExternalCode(Logger),
                    PluginGuid,
                    Settings,
                    "ScriptExtenderUI/BugfixesAndQoLSettings.xaml",
                    logRoutineActivity: Shared.DebugLogHelper.DiagnosticsEnabled);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.settings-registration-failed-gameplay", $"Bugfixes and QoL settings registration failed; gameplay runtime stopped fail-closed: {ex}");
                return false;
            }

            AutoSend.AutoSendFeature.Initialize(Logger, Settings);
            Multiplayer.SaveLoading.IngameSaveLoadFeature.Initialize(Logger);
            ProjectileTrails.ProjectileTrailRuntime.Install(context);

            try
            {
                if (trailDeletionViewModel == null)
                    trailDeletionViewModel = new TrailDeletionViewModel(Logger, Settings);
                GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLDeleteTrailHost", trailDeletionViewModel);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.trail-deletion-binding-failed", "Bugfixes and QoL Trail deletion binding failed: " + ex);
            }
            InitializePersistentUiAndMapCallbacks();

            try { LocalAutosaveRuntime.Initialize(Logger, Settings); }
            catch (Exception error)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "local-autosave/init", "Local autosave unavailable: " + error);
            }

            try
            {
                statisticsTeamBadges = new StatisticsTeamBadges(Logger, Settings);
                statisticsTeamBadges.Initialize();
            }
            catch (Exception error) { Shared.DebugLogHelper.LogErrorLimited(Logger, "statistics-badges-init", "Statistics team badges unavailable: " + error); }

            try
            {
                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "BugfixesAndQoLSkirmishGameOptionsButtonHost",
                    skirmishGameOptionsAccess);
                skirmishGameOptionsRuntime?.Initialize();
            }
            catch (Exception ex)
            {
                skirmishGameOptionsRuntime = null;
                skirmishGameOptionsAccess.SetRuntimeAvailable(false);
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.skirmish-game-options-managed", "BUGFIXES_AND_QOL_SKIRMISH_GAME_OPTIONS_MANAGED_FAILED: " + ex);
            }

            try
            {
                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "BugfixesAndQoLQuarryPileRelocationButtonHost",
                    runtime.QuarryPileRelocationButton);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.quarry-button-binding-failed", $"Bugfixes and QoL quarry button binding failed: {ex}");
            }

            try
            {
                runtime.InitializeSurrenderFeature();
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.surrender-ui-network-initialization", $"Bugfixes and QoL surrender UI/network initialization failed; surrender remains inactive: {ex}");
            }

            try
            {
                runtime.InitializeSelectedUnitHealthFeature();
                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "BugfixesAndQoLSelectedUnitHealthHost",
                    runtime.SelectedUnitHealthUi);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.selected-unit-health-ui", $"Bugfixes and QoL selected-unit health UI initialization failed; the display remains hidden: {ex}");
            }

            try
            {
                if (timerCountdownFeature == null)
                    timerCountdownFeature = new TimerCountdownFeature(Logger, Settings);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.countdown-ui-initialization-failed", "Bugfixes and QoL countdown UI initialization failed: " + ex);
            }

            // Keep UI registration independent so one native feature cannot hide the whole mod.
            BuildPreview.BuildPreviewRuntime.Install(context);
            PitchMoatLines.PitchMoatLinesFeature.Install(context);
            AreaDemolition.OccupiedWallDemolition.Install(context, Logger, Settings);
            AreaDemolition.AreaDemolitionFeature.Install(context);
            AreaConstruction.AreaConstructionFeature.Install(context);
            GatehouseTargetMarkerHeightHook.Install(context, Logger, Settings);
            CustomLordNervousSpeechFix.Install(Logger, Settings);
            TroopPanelPageCountFix.Install(Logger, Settings);
            try
            {
                EditorRegions.EditorRegionRefreshRuntime.Install(context, Logger, Settings);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(Logger, "EDITOR_REGIONS_INSTALL_FAILED: Vanilla behavior retained; " + ex);
            }
            try
            {
                bool compactSelection = Config.Bind("Performance", "CompactSelectionStorage", false,
                    "Use selection-sized PlayState arrays with Vanilla performance optimizations. Leave off for mods that expect 10000 entries. Restart to apply.").Value;
                VanillaPerformance.VanillaPerformanceFeature.Install(Logger, Settings, context, compactSelection);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.vanilla-performance-disabled-vanilla", "BUGFIXES_AND_QOL_VANILLA_PERFORMANCE_DISABLED: Vanilla behavior retained; " + ex);
            }
            try
            {
                if (damagedHealthBarsRuntime == null)
                    damagedHealthBarsRuntime = DamagedHealthBarsRuntime.Install(context, Logger, Settings);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.damaged-health-bars-disabled", "BUGFIXES_AND_QOL_DAMAGED_HEALTH_BARS_DISABLED: " + ex);
            }

            try
            {
                Settings.RegisterHealthBarKeybind(
                    () => damagedHealthBarsRuntime?.CanToggleFromHotkey() == true,
                    () => damagedHealthBarsRuntime?.ToggleFromHotkey());
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "health-bars/keybind", "Could not register the damaged health-bars keybind: " + ex);
            }

            try
            {
                runtime.InitializeNative(
                    context,
                    Shared.DebugLogHelper.IsCurrentNativeLibraryVersion());
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.native-runtime-initialization-failed", $"Bugfixes and QoL native runtime initialization failed; unaffected features may continue: {ex}");
            }

            try { wallDeposits?.Install(context); }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(Logger, "Wall deposit restoration initialization failed: " + ex);
            }

            try { crenels?.Install(context, Shared.DebugLogHelper.IsCurrentNativeLibraryVersion()); }
            catch (Exception ex) { Shared.DebugLogHelper.LogError(Logger, "Crenel checkerboard stays inactive: " + ex); }

            try
            {
                if (peaceTimeCivilianProximityFeature == null)
                    peaceTimeCivilianProximityFeature = new PeaceTimeCivilianProximityFeature(Logger, Settings);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(Logger, "PEACE_CIVILIAN_PROXIMITY_UNAVAILABLE: existing building rules remain active; " + ex);
            }

            bool currentNative = Shared.DebugLogHelper.IsCurrentNativeLibraryVersion();
            try
            {
                var wildlifeRegistration = VanillaPeaceTimeGameplayPatch.RegisterWildlifeRules();
                if (skirmishGameOptionsCompatible)
                {
                    vanillaPeaceTimeGameplayPatch = new VanillaPeaceTimeGameplayPatch(
                        Logger,
                        context.ModuleHandle,
                        context.Region,
                        context.Memory,
                        currentNative, Settings, wildlifeRegistration);
                    skirmishGameOptionsRuntime?.SetPeaceTimeNativeAvailable(true);
                }
            }
            catch (Exception ex)
            {
                skirmishGameOptionsRuntime?.SetPeaceTimeNativeAvailable(false);
                Shared.DebugLogHelper.LogHookInstallFailure(Logger, "Skirmish game options", "Vanilla Peace Time patch", ex.ToString());
            }

            if (skirmishGameOptionsCompatible && skirmishGameOptionsRuntime != null)
            {
                try
                {
                    noDogsNativePatch = new NoDogsNativePatch(
                        Logger,
                        context.ModuleHandle,
                        context.Region,
                        context.Memory,
                        currentNative, Settings);
                    skirmishGameOptionsRuntime.SetNoDogsNativeAvailable(true);
                }
                catch (Exception ex)
                {
                    skirmishGameOptionsRuntime.SetNoDogsNativeAvailable(false);
                    Shared.DebugLogHelper.LogHookInstallFailure(Logger, "Skirmish game options", "No Dogs patch", ex.ToString());
                }
            }

            try
            {
                object allyGoodsAmountDisplay = runtime.AllyGoodsAmountDisplay;
                if (allyGoodsAmountDisplay != null)
                {
                    GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAllyAmount5", allyGoodsAmountDisplay);
                    GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAllyAmount10", allyGoodsAmountDisplay);
                    GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAllyAmount25", allyGoodsAmountDisplay);
                    GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAllyAmount100", allyGoodsAmountDisplay);
                    GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAllyAmount500", allyGoodsAmountDisplay);
                }
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.ally-amount-display-binding", $"Bugfixes and QoL ally amount display binding failed: {ex}");
            }

            try
            {
                steamLobbyInvitePrompt = new SteamLobbyInvitePrompt(Logger, Settings, steamInviteBlacklist);
                steamLobbyInvitePrompt.TryInitialize();
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.steam-lobby-invite-prompt", $"Bugfixes and QoL Steam lobby-invite prompt could not be initialized; Vanilla invite handling remains active: {ex}");
            }

            try
            {
                runtime.ApplySettings();
                Shared.DebugLogHelper.LogDebug(Logger, "Crusader library loaded; Bugfixes and QoL initialized.");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BugfixesAndQoL/BugfixesAndQoLPlugin/InitializeLibraryRuntime.settings-reconciliation-failed-already", $"Bugfixes and QoL settings reconciliation failed; already initialized features remain active: {ex}");
            }
            // Results of a one-time native fallback (unknown game build) are reused on the next start.
            BfqolNativeCache.Save();
            return true;
        }

        private static bool HasLegacyExtraFeaturesPeaceTimeSetting()
        {
            if (!Chainloader.PluginInfos.TryGetValue("ExtraFeatures_Serp", out PluginInfo pluginInfo))
                return false;

            try
            {
                object plugin = pluginInfo.Instance;
                Type settingsType = null;
                if (plugin != null)
                {
                    PropertyInfo settingsProperty = plugin.GetType().GetProperty(
                        "Settings",
                        BindingFlags.Instance | BindingFlags.Public);
                    settingsType = settingsProperty?.GetValue(plugin)?.GetType();
                    if (settingsType == null)
                    {
                        settingsType = plugin.GetType().Assembly.GetType(
                            "ExtraFeatures.ExtraFeaturesViewModel",
                            throwOnError: false);
                    }
                }

                if (settingsType == null)
                    return true;

                PropertyInfo peaceProperty = settingsType.GetProperty(
                    "VanillaPeaceTimeMinutes",
                    BindingFlags.Instance | BindingFlags.Public);
                if (peaceProperty == null)
                    return false;

                foreach (object attribute in peaceProperty.GetCustomAttributes(false))
                {
                    if (string.Equals(
                            attribute.GetType().Name,
                            "SyncHostOnlyAttribute",
                            StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                return false;
            }
            catch (Exception)
            {
                // Unknown ExtraFeatures metadata must not be allowed to install a second native
                // Peace Time owner. Other BugfixesAndQoL features remain available.
                return true;
            }
        }
    }
}
