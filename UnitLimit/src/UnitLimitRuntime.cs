using APIShared.Multiplayer;
using APIShared.Presentation;
using BepInEx.Logging;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.EventAPI.MapLoader;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Threading;

// TODO
// sobald im extender ein weg eingebaut wurde die Rekrutierung zu verhinden, dann MakeTroopGameActionHooks dadurch ersetzen
// anstelle von AliveCount kann fÃ¼r den lokalen Spieler auch das verwendet werden: GameUnitManagerAPI.Instance.GetUnitArmyCount(eChimps chimp) liefert selbe ergebnisse wie alive (also kein pending und keine siege tents)

namespace UnitLimit
{
    public sealed partial class UnitLimitRuntime
    {
        private readonly ManualLogSource log;
        private readonly UnitLimitLobbyViewModel settings;
        private readonly Dictionary<eChimps, int> activeUnitLimits = new Dictionary<eChimps, int>();
        private readonly Dictionary<PendingRecruitmentKey, PendingRecruitmentQueue> pendingRecruitments = new Dictionary<PendingRecruitmentKey, PendingRecruitmentQueue>();
        private readonly List<IDisposable> subscriptions = new List<IDisposable>();
        private readonly ActiveUnitCache activeUnitCache;
        private readonly ActiveSiegeTentCache activeSiegeTentCache;
        private bool activeUnitCacheAvailable;
        private bool activeSiegeTentCacheAvailable;
        private MakeTroopGameActionHook makeTroopGameActionHook;
        private RecruitmentAvailabilityUiHook recruitmentAvailabilityUiHook;
        private bool settingsPropertyChangedSubscribed;
        private bool hooksSubscribed;
        private bool resyncRegistered;
        private bool libraryInitialized;
        private int effectsActive;
        private const int LimitMessageDurationMilliseconds = 3000;
        private static readonly TimeSpan PendingRecruitmentLifetime = TimeSpan.FromSeconds(3);
        private string limitMessageTimerHandle;

        public LimitNotificationViewModel LimitNotification { get; } = new LimitNotificationViewModel();
        public LimitNotificationViewModel SiegeLimitNotification { get; } = new LimitNotificationViewModel();

        private static readonly HashSet<eChimps> SoldierChimps = new HashSet<eChimps>
        {
            eChimps.CHIMP_TYPE_ARCHER,
            eChimps.CHIMP_TYPE_SPEARMAN,
            eChimps.CHIMP_TYPE_MACEMAN,
            eChimps.CHIMP_TYPE_XBOWMAN,
            eChimps.CHIMP_TYPE_PIKEMAN,
            eChimps.CHIMP_TYPE_SWORDSMAN,
            eChimps.CHIMP_TYPE_KNIGHT,
            eChimps.CHIMP_TYPE_ENGINEER,
            eChimps.CHIMP_TYPE_CATAPULT,
            eChimps.CHIMP_TYPE_TREBUCHET,
            eChimps.CHIMP_TYPE_BATTERING_RAM,
            eChimps.CHIMP_TYPE_SIEGE_TOWER,
            eChimps.CHIMP_TYPE_PORTABLE_SHIELD,
            eChimps.CHIMP_TYPE_MONK,
            eChimps.CHIMP_TYPE_LADDERMAN,
            eChimps.CHIMP_TYPE_TUNNELER,
            eChimps.CHIMP_TYPE_ARAB_BOW,
            eChimps.CHIMP_TYPE_ARAB_SLAVE,
            eChimps.CHIMP_TYPE_ARAB_SLINGER,
            eChimps.CHIMP_TYPE_ARAB_ASSASIN,
            eChimps.CHIMP_TYPE_ARAB_HORSEMAN,
            eChimps.CHIMP_TYPE_ARAB_SWORDSMAN,
            eChimps.CHIMP_TYPE_ARAB_GRENADIER,
            eChimps.CHIMP_TYPE_ARAB_BALLISTA,
            eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER,
            eChimps.CHIMP_TYPE_BEDOUIN_HEALER,
            eChimps.CHIMP_TYPE_BEDOUIN_EUNUCH,
            eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER,
            eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER,
            eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL,
            eChimps.CHIMP_TYPE_BEDOUIN_SAPPER,
            eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER,
        };

        public UnitLimitRuntime(ManualLogSource log, UnitLimitLobbyViewModel settings, bool verboseUnitEventLogging = false)
        {
            this.log = log;
            this.settings = settings;
            Shared.GameplayModActivationGate.Initialize(log, UnitLimitPlugin.PluginGuid, UnitLimitPlugin.PluginName, () => settings.EnableMod);
            Shared.GameplayModActivationGate.StateChanged += OnModeAllowedChanged;
            activeUnitCache = new ActiveUnitCache(log, verboseUnitEventLogging);
            activeSiegeTentCache = new ActiveSiegeTentCache(log);
            UnitLimitIntegration.Attach(this);
        }

        private bool EffectsEnabled => Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod);
        private bool IsEffectsActive => Volatile.Read(ref effectsActive) != 0 && IsUnitLimitModeAllowed() &&
            (resyncRegistered || !Shared.GameplayModActivationGate.Snapshot.IsRealMultiplayer);

        private void InstallPermanentHooks()
        {
            if (hooksSubscribed)
                return;

            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime/InstallPermanentHooks.installing-permanent-runtime-hooks", "Installing permanent unit limit runtime hooks");
            }
            activeUnitCacheAvailable = TryInitializeFeature("active-unit cache", () =>
            {
                activeUnitCache.SubscribeHooks();
                activeUnitCache.OnActiveUnitChanged += OnActiveUnitChanged;
            });
            activeSiegeTentCacheAvailable = TryInitializeFeature("active-siege-tent cache", () =>
            {
                activeSiegeTentCache.SubscribeHooks();
                activeSiegeTentCache.OnActiveSiegeTentChanged += OnActiveSiegeTentChanged;
            });
            if (!activeUnitCacheAvailable)
            {
                activeUnitCache.OnActiveUnitChanged -= OnActiveUnitChanged;
                RollbackUnpublishedFeature("active-unit cache", activeUnitCache);
            }
            if (!activeSiegeTentCacheAvailable)
            {
                activeSiegeTentCache.OnActiveSiegeTentChanged -= OnActiveSiegeTentChanged;
                RollbackUnpublishedFeature("active-siege-tent cache", activeSiegeTentCache);
            }
            resyncRegistered = MultiplayerResync.TryRegisterRebuild(
                UnitLimitPlugin.PluginGuid, "limit-caches", () => { }, RebuildRepairedCaches, out string resyncReason);
            if (!resyncRegistered)
                Shared.DebugLogHelper.LogError(log, "UnitLimit multiplayer repair support unavailable: " + resyncReason);
            if (activeUnitCacheAvailable)
            {
                TryInitializeFeature(
                    "recruitment enforcement",
                    () => makeTroopGameActionHook = new MakeTroopGameActionHook(
                        log,
                        DecideMakeTroopGameAction,
                        CompleteMakeTroopGameAction,
                        () => IsEffectsActive));
                TryInitializeFeature("recruitment tooltip", () => RegisterUnitLimitTooltip(TooltipTarget.Recruitment, "RecruitmentLimit"));
                TryInitializeFeature("recruitment availability UI", () => recruitmentAvailabilityUiHook = new RecruitmentAvailabilityUiHook(log, this));
            }
            if (activeUnitCacheAvailable && activeSiegeTentCacheAvailable)
                TryInitializeFeature("siege tooltip", () => RegisterUnitLimitTooltip(TooltipTarget.SiegeConstruction, "SiegeLimit"));

            TrySubscribeFeature("gameplay session start", () =>
                Shared.GameplaySessionLifecycle.SubscribeStarted(log, OnSessionStarted, () => OnUnloadMap(null)));

            TrySubscribeFeature("map unload", () => Shared.MissionEvents.Ended
                    .Subscribe(OnUnloadMap));

            if (activeUnitCacheAvailable && activeSiegeTentCacheAvailable)
            {
                TrySubscribeFeature("placement validation", () => BuildingR3EventHooks.OnPlacementValidation.Observable
                        .Where(args => args.Phase == EventHookPhase.Pre)
                        .Subscribe(OnBuildingPlacementValidation));
            }

            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime/InstallPermanentHooks.permanent-runtime-hooks-installed", "Unit limit permanent runtime hooks installed");
            }
            hooksSubscribed = true;
        }

        private volatile Dictionary<string, int> variantLimits = new Dictionary<string, int>();

        private int VariantLimit(string key) => variantLimits.TryGetValue(key, out int limit) ? limit : -1;

        private void QuoteVariant(APIShared.VariantOrder order, int player, APIShared.VariantQuote quote)
        {
            if (order.IsBuilding || !IsEffectsActive || GamePlayerManagerAPI.Instance.IsAIPlayer(player)) return;
            int limit = VariantLimit(order.Key);
            if (limit >= 0)
                quote.LimitTo(limit - activeUnitCache.CountVariants(player, (eChimps)order.NativeType, order));
        }

        public void InitializeAfterLibraryLoaded()
        {
            APIShared.VariantOrders.TryRegister(UnitLimitPlugin.PluginGuid, QuoteVariant);
            if (libraryInitialized)
                return;

            SubscribeSettingsChanges();
            // Keep caches and hooks alive even while the setting or map policy disables their effects.
            InstallPermanentHooks();
            ApplyUnitLimits();
            if (EffectsEnabled)
                Volatile.Write(ref effectsActive, 1);
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime/InitializeAfterLibraryLoaded", "Applied unit limit settings");
            }
            libraryInitialized = true;
        }

        private void ActivateEffects()
        {
            ApplyUnitLimits();
            Volatile.Write(ref effectsActive, 1);
            RefreshCurrentUnitLimitTooltip();
            UnitLimitIntegration.NotifyStateChanged();
        }

        private void DeactivateEffects(string reason)
        {
            Volatile.Write(ref effectsActive, 0);
            HideLimitMessage();
            ClearPendingRecruitments(reason);
            ClearExternalReservations(reason);
            ClearUnitLimitTooltip();
            UnitLimitIntegration.NotifyStateChanged();
        }

        private void RebuildRepairedCaches()
        {
            // A repaired record is not a recruitment receipt, even when its type changes.
            if (activeUnitCacheAvailable)
                activeUnitCache.ResyncAll(raiseEvents: false);
            if (activeSiegeTentCacheAvailable)
                activeSiegeTentCache.ResyncAll(raiseEvents: false);

            long? session = Shared.MissionEvents.CurrentContext?.SessionId;
            APIShared.ApiShared.ForMod(UnitLimitPlugin.PluginGuid).Ui.TryPost(() =>
            {
                if (session != Shared.MissionEvents.CurrentContext?.SessionId)
                    return;
                RefreshCurrentUnitLimitTooltip();
                UnitLimitIntegration.NotifyStateChanged();
            });
        }

        private void OnSessionStarted(Shared.GameplaySessionStartedContext context)
        {
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug("UnitLimit/UnitLimitRuntime/OnSessionStarted", "Gameplay session started: " + context.Kind);
            ResetUnitRecruitableTracking();
            ApplyUnitLimits();
            ReportUnadmittedExternalLimits();
        }

        private void OnUnloadMap(APIShared.MissionLifecycleNotification args)
        {
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime/OnUnloadMap", "OnUnloadMap");
            }
            ClearPendingRecruitments("OnUnloadMap");
            ClearExternalReservations("OnUnloadMap");
            HideLimitMessage();
            ClearUnitLimitTooltip();
        }

        private void OnModeAllowedChanged(bool allowed)
        {
            if (!libraryInitialized)
                return;

            if (EffectsEnabled)
            {
                ActivateEffects();
            }
            else
            {
                DeactivateEffects("ModeDisabled");
            }
        }

        private void LogDebug(string site, params object[] parts)
        {
            Shared.DebugLogHelper.LogDebugLimited(log, site, parts);
        }

        private bool TryInitializeFeature(string featureName, Action initialize)
        {
            try
            {
                initialize();
                return true;
            }
            catch (Exception ex)
            {
                Shared.RuntimeHealth.Failure(log, featureName, true, $"UnitLimit feature '{featureName}' failed; independent features continue: {ex}");
                return false;
            }
        }

        private void TrySubscribeFeature(string featureName, Func<IDisposable> subscribe)
        {
            try
            {
                IDisposable subscription = subscribe();
                if (subscription != null)
                    subscriptions.Add(subscription);
            }
            catch (Exception ex) { Shared.DebugLogHelper.LogErrorLimited(log, "UnitLimit/UnitLimitRuntime/TrySubscribeFeature", "Unit limit subscription failed; independent features continue:", featureName, ex); }
        }

        private void RollbackUnpublishedFeature(string featureName, IDisposable feature)
        {
            if (feature == null)
                return;
            try { feature.Dispose(); }
            catch (Exception ex) { Shared.DebugLogHelper.LogErrorLimited(log, "UnitLimit/UnitLimitRuntime/RollbackUnpublishedFeature", "Unit limit unpublished feature rollback failed:", featureName, ex); }
        }
    }
}
