// Feature: Lifecycle orchestration for the Bugfixes and QoL features.
using BepInEx.Logging;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.MapLoader;
using SHCDESE.EventAPI.Player;
using SHCDESE.API.LowLevel;
using SHCDESE.API;
using RedBird.Core.Memory;
using System;

namespace BugfixesAndQoL
{
    public sealed partial class BugfixesAndQoLRuntime
    {
        private readonly ManualLogSource log;
        private readonly BugfixesAndQoLViewModel settings;
        private readonly MultiplayerFeatureGate multiplayerFeatureGate;
        private readonly AssassinCapturedGateProtectionRuntime assassinCapturedGateProtectionRuntime;
        private readonly MultiplayerGameSpeedRuntime multiplayerGameSpeedRuntime;
        private readonly MultiplayerAivSyncRuntime multiplayerAivSyncRuntime;
        private readonly SiegeAmmoRestockFeature siegeAmmoRestockFeature;
        private readonly TroopHudMiddleClickCameraFeature troopHudMiddleClickCameraFeature;
        private readonly LordUnitHudRegistration lordUnitHudRegistration;
        private readonly GatehouseDistanceOriginRegistration gatehouseDistanceOriginRegistration;
        private readonly TunnelPlacementDistanceFeature tunnelPlacementDistanceFeature;
        private readonly TrailCustomizationFeature trailCustomizationFeature;
        private readonly CoopCustomLordSelectionFeature coopCustomLordSelectionFeature;
        private static PlacementCancelMoveSuppressionFeature processPlacementCancelMoveSuppressionFeature;
        private static LobbyYellowContrastFeature processLobbyYellowContrastFeature;
        private static CompactLobbyChatFeature processCompactLobbyChatFeature;
        private static BriefingNoStartingGoldFixRegistration processBriefingNoStartingGoldFixRegistration;
        private IDisposable playerMarketSubscription;
        private IDisposable mapStartSubscription;
        private IDisposable mapUnloadSubscription;
        private MinimapInputFeature minimapInputFeature;
        private readonly MapPings.PingRuntime mapPings;
        private SkirmishAiSelectionMemoryHook skirmishAiSelectionMemoryHook;
        private CustomLordListEnhancementHook customLordListEnhancementHook;
        private AiCastleSettingsListEnhancementHook aiCastleSettingsListEnhancementHook;
        private MapOriginSortHook mapOriginSortHook;
        private VanillaMapEditorHook vanillaMapEditorHook;
        private AutoTradeSellZeroHook autoTradeSellZeroHook;
        private EnemyProximityBulldozeCursorHook enemyProximityBulldozeCursorHook;
        private MarketKeyMainTradeMenuHook marketKeyMainTradeMenuHook;
        private HdMarketViewHook hdMarketViewHook;
        private CameraMovementModifierHook cameraMovementModifierHook;
        private CustomTrailExtremeGoldFixHook customTrailExtremeGoldFixHook;
        private AbruptHostMigrationFix abruptHostMigrationFix;
        private ResyncHostKickFeature resyncHostKickFeature;
        private SurrenderFeature surrenderFeature;
        private bool surrenderPresentationAttempted;
        private LordUnitControlsFeature lordUnitControlsFeature;
        private LordControlGroupNativePatch lordControlGroupNativePatch;
        private ControlGroupDisbandCleanupRuntime controlGroupDisbandCleanupRuntime;
        private SelectedUnitHealthFeature selectedUnitHealthFeature;
        private HealerAttackCommandPatch healerAttackCommandPatch;
        private ShiftRepairAllBuildingsHook shiftRepairAllBuildingsHook;
        private AiStoneReserveFix aiStoneReserveFix;
        private AiDefensePatrolFix aiDefensePatrolFix;
        private AiWallTargetingFix aiWallTargetingFix;
        private TowerWeaponPlacementPatch towerWeaponPlacementPatch;
        private AivDefenderPositionFix aivDefenderPositionFix;
        private AITowerRuinRepairFix aiTowerRuinRepairFix;
        private BetterAIOverbuildRulesFix betterAIOverbuildRulesFix;
        private PlaguePopularityFix plaguePopularityFix;
        private PlagueTreatmentFadeFix plagueTreatmentFadeFix;
        private PlagueTargetReservationFix plagueTargetReservationFix;
        private PlagueApothecaryStateTransitionFix plagueApothecaryStateTransitionFix;
        private static AllyGoodsAmountModifierHook processAllyGoodsAmountModifierHook;
        private static WorkshopUploadLordSelectionFix processWorkshopUploadLordSelectionFix;
        private static KeepFlagRotationRuntime processKeepFlagRotationRuntime;
        private static CorruptLordDataSpawnRuntime processCorruptLordDataSpawnRuntime;
        private static PrebuiltAiWorkshopBothFixRuntime processPrebuiltAiWorkshopBothFixRuntime;
        private static PrebuiltAiStorageFixRuntime processPrebuiltAiStorageFixRuntime;
        private static Snake2StockpileAivFix processSnake2StockpileAivFix;
        private static AIPreplacedBuildingFixRuntime processAIPreplacedBuildingFixRuntime;
        private static AIKeepRangeRuntime processAIKeepRangeRuntime;

        internal static short[] GetBuiltInAivCorrection(int lord, int variant) =>
            processSnake2StockpileAivFix?.GetCorrection(lord, variant);

        internal static bool TryGetLobbyAIKeepRangeBypass(out bool bypass)
        {
            bypass = processAIKeepRangeRuntime?.LobbyBypass == true;
            return processAIKeepRangeRuntime != null;
        }
        private bool aiKeepRangeInitializationAttempted;
        private static WorkerBreakPauseHook processWorkerBreakPauseHook;
        private static WorkshopIdleDelayHook processWorkshopIdleDelayHook;
        private static MoatTerrain.TerrainRuntime processMoatTerrainRuntime;
        private static bool moatTerrainInitializationAttempted;
        private static DrawbridgeDestructionFix.FixRuntime processDrawbridgeDestructionFixRuntime;
        private static SiegeCrew.FixRuntime processSiegeCrewFixRuntime;
        private static TreeBlightDecay.FixRuntime processTreeBlightDecayRuntime;
        private static bool treeBlightDecayInitializationAttempted;
        private static bool drawbridgeDestructionFixInitializationAttempted;
        private static GatehouseLivingCapture.CaptureRuntime processGatehouseLivingCaptureRuntime;
        private static bool gatehouseLivingCaptureInitializationAttempted;

        internal static void RegisterGatehouseCaptureAgreement() =>
            APIShared.Multiplayer.SimulationAgreement.RegisterWithNativeAdmission(BugfixesAndQoLPlugin.PluginGuid,
                "gatehouse-living-capture-v1", () => processGatehouseLivingCaptureRuntime?.IsReady == true,
                selected => processGatehouseLivingCaptureRuntime == null ? "Gatehouse capture code was not inspected." :
                    processGatehouseLivingCaptureRuntime.ValidateAdmission(selected),
                selected => processGatehouseLivingCaptureRuntime?.Admit(selected),
                () => processGatehouseLivingCaptureRuntime?.Retire());
        private static AiRaidRetargetFixRuntime processAiRaidRetargetFixRuntime;
        private static AiEngagePhaseSixFixRuntime processAiEngageFixRuntime;
        private static AiEngageWallFixRuntime processAiEngageWall;
        private const string EngageWallAgreementFeature = "engage-walls-v1";
        private static volatile bool engageWallAgreed;
        private static bool engageWallWorldAllowed;
        private static IDisposable engageWallLifecycle;
        private static AiOutpostDefenseTargetFix processAiOutpostDefense;
        private const string OutpostDefenseAgreementFeature = AiOutpostDefenseTargetFix.Agreement;
        private static volatile bool outpostDefenseAgreed;
        private static bool outpostDefenseWorldAllowed;
        private static IDisposable outpostDefenseLifecycle;
        private static AiOutpostRetargetFix processAiOutpostRetargetFix;
        private static APIShared.Economy.AiMarketSellRegistration processAiSellThresholdPolicy;
        private static bool aiRaidRetargetInitializationAttempted;
        private static bool workshopIdleTickSubscribed, workshopIdleTickLogged;
        private static NativeTannerFade processNativeTannerFade;
        private static WaterboyTargetReservationRuntime processWaterboyTargetReservationRuntime;
        private static NotificationLastFrameFeature processNotificationLastFrameFeature;
        private static NotificationSpeechPlayback processNotificationSpeechPlayback;
        private static bool workerBreakTickSubscribed;
        private static bool workerBreakTickLogged;

        public static bool HasActiveAiEconomyOverlay =>
            processAIPreplacedBuildingFixRuntime?.HasActiveEconomyOverlay == true;

        public static void NotifyAiPathComponentGridRebuilt() =>
            processAIPreplacedBuildingFixRuntime?.OnPathComponentGridRebuilt();

        // Optional, process-lifetime coordination for the separate coarse-grid test mod.
        public static event Action AiEconomyOverlayRestored;

        internal static void NotifyAiEconomyOverlayRestored() =>
            AiEconomyOverlayRestored?.Invoke();

        private CtrlMarketTradeHook ctrlMarketTradeHook;
        private NotificationSkipFeature notificationSkipFeature;
        private IntPtr libraryHandle;
        private ScanRegion nativeRegion;
        private bool nativeLibraryAvailable;
        private bool fixedLayoutHashValidated;
        private bool enemyProximityFixedLayoutErrorLogged;
        private bool healerAttackCommandPatchUnavailable;
        private bool lordControlGroupNativePatchUnavailable;
        private bool controlGroupDisbandCleanupUnavailable;
        private bool lordMixedDisbandContractValidated;
        private bool aiStoneReserveFixUnavailable;
        private bool aiDefensePatrolFixUnavailable;
        private bool aiWallTargetingFixUnavailable;
        private bool towerWeaponPlacementPatchUnavailable;
        private bool workerBreakPauseHookUnavailable;
        private bool workshopIdleDelayHookUnavailable;
        private bool aivDefenderPositionFixUnavailable;
        private bool aiTowerRuinRepairFixUnavailable;
        private bool betterAIOverbuildRulesFixUnavailable;
        private bool plaguePopularityFixUnavailable;
        private bool plagueTreatmentFadeFixUnavailable;
        private bool plagueTargetReservationFixUnavailable;
        private bool plagueApothecaryStateTransitionFixUnavailable;
        private bool ctrlMarketTradeHookUnavailable;

        public BugfixesAndQoLRuntime(ManualLogSource log, BugfixesAndQoLViewModel settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            multiplayerFeatureGate = new MultiplayerFeatureGate(log);
            mapPings = new MapPings.PingRuntime(log, settings);
            assassinCapturedGateProtectionRuntime = new AssassinCapturedGateProtectionRuntime(log, settings);
            multiplayerGameSpeedRuntime = new MultiplayerGameSpeedRuntime(log, settings, multiplayerFeatureGate);
            multiplayerAivSyncRuntime = new MultiplayerAivSyncRuntime(log, settings);
            siegeAmmoRestockFeature = new SiegeAmmoRestockFeature(log, settings, multiplayerFeatureGate);
            troopHudMiddleClickCameraFeature = new TroopHudMiddleClickCameraFeature(log, settings);
            lordUnitHudRegistration = new LordUnitHudRegistration(log, settings, troopHudMiddleClickCameraFeature);
            gatehouseDistanceOriginRegistration = new GatehouseDistanceOriginRegistration(log, settings);
            tunnelPlacementDistanceFeature = new TunnelPlacementDistanceFeature(log, settings);
            trailCustomizationFeature = new TrailCustomizationFeature(log, settings, multiplayerAivSyncRuntime);
            coopCustomLordSelectionFeature = new CoopCustomLordSelectionFeature(log, settings);
            EnsureBriefingNoStartingGoldFixRegistration();
            InitializeBuildingAndEconomyFeatures();
            settings.SettingChanged += OnSettingChanged;
        }

        public object SelectedUnitHealthUi => selectedUnitHealthFeature?.ViewModel;
        public object AllyGoodsAmountDisplay => processAllyGoodsAmountModifierHook;
        public object MultiplayerAivSyncUi => multiplayerAivSyncRuntime;

        private bool MissingMapRecoveryEnabled => settings.EnableClientFeatures && settings.EnableMissingMapSaveRecovery;

        internal void InitializeMapPings(SHCDESE.API.LowLevel.CrusaderLibraryLoadContext context) =>
            TryInitializePersistentFeature("map pings",
                () => mapPings.Initialize(APIShared.ApiShared.ForMod(BugfixesAndQoLPlugin.PluginGuid), context));

        public void InitializeNetwork()
        {
            SavegameMissingMap.SavegameMissingMapFeature.Initialize(log, () => MissingMapRecoveryEnabled);
            TryInitializePersistentFeature(
                "placement-cancel move suppression",
                EnsurePlacementCancelMoveSuppressionFeature);
            TryInitializePersistentFeature(
                "Coop custom-lord selection",
                coopCustomLordSelectionFeature.Initialize);
            TryInitializePersistentFeature(
                "Trail Customize buttons",
                trailCustomizationFeature.Initialize);
            TryInitializePersistentFeature(
                "Shift-repair all buildings",
                EnsureShiftRepairAllBuildingsHook);
            TryInitializePersistentFeature(
                "moved synchronized feature group",
                InitializeBuildingFeatureNetwork);
            // Map-scoped fix state that the native save omits. Each record fails independently.
            TryInitializePersistentFeature(
                "single-building pause save data",
                InitializeSingleBuildingPauseSaveData);
            // These registrations serve independent features. Keep each failure isolated so a
            // managed speed-UI hook can never disable Ctrl trading or map-state maintenance.
            TryInitializePersistentFeature(
                "multiplayer AIV synchronization",
                multiplayerAivSyncRuntime.Initialize);
            TryInitializePersistentFeature(
                "multiplayer game-speed packet",
                multiplayerGameSpeedRuntime.InitializeNetwork);
            TryInitializePersistentFeature(
                "multiplayer game-speed managed hooks",
                multiplayerGameSpeedRuntime.InstallHooks);
            TryInitializePersistentFeature(
                "fair siege-ammunition restock",
                siegeAmmoRestockFeature.Initialize);
            TryInitializePersistentFeature(
                "tunnel placement-distance validation",
                tunnelPlacementDistanceFeature.Initialize);
            TryInitializePersistentFeature(
                "abrupt host migration",
                EnsureAbruptHostMigrationFix);

            if (playerMarketSubscription == null)
            {
                TryInitializePersistentFeature(
                    "Ctrl market interaction subscription",
                    () => playerMarketSubscription =
                        PlayerR3EventHooks.OnPlayerMarketInteraction.Observable.Subscribe(OnPlayerMarketInteraction));
            }

            if (mapStartSubscription == null)
            {
                TryInitializePersistentFeature(
                    "gameplay-session start subscription",
                    () => mapStartSubscription = Shared.GameplaySessionLifecycle.SubscribeStarted(
                        log,
                        BeginGameplaySession));
            }

            if (mapUnloadSubscription == null)
            {
                TryInitializePersistentFeature(
                    "multiplayer map-unload subscription",
                    () => mapUnloadSubscription = Shared.MissionEvents.Ended
                        .Subscribe(_ => EndGameplaySession()));
            }

        }

        private void EndGameplaySession()
        {
            SiegeCrew.FixesSiegeTentDirectionCorrection.SetMission(null, false);
            FixesCompatibility.FixesBuildingEntranceCorrection.SetMission(null, false);
            processNotificationSpeechPlayback?.Invalidate();
            processNotificationLastFrameFeature?.ResetMapState();
            notificationSkipFeature?.ResetMapState();
            ClearSingleBuildingPauseOverrides();
            multiplayerGameSpeedRuntime.ResetMapState();
            abruptHostMigrationFix?.ResetMapState();
            assassinCapturedGateProtectionRuntime.EndMap();
            plagueTargetReservationFix?.ResetForMap();
            siegeAmmoRestockFeature.ResetForMap();
            TryApplyFeature("trapped-unit rescue session end", () => trappedUnitRescueFeature?.EndSession());
            multiplayerFeatureGate.Reset();
        }

        private void BeginGameplaySession(Shared.GameplaySessionStartedContext context)
        {
            ApplyWorkerBreakSetting();
            SiegeCrew.FixesSiegeTentDirectionCorrection.SetMission(context.Notification?.Context, settings.FixesModCorrectionsEnabled);
            FixesCompatibility.FixesBuildingEntranceCorrection.SetMission(context.Notification?.Context, settings.FixesModCorrectionsEnabled);
            SiegeCrew.FixesHarassmentOrderCorrection.SetEnabled(settings.FixesModCorrectionsEnabled);
            abruptHostMigrationFix?.ResetMapState();
            multiplayerFeatureGate.CaptureMapMode(
                context.Notification != null && context.Notification.Context.IsSave && context.Mode.IsRealMultiplayer);
            // Restored customized-save origins are pending until the destination session exists.
            if (!context.IsEditor)
                TrailCustomizationLaunchOriginApi.MarkMapStarted();
            assassinCapturedGateProtectionRuntime.BeginMap();
            TryApplyFeature("trapped-unit rescue session start", () =>
                EnsureTrappedUnitRescueFeature().BeginSession(context.Notification.Context));
            TryApplyFeature("single-building pause save restore", () => RestoreSingleBuildingPauseSaveState(context));
            multiplayerGameSpeedRuntime.ApplySetting();
            APIShared.Presentation.TroopActionHud.RefreshCurrentPanel();
        }

        public void InitializeSelectedUnitHealthFeature()
        {
            if (selectedUnitHealthFeature != null)
                return;

            selectedUnitHealthFeature = new SelectedUnitHealthFeature(log, settings, () => lordUnitHudRegistration.Capability);
            selectedUnitHealthFeature.RefreshSetting();
            ForeignTroopHudRuntime.Initialize(log, settings, selectedUnitHealthFeature, troopHudMiddleClickCameraFeature);
        }

        private SurrenderFeature EnsureSurrenderRuntime() =>
            surrenderFeature ?? (surrenderFeature = new SurrenderFeature(log, settings));

        public void InitializeSurrenderNetwork() => EnsureSurrenderRuntime().InitializeNetwork();

        public void InitializeSurrenderFeature()
        {
            var surrender = EnsureSurrenderRuntime();
            if (!surrenderPresentationAttempted)
            {
                surrenderPresentationAttempted = true;
                surrender.Initialize();
            }

            if (lordUnitControlsFeature == null)
            {
                lordUnitControlsFeature = new LordUnitControlsFeature(
                    log,
                    settings,
                    surrender,
                    lordUnitHudRegistration,
                    () => lordMixedDisbandContractValidated);
                lordUnitControlsFeature.RefreshSetting();
            }
        }

        internal static void RegisterEngageWallAgreement() =>
            APIShared.Multiplayer.SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, EngageWallAgreementFeature, false,
                () => processAiEngageWall?.CheckIntegrity() == true, enabled => engageWallAgreed = enabled);
        internal static void RegisterOutpostDefenseAgreement() =>
            APIShared.Multiplayer.SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, OutpostDefenseAgreementFeature, false,
                () => processAiOutpostDefense?.CheckIntegrity() == true, enabled => outpostDefenseAgreed = enabled);

        public void InitializeNative(CrusaderLibraryLoadContext context, bool isFixedLayoutHashValidated)
        {
            if (context == null)
                throw new ArgumentNullException(nameof(context));

            IntPtr newLibraryHandle = context.ModuleHandle;
            ReadOnlySpan<byte> memory = context.Memory;
            if (nativeLibraryAvailable)
                return;

            if (newLibraryHandle == IntPtr.Zero || memory.Length == 0)
                throw new ArgumentException("The Crusader library is unavailable.");

            libraryHandle = newLibraryHandle;
            nativeRegion = context.Region;
            fixedLayoutHashValidated = isFixedLayoutHashValidated;
            nativeLibraryAvailable = true;
            TryInitializePersistentFeature("Fixes building entrance correction",
                () => FixesCompatibility.FixesBuildingEntranceCorrection.Install(context, isFixedLayoutHashValidated, log));
            TryInitializePersistentFeature("Attack Here command mode",
                () => AttackHereModeFix.Install(context, isFixedLayoutHashValidated, log));
            TryInitializePersistentFeature(
                "Keep-flag rotation fix",
                () => EnsureKeepFlagRotationRuntime(context, isFixedLayoutHashValidated));
            TryInitializePersistentFeature(
                "multiplayer autosave deferral",
                () => Multiplayer.MultiplayerAutosavePausePatch.Install(context, isFixedLayoutHashValidated, log,
                    settings.EnableMultiplayerAutosaveDeferral),
                installationTarget: "autosave scheduler");
            TryInitializePersistentFeature(
                "tannery animation fade fix",
                () => EnsureNativeTannerFade(context));
            TryInitializePersistentFeature(
                "corrupt Lord-data spawn fix",
                EnsureCorruptLordDataSpawnRuntime);
            TryInitializePersistentFeature(
                "prebuilt AI workshop Both fix",
                () => EnsurePrebuiltAiWorkshopBothFixRuntime(context, isFixedLayoutHashValidated));
            TryInitializePersistentFeature(
                "prebuilt AI storage fix",
                () => EnsurePrebuiltAiStorageFixRuntime(context, isFixedLayoutHashValidated));
            TryInitializePersistentFeature("Snake2 stockpile AIV fix", () =>
            {
                if (processSnake2StockpileAivFix == null)
                    processSnake2StockpileAivFix = new Snake2StockpileAivFix(log, settings);
            });
            TryInitializePersistentFeature(
                "nearest-water-carrier targeting QoL",
                () => EnsureWaterboyTargetReservationRuntime(
                    context,
                    isFixedLayoutHashValidated));
            TryInitializePersistentFeature(
                "notification speech ownership",
                () => processNotificationSpeechPlayback = NotificationSpeechPlayback.Get(log));
            TryInitializePersistentFeature(
                "complete notification skip",
                () => notificationSkipFeature = notificationSkipFeature ?? new NotificationSkipFeature(
                    log,
                    settings,
                    nativeRegion,
                    newLibraryHandle,
                    isFixedLayoutHashValidated));
            TryInitializePersistentFeature(
                "notification last frame",
                () => processNotificationLastFrameFeature =
                    processNotificationLastFrameFeature ?? new NotificationLastFrameFeature(log, settings));
            tunnelPlacementDistanceFeature.SetFixedNativeLayoutValidated(
                isFixedLayoutHashValidated);
            try
            {
                LordControlGroupNativePatch.ValidateMixedDisbandContract(
                    memory,
                    isFixedLayoutHashValidated);
                lordMixedDisbandContractValidated = true;
            }
            catch (Exception ex)
            {
                lordMixedDisbandContractValidated = false;
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/InitializeNative.mixed-lord-disband-fail", $"Bugfixes and QoL mixed Lord disband is fail-closed because its native contract could not be validated: {ex}");
            }
            if (isFixedLayoutHashValidated)
                TryInitializePersistentFeature("Assassin captured-gate protection",
                    () => assassinCapturedGateProtectionRuntime.InitializeNative(newLibraryHandle));

            // Every native feature has its own compatibility surface. A changed signature in
            // one feature must not prevent unrelated fixes from installing.
            InitializeBuildingAndEconomyNative(
                newLibraryHandle,
                memory,
                isFixedLayoutHashValidated);
            TryInitializePersistentFeature("moat terrain restoration", () =>
            {
                if (moatTerrainInitializationAttempted) return;
                moatTerrainInitializationAttempted = true;
                processMoatTerrainRuntime = new MoatTerrain.TerrainRuntime(log, settings);
                processMoatTerrainRuntime.Install(context, isFixedLayoutHashValidated);
            });
            TryInitializePersistentFeature("ruin terrain side", () =>
            {
                RuinTerrainSidePatch.Install(context, isFixedLayoutHashValidated, log);
                RuinTerrainSidePatch.SetEnabled(settings.EnableMod && settings.EnableClientFeatures &&
                    settings.EnableRuinTerrainSideFix);
            });
            TryInitializePersistentFeature("human Lord return teleport guard", () => InitializeLordTeleportGuard(context));
            TryInitializePersistentFeature("trapped-unit rescue", () => InitializeTrappedUnitRescue(context));
            TryInitializePersistentFeature("pitch/stairs height fix", () => InitializePitchStairs(context, isFixedLayoutHashValidated));
            TryInitializePersistentFeature("tree-blight decay fix", () =>
            {
                if (treeBlightDecayInitializationAttempted) return;
                treeBlightDecayInitializationAttempted = true;
                processTreeBlightDecayRuntime = new TreeBlightDecay.FixRuntime(log);
                processTreeBlightDecayRuntime.Install(context, isFixedLayoutHashValidated);
                processTreeBlightDecayRuntime.SetEnabled(settings.EnableMod, settings.EnableTreeBlightDecayFix);
            });
            TryInitializePersistentFeature("siege crew fixes", () =>
            {
                processSiegeCrewFixRuntime = new SiegeCrew.FixRuntime(log);
                processSiegeCrewFixRuntime.Install(context, settings.EnableMod,
                    settings.EnableSiegeCrewDuplicationFix, settings.EnableSiegeCrewFireLossFix);
            });
            TryInitializePersistentFeature("drawbridge destruction fix", () =>
            {
                if (drawbridgeDestructionFixInitializationAttempted) return;
                drawbridgeDestructionFixInitializationAttempted = true;
                processDrawbridgeDestructionFixRuntime = new DrawbridgeDestructionFix.FixRuntime(log);
                processDrawbridgeDestructionFixRuntime.Install(settings.EnableMod, settings.EnableDrawbridgeDestructionFix);
            });
            TryInitializePersistentFeature("gatehouse living capture", () =>
            {
                if (gatehouseLivingCaptureInitializationAttempted) return;
                gatehouseLivingCaptureInitializationAttempted = true;
                processGatehouseLivingCaptureRuntime = new GatehouseLivingCapture.CaptureRuntime(log);
                processGatehouseLivingCaptureRuntime.Install(context, settings.EnableMod, settings.EnableGatehouseLivingCaptureFix);
            });
            TryInitializePersistentFeature("AI outpost retarget fix", () =>
            {
                if (processAiOutpostRetargetFix != null) return;
                processAiOutpostRetargetFix = new AiOutpostRetargetFix(log);
                processAiOutpostRetargetFix.Install(context, isFixedLayoutHashValidated,
                    settings.EnableMod && settings.EnableAiOutpostRetargetFix);
            });
            TryInitializePersistentFeature("AI melee raid retarget fix", () =>
            {
                if (aiRaidRetargetInitializationAttempted) return;
                aiRaidRetargetInitializationAttempted = true;
                if (!isFixedLayoutHashValidated)
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/InitializeNative.ai-raid-inactive-unvalidated", "AI_RAID_INACTIVE: unvalidated Native version; Vanilla preserved.");
                    return;
                }
                processAiRaidRetargetFixRuntime = new AiRaidRetargetFixRuntime(log);
                processAiRaidRetargetFixRuntime.Initialize(settings.EnableMod && settings.EnableAiRaidRetargetFix);
            });
            TryInitializePersistentFeature("AI engage target fix", () =>
            {
                if (processAiEngageFixRuntime != null) return;
                processAiEngageFixRuntime = new AiEngagePhaseSixFixRuntime(log);
                processAiEngageFixRuntime.Initialize(context, settings.EnableMod && settings.EnableAiEngageTargetFix);
            });
            TryInitializePersistentFeature("AI engage wall fallback", () =>
            {
                if (processAiEngageWall != null || !isFixedLayoutHashValidated) return;
                var wall = new AiEngageWallFixRuntime(log);
                processAiEngageWall = wall;
                wall.Initialize(context);
                engageWallLifecycle = Shared.GameplaySessionLifecycle.SubscribeStarted(log, mission =>
                {
                    bool ready = wall.CheckIntegrity();
                    bool multiplayer = mission.Mode.IsRealMultiplayer;
                    engageWallWorldAllowed = ready && mission.Mode.Kind != APIShared.GameModes.GameModeKind.Unknown &&
                        !mission.Mode.HasConflictingCustomizedOrigin && (!multiplayer || engageWallAgreed);
                    if (multiplayer && engageWallAgreed && !engageWallWorldAllowed)
                        APIShared.Multiplayer.SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid,
                            EngageWallAgreementFeature, "world-activation-failed", "The agreed AI Engage wall fallback could not start.");
                    wall.SetEnabled(engageWallWorldAllowed && settings.EnableMod && settings.EnableAiEngageTargetFix);
                }, () =>
                {
                    engageWallWorldAllowed = false;
                    wall.SetEnabled(false);
                });
            });
            TryInitializePersistentFeature("AI outpost defense", () =>
            {
                if (processAiOutpostDefense != null) return;
                var wall = new AiOutpostDefenseTargetFix(log);
                processAiOutpostDefense = wall;
                wall.Install(context, isFixedLayoutHashValidated, false);
                outpostDefenseLifecycle = Shared.GameplaySessionLifecycle.SubscribeStarted(log, mission =>
                {
                    bool ready = wall.CheckIntegrity();
                    bool multiplayer = mission.Mode.IsRealMultiplayer;
                    outpostDefenseWorldAllowed = ready && mission.Mode.Kind != APIShared.GameModes.GameModeKind.Unknown &&
                        !mission.Mode.HasConflictingCustomizedOrigin && (!multiplayer || outpostDefenseAgreed);
                    if (multiplayer && outpostDefenseAgreed && !outpostDefenseWorldAllowed)
                        APIShared.Multiplayer.SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid,
                            OutpostDefenseAgreementFeature, "world-activation-failed", "The agreed AI outpost defense could not start.");
                    wall.SetEnabled(outpostDefenseWorldAllowed && settings.EnableMod && settings.EnableAiOutpostDefenseTargetFix);
                }, () =>
                {
                    outpostDefenseWorldAllowed = false;
                    wall.SetEnabled(false);
                });
            });
            TryInitializePersistentFeature("AI market pending demand", () =>
                AI.Market.MarketDemandFeature.Initialize(context, log, settings));
            TryInitializePersistentFeature("AI sell threshold safety", () =>
            {
                if (processAiSellThresholdPolicy == null && !APIShared.Economy.AiMarketSellPolicies.TryRegister(
                    BugfixesAndQoLPlugin.PluginGuid, "ai-sell-threshold-safety",
                    APIShared.Economy.AiMarketSellSafety.NonNegativeReserve | APIShared.Economy.AiMarketSellSafety.LimitQuantityToStock,
                    out processAiSellThresholdPolicy, out string reason))
                    throw new InvalidOperationException(reason);
                ApplyAiSellThresholdFix();
            });
            TryInitializeFeature("plague popularity fix", EnsurePlaguePopularityFix);
            TryInitializeFeature("plague cloud removal fix", EnsurePlagueTreatmentFadeFix);
            TryInitializeFeature("plague target-reservation fix", EnsurePlagueTargetReservationFix);
            TryInitializeFeature("stuck-apothecary fix", EnsurePlagueApothecaryStateTransitionFix);
            TryInitializeFeature("Healer attack-command fix", ApplyHealerAttackCommandPatchSetting);
            TryInitializeFeature("disbanded-unit control-group cleanup", EnsureControlGroupDisbandCleanup);
            TryInitializeFeature("Lord control groups", ApplyLordControlGroupPatchSetting);
            TryInitializeFeature("AI stone-reserve fix", EnsureAiStoneReserveFix);
            TryInitializePersistentFeature("AI keep build range", () =>
            {
                if (aiKeepRangeInitializationAttempted) return;
                aiKeepRangeInitializationAttempted = true;
                processAIKeepRangeRuntime = new AIKeepRangeRuntime(log, settings);
                processAIKeepRangeRuntime.Initialize(context);
            });
            TryInitializeFeature("AI defense patrol fix", EnsureAiDefensePatrolFix);
            TryInitializeFeature("AI wall-targeting fix", EnsureAiWallTargetingFix);
            TryInitializeFeature("tower weapons on occupied towers", EnsureTowerWeaponPlacementPatch);
            TryInitializeFeature("baker/miller breaks", EnsureWorkerBreakPauseHook);
            TryInitializeFeature("workshop idle delay", EnsureWorkshopIdleDelayHook);
            TryInitializeFeature("AIV defender-position fix", EnsureAivDefenderPositionFix);
            TryInitializePersistentFeature("AI preplaced-map-building fix", () =>
            {
                var candidate = new AIPreplacedBuildingFixRuntime(
                    log,
                    () => settings.EnableMod && settings.FixAIPreplacedMapBuildings);
                candidate.TryInstallNativeFixes(context, isFixedLayoutHashValidated);
                candidate.InstallEventHandlers();
                processAIPreplacedBuildingFixRuntime = candidate;
            });
            TryInitializeFeature("AI tower-ruin repair fix", EnsureAiTowerRuinRepairFix);
            TryInitializeFeature("better AI overbuild rules", EnsureBetterAIOverbuildRulesFix);
            TryInitializeFeature("ally goods amount modifiers", InstallAllyGoodsAmountModifierHook);
            TryInitializeFeature("Ctrl single-unit market trade", InstallCtrlMarketTradeHook);
        }

        // The synchronized host value is applied on every peer, including editor missions.
        // APIShared owns the permanent hooks; disabling only withdraws our own request.
        private void ApplyAiSellThresholdFix() => processAiSellThresholdPolicy?.SetEnabled(
            settings.EnableMod && settings.EnableAiSellThresholdFix);

        public void ApplySettings()
        {
            AttackHereModeFix.SetEnabled(settings.EnableMod && settings.EnableClientFeatures &&
                settings.EnableAttackHereModeFix);
            RuinTerrainSidePatch.SetEnabled(settings.EnableMod && settings.EnableClientFeatures &&
                settings.EnableRuinTerrainSideFix);
            // The native scheduler already limits this fix to multiplayer hosts.
            Multiplayer.MultiplayerAutosavePausePatch.SetEnabled(settings.EnableMultiplayerAutosaveDeferral);
            TryApplyFeature("trapped-unit rescue", () => EnsureTrappedUnitRescueFeature().ApplySettings());
            TryApplyFeature("AI market pending demand", () => AI.Market.MarketDemandFeature.ApplySettings(settings));
            TryApplyFeature("AI sell threshold safety", ApplyAiSellThresholdFix);
            processGatehouseLivingCaptureRuntime?.SetEnabled(settings.EnableMod, settings.EnableGatehouseLivingCaptureFix);
            processDrawbridgeDestructionFixRuntime?.SetEnabled(settings.EnableMod, settings.EnableDrawbridgeDestructionFix);
            processSiegeCrewFixRuntime?.SetEnabled(settings.EnableMod,
                settings.EnableSiegeCrewDuplicationFix, settings.EnableSiegeCrewFireLossFix);
            SiegeCrew.FixesHarassmentOrderCorrection.SetEnabled(settings.FixesModCorrectionsEnabled);
            FixesCompatibility.FixesCaptureTribeCorrection.SetEnabled(settings.FixesModCorrectionsEnabled);
            FixesCompatibility.FixesKeepLookupCorrection.SetEnabled(settings.FixesModCorrectionsEnabled);
            processTreeBlightDecayRuntime?.SetEnabled(settings.EnableMod, settings.EnableTreeBlightDecayFix);
            processLordTeleportGuard?.SetEnabled(settings.EnableMod, settings.EnableLordReturnTeleportFix);
            TryApplyFeature("moat terrain restoration", () => processMoatTerrainRuntime?.Refresh());
            processAIKeepRangeRuntime?.Refresh();
            processAiOutpostRetargetFix?.SetEnabled(settings.EnableMod && settings.EnableAiOutpostRetargetFix);
            TryApplyFeature("AI melee raid retarget fix", () => processAiRaidRetargetFixRuntime?.SetEnabled(
                settings.EnableMod && settings.EnableAiRaidRetargetFix));
            TryApplyFeature("AI engage target fix", () => processAiEngageFixRuntime?.SetEnabled(
                settings.EnableMod && settings.EnableAiEngageTargetFix));
            TryApplyFeature("AI engage wall fallback", () => processAiEngageWall?.SetEnabled(
                engageWallWorldAllowed && settings.EnableMod && settings.EnableAiEngageTargetFix));
            TryApplyFeature("AI outpost defense", () => processAiOutpostDefense?.SetEnabled(
                outpostDefenseWorldAllowed && settings.EnableMod && settings.EnableAiOutpostDefenseTargetFix));
            processNativeTannerFade?.SetEnabled(
                settings.EnableMod && settings.EnableTanneryAnimationFix);
            TryApplyFeature(
                "nearest-water-carrier targeting QoL",
                () => processWaterboyTargetReservationRuntime?.SetEnabled(
                    settings.EnableMod && settings.EnableNearestWaterboyTargeting));
            TryApplyFeature("Trail Customize buttons", trailCustomizationFeature.RefreshVisibility);
            TryApplyFeature("Coop custom-lord selection", coopCustomLordSelectionFeature.ApplySetting);
            TryApplyFeature("moved feature settings", ApplyBuildingAndEconomySettings);
            TryInitializeFeature("AI tower-ruin repair fix", EnsureAiTowerRuinRepairFix);
            TryInitializeFeature("better AI overbuild rules", EnsureBetterAIOverbuildRulesFix);
            TryInitializeFeature("AI defense patrol fix", EnsureAiDefensePatrolFix);
            TryInitializeFeature("AI wall-targeting fix", EnsureAiWallTargetingFix);
            TryInitializeFeature("tower weapons on occupied towers", EnsureTowerWeaponPlacementPatch);
            TryInitializeFeature("baker/miller breaks", EnsureWorkerBreakPauseHook);
            TryInitializeFeature("workshop idle delay", EnsureWorkshopIdleDelayHook);
            TryInitializeFeature("AIV defender-position fix", EnsureAivDefenderPositionFix);
            TryApplyFeature("ally goods amount modifiers", () => processAllyGoodsAmountModifierHook?.RefreshSetting());
            TryInitializeFeature("surrender", InitializeSurrenderFeature);
            TryApplyFeature("Lord troop HUD", () => lordUnitControlsFeature?.RefreshSetting());
            TryApplyFeature("shared unit HUD", () => lordUnitHudRegistration.RefreshSetting());
            TryInitializeFeature("selected-unit health display", InitializeSelectedUnitHealthFeature);
            TryApplyFeature("selected-unit health display", () => selectedUnitHealthFeature?.RefreshSetting());
            TryApplyFeature("surrender", () => surrenderFeature?.RefreshButtonState());
            TryInitializeFeature("resync host kick", EnsureResyncHostKickFeature);
            TryInitializeFeature("AI castle/settings selection memory", EnsureAiSelectionHook);
            TryInitializeFeature("Workshop upload Lord-selection fix", EnsureWorkshopUploadLordSelectionFix);
            TryApplyFeature("AI castle/settings selection memory", () => skirmishAiSelectionMemoryHook?.ApplySetting());
            TryInitializeFeature("custom-lord list enhancements", EnsureCustomLordListEnhancementHook);
            TryApplyFeature("custom-lord list enhancements", () => customLordListEnhancementHook?.ApplySetting());
            TryInitializePersistentFeature(
                "high-contrast yellow presentation",
                EnsureLobbyYellowContrastFeature);
            TryApplyFeature(
                "high-contrast yellow presentation",
                () => processLobbyYellowContrastFeature?.ApplySetting());
            // Retried on each settings change while unconstructed. Rejected (2026-10-26): a
            // one-shot "attempted" flag. Retries cost only after a failure, the health ledger
            // coalesces their reports, and a retry recovers a start off the Unity thread.
            TryInitializePersistentFeature("compact lobby chat", () =>
            {
                if (processCompactLobbyChatFeature == null)
                    processCompactLobbyChatFeature = new CompactLobbyChatFeature(log, settings);
            });
            TryApplyFeature("compact lobby chat", () => processCompactLobbyChatFeature?.ApplySetting());
            TryInitializeFeature("AI castle/settings list enhancements", EnsureAiCastleSettingsListEnhancementHook);
            TryApplyFeature("AI castle/settings list enhancements", () => aiCastleSettingsListEnhancementHook?.ApplySetting());
            TryInitializeFeature("map-origin sorting", EnsureMapOriginSortHook);
            TryInitializeFeature("Vanilla maps in the editor", EnsureVanillaMapEditorHook);
            TryApplyFeature("multiplayer game speed", multiplayerGameSpeedRuntime.ApplySetting);
            TryApplyFeature("Healer attack-command fix", ApplyHealerAttackCommandPatchSetting);
            TryApplyFeature("Lord control groups", ApplyLordControlGroupPatchSetting);
            TryApplyFeature("AI stone-reserve fix", () => aiStoneReserveFix?.ApplySetting());
            TryApplyFeature("AI defense patrol fix", () => aiDefensePatrolFix?.ApplySetting());
            if (settings.EnableClientFeatures)
                SubscribeHooks();
            else
                UnsubscribeHooks();
        }

        private void EnsureShiftRepairAllBuildingsHook()
        {
            if (shiftRepairAllBuildingsHook == null)
                shiftRepairAllBuildingsHook = new ShiftRepairAllBuildingsHook(log, settings);
        }

        private void EnsurePlacementCancelMoveSuppressionFeature()
        {
            if (processPlacementCancelMoveSuppressionFeature != null)
                return;

            var candidate = new PlacementCancelMoveSuppressionFeature(log, settings);
            candidate.Install();
            processPlacementCancelMoveSuppressionFeature = candidate;
        }

        internal static bool IsKeepFlagCanonicalizationReady() =>
            processKeepFlagRotationRuntime?.IsMultiplayerCanonicalizationReady == true;

        internal static void SetKeepFlagCanonicalizationActive(bool active) =>
            processKeepFlagRotationRuntime?.SetMultiplayerCanonicalizationActive(active);

        private void EnsureKeepFlagRotationRuntime(CrusaderLibraryLoadContext context, bool referenceHashMatches)
        {
            if (processKeepFlagRotationRuntime != null)
                return;

            var candidate = new KeepFlagRotationRuntime(log, settings);
            candidate.Install();
            processKeepFlagRotationRuntime = candidate;
            candidate.InstallMultiplayerCanonicalization(context, referenceHashMatches);
        }

        private void EnsureNativeTannerFade(CrusaderLibraryLoadContext context)
        {
            if (processNativeTannerFade != null)
                return;

            processNativeTannerFade = new NativeTannerFade(log, context,
                settings.EnableMod && settings.EnableTanneryAnimationFix);
        }

        private void EnsureCorruptLordDataSpawnRuntime()
        {
            if (processCorruptLordDataSpawnRuntime != null)
                return;

            var candidate = new CorruptLordDataSpawnRuntime(log, settings);
            candidate.Install();
            processCorruptLordDataSpawnRuntime = candidate;
        }

        private void EnsurePrebuiltAiWorkshopBothFixRuntime(
            CrusaderLibraryLoadContext context,
            bool isFixedLayoutHashValidated)
        {
            if (processPrebuiltAiWorkshopBothFixRuntime != null)
                return;
            if (!isFixedLayoutHashValidated)
            {
                Shared.DebugLogHelper.LogHookInstallFailure(log, "Prebuilt AI workshop Both fix", "workshop production hooks", "Unsupported CrusaderDE.dll hash for the required native layout.");
                return;
            }

            var candidate = new PrebuiltAiWorkshopBothFixRuntime(
                log, settings, context, isFixedLayoutHashValidated);
            candidate.Install();
            processPrebuiltAiWorkshopBothFixRuntime = candidate;
        }

        private void EnsurePrebuiltAiStorageFixRuntime(
            CrusaderLibraryLoadContext context,
            bool isFixedLayoutHashValidated)
        {
            if (processPrebuiltAiStorageFixRuntime != null)
                return;
            if (!isFixedLayoutHashValidated)
            {
                Shared.DebugLogHelper.LogHookInstallFailure(log, "Prebuilt AI storage fix", "storage registration hooks", "Unsupported CrusaderDE.dll hash for the required native layout.");
                return;
            }

            var candidate = new PrebuiltAiStorageFixRuntime(log, settings, context);
            candidate.Install();
            processPrebuiltAiStorageFixRuntime = candidate;
        }

        private void SubscribeHooks()
        {
            if (!settings.EnableClientFeatures)
                return;

            ReconcileClientHook(
                "minimap improvements",
                settings.EnableMinimapCursorFollowFix || settings.AllowMinimapWhilePlacingBuilding,
                () => minimapInputFeature != null,
                () => minimapInputFeature = new MinimapInputFeature(log, settings),
                DeactivateMinimapInputFeature);
            ReconcilePermanentClientHook(
                "market autotrade sell threshold",
                settings.EnableAutoTradeSellZeroFix,
                () => autoTradeSellZeroHook != null,
                () => autoTradeSellZeroHook = new AutoTradeSellZeroHook(log, settings));
            ReconcileClientHook(
                "market key main-menu return",
                settings.EnableMarketKeyMainMenuFix,
                () => marketKeyMainTradeMenuHook != null,
                () => marketKeyMainTradeMenuHook = new MarketKeyMainTradeMenuHook(log, settings),
                () => DisposeFeature("market key main-menu return", ref marketKeyMainTradeMenuHook));
            ReconcilePermanentClientHook(
                "HD market view",
                settings.HdMarketView,
                () => hdMarketViewHook != null,
                () => hdMarketViewHook = new HdMarketViewHook(log, settings));
            ReconcilePermanentClientHook(
                "camera movement modifier",
                settings.AllowCameraMovementWithModifiers,
                () => cameraMovementModifierHook != null,
                () => cameraMovementModifierHook = new CameraMovementModifierHook(log, settings));
            ReconcilePermanentClientHook(
                "Custom Trail starting-gold fix",
                settings.EnableCustomTrailExtremeGoldFix,
                () => customTrailExtremeGoldFixHook != null,
                () => customTrailExtremeGoldFixHook = new CustomTrailExtremeGoldFixHook(log, settings));

            if (nativeLibraryAvailable && fixedLayoutHashValidated && settings.EnableEnemyProximityBulldozeCursorFix)
            {
                if (enemyProximityBulldozeCursorHook == null)
                {
                    TryInitializeFeature("enemy-proximity bulldoze cursor", () =>
                        enemyProximityBulldozeCursorHook = new EnemyProximityBulldozeCursorHook(log, settings));
                }
            }
            else
            {
                if (StartupDiagnosticPolicy.ShouldReportFixedLayoutFailure(
                    nativeLibraryAvailable,
                    fixedLayoutHashValidated,
                    settings.EnableEnemyProximityBulldozeCursorFix,
                    enemyProximityFixedLayoutErrorLogged))
                {
                    enemyProximityFixedLayoutErrorLogged = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/SubscribeHooks", "Bugfixes and QoL enemy-proximity bulldoze cursor remains inactive because its fixed native layout is not validated for this CrusaderDE.dll.");
                }
            }

            Shared.DebugLogHelper.LogDebug(log, "Bugfixes and QoL feature hooks reconciled.");
        }

        private void UnsubscribeHooks()
        {
            DeactivateMinimapInputFeature();
            DisposeFeature("market key main-menu return", ref marketKeyMainTradeMenuHook);
        }

        private void DeactivateMinimapInputFeature()
        {
            MinimapInputFeature current = minimapInputFeature;
            minimapInputFeature = null;
            if (current == null)
                return;

            try
            {
                current.Deactivate();
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/DeactivateMinimapInputFeature", $"Bugfixes and QoL feature 'minimap improvements' deactivation failed; other features continue: {ex}");
            }
        }

        private void ReconcileClientHook(
            string featureName,
            bool enabled,
            Func<bool> isInstalled,
            Action install,
            Action uninstall)
        {
            if (enabled && !isInstalled())
                TryInitializeFeature(featureName, install);
            else if (!enabled)
                uninstall();
        }

        private void ReconcilePermanentClientHook(
            string featureName,
            bool enabled,
            Func<bool> isInstalled,
            Action install)
        {
            // MonoMod rewrites executable method entry points. Once a hook has
            // been published, keep it and its trampoline rooted for the process
            // lifetime; each callback performs the corresponding settings gate
            // and follows its original trampoline while logically disabled.
            if (enabled && !isInstalled())
                TryInitializeFeature(featureName, install);
        }

        private void DisposeFeature<T>(string featureName, ref T feature) where T : class, IDisposable
        {
            T current = feature;
            feature = null;
            if (current == null)
                return;

            try
            {
                current.Dispose();
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/DisposeFeature", $"Bugfixes and QoL feature '{featureName}' cleanup failed; other features continue: {ex}");
            }
        }

        private void EnsureAiSelectionHook()
        {
            if (skirmishAiSelectionMemoryHook == null)
                skirmishAiSelectionMemoryHook = new SkirmishAiSelectionMemoryHook(log, settings);
        }

        private void EnsureWorkshopUploadLordSelectionFix()
        {
            if (processWorkshopUploadLordSelectionFix != null)
                return;

            var candidate = new WorkshopUploadLordSelectionFix(log, settings);
            processWorkshopUploadLordSelectionFix = candidate;
        }

        private void EnsureCustomLordListEnhancementHook()
        {
            if (customLordListEnhancementHook == null)
            {
                customLordListEnhancementHook = new CustomLordListEnhancementHook(log, settings);
            }
        }

        private void EnsureLobbyYellowContrastFeature()
        {
            if (processLobbyYellowContrastFeature != null)
                return;

            // Hooks and UI resources are process-lifetime state. Publish only the fully
            // initialized candidate and never route it through plugin/component teardown.
            var candidate = new LobbyYellowContrastFeature(log, settings);
            processLobbyYellowContrastFeature = candidate;
        }

        private void EnsureWaterboyTargetReservationRuntime(
            CrusaderLibraryLoadContext context,
            bool referenceHashMatches)
        {
            if (processWaterboyTargetReservationRuntime != null)
            {
                processWaterboyTargetReservationRuntime.SetEnabled(
                    settings.EnableMod && settings.EnableNearestWaterboyTargeting);
                return;
            }

            var candidate = new WaterboyTargetReservationRuntime(
                log,
                settings.EnableMod && settings.EnableNearestWaterboyTargeting,
                context,
                referenceHashMatches);
            processWaterboyTargetReservationRuntime = candidate;
        }

        private void EnsureBriefingNoStartingGoldFixRegistration()
        {
            if (processBriefingNoStartingGoldFixRegistration != null)
                return;

            processBriefingNoStartingGoldFixRegistration =
                new BriefingNoStartingGoldFixRegistration(log, settings);
        }

        private void EnsureAiCastleSettingsListEnhancementHook()
        {
            if (aiCastleSettingsListEnhancementHook == null)
                aiCastleSettingsListEnhancementHook =
                    new AiCastleSettingsListEnhancementHook(
                        log,
                        settings,
                        info => skirmishAiSelectionMemoryHook?.RecordSelection(info));
        }

        private void EnsureMapOriginSortHook()
        {
            if (mapOriginSortHook == null)
                mapOriginSortHook = new MapOriginSortHook(log, settings);
        }

        private void EnsureVanillaMapEditorHook()
        {
            if (vanillaMapEditorHook == null)
                vanillaMapEditorHook = new VanillaMapEditorHook(log, settings);
        }

        private void EnsureResyncHostKickFeature()
        {
            if (resyncHostKickFeature == null)
                resyncHostKickFeature = new ResyncHostKickFeature(log, settings);
        }

        private void EnsureAbruptHostMigrationFix()
        {
            if (abruptHostMigrationFix == null)
                abruptHostMigrationFix = new AbruptHostMigrationFix(
                    log,
                    settings,
                    multiplayerFeatureGate);
        }

        private void InstallAllyGoodsAmountModifierHook()
        {
            if (processAllyGoodsAmountModifierHook != null)
                return;

            try
            {
                var candidate = new AllyGoodsAmountModifierHook(log, settings);
                processAllyGoodsAmountModifierHook = candidate;
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/InstallAllyGoodsAmountModifierHook", $"Bugfixes and QoL ally goods amount modifier hook could not be installed: {ex}");
            }
        }

        private void InstallCtrlMarketTradeHook()
        {
            InstallOnce(ref ctrlMarketTradeHook, ref ctrlMarketTradeHookUnavailable,
                () =>
                {
                    var hook = new CtrlMarketTradeHook(log, settings, nativeRegion, libraryHandle, nativeRegion.Span, fixedLayoutHashValidated);
                    if (!fixedLayoutHashValidated)
                        Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/InstallCtrlMarketTradeHook.running-unknown-crusader-de", "Bugfixes and QoL Ctrl single-unit market hooks are running on an unknown CrusaderDE.dll because all required native instruction patterns were validated.");
                    return hook;
                },
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/InstallCtrlMarketTradeHook.could-not-installed", $"Bugfixes and QoL Ctrl single-unit market hooks could not be installed: {ex}"));
        }

        private void TryInitializeFeature(string featureName, Action initialize) =>
            RunIsolated("FeatureInitialize", featureName, initialize,
                $"Bugfixes and QoL feature '{featureName}' could not be initialized and remains inactive");

        private void TryInitializePersistentFeature(string featureName, Action initialize, string installationTarget = null) =>
            RunIsolated("PersistentInitialize", featureName, initialize,
                $"Bugfixes and QoL persistent feature '{featureName}' could not be initialized; independent features continue",
                installationTarget);

        private void TryApplyFeature(string featureName, Action apply) =>
            RunIsolated("FeatureApply", featureName, apply,
                $"Bugfixes and QoL feature '{featureName}' could not apply its setting; independent features continue");

        // One feature's failure must never stop the features after it.
        private void RunIsolated(string breadcrumbCategory, string featureName, Action action, string failureMessage, string installationTarget = null)
        {
            using (Shared.CrashBreadcrumbScope diagnostic =
                (Shared.CrashBreadcrumbDiagnostics.IsEnabled ? Shared.CrashBreadcrumbDiagnostics.Enter(breadcrumbCategory, featureName.GetHashCode()) : default(Shared.CrashBreadcrumbScope)))
            {
                try
                {
                    action();
                    diagnostic.Complete();
                }
                catch (Exception ex)
                {
                    diagnostic.Complete(-1);
                    if (installationTarget != null)
                        Shared.DebugLogHelper.LogHookInstallFailure(log, featureName, installationTarget, ex.ToString());
                    else
                        Shared.RuntimeHealth.Failure(log, featureName, true, $"{failureMessage}: {ex}");
                }
            }
        }

        private void OnSettingChanged(string propertyName)
        {
            if (propertyName == nameof(BugfixesAndQoLViewModel.RemoveAIKeepRangeLimit))
            {
                processAIKeepRangeRuntime?.Refresh();
                return;
            }
            // The countdown owns its local presentation; unrelated runtime features need no refresh.
            if (propertyName == nameof(BugfixesAndQoLViewModel.ShowCountdownTimers))
                return;
            // Refresh the market hook's validated snapshot only when the order changes.
            if (propertyName == nameof(BugfixesAndQoLViewModel.MarketGoodsOrder))
            {
                hdMarketViewHook?.UpdateOrder(settings.MarketGoodsOrder);
                return;
            }

            TryApplyFeature("plague target-reservation fix", () => plagueTargetReservationFix?.ApplySetting());
            ApplySettings();
        }

        private void ApplyHealerAttackCommandPatchSetting()
        {
            if (!nativeLibraryAvailable)
                return;

            if (settings.EnableMod && settings.EnableHealerAttackCommandFix)
                InstallHealerAttackCommandPatch();
            else
                DisableHealerAttackCommandPatch();
        }

        private void ApplyLordControlGroupPatchSetting()
        {
            if (!nativeLibraryAvailable)
                return;

            if (settings.EnableMod && settings.EnableLordUnitControls)
                InstallLordControlGroupNativePatch();
            else
                DisableLordControlGroupNativePatch();
        }

        private ulong LibraryBase => unchecked((ulong)libraryHandle.ToInt64());

        // Install once. After a failed install the feature stays inactive and is not retried.
        private void InstallOnce<T>(ref T field, ref bool unavailable, Func<T> create, Action<Exception> reportFailure)
            where T : class
        {
            if (!nativeLibraryAvailable || field != null || unavailable)
                return;

            try
            {
                field = create();
            }
            catch (Exception ex)
            {
                unavailable = true;
                reportFailure(ex);
            }
        }

        private void EnsurePlaguePopularityFix()
        {
            // This hook remains installed while disabled so an in-progress herd can
            // still be identified if the host enables the setting later.
            InstallOnce(ref plaguePopularityFix, ref plaguePopularityFixUnavailable,
                () => new PlaguePopularityFix(log, settings, nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsurePlaguePopularityFix", $"Bugfixes and QoL plague popularity fix could not be installed; Vanilla behavior remains active: {ex}"));
        }

        private void EnsureAiStoneReserveFix()
        {
            // The hook stays installed. ApplySetting only changes its logical activation.
            InstallOnce(ref aiStoneReserveFix, ref aiStoneReserveFixUnavailable,
                () => new AiStoneReserveFix(log, settings, nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureAiStoneReserveFix", $"Bugfixes and QoL AI stone-reserve fix could not be installed; " +
                    $"only this AI fix remains inactive and Vanilla behavior remains active: {ex}"));
        }

        private void EnsureAiDefensePatrolFix()
        {
            if (aiDefensePatrolFix != null)
            {
                aiDefensePatrolFix.ApplySetting();
                return;
            }

            // Avoid installing a dormant native hook. A later synchronized enable change
            // retries this method while the validated native mapping remains available.
            if (!settings.EnableMod || !settings.EnableAiDefensePatrolFix)
                return;

            InstallOnce(ref aiDefensePatrolFix, ref aiDefensePatrolFixUnavailable,
                () => new AiDefensePatrolFix(log, settings, nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureAiDefensePatrolFix", $"Bugfixes and QoL AI defense patrol fix could not be installed; " +
                    $"only this AI fix remains inactive and Vanilla behavior remains active: {ex}"));
        }

        private void EnsureWorkshopIdleDelayHook()
        {
            if (processWorkshopIdleDelayHook == null && nativeLibraryAvailable &&
                !workshopIdleDelayHookUnavailable)
            {
                try
                {
                    processWorkshopIdleDelayHook = new WorkshopIdleDelayHook(
                        log, nativeRegion, nativeRegion.Span,
                        LibraryBase, fixedLayoutHashValidated);
                }
                catch (Exception ex)
                {
                    workshopIdleDelayHookUnavailable = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureWorkshopIdleDelayHook", "BUGFIXES_AND_QOL_WORKSHOP_IDLE_INACTIVE: Vanilla remains active: " + ex);
                }
            }
            if (processWorkshopIdleDelayHook != null && !workshopIdleTickSubscribed && !workshopIdleTickLogged)
            {
                GameTimeManagerAPI.Instance.OnTick += OnWorkshopIdleTick;
                workshopIdleTickSubscribed = true;
            }
            processWorkshopIdleDelayHook?.SetEnabled(settings.EnableMod && settings.EnableWorkshopIdleDelayFix);
        }

        private static void OnWorkshopIdleTick(int tick)
        {
            processWorkshopIdleDelayHook?.LogAfterStartup(tick);
            workshopIdleTickLogged = true;
            GameTimeManagerAPI.Instance.OnTick -= OnWorkshopIdleTick;
            workshopIdleTickSubscribed = false;
        }

        private void EnsureWorkerBreakPauseHook()
        {
            if (processWorkerBreakPauseHook == null && nativeLibraryAvailable &&
                !workerBreakPauseHookUnavailable)
            {
                try
                {
                    processWorkerBreakPauseHook = new WorkerBreakPauseHook(
                        log, nativeRegion, nativeRegion.Span,
                        LibraryBase, fixedLayoutHashValidated);
                }
                catch (Exception ex)
                {
                    workerBreakPauseHookUnavailable = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureWorkerBreakPauseHook", "BUGFIXES_AND_QOL_WORKER_BREAK_INACTIVE: Vanilla behavior remains active: " + ex);
                }
            }
            if (processWorkerBreakPauseHook != null && !workerBreakTickSubscribed &&
                !workerBreakTickLogged)
            {
                GameTimeManagerAPI.Instance.OnTick += OnWorkerBreakTick;
                workerBreakTickSubscribed = true;
            }
            ApplyWorkerBreakSetting();
        }

        private void ApplyWorkerBreakSetting()
        {
            if (processWorkerBreakPauseHook == null) return;
            bool enabled = settings.EnableMod && settings.EnableBakerMillerBreaks;
            // Both native transitions share one process switch. Recheck after late registrations.
            foreach (var item in APIShared.Units.UnitCatalog.Entries)
                if (item.NativeType == (int)SHCDESE.Interop.eChimps.CHIMP_TYPE_BAKER ||
                    item.NativeType == (int)SHCDESE.Interop.eChimps.CHIMP_TYPE_MILLER) enabled = false;
            foreach (var item in APIShared.Buildings.Variants.BuildingVariants.Entries)
                if (item.BuildingType == SHCDESE.Interop.eStructs.STRUCT_BAKERS_WORKSHOP ||
                    item.BuildingType == SHCDESE.Interop.eStructs.STRUCT_MILL) enabled = false;
            processWorkerBreakPauseHook.SetEnabled(enabled);
        }

        private static void OnWorkerBreakTick(int tick)
        {
            processWorkerBreakPauseHook?.LogAfterStartup(tick);
            workerBreakTickLogged = true;
            GameTimeManagerAPI.Instance.OnTick -= OnWorkerBreakTick;
            workerBreakTickSubscribed = false;
        }

        private void EnsureTowerWeaponPlacementPatch()
        {
            bool enabled = settings.EnableMod && settings.EnableTowerWeaponsOnOccupiedTowers;
            if (towerWeaponPlacementPatch != null)
            {
                towerWeaponPlacementPatch.SetEnabled(enabled);
                return;
            }
            if (!nativeLibraryAvailable || towerWeaponPlacementPatchUnavailable)
                return;

            try
            {
                // Installed once; setting changes only switch the logical decision of the four hooks.
                towerWeaponPlacementPatch = new TowerWeaponPlacementPatch(
                    nativeRegion,
                    nativeRegion.Span,
                    LibraryBase,
                    fixedLayoutHashValidated);
                towerWeaponPlacementPatch.SetEnabled(enabled);
            }
            catch (Exception ex)
            {
                try
                {
                    towerWeaponPlacementPatch?.Dispose();
                }
                catch (Exception rollbackEx)
                {
                    ex = new AggregateException(
                        "Tower weapon placement failed and cleanup also failed.",
                        ex,
                        rollbackEx);
                }

                towerWeaponPlacementPatch = null;
                towerWeaponPlacementPatchUnavailable = true;
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureTowerWeaponPlacementPatch", $"Bugfixes and QoL tower weapon placement could not be installed; " +
                    $"Vanilla behavior remains active: {ex}");
            }
        }

        private void EnsureAiWallTargetingFix()
        {
            if (aiWallTargetingFix != null)
            {
                aiWallTargetingFix.ApplySetting();
                return;
            }
            if (!nativeLibraryAvailable || aiWallTargetingFixUnavailable)
                return;

            try
            {
                // Install once; synchronized setting changes only update the hook's
                // logical decision between Vanilla rejection and the fixed path.
                aiWallTargetingFix = new AiWallTargetingFix(
                    log,
                    settings,
                    nativeRegion,
                    nativeRegion.Span,
                    LibraryBase,
                    fixedLayoutHashValidated);
                aiWallTargetingFix.ApplySetting();
            }
            catch (Exception ex)
            {
                try
                {
                    aiWallTargetingFix?.Dispose();
                }
                catch (Exception rollbackEx)
                {
                    ex = new AggregateException(
                        "The AI wall-targeting fix failed and cleanup also failed.",
                        ex,
                        rollbackEx);
                }

                aiWallTargetingFix = null;
                aiWallTargetingFixUnavailable = true;
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureAiWallTargetingFix", $"Bugfixes and QoL AI wall-targeting fix could not be installed; " +
                    $"Vanilla behavior remains active: {ex}");
            }
        }

        private void EnsureAivDefenderPositionFix()
        {
            if (aivDefenderPositionFix != null)
            {
                aivDefenderPositionFix.ApplySetting();
                return;
            }
            if (!nativeLibraryAvailable || aivDefenderPositionFixUnavailable)
                return;

            try
            {
                // Install once; synchronized setting changes only update the hook's
                // logical decision between the audited Vanilla and fixed paths.
                aivDefenderPositionFix = new AivDefenderPositionFix(
                    log,
                    settings,
                    nativeRegion,
                    nativeRegion.Span,
                    LibraryBase,
                    fixedLayoutHashValidated);
                aivDefenderPositionFix.ApplySetting();
            }
            catch (Exception ex)
            {
                try
                {
                    aivDefenderPositionFix?.Dispose();
                }
                catch (Exception rollbackEx)
                {
                    ex = new AggregateException(
                        "The AIV defender-position fix failed and cleanup also failed.",
                        ex,
                        rollbackEx);
                }

                aivDefenderPositionFix = null;
                aivDefenderPositionFixUnavailable = true;
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureAivDefenderPositionFix", $"Bugfixes and QoL AIV defender-position fix could not be installed; " +
                    $"Vanilla behavior remains active: {ex}");
            }
        }

        private void EnsureAiTowerRuinRepairFix()
        {
            if (aiTowerRuinRepairFix != null)
            {
                aiTowerRuinRepairFix.ApplySetting();
                return;
            }

            // Avoid installing the native classifiers in Vanilla mode. If the setting is enabled
            // later, ApplySettings retries this method with the retained DLL mapping.
            if (!settings.EnableMod || !settings.FixAITowerRepair)
                return;

            InstallOnce(ref aiTowerRuinRepairFix, ref aiTowerRuinRepairFixUnavailable,
                () => new AITowerRuinRepairFix(log, settings, nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureAiTowerRuinRepairFix", $"Bugfixes and QoL AI tower-ruin repair could not be installed; Vanilla behavior remains active: {ex}"));
        }

        private void EnsureBetterAIOverbuildRulesFix()
        {
            if (betterAIOverbuildRulesFix != null)
            {
                betterAIOverbuildRulesFix.ApplySetting();
                return;
            }

            // Keep a fully disabled configuration physically Vanilla. Enabling the synchronized
            // host setting later retries installation with the retained DLL mapping.
            if (!settings.EnableMod || !settings.BetterAIOverbuildRules)
                return;

            InstallOnce(ref betterAIOverbuildRulesFix, ref betterAIOverbuildRulesFixUnavailable,
                () => new BetterAIOverbuildRulesFix(log, settings, nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureBetterAIOverbuildRulesFix", $"Bugfixes and QoL better AI overbuild rules could not be installed; " +
                    $"Vanilla behavior remains active: {ex}"));
        }

        private void EnsurePlagueTreatmentFadeFix()
        {
            InstallOnce(ref plagueTreatmentFadeFix, ref plagueTreatmentFadeFixUnavailable,
                () => new PlagueTreatmentFadeFix(log, settings, nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsurePlagueTreatmentFadeFix", $"Bugfixes and QoL plague-cloud removal fix could not be installed; " +
                    $"only this fix remains inactive and Vanilla treatment remains active: {ex}"));
        }

        private void EnsurePlagueApothecaryStateTransitionFix()
        {
            InstallOnce(ref plagueApothecaryStateTransitionFix, ref plagueApothecaryStateTransitionFixUnavailable,
                () => new PlagueApothecaryStateTransitionFix(log, settings, nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsurePlagueApothecaryStateTransitionFix", $"Bugfixes and QoL stuck-apothecary fix could not be installed; " +
                    $"only this fix remains inactive and Vanilla behavior remains active: {ex}"));
        }

        private void EnsurePlagueTargetReservationFix()
        {
            if (!nativeLibraryAvailable ||
                plagueTargetReservationFix != null ||
                plagueTargetReservationFixUnavailable)
            {
                return;
            }

            if (plagueTreatmentFadeFix == null)
            {
                plagueTargetReservationFixUnavailable = true;
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsurePlagueTargetReservationFix.remains-inactive-because", "Bugfixes and QoL plague target-reservation fix remains inactive because " +
                    "the treatment-completion hook is unavailable; other plague fixes remain independent.");
                return;
            }

            try
            {
                plagueTargetReservationFix = new PlagueTargetReservationFix(
                    log,
                    settings,
                    nativeRegion,
                    nativeRegion.Span,
                    LibraryBase,
                    fixedLayoutHashValidated);
                plagueTreatmentFadeFix.SetTreatmentCompletedObserver(
                    plagueTargetReservationFix.OnTreatmentCompleted);
                plagueTargetReservationFix.ApplySetting();
            }
            catch (Exception ex)
            {
                plagueTargetReservationFix?.Dispose();
                plagueTargetReservationFix = null;
                plagueTargetReservationFixUnavailable = true;
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsurePlagueTargetReservationFix.could-not-installed", $"Bugfixes and QoL plague target-reservation fix could not be installed; " +
                    $"only this fix remains inactive and Vanilla target selection remains active: {ex}");
            }
        }

        private void InstallHealerAttackCommandPatch()
        {
            if (healerAttackCommandPatch != null)
            {
                healerAttackCommandPatch.SetEnabled(true);
                return;
            }

            InstallOnce(ref healerAttackCommandPatch, ref healerAttackCommandPatchUnavailable,
                () => new HealerAttackCommandPatch(log, nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/InstallHealerAttackCommandPatch", $"Bugfixes and QoL Healer attack-command patch could not be installed; Vanilla behavior remains active: {ex}"));
        }

        private void DisableHealerAttackCommandPatch()
        {
            healerAttackCommandPatch?.SetEnabled(false);
        }

        private void InstallLordControlGroupNativePatch()
        {
            if (lordControlGroupNativePatch != null)
            {
                lordControlGroupNativePatch.SetEnabled(true);
                return;
            }

            InstallOnce(ref lordControlGroupNativePatch, ref lordControlGroupNativePatchUnavailable,
                () => new LordControlGroupNativePatch(nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/InstallLordControlGroupNativePatch", $"Bugfixes and QoL Lord control-group patch could not be installed; Vanilla behavior remains active: {ex}"));
        }

        private void EnsureControlGroupDisbandCleanup()
        {
            // Keep the detour installed; the local setting is checked inside the callback.
            InstallOnce(ref controlGroupDisbandCleanupRuntime, ref controlGroupDisbandCleanupUnavailable,
                () => new ControlGroupDisbandCleanupRuntime(log, settings, nativeRegion, nativeRegion.Span, LibraryBase, fixedLayoutHashValidated),
                ex => Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/BugfixesAndQoLRuntime/EnsureControlGroupDisbandCleanup", $"Bugfixes and QoL disbanded-unit control-group cleanup could not be installed; Vanilla behavior remains active: {ex}"));
        }

        private void DisableLordControlGroupNativePatch()
        {
            bool wasInstalled = lordControlGroupNativePatch != null;
            lordControlGroupNativePatch?.SetEnabled(false);
            if (!wasInstalled || !CrusaderDE.MainViewModel.viewModelLoaded)
                return;
            CrusaderDE.MainViewModel main = CrusaderDE.MainViewModel.Instance;
            if (main?.Show_HUD_ControlGroups == true)
                main.HUDControlGroups?.Update();
        }

    }
}
