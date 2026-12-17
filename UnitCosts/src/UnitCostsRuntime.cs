using APIShared;
using APIShared.Presentation;
using Shared;
using BepInEx.Logging;
using CrusaderDE;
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
using System.Reflection;
using System.Text;

namespace UnitCosts
{
    public sealed class UnitCostsRuntime
    {
        private readonly ManualLogSource log;
        private readonly UnitCostsLobbyViewModel settings;
        private readonly List<IDisposable> subscriptions = new List<IDisposable>();
        private IDisposable unitTransitionSubscription;
        private readonly Dictionary<eChimps, UnitExtraCostValues> humanExtraCosts = new Dictionary<eChimps, UnitExtraCostValues>();
        private MakeTroopGameActionHook makeTroopGameActionHook;
        private RecruitmentAvailabilityUiHook recruitmentAvailabilityUiHook;
        private string materialMessageTimerHandle;
        private DateTime nextSiegeMissingResourcesMessageUtc = DateTime.MinValue;
        private DateTime nextSiegeMissingResourcesSpeechUtc = DateTime.MinValue;
        private eChimps currentTooltipUnitType = eChimps.CHIMP_TYPE_NULL;
        private int currentTooltipMultiplier = 1;
        private bool hasCurrentTooltipUnitType;
        private bool currentTooltipUsesRecruitAmount;
        private readonly List<RecruitmentCostSnapshotEntry> recruitmentCostSnapshot = new List<RecruitmentCostSnapshotEntry>();
        private int recruitmentCostSnapshotPlayerId;
        private eChimps recruitmentCostSnapshotUnitType = eChimps.CHIMP_TYPE_NULL;
        private int recruitmentCostSnapshotMultiplier;
        private bool recruitmentCostSnapshotValid;
        private bool recruitmentCostSnapshotRequiresHorse;
        private int recruitmentCostSnapshotAvailableHorses;
        private bool settingsChangedSubscribed;
        private bool libraryInitialized;
        private volatile bool callbacksEnabled;
        private volatile int noWeaponsUiMask;
        private bool loggedPostStartup;
        private const string GoodsTextSection = "TEXT_GOODS";
        private bool hooksSubscribed;
        private const int MaterialMessageDurationMilliseconds = 3000;
        private const int SiegeMissingResourcesMessageThrottleMilliseconds = 1000;
        private const int SiegeMissingResourcesSpeechThrottleMilliseconds = 10000;
        private const string MissingWeaponsSpeechFileName = "Other_Warning6.wav";
        private static readonly string[] MissingGoldSpeechFileNames = { "Units_Warning3.wav", "Units_Warning4.wav" };
        private static readonly Random SpeechRandom = new Random();
        private static readonly UnitGoldCostSnapshot<eChimps> VanillaGoldCosts = new UnitGoldCostSnapshot<eChimps>();
        private readonly UnitCostOverrides costOverrides = new UnitCostOverrides(
            unit => GameUnitManagerAPI.Instance.GetUnitGoldCost(unit),
            (unit, value) => GameUnitManagerAPI.Instance.SetUnitGoldCost(unit, value),
            ReadTentGold,
            WriteTentGold,
            unit => GameUnitManagerAPI.Instance.GetUnitGoodCosts(unit),
            (unit, value) => GameUnitManagerAPI.Instance.SetUnitGoodCosts(unit, value));

        public UnitCostsNotificationViewModel Notification { get; } = new UnitCostsNotificationViewModel();
        private TooltipTarget? currentCostTooltipTarget;
        private IReadOnlyList<TooltipLine> recruitmentTooltipLines = Array.Empty<TooltipLine>();

        public UnitCostsRuntime(ManualLogSource log, UnitCostsLobbyViewModel settings)
        {
            this.log = log;
            this.settings = settings;
            Shared.GameplayModActivationGate.Initialize(log, UnitCostsPlugin.PluginGuid, UnitCostsPlugin.PluginName, () => settings.EnableMod);
            Shared.GameplayModActivationGate.StateChanged += OnModeAllowedChanged;
        }

        private bool EffectsEnabled => Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod);

        private Dictionary<string, UnitExtraCostValues> variantCosts = new Dictionary<string, UnitExtraCostValues>();

        private void QuoteVariant(APIShared.VariantOrder order, int player, APIShared.VariantQuote quote)
        {
            if (order.IsBuilding || !EffectsEnabled || !IsUnitCostModeAllowed() || !IsHumanPlayer(player)) return;
            if (variantCosts.TryGetValue(order.Key, out var costs))
                foreach (var pair in costs.Costs) quote.AddCost(pair.Key, pair.Value);
        }

        public void InitializeAfterLibraryLoaded()
        {
            APIShared.VariantOrders.TryRegister(UnitCostsPlugin.PluginGuid, QuoteVariant);
            SubscribeSettingsChanges();
            TryInitializeFeature("horse-link lifecycle", SubscribeUnitTransition);
            TryInitializeFeature("Vanilla gold-cost capture", CaptureVanillaGoldCosts);
            libraryInitialized = true;
            SubscribeHooks();
            if (!EffectsEnabled)
            {
                Shared.DebugLogHelper.LogDebug(log, "UnitCosts disabled; runtime callbacks inactive");
                return;
            }

            TryInitializeFeature("native gold costs", ApplyUnitCosts);
            TryInitializeFeature("extra-cost normalization", settings.NormalizeExtraCostsAfterNativeGoldChange);
            TryInitializeFeature("human extra costs", ApplyHumanExtraUnitCosts);
            callbacksEnabled = true;
        }

        private void SubscribeHooks()
        {
            if (hooksSubscribed)
                return;

            TrySubscribeFeature("gameplay session start", () =>
                Shared.GameplaySessionLifecycle.SubscribeStarted(log, OnSessionStarted));

            TrySubscribeFeature("map unload", () => Shared.MissionEvents.Ended
                    .Subscribe(OnUnloadMap));

            TrySubscribeFeature("placement validation", () => BuildingR3EventHooks.OnPlacementValidation.Observable
                    .Where(args => args.Phase == EventHookPhase.Pre)
                    .Subscribe(OnBuildingPlacementValidation));

            TrySubscribeFeature("building spawn", () => BuildingR3EventHooks.OnBuildingSpawn.Observable
                    .Where(args => args.Phase == EventHookPhase.Post)
                    .Subscribe(OnBuildingSpawn));

            TryInitializeFeature("recruitment action enforcement", () => makeTroopGameActionHook = new MakeTroopGameActionHook(log, () => callbacksEnabled && EffectsEnabled, DecideMakeTroopGameAction));
            TryInitializeFeature("recruitment tooltip", RegisterCostTooltip);
            TryInitializeFeature("recruitment availability UI", () => recruitmentAvailabilityUiHook = new RecruitmentAvailabilityUiHook(log, () => callbacksEnabled && EffectsEnabled, IsNoWeaponsUiActive, IsRecruitmentAvailabilityActive, IsRecruitmentBlockedByExtraCosts));

            hooksSubscribed = true;
            Shared.DebugLogHelper.LogDebug(log, "UnitCosts runtime hooks subscribed");
        }

        private void SubscribeSettingsChanges()
        {
            if (settingsChangedSubscribed)
                return;

            settings.SettingChanged += OnSettingChanged;
            settingsChangedSubscribed = true;
        }

        private void SubscribeUnitTransition()
        {
            if (unitTransitionSubscription != null)
                return;

            unitTransitionSubscription = UnitR3EventHooks.OnUnitTransition.Observable.Subscribe(OnUnitTransition);
            if (unitTransitionSubscription == null)
                throw new InvalidOperationException("Unit transition subscription returned null.");

            Shared.DebugLogHelper.LogDebug(log, "UnitCosts horse-link lifecycle subscribed");
        }

        private void TrySubscribeFeature(string featureName, Func<IDisposable> subscribe)
        {
            try
            {
                IDisposable subscription = subscribe();
                if (subscription != null)
                    subscriptions.Add(subscription);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "UnitCosts/UnitCostsRuntime/TrySubscribeFeature", $"UnitCosts feature '{featureName}' failed; independent features continue: {ex}");
            }
        }

        private void TryInitializeFeature(string featureName, Action initialize)
        {
            try { initialize(); }
            catch (Exception ex)
            {
                Shared.RuntimeHealth.Failure(log, featureName, true, $"UnitCosts feature '{featureName}' failed; independent features continue: {ex}");
            }
        }

        private void OnSettingChanged(string propertyName)
        {

            if (propertyName == nameof(UnitCostsLobbyViewModel.EnableMod))
            {
                if (EffectsEnabled)
                {
                    callbacksEnabled = false;
                    TryInitializeFeature("Vanilla gold-cost capture", CaptureVanillaGoldCosts);
                    TryInitializeFeature("native gold costs", ApplyUnitCosts);
                    TryInitializeFeature("extra-cost normalization", settings.NormalizeExtraCostsAfterNativeGoldChange);
                    TryInitializeFeature("human extra costs", ApplyHumanExtraUnitCosts);
                    callbacksEnabled = true;
                }
                else
                {
                    callbacksEnabled = false;
                    RestoreOwnedUnitCosts();
                    HideMaterialMessage();
                }

                return;
            }

            if (!EffectsEnabled)
                return;

            if (propertyName == nameof(UnitCostsLobbyViewModel.UnitCosts))
            {
                TryInitializeFeature("native gold costs", ApplyUnitCosts);
                TryInitializeFeature("extra-cost normalization", settings.NormalizeExtraCostsAfterNativeGoldChange);
                TryInitializeFeature("human extra costs", ApplyHumanExtraUnitCosts);
            }

            if (propertyName == nameof(UnitCostsLobbyViewModel.HumanExtraUnitCosts))
                TryInitializeFeature("human extra costs", ApplyHumanExtraUnitCosts);
        }

        private void OnSessionStarted(Shared.GameplaySessionStartedContext context)
        {
            try
            {
                if (!loggedPostStartup)
                {
                    loggedPostStartup = true;
                    Shared.DebugLogHelper.LogDebug(log, "UnitCosts runtime confirmed after startup cleanup: gameplay session started.");
                }
                if (!EffectsEnabled)
                    return;
                TryInitializeFeature("native gold costs", ApplyUnitCosts);
                TryInitializeFeature("extra-cost normalization", settings.NormalizeExtraCostsAfterNativeGoldChange);
                TryInitializeFeature("human extra costs", ApplyHumanExtraUnitCosts);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogDebug(log, "UnitCosts gameplay-session initialization failed:", ex);
            }
        }

        private void OnUnloadMap(APIShared.MissionLifecycleNotification args)
        {
            RestoreOwnedUnitCosts(endSession: true);
            HideMaterialMessage();
        }

        private void OnModeAllowedChanged(bool allowed)
        {
            if (!libraryInitialized)
                return;

            if (EffectsEnabled)
            {
                callbacksEnabled = false;
                TryInitializeFeature("Vanilla gold-cost capture", CaptureVanillaGoldCosts);
                TryInitializeFeature("native gold costs", ApplyUnitCosts);
                TryInitializeFeature("extra-cost normalization", settings.NormalizeExtraCostsAfterNativeGoldChange);
                TryInitializeFeature("human extra costs", ApplyHumanExtraUnitCosts);
                callbacksEnabled = true;
            }
            else
            {
                callbacksEnabled = false;
                RestoreOwnedUnitCosts();
                HideMaterialMessage();
            }
        }

        private void ApplyUnitCosts()
        {
            Dictionary<eChimps, UnitCostValues> parsedCosts = settings.ParseUnitCosts();
            int changedValues = 0;
            int appliedNoWeaponsMask = 0;
            foreach (KeyValuePair<eChimps, UnitCostValues> entry in parsedCosts)
            {
                UnitCostValues values = entry.Value;
                TryInitializeFeature("gold cost for " + entry.Key, () => costOverrides.ApplyGold(entry.Key, values.Gold));
                if (TryGetSiegeTentStructure(entry.Key, out eStructs tent))
                    TryInitializeFeature("siege tent cost for " + entry.Key, () => costOverrides.ApplyTentGold(tent, values.Gold));
                try
                {
                    if (IsEuropeanRecruit(entry.Key))
                    {
                        costOverrides.ApplyMaterials(entry.Key, values.NoWeapons);
                        if (values.NoWeapons)
                            appliedNoWeaponsMask |= 1 << ((int)entry.Key - (int)eChimps.CHIMP_TYPE_ARCHER);
                    }
                    if (values.Gold != -1)
                        changedValues++;
                }
                catch (Exception ex)
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "UnitCosts/UnitCostsRuntime/ApplyUnitCosts.could-not-apply-remaining", $"UnitCosts could not apply {entry.Key}; remaining units continue: {ex}");
                }
            }

            noWeaponsUiMask = appliedNoWeaponsMask;
            Shared.DebugLogHelper.LogDebugLimited(log, "UnitCosts/UnitCostsRuntime/ApplyUnitCosts.applied-cost-values", "Applied unit cost values:", changedValues);
        }

        private bool IsNoWeaponsUiActive(eChimps unitType)
        {
            int index = (int)unitType - (int)eChimps.CHIMP_TYPE_ARCHER;
            return callbacksEnabled && EffectsEnabled && index >= 0 && index < 7 &&
                (noWeaponsUiMask & (1 << index)) != 0;
        }

        private void RestoreOwnedUnitCosts(bool endSession = false)
        {
            costOverrides.RestoreAll(ex => Shared.DebugLogHelper.LogErrorLimited(log,
                "UnitCosts.cost-restoration", $"UnitCosts could not restore an owned cost; independent cells continue: {ex}"), endSession);
            noWeaponsUiMask = 0;
            humanExtraCosts.Clear();
            hasHumanExtraCosts = false;
            ClearRecruitmentCostTooltip();
            Shared.DebugLogHelper.LogDebugLimited(log, "UnitCosts.owned-cost-restoration", "Released UnitCosts-owned cost values.");
        }

        private void ApplyHumanExtraUnitCosts()
        {
            humanExtraCosts.Clear();
            variantCosts = UnitCostsLobbyViewModel.ParseSerializedExtraCosts(settings.HumanExtraUnitCosts);
            Dictionary<eChimps, UnitExtraCostValues> parsedCosts = settings.ParseHumanExtraUnitCosts();
            int configuredUnits = 0;
            foreach (KeyValuePair<eChimps, UnitExtraCostValues> entry in parsedCosts)
            {
                humanExtraCosts[entry.Key] = entry.Value;
                if (entry.Value.HasAnyCost())
                    configuredUnits++;
            }

            hasHumanExtraCosts = configuredUnits > 0;
            Shared.DebugLogHelper.LogDebugLimited(log, "UnitCosts/UnitCostsRuntime/ApplyHumanExtraUnitCosts", "Applied human extra unit cost rows:", configuredUnits);
            RefreshCurrentRecruitmentCostTooltip();
        }

        private MakeTroopGameActionDecision DecideMakeTroopGameAction(
            int amount,
            eChimps unitType,
            int rawUnitType,
            bool interpretCtrlSentinel)
        {
            try
            {
                return DecideLocalHumanRecruitment(amount, unitType, rawUnitType, interpretCtrlSentinel);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "UnitCosts/UnitCostsRuntime/DecideMakeTroopGameAction", "UnitCosts local recruitment cost check failed:", ex);
                return MakeTroopGameActionDecision.AllowOriginal();
            }
        }

        private MakeTroopGameActionDecision DecideLocalHumanRecruitment(
            int amount,
            eChimps unitType,
            int rawUnitType,
            bool interpretCtrlSentinel)
        {
            if (!IsUnitCostModeAllowed())
                return MakeTroopGameActionDecision.AllowOriginal();

            if (amount <= 0)
                return MakeTroopGameActionDecision.AllowOriginal();

            int playerId = GetLocalHumanPlayerId();
            if (playerId <= 0)
                return MakeTroopGameActionDecision.AllowOriginal();

            // Without positive extra costs this mod must not reinterpret
            // Vanilla's Ctrl sentinel or duplicate native affordability checks.
            if (APIShared.VariantOrders.Current(playerId)?.IsBuilding == false || !TryGetHumanExtraCosts(unitType, out UnitExtraCostValues costs))
                return MakeTroopGameActionDecision.AllowOriginal();

            int extraAffordableAmount = -1;
            eGoods extraLimitingGood = eGoods.STORED_NULL;
            bool extraLimitingHorse = false;
            int extraLimitingRequiredPerUnit = 0;
            int extraLimitingAvailableAmount = 0;
            bool hasPositiveExtraCost = TryGetMaxAffordableExtraCostAmount(
                playerId,
                costs,
                out extraAffordableAmount,
                out extraLimitingGood,
                out extraLimitingHorse,
                out extraLimitingRequiredPerUnit,
                out extraLimitingAvailableAmount);

            if (!hasPositiveExtraCost)
                return MakeTroopGameActionDecision.AllowOriginal();

            int vanillaRequestedAmount = amount;
            if (interpretCtrlSentinel &&
                !TryGetCurrentVanillaRecruitAmount(unitType, out vanillaRequestedAmount))
            {
                // Keep the extra-cost ceiling even when the transient UI preview
                // is unavailable. Native recruitment still applies all Vanilla costs.
                Shared.DebugLogHelper.LogWarningLimited(log, "UnitCosts/UnitCostsRuntime/DecideLocalHumanRecruitment.could-not-resolve-vanilla", $"UnitCosts could not resolve Vanilla's current Ctrl amount; forwarding the " +
                    $"extra-cost ceiling instead: unit={unitType}, player={playerId}, " +
                    $"extraAffordable={extraAffordableAmount}, rawUnitType={rawUnitType}.");
                if (extraAffordableAmount > 0)
                    return MakeTroopGameActionDecision.ForwardAmount(extraAffordableAmount);

                ShowMissingResourcesMessage(extraLimitingGood, extraLimitingHorse);
                return MakeTroopGameActionDecision.BlockAction();
            }

            APIShared.Recruitment.RecruitmentConstraintDecision constraint =
                APIShared.Recruitment.RecruitmentRequestPolicy.ApplyMaximum(
                    amount,
                    vanillaRequestedAmount,
                    extraAffordableAmount,
                    interpretCtrlSentinel);

            Shared.DebugLogHelper.LogDebugLimited(log, "UnitCosts/UnitCostsRuntime/DecideLocalHumanRecruitment.extra-cost-recruitment-decision", "UnitCosts extra-cost recruitment decision:",
                "unit", unitType,
                "player", playerId,
                "incomingAmount", amount,
                "interpretCtrlSentinel", interpretCtrlSentinel,
                "vanillaRequestedAmount", vanillaRequestedAmount,
                "effectiveRequestedAmount", constraint.EffectiveRequestedAmount,
                "extraAffordable", extraAffordableAmount,
                "extraLimitingGood", extraLimitingGood,
                "extraLimitingHorse", extraLimitingHorse,
                "extraRequiredPerUnit", extraLimitingRequiredPerUnit,
                "extraAvailable", extraLimitingAvailableAmount,
                "constraintAction", constraint.Action,
                "forwardedAmount", constraint.AmountToForward,
                "rawUnitType", rawUnitType);

            switch (constraint.Action)
            {
                case APIShared.Recruitment.RecruitmentConstraintAction.PreserveOriginal:
                    return MakeTroopGameActionDecision.AllowOriginal();
                case APIShared.Recruitment.RecruitmentConstraintAction.ForwardAmount:
                    return MakeTroopGameActionDecision.ForwardAmount(constraint.AmountToForward);
                default:
                    ShowMissingResourcesMessage(extraLimitingGood, extraLimitingHorse);
                    return MakeTroopGameActionDecision.BlockAction();
            }
        }

        private void RegisterCostTooltip()
        {
            if (!TooltipPresentation.TryRegisterContent(UnitCostsPlugin.PluginGuid, "ExtraCosts",
                TooltipTarget.Recruitment | TooltipTarget.SiegeConstruction, TooltipPlacement.InlineAfterCosts,
                GetCostTooltip, out string reason)) throw new InvalidOperationException(reason);
            if (!TooltipPresentation.TryRegisterText(UnitCostsPlugin.PluginGuid, "SiegeNotification", TooltipTarget.SiegeConstruction,
                TooltipPlacement.AfterMainLine, context => context.IsActive && EffectsEnabled && Notification.IsVisible ? Notification.Message : null,
                out reason)) throw new InvalidOperationException(reason);
        }

        private IReadOnlyList<TooltipLine> GetCostTooltip(TooltipContext context)
        {
            if (!callbacksEnabled || !EffectsEnabled || !context.IsActive || !context.UnitType.HasValue)
            {
                if (currentCostTooltipTarget == context.Target) { ClearRecruitmentCostTooltip(); currentCostTooltipTarget = null; }
                return Array.Empty<TooltipLine>();
            }
            currentCostTooltipTarget = context.Target;
            currentTooltipUnitType = (eChimps)context.UnitType.Value;
            currentTooltipMultiplier = context.Quantity;
            currentTooltipUsesRecruitAmount = context.Target == TooltipTarget.Recruitment;
            hasCurrentTooltipUnitType = true;
            RefreshCurrentRecruitmentCostTooltip();
            return recruitmentTooltipLines;
        }

        private void RefreshCurrentRecruitmentCostTooltip()
        {
            if (!hasCurrentTooltipUnitType)
                return;

            if (!IsUnitCostModeAllowed())
            {
                ClearRecruitmentCostEntries();
                return;
            }

            if (currentTooltipUsesRecruitAmount && MainViewModel.Instance != null)
                currentTooltipMultiplier = Math.Max(1, GetLastTroopsAmountToMake(MainViewModel.Instance));

            int playerId = GetLocalHumanPlayerId();
            if (playerId <= 0 || !TryGetHumanExtraCosts(currentTooltipUnitType, out UnitExtraCostValues costs))
            {
                ClearRecruitmentCostEntries();
                return;
            }

            if (RecruitmentCostStateMatches(playerId, costs, currentTooltipMultiplier))
                return;

            var entries = CreateRecruitmentCostEntries(playerId, costs, currentTooltipMultiplier);
            var segments = new List<TooltipSegment>(entries.Count * 3);
            foreach (var entry in entries)
            {
                segments.Add(new TooltipText(entry.Amount)); segments.Add(new TooltipSymbol(entry.Image));
                segments.Add(new TooltipText(entry.AmountAvailable));
            }
            recruitmentTooltipLines = segments.Count == 0 ? Array.Empty<TooltipLine>() : new[] { new TooltipLine(segments.ToArray()) };
        }

        private List<UnitRecruitmentCostEntry> CreateRecruitmentCostEntries(int playerId, UnitExtraCostValues costs, int multiplier)
        {
            List<UnitRecruitmentCostEntry> entries = new List<UnitRecruitmentCostEntry>();
            recruitmentCostSnapshot.Clear();
            foreach (KeyValuePair<eGoods, int> entry in costs.CostEntries)
            {
                int amount = entry.Value * multiplier;
                if (entry.Key == eGoods.STORED_GOLD)
                {
                    if (amount == 0)
                        continue;
                }
                else if (amount <= 0)
                {
                    continue;
                }

                int availableAmount = GetAvailableGoodAmount(playerId, entry.Key);
                recruitmentCostSnapshot.Add(new RecruitmentCostSnapshotEntry(entry.Key, entry.Value, availableAmount));
                entries.Add(new UnitRecruitmentCostEntry
                {
                    Amount = "   " + amount + " ",
                    AmountAvailable = $"({availableAmount})",
                    Image = GetGoodImage(entry.Key)
                });
            }

            int availableHorses = 0;
            if (costs.RequiresHorse)
            {
                availableHorses = CountAvailableHorseSlots(playerId);
                entries.Add(new UnitRecruitmentCostEntry
                {
                    Amount = "   " + multiplier + " ",
                    AmountAvailable = $"({availableHorses})",
                    Image = GetHorseImage()
                });
            }

            recruitmentCostSnapshotPlayerId = playerId;
            recruitmentCostSnapshotUnitType = currentTooltipUnitType;
            recruitmentCostSnapshotMultiplier = multiplier;
            recruitmentCostSnapshotRequiresHorse = costs.RequiresHorse;
            recruitmentCostSnapshotAvailableHorses = availableHorses;
            recruitmentCostSnapshotValid = true;
            return entries;
        }

        private bool RecruitmentCostStateMatches(int playerId, UnitExtraCostValues costs, int multiplier)
        {
            if (!recruitmentCostSnapshotValid ||
                recruitmentCostSnapshotPlayerId != playerId ||
                recruitmentCostSnapshotUnitType != currentTooltipUnitType ||
                recruitmentCostSnapshotMultiplier != multiplier)
            {
                return false;
            }

            if (recruitmentCostSnapshotRequiresHorse != costs.RequiresHorse ||
                (costs.RequiresHorse && recruitmentCostSnapshotAvailableHorses != CountAvailableHorseSlots(playerId)))
            {
                return false;
            }

            int snapshotIndex = 0;
            foreach (KeyValuePair<eGoods, int> entry in costs.CostEntries)
            {
                int amount = entry.Value * multiplier;
                if ((entry.Key == eGoods.STORED_GOLD && amount == 0) ||
                    (entry.Key != eGoods.STORED_GOLD && amount <= 0))
                {
                    continue;
                }

                if (snapshotIndex >= recruitmentCostSnapshot.Count)
                    return false;

                RecruitmentCostSnapshotEntry snapshot = recruitmentCostSnapshot[snapshotIndex++];
                if (snapshot.Good != entry.Key ||
                    snapshot.AmountPerUnit != entry.Value ||
                    snapshot.AvailableAmount != GetAvailableGoodAmount(playerId, entry.Key))
                {
                    return false;
                }
            }

            return snapshotIndex == recruitmentCostSnapshot.Count;
        }

        private static int GetAvailableGoodAmount(int playerId, eGoods good)
        {
            return Math.Max(0, GamePlayerManagerAPI.Instance.GetGoodAmount(playerId, good));
        }

        // Set from the parsed human extra-cost rows; the shared recruitment pass stays idle without them.
        private bool hasHumanExtraCosts;

        // Activity callback of the APIShared recruitment-availability registration.
        internal bool IsRecruitmentAvailabilityActive() =>
            hasHumanExtraCosts && EffectsEnabled && IsUnitCostModeAllowed();

        // Queried by APIShared for each still-enabled Vanilla recruit button; side-effect free. Buttons
        // of one GUI check share context.Sequence, so the stable query is answered once per check.
        internal bool IsRecruitmentBlockedByExtraCosts(APIShared.Recruitment.RecruitmentAvailabilityContext context, eChimps unitType)
        {
            if (!context.IsLocalPlayerHuman || context.LocalPlayerId <= 0 ||
                APIShared.VariantOrders.Current(context.LocalPlayerId)?.IsBuilding == false)
                return false;

            if (!TryGetHumanExtraCosts(unitType, out UnitExtraCostValues costs))
                return false;

            int amount = context.HoveredUnitType == eChimps.CHIMP_NUM_TYPES ? 1 : Math.Max(1, context.VanillaAmountToMake);
            long previousScope = horseCountScope;
            horseCountScope = context.Sequence;
            try
            {
                return !HasEnoughExtraCosts(context.LocalPlayerId, costs, amount, out eGoods _, out bool _, out int _, out int _);
            }
            finally
            {
                horseCountScope = previousScope;
            }
        }

        private static bool TryGetSiegeUnitFromMapper(eMappers mapper, out eChimps unitType)
        {
            switch (mapper)
            {
                case eMappers.MAPPER_CATAPULT:
                    unitType = eChimps.CHIMP_TYPE_CATAPULT;
                    return true;
                case eMappers.MAPPER_TREBUCHET:
                    unitType = eChimps.CHIMP_TYPE_TREBUCHET;
                    return true;
                case eMappers.MAPPER_BATTERING_RAM:
                    unitType = eChimps.CHIMP_TYPE_BATTERING_RAM;
                    return true;
                case eMappers.MAPPER_SIEGE_TOWER:
                    unitType = eChimps.CHIMP_TYPE_SIEGE_TOWER;
                    return true;
                case eMappers.MAPPER_PORTABLE_SHIELD:
                    unitType = eChimps.CHIMP_TYPE_PORTABLE_SHIELD;
                    return true;
                case eMappers.MAPPER_PEOPLE_ARAB_BALLISTA:
                case eMappers.MAPPER_ARAB_BALLISTA:
                    unitType = eChimps.CHIMP_TYPE_ARAB_BALLISTA;
                    return true;
                default:
                    unitType = eChimps.CHIMP_TYPE_NULL;
                    return false;
            }
        }

        private void ClearRecruitmentCostTooltip()
        {
            hasCurrentTooltipUnitType = false;
            currentTooltipUnitType = eChimps.CHIMP_TYPE_NULL;
            currentTooltipMultiplier = 1;
            currentTooltipUsesRecruitAmount = false;
            ClearRecruitmentCostEntries();
        }

        private void ClearRecruitmentCostEntries()
        {
            recruitmentCostSnapshot.Clear();
            recruitmentCostSnapshotValid = false;
            recruitmentTooltipLines = Array.Empty<TooltipLine>();
        }

        private readonly struct RecruitmentCostSnapshotEntry
        {
            public RecruitmentCostSnapshotEntry(eGoods good, int amountPerUnit, int availableAmount)
            {
                Good = good;
                AmountPerUnit = amountPerUnit;
                AvailableAmount = availableAmount;
            }

            public eGoods Good { get; }
            public int AmountPerUnit { get; }
            public int AvailableAmount { get; }
        }

        private unsafe void OnUnitTransition(UnitTransitionEventArgs args)
        {
            try
            {
                if (args.Phase != EventHookPhase.Pre)
                    return;

                if (args.Source == UnitTransitionSource.Disband)
                {
                    TryConsumeStableHorseForDisband(args.UnitId, args.PlayerOwnerId);
                    return;
                }

                // Source test first: most transitions (AI, peasants, upgrades) never reach the mode policy.
                if (args.Source != UnitTransitionSource.EuropeanBarracks &&
                    args.Source != UnitTransitionSource.MercenaryOutpost)
                    return;

                if (!EffectsEnabled || !IsUnitCostModeAllowed())
                    return;

                int playerId = args.PlayerOwnerId;
                if (APIShared.VariantOrders.Current(playerId)?.IsBuilding == false ||
                    (UnitAccess.TryGetById(args.UnitId, out GameUnit* subject, out _) &&
                     APIShared.VariantIdentity.LiveUnit(args.UnitId, subject->r_GlobalId, out _) != APIShared.VariantKind.Original))
                    return;
                if (!IsHumanPlayer(playerId))
                    return;

                if (!TryGetHumanExtraCosts(args.NextUnitType, out UnitExtraCostValues costs))
                    return;

                if (!HasEnoughExtraCosts(playerId, costs, 1, out eGoods missingGood, out bool missingHorse, out int requiredAmount, out int availableAmount))
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitCosts/UnitCostsRuntime/OnUnitTransition.extra-cost-missing",
                            "UnitCosts transition extra cost missing:",
                            "unit", args.NextUnitType,
                            "player", playerId,
                            "missing", missingHorse ? "HORSE" : missingGood.ToString(),
                            "required", requiredAmount,
                            "available", availableAmount);
                    return;
                }

                StableHorseSlot horseSlot = default;
                uint horseUnitGlobalId = 0;
                bool horseLinked = false;
                if (costs.RequiresHorse)
                {
                    // This hook is UnitCosts' existing successful recruitment commit point.
                    // Reserve the horse before charging the remaining extra costs.
                    if (!TryReserveRecruitmentHorse(args.UnitId, playerId, out horseSlot, out horseUnitGlobalId))
                    {
                        {
                            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                                LogDebug("UnitCosts/UnitCostsRuntime/OnUnitTransition.horse-link-failed",
                            "UnitCosts transition horse link failed:",
                            "unit", args.NextUnitType,
                            "unitId", args.UnitId,
                            "player", playerId);
                        }
                        return;
                    }

                    horseLinked = true;
                }

                try
                {
                    ApplyExtraCosts(playerId, costs, 1);
                }
                catch
                {
                    if (horseLinked && !StableHorseAccess.Current.TryRelease(horseSlot, args.UnitId, horseUnitGlobalId))
                    {
                        Shared.DebugLogHelper.LogErrorLimited(log, "UnitCosts/recruitment-horse-rollback",
                            "UnitCosts could not release the horse after failed recruitment costs:", args.UnitId, horseUnitGlobalId);
                    }
                    throw;
                }
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "UnitCosts/UnitCostsRuntime/OnUnitTransition.failed", "UnitCosts OnUnitTransition failed:", ex);
            }
        }

        private void OnBuildingPlacementValidation(BuildingPlacementValidationEventArgs args)
        {
            try
            {
                if (!EffectsEnabled || !IsUnitCostModeAllowed())
                    return;

                if (APIShared.VariantOrders.Current(args.PlayerId) != null || !IsHumanPlayer(args.PlayerId) || !IsLocalPlayer(args.PlayerId))
                    return;

                if (!TryGetSiegeUnitFromMapper(args.Mappers, out eChimps unitType))
                    return;

                if (!TryGetHumanExtraCosts(unitType, out UnitExtraCostValues costs))
                    return;

                if (HasEnoughExtraCosts(args.PlayerId, costs, 1, out eGoods missingGood, out bool missingHorse, out int requiredAmount, out int availableAmount))
                    return;

                args.CustomValidationRules = true;
                args.ForceBlockPlacementState = true;
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitCosts/UnitCostsRuntime/OnBuildingPlacementValidation.blocked-siege-placement",
                        "UnitCosts blocked siege placement:",
                        "unit", unitType,
                        "player", args.PlayerId,
                        "missing", missingHorse ? "HORSE" : missingGood.ToString(),
                        "required", requiredAmount,
                        "available", availableAmount,
                        "mapper", args.Mappers);
                ShowMissingResourcesMessageThrottledForSiege(missingGood);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "UnitCosts/UnitCostsRuntime/OnBuildingPlacementValidation.siege-placement-validation-failed", "UnitCosts siege placement validation failed:", ex);
            }
        }

        private void OnBuildingSpawn(BuildingSpawnEventArgs args)
        {
            try
            {
                if (!EffectsEnabled || !IsUnitCostModeAllowed())
                    return;

                if (APIShared.VariantOrders.Current(args.PlayerId) != null || !IsHumanPlayer(args.PlayerId))
                    return;

                if (!TryGetSiegeUnitFromTentStructure(args.Building, out eChimps unitType))
                    return;

                if (!TryGetHumanExtraCosts(unitType, out UnitExtraCostValues costs))
                    return;

                if (!HasEnoughExtraCosts(args.PlayerId, costs, 1, out eGoods missingGood, out bool missingHorse, out int requiredAmount, out int availableAmount))
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitCosts/UnitCostsRuntime/OnBuildingSpawn.siege-extra-cost-skipped",
                            "UnitCosts siege extra cost skipped after spawn because resources are missing:",
                            "unit", unitType,
                            "player", args.PlayerId,
                            "missing", missingHorse ? "HORSE" : missingGood.ToString(),
                            "required", requiredAmount,
                            "available", availableAmount,
                            "building", args.Building);
                    if (IsLocalPlayer(args.PlayerId))
                        ShowMissingResourcesMessageThrottledForSiege(missingGood);
                    return;
                }

                ApplyExtraCosts(args.PlayerId, costs, 1);
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitCosts/UnitCostsRuntime/OnBuildingSpawn.applied-siege-extra",
                    "UnitCosts applied siege extra costs:",
                    "unit", unitType,
                    "player", args.PlayerId,
                    "building", args.Building);
                }
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "UnitCosts/UnitCostsRuntime/OnBuildingSpawn.building-spawn-failed", "UnitCosts OnBuildingSpawn failed:", ex);
            }
        }

        private bool TryGetHumanExtraCosts(eChimps unitType, out UnitExtraCostValues costs)
        {
            if (humanExtraCosts.TryGetValue(unitType, out costs) && costs.HasAnyCost())
                return true;

            costs = null;
            return false;
        }

        private static bool HasEnoughExtraCosts(
            int playerId,
            UnitExtraCostValues costs,
            int multiplier,
            out eGoods missingGood,
            out bool missingHorse,
            out int requiredAmount,
            out int availableAmount)
        {
            foreach (KeyValuePair<eGoods, int> entry in costs.Costs)
            {
                int required = entry.Value * multiplier;
                if (required <= 0)
                    continue;

                int available = GamePlayerManagerAPI.Instance.GetGoodAmount(playerId, entry.Key);
                if (available < required)
                {
                    missingGood = entry.Key;
                    missingHorse = false;
                    requiredAmount = required;
                    availableAmount = available;
                    return false;
                }
            }

            if (costs.RequiresHorse)
            {
                int availableHorses = CountAvailableHorseSlots(playerId);
                if (availableHorses < multiplier)
                {
                    missingGood = eGoods.STORED_NULL;
                    missingHorse = true;
                    requiredAmount = multiplier;
                    availableAmount = availableHorses;
                    return false;
                }
            }

            missingGood = eGoods.STORED_NULL;
            missingHorse = false;
            requiredAmount = 0;
            availableAmount = 0;
            return true;
        }

        private static bool TryGetMaxAffordableExtraCostAmount(
            int playerId,
            UnitExtraCostValues costs,
            out int affordableAmount,
            out eGoods limitingGood,
            out bool limitingHorse,
            out int limitingRequiredPerUnit,
            out int limitingAvailableAmount)
        {
            bool hasPositiveCost = false;
            affordableAmount = int.MaxValue;
            limitingGood = eGoods.STORED_NULL;
            limitingHorse = false;
            limitingRequiredPerUnit = 0;
            limitingAvailableAmount = 0;

            foreach (KeyValuePair<eGoods, int> entry in costs.Costs)
            {
                int requiredPerUnit = entry.Value;
                if (requiredPerUnit <= 0)
                    continue;

                hasPositiveCost = true;
                int available = Math.Max(0, GamePlayerManagerAPI.Instance.GetGoodAmount(playerId, entry.Key));
                int affordableForGood = available / requiredPerUnit;
                if (affordableForGood >= affordableAmount)
                    continue;

                affordableAmount = affordableForGood;
                limitingGood = entry.Key;
                limitingHorse = false;
                limitingRequiredPerUnit = requiredPerUnit;
                limitingAvailableAmount = available;
            }

            if (costs.RequiresHorse)
            {
                hasPositiveCost = true;
                int availableHorses = CountAvailableHorseSlots(playerId);
                if (availableHorses < affordableAmount)
                {
                    affordableAmount = UnitExtraHorseCostPolicy.ApplyHorseAffordabilityLimit(
                        affordableAmount,
                        availableHorses);
                    limitingGood = eGoods.STORED_NULL;
                    limitingHorse = true;
                    limitingRequiredPerUnit = 1;
                    limitingAvailableAmount = availableHorses;
                }
            }

            if (hasPositiveCost)
                return true;

            affordableAmount = 0;
            return false;
        }

        private static void ApplyExtraCosts(int playerId, UnitExtraCostValues costs, int multiplier)
        {
            foreach (KeyValuePair<eGoods, int> entry in costs.Costs)
            {
                int amount = entry.Value * multiplier;
                if (amount > 0)
                {
                    GamePlayerManagerAPI.Instance.RemoveGood(playerId, entry.Key, amount);
                }
                else if (amount < 0 && entry.Key == eGoods.STORED_GOLD)
                {
                    GamePlayerManagerAPI.Instance.TryAddGood(playerId, entry.Key, -amount);
                }
            }
        }

        // Non-zero while answering one shared recruitment-availability check (its Sequence). Nothing
        // mutates stables between the buttons of one check, so their horse counts can be shared.
        [ThreadStatic] private static long horseCountScope;
        [ThreadStatic] private static long horseCountStoredScope;
        [ThreadStatic] private static int horseCountStoredPlayer;
        [ThreadStatic] private static int horseCountStoredValue;

        private static int CountAvailableHorseSlots(int playerId)
        {
            if (horseCountScope != 0 && horseCountStoredScope == horseCountScope && horseCountStoredPlayer == playerId)
                return horseCountStoredValue;

            int count = StableHorseAccess.Current.CountAvailable(playerId);
            if (horseCountScope != 0)
            {
                horseCountStoredScope = horseCountScope;
                horseCountStoredPlayer = playerId;
                horseCountStoredValue = count;
            }
            return count;
        }

        private static unsafe bool TryReserveRecruitmentHorse(int unitId, int playerId,
            out StableHorseSlot slot, out uint unitGlobalId)
        {
            slot = default;
            unitGlobalId = 0;
            if (!UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                unit->r_ControllableForPlayerId != playerId)
            {
                return false;
            }

            var horses = StableHorseAccess.Current;
            var candidates = horses.FindAvailable(playerId, 1);
            if (candidates.Count == 0)
                return false;

            slot = candidates[0];
            unitGlobalId = unit->r_GlobalId;
            return horses.TryReserve(slot, unitId, unitGlobalId);
        }

        private unsafe void TryConsumeStableHorseForDisband(int unitId, int playerId)
        {
            if (playerId <= 0 || !UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                unit->r_ControllableForPlayerId != playerId)
            {
                return;
            }

            var horses = StableHorseAccess.Current;
            uint globalId = unit->r_GlobalId;
            StableHorseLinkStatus status = horses.FindLink(unitId, globalId, playerId, out StableHorseSlot slot);
            if (status == StableHorseLinkStatus.NoLink)
                return;

            if (status != StableHorseLinkStatus.Linked ||
                !horses.TryConsume(slot, unitId, globalId, reduceStock: true, validateAllLinks: false, out _))
            {
                Shared.DebugLogHelper.LogDebugLimited(log, "UnitCosts/disband-horse", "UnitCosts could not consume the disbanded unit's horse:",
                    "unitId", unitId, "unitGlobalId", globalId, "status", status);
            }
        }

        private static int GetLocalHumanPlayerId()
        {
            int playerId = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            return IsHumanPlayer(playerId) ? playerId : -1;
        }

        private static bool IsUnitCostModeAllowed() =>
            Shared.GameplayModActivationGate.IsFeatureAllowed(UnitCostsPlugin.PluginGuid, Shared.GameplayFeatureId.UnitCostEnforcement);

        private static bool IsHumanPlayer(int playerId)
        {
            try
            {
                return GamePlayerManagerAPI.Instance.IsPlayerIdValid(playerId) &&
                    !GamePlayerManagerAPI.Instance.IsAIPlayer(playerId);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsLocalPlayer(int playerId)
        {
            return playerId == GetLocalHumanPlayerId();
        }

        private void LogDebug(string site, params object[] parts)
        {
            Shared.DebugLogHelper.LogDebugLimited(log, site, parts);
        }

        private void ShowMissingResourcesMessage(eGoods missingGood, bool missingHorse = false)
        {
            PlayMissingResourcesSpeech(missingHorse ? eGoods.STORED_NULL : missingGood);
            DisplayMaterialNotification(SerpLocalization.Get(SerpLocalization.ResourcesMissing));
        }

        private void ShowMissingResourcesMessageThrottledForSiege(eGoods missingGood)
        {
            DateTime now = DateTime.UtcNow;
            if (now >= nextSiegeMissingResourcesSpeechUtc)
            {
                nextSiegeMissingResourcesSpeechUtc = now.AddMilliseconds(SiegeMissingResourcesSpeechThrottleMilliseconds);
                PlayMissingResourcesSpeech(missingGood);
            }

            if (now >= nextSiegeMissingResourcesMessageUtc)
            {
                nextSiegeMissingResourcesMessageUtc = now.AddMilliseconds(SiegeMissingResourcesMessageThrottleMilliseconds);
                DisplayMaterialNotification(SerpLocalization.Get(SerpLocalization.ResourcesMissing));
            }
        }

        private void PlayMissingResourcesSpeech(eGoods missingGood)
        {
            try
            {
                string speechFileName = missingGood == eGoods.STORED_GOLD
                    ? GetRandomSpeechFileName(MissingGoldSpeechFileNames)
                    : MissingWeaponsSpeechFileName;
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitCosts/UnitCostsRuntime/PlayMissingResourcesSpeech.missing-resources-speech", "UnitCosts missing resources speech:", "good", missingGood, "file", speechFileName);
                }

                SFXManager.instance?.playSpeech(
                    1,
                    speechFileName,
                    1f);
            }
            catch (Exception ex)
            {
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitCosts/UnitCostsRuntime/PlayMissingResourcesSpeech.could-not-play-missing", "Could not play UnitCosts missing resources speech:", ex.Message);
                }
            }
        }

        private static string GetRandomSpeechFileName(string[] speechFileNames)
        {
            lock (SpeechRandom)
            {
                return speechFileNames[SpeechRandom.Next(speechFileNames.Length)];
            }
        }

        private void DisplayMaterialNotification(string message)
        {
            Notification.Show(message);
            CancelMaterialMessageTimer();
            materialMessageTimerHandle = GameTimeManagerAPI.Instance.GetTimerEngine().AddDelayedAction(
                MaterialMessageDurationMilliseconds,
                OnMaterialMessageTimerElapsed,
                null);
        }

        private void OnMaterialMessageTimerElapsed()
        {
            materialMessageTimerHandle = null;
            Notification.Hide();
        }

        private void HideMaterialMessage()
        {
            CancelMaterialMessageTimer();
            Notification.Hide();
        }

        private void CancelMaterialMessageTimer()
        {
            if (string.IsNullOrEmpty(materialMessageTimerHandle))
                return;

            try
            {
                GameTimeManagerAPI.Instance.GetTimerEngine().RemoveAction(materialMessageTimerHandle);
            }
            catch (Exception ex)
            {
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitCosts/UnitCostsRuntime/CancelMaterialMessageTimer", "Could not cancel UnitCosts material message timer:", ex.Message);
                }
            }

            materialMessageTimerHandle = null;
        }

        // Both fields are public in the shipped Assembly-CSharp; typed reads avoid per-frame boxing.
        private static eChimps GetLastTroopBuildChimp(MainViewModel mainViewModel)
        {
            if (mainViewModel == null)
                return eChimps.CHIMP_TYPE_ARCHER;

            return (eChimps)(int)mainViewModel.lastTroopBuildChimp;
        }

        private static int GetLastTroopsAmountToMake(MainViewModel mainViewModel)
        {
            if (mainViewModel == null)
                return 1;

            return Math.Max(1, mainViewModel.lastTroopsAmountToMake);
        }

        private static bool TryGetCurrentVanillaRecruitAmount(eChimps unitType, out int amount)
        {
            amount = 0;
            MainViewModel mainViewModel = MainViewModel.Instance;
            if (mainViewModel == null)
                return false;

            if ((eChimps)(int)mainViewModel.lastTroopBuildChimp != unitType)
                return false;

            amount = Math.Max(0, mainViewModel.lastTroopsAmountToMake);
            return true;
        }

        private static Noesis.ImageSource GetGoodImage(eGoods good)
        {
            return MainViewModel.Instance.getSmallGoodsIcon((int)good);
        }

        private static Noesis.ImageSource GetHorseImage()
        {
            try
            {
                return Noesis.GUI.GetApplicationResources()?["UI-Buttons M025"] as Noesis.ImageSource;
            }
            catch
            {
                return null;
            }
        }

        private void CaptureVanillaGoldCosts()
        {
            foreach (eChimps unitType in GetRecruitTypes())
            {
                if (!VanillaGoldCosts.CaptureIfMissing(unitType, () => ReadVanillaUnitGoldCost(unitType), out Exception error))
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "UnitCosts/UnitCostsRuntime/CaptureVanillaGoldCosts", $"UnitCosts could not capture the Vanilla gold cost for {unitType}; " +
                        $"The startup cost tooltip is unavailable for this unit: {error}");
                }
            }
        }

        internal static bool IsEuropeanRecruit(eChimps unitType)
        {
            return unitType >= eChimps.CHIMP_TYPE_ARCHER &&
                unitType <= eChimps.CHIMP_TYPE_KNIGHT;
        }

        private static IEnumerable<eChimps> GetRecruitTypes()
        {
            yield return eChimps.CHIMP_TYPE_ARCHER;
            yield return eChimps.CHIMP_TYPE_SPEARMAN;
            yield return eChimps.CHIMP_TYPE_MACEMAN;
            yield return eChimps.CHIMP_TYPE_XBOWMAN;
            yield return eChimps.CHIMP_TYPE_PIKEMAN;
            yield return eChimps.CHIMP_TYPE_SWORDSMAN;
            yield return eChimps.CHIMP_TYPE_KNIGHT;
            yield return eChimps.CHIMP_TYPE_ENGINEER;
            yield return eChimps.CHIMP_TYPE_CATAPULT;
            yield return eChimps.CHIMP_TYPE_TREBUCHET;
            yield return eChimps.CHIMP_TYPE_BATTERING_RAM;
            yield return eChimps.CHIMP_TYPE_SIEGE_TOWER;
            yield return eChimps.CHIMP_TYPE_PORTABLE_SHIELD;
            yield return eChimps.CHIMP_TYPE_MONK;
            yield return eChimps.CHIMP_TYPE_LADDERMAN;
            yield return eChimps.CHIMP_TYPE_TUNNELER;
            yield return eChimps.CHIMP_TYPE_ARAB_BOW;
            yield return eChimps.CHIMP_TYPE_ARAB_SLAVE;
            yield return eChimps.CHIMP_TYPE_ARAB_SLINGER;
            yield return eChimps.CHIMP_TYPE_ARAB_ASSASIN;
            yield return eChimps.CHIMP_TYPE_ARAB_HORSEMAN;
            yield return eChimps.CHIMP_TYPE_ARAB_SWORDSMAN;
            yield return eChimps.CHIMP_TYPE_ARAB_GRENADIER;
            yield return eChimps.CHIMP_TYPE_ARAB_BALLISTA;
            yield return eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER;
            yield return eChimps.CHIMP_TYPE_BEDOUIN_HEALER;
            yield return eChimps.CHIMP_TYPE_BEDOUIN_EUNUCH;
            yield return eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER;
            yield return eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER;
            yield return eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL;
            yield return eChimps.CHIMP_TYPE_BEDOUIN_SAPPER;
            yield return eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER;
        }

        private static int ReadTentGold(eStructs structure)
        {
            if (!APIShared.Buildings.ConstructionCosts.TryGetCurrent(APIShared.Buildings.ConstructionCostTarget.FromStructure(structure), out var cost, out string reason))
                throw new InvalidOperationException(reason);
            return cost.Gold;
        }

        private static void WriteTentGold(eStructs structure, int amount)
        {
            if (!APIShared.Buildings.ConstructionCosts.TrySetCurrent(APIShared.Buildings.ConstructionCostTarget.FromStructure(structure), eGoods.STORED_GOLD, amount, out string reason))
                throw new InvalidOperationException(reason);
        }

        private static int ReadDefaultTentGold(eStructs structure)
        {
            if (!APIShared.Buildings.ConstructionCosts.TryGetDefault(APIShared.Buildings.ConstructionCostTarget.FromStructure(structure), out var cost, out string reason))
                throw new InvalidOperationException(reason);
            return cost.Gold;
        }

        private static int ReadVanillaUnitGoldCost(eChimps unitType)
        {
            if (TryGetSiegeTentStructure(unitType, out eStructs siegeTentStructure))
            {
                int defaultSiegeTentCost = ReadDefaultTentGold(siegeTentStructure);
                return UnitGoldCostSnapshotPolicy.SelectVanillaCost(true, 0, defaultSiegeTentCost);
            }

            int currentUnitCost = GameUnitManagerAPI.Instance.GetUnitGoldCost(unitType);
            return UnitGoldCostSnapshotPolicy.SelectVanillaCost(false, currentUnitCost, 0);
        }

        private static bool TryGetSiegeTentStructure(eChimps unitType, out eStructs siegeTentStructure)
        {
            switch (unitType)
            {
                case eChimps.CHIMP_TYPE_CATAPULT:
                    siegeTentStructure = eStructs.STRUCT_SIEGE_TENT_CATAPULT;
                    return true;
                case eChimps.CHIMP_TYPE_TREBUCHET:
                    siegeTentStructure = eStructs.STRUCT_SIEGE_TENT_TREBUCHET;
                    return true;
                case eChimps.CHIMP_TYPE_BATTERING_RAM:
                    siegeTentStructure = eStructs.STRUCT_SIEGE_TENT_BATTERING_RAM;
                    return true;
                case eChimps.CHIMP_TYPE_SIEGE_TOWER:
                    siegeTentStructure = eStructs.STRUCT_SIEGE_TENT_SIEGE_TOWER;
                    return true;
                case eChimps.CHIMP_TYPE_PORTABLE_SHIELD:
                    siegeTentStructure = eStructs.STRUCT_SIEGE_TENT_PORTABLE_SHIELD;
                    return true;
                case eChimps.CHIMP_TYPE_ARAB_BALLISTA:
                    siegeTentStructure = eStructs.STRUCT_SIEGE_TENT_ARAB_BALLISTA;
                    return true;
                default:
                    siegeTentStructure = eStructs.STRUCT_NULL;
                    return false;
            }
        }

        private static bool TryGetSiegeUnitFromTentStructure(eStructs siegeTentStructure, out eChimps unitType)
        {
            switch (siegeTentStructure)
            {
                case eStructs.STRUCT_SIEGE_TENT_CATAPULT:
                    unitType = eChimps.CHIMP_TYPE_CATAPULT;
                    return true;
                case eStructs.STRUCT_SIEGE_TENT_TREBUCHET:
                    unitType = eChimps.CHIMP_TYPE_TREBUCHET;
                    return true;
                case eStructs.STRUCT_SIEGE_TENT_BATTERING_RAM:
                    unitType = eChimps.CHIMP_TYPE_BATTERING_RAM;
                    return true;
                case eStructs.STRUCT_SIEGE_TENT_SIEGE_TOWER:
                    unitType = eChimps.CHIMP_TYPE_SIEGE_TOWER;
                    return true;
                case eStructs.STRUCT_SIEGE_TENT_PORTABLE_SHIELD:
                    unitType = eChimps.CHIMP_TYPE_PORTABLE_SHIELD;
                    return true;
                case eStructs.STRUCT_SIEGE_TENT_ARAB_BALLISTA:
                    unitType = eChimps.CHIMP_TYPE_ARAB_BALLISTA;
                    return true;
                default:
                    unitType = eChimps.CHIMP_TYPE_NULL;
                    return false;
            }
        }

        internal static string GetUnitSettingsTooltip(eChimps unitType)
        {
            StringBuilder builder = new StringBuilder(unitType.ToString());
            AppendVanillaGoldCost(builder, unitType);

            return builder.ToString();
        }

        private static void AppendVanillaGoldCost(StringBuilder builder, eChimps unitType)
        {
            int goldCost = GetVanillaTooltipGoldCost(unitType);
            builder.AppendLine();
            builder.Append("vanilla gold: ");
            builder.Append(goldCost);
        }

        private static int GetVanillaTooltipGoldCost(eChimps unitType)
        {
            if (TryGetSiegeTentStructure(unitType, out eStructs siegeTentStructure))
                return GetVanillaSiegeTentGoldCost(siegeTentStructure);

            return GetVanillaGoldCost(unitType);
        }

        private static int GetVanillaSiegeTentGoldCost(eStructs siegeTentStructure)
        {
            try
            {
                return Math.Max(0, ReadDefaultTentGold(siegeTentStructure));
            }
            catch
            {
                return 0;
            }
        }

        private static int GetVanillaGoldCost(eChimps unitType)
        {
            if (VanillaGoldCosts.TryGetValue(unitType, out int goldCost))
                return goldCost;

            try
            {
                return ReadVanillaUnitGoldCost(unitType);
            }
            catch
            {
                return 0;
            }
        }

        internal static string GetLocalizedUnitName(eChimps unitType)
        {
            int translationIndex = GetUnitNameTranslationIndex(unitType);
            if (TryGetLocalizedGameText("TEXT_CHIMP_NAMES", translationIndex, out string localizedName))
                return localizedName;

            string name = unitType.ToString();
            const string prefix = "CHIMP_TYPE_";
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                name = name.Substring(prefix.Length);
            return name.Replace('_', ' ').ToLowerInvariant();
        }

        internal static string GetLocalizedGoodName(eGoods good, string fallback)
        {
            int index = (int)good;
            string translationKey = GetTranslationKey(GoodsTextSection, index);

            if (TryGetGameTextDictionaryValue(translationKey, out string localizedName))
                return localizedName;

            if (TryGetLocalizedGameTextExOnly(GoodsTextSection, index, out localizedName))
                return localizedName;

            return fallback;
        }

        private static bool TryGetGameTextDictionaryValue(string translationKey, out string localizedName)
        {
            localizedName = null;
            if (string.IsNullOrEmpty(translationKey))
                return false;

            if (CrusaderDE.Translate.Instance?.GameTexts != null &&
                CrusaderDE.Translate.Instance.GameTexts.TryGetValue(translationKey, out localizedName) &&
                !string.IsNullOrWhiteSpace(localizedName))
            {
                return true;
            }

            localizedName = null;
            return false;
        }

        private static bool TryGetLocalizedGameTextExOnly(string sectionName, int index, out string localizedName)
        {
            localizedName = null;
            if (string.IsNullOrEmpty(sectionName) || index < 0)
                return false;

            try
            {
                localizedName = GameTranslateAPI.Instance.GetLookUpTextEx(sectionName, index);
                if (!string.IsNullOrWhiteSpace(localizedName) &&
                    !string.Equals(localizedName, GetTranslationKey(sectionName, index), StringComparison.Ordinal))
                {
                    return true;
                }
            }
            catch (Exception)
            {
            }

            localizedName = null;
            return false;
        }

        private static int GetUnitNameTranslationIndex(eChimps unitType)
        {
            switch (unitType)
            {
                case eChimps.CHIMP_TYPE_TUNNELER: return 5;
                case eChimps.CHIMP_TYPE_LADDERMAN: return 29;
                case eChimps.CHIMP_TYPE_ENGINEER: return 30;
                case eChimps.CHIMP_TYPE_MONK: return 37;
                default:
                    return (int)unitType;
            }
        }

        private static bool TryGetLocalizedGameText(string sectionName, int index, out string localizedName)
        {
            localizedName = null;
            if (string.IsNullOrEmpty(sectionName) || index < 0)
                return false;

            try
            {
                localizedName = GameTranslateAPI.Instance.GetLookUpTextEx(sectionName, index);
                if (!string.IsNullOrWhiteSpace(localizedName))
                    return true;
            }
            catch (Exception)
            {
            }

            return TryGetLocalizedGameTextKey(GetTranslationKey(sectionName, index), out localizedName);
        }

        private static bool TryGetLocalizedGameTextKey(string translationKey, out string localizedName)
        {
            localizedName = null;
            if (string.IsNullOrEmpty(translationKey))
                return false;

            try
            {
                localizedName = GameTranslateAPI.Instance.GetLookUpText(translationKey);
                if (!string.IsNullOrWhiteSpace(localizedName) &&
                    !string.Equals(localizedName, translationKey, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            catch (Exception)
            {
            }

            if (CrusaderDE.Translate.Instance?.GameTexts != null &&
                CrusaderDE.Translate.Instance.GameTexts.TryGetValue(translationKey, out localizedName) &&
                !string.IsNullOrWhiteSpace(localizedName))
            {
                return true;
            }

            localizedName = null;
            return false;
        }

        private static string GetTranslationKey(string sectionName, int index)
        {
            return sectionName + "_" + (index + 1).ToString("D3");
        }
    }
}
