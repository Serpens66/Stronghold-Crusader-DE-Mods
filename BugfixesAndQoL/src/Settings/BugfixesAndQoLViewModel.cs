using APIShared.ModSettings;
using APIShared.Input;
using BugfixesAndQoL.AreaConstruction;
// Feature: Lobby settings model for the Bugfixes and QoL features.
using SHCDESE.API.Components.Network;
using SHCDESE.NoesisUtil;
using SHCDESE.ViewModels;
using CrusaderDE;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using BepInEx.Configuration;
using BepInEx.Logging;
using Noesis;
using UnityEngine;

namespace BugfixesAndQoL
{
    public sealed partial class BugfixesAndQoLViewModel : APIShared.ModSettings.PresetLobbyModSettingsViewModel
    {
        // EnableSpriteSheetMerge (Boolean, unreleased develop) was replaced by SpriteSheetMergeMode.
        protected override bool IsRetiredPresetProperty(string propertyName) =>
            string.Equals(propertyName, "FriendlyMoatMovementMode", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableSpriteSheetMerge", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableSpectatorPerspective", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableImprovedManualUnitCommands", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableImprovedMoatFilling", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableLadderAttackPathfindingFix", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableEnemyGatePathfindingFix", StringComparison.Ordinal) ||
            string.Equals(propertyName, "RequireReachableEnemyForAutomaticGateClosing", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableImprovedAssassinPathfinding", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableImprovedAssassinPathfindingAI", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableAssassinGatehouseClimbFix", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableAssassinCombatResumeFix", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableMoveFormationEnhancements", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableExtendedShiftCommandQueue", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableTroopMovementFix", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableRallyTerrainSlowdownFix", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableFastRecruitRallyMovement", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableMountedStockpileMovementFix", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableAssemblyPointPlacementFix", StringComparison.Ordinal) ||
            string.Equals(propertyName, "EnableEliminatedPlayersBecomeSpectators", StringComparison.Ordinal);

        public event Action<string> SettingChanged;

        public ModSettingsPresentation SettingsPresentation { get; }

        private void OnSettingsPresentationPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(CanEditClientSettings))
                OnPropertyChanged(nameof(CanConfigureAutoSend));
            if (args.PropertyName == nameof(CanEditHostSettings))
            {
                OnPropertyChanged(nameof(CanConfigurePeaceTimeCivilianProximity));
                OnPropertyChanged(nameof(CanConfigurePitchStairs));
            }
            if (args.PropertyName == nameof(System_ModSettingsSearchText) ||
                args.PropertyName == nameof(System_ModSettingsSearchIncludeToolTips) ||
                args.PropertyName == nameof(System_ModSettingsSearchExactKey) ||
                args.PropertyName == nameof(System_ModSettingsSearchStateFilter) ||
                args.PropertyName == nameof(System_ModSettingsSearchStateRevision))
                RefreshSettingsPresentation();
        }

        private void OnSettingsSearchSourceChanged(object owner)
        {
            if (!ReferenceEquals(owner, this)) return;
            SettingsPresentation.RefreshLocalization();
            RefreshSettingsPresentation();
        }

        private void RefreshSettingsPresentation()
        {
            APIShared.ModSettings.ModSettingsSearchCatalog.TryGetEntries(this, out var entries);
            SettingsPresentation.RefreshSearch(System_ModSettingsSearchText, System_ModSettingsSearchIncludeToolTips,
                System_ModSettingsSearchExactKey, entries, System_ModSettingsSearchStateFilter, this);
        }

        private bool enableMod = true;
        private bool enableRuinTerrainSideFix = true;
        private bool enableAttackHereModeFix = true;
        private bool enableCustomLordNervousSpeechFix = true;
        private bool enableEditorRegionRefresh = true;
        private bool enableMultiplayerAutosaveDeferral = true;
        private bool enableAiSelectionRepair = true;
        private readonly ConfigEntry<bool> startupUiReadinessGuard;
        private bool keepFixesSuppressMessagesLocal = true;
        private bool enableLordAndMapListEnhancements = true;
        private bool enableMissingMapSaveRecovery = true;
        private bool enableCompactLobbyChat = true;
        private bool enableLocalAutosave = true;
        private bool enableRandomOpponentSelectionEnhancements = true;
        private bool enableMultiplayerStartupStateFix = true;
        private bool enablePeaceTimeGameplayFixes = true;
        private bool allowFullAiMultiplayerLobby = true;
        private bool showMpAdvancedSettingsInSingleplayer = true;
        private bool rememberAiAivSettings = true;
        private bool enableCustomLordListEnhancements = true;
        private bool enableAiMarketOverbuyFix = true;
        private bool enableAiProcurement = true;
        private bool enableWorkshopTrade = false;
        private bool enableAiDynamicOxen = false;
        private bool limitFireDiversion = false;
        private bool aiDefenseOnly = false;
        private bool aiProcessorsOnly = false;
        private bool aiHousingReserve = false;
        private bool aiCampReserve = false;
        private bool aiDoorRecovery = false;
        private bool aiReserves = false;
        private bool aiTowerEngines = false;
        private bool aiSiegeCoordination = false;
        private bool aiRebuild = false;
        private bool aiVacantPosts = false;
        private bool aiTentSites = false;
        private bool aiTentCrew = false;
        private bool aiTentRecruit = false;
        private bool aiKeepStores = false;
        private bool enableAiPostBalance = false;
        private bool enableAiStoneReserveFix = true;
        private bool enableAiSellThresholdFix = false;
        private bool enableAiDefensePatrolFix = true;
        private bool enableAiOutpostRetargetFix = true;
        private string aiRaidFocusProfiles = string.Empty;
        public string AiRaidFocusProfilesText => SerpLocalization.Get("BugfixesAndQoL.AiRaidFocusProfiles");
        public string AiRaidFocusProfilesHelpText => SerpLocalization.Get("BugfixesAndQoL.AiRaidFocusProfilesHelp");

        [SyncHostOnly]
        public string AiRaidFocusProfiles
        {
            get => aiRaidFocusProfiles;
            set
            {
                SetSetting(ref aiRaidFocusProfiles, value ?? string.Empty, nameof(AiRaidFocusProfiles));
                OnPropertyChanged(nameof(AiRaidFocusProfilesInput));
            }
        }

        private string raidInputError = string.Empty;
        public string RaidInputError => raidInputError;
        public string AiRaidFocusProfilesInput
        {
            get => AiRaidFocusProfiles;
            set
            {
                if (!CanEditHostSettings || !CanMutateSetting(nameof(AiRaidFocusProfiles))) return;
                raidInputError = string.Empty;
                try
                {
                    AiRaidFocusProfiles = RaidFocusImport.Resolve(value, UnityEngine.Application.persistentDataPath);
                }
                catch (Exception ex)
                {
                    raidInputError = SerpLocalization.Get("BugfixesAndQoL.RaidImportFailed") + " (" + ex.GetType().Name + ")";
                    OnPropertyChanged(nameof(AiRaidFocusProfilesInput));
                }
                OnPropertyChanged(nameof(RaidInputError));
            }
        }

        private bool enableAiRaidRetargetFix = true;
        private bool enableAiEngageTargetFix = true;
        private bool enableAiRaidTunnelers = true;
        private bool enableMoatTerrainRestoration = true;
        private bool enableWallDepositRestoration = true;
        private bool alignExistingCrenelsInEditor;
        private bool alignExistingCrenelsOnSaveLoad;
        private bool alignExistingCrenelsOnMapStart;
        private bool enableOccupiedWallDemolition = true;
        private int emptyStockpileLimit = StorageEmptyLimitPolicy.Vanilla;
        private int emptyGranaryArmouryLimit = StorageEmptyLimitPolicy.Vanilla;
        private bool enableDrawbridgeDestructionFix = true;
        private bool enableSiegeCrewDuplicationFix = true;
        private bool enableSiegeCrewFireLossFix = true;
        private bool enableTreeBlightDecayFix = true;
        private bool enableGatehouseLivingCaptureFix = true;
        private bool enableAssassinCapturedGateProtectionFix = true;
        private bool enableAiWallTargetingFix = true;
        private bool enablePrebuiltAiWorkshopBothFix = true;
        private bool enablePrebuiltAiStorageFix = true;
        private bool enableSnake2StockpileAivFix = true;
        private bool enableBakerMillerBreaks;
        private bool enableWorkshopIdleDelayFix;
        private bool removeAIKeepRangeLimit = true;
        private bool enableAivDefenderPositionFix = true;
        private bool fixAIPreplacedMapBuildings = true;
        private bool fixAITowerRepair = true;
        private bool betterAIOverbuildRules = true;
        private bool enableHealerAttackCommandFix = true;
        private bool enableLordReturnTeleportFix = true;
        private bool enablePlaguePopularityFix = true;
        private bool enablePlagueCloudRemovalFix = true;
        private bool enableStuckApothecaryFix = true;
        private bool enablePlagueTargetReservationFix = true;
        private bool enableKeepFlagRotationFix = true;
        private bool enableTanneryAnimationFix = true;
        private bool enableCorruptLordDataSpawnFix = true;
        private bool enableTunnelPlacementDistanceFix = true;
        private bool enableTowerWeaponsOnOccupiedTowers = true;
        private bool enableFairSiegeAmmoRestock = true;
        private bool enableSurrenderAndStatistics = true;
        private bool enableLordUnitControls = true;
        private bool enableAbruptHostMigrationFix = true;
        private bool enableConnectionRecoverySave = true;
        private bool enableResyncHostKick = true;
        private bool enableFixesModCorrections = true;
        private bool enableReturnToMultiplayerLobby = true;
        private bool enableIngameMultiplayerSaveLoading = true;
        private bool enableCtrlSingleMarketTrade = true;
        private bool enableSingleBuildingPause = true;
        private bool enableNearestWaterboyTargeting = true;
        private bool enableShiftRepairAllBuildings = true;
        private bool enableQuarryPileRelocation = true;
        private bool enableAIQuarryPileTowardsKeep = true;
        private bool enableCenteredGatehouseDistanceFix = true;
        private bool preventAIPause = true;
        private bool preventEmergencyDemolition = true;
        private bool preventHovelDeletion = true;
        private bool allowAiStablesWithoutAccess = true;
        private int inaccessibleAIBuildingDemolitionProtection =
            TemporaryGateBlockagePolicy.ImprovedReachabilityMode;
        private MultiplayerTimeControlPermission enableMultiplayerGameSpeedChanges =
            MultiplayerTimeControlPermission.OnlyHost;
        private int multiplayerGameSpeedMaximum =
            MultiplayerSafetyPolicy.DefaultConfiguredMultiplayerSpeed;
        private string multiplayerSafetyCompatibilityReport =
            MultiplayerSafetyPolicy.CompatibilityToken;
        private readonly string[] multiplayerSafetyCompatibilityReportData = new string[9];
        private string pitchMoatLineCompatibilityReport = string.Empty;
        private readonly string[] pitchMoatLineCompatibilityReportData = new string[9];
        private bool enableShiftGameSpeedSteps = true;
        private bool enableAllyGoodsAmountModifiers = true;
        private bool enableCustomTrailExtremeGoldFix = true;
        private bool enableTrailCustomizationButtons = true;
        private bool showLoadSaveDialogControls = true;
        private bool enableSoloMultiplayerSaveLoading = true;
        private bool fixSkirmishLoadButtonVisibility = true;
        private bool showVanillaMapsInEditor = true;
        private bool preserveDisplayResolution = true;
        private bool enableGatehouseTargetMarkerHeightFix = true;
        private bool enableTroopPanelPageCountFix = true;
        private bool enableVanillaPerformanceOptimizations = true;
        private const int DefaultProjectileTrailLength = 5;
        private const int DefaultProjectileTrailMaximum = 10000;
        private bool enableProjectileTrails = true;
        private int projectileTrailLength = DefaultProjectileTrailLength;
        private int projectileTrailMaximum = DefaultProjectileTrailMaximum;
        private bool replaceStandardProjectileAfterimages = true;
        private bool enableMinimapRefreshThrottle = true;
        private SpriteSheetMergeMode spriteSheetMergeMode = SpriteSheetMergeMode.Automatic;
        private bool enableWorkshopUploadLordSelectionFix = true;
        private bool enableDisbandedUnitControlGroupCleanup = true;
        private const int HealthBarKeyMask = 0xffff;
        private const int HealthBarAltMask = 1 << 16;
        private const int HealthBarControlMask = 1 << 17;
        private const int HealthBarShiftMask = 1 << 18;
        private const int DefaultHealthBarHotkey = (int)KeyCode.H | HealthBarAltMask;
        private const int DefaultArabianIdleSoundVolumePercent = 25;
        private int arabianIdleSoundVolumePercent = DefaultArabianIdleSoundVolumePercent;
        private bool enableImprovedBuildPreview = true;
        private bool enableControlGroupOverlay = true;
        private bool enableMapPings = true;
        private bool enablePitchMoatLines = true;
        private bool enableAreaDemolition = true;
        private bool enableAreaConstruction = true;
        private bool enableDamagedHealthBars = true;
        private int healthBarHotkey = DefaultHealthBarHotkey;
        private ModKeybindRegistration healthBarKeybind;
        private bool editingHealthBarHotkey;
        private readonly LocalPerPlayerSetting<bool> enableClientFeatures = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> enableMinimapCursorFollowFix = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> enableCompleteNotificationSkipOnClick = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> enableNotificationLastFrame = new LocalPerPlayerSetting<bool>(false);
        private readonly LocalPerPlayerSetting<bool> enableMarketKeyMainMenuFix = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> enableAutoTradeSellZeroFix = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> enableEnemyProximityBulldozeCursorFix = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> enableIngameSteamInvitePrompt = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> showSelectedUnitHealth = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> showForeignTroopHud = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> showCountdownTimers = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> improveYellowLobbyContrast =
            new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> enableBriefingNoStartingGoldFix =
            new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<int> statisticsTeamBadgeMode =
            new LocalPerPlayerSetting<int>(SurrenderPolicy.DefaultStatisticsTeamBadgeMode);
        private readonly LocalPerPlayerSetting<bool> enableTroopHudMiddleClickCameraJump =
            new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> allowMinimapWhilePlacingBuilding = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> preventMoveOrderOnPlacementCancel = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> allowCameraMovementWithModifiers = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> enableResolutionAwareExtendedZoom =
            new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<bool> hdMarketView = new LocalPerPlayerSetting<bool>(true);
        private readonly LocalPerPlayerSetting<int[]> marketGoodsOrder =
            new LocalPerPlayerSetting<int[]>(
                MarketGoodsOrderDefinition.CreateHdOrder(),
                MarketGoodsOrderDefinition.CloneOrDefault);
        private readonly Dictionary<int, string> marketGoodNames = new Dictionary<int, string>();
        private readonly Dictionary<int, ImageSource> marketGoodIcons = new Dictionary<int, ImageSource>();
        private readonly SteamInviteBlacklistStore steamInviteBlacklist;
        private readonly ManualLogSource log;
        private ManualLogSource marketGoodsLog;
        private bool marketGoodsVisualsResolved;
        private bool marketGoodsVisualsDeferredLogged;
        private bool marketGoodsVisualsResolvedLogged;
        private ImageSource statisticsTeamBadgeVanillaPreviewIcon;

        protected override string ResolveSettingsUiText(string key, string fallback) =>
            SerpLocalization.Get(key);

        protected override void ConfigurePerPlayerLobbySettings(
            APIShared.ModSettings.PerPlayerLobbySettingsBuilder settings)
        {
            string[] enabledByDefault =
            {
                nameof(EnableMinimapCursorFollowFix),
                nameof(EnableCompleteNotificationSkipOnClick),
                nameof(EnableMarketKeyMainMenuFix),
                nameof(EnableAutoTradeSellZeroFix),
                nameof(EnableEnemyProximityBulldozeCursorFix),
                nameof(EnableIngameSteamInvitePrompt),
                nameof(ShowSelectedUnitHealth),
                nameof(ShowForeignTroopHud),
                nameof(ShowCountdownTimers),
                nameof(ImproveYellowLobbyContrast),
                nameof(EnableBriefingNoStartingGoldFix),
                nameof(EnableTroopHudMiddleClickCameraJump),
                nameof(EnableClientFeatures),
                nameof(EnableAutoSend),
                nameof(AllowMinimapWhilePlacingBuilding),
                nameof(PreventMoveOrderOnPlacementCancel),
                nameof(AllowCameraMovementWithModifiers),
                nameof(EnableResolutionAwareExtendedZoom),
                nameof(HdMarketView),
            };
            foreach (string propertyName in enabledByDefault)
                settings.ResetSlotsWith(propertyName, () => true);

            settings
                .ResetSlotsWith(
                    nameof(StatisticsTeamBadgeMode),
                    () => SurrenderPolicy.DefaultStatisticsTeamBadgeMode)
                .ResetSlotsWith(
                    nameof(MarketGoodsOrder),
                    () => MarketGoodsOrderDefinition.CreateHdOrder())
                .ResetSlotsWith(
                    nameof(MultiplayerSafetyCompatibilityReport),
                    () => null)
                .RequireReport(
                    nameof(MultiplayerSafetyCompatibilityReport),
                    value => string.Equals(
                        value as string,
                        MultiplayerSafetyPolicy.CompatibilityToken,
                        StringComparison.Ordinal))
                .ResetSlotsWith(
                    nameof(PitchMoatLineCompatibilityReport),
                    () => null)
                .RequireReport(
                    nameof(PitchMoatLineCompatibilityReport),
                    value => string.Equals(
                        value as string,
                        PitchMoatLines.PitchMoatLinesFeature.CompatibilityToken,
                        StringComparison.Ordinal))
                .WhenLocalPlayerResolved(playerId => TrySetLocalPlayerId(playerId));
        }

        internal BugfixesAndQoLViewModel(
            bool legacySomeSettingsLoaded,
            SteamInviteBlacklistStore steamInviteBlacklist,
            ManualLogSource log,
            ConfigEntry<bool> startupUiReadinessGuard)
        {
            this.startupUiReadinessGuard = startupUiReadinessGuard ?? throw new ArgumentNullException(nameof(startupUiReadinessGuard));
            this.steamInviteBlacklist = steamInviteBlacklist ?? throw new ArgumentNullException(nameof(steamInviteBlacklist));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            SettingsPresentation = new ModSettingsPresentation(CancelHealthBarCapture);
            // Both publishers and the registered settings model live for the process lifetime.
            // No component teardown subscription and no per-frame polling are needed.
            ((System.ComponentModel.INotifyPropertyChanged)this).PropertyChanged += OnSettingsPresentationPropertyChanged;
            APIShared.ModSettings.ModSettingsSearchCatalog.SourceChanged += OnSettingsSearchSourceChanged;
            LegacyModWarningVisibility = legacySomeSettingsLoaded ? Visibility.Visible : Visibility.Collapsed;
            ResetToDefaultCommand = new RelayCommand(ResetToDefault);
            RestoreHdMarketOrderCommand = new RelayCommand(RestoreHdMarketOrder);
            ClearSteamInviteBlacklistCommand = new RelayCommand(
                ConfirmClearSteamInviteBlacklist,
                CanClearSteamInviteBlacklist);
            AssignHealthBarHotkeyCommand = new RelayCommand(BeginHealthBarCapture);
            ClearHealthBarHotkeyCommand = new RelayCommand(() =>
            {
                CancelHealthBarCapture();
                HealthBarHotkey = 0;
            });
            HealthBarHotkeyInputCommand = new ParameterRelayCommand(CaptureHealthBarHotkey);
            steamInviteBlacklist.Changed += OnSteamInviteBlacklistChanged;
        }

        public string EnableRuinTerrainSideFixText => SerpLocalization.Get("BugfixesAndQoL.EnableRuinTerrainSideFix");
        public string EnableRuinTerrainSideFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableRuinTerrainSideFixHelp");
        [PresetLocal]
        public bool EnableRuinTerrainSideFix
        {
            get => enableRuinTerrainSideFix;
            set => SetSetting(ref enableRuinTerrainSideFix, value, nameof(EnableRuinTerrainSideFix));
        }

        public string EnableAttackHereModeFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAttackHereModeFix");
        public string EnableAttackHereModeFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAttackHereModeFixHelp");
        [PresetLocal]
        public bool EnableAttackHereModeFix
        {
            get => enableAttackHereModeFix;
            set => SetSetting(ref enableAttackHereModeFix, value, nameof(EnableAttackHereModeFix));
        }

        public string EnableCustomLordNervousSpeechFixText => SerpLocalization.Get("BugfixesAndQoL.EnableCustomLordNervousSpeechFix");
        public string EnableCustomLordNervousSpeechFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableCustomLordNervousSpeechFixHelp");
        [PresetLocal]
        public bool EnableCustomLordNervousSpeechFix
        {
            get => enableCustomLordNervousSpeechFix;
            set => SetSetting(ref enableCustomLordNervousSpeechFix, value, nameof(EnableCustomLordNervousSpeechFix));
        }

        public string EnableEditorRegionRefreshText => SerpLocalization.Get("BugfixesAndQoL.EnableEditorRegionRefresh");
        public string EnableEditorRegionRefreshHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableEditorRegionRefreshHelp");
        [SyncHostOnly]
        public bool EnableEditorRegionRefresh
        {
            get => enableEditorRegionRefresh;
            set => SetSetting(ref enableEditorRegionRefresh, value, nameof(EnableEditorRegionRefresh));
        }

        public string EnableMultiplayerAutosaveDeferralText => SerpLocalization.Get("BugfixesAndQoL.EnableMultiplayerAutosaveDeferral");
        public string EnableMultiplayerAutosaveDeferralHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableMultiplayerAutosaveDeferralHelp");
        [SyncHostOnly]
        public bool EnableMultiplayerAutosaveDeferral
        {
            get => enableMultiplayerAutosaveDeferral;
            set => SetSetting(ref enableMultiplayerAutosaveDeferral, value, nameof(EnableMultiplayerAutosaveDeferral));
        }

        public string EnableAiSelectionRepairText => SerpLocalization.Get("BugfixesAndQoL.EnableAiSelectionRepair");
        public string EnableAiSelectionRepairHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiSelectionRepairHelp");
        [SyncHostOnly]
        public bool EnableAiSelectionRepair
        {
            get => enableAiSelectionRepair;
            set => SetSetting(ref enableAiSelectionRepair, value, nameof(EnableAiSelectionRepair));
        }

        public string EnableStartupUiReadinessGuardText => SerpLocalization.Get("BugfixesAndQoL.EnableStartupUiReadinessGuard");
        public string EnableStartupUiReadinessGuardHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableStartupUiReadinessGuardHelp");

        // Startup uses BepInEx configuration before the normal preset system is available.
        public bool EnableStartupUiReadinessGuard
        {
            get => startupUiReadinessGuard.Value;
            set
            {
                if (!CanMutateSetting() || EnableStartupUiReadinessGuard == value)
                    return;

                startupUiReadinessGuard.Value = value;
                OnPropertyChanged(nameof(EnableStartupUiReadinessGuard));
            }
        }

        public string KeepFixesSuppressMessagesLocalText => SerpLocalization.Get("BugfixesAndQoL.KeepFixesSuppressMessagesLocal");
        public string KeepFixesSuppressMessagesLocalHelpText => SerpLocalization.Get("BugfixesAndQoL.KeepFixesSuppressMessagesLocalHelp");
        [PresetLocal]
        public bool KeepFixesSuppressMessagesLocal
        {
            get => keepFixesSuppressMessagesLocal;
            set => SetSetting(ref keepFixesSuppressMessagesLocal, value, nameof(KeepFixesSuppressMessagesLocal));
        }

        public string EnableCompactLobbyChatText => SerpLocalization.Get("BugfixesAndQoL.EnableCompactLobbyChat");
        public string EnableCompactLobbyChatHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableCompactLobbyChatHelp");
        [APIShared.ModSettings.PresetLocal]
        public bool EnableCompactLobbyChat
        {
            get => enableCompactLobbyChat;
            set => SetSetting(ref enableCompactLobbyChat, value, nameof(EnableCompactLobbyChat));
        }

        public string EnableLocalAutosaveText => SerpLocalization.Get("BugfixesAndQoL.EnableLocalAutosave");
        public string EnableLocalAutosaveHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableLocalAutosaveHelp");
        [APIShared.ModSettings.PresetLocal]
        public bool EnableLocalAutosave
        {
            get => enableLocalAutosave;
            set => SetSetting(ref enableLocalAutosave, value, nameof(EnableLocalAutosave));
        }

        public string EnableLordAndMapListEnhancementsText => SerpLocalization.Get("BugfixesAndQoL.EnableLordAndMapListEnhancements");
        public string EnableLordAndMapListEnhancementsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableLordAndMapListEnhancementsHelp");
        [APIShared.ModSettings.PresetLocal]
        public bool EnableLordAndMapListEnhancements
        {
            get => enableLordAndMapListEnhancements;
            set => SetSetting(ref enableLordAndMapListEnhancements, value, nameof(EnableLordAndMapListEnhancements));
        }

        public string EnableMissingMapSaveRecoveryText => SerpLocalization.Get("BugfixesAndQoL.EnableMissingMapSaveRecovery");
        public string EnableMissingMapSaveRecoveryHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableMissingMapSaveRecoveryHelp");
        [APIShared.ModSettings.PresetLocal]
        public bool EnableMissingMapSaveRecovery
        {
            get => enableMissingMapSaveRecovery;
            set => SetSetting(ref enableMissingMapSaveRecovery, value, nameof(EnableMissingMapSaveRecovery));
        }

        public string EnableRandomOpponentSelectionEnhancementsText => SerpLocalization.Get("BugfixesAndQoL.EnableRandomOpponentSelectionEnhancements");
        public string EnableRandomOpponentSelectionEnhancementsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableRandomOpponentSelectionEnhancementsHelp");
        [SyncHostOnly]
        public bool EnableRandomOpponentSelectionEnhancements
        {
            get => enableRandomOpponentSelectionEnhancements;
            set => SetSetting(ref enableRandomOpponentSelectionEnhancements, value, nameof(EnableRandomOpponentSelectionEnhancements));
        }

        public string EnableMultiplayerStartupStateFixText => SerpLocalization.Get("BugfixesAndQoL.EnableMultiplayerStartupStateFix");
        public string EnableMultiplayerStartupStateFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableMultiplayerStartupStateFixHelp");
        [SyncHostOnly]
        public bool EnableMultiplayerStartupStateFix
        {
            get => enableMultiplayerStartupStateFix;
            set => SetSetting(ref enableMultiplayerStartupStateFix, value, nameof(EnableMultiplayerStartupStateFix));
        }

        public string EnablePeaceTimeGameplayFixesText => SerpLocalization.Get("BugfixesAndQoL.EnablePeaceTimeGameplayFixes");
        public string EnablePeaceTimeGameplayFixesHelpText => SerpLocalization.Get("BugfixesAndQoL.EnablePeaceTimeGameplayFixesHelp");
        [SyncHostOnly]
        public bool EnablePeaceTimeGameplayFixes
        {
            get => enablePeaceTimeGameplayFixes;
            set => SetSetting(ref enablePeaceTimeGameplayFixes, value, nameof(EnablePeaceTimeGameplayFixes));
        }

        public RelayCommand ResetToDefaultCommand { get; }
        public RelayCommand RestoreHdMarketOrderCommand { get; }
        public RelayCommand ClearSteamInviteBlacklistCommand { get; }
        public RelayCommand AssignHealthBarHotkeyCommand { get; }
        public RelayCommand ClearHealthBarHotkeyCommand { get; }
        public ICommand HealthBarHotkeyInputCommand { get; }
        public ObservableCollection<MarketGoodOrderItemViewModel> MarketGoodsOrderItems { get; } =
            new ObservableCollection<MarketGoodOrderItemViewModel>();
        public Visibility LegacyModWarningVisibility { get; }
        public string LegacyModWarningText => SerpLocalization.Get(SerpLocalization.LegacySomeSettingsWarning);
        public string EnableModText => SerpLocalization.Get(SerpLocalization.EnableMod);
        public string EnableClientFeaturesText => SerpLocalization.Get("BugfixesAndQoL.EnableClientFeatures");
        public string EnableClientFeaturesHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableClientFeaturesHelp");
        public string EnableAutoSendText => SerpLocalization.Get("BugfixesAndQoL.EnableAutoSend");
        public string EnableAutoSendHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAutoSendHelp");
        public string EnableHostFeaturesText => SerpLocalization.Get("BugfixesAndQoL.EnableHostFeatures");
        public string EnableHostFeaturesHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableHostFeaturesHelp");
        public string ResetToDefaultText => SerpLocalization.Get(SerpLocalization.ResetToDefault);
        public string QolTitleText => SerpLocalization.Get("BugfixesAndQoL.QolTitle");
        public string EnableMoatTerrainRestorationText => SerpLocalization.Get("BugfixesAndQoL.EnableMoatTerrainRestoration");
        public string EnableMoatTerrainRestorationHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableMoatTerrainRestorationHelp");
        public string EnableWallDepositRestorationText => SerpLocalization.Get("BugfixesAndQoL.EnableWallDepositRestoration");
        public string EnableWallDepositRestorationHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableWallDepositRestorationHelp");
        public string AlignExistingCrenelsText => SerpLocalization.Get("BugfixesAndQoL.AlignExistingCrenels");
        public string AlignExistingCrenelsInEditorText => SerpLocalization.Get("BugfixesAndQoL.AlignExistingCrenelsInEditor");
        public string AlignExistingCrenelsInEditorHelpText => SerpLocalization.Get("BugfixesAndQoL.AlignExistingCrenelsInEditorHelp");
        public string AlignExistingCrenelsOnSaveLoadText => SerpLocalization.Get("BugfixesAndQoL.AlignExistingCrenelsOnSaveLoad");
        public string AlignExistingCrenelsOnSaveLoadHelpText => SerpLocalization.Get("BugfixesAndQoL.AlignExistingCrenelsOnSaveLoadHelp");
        public string AlignExistingCrenelsOnMapStartText => SerpLocalization.Get("BugfixesAndQoL.AlignExistingCrenelsOnMapStart");
        public string AlignExistingCrenelsOnMapStartHelpText => SerpLocalization.Get("BugfixesAndQoL.AlignExistingCrenelsOnMapStartHelp");
        public string EnableOccupiedWallDemolitionText => SerpLocalization.Get("BugfixesAndQoL.EnableOccupiedWallDemolition");
        public string EnableOccupiedWallDemolitionHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableOccupiedWallDemolitionHelp");
        public string EmptyStockpileLimitText => SerpLocalization.Get("BugfixesAndQoL.EmptyStockpileLimit");
        public string EmptyStockpileLimitHelpText => SerpLocalization.Get("BugfixesAndQoL.EmptyStockpileLimitHelp");
        public string EmptyGranaryArmouryLimitText => SerpLocalization.Get("BugfixesAndQoL.EmptyGranaryArmouryLimit");
        public string EmptyGranaryArmouryLimitHelpText => SerpLocalization.Get("BugfixesAndQoL.EmptyGranaryArmouryLimitHelp");
        public string EnableTreeBlightDecayFixText => SerpLocalization.Get("BugfixesAndQoL.EnableTreeBlightDecayFix");
        public string EnableTreeBlightDecayFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableTreeBlightDecayFixHelp");

        public string EnableDrawbridgeDestructionFixText => SerpLocalization.Get("BugfixesAndQoL.EnableDrawbridgeDestructionFix");
        public string EnableDrawbridgeDestructionFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableDrawbridgeDestructionFixHelp");
        public string EnableSiegeCrewDuplicationFixText => SerpLocalization.Get("BugfixesAndQoL.EnableSiegeCrewDuplicationFix");
        public string EnableSiegeCrewDuplicationFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableSiegeCrewDuplicationFixHelp");
        public string EnableSiegeCrewFireLossFixText => SerpLocalization.Get("BugfixesAndQoL.EnableSiegeCrewFireLossFix");
        public string EnableSiegeCrewFireLossFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableSiegeCrewFireLossFixHelp");
        public string EnableGatehouseLivingCaptureFixText => SerpLocalization.Get("BugfixesAndQoL.EnableGatehouseLivingCaptureFix");
        public string EnableAssassinCapturedGateProtectionFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAssassinCapturedGateProtectionFix");
        public string EnableAssassinCapturedGateProtectionFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAssassinCapturedGateProtectionFixHelp");
        public string EnableGatehouseLivingCaptureFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableGatehouseLivingCaptureFixHelp");
        public string FixesTitleText => SerpLocalization.Get("BugfixesAndQoL.FixesTitle");
        public string PossibleFixesTitleText => SerpLocalization.Get("BugfixesAndQoL.PossibleFixesTitle");
        public string EnableWorkshopIdleDelayFixText => SerpLocalization.Get("BugfixesAndQoL.EnableWorkshopIdleDelayFix");
        public string RemoveAIKeepRangeLimitText => SerpLocalization.Get("BugfixesAndQoL.RemoveAIKeepRangeLimit");
        public string RemoveAIKeepRangeLimitHelpText => SerpLocalization.Get("BugfixesAndQoL.RemoveAIKeepRangeLimitHelp");
        public string EnableWorkshopIdleDelayFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableWorkshopIdleDelayFixHelp");
        public string EnableBakerMillerBreaksText => SerpLocalization.Get("BugfixesAndQoL.EnableBakerMillerBreaks");
        public string EnableBakerMillerBreaksHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableBakerMillerBreaksHelp");
        public string InterfaceTitleText => SerpLocalization.Get("BugfixesAndQoL.InterfaceTitle");
        public string DisplayTitleText => SerpLocalization.Get("BugfixesAndQoL.DisplayTitle");
        public string AiAivTitleText => SerpLocalization.Get("BugfixesAndQoL.AiAivTitle");
        public string AiEconomyProtectionTitleText => SerpLocalization.Get(SerpLocalization.AiEconomyProtectionTitle);
        public string PreventAIPauseText => SerpLocalization.Get(SerpLocalization.PreventAIPause);
        public string PreventAIPauseHelpText => SerpLocalization.Get(SerpLocalization.PreventAIPauseHelp);
        public string PreventEmergencyDemolitionText => SerpLocalization.Get(SerpLocalization.PreventEmergencyDemolition);
        public string PreventEmergencyDemolitionHelpText => SerpLocalization.Get(SerpLocalization.PreventEmergencyDemolitionHelp);
        public string PreventHovelDeletionText => SerpLocalization.Get(SerpLocalization.PreventHovelDeletion);
        public string PreventHovelDeletionHelpText => SerpLocalization.Get(SerpLocalization.PreventHovelDeletionHelp);
        public string AllowAiStablesWithoutAccessText => SerpLocalization.Get(SerpLocalization.AllowAiStablesWithoutAccess);
        public string AllowAiStablesWithoutAccessHelpText => SerpLocalization.Get(SerpLocalization.AllowAiStablesWithoutAccessHelp);
        public string InaccessibleAIBuildingDemolitionProtectionText => SerpLocalization.Get(SerpLocalization.InaccessibleAIBuildingDemolitionProtection);
        public string InaccessibleAIBuildingDemolitionProtectionHelpText => SerpLocalization.Get(SerpLocalization.InaccessibleAIBuildingDemolitionProtectionHelp);
        public string InaccessibleAIBuildingDemolitionProtectionValueText
        {
            get
            {
                switch (InaccessibleAIBuildingDemolitionProtection)
                {
                    case TemporaryGateBlockagePolicy.VanillaMode:
                        return SerpLocalization.Get(SerpLocalization.InaccessibleAIBuildingDemolitionModeVanilla);
                    case TemporaryGateBlockagePolicy.AlwaysPreventMode:
                        return SerpLocalization.Get(SerpLocalization.InaccessibleAIBuildingDemolitionModeAlways);
                    default:
                        return SerpLocalization.Get(SerpLocalization.InaccessibleAIBuildingDemolitionModeTemporary);
                }
            }
        }
        public string EnableAiMarketOverbuyFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAiMarketOverbuyFix");
        public string EnableAiProcurementText => SerpLocalization.Get("BugfixesAndQoL.EnableAiProcurement");
        public string EnableWorkshopTradeText => SerpLocalization.Get("BugfixesAndQoL.EnableWorkshopTrade");
        public string EnableAiDynamicOxenText => SerpLocalization.Get("BugfixesAndQoL.EnableAiDynamicOxen");
        public string LimitFireDiversionText => SerpLocalization.Get("BugfixesAndQoL.LimitFireDiversion");
        public string AiDefenseOnlyText => SerpLocalization.Get("BugfixesAndQoL.AiDefenseOnly");
        public string AiProcessorsOnlyText => SerpLocalization.Get("BugfixesAndQoL.AiProcessorsOnly");
        public string AiHousingReserveText => SerpLocalization.Get("BugfixesAndQoL.AiHousingReserve");
        public string AiCampReserveText => SerpLocalization.Get("BugfixesAndQoL.AiCampReserve");
        public string AiDoorRecoveryText => SerpLocalization.Get("BugfixesAndQoL.AiDoorRecovery");
        public string AiReservesText => SerpLocalization.Get("BugfixesAndQoL.AiReserves");
        public string AiTowerEnginesText => SerpLocalization.Get("BugfixesAndQoL.AiTowerEngines");
        public string AiSiegeCoordinationText => SerpLocalization.Get("BugfixesAndQoL.AiSiegeCoordination");
        public string AiRebuildText => SerpLocalization.Get("BugfixesAndQoL.AiRebuild");
        public string AiVacantPostsText => SerpLocalization.Get("BugfixesAndQoL.AiVacantPosts");
        public string AiTentSitesText => SerpLocalization.Get("BugfixesAndQoL.AiTentSites");
        public string AiTentCrewText => SerpLocalization.Get("BugfixesAndQoL.AiTentCrew");
        public string AiTentRecruitText => SerpLocalization.Get("BugfixesAndQoL.AiTentRecruit");
        public string AiKeepStoresText => SerpLocalization.Get("BugfixesAndQoL.AiKeepStores");
        public string EnableAiPostBalanceText => SerpLocalization.Get("BugfixesAndQoL.EnableAiPostBalance");
        public string EnableAiMarketOverbuyFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiMarketOverbuyFixHelp");
        public string EnableAiProcurementHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiProcurementHelp");
        public string EnableWorkshopTradeHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableWorkshopTradeHelp");
        public string EnableAiDynamicOxenHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiDynamicOxenHelp");
        public string LimitFireDiversionHelpText => SerpLocalization.Get("BugfixesAndQoL.LimitFireDiversionHelp");
        public string AiDefenseOnlyHelpText => SerpLocalization.Get("BugfixesAndQoL.AiDefenseOnlyHelp");
        public string AiProcessorsOnlyHelpText => SerpLocalization.Get("BugfixesAndQoL.AiProcessorsOnlyHelp");
        public string AiHousingReserveHelpText => SerpLocalization.Get("BugfixesAndQoL.AiHousingReserveHelp");
        public string AiCampReserveHelpText => SerpLocalization.Get("BugfixesAndQoL.AiCampReserveHelp");
        public string AiDoorRecoveryHelpText => SerpLocalization.Get("BugfixesAndQoL.AiDoorRecoveryHelp");
        public string AiReservesHelpText => SerpLocalization.Get("BugfixesAndQoL.AiReservesHelp");
        public string AiTowerEnginesHelpText => SerpLocalization.Get("BugfixesAndQoL.AiTowerEnginesHelp");
        public string AiSiegeCoordinationHelpText => SerpLocalization.Get("BugfixesAndQoL.AiSiegeCoordinationHelp");
        public string AiRebuildHelpText => SerpLocalization.Get("BugfixesAndQoL.AiRebuildHelp");
        public string AiVacantPostsHelpText => SerpLocalization.Get("BugfixesAndQoL.AiVacantPostsHelp");
        public string AiTentSitesHelpText => SerpLocalization.Get("BugfixesAndQoL.AiTentSitesHelp");
        public string AiTentCrewHelpText => SerpLocalization.Get("BugfixesAndQoL.AiTentCrewHelp");
        public string AiTentRecruitHelpText => SerpLocalization.Get("BugfixesAndQoL.AiTentRecruitHelp");
        public string AiKeepStoresHelpText => SerpLocalization.Get("BugfixesAndQoL.AiKeepStoresHelp");
        public string EnableAiPostBalanceHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiPostBalanceHelp");
        public string EnableAiStoneReserveFixText => SerpLocalization.Get(SerpLocalization.EnableAiStoneReserveFix);
        public string EnableAiSellThresholdFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAiSellThresholdFix");
        public string EnableAiSellThresholdFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiSellThresholdFixHelp");
        public string EnableAiStoneReserveFixHelpText => SerpLocalization.Get(SerpLocalization.EnableAiStoneReserveFixHelp);
        public string EnableAiRaidTunnelersText => SerpLocalization.Get("BugfixesAndQoL.EnableAiRaidTunnelers");
        public string EnableAiRaidTunnelersHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiRaidTunnelersHelp");
        public string EnableAiRaidRetargetFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAiRaidRetargetFix");
        public string EnableAiRaidRetargetFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiRaidRetargetFixHelp");
        public string EnableAiEngageTargetFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAiEngageTargetFix");
        public string EnableAiEngageTargetFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiEngageTargetFixHelp");
        public string EnableAiDefensePatrolFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAiDefensePatrolFix");
        public string EnableAiOutpostRetargetFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAiOutpostRetargetFix");
        public string EnableAiDefensePatrolFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiDefensePatrolFixHelp");
        public string EnableAiOutpostRetargetFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiOutpostRetargetFixHelp");
        public string EnableAiWallTargetingFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAiWallTargetingFix");
        public string EnableAiWallTargetingFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAiWallTargetingFixHelp");
        public string EnableAivDefenderPositionFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAivDefenderPositionFix");
        public string EnableAivDefenderPositionFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAivDefenderPositionFixHelp");
        public string FixAIPreplacedMapBuildingsText => SerpLocalization.Get("BugfixesAndQoL.FixAIPreplacedMapBuildings");
        public string FixAIPreplacedMapBuildingsHelpText => SerpLocalization.Get("BugfixesAndQoL.FixAIPreplacedMapBuildingsHelp");
        public string FixAITowerRepairText => SerpLocalization.Get("BugfixesAndQoL.FixAITowerRepair");
        public string FixAITowerRepairHelpText => SerpLocalization.Get("BugfixesAndQoL.FixAITowerRepairHelp");
        public string BetterAIOverbuildRulesText => SerpLocalization.Get("BugfixesAndQoL.BetterAIOverbuildRules");
        public string BetterAIOverbuildRulesHelpText => SerpLocalization.Get("BugfixesAndQoL.BetterAIOverbuildRulesHelp");
        public string TroopMovementTitleText => SerpLocalization.Get("BugfixesAndQoL.TroopMovementTitle");
        public string PlagueTitleText => SerpLocalization.Get("BugfixesAndQoL.PlagueTitle");
        public string GameplayTitleText => SerpLocalization.Get("BugfixesAndQoL.GameplayTitle");
        public string EnableSingleBuildingPauseText => SerpLocalization.Get(SerpLocalization.EnableSingleBuildingPause);
        public string EnableSingleBuildingPauseHelpText => SerpLocalization.Get(SerpLocalization.EnableSingleBuildingPauseHelp);
        public string EnableNearestWaterboyTargetingText => SerpLocalization.Get(SerpLocalization.EnableNearestWaterboyTargeting);
        public string EnableNearestWaterboyTargetingHelpText => SerpLocalization.Get(SerpLocalization.EnableNearestWaterboyTargetingHelp);
        public string EnableShiftRepairAllBuildingsText => SerpLocalization.Get("BugfixesAndQoL.EnableShiftRepairAllBuildings");
        public string EnableShiftRepairAllBuildingsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableShiftRepairAllBuildingsHelp");
        public string EnableQuarryPileRelocationText => SerpLocalization.Get(SerpLocalization.EnableQuarryPileRelocation);
        public string EnableQuarryPileRelocationHelpText => SerpLocalization.Get(SerpLocalization.EnableQuarryPileRelocationHelp);
        public string EnableCenteredGatehouseDistanceFixText => SerpLocalization.Get("BugfixesAndQoL.EnableCenteredGatehouseDistanceFix");
        public string EnableCenteredGatehouseDistanceFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableCenteredGatehouseDistanceFixHelp");
        public string MultiplayerTitleText => SerpLocalization.Get("BugfixesAndQoL.MultiplayerTitle");
        public string AllowFullAiMultiplayerLobbyText => SerpLocalization.Get("BugfixesAndQoL.AllowFullAiMultiplayerLobby");
        public string AllowFullAiMultiplayerLobbyHelpText => SerpLocalization.Get("BugfixesAndQoL.AllowFullAiMultiplayerLobbyHelp");
        public string ShowMpAdvancedSettingsInSingleplayerText => SerpLocalization.Get("BugfixesAndQoL.ShowMpAdvancedSettingsInSingleplayer");
        public string ShowMpAdvancedSettingsInSingleplayerHelpText => SerpLocalization.Get("BugfixesAndQoL.ShowMpAdvancedSettingsInSingleplayerHelp");
        public string EnableCtrlSingleMarketTradeText => SerpLocalization.Get(SerpLocalization.EnableCtrlSingleMarketTrade);
        public string EnableCtrlSingleMarketTradeHelpText => SerpLocalization.Get(SerpLocalization.EnableCtrlSingleMarketTradeHelp);
        public string EnableAllyGoodsAmountModifiersText => SerpLocalization.Get(SerpLocalization.EnableAllyGoodsAmountModifiers);
        public string EnableAllyGoodsAmountModifiersHelpText => SerpLocalization.Get(SerpLocalization.EnableAllyGoodsAmountModifiersHelp);
        public string EnableMultiplayerGameSpeedChangesText => SerpLocalization.Get(SerpLocalization.EnableMultiplayerGameSpeedChanges);
        public string EnableMultiplayerGameSpeedChangesHelpText => SerpLocalization.Get(SerpLocalization.EnableMultiplayerGameSpeedChangesHelp);
        public string MultiplayerGameSpeedMaximumText => SerpLocalization.Get("BugfixesAndQoL.SettingsRework.MaximumGameSpeed");
        public string MultiplayerGameSpeedMaximumHelpText => SerpLocalization.Get(SerpLocalization.MultiplayerGameSpeedMaximumHelp);
        public string[] MultiplayerTimeControlPermissionOptions => new[]
        {
            SerpLocalization.Get(SerpLocalization.MultiplayerTimeControlDisabled),
            SerpLocalization.Get(SerpLocalization.MultiplayerTimeControlOnlyHost),
            SerpLocalization.Get(SerpLocalization.MultiplayerTimeControlEveryone)
        };
        public string EnableShiftGameSpeedStepsText => SerpLocalization.Get(SerpLocalization.EnableShiftGameSpeedSteps);
        public string EnableShiftGameSpeedStepsHelpText => SerpLocalization.Get(SerpLocalization.EnableShiftGameSpeedStepsHelp);
        public string EnableFixesModCorrectionsText => SerpLocalization.Get("BugfixesAndQoL.EnableFixesModCorrections");
        public string EnableFixesModCorrectionsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableFixesModCorrectionsHelp");
        public string EnableResyncHostKickText => SerpLocalization.Get("BugfixesAndQoL.EnableResyncHostKick");
        public string EnableResyncHostKickHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableResyncHostKickHelp");
        public string EnableAbruptHostMigrationFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAbruptHostMigrationFix");
        public string EnableAbruptHostMigrationFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAbruptHostMigrationFixHelp");
        public string EnableConnectionRecoverySaveText => SerpLocalization.Get("BugfixesAndQoL.EnableConnectionRecoverySave");
        public string EnableConnectionRecoverySaveHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableConnectionRecoverySaveHelp");
        public string EnableReturnToMultiplayerLobbyText => SerpLocalization.Get("BugfixesAndQoL.EnableReturnToMultiplayerLobby");
        public string EnableReturnToMultiplayerLobbyHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableReturnToMultiplayerLobbyHelp");
        public string EnableIngameMultiplayerSaveLoadingText => SerpLocalization.Get("BugfixesAndQoL.EnableIngameMultiplayerSaveLoading");
        public string EnableIngameMultiplayerSaveLoadingHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableIngameMultiplayerSaveLoadingHelp");
        public string CustomTrailsTitleText => SerpLocalization.Get("BugfixesAndQoL.CustomTrailsTitle");
        public string EnableMinimapCursorFollowFixText => SerpLocalization.Get("BugfixesAndQoL.EnableMinimapCursorFollowFix");
        public string EnableMinimapCursorFollowFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableMinimapCursorFollowFixHelp");
        public string EnableCompleteNotificationSkipOnClickText => SerpLocalization.Get("BugfixesAndQoL.EnableCompleteNotificationSkipOnClick");
        public string EnableCompleteNotificationSkipOnClickHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableCompleteNotificationSkipOnClickHelp");
        public string EnableNotificationLastFrameText => SerpLocalization.Get("BugfixesAndQoL.EnableNotificationLastFrame");
        public string EnableNotificationLastFrameHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableNotificationLastFrameHelp");
        public string EnableMarketKeyMainMenuFixText => SerpLocalization.Get("BugfixesAndQoL.EnableMarketKeyMainMenuFix");
        public string EnableMarketKeyMainMenuFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableMarketKeyMainMenuFixHelp");
        public string EnableAutoTradeSellZeroFixText => SerpLocalization.Get("BugfixesAndQoL.EnableAutoTradeSellZeroFix");
        public string EnableAutoTradeSellZeroFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAutoTradeSellZeroFixHelp");
        public string EnableEnemyProximityBulldozeCursorFixText => SerpLocalization.Get("BugfixesAndQoL.EnableEnemyProximityBulldozeCursorFix");
        public string EnableEnemyProximityBulldozeCursorFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableEnemyProximityBulldozeCursorFixHelp");
        public string EnableIngameSteamInvitePromptText => SerpLocalization.Get("BugfixesAndQoL.EnableIngameSteamInvitePrompt");
        public string EnableIngameSteamInvitePromptHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableIngameSteamInvitePromptHelp");
        public string ClearSteamInviteBlacklistText => SerpLocalization.Get("BugfixesAndQoL.ClearSteamInviteBlacklist");
        public string ClearSteamInviteBlacklistHelpText => SerpLocalization.Get("BugfixesAndQoL.ClearSteamInviteBlacklistHelp");
        public string ShowSelectedUnitHealthText => SerpLocalization.Get("BugfixesAndQoL.ShowSelectedUnitHealth");
        public string ShowSelectedUnitHealthHelpText => SerpLocalization.Get("BugfixesAndQoL.ShowSelectedUnitHealthHelp");
        public string ShowForeignTroopHudText => SerpLocalization.Get("BugfixesAndQoL.ShowForeignTroopHud");
        public string ShowForeignTroopHudHelpText => SerpLocalization.Get("BugfixesAndQoL.ShowForeignTroopHudHelp");
        public string ImprovedBuildPreviewText => SerpLocalization.Get("BugfixesAndQoL.ImprovedBuildPreview");
        public string ImprovedBuildPreviewHelpText => SerpLocalization.Get("BugfixesAndQoL.ImprovedBuildPreviewHelp");
        public string PitchMoatLinesText => SerpLocalization.Get("BugfixesAndQoL.PitchMoatLines");
        public string PitchMoatLinesHelpText => SerpLocalization.Get("BugfixesAndQoL.PitchMoatLinesHelp");
        public string EnableAreaDemolitionText => SerpLocalization.Get("BugfixesAndQoL.EnableAreaDemolition");
        public string EnableAreaDemolitionHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAreaDemolitionHelp");
        public string EnableAreaConstructionText => SerpLocalization.Get("BugfixesAndQoL.EnableAreaConstruction");
        public string EnableAreaConstructionHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableAreaConstructionHelp");
        public string DamagedHealthBarsHotkeyText => SerpLocalization.Get("BugfixesAndQoL.DamagedHealthBarsHotkey");
        public string DamagedHealthBarsHotkeyHelpText => SerpLocalization.Get("BugfixesAndQoL.DamagedHealthBarsHotkeyHelp");
        public string DamagedHealthBarsCaptureText => SerpLocalization.Get("BugfixesAndQoL.DamagedHealthBarsCapture");
        public string DamagedHealthBarsClearText => SerpLocalization.Get("BugfixesAndQoL.DamagedHealthBarsClear");
        public string DamagedHealthBarsCaptureHelpText => SerpLocalization.Get("BugfixesAndQoL.DamagedHealthBarsCaptureHelp");
        public string DamagedHealthBarsClearHelpText => SerpLocalization.Get("BugfixesAndQoL.DamagedHealthBarsClearHelp");
        public string DamagedHealthBarsCapturePromptText => SerpLocalization.Get("BugfixesAndQoL.DamagedHealthBarsCapturePrompt");
        public string DamagedHealthBarsOffText => SerpLocalization.Get("BugfixesAndQoL.DamagedHealthBarsOff");
        public string ShowCountdownTimersText => SerpLocalization.Get("BugfixesAndQoL.ShowCountdownTimers");
        public string ShowCountdownTimersHelpText => SerpLocalization.Get("BugfixesAndQoL.ShowCountdownTimersHelp");
        public string ImproveYellowLobbyContrastText =>
            SerpLocalization.Get("BugfixesAndQoL.ImproveYellowLobbyContrast");
        public string ImproveYellowLobbyContrastHelpText =>
            SerpLocalization.Get("BugfixesAndQoL.ImproveYellowLobbyContrastHelp");
        public string EnableBriefingNoStartingGoldFixText =>
            SerpLocalization.Get("BugfixesAndQoL.EnableBriefingNoStartingGoldFix");
        public string EnableBriefingNoStartingGoldFixHelpText =>
            SerpLocalization.Get("BugfixesAndQoL.EnableBriefingNoStartingGoldFixHelp");
        public string StatisticsTeamBadgeModeText =>
            SerpLocalization.Get("BugfixesAndQoL.StatisticsTeamBadgeMode");
        public string StatisticsTeamBadgeModeHelpText =>
            SerpLocalization.Get("BugfixesAndQoL.StatisticsTeamBadgeModeHelp");
        public string StatisticsTeamBadgeModeValueText
        {
            get
            {
                switch (StatisticsTeamBadgeMode)
                {
                    case SurrenderPolicy.StatisticsTeamBadgesOff:
                        return SerpLocalization.Get("BugfixesAndQoL.StatisticsTeamBadgeModeOff");
                    case SurrenderPolicy.StatisticsTeamBadgesEasyReadIcons:
                        return SerpLocalization.Get("BugfixesAndQoL.StatisticsTeamBadgeModeEasyReadIcons");
                    default:
                        return SerpLocalization.Get("BugfixesAndQoL.StatisticsTeamBadgeModeVanillaIcons");
                }
            }
        }
        public ImageSource StatisticsTeamBadgeVanillaPreviewIcon =>
            statisticsTeamBadgeVanillaPreviewIcon;
        public Visibility StatisticsTeamBadgeVanillaPreviewVisibility =>
            StatisticsTeamBadgeMode == SurrenderPolicy.StatisticsTeamBadgesVanillaIcons
                ? Visibility.Visible
                : Visibility.Collapsed;
        public Visibility StatisticsTeamBadgeEasyReadPreviewVisibility =>
            StatisticsTeamBadgeMode == SurrenderPolicy.StatisticsTeamBadgesEasyReadIcons
                ? Visibility.Visible
                : Visibility.Collapsed;
        public string EnableTroopHudMiddleClickCameraJumpText =>
            SerpLocalization.Get("BugfixesAndQoL.EnableTroopHudMiddleClickCameraJump");
        public string EnableTroopHudMiddleClickCameraJumpHelpText =>
            SerpLocalization.Get("BugfixesAndQoL.EnableTroopHudMiddleClickCameraJumpHelp");
        public string EnableDisbandedUnitControlGroupCleanupText =>
            SerpLocalization.Get("BugfixesAndQoL.EnableDisbandedUnitControlGroupCleanup");
        public string EnableDisbandedUnitControlGroupCleanupHelpText =>
            SerpLocalization.Get("BugfixesAndQoL.EnableDisbandedUnitControlGroupCleanupHelp");
        public string EnableKeepFlagRotationFixText => SerpLocalization.Get("BugfixesAndQoL.EnableKeepFlagRotationFix");
        public string EnableKeepFlagRotationFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableKeepFlagRotationFixHelp");
        public string EnableTanneryAnimationFixText => SerpLocalization.Get("BugfixesAndQoL.EnableTanneryAnimationFix");
        public string EnableTanneryAnimationFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableTanneryAnimationFixHelp");
        public string EnableCorruptLordDataSpawnFixText => SerpLocalization.Get("BugfixesAndQoL.EnableCorruptLordDataSpawnFix");
        public string EnableCorruptLordDataSpawnFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableCorruptLordDataSpawnFixHelp");
        public string EnablePrebuiltAiWorkshopBothFixText => SerpLocalization.Get("BugfixesAndQoL.EnablePrebuiltAiWorkshopBothFix");
        public string EnablePrebuiltAiWorkshopBothFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnablePrebuiltAiWorkshopBothFixHelp");
        public string EnablePrebuiltAiStorageFixText => SerpLocalization.Get("BugfixesAndQoL.EnablePrebuiltAiStorageFix");
        public string EnablePrebuiltAiStorageFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnablePrebuiltAiStorageFixHelp");
        public string EnableSnake2StockpileAivFixText => SerpLocalization.Get("BugfixesAndQoL.EnableSnake2StockpileAivFix");
        public string EnableSnake2StockpileAivFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableSnake2StockpileAivFixHelp");
        public string EnableTunnelPlacementDistanceFixText => SerpLocalization.Get("BugfixesAndQoL.EnableTunnelPlacementDistanceFix");
        public string EnableTunnelPlacementDistanceFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableTunnelPlacementDistanceFixHelp");
        public string EnableTowerWeaponsOnOccupiedTowersText => SerpLocalization.Get("BugfixesAndQoL.EnableTowerWeaponsOnOccupiedTowers");
        public string EnableTowerWeaponsOnOccupiedTowersHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableTowerWeaponsOnOccupiedTowersHelp");
        public string EnableFairSiegeAmmoRestockText => SerpLocalization.Get("BugfixesAndQoL.EnableFairSiegeAmmoRestock");
        public string EnableFairSiegeAmmoRestockHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableFairSiegeAmmoRestockHelp");
        public string EnableSurrenderAndStatisticsText => SerpLocalization.Get("BugfixesAndQoL.EnableSurrenderAndStatistics");
        public string EnableSurrenderAndStatisticsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableSurrenderAndStatisticsHelp");
        public string EnableLordUnitControlsText => SerpLocalization.Get("BugfixesAndQoL.EnableLordUnitControls");
        public string EnableLordUnitControlsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableLordUnitControlsHelp");
        public string EnableCustomTrailExtremeGoldFixText => SerpLocalization.Get("BugfixesAndQoL.EnableCustomTrailExtremeGoldFix");
        public string EnableCustomTrailExtremeGoldFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableCustomTrailExtremeGoldFixHelp");
        public string EnableTrailCustomizationButtonsText => SerpLocalization.Get(SerpLocalization.EnableTrailCustomizationButtons);
        public string EnableTrailCustomizationButtonsHelpText => SerpLocalization.Get(SerpLocalization.EnableTrailCustomizationButtonsHelp);
        public string ShowLoadSaveDialogControlsText => SerpLocalization.Get("BugfixesAndQoL.ShowLoadSaveDialogControls");
        public string ShowLoadSaveDialogControlsHelpText => SerpLocalization.Get("BugfixesAndQoL.ShowLoadSaveDialogControlsHelp");
        public string EnableSoloMultiplayerSaveLoadingText => SerpLocalization.Get("BugfixesAndQoL.EnableSoloMultiplayerSaveLoading");
        public string EnableSoloMultiplayerSaveLoadingHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableSoloMultiplayerSaveLoadingHelp");
        public string FixSkirmishLoadButtonVisibilityText => SerpLocalization.Get("BugfixesAndQoL.FixSkirmishLoadButtonVisibility");
        public string FixSkirmishLoadButtonVisibilityHelpText => SerpLocalization.Get("BugfixesAndQoL.FixSkirmishLoadButtonVisibilityHelp");
        public string ShowVanillaMapsInEditorText => SerpLocalization.Get("BugfixesAndQoL.ShowVanillaMapsInEditor");
        public string ShowVanillaMapsInEditorHelpText => SerpLocalization.Get("BugfixesAndQoL.ShowVanillaMapsInEditorHelp");
        public string PreserveDisplayResolutionText => SerpLocalization.Get("BugfixesAndQoL.PreserveDisplayResolution");
        public string PreserveDisplayResolutionHelpText => SerpLocalization.Get("BugfixesAndQoL.PreserveDisplayResolutionHelp");
        public string EnableGatehouseTargetMarkerHeightFixText => SerpLocalization.Get("BugfixesAndQoL.EnableGatehouseTargetMarkerHeightFix");
        public string EnableGatehouseTargetMarkerHeightFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableGatehouseTargetMarkerHeightFixHelp");
        public string EnableTroopPanelPageCountFixText => SerpLocalization.Get("BugfixesAndQoL.EnableTroopPanelPageCountFix");
        public string EnableTroopPanelPageCountFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableTroopPanelPageCountFixHelp");
        public string EnableVanillaPerformanceOptimizationsText => SerpLocalization.Get("BugfixesAndQoL.EnableVanillaPerformanceOptimizations");
        public string EnableVanillaPerformanceOptimizationsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableVanillaPerformanceOptimizationsHelp");
        public string EnableProjectileTrailsText => SerpLocalization.Get("BugfixesAndQoL.EnableProjectileTrails");
        public string EnableProjectileTrailsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableProjectileTrailsHelp");
        public string ProjectileTrailLengthText => SerpLocalization.Get("BugfixesAndQoL.ProjectileTrailLength");
        public string ProjectileTrailLengthHelpText => SerpLocalization.Get("BugfixesAndQoL.ProjectileTrailLengthHelp");
        public string ProjectileTrailMaximumText => SerpLocalization.Get("BugfixesAndQoL.ProjectileTrailMaximum");
        public string ProjectileTrailMaximumHelpText => SerpLocalization.Get("BugfixesAndQoL.ProjectileTrailMaximumHelp");
        public string ReplaceStandardProjectileAfterimagesText => SerpLocalization.Get("BugfixesAndQoL.ReplaceStandardProjectileAfterimages");
        public string ReplaceStandardProjectileAfterimagesHelpText => SerpLocalization.Get("BugfixesAndQoL.ReplaceStandardProjectileAfterimagesHelp");
        public string EnableMinimapRefreshThrottleText => SerpLocalization.Get("BugfixesAndQoL.EnableMinimapRefreshThrottle");
        public string EnableMinimapRefreshThrottleHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableMinimapRefreshThrottleHelp");
        public string SpriteSheetMergeModeText => SerpLocalization.Get("BugfixesAndQoL.SpriteSheetMergeMode");
        public string SpriteSheetMergeModeHelpText => SerpLocalization.Get("BugfixesAndQoL.SpriteSheetMergeModeHelp");
        public string[] SpriteSheetMergeModeOptions => new[]
        {
            SerpLocalization.Get("BugfixesAndQoL.SpriteSheetMergeModeAutomatic"),
            SerpLocalization.Get("BugfixesAndQoL.SpriteSheetMergeModeOn"),
            SerpLocalization.Get("BugfixesAndQoL.SpriteSheetMergeModeOff")
        };
        public string AllowMinimapWhilePlacingBuildingText => SerpLocalization.Get(SerpLocalization.AllowMinimapWhilePlacingBuilding);
        public string AllowMinimapWhilePlacingBuildingHelpText => SerpLocalization.Get(SerpLocalization.AllowMinimapWhilePlacingBuildingHelp);
        public string PreventMoveOrderOnPlacementCancelText => SerpLocalization.Get("BugfixesAndQoL.PreventMoveOrderOnPlacementCancel");
        public string PreventMoveOrderOnPlacementCancelHelpText => SerpLocalization.Get("BugfixesAndQoL.PreventMoveOrderOnPlacementCancelHelp");
        public string RememberAiAivSettingsText => SerpLocalization.Get(SerpLocalization.RememberAiAivSettings);
        public string RememberAiAivSettingsHelpText => SerpLocalization.Get(SerpLocalization.RememberAiAivSettingsHelp);
        public string EnableCustomLordListEnhancementsText => SerpLocalization.Get("BugfixesAndQoL.EnableCustomLordListEnhancements");
        public string EnableCustomLordListEnhancementsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableCustomLordListEnhancementsHelp");
        public string EnableWorkshopUploadLordSelectionFixText => SerpLocalization.Get("BugfixesAndQoL.EnableWorkshopUploadLordSelectionFix");
        public string EnableWorkshopUploadLordSelectionFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableWorkshopUploadLordSelectionFixHelp");

        public string EnableHealerAttackCommandFixText => SerpLocalization.Get("BugfixesAndQoL.EnableHealerAttackCommandFix");
        public string EnableHealerAttackCommandFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableHealerAttackCommandFixHelp");
        public string EnableAIQuarryPileTowardsKeepText => SerpLocalization.Get(SerpLocalization.EnableAIQuarryPileTowardsKeep);
        public string EnableAIQuarryPileTowardsKeepHelpText => SerpLocalization.Get(SerpLocalization.EnableAIQuarryPileTowardsKeepHelp);
        public string EnablePlaguePopularityFixText => SerpLocalization.Get(SerpLocalization.EnablePlaguePopularityFix);
        public string EnablePlaguePopularityFixHelpText => SerpLocalization.Get(SerpLocalization.EnablePlaguePopularityFixHelp);
        public string EnablePlagueCloudRemovalFixText => SerpLocalization.Get(SerpLocalization.EnablePlagueCloudRemovalFix);
        public string EnablePlagueCloudRemovalFixHelpText => SerpLocalization.Get(SerpLocalization.EnablePlagueCloudRemovalFixHelp);
        public string EnableStuckApothecaryFixText => SerpLocalization.Get(SerpLocalization.EnableStuckApothecaryFix);
        public string EnableStuckApothecaryFixHelpText => SerpLocalization.Get(SerpLocalization.EnableStuckApothecaryFixHelp);
        public string EnablePlagueTargetReservationFixText => SerpLocalization.Get(SerpLocalization.EnablePlagueTargetReservationFix);
        public string EnablePlagueTargetReservationFixHelpText => SerpLocalization.Get(SerpLocalization.EnablePlagueTargetReservationFixHelp);
        public string AllowCameraMovementWithModifiersText => SerpLocalization.Get(SerpLocalization.AllowCameraMovementWithModifiers);
        public string AllowCameraMovementWithModifiersHelpText => SerpLocalization.Get(SerpLocalization.AllowCameraMovementWithModifiersHelp);
        public string EnableResolutionAwareExtendedZoomText =>
            SerpLocalization.Get("BugfixesAndQoL.EnableResolutionAwareExtendedZoom");
        public string EnableResolutionAwareExtendedZoomHelpText =>
            SerpLocalization.Get("BugfixesAndQoL.EnableResolutionAwareExtendedZoomHelp");
        public string HdMarketViewText => SerpLocalization.Get(SerpLocalization.HdMarketView);
        public string HdMarketViewHelpText => SerpLocalization.Get(SerpLocalization.HdMarketViewHelp);
        public string MarketGoodsOrderTitleText => SerpLocalization.Get(SerpLocalization.MarketGoodsOrderTitle);
        public string MarketGoodsOrderHelpText => SerpLocalization.Get(SerpLocalization.MarketGoodsOrderHelp);
        public string RestoreHdMarketOrderText => SerpLocalization.Get(SerpLocalization.MarketGoodsOrderRestoreHd);
        public string RestoreHdMarketOrderHelpText => SerpLocalization.Get(SerpLocalization.MarketGoodsOrderRestoreHdHelp);

        public bool[] EnableMinimapCursorFollowFixData => enableMinimapCursorFollowFix.Data;
        public bool[] EnableCompleteNotificationSkipOnClickData => enableCompleteNotificationSkipOnClick.Data;
        public bool[] EnableNotificationLastFrameData => enableNotificationLastFrame.Data;
        public bool[] EnableMarketKeyMainMenuFixData => enableMarketKeyMainMenuFix.Data;
        public bool[] EnableAutoTradeSellZeroFixData => enableAutoTradeSellZeroFix.Data;
        public bool[] EnableEnemyProximityBulldozeCursorFixData => enableEnemyProximityBulldozeCursorFix.Data;
        public bool[] EnableIngameSteamInvitePromptData => enableIngameSteamInvitePrompt.Data;
        public bool[] ShowSelectedUnitHealthData => showSelectedUnitHealth.Data;
        public bool[] ShowForeignTroopHudData => showForeignTroopHud.Data;
        public bool[] ShowCountdownTimersData => showCountdownTimers.Data;
        public bool[] ImproveYellowLobbyContrastData => improveYellowLobbyContrast.Data;
        public bool[] EnableBriefingNoStartingGoldFixData => enableBriefingNoStartingGoldFix.Data;
        public int[] StatisticsTeamBadgeModeData => statisticsTeamBadgeMode.Data;
        public bool[] EnableTroopHudMiddleClickCameraJumpData => enableTroopHudMiddleClickCameraJump.Data;
        public bool[] EnableClientFeaturesData => enableClientFeatures.Data;
        public bool[] AllowMinimapWhilePlacingBuildingData => allowMinimapWhilePlacingBuilding.Data;
        public bool[] PreventMoveOrderOnPlacementCancelData => preventMoveOrderOnPlacementCancel.Data;
        public bool[] AllowCameraMovementWithModifiersData => allowCameraMovementWithModifiers.Data;
        public bool[] EnableResolutionAwareExtendedZoomData => enableResolutionAwareExtendedZoom.Data;
        public bool[] HdMarketViewData => hdMarketView.Data;
        public int[][] MarketGoodsOrderData => marketGoodsOrder.Data;
        public string[] MultiplayerSafetyCompatibilityReportData =>
            multiplayerSafetyCompatibilityReportData;
        public string[] PitchMoatLineCompatibilityReportData =>
            pitchMoatLineCompatibilityReportData;

        private bool CanClearSteamInviteBlacklist() =>
            steamInviteBlacklist.Count > 0 || !steamInviteBlacklist.IsUsable;

        private void ConfirmClearSteamInviteBlacklist()
        {
            HUD_ConfirmationPopup.ShowConfirmation(
                SerpLocalization.Get("BugfixesAndQoL.ClearSteamInviteBlacklistConfirm"),
                ClearSteamInviteBlacklist,
                () => { },
                MPConf: MainViewModel.Instance.Show_MultiplayerSetup);
        }

        private void ClearSteamInviteBlacklist()
        {
            if (steamInviteBlacklist.TryClear(out string error))
            {
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/BugfixesAndQoLViewModel/ClearSteamInviteBlacklist.cleared-local-steam-invite", "Cleared the local Steam invite blacklist.");
                return;
            }

            Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLViewModel/ClearSteamInviteBlacklist.could-not-clear-local", $"Could not clear the local Steam invite blacklist: {error}");
        }

        private void OnSteamInviteBlacklistChanged()
        {
            ClearSteamInviteBlacklistCommand.RaiseCanExecuteChanged();
        }

        [SyncPerPlayer]
        public bool EnableMinimapCursorFollowFix
        {
            get => enableMinimapCursorFollowFix.Value;
            set => SetPlayerSetting(enableMinimapCursorFollowFix, value, nameof(EnableMinimapCursorFollowFix));
        }

        [SyncPerPlayer]
        public bool EnableCompleteNotificationSkipOnClick
        {
            get => enableCompleteNotificationSkipOnClick.Value;
            set => SetPlayerSetting(
                enableCompleteNotificationSkipOnClick,
                value,
                nameof(EnableCompleteNotificationSkipOnClick));
        }

        [SyncPerPlayer]
        public bool EnableNotificationLastFrame
        {
            get => enableNotificationLastFrame.Value;
            set => SetPlayerSetting(
                enableNotificationLastFrame,
                value,
                nameof(EnableNotificationLastFrame));
        }

        [SyncPerPlayer]
        public bool EnableMarketKeyMainMenuFix
        {
            get => enableMarketKeyMainMenuFix.Value;
            set => SetPlayerSetting(enableMarketKeyMainMenuFix, value, nameof(EnableMarketKeyMainMenuFix));
        }

        [SyncPerPlayer]
        public bool EnableAutoTradeSellZeroFix
        {
            get => enableAutoTradeSellZeroFix.Value;
            set => SetPlayerSetting(enableAutoTradeSellZeroFix, value, nameof(EnableAutoTradeSellZeroFix));
        }

        [SyncPerPlayer]
        public bool EnableEnemyProximityBulldozeCursorFix
        {
            get => enableEnemyProximityBulldozeCursorFix.Value;
            set => SetPlayerSetting(enableEnemyProximityBulldozeCursorFix, value, nameof(EnableEnemyProximityBulldozeCursorFix));
        }

        [SyncPerPlayer]
        public bool EnableIngameSteamInvitePrompt
        {
            get => enableIngameSteamInvitePrompt.Value;
            set => SetPlayerSetting(enableIngameSteamInvitePrompt, value, nameof(EnableIngameSteamInvitePrompt));
        }

        [SyncPerPlayer]
        public bool ShowSelectedUnitHealth
        {
            get => showSelectedUnitHealth.Value;
            set => SetPlayerSetting(showSelectedUnitHealth, value, nameof(ShowSelectedUnitHealth));
        }

        [SyncPerPlayer]
        public bool ShowForeignTroopHud
        {
            get => showForeignTroopHud.Value;
            set => SetPlayerSetting(showForeignTroopHud, value, nameof(ShowForeignTroopHud));
        }

        public string ArabianIdleSoundVolumeText => SerpLocalization.Get("BugfixesAndQoL.ArabianIdleSoundVolume");
        public string ArabianIdleSoundVolumeHelpText => SerpLocalization.Get("BugfixesAndQoL.ArabianIdleSoundVolumeHelp");
        public string ArabianIdleSoundVolumeValueText => ArabianIdleSoundVolumePercent + " %";

        [APIShared.ModSettings.PresetLocal]
        public int ArabianIdleSoundVolumePercent
        {
            get => arabianIdleSoundVolumePercent;
            set => SetBoundedIntSetting(ref arabianIdleSoundVolumePercent, value, 0, 100,
                nameof(ArabianIdleSoundVolumePercent), nameof(ArabianIdleSoundVolumeValueText));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableImprovedBuildPreview
        {
            get => enableImprovedBuildPreview;
            set => SetSetting(ref enableImprovedBuildPreview, value, nameof(EnableImprovedBuildPreview));
        }

        public string EnableControlGroupOverlayText => SerpLocalization.Get("BugfixesAndQoL.EnableControlGroupOverlay");
        public string EnableControlGroupOverlayHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableControlGroupOverlayHelp");

        [PresetLocal]
        public bool EnableControlGroupOverlay
        {
            get => enableControlGroupOverlay;
            set => SetSetting(ref enableControlGroupOverlay, value, nameof(EnableControlGroupOverlay));
        }

        public string EnableMapPingsText => SerpLocalization.Get("BugfixesAndQoL.EnableMapPings");
        public string EnableMapPingsHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableMapPingsHelp");

        [PresetLocal]
        public bool EnableMapPings
        {
            get => enableMapPings;
            set => SetSetting(ref enableMapPings, value, nameof(EnableMapPings));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnablePitchMoatLines
        {
            get => enablePitchMoatLines;
            set => SetSetting(ref enablePitchMoatLines, value, nameof(EnablePitchMoatLines));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableAreaDemolition
        {
            get => enableAreaDemolition;
            set => SetSetting(ref enableAreaDemolition, value, nameof(EnableAreaDemolition));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableAreaConstruction
        {
            get => enableAreaConstruction;
            set => SetSetting(ref enableAreaConstruction, value, nameof(EnableAreaConstruction));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableDamagedHealthBars
        {
            get => enableDamagedHealthBars;
            set => SetSetting(ref enableDamagedHealthBars, value, nameof(EnableDamagedHealthBars));
        }

        [APIShared.ModSettings.PresetLocal]
        public int HealthBarHotkey
        {
            get => healthBarHotkey;
            set
            {
                int normalized = NormalizeHealthBarHotkey(value);
                if (normalized == healthBarHotkey)
                    return;
                SetSetting(ref healthBarHotkey, normalized, nameof(HealthBarHotkey));
                if (healthBarHotkey == normalized)
                {
                    OnPropertyChanged(nameof(HealthBarHotkeyDisplayText));
                    if (healthBarKeybind != null)
                        ModKeybinds.NotifyBindingChanged();
                }
            }
        }

        internal KeyCode HealthBarHotkeyKeyCode => (KeyCode)(healthBarHotkey & HealthBarKeyMask);
        public string HealthBarHotkeyDisplayText
        {
            get
            {
                if (editingHealthBarHotkey)
                    return DamagedHealthBarsCapturePromptText;
                if (HealthBarHotkeyKeyCode == KeyCode.None)
                    return DamagedHealthBarsOffText;
                return ModKeybinds.Format(DecodeHealthBarHotkey(healthBarHotkey));
            }
        }

        [SyncPerPlayer]
        public bool ShowCountdownTimers
        {
            get => showCountdownTimers.Value;
            set => SetPlayerSetting(showCountdownTimers, value, nameof(ShowCountdownTimers));
        }

        [SyncPerPlayer]
        public bool ImproveYellowLobbyContrast
        {
            get => improveYellowLobbyContrast.Value;
            set => SetPlayerSetting(
                improveYellowLobbyContrast,
                value,
                nameof(ImproveYellowLobbyContrast));
        }

        [SyncPerPlayer]
        public bool EnableBriefingNoStartingGoldFix
        {
            get => enableBriefingNoStartingGoldFix.Value;
            set => SetPlayerSetting(
                enableBriefingNoStartingGoldFix,
                value,
                nameof(EnableBriefingNoStartingGoldFix));
        }

        [SyncPerPlayer]
        public int StatisticsTeamBadgeMode
        {
            get => SurrenderPolicy.NormalizeStatisticsTeamBadgeMode(statisticsTeamBadgeMode.Value);
            set
            {
                int normalized = SurrenderPolicy.NormalizeStatisticsTeamBadgeMode(value);
                if (!statisticsTeamBadgeMode.SetValue(normalized))
                    return;

                SettingChanged?.Invoke(nameof(StatisticsTeamBadgeMode));
                OnPropertyChanged(nameof(StatisticsTeamBadgeMode));
                OnPropertyChanged(nameof(StatisticsTeamBadgeModeValueText));
                OnPropertyChanged(nameof(StatisticsTeamBadgeVanillaPreviewVisibility));
                OnPropertyChanged(nameof(StatisticsTeamBadgeEasyReadPreviewVisibility));
            }
        }

        [SyncPerPlayer]
        public bool EnableTroopHudMiddleClickCameraJump
        {
            get => enableTroopHudMiddleClickCameraJump.Value;
            set => SetPlayerSetting(
                enableTroopHudMiddleClickCameraJump,
                value,
                nameof(EnableTroopHudMiddleClickCameraJump));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableDisbandedUnitControlGroupCleanup
        {
            get => enableDisbandedUnitControlGroupCleanup;
            set => SetSetting(
                ref enableDisbandedUnitControlGroupCleanup,
                value,
                nameof(EnableDisbandedUnitControlGroupCleanup));
        }

        [SyncPerPlayer]
        public bool EnableClientFeatures
        {
            get => enableClientFeatures.Value;
            set => SetPlayerSetting(enableClientFeatures, value, nameof(EnableClientFeatures));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableCustomTrailExtremeGoldFix
        {
            get => enableCustomTrailExtremeGoldFix;
            set => SetSetting(ref enableCustomTrailExtremeGoldFix, value, nameof(EnableCustomTrailExtremeGoldFix));
        }

        [SyncHostOnly]
        public bool EnableTrailCustomizationButtons
        {
            get => enableTrailCustomizationButtons;
            set => SetSetting(
                ref enableTrailCustomizationButtons,
                value,
                nameof(EnableTrailCustomizationButtons));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableSoloMultiplayerSaveLoading
        {
            get => enableSoloMultiplayerSaveLoading;
            set => SetSetting(ref enableSoloMultiplayerSaveLoading, value, nameof(EnableSoloMultiplayerSaveLoading));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool FixSkirmishLoadButtonVisibility
        {
            get => fixSkirmishLoadButtonVisibility;
            set => SetSetting(ref fixSkirmishLoadButtonVisibility, value, nameof(FixSkirmishLoadButtonVisibility));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool ShowLoadSaveDialogControls
        {
            get => showLoadSaveDialogControls;
            set => SetSetting(ref showLoadSaveDialogControls, value, nameof(ShowLoadSaveDialogControls));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool ShowVanillaMapsInEditor
        {
            get => showVanillaMapsInEditor;
            set => SetSetting(ref showVanillaMapsInEditor, value, nameof(ShowVanillaMapsInEditor));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool PreserveDisplayResolution
        {
            get => preserveDisplayResolution;
            set => SetSetting(ref preserveDisplayResolution, value, nameof(PreserveDisplayResolution));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableGatehouseTargetMarkerHeightFix
        {
            get => enableGatehouseTargetMarkerHeightFix;
            set => SetSetting(ref enableGatehouseTargetMarkerHeightFix, value, nameof(EnableGatehouseTargetMarkerHeightFix));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableTroopPanelPageCountFix
        {
            get => enableTroopPanelPageCountFix;
            set => SetSetting(ref enableTroopPanelPageCountFix, value, nameof(EnableTroopPanelPageCountFix));
        }

        // Local presentation optimizations (V1/V5) and result-identical replacements of Vanilla simulation
        // code (one-pass group admission member check); neither changes a result, therefore not synchronized.
        [APIShared.ModSettings.PresetLocal]
        public bool EnableVanillaPerformanceOptimizations
        {
            get => enableVanillaPerformanceOptimizations;
            set => SetSetting(ref enableVanillaPerformanceOptimizations, value, nameof(EnableVanillaPerformanceOptimizations));
        }

        // Effective switch of all of them. Not public, so it is no setting of its own.
        internal bool VanillaPerformanceOptimizationsActive => EnableClientFeatures && EnableVanillaPerformanceOptimizations;

        [PresetLocal]
        public bool EnableProjectileTrails
        {
            get => enableProjectileTrails;
            set => SetSetting(ref enableProjectileTrails, value, nameof(EnableProjectileTrails));
        }

        [PresetLocal]
        public int ProjectileTrailLength
        {
            get => projectileTrailLength;
            set => SetBoundedIntSetting(ref projectileTrailLength, value, 0, 10,
                nameof(ProjectileTrailLength), nameof(ProjectileTrailLengthValueText));
        }

        public string ProjectileTrailLengthValueText => ProjectileTrailLength.ToString(CultureInfo.CurrentCulture);

        [PresetLocal]
        public int ProjectileTrailMaximum
        {
            get => projectileTrailMaximum;
            set => SetBoundedIntSetting(ref projectileTrailMaximum, value, 0, 60000,
                nameof(ProjectileTrailMaximum), nameof(ProjectileTrailMaximumValueText));
        }

        public string ProjectileTrailMaximumValueText => ProjectileTrailMaximum.ToString("N0", CultureInfo.CurrentCulture);

        [SyncHostOnly]
        public bool ReplaceStandardProjectileAfterimages
        {
            get => replaceStandardProjectileAfterimages;
            set => SetSetting(ref replaceStandardProjectileAfterimages, value, nameof(ReplaceStandardProjectileAfterimages));
        }

        // V13 minimap throttle (drawn at most every 100 ms). Presentation only, so a mismatch cannot
        // desync; it is a host value because a lockstep match runs at the speed of its slowest peer.
        [SyncHostOnly]
        public bool EnableMinimapRefreshThrottle
        {
            get => enableMinimapRefreshThrottle;
            set => SetSetting(ref enableMinimapRefreshThrottle, value, nameof(EnableMinimapRefreshThrottle));
        }

        // Local V7 sprite-sheet merge; read once after Vanilla's sprite loading, so changes need a restart.
        [APIShared.ModSettings.PresetLocal]
        public SpriteSheetMergeMode SpriteSheetMergeMode
        {
            get => spriteSheetMergeMode;
            set
            {
                if (!SpriteSheetMergePolicy.IsDefinedMode(value)) return;
                SpriteSheetMergeMode previous = spriteSheetMergeMode;
                SetSetting(ref spriteSheetMergeMode, value, nameof(SpriteSheetMergeMode));
                if (previous != spriteSheetMergeMode)
                    OnPropertyChanged(nameof(SpriteSheetMergeModeIndex));
            }
        }

        // The ComboBox index is intentionally transient; the classified enum remains the sole stored value.
        public int SpriteSheetMergeModeIndex
        {
            get => (int)SpriteSheetMergeMode;
            set => SpriteSheetMergeMode = (SpriteSheetMergeMode)value;
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableWorkshopUploadLordSelectionFix
        {
            get => enableWorkshopUploadLordSelectionFix;
            set => SetSetting(
                ref enableWorkshopUploadLordSelectionFix,
                value,
                nameof(EnableWorkshopUploadLordSelectionFix));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool EnableAllyGoodsAmountModifiers
        {
            get => enableAllyGoodsAmountModifiers;
            set => SetSetting(ref enableAllyGoodsAmountModifiers, value, nameof(EnableAllyGoodsAmountModifiers));
        }

        [SyncHostOnly]
        public bool EnableMod
        {
            get => enableMod;
            set => SetSetting(ref enableMod, value, nameof(EnableMod));
        }

        [SyncHostOnly]
        public bool AllowFullAiMultiplayerLobby
        {
            get => allowFullAiMultiplayerLobby;
            set => SetSetting(ref allowFullAiMultiplayerLobby, value, nameof(AllowFullAiMultiplayerLobby));
        }

        [SyncHostOnly]
        public bool ShowMpAdvancedSettingsInSingleplayer
        {
            get => showMpAdvancedSettingsInSingleplayer;
            set => SetSetting(
                ref showMpAdvancedSettingsInSingleplayer,
                value,
                nameof(ShowMpAdvancedSettingsInSingleplayer));
        }

        [SyncPerPlayer]
        public bool AllowMinimapWhilePlacingBuilding
        {
            get => allowMinimapWhilePlacingBuilding.Value;
            set => SetPlayerSetting(allowMinimapWhilePlacingBuilding, value, nameof(AllowMinimapWhilePlacingBuilding));
        }

        [SyncPerPlayer]
        public bool PreventMoveOrderOnPlacementCancel
        {
            get => preventMoveOrderOnPlacementCancel.Value;
            set => SetPlayerSetting(
                preventMoveOrderOnPlacementCancel,
                value,
                nameof(PreventMoveOrderOnPlacementCancel));
        }

        [SyncPerPlayer]
        public bool AllowCameraMovementWithModifiers
        {
            get => allowCameraMovementWithModifiers.Value;
            set => SetPlayerSetting(allowCameraMovementWithModifiers, value, nameof(AllowCameraMovementWithModifiers));
        }

        [SyncPerPlayer]
        public bool EnableResolutionAwareExtendedZoom
        {
            get => enableResolutionAwareExtendedZoom.Value;
            set => SetPlayerSetting(
                enableResolutionAwareExtendedZoom,
                value,
                nameof(EnableResolutionAwareExtendedZoom));
        }

        [SyncPerPlayer]
        public bool HdMarketView
        {
            get => hdMarketView.Value;
            set => SetPlayerSetting(hdMarketView, value, nameof(HdMarketView));
        }

        [SyncPerPlayer]
        public int[] MarketGoodsOrder
        {
            get => MarketGoodsOrderDefinition.CloneOrDefault(marketGoodsOrder.Value);
            set
            {
                bool valid = MarketGoodsOrderDefinition.IsValid(value);
                int[] normalized = MarketGoodsOrderDefinition.CloneOrDefault(value);
                if (!CanMutateSetting(nameof(MarketGoodsOrder)))
                    return;

                if (!valid && value != null)
                {
                    Shared.DebugLogHelper.LogWarningLimited(marketGoodsLog, "BugfixesAndQoL/BugfixesAndQoLViewModel/MarketGoodsOrder", "Bugfixes and QoL rejected an invalid market-goods order and restored the HD order.");
                }

                if (MarketGoodsOrderDefinition.AreEqual(marketGoodsOrder.Value, normalized))
                {
                    RefreshMarketGoodsOrderItems();
                    return;
                }

                marketGoodsOrder.SetValue(normalized);
                RefreshMarketGoodsOrderItems();
                SettingChanged?.Invoke(nameof(MarketGoodsOrder));
                OnPropertyChanged(nameof(MarketGoodsOrder));
            }
        }

        [SyncHostOnly]
        public bool EnableAiMarketOverbuyFix
        {
            get => enableAiMarketOverbuyFix;
            set => SetSetting(ref enableAiMarketOverbuyFix, value, nameof(EnableAiMarketOverbuyFix));
        }

        [SyncHostOnly]
        public bool EnableAiProcurement
        {
            get => enableAiProcurement;
            set => SetSetting(ref enableAiProcurement, value, nameof(EnableAiProcurement));
        }
        [SyncHostOnly]
        public bool EnableWorkshopTrade
        {
            get => enableWorkshopTrade;
            set => SetSetting(ref enableWorkshopTrade, value, nameof(EnableWorkshopTrade));
        }
        [SyncHostOnly]
        public bool EnableAiDynamicOxen
        {
            get => enableAiDynamicOxen;
            set => SetSetting(ref enableAiDynamicOxen, value, nameof(EnableAiDynamicOxen));
        }
        [SyncHostOnly]
        public bool LimitFireDiversion
        {
            get => limitFireDiversion;
            set => SetSetting(ref limitFireDiversion, value, nameof(LimitFireDiversion));
        }
        [SyncHostOnly]
        public bool AiDefenseOnly
        {
            get => aiDefenseOnly;
            set => SetSetting(ref aiDefenseOnly, value, nameof(AiDefenseOnly));
        }
        [SyncHostOnly]
        public bool AiProcessorsOnly
        {
            get => aiProcessorsOnly;
            set => SetSetting(ref aiProcessorsOnly, value, nameof(AiProcessorsOnly));
        }
        [SyncHostOnly]
        public bool AiHousingReserve
        {
            get => aiHousingReserve;
            set => SetSetting(ref aiHousingReserve, value, nameof(AiHousingReserve));
        }
        [SyncHostOnly]
        public bool AiCampReserve
        {
            get => aiCampReserve;
            set => SetSetting(ref aiCampReserve, value, nameof(AiCampReserve));
        }
        [SyncHostOnly]
        public bool AiDoorRecovery
        {
            get => aiDoorRecovery;
            set => SetSetting(ref aiDoorRecovery, value, nameof(AiDoorRecovery));
        }
        [SyncHostOnly]
        public bool AiReserves
        {
            get => aiReserves;
            set => SetSetting(ref aiReserves, value, nameof(AiReserves));
        }
        [SyncHostOnly]
        public bool AiTowerEngines
        {
            get => aiTowerEngines;
            set => SetSetting(ref aiTowerEngines, value, nameof(AiTowerEngines));
        }
        [SyncHostOnly]
        public bool AiSiegeCoordination
        {
            get => aiSiegeCoordination;
            set => SetSetting(ref aiSiegeCoordination, value, nameof(AiSiegeCoordination));
        }
        [SyncHostOnly]
        public bool AiRebuild
        {
            get => aiRebuild;
            set => SetSetting(ref aiRebuild, value, nameof(AiRebuild));
        }
        [SyncHostOnly]
        public bool AiVacantPosts
        {
            get => aiVacantPosts;
            set => SetSetting(ref aiVacantPosts, value, nameof(AiVacantPosts));
        }
        [SyncHostOnly]
        public bool AiTentSites
        {
            get => aiTentSites;
            set => SetSetting(ref aiTentSites, value, nameof(AiTentSites));
        }
        [SyncHostOnly]
        public bool AiTentCrew
        {
            get => aiTentCrew;
            set => SetSetting(ref aiTentCrew, value, nameof(AiTentCrew));
        }
        [SyncHostOnly]
        public bool AiTentRecruit
        {
            get => aiTentRecruit;
            set => SetSetting(ref aiTentRecruit, value, nameof(AiTentRecruit));
        }
        [SyncHostOnly]
        public bool AiKeepStores
        {
            get => aiKeepStores;
            set => SetSetting(ref aiKeepStores, value, nameof(AiKeepStores));
        }
        [SyncHostOnly]
        public bool EnableAiPostBalance
        {
            get => enableAiPostBalance;
            set => SetSetting(ref enableAiPostBalance, value, nameof(EnableAiPostBalance));
        }

        [SyncHostOnly]
        public bool EnableAiStoneReserveFix
        {
            get => enableAiStoneReserveFix;
            set => SetSetting(ref enableAiStoneReserveFix, value, nameof(EnableAiStoneReserveFix));
        }

        [SyncHostOnly]
        public bool EnableAiSellThresholdFix
        {
            get => enableAiSellThresholdFix;
            set => SetSetting(ref enableAiSellThresholdFix, value, nameof(EnableAiSellThresholdFix));
        }

        [SyncHostOnly]
        public bool EnableAiRaidTunnelers
        {
            get => enableAiRaidTunnelers;
            set => SetSetting(ref enableAiRaidTunnelers, value, nameof(EnableAiRaidTunnelers));
        }

        [SyncHostOnly]
        public bool EnableAiEngageTargetFix
        {
            get => enableAiEngageTargetFix;
            set => SetSetting(ref enableAiEngageTargetFix, value, nameof(EnableAiEngageTargetFix));
        }

        [SyncHostOnly]
        public bool EnableAiRaidRetargetFix
        {
            get => enableAiRaidRetargetFix;
            set => SetSetting(ref enableAiRaidRetargetFix, value, nameof(EnableAiRaidRetargetFix));
        }

        [SyncHostOnly]
        public bool EnableMoatTerrainRestoration
        {
            get => enableMoatTerrainRestoration;
            set => SetSetting(ref enableMoatTerrainRestoration, value, nameof(EnableMoatTerrainRestoration));
        }

        [SyncHostOnly]
        public bool EnableWallDepositRestoration
        {
            get => enableWallDepositRestoration;
            set => SetSetting(ref enableWallDepositRestoration, value, nameof(EnableWallDepositRestoration));
        }

        [SyncHostOnly]
        public bool AlignExistingCrenelsInEditor
        {
            get => alignExistingCrenelsInEditor;
            set => SetSetting(ref alignExistingCrenelsInEditor, value, nameof(AlignExistingCrenelsInEditor));
        }

        [SyncHostOnly]
        public bool AlignExistingCrenelsOnSaveLoad
        {
            get => alignExistingCrenelsOnSaveLoad;
            set => SetSetting(ref alignExistingCrenelsOnSaveLoad, value, nameof(AlignExistingCrenelsOnSaveLoad));
        }

        [SyncHostOnly]
        public bool AlignExistingCrenelsOnMapStart
        {
            get => alignExistingCrenelsOnMapStart;
            set => SetSetting(ref alignExistingCrenelsOnMapStart, value, nameof(AlignExistingCrenelsOnMapStart));
        }

        [SyncHostOnly]
        public bool EnableOccupiedWallDemolition
        {
            get => enableOccupiedWallDemolition;
            set => SetSetting(ref enableOccupiedWallDemolition, value, nameof(EnableOccupiedWallDemolition));
        }

        [SyncHostOnly]
        public int EmptyStockpileLimit
        {
            get => emptyStockpileLimit;
            set => SetEmptyStorageLimit(ref emptyStockpileLimit, value, nameof(EmptyStockpileLimit),
                nameof(EmptyStockpileLimitSliderValue), nameof(EmptyStockpileLimitValueText));
        }

        [SyncHostOnly]
        public int EmptyGranaryArmouryLimit
        {
            get => emptyGranaryArmouryLimit;
            set => SetEmptyStorageLimit(ref emptyGranaryArmouryLimit, value, nameof(EmptyGranaryArmouryLimit),
                nameof(EmptyGranaryArmouryLimitSliderValue), nameof(EmptyGranaryArmouryLimitValueText));
        }

        [SHCDESE.API.Components.ModManager.DoNotPersist]
        public int EmptyStockpileLimitSliderValue
        {
            get => StorageLimitSliderValue(EmptyStockpileLimit);
            set
            {
                if (CanApplyStorageSliderValue(value, EmptyStockpileLimitSliderValue))
                    EmptyStockpileLimit = StorageLimitFromSlider(value);
            }
        }

        [SHCDESE.API.Components.ModManager.DoNotPersist]
        public int EmptyGranaryArmouryLimitSliderValue
        {
            get => StorageLimitSliderValue(EmptyGranaryArmouryLimit);
            set
            {
                if (CanApplyStorageSliderValue(value, EmptyGranaryArmouryLimitSliderValue))
                    EmptyGranaryArmouryLimit = StorageLimitFromSlider(value);
            }
        }

        [SHCDESE.API.Components.ModManager.DoNotPersist]
        public string EmptyStockpileLimitValueText
        {
            get => EmptyStockpileLimit.ToString(CultureInfo.InvariantCulture);
            set => EmptyStockpileLimit = ParseStorageLimit(value);
        }

        [SHCDESE.API.Components.ModManager.DoNotPersist]
        public string EmptyGranaryArmouryLimitValueText
        {
            get => EmptyGranaryArmouryLimit.ToString(CultureInfo.InvariantCulture);
            set => EmptyGranaryArmouryLimit = ParseStorageLimit(value);
        }

        [SyncHostOnly]
        public bool EnableTreeBlightDecayFix
        {
            get => enableTreeBlightDecayFix;
            set => SetSetting(ref enableTreeBlightDecayFix, value, nameof(EnableTreeBlightDecayFix));
        }

        [SyncHostOnly]
        public bool EnableDrawbridgeDestructionFix
        {
            get => enableDrawbridgeDestructionFix;
            set => SetSetting(ref enableDrawbridgeDestructionFix, value, nameof(EnableDrawbridgeDestructionFix));
        }

        [SyncHostOnly]
        public bool EnableSiegeCrewDuplicationFix
        {
            get => enableSiegeCrewDuplicationFix;
            set => SetSetting(ref enableSiegeCrewDuplicationFix, value, nameof(EnableSiegeCrewDuplicationFix));
        }

        [SyncHostOnly]
        public bool EnableSiegeCrewFireLossFix
        {
            get => enableSiegeCrewFireLossFix;
            set => SetSetting(ref enableSiegeCrewFireLossFix, value, nameof(EnableSiegeCrewFireLossFix));
        }

        [SyncHostOnly]
        public bool EnableGatehouseLivingCaptureFix
        {
            get => enableGatehouseLivingCaptureFix;
            set => SetSetting(ref enableGatehouseLivingCaptureFix, value, nameof(EnableGatehouseLivingCaptureFix));
        }

        [SyncHostOnly]
        public bool EnableAssassinCapturedGateProtectionFix
        {
            get => enableAssassinCapturedGateProtectionFix;
            set => SetSetting(ref enableAssassinCapturedGateProtectionFix, value, nameof(EnableAssassinCapturedGateProtectionFix));
        }

        [SyncHostOnly]
        public bool EnableAiDefensePatrolFix
        {
            get => enableAiDefensePatrolFix;
            set => SetSetting(ref enableAiDefensePatrolFix, value, nameof(EnableAiDefensePatrolFix));
        }

        [SyncHostOnly]
        public bool EnableAiOutpostRetargetFix
        {
            get => enableAiOutpostRetargetFix;
            set => SetSetting(ref enableAiOutpostRetargetFix, value, nameof(EnableAiOutpostRetargetFix));
        }

        [SyncHostOnly]
        public bool EnableAiWallTargetingFix
        {
            get => enableAiWallTargetingFix;
            set => SetSetting(ref enableAiWallTargetingFix, value, nameof(EnableAiWallTargetingFix));
        }

        [SyncHostOnly]
        public bool RemoveAIKeepRangeLimit
        {
            get => removeAIKeepRangeLimit;
            set => SetSetting(ref removeAIKeepRangeLimit, value, nameof(RemoveAIKeepRangeLimit));
        }

        [SyncHostOnly]
        public bool EnableWorkshopIdleDelayFix
        {
            get => enableWorkshopIdleDelayFix;
            set => SetSetting(ref enableWorkshopIdleDelayFix, value, nameof(EnableWorkshopIdleDelayFix));
        }

        [SyncHostOnly]
        public bool EnableBakerMillerBreaks
        {
            get => enableBakerMillerBreaks;
            set => SetSetting(ref enableBakerMillerBreaks, value, nameof(EnableBakerMillerBreaks));
        }

        [SyncHostOnly]
        public bool EnableAivDefenderPositionFix
        {
            get => enableAivDefenderPositionFix;
            set => SetSetting(ref enableAivDefenderPositionFix, value, nameof(EnableAivDefenderPositionFix));
        }

        [SyncHostOnly]
        public bool FixAIPreplacedMapBuildings
        {
            get => fixAIPreplacedMapBuildings;
            set => SetSetting(ref fixAIPreplacedMapBuildings, value, nameof(FixAIPreplacedMapBuildings));
        }

        [SyncHostOnly]
        public bool FixAITowerRepair
        {
            get => fixAITowerRepair;
            set => SetSetting(ref fixAITowerRepair, value, nameof(FixAITowerRepair));
        }

        [SyncHostOnly]
        public bool BetterAIOverbuildRules
        {
            get => betterAIOverbuildRules;
            set => SetSetting(ref betterAIOverbuildRules, value, nameof(BetterAIOverbuildRules));
        }

        [SyncHostOnly]
        public bool RememberAiAivSettings
        {
            get => rememberAiAivSettings;
            set => SetSetting(ref rememberAiAivSettings, value, nameof(RememberAiAivSettings));
        }

        [SyncHostOnly]
        public bool EnableCustomLordListEnhancements
        {
            get => enableCustomLordListEnhancements;
            set => SetSetting(ref enableCustomLordListEnhancements, value, nameof(EnableCustomLordListEnhancements));
        }

        [SyncHostOnly]
        public bool EnableHealerAttackCommandFix
        {
            get => enableHealerAttackCommandFix;
            set => SetSetting(ref enableHealerAttackCommandFix, value, nameof(EnableHealerAttackCommandFix));
        }

        [SyncHostOnly]
        public bool EnableSingleBuildingPause
        {
            get => enableSingleBuildingPause;
            set => SetSetting(ref enableSingleBuildingPause, value, nameof(EnableSingleBuildingPause));
        }

        [SyncHostOnly]
        public bool EnableNearestWaterboyTargeting
        {
            get => enableNearestWaterboyTargeting;
            set => SetSetting(
                ref enableNearestWaterboyTargeting,
                value,
                nameof(EnableNearestWaterboyTargeting));
        }

        [SyncHostOnly]
        public bool EnableShiftRepairAllBuildings
        {
            get => enableShiftRepairAllBuildings;
            set => SetSetting(ref enableShiftRepairAllBuildings, value, nameof(EnableShiftRepairAllBuildings));
        }

        [SyncHostOnly]
        public bool EnableQuarryPileRelocation
        {
            get => enableQuarryPileRelocation;
            set => SetSetting(ref enableQuarryPileRelocation, value, nameof(EnableQuarryPileRelocation));
        }

        [SyncHostOnly]
        public bool EnableAIQuarryPileTowardsKeep
        {
            get => enableAIQuarryPileTowardsKeep;
            set => SetSetting(ref enableAIQuarryPileTowardsKeep, value, nameof(EnableAIQuarryPileTowardsKeep));
        }

        [SyncHostOnly]
        public bool EnableCenteredGatehouseDistanceFix
        {
            get => enableCenteredGatehouseDistanceFix;
            set => SetSetting(ref enableCenteredGatehouseDistanceFix, value, nameof(EnableCenteredGatehouseDistanceFix));
        }

        [SyncHostOnly]
        public bool PreventAIPause
        {
            get => preventAIPause;
            set => SetSetting(ref preventAIPause, value, nameof(PreventAIPause));
        }

        [SyncHostOnly]
        public bool PreventEmergencyDemolition
        {
            get => preventEmergencyDemolition;
            set => SetSetting(ref preventEmergencyDemolition, value, nameof(PreventEmergencyDemolition));
        }

        [SyncHostOnly]
        public bool PreventHovelDeletion
        {
            get => preventHovelDeletion;
            set => SetSetting(ref preventHovelDeletion, value, nameof(PreventHovelDeletion));
        }

        [SyncHostOnly]
        public bool AllowAiStablesWithoutAccess
        {
            get => allowAiStablesWithoutAccess;
            set => SetSetting(ref allowAiStablesWithoutAccess, value, nameof(AllowAiStablesWithoutAccess));
        }

        [SyncHostOnly]
        public int InaccessibleAIBuildingDemolitionProtection
        {
            get => inaccessibleAIBuildingDemolitionProtection;
            set => SetBoundedIntSetting(
                ref inaccessibleAIBuildingDemolitionProtection,
                value,
                TemporaryGateBlockagePolicy.VanillaMode,
                TemporaryGateBlockagePolicy.AlwaysPreventMode,
                nameof(InaccessibleAIBuildingDemolitionProtection),
                nameof(InaccessibleAIBuildingDemolitionProtectionValueText));
        }

        // Same weighted search for the Assassins of AI lords. Separate so that hosts can keep Vanilla
        // pathfinding for AI lords (lower simulation cost on large maps) without losing it for humans.
        public string EnableLordReturnTeleportFixText => SerpLocalization.Get("BugfixesAndQoL.EnableLordReturnTeleportFix");
        public string EnableLordReturnTeleportFixHelpText => SerpLocalization.Get("BugfixesAndQoL.EnableLordReturnTeleportFixHelp");
        [SyncHostOnly]
        public bool EnableLordReturnTeleportFix
        {
            get => enableLordReturnTeleportFix;
            set => SetSetting(ref enableLordReturnTeleportFix, value, nameof(EnableLordReturnTeleportFix));
        }

        [SyncHostOnly]
        public bool EnablePlaguePopularityFix
        {
            get => enablePlaguePopularityFix;
            set => SetSetting(ref enablePlaguePopularityFix, value, nameof(EnablePlaguePopularityFix));
        }

        [SyncHostOnly]
        public bool EnablePlagueCloudRemovalFix
        {
            get => enablePlagueCloudRemovalFix;
            set => SetSetting(ref enablePlagueCloudRemovalFix, value, nameof(EnablePlagueCloudRemovalFix));
        }

        [SyncHostOnly]
        public bool EnableStuckApothecaryFix
        {
            get => enableStuckApothecaryFix;
            set => SetSetting(ref enableStuckApothecaryFix, value, nameof(EnableStuckApothecaryFix));
        }

        [SyncHostOnly]
        public bool EnablePlagueTargetReservationFix
        {
            get => enablePlagueTargetReservationFix;
            set => SetSetting(ref enablePlagueTargetReservationFix, value, nameof(EnablePlagueTargetReservationFix));
        }

        [SyncHostOnly]
        public bool EnableKeepFlagRotationFix
        {
            get => enableKeepFlagRotationFix;
            set => SetSetting(ref enableKeepFlagRotationFix, value, nameof(EnableKeepFlagRotationFix));
        }

        [SyncHostOnly]
        public bool EnableTanneryAnimationFix
        {
            get => enableTanneryAnimationFix;
            set => SetSetting(ref enableTanneryAnimationFix, value, nameof(EnableTanneryAnimationFix));
        }

        [SyncHostOnly]
        public bool EnableCorruptLordDataSpawnFix
        {
            get => enableCorruptLordDataSpawnFix;
            set => SetSetting(ref enableCorruptLordDataSpawnFix, value, nameof(EnableCorruptLordDataSpawnFix));
        }

        [SyncHostOnly]
        public bool EnablePrebuiltAiWorkshopBothFix
        {
            get => enablePrebuiltAiWorkshopBothFix;
            set => SetSetting(ref enablePrebuiltAiWorkshopBothFix, value, nameof(EnablePrebuiltAiWorkshopBothFix));
        }

        [SyncHostOnly]
        public bool EnablePrebuiltAiStorageFix
        {
            get => enablePrebuiltAiStorageFix;
            set => SetSetting(ref enablePrebuiltAiStorageFix, value, nameof(EnablePrebuiltAiStorageFix));
        }

        [SyncHostOnly]
        public bool EnableSnake2StockpileAivFix
        {
            get => enableSnake2StockpileAivFix;
            set => SetSetting(ref enableSnake2StockpileAivFix, value, nameof(EnableSnake2StockpileAivFix));
        }

        [SyncHostOnly]
        public bool EnableTunnelPlacementDistanceFix
        {
            get => enableTunnelPlacementDistanceFix;
            set => SetSetting(ref enableTunnelPlacementDistanceFix, value, nameof(EnableTunnelPlacementDistanceFix));
        }

        [SyncHostOnly]
        public bool EnableTowerWeaponsOnOccupiedTowers
        {
            get => enableTowerWeaponsOnOccupiedTowers;
            set => SetSetting(ref enableTowerWeaponsOnOccupiedTowers, value, nameof(EnableTowerWeaponsOnOccupiedTowers));
        }

        [SyncHostOnly]
        public bool EnableFairSiegeAmmoRestock
        {
            get => enableFairSiegeAmmoRestock;
            set => SetSetting(ref enableFairSiegeAmmoRestock, value, nameof(EnableFairSiegeAmmoRestock));
        }

        [SyncHostOnly]
        public bool EnableSurrenderAndStatistics
        {
            get => enableSurrenderAndStatistics;
            set => SetSetting(ref enableSurrenderAndStatistics, value, nameof(EnableSurrenderAndStatistics));
        }

        [SyncHostOnly]
        public bool EnableLordUnitControls
        {
            get => enableLordUnitControls;
            set => SetSetting(ref enableLordUnitControls, value, nameof(EnableLordUnitControls));
        }

        [SyncHostOnly]
        public bool EnableAbruptHostMigrationFix
        {
            get => enableAbruptHostMigrationFix;
            set => SetSetting(ref enableAbruptHostMigrationFix, value, nameof(EnableAbruptHostMigrationFix));
        }

        [SyncHostOnly]
        public bool EnableConnectionRecoverySave
        {
            get => enableConnectionRecoverySave;
            set => SetSetting(ref enableConnectionRecoverySave, value, nameof(EnableConnectionRecoverySave));
        }

        internal bool FixesModCorrectionsEnabled => EnableMod && EnableFixesModCorrections;

        [SyncHostOnly]
        public bool EnableFixesModCorrections
        {
            get => enableFixesModCorrections;
            set => SetSetting(ref enableFixesModCorrections, value, nameof(EnableFixesModCorrections));
        }

        [SyncHostOnly]
        public bool EnableResyncHostKick
        {
            get => enableResyncHostKick;
            set => SetSetting(ref enableResyncHostKick, value, nameof(EnableResyncHostKick));
        }

        [SyncHostOnly]
        public bool EnableReturnToMultiplayerLobby
        {
            get => enableReturnToMultiplayerLobby;
            set => SetSetting(ref enableReturnToMultiplayerLobby, value, nameof(EnableReturnToMultiplayerLobby));
        }

        [SyncHostOnly, MissionIndependent]
        public bool EnableIngameMultiplayerSaveLoading
        {
            get => enableIngameMultiplayerSaveLoading;
            set => SetSetting(ref enableIngameMultiplayerSaveLoading, value, nameof(EnableIngameMultiplayerSaveLoading));
        }

        [SyncHostOnly]
        public bool EnableCtrlSingleMarketTrade
        {
            get => enableCtrlSingleMarketTrade;
            set => SetSetting(ref enableCtrlSingleMarketTrade, value, nameof(EnableCtrlSingleMarketTrade));
        }

        [SyncHostOnly]
        public MultiplayerTimeControlPermission EnableMultiplayerGameSpeedChanges
        {
            get => enableMultiplayerGameSpeedChanges;
            set
            {
                MultiplayerTimeControlPermission previous = enableMultiplayerGameSpeedChanges;
                SetSetting(ref enableMultiplayerGameSpeedChanges, value, nameof(EnableMultiplayerGameSpeedChanges));
                if (previous != enableMultiplayerGameSpeedChanges)
                    OnPropertyChanged(nameof(MultiplayerTimeControlPermissionIndex));
            }
        }

        // The ComboBox index is intentionally transient; the classified enum remains the sole stored value.
        public int MultiplayerTimeControlPermissionIndex
        {
            get => (int)EnableMultiplayerGameSpeedChanges;
            set
            {
                var permission = (MultiplayerTimeControlPermission)value;
                if (MultiplayerTimeControlPolicy.IsDefinedPermission(permission))
                    EnableMultiplayerGameSpeedChanges = permission;
            }
        }

        [SyncHostOnly]
        public int MultiplayerGameSpeedMaximum
        {
            get => multiplayerGameSpeedMaximum;
            set => SetSetting(
                ref multiplayerGameSpeedMaximum,
                MultiplayerSafetyPolicy.NormalizeConfiguredMultiplayerSpeed(value),
                nameof(MultiplayerGameSpeedMaximum));
        }

        [SyncPerPlayer, SHCDESE.API.Components.ModManager.DoNotPersist]
        public string MultiplayerSafetyCompatibilityReport
        {
            get => multiplayerSafetyCompatibilityReport;
            set
            {
                string normalized = value ?? string.Empty;
                if (string.Equals(
                        multiplayerSafetyCompatibilityReport,
                        normalized,
                        StringComparison.Ordinal))
                {
                    return;
                }

                multiplayerSafetyCompatibilityReport = normalized;
                OnPropertyChanged(nameof(MultiplayerSafetyCompatibilityReport));
            }
        }

        [SyncPerPlayer, SHCDESE.API.Components.ModManager.DoNotPersist]
        public string PitchMoatLineCompatibilityReport
        {
            get => pitchMoatLineCompatibilityReport;
            set
            {
                string normalized = value ?? string.Empty;
                if (string.Equals(pitchMoatLineCompatibilityReport, normalized, StringComparison.Ordinal))
                    return;
                pitchMoatLineCompatibilityReport = normalized;
                OnPropertyChanged(nameof(PitchMoatLineCompatibilityReport));
            }
        }

        [SyncHostOnly]
        public bool EnableShiftGameSpeedSteps
        {
            get => enableShiftGameSpeedSteps;
            set => SetSetting(ref enableShiftGameSpeedSteps, value, nameof(EnableShiftGameSpeedSteps));
        }

        private void ResetToDefault()
        {
            if (CanEditHostSettings)
            {
                EnableMod = true;
                EnableEditorRegionRefresh = true;
                EnableMultiplayerAutosaveDeferral = true;
                EnableAiSelectionRepair = true;
                ReplaceStandardProjectileAfterimages = true;
                EnableRandomOpponentSelectionEnhancements = true;
                EnableMultiplayerStartupStateFix = true;
                EnablePeaceTimeGameplayFixes = true;
                EnablePeaceTimeCivilianProximityReduction = true;
                AllowFullAiMultiplayerLobby = true;
                ShowMpAdvancedSettingsInSingleplayer = true;
                EnableAiMarketOverbuyFix = true;
                EnableAiProcurement = true;
                EnableWorkshopTrade = false;
                EnableAiDynamicOxen = false;
                LimitFireDiversion = false;
                AiDefenseOnly = false;
                AiProcessorsOnly = false;
                AiHousingReserve = false;
                AiCampReserve = false;
                AiDoorRecovery = false;
                AiReserves = false;
                AiTowerEngines = false;
                AiSiegeCoordination = false;
                AiRebuild = false;
                AiVacantPosts = false;
                AiTentSites = false;
                AiTentCrew = false;
                AiTentRecruit = false;
                AiKeepStores = false;
                EnableAiPostBalance = false;
                EnableAiStoneReserveFix = true;
                EnableAiSellThresholdFix = false;
                EnableAiDefensePatrolFix = true;
                EnableAiOutpostRetargetFix = true;
                AiRaidFocusProfiles = string.Empty;
                EnableAiRaidRetargetFix = true;
                EnableAiEngageTargetFix = true;
                EnableAiRaidTunnelers = true;
                EnableMoatTerrainRestoration = true;
                EnableWallDepositRestoration = true;
                FixDiagonalCrenelHeights = true;
                EnableCrenelCheckerboard = true;
                EnableCrenelCheckerboardAI = false;
                AlignExistingCrenelsInEditor = false;
                AlignExistingCrenelsOnSaveLoad = false;
                AlignExistingCrenelsOnMapStart = false;
                EnableOccupiedWallDemolition = true;
                EmptyStockpileLimit = StorageEmptyLimitPolicy.Vanilla;
                EmptyGranaryArmouryLimit = StorageEmptyLimitPolicy.Vanilla;
                EnablePitchStairsFix = true;
                EnableTrappedUnitRescue = true;
                EnableDrawbridgeDestructionFix = true;
                EnableSiegeCrewDuplicationFix = true;
                EnableSiegeCrewFireLossFix = true;
                EnableTreeBlightDecayFix = true;
                EnableGatehouseLivingCaptureFix = true;
                EnableAssassinCapturedGateProtectionFix = true;
                EnableAiWallTargetingFix = true;
                EnableBakerMillerBreaks = false;
                EnableWorkshopIdleDelayFix = false;
                RemoveAIKeepRangeLimit = true;
                EnableAivDefenderPositionFix = true;
                FixAIPreplacedMapBuildings = true;
                FixAITowerRepair = true;
                BetterAIOverbuildRules = true;
                RememberAiAivSettings = true;
                EnableCustomLordListEnhancements = true;
                EnableHealerAttackCommandFix = true;
                EnableSingleBuildingPause = true;
                EnableNearestWaterboyTargeting = true;
                EnableShiftRepairAllBuildings = true;
                EnableQuarryPileRelocation = true;
                EnableAIQuarryPileTowardsKeep = true;
                EnableCenteredGatehouseDistanceFix = true;
                PreventAIPause = true;
                PreventEmergencyDemolition = true;
                PreventHovelDeletion = true;
                AllowAiStablesWithoutAccess = true;
                InaccessibleAIBuildingDemolitionProtection =
                    TemporaryGateBlockagePolicy.ImprovedReachabilityMode;
                EnableLordReturnTeleportFix = true;
                EnablePlaguePopularityFix = true;
                EnablePlagueCloudRemovalFix = true;
                EnableStuckApothecaryFix = true;
                EnablePlagueTargetReservationFix = true;
                EnableKeepFlagRotationFix = true;
                EnableTanneryAnimationFix = true;
                EnableCorruptLordDataSpawnFix = true;
                EnablePrebuiltAiWorkshopBothFix = true;
                EnablePrebuiltAiStorageFix = true;
                EnableSnake2StockpileAivFix = true;
                EnableTunnelPlacementDistanceFix = true;
                EnableTowerWeaponsOnOccupiedTowers = true;
                EnableFairSiegeAmmoRestock = true;
                EnableSurrenderAndStatistics = true;
                EnableLordUnitControls = true;
                EnableAbruptHostMigrationFix = true;
                EnableConnectionRecoverySave = true;
                EnableResyncHostKick = true;
                EnableFixesModCorrections = true;
                EnableReturnToMultiplayerLobby = true;
                EnableCtrlSingleMarketTrade = true;
                EnableMultiplayerGameSpeedChanges = MultiplayerTimeControlPermission.OnlyHost;
                MultiplayerGameSpeedMaximum =
                    MultiplayerSafetyPolicy.DefaultConfiguredMultiplayerSpeed;
                EnableShiftGameSpeedSteps = true;
                EnableMinimapRefreshThrottle = true;
                EnableTrailCustomizationButtons = true;
            }

            // The host's personal preference is not locked by a mission's gameplay rules.
            if (CanEditMissionIndependentHostSettings)
                EnableIngameMultiplayerSaveLoading = true;

            // Every participant resets only their own per-player preferences.
            EnableClientFeatures = true;
            EnableRuinTerrainSideFix = true;
            EnableAttackHereModeFix = true;
            EnableCustomLordNervousSpeechFix = true;
            EnableStartupUiReadinessGuard = true;
            KeepFixesSuppressMessagesLocal = true;
            EnableAutoSend = true;
            EnableProjectileTrails = true;
            ProjectileTrailLength = DefaultProjectileTrailLength;
            ProjectileTrailMaximum = DefaultProjectileTrailMaximum;
            EnableLordAndMapListEnhancements = true;
            EnableMissingMapSaveRecovery = true;
            EnableCompactLobbyChat = true;
            EnableLocalAutosave = true;
            AllowMinimapWhilePlacingBuilding = true;
            PreventMoveOrderOnPlacementCancel = true;
            AllowCameraMovementWithModifiers = true;
            EnableResolutionAwareExtendedZoom = true;
            HdMarketView = true;
            MarketGoodsOrder = MarketGoodsOrderDefinition.CreateHdOrder();
            EnableMinimapCursorFollowFix = true;
            EnableCompleteNotificationSkipOnClick = true;
            EnableNotificationLastFrame = false;
            EnableMarketKeyMainMenuFix = true;
            EnableAutoTradeSellZeroFix = true;
            EnableEnemyProximityBulldozeCursorFix = true;
            EnableIngameSteamInvitePrompt = true;
            ShowSelectedUnitHealth = true;
            EnableControlGroupOverlay = true;
            ShowForeignTroopHud = true;
            EnableImprovedBuildPreview = true;
            EnableMapPings = true;
            EnablePitchMoatLines = true;
            EnableAreaDemolition = true;
            EnableAreaConstruction = true;
            ArabianIdleSoundVolumePercent = DefaultArabianIdleSoundVolumePercent;
            EnableDamagedHealthBars = true;
            HealthBarHotkey = DefaultHealthBarHotkey;
            ShowCountdownTimers = true;
            ImproveYellowLobbyContrast = true;
            EnableBriefingNoStartingGoldFix = true;
            StatisticsTeamBadgeMode = SurrenderPolicy.DefaultStatisticsTeamBadgeMode;
            EnableTroopHudMiddleClickCameraJump = true;
            EnableDisbandedUnitControlGroupCleanup = true;
            EnableCustomTrailExtremeGoldFix = true;
            ShowLoadSaveDialogControls = true;
            EnableSoloMultiplayerSaveLoading = true;
            FixSkirmishLoadButtonVisibility = true;
            ShowVanillaMapsInEditor = true;
            PreserveDisplayResolution = true;
            EnableGatehouseTargetMarkerHeightFix = true;
            EnableTroopPanelPageCountFix = true;
            EnableVanillaPerformanceOptimizations = true;
            SpriteSheetMergeMode = SpriteSheetMergeMode.Automatic;
            EnableWorkshopUploadLordSelectionFix = true;
            EnableAllyGoodsAmountModifiers = true;
        }

        private static int NormalizeHealthBarHotkey(int value)
        {
            KeyCode key = (KeyCode)(value & HealthBarKeyMask);
            if (value == 0)
                return 0;
            int modifiers = value & (HealthBarAltMask | HealthBarControlMask | HealthBarShiftMask);
            if ((value & ~(HealthBarKeyMask | HealthBarAltMask | HealthBarControlMask | HealthBarShiftMask)) != 0 ||
                !IsSupportedHealthBarKey(key) ||
                (modifiers != 0 && (modifiers & (modifiers - 1)) != 0) ||
                (key == KeyCode.H && modifiers == HealthBarControlMask))
                return DefaultHealthBarHotkey;
            return value;
        }

        private static bool IsSupportedHealthBarKey(KeyCode key) =>
            (key >= KeyCode.A && key <= KeyCode.Z) ||
            (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9) ||
            (key >= KeyCode.F1 && key <= KeyCode.F12);

        internal void RegisterHealthBarKeybind(Func<bool> canExecute, Action execute)
        {
            if (healthBarKeybind != null)
                return;
            var registration = new ModKeybindRegistration(
                BugfixesAndQoLPlugin.PluginGuid,
                "damaged-health-bars",
                BugfixesAndQoLPlugin.PluginName,
                () => DamagedHealthBarsHotkeyText,
                DecodeHealthBarHotkey(DefaultHealthBarHotkey),
                () => DecodeHealthBarHotkey(HealthBarHotkey),
                chord => HealthBarHotkey = EncodeHealthBarHotkey(chord),
                IsSupportedHealthBarHotkey,
                () => CanMutateSetting(nameof(HealthBarHotkey)),
                canExecute,
                execute);
            if (!ModKeybinds.TryRegister(registration, out string reason))
                throw new InvalidOperationException(reason);
            healthBarKeybind = registration;
        }

        // Preserve the existing preset integer rather than storing or syncing a second binding.
        private static KeybindChord DecodeHealthBarHotkey(int value)
        {
            var modifiers = KeybindModifiers.None;
            if ((value & HealthBarAltMask) != 0) modifiers |= KeybindModifiers.Alt;
            if ((value & HealthBarControlMask) != 0) modifiers |= KeybindModifiers.Control;
            if ((value & HealthBarShiftMask) != 0) modifiers |= KeybindModifiers.Shift;
            return new KeybindChord((KeyCode)(value & HealthBarKeyMask), modifiers);
        }

        private static int EncodeHealthBarHotkey(KeybindChord chord)
        {
            int value = (int)chord.Key;
            if ((chord.Modifiers & KeybindModifiers.Alt) != 0) value |= HealthBarAltMask;
            if ((chord.Modifiers & KeybindModifiers.Control) != 0) value |= HealthBarControlMask;
            if ((chord.Modifiers & KeybindModifiers.Shift) != 0) value |= HealthBarShiftMask;
            return value;
        }

        private static bool IsSupportedHealthBarHotkey(KeybindChord chord)
        {
            int value = EncodeHealthBarHotkey(chord);
            return NormalizeHealthBarHotkey(value) == value;
        }

        private bool IsHealthBarEditorOpen()
        {
            var hub = SHCDESE.BepInEx.Bootstrap.Plugin.ModSettingsHubViewModel;
            return hub != null && hub.WindowVisibility == Noesis.Visibility.Visible &&
                ReferenceEquals(hub.SelectedTab?.ViewModel, this);
        }

        private void BeginHealthBarCapture()
        {
            if (healthBarKeybind != null &&
                ModKeybinds.BeginCapture(healthBarKeybind, IsHealthBarEditorOpen, FinishHealthBarCapture))
            {
                editingHealthBarHotkey = true;
                OnPropertyChanged(nameof(HealthBarHotkeyDisplayText));
            }
        }

        private void CancelHealthBarCapture()
        {
            if (editingHealthBarHotkey)
                ModKeybinds.CancelCapture(healthBarKeybind);
        }

        private void FinishHealthBarCapture()
        {
            editingHealthBarHotkey = false;
            OnPropertyChanged(nameof(HealthBarHotkeyDisplayText));
        }

        private void CaptureHealthBarHotkey(object parameter)
        {
            if (editingHealthBarHotkey && IsHealthBarEditorOpen() && parameter is Noesis.KeyEventArgs args)
                ModKeybinds.TryCapture(args);
        }

        private sealed class ParameterRelayCommand : ICommand
        {
            private readonly Action<object> execute;
            internal ParameterRelayCommand(Action<object> execute) => this.execute = execute;
            public bool CanExecute(object parameter) => true;
            public void Execute(object parameter) => execute(parameter);
            public event System.EventHandler CanExecuteChanged { add { } remove { } }
        }

        private void SetSetting<T>(ref T field, T value, string propertyName)
        {
            if (!CanMutateSetting(propertyName))
                return;

            if (Equals(field, value))
                return;

            field = value;
            SettingChanged?.Invoke(propertyName);
            OnPropertyChanged(propertyName);
        }

        private void SetBoundedIntSetting(
            ref int field,
            int value,
            int minimum,
            int maximum,
            string propertyName,
            string textPropertyName)
        {
            if (!CanMutateSettingWithDependents(propertyName, textPropertyName))
                return;

            int clamped = Math.Max(minimum, Math.Min(maximum, value));
            if (field == clamped)
                return;

            field = clamped;
            SettingChanged?.Invoke(propertyName);
            OnPropertyChanged(propertyName);
            OnPropertyChanged(textPropertyName);
        }

        private static int StorageLimitSliderValue(int limit) =>
            limit == StorageEmptyLimitPolicy.Vanilla ? 0 : Math.Min(limit, StorageEmptyLimitPolicy.SliderMaximum);

        private static int StorageLimitFromSlider(int sliderValue) =>
            sliderValue == 0 ? StorageEmptyLimitPolicy.Vanilla : sliderValue;

        // A binding may echo the capped thumb value when the text field commits a higher limit.
        private static bool CanApplyStorageSliderValue(int value, int current) =>
            (uint)value <= StorageEmptyLimitPolicy.SliderMaximum && value != current;

        private static int ParseStorageLimit(string text) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;

        private void SetEmptyStorageLimit(ref int field, int value, string propertyName,
            string sliderPropertyName, string textPropertyName)
        {
            if (!CanMutateSettingWithDependents(propertyName, sliderPropertyName, textPropertyName))
                return;

            if (StorageEmptyLimitPolicy.IsValid(value) && field != value)
            {
                field = value;
                SettingChanged?.Invoke(propertyName);
                OnPropertyChanged(propertyName);
                OnPropertyChanged(sliderPropertyName);
            }

            OnPropertyChanged(textPropertyName);
        }

        internal bool TrySetLocalPlayerId(int playerId)
        {
            if (!enableClientFeatures.TrySetLocalPlayerId(playerId))
                return false;

            enableAutoSend.TrySetLocalPlayerId(playerId);
            enableMinimapCursorFollowFix.TrySetLocalPlayerId(playerId);
            enableCompleteNotificationSkipOnClick.TrySetLocalPlayerId(playerId);
            enableNotificationLastFrame.TrySetLocalPlayerId(playerId);
            enableMarketKeyMainMenuFix.TrySetLocalPlayerId(playerId);
            enableAutoTradeSellZeroFix.TrySetLocalPlayerId(playerId);
            enableEnemyProximityBulldozeCursorFix.TrySetLocalPlayerId(playerId);
            enableIngameSteamInvitePrompt.TrySetLocalPlayerId(playerId);
            showSelectedUnitHealth.TrySetLocalPlayerId(playerId);
            showForeignTroopHud.TrySetLocalPlayerId(playerId);
            showCountdownTimers.TrySetLocalPlayerId(playerId);
            improveYellowLobbyContrast.TrySetLocalPlayerId(playerId);
            enableBriefingNoStartingGoldFix.TrySetLocalPlayerId(playerId);
            statisticsTeamBadgeMode.TrySetLocalPlayerId(playerId);
            allowMinimapWhilePlacingBuilding.TrySetLocalPlayerId(playerId);
            preventMoveOrderOnPlacementCancel.TrySetLocalPlayerId(playerId);
            allowCameraMovementWithModifiers.TrySetLocalPlayerId(playerId);
            hdMarketView.TrySetLocalPlayerId(playerId);
            marketGoodsOrder.TrySetLocalPlayerId(playerId);
            return true;
        }

        internal void RefreshStatisticsTeamBadgePreviewVisual()
        {
            if (statisticsTeamBadgeVanillaPreviewIcon != null || !MainViewModel.viewModelLoaded)
                return;

            try
            {
                MainViewModel viewModel = MainViewModel.Instance;
                ImageSource icon = viewModel?.getTeamAlliesShield(3, large: false);
                if ((BaseComponent)(object)icon == (BaseComponent)null)
                    return;

                statisticsTeamBadgeVanillaPreviewIcon = icon;
                OnPropertyChanged(nameof(StatisticsTeamBadgeVanillaPreviewIcon));
            }
            catch
            {
                // The existing ModSettings hub callback retries after the game UI resources load.
            }
        }

        private void SetPlayerSetting(LocalPerPlayerSetting<bool> setting, bool value, string propertyName)
        {
            if (!setting.SetValue(value))
                return;

            SettingChanged?.Invoke(propertyName);
            OnPropertyChanged(propertyName);
        }
    }
}
