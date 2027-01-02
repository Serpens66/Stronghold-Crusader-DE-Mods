using Shared;
using CrusaderDE;
using APIShared;
using BepInEx.Logging;
using APIShared.Presentation;
using APIShared.Buildings;
using Noesis;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.MapLoader;
using SHCDESE.Interop;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;

namespace BuildingCosts
{
    public sealed class BuildingCostsRuntime
    {
        private readonly ManualLogSource log;
        private readonly BuildingCostsLobbyViewModel settings;
        private readonly List<IDisposable> subscriptions = new List<IDisposable>();
        private bool settingsChangedSubscribed;
        private bool hooksSubscribed;
        private bool libraryInitialized;
        private bool vanillaCostTooltipReadFailureLogged;
        private int lastTooltipStruct = int.MinValue;
        private int lastLocalPlayerId = int.MinValue;
        private int lastResourceSignature = int.MinValue;
        private bool lastDetailedTooltipVisible;
        private bool lastCompactTooltipVisible;
        private string lastVanillaTooltipText;
        private string lastVanillaCostText;
        private bool tooltipIsClear = true;
        private IReadOnlyList<TooltipLine> tooltipLines = Array.Empty<TooltipLine>();
        private IBuildingRepairCapability repairCapability;
        private HumanConstructionCostRegistration humanCosts;
        private ConstructionCostModifierHandle baseCosts;
        private bool baseCostsEnabled;
        private int baseCostsUnityThread;
        private int baseCostUpdate;

        private static readonly Dictionary<eMappers, BuildingCostDefinition> BuildingCostDefinitions = CreateBuildingCostDefinitions();

        public BuildingCostsRuntime(ManualLogSource log, BuildingCostsLobbyViewModel settings)
        {
            this.log = log;
            this.settings = settings;
            Shared.GameplayModActivationGate.Initialize(log, BuildingCostsPlugin.PluginGuid, BuildingCostsPlugin.PluginName, () => settings.EnableMod);
            Shared.GameplayModActivationGate.StateChanged += OnModeAllowedChanged;
        }

        private bool EffectsEnabled => Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod);

        public void SubscribeHooks()
        {
            if (!EffectsEnabled)
                return;

            if (hooksSubscribed)
                return;

            try
            {
                subscriptions.Add(Shared.GameplaySessionLifecycle.SubscribeStarted(log, OnSessionStarted, OnSessionEnded));
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BuildingCosts/BuildingCostsRuntime/SubscribeHooks.cost-map-start-subscription", "Building cost map-start subscription failed; direct settings changes continue:", ex);
            }

            try
            {
                InstallUpdateRolloverHook();
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BuildingCosts/BuildingCostsRuntime/SubscribeHooks.could-not-install-cost", "Could not install building cost tooltip hook:", ex);
            }

            hooksSubscribed = true;
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("BuildingCosts/BuildingCostsRuntime/SubscribeHooks.cost-runtime-hooks-subscribed", "Building cost runtime hooks subscribed");
            }
        }

        private Dictionary<string, Dictionary<eGoods, int>> variantCosts = new Dictionary<string, Dictionary<eGoods, int>>();

        private void QuoteVariant(APIShared.VariantOrder order, int player, APIShared.VariantQuote quote)
        {
            if (!order.IsBuilding || !EffectsEnabled || SHCDESE.API.GamePlayerManagerAPI.Instance.IsAIPlayer(player)) return;
            if (variantCosts.TryGetValue(order.Key, out var costs))
                foreach (var pair in costs)
                    if (pair.Value > 0) quote.AddCost(pair.Key, pair.Value);
        }

        public void InitializeAfterLibraryLoaded()
        {
            var targets = new Dictionary<ConstructionCostTarget, string>();
            foreach (var pair in BuildingCostDefinitions)
            {
                var target = ConstructionCostTarget.FromMapper(pair.Key);
                if (target.IsValid && !targets.ContainsKey(target)) targets.Add(target, pair.Key.ToString());
            }
            if (!APIShared.Costs.PurchaseCosts.TryRegister(BuildingCostsPlugin.PluginGuid, true, price =>
            {
                if (!EffectsEnabled) return;
                string key = price.Variant?.Key;
                if (key == null && !targets.TryGetValue(price.Building, out key)) return;
                settings.Profiles.Apply(key, price);
                settings.Adjustments.Apply(key, price);
            }, out string problem)) throw new InvalidOperationException(problem);
            APIShared.VariantOrders.TryRegister(BuildingCostsPlugin.PluginGuid, QuoteVariant);
            if (libraryInitialized)
                return;

            baseCostsUnityThread = Thread.CurrentThread.ManagedThreadId;
            SubscribeSettingsChanges();
            TryRunFeature("human construction registration", EnsureHumanRegistration);
            if (!EffectsEnabled)
            {
                libraryInitialized = true;
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("BuildingCosts/BuildingCostsRuntime/InitializeAfterLibraryLoaded.disabled-runtime-hooks-not", "Building costs disabled; runtime hooks not subscribed");
                }
                return;
            }

            SubscribeHooks();
            RequestRepairCapability();
            TryRunFeature("Vanilla tooltip costs", InitializeVanillaCostTooltips);
            TryRunFeature("building costs", ApplyBuildingCosts);
            libraryInitialized = true;
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("BuildingCosts/BuildingCostsRuntime/InitializeAfterLibraryLoaded.applied-initial-cost-settings", "Applied initial building cost settings");
            }
        }

        private void DeactivateHooks()
        {
            repairCapability?.SetActive(false);
            humanCosts?.SetActive(false);
            ClearBuildingCostTooltip();
            ResetTooltipCache();
        }

        private void RequestRepairCapability()
        {
            if (!EffectsEnabled) return;
            if (repairCapability == null)
            {
                if (!ApiShared.Current.TryGetBuildingRepair(BuildingCostsPlugin.PluginGuid,
                    out repairCapability, out NativeCapabilityDiagnostic diagnostic))
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("BuildingCosts/BuildingCostsRuntime/RequestRepairCapability", "Shared building repair unavailable: " + diagnostic?.Reason);
                    return;
                }
            }
            repairCapability.SetActive(true);
        }

        private void InstallUpdateRolloverHook()
        {
            if (!TooltipPresentation.TryRegisterContent(BuildingCostsPlugin.PluginGuid, "BuildingTooltip",
                TooltipTarget.BuildingCompact | TooltipTarget.BuildingDetailed, TooltipPlacement.InlineAfterCosts,
                GetBuildingTooltip, out string reason)) throw new InvalidOperationException(reason);
        }

        private IReadOnlyList<TooltipLine> GetBuildingTooltip(TooltipContext context)
        {
            if (!EffectsEnabled) { ClearBuildingCostTooltip(); return Array.Empty<TooltipLine>(); }
            if (!context.IsActive) return Array.Empty<TooltipLine>();
            UpdateBuildingCostTooltip(context);
            return tooltipLines;
        }

        private void SubscribeSettingsChanges()
        {
            if (settingsChangedSubscribed)
                return;

            settings.SettingChanged += OnSettingChanged;
            settingsChangedSubscribed = true;
        }

        private void OnSettingChanged(string propertyName)
        {

            if (propertyName == nameof(BuildingCostsLobbyViewModel.EnableMod))
            {
                if (EffectsEnabled)
                {
                    SubscribeHooks();
                    RequestRepairCapability();
                    TryRunFeature("Vanilla tooltip costs", InitializeVanillaCostTooltips);
                    TryRunFeature("building costs", ApplyBuildingCosts);
                }
                else
                {
                    try
                    {
                        UpdateBaseBuildingCosts(active: false);
                    }
                    finally
                    {
                        DeactivateHooks();
                    }
                }

                return;
            }

            if (!EffectsEnabled)
                return;

            if (propertyName == nameof(BuildingCostsLobbyViewModel.HumanExtraBuildingCosts))
                TryRunFeature("human extra building costs", ApplyHumanCosts);

            if (propertyName == nameof(BuildingCostsLobbyViewModel.BuildingCosts))
                TryRunFeature("building costs", ApplyBuildingCosts);
        }

        private void OnSessionStarted(Shared.GameplaySessionStartedContext context)
        {
            if (!EffectsEnabled)
            {
                ResetTooltipCache();
                return;
            }
            try
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("BuildingCosts/BuildingCostsRuntime/OnSessionStarted.started", "Gameplay session started: " + context.Kind);
                ApplyBuildingCosts();
                ResetTooltipCache();
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BuildingCosts/BuildingCostsRuntime/OnSessionStarted.initialization-failed", "Gameplay session initialization failed:", ex);
            }
        }

        private void OnModeAllowedChanged(bool allowed)
        {
            if (!libraryInitialized)
                return;

            if (EffectsEnabled)
            {
                SubscribeHooks();
                RequestRepairCapability();
                TryRunFeature("Vanilla tooltip costs", InitializeVanillaCostTooltips);
                TryRunFeature("building costs", ApplyBuildingCosts);
            }
            else
            {
                try { UpdateBaseBuildingCosts(active: false); }
                finally { DeactivateHooks(); }
            }
        }

        private void InitializeVanillaCostTooltips()
        {
            Dictionary<eMappers, BuildingCostValues> vanillaCosts = new Dictionary<eMappers, BuildingCostValues>();

            foreach (BuildingCostsLobbyViewModel.CostEntryViewModel entry in settings.CostEntries)
            {
                if (!Enum.TryParse(entry.Key, true, out eMappers mapper) ||
                    !BuildingCostDefinitions.TryGetValue(mapper, out BuildingCostDefinition definition) ||
                    definition.Structures.Length == 0)
                {
                    continue;
                }

                eStructs structure = definition.Structures[0];
                try
                {
                    ConstructionCostValues cost = ReadDefault(ConstructionCostTarget.FromMapper(definition.Mapper));
                    vanillaCosts[mapper] = new BuildingCostValues(
                        cost.Wood,
                        cost.Stone,
                        cost.Iron,
                        cost.Pitch,
                        cost.Gold);
                }
                catch (Exception ex)
                {
                    if (!vanillaCostTooltipReadFailureLogged)
                    {
                        vanillaCostTooltipReadFailureLogged = true;
                        Shared.DebugLogHelper.LogErrorLimited(log, "BuildingCosts/BuildingCostsRuntime/InitializeVanillaCostTooltips", "Could not read vanilla building costs for options tooltip:", mapper, structure, ex);
                    }
                }
            }

            settings.SetVanillaCostToolTips(vanillaCosts);
        }

        private void ApplyBuildingCosts()
        {
            UpdateBaseBuildingCosts(active: true);
            ApplyHumanCosts();
        }

        private void UpdateBaseBuildingCosts(bool active)
        {
            // Lifecycle notifications use the publisher's thread. A later setting or mission
            // transition supersedes any queued work, including cleanup of an earlier mission.
            int update = Interlocked.Increment(ref baseCostUpdate);
            if (Thread.CurrentThread.ManagedThreadId == baseCostsUnityThread)
            {
                ApplyBaseBuildingCostUpdate(active, update);
                return;
            }
            UnityMainThreadDispatcher.EnqueueStatic(() => ApplyBaseBuildingCostUpdate(active, update));
        }

        private void ApplyBaseBuildingCostUpdate(bool active, int update)
        {
            if (update != Volatile.Read(ref baseCostUpdate))
                return;
            if (active && EffectsEnabled)
                TryRunFeature("base building costs", ApplyBaseBuildingCosts);
            else if (baseCosts != null)
                TryRunFeature("release base building costs", ReleaseBaseBuildingCosts);
        }

        private void ApplyBaseBuildingCosts()
        {
            if (baseCosts == null &&
                !ConstructionCostModifiers.TryRegister(BuildingCostsPlugin.PluginGuid, "BaseBuildCosts", out baseCosts, out string reason))
                throw new InvalidOperationException(reason);

            var costs = new Dictionary<ConstructionCostTarget, IReadOnlyDictionary<eGoods, int>>();
            foreach (var entry in settings.ParseBuildingCosts())
            {
                if (!BuildingCostDefinitions.TryGetValue(entry.Key, out BuildingCostDefinition definition))
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("BuildingCosts/BuildingCostsRuntime/ApplyBuildingCosts.cost-mapper-not-supported", "Building cost mapper is not supported:", entry.Key);
                    continue;
                }

                var target = ConstructionCostTarget.FromMapper(definition.Mapper);
                if (!ConstructionCosts.CanSetCurrent(target))
                {
                    Shared.DebugLogHelper.LogWarningLimited(log, "BuildingCosts/unsupported-base-cost",
                        "Skipping unsupported construction cost target:", definition.Mapper);
                    continue;
                }

                var amounts = new Dictionary<eGoods, int>();
                AddConfiguredCost(amounts, eGoods.STORED_WOOD_PLANKS, entry.Value.Wood);
                AddConfiguredCost(amounts, eGoods.STORED_STONE_BLOCKS, entry.Value.Stone);
                AddConfiguredCost(amounts, eGoods.STORED_IRON_INGOTS, entry.Value.Iron);
                AddConfiguredCost(amounts, eGoods.STORED_PITCH_RAW, entry.Value.Pitch);
                AddConfiguredCost(amounts, eGoods.STORED_GOLD, entry.Value.Gold);
                // Several settings names can name the same cost row. Preserve the existing last-entry precedence.
                if (amounts.Count == 0)
                    costs.Remove(target);
                else
                    costs[target] = amounts;
            }

            if (!baseCostsEnabled)
            {
                if (!baseCosts.TrySetEnabled(true, out string enableReason))
                    throw new InvalidOperationException(enableReason);
                baseCostsEnabled = true;
            }
            if (!baseCosts.TrySetCosts(costs, out string applyReason))
                throw new InvalidOperationException(applyReason);
        }

        private static void AddConfiguredCost(Dictionary<eGoods, int> costs, eGoods good, int value)
        {
            if (value >= 0)
                costs.Add(good, value);
        }

        private void OnSessionEnded()
        {
            try { UpdateBaseBuildingCosts(active: false); }
            finally { ResetTooltipCache(); }
        }

        private void ReleaseBaseBuildingCosts()
        {
            if (baseCosts != null && !baseCosts.TrySetCosts(null, out string reason))
                throw new InvalidOperationException(reason);
        }

        private void UpdateBuildingCostTooltip(TooltipContext context)
        {
            try
            {
                if (!Shared.GameplayFeatureModePolicy.IsAllowed(
                    BuildingCostsPlugin.PluginGuid,
                    Shared.GameplayFeatureId.BuildingCostTooltip,
                    Shared.GameplayModActivationGate.Snapshot))
                {
                    ClearBuildingCostTooltip();
                    return;
                }

                MainViewModel vanilla = MainViewModel.Instance;
                bool detailedTooltipVisible = vanilla.RolloverBuilding_TooltipVis;
                bool compactTooltipVisible = vanilla.RolloverBuilding_TooltipVisNot;
                int tooltipStruct = context.BuildingType;

                if (tooltipStruct <= 0 || (!detailedTooltipVisible && !compactTooltipVisible))
                {
                    lastTooltipStruct = tooltipStruct;
                    lastDetailedTooltipVisible = detailedTooltipVisible;
                    lastCompactTooltipVisible = compactTooltipVisible;
                    lastLocalPlayerId = int.MinValue;
                    lastResourceSignature = int.MinValue;
                    ClearBuildingCostTooltip();
                    return;
                }

                eStructs building = ResolveTooltipBuilding(tooltipStruct);
                if (building == eStructs.STRUCT_NULL)
                {
                    ClearBuildingCostTooltip();
                    return;
                }

                int localPlayerId = context.LocalPlayerId;
                if (localPlayerId <= 0) { ClearBuildingCostTooltip(); return; }
                int resourceSignature = GetTooltipResourceSignature(localPlayerId);
                var target = ConstructionCostTarget.FromStructure(building);
                if (APIShared.Costs.PurchaseCosts.IsFreeConstruction(localPlayerId, target))
                {
                    ClearBuildingCostTooltip();
                    ResetTooltipCache();
                    return;
                }
                HumanConstructionCosts.TryGetEffectiveCosts(target, localPlayerId, out var effectiveExtras);
                var price = APIShared.Costs.PurchaseCosts.Construction(localPlayerId, target);
                var custom = new List<string>();
                var extras = new Dictionary<eGoods,int>();
                foreach (var item in effectiveExtras) extras[item.Key] = item.Value;
                foreach (var item in price.Amounts)
                {
                    if (Enum.TryParse(item.Key, out eGoods good))
                    {
                        if (target.SupportsVanillaCosts && new ConstructionCostValues(1,1,1,1,1).GetAmount(good) != 0) continue;
                        extras.TryGetValue(good, out int prior);
                        extras[good] = checked(prior + item.Value);
                    }
                    else
                    {
                        var offered = APIShared.Costs.PurchaseCosts.Find(item.Key);
                        custom.Add($"   {item.Value} {offered?.DisplayName ?? item.Key} ({offered?.Available(localPlayerId) ?? 0})");
                    }
                    resourceSignature = unchecked(resourceSignature * 31 + item.Value);
                }
                // Eligibility can change after a free build without changing any resources or the
                // zero-valued base tooltip. Include the effective quote in the cached presentation.
                unchecked
                {
                    foreach (var good in BuildingCostsLobbyViewModel.HumanCostGoods)
                        resourceSignature = resourceSignature * 31 + (effectiveExtras.TryGetValue(good, out int amount) ? amount : 0);
                }
                string vanillaCostText = vanilla.RollOverText_AmountReq1 + vanilla.RollOverText_AmountGot1 +
                    vanilla.RollOverText_AmountReq2 + vanilla.RollOverText_AmountGot2;

                if (custom.Count == 0 && APIShared.Costs.PurchaseCosts.Goods.Count == 0 && tooltipStruct == lastTooltipStruct &&
                    detailedTooltipVisible == lastDetailedTooltipVisible &&
                    compactTooltipVisible == lastCompactTooltipVisible &&
                    localPlayerId == lastLocalPlayerId &&
                    resourceSignature == lastResourceSignature &&
                    vanilla.RollOverText == lastVanillaTooltipText &&
                    vanillaCostText == lastVanillaCostText)
                {
                    return;
                }

                lastTooltipStruct = tooltipStruct;
                lastDetailedTooltipVisible = detailedTooltipVisible;
                lastCompactTooltipVisible = compactTooltipVisible;
                lastLocalPlayerId = localPlayerId;
                lastResourceSignature = resourceSignature;
                lastVanillaTooltipText = vanilla.RollOverText;
                lastVanillaCostText = vanillaCostText;

                List<BuildingCostTooltipEntry> entries = CreateAdditionalTooltipEntries(building, localPlayerId, extras);
                if (entries.Count == 0 && custom.Count == 0) tooltipLines = Array.Empty<TooltipLine>();
                else
                {
                    var segments = new List<TooltipSegment>(entries.Count * 3);
                    foreach (var entry in entries)
                    {
                        segments.Add(new TooltipText(entry.AmountRequired));
                        segments.Add(new TooltipSymbol(entry.Image));
                        segments.Add(new TooltipText(entry.AmountAvailable));
                    }
                    foreach (string text in custom) segments.Add(new TooltipText(text));
                    tooltipLines = new[] { new TooltipLine(segments.ToArray()) };
                }
                tooltipIsClear = false;
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BuildingCosts/BuildingCostsRuntime/UpdateBuildingCostTooltip", "Error updating building cost tooltip:", ex);
                ClearBuildingCostTooltip();
                ResetTooltipCache();
            }
        }

        private void ClearBuildingCostTooltip()
        {
            if (tooltipIsClear)
                return;

            tooltipLines = Array.Empty<TooltipLine>();
            tooltipIsClear = true;
            ResetTooltipCache();
        }

        private void ResetTooltipCache()
        {
            lastTooltipStruct = int.MinValue;
            lastLocalPlayerId = int.MinValue;
            lastResourceSignature = int.MinValue;
            lastDetailedTooltipVisible = false;
            lastCompactTooltipVisible = false;
            lastVanillaTooltipText = null;
            lastVanillaCostText = null;
        }

        private static int GetTooltipResourceSignature(int playerId)
        {
            unchecked
            {
                int signature = 17;
                foreach (var good in BuildingCostsLobbyViewModel.HumanCostGoods)
                    signature = (signature * 31) + GetAvailableAmount(playerId, good);
                return signature;
            }
        }

        private static eStructs ResolveTooltipBuilding(int tooltipStruct)
        {
            if (IsWallTooltipStruct(tooltipStruct))
                return eStructs.STRUCT_NULL;

            // HUD_Main obtains this value from getStructEnum, which returns eStructs IDs.
            // Interpreting the same number as eMappers can select another building's costs.
            eStructs building = (eStructs)tooltipStruct;
            if (!Enum.IsDefined(typeof(eStructs), building) || !IsSupportedTooltipStructure(building))
                return eStructs.STRUCT_NULL;

            return ConstructionCostTarget.FromStructure(building).SupportsHumanExtraCosts ? building : eStructs.STRUCT_NULL;
        }

        private static bool IsWallTooltipStruct(int tooltipStruct)
        {
            eStructs structure = (eStructs)tooltipStruct;
            if (structure == eStructs.STRUCT_WOOD_WALL ||
                structure == eStructs.STRUCT_STONE_WALL ||
                structure == eStructs.STRUCT_CRENAL_WALL)
            {
                return true;
            }

            return false;
        }

        private static bool IsSupportedTooltipStructure(eStructs building)
        {
            var target = ConstructionCostTarget.FromStructure(building);
            if (!target.IsValid) return false;
            foreach (var definition in BuildingCostDefinitions.Values)
                if (target.Equals(ConstructionCostTarget.FromMapper(definition.Mapper))) return true;
            return false;
        }

        private List<BuildingCostTooltipEntry> CreateAdditionalTooltipEntries(eStructs building, int playerId, IReadOnlyDictionary<eGoods, int> extra)
        {
            List<BuildingCostTooltipEntry> entries = new List<BuildingCostTooltipEntry>(3);
            int vanillaSlotsUsed = 0;

            var target = ConstructionCostTarget.FromStructure(building);
            // Match Vanilla's effective cost sequence, including its free-building rules.
            ConstructionCostValues costs;
            if (ConstructionCosts.TryGetDisplayCosts(target, out costs, out _))
            {
                AddAdditionalTooltipEntry(entries, playerId, eGoods.STORED_WOOD_PLANKS, costs.Wood, ref vanillaSlotsUsed);
                AddAdditionalTooltipEntry(entries, playerId, eGoods.STORED_STONE_BLOCKS, costs.Stone, ref vanillaSlotsUsed);
                AddAdditionalTooltipEntry(entries, playerId, eGoods.STORED_IRON_INGOTS, costs.Iron, ref vanillaSlotsUsed);
                AddAdditionalTooltipEntry(entries, playerId, eGoods.STORED_PITCH_RAW, costs.Pitch, ref vanillaSlotsUsed);
                AddAdditionalTooltipEntry(entries, playerId, eGoods.STORED_GOLD, costs.Gold, ref vanillaSlotsUsed);
            }
            foreach (var good in BuildingCostsLobbyViewModel.HumanCostGoods)
                if (extra.TryGetValue(good, out int amount)) AddTooltipEntry(entries, playerId, good, amount);

            return entries;
        }

        private static void AddAdditionalTooltipEntry(List<BuildingCostTooltipEntry> entries, int playerId, eGoods good, int amount, ref int vanillaSlotsUsed)
        {
            if (amount == 0)
                return;

            if (vanillaSlotsUsed < 2)
            {
                vanillaSlotsUsed++;
                return;
            }

            AddTooltipEntry(entries, playerId, good, amount);
        }

        private static void AddTooltipEntry(List<BuildingCostTooltipEntry> entries, int playerId, eGoods good, int amount)
        {
            if (amount == 0)
                return;

            entries.Add(new BuildingCostTooltipEntry
            {
                AmountRequired = $"   {amount} ",
                AmountAvailable = $"({GetAvailableAmount(playerId, good)})",
                Image = GetGoodImage(good)
            });
        }

        private static int GetAvailableAmount(int playerId, eGoods good)
        {
            EngineInterface.PlayState state = GameData.Instance.lastGameState;
            switch (good)
            {
                case eGoods.STORED_WOOD_PLANKS:
                    return state.game_type == (int)Enums.eGameTypeModes.GAMETYPE_SIEGE_THAT_BUILDER
                        ? state.keep_storage[2]
                        : state.resources[2];
                case eGoods.STORED_STONE_BLOCKS:
                    return state.game_type == (int)Enums.eGameTypeModes.GAMETYPE_SIEGE_THAT_BUILDER
                        ? state.keep_storage[4]
                        : state.resources[4];
                case eGoods.STORED_IRON_INGOTS:
                    return state.resources[6];
                case eGoods.STORED_PITCH_RAW:
                    return state.resources[7];
                case eGoods.STORED_GOLD:
                    return state.game_type == (int)Enums.eGameTypeModes.GAMETYPE_SIEGE_THAT_BUILDER
                        ? state.keep_storage[15]
                        : state.resources[15];
                default:
                    int index = (int)good;
                    return state.resources != null && index >= 0 && index < state.resources.Length ? state.resources[index] : 0;
            }
        }

        private static ImageSource GetGoodImage(eGoods good)
        {
            return MainViewModel.Instance.getSmallGoodsIcon((int)good);
        }

        internal static string GetLocalizedBuildingName(BuildingCostDefinition definition)
        {
            string translationKey = GetBuildingNameTranslationKey(definition);
            if (TryGetLocalizedGameText(translationKey, out string localizedName))
                return localizedName;

            return definition.DisplayName;
        }

        private static bool TryGetBuildMenuTranslationKey(BuildingCostDefinition definition, out string translationKey)
        {
            foreach (eStructs structure in definition.Structures)
            {
                if (BuildMenuTranslationKeys.TryGetValue(structure, out translationKey))
                    return true;
            }

            translationKey = null;
            return false;
        }

        private static readonly Dictionary<eStructs, string> BuildMenuTranslationKeys = new Dictionary<eStructs, string>
        {
            { eStructs.STRUCT_WOODCUTTERS_HUT, "TEXT_BUBBLE_HELP_TEXT_043" },
            { eStructs.STRUCT_HUNTERS_HUT, "TEXT_BUBBLE_HELP_TEXT_063" },
            { eStructs.STRUCT_OXEN_BASE, "TEXT_BUBBLE_HELP_TEXT_051" },
            { eStructs.STRUCT_QUARRY, "TEXT_BUBBLE_HELP_TEXT_042" },
            { eStructs.STRUCT_IRON_MINE, "TEXT_BUBBLE_HELP_TEXT_044" },
            { eStructs.STRUCT_PITCH_DIGGER, "TEXT_BUBBLE_HELP_TEXT_045" },
            { eStructs.STRUCT_WHEATFARM, "TEXT_BUBBLE_HELP_TEXT_059" },
            { eStructs.STRUCT_HOPSFARM, "TEXT_BUBBLE_HELP_TEXT_061" },
            { eStructs.STRUCT_APPLEFARM, "TEXT_BUBBLE_HELP_TEXT_060" },
            { eStructs.STRUCT_CATTLEFARM, "TEXT_BUBBLE_HELP_TEXT_062" },
            { eStructs.STRUCT_MILL, "TEXT_BUBBLE_HELP_TEXT_049" },
            { eStructs.STRUCT_BAKERS_WORKSHOP, "TEXT_BUBBLE_HELP_TEXT_057" },
            { eStructs.STRUCT_BREWERS_WORKSHOP, "TEXT_BUBBLE_HELP_TEXT_058" },
            { eStructs.STRUCT_HOVEL, "TEXT_BUBBLE_HELP_TEXT_040" },
            { eStructs.STRUCT_GRANARY, "TEXT_BUBBLE_HELP_TEXT_047" },
            { eStructs.STRUCT_GOODS_YARD, "TEXT_BUBBLE_HELP_TEXT_046" },
            { eStructs.STRUCT_ARMOURY, "TEXT_BUBBLE_HELP_TEXT_009" },
            { eStructs.STRUCT_TRADEPOST, "TEXT_BUBBLE_HELP_TEXT_050" },
            { eStructs.STRUCT_INN, "TEXT_BUBBLE_HELP_TEXT_065" },
            { eStructs.STRUCT_HEALER, "TEXT_BUBBLE_HELP_TEXT_066" },
            { eStructs.STRUCT_FLETCHERS_WORKSHOP, "TEXT_BUBBLE_HELP_TEXT_055" },
            { eStructs.STRUCT_POLETURNERS_WORKSHOP, "TEXT_BUBBLE_HELP_TEXT_056" },
            { eStructs.STRUCT_BLACKSMITHS_WORKSHOP, "TEXT_BUBBLE_HELP_TEXT_052" },
            { eStructs.STRUCT_ARMOURERS_WORKSHOP, "TEXT_BUBBLE_HELP_TEXT_053" },
            { eStructs.STRUCT_TANNERS_WORKSHOP, "TEXT_BUBBLE_HELP_TEXT_054" },
            { eStructs.STRUCT_STABLES, "TEXT_BUBBLE_HELP_TEXT_012" },
            { eStructs.STRUCT_BARRACKS_WOOD, "TEXT_BUBBLE_HELP_TEXT_011" },
            { eStructs.STRUCT_BARRACKS_STONE, "TEXT_BUBBLE_HELP_TEXT_010" },
            { eStructs.STRUCT_ENGINEERS_GUILD, "TEXT_BUBBLE_HELP_TEXT_067" },
            { eStructs.STRUCT_TUNNELLERS_GUILD, "TEXT_BUBBLE_HELP_TEXT_068" },
            { eStructs.STRUCT_OIL_SMELTER, "TEXT_BUBBLE_HELP_TEXT_140" },
            { eStructs.STRUCT_WELL, "TEXT_BUBBLE_HELP_TEXT_048" },
            { eStructs.STRUCT_WATERPOT, "TEXT_IN_WATERPOT_001" },
            { eStructs.STRUCT_CHURCH1, "TEXT_BUBBLE_HELP_TEXT_102" },
            { eStructs.STRUCT_CHURCH2, "TEXT_BUBBLE_HELP_TEXT_103" },
            { eStructs.STRUCT_CHURCH3, "TEXT_BUBBLE_HELP_TEXT_104" },
            { eStructs.STRUCT_TOWER1, "TEXT_BUBBLE_HELP_TEXT_022" },
            { eStructs.STRUCT_TOWER2, "TEXT_BUBBLE_HELP_TEXT_023" },
            { eStructs.STRUCT_TOWER3, "TEXT_BUBBLE_HELP_TEXT_024" },
            { eStructs.STRUCT_TOWER4, "TEXT_BUBBLE_HELP_TEXT_025" },
            { eStructs.STRUCT_TOWER5, "TEXT_BUBBLE_HELP_TEXT_026" },
            { eStructs.STRUCT_GATE_STONE2A, "TEXT_BUBBLE_HELP_TEXT_092" },
            { eStructs.STRUCT_GATE_STONE2B, "TEXT_BUBBLE_HELP_TEXT_092" },
            { eStructs.STRUCT_GATE_STONE1A, "TEXT_BUBBLE_HELP_TEXT_030" },
            { eStructs.STRUCT_GATE_STONE1B, "TEXT_BUBBLE_HELP_TEXT_030" },
            { eStructs.STRUCT_GATE_WOOD1A, "TEXT_BUBBLE_HELP_TEXT_029" },
            { eStructs.STRUCT_GATE_WOOD1B, "TEXT_BUBBLE_HELP_TEXT_029" },
            { eStructs.STRUCT_GATE_WOOD1C, "TEXT_BUBBLE_HELP_TEXT_029" },
            { eStructs.STRUCT_GATE_WOOD1D, "TEXT_BUBBLE_HELP_TEXT_029" },
            { eStructs.STRUCT_DRAWBRIDGE, "TEXT_BUBBLE_HELP_TEXT_031" },
            { eStructs.STRUCT_KILLING_PIT, "TEXT_BUBBLE_HELP_TEXT_018" },
            { eStructs.STRUCT_BRAZIER, "TEXT_BUBBLE_HELP_TEXT_017" },
            { eStructs.STRUCT_MANGONEL, "TEXT_BUBBLE_HELP_TEXT_134" },
            { eStructs.STRUCT_BALLISTA, "TEXT_BUBBLE_HELP_TEXT_198" },
            { eStructs.STRUCT_MAYPOLE, "TEXT_BUBBLE_HELP_TEXT_073" },
            { eStructs.STRUCT_GALLOWS, "TEXT_BUBBLE_HELP_TEXT_072" },
            { eStructs.STRUCT_STOCKS, "TEXT_BUBBLE_HELP_TEXT_076" },
            { eStructs.STRUCT_GARDEN, "TEXT_BUBBLE_HELP_TEXT_105" },
            { eStructs.STRUCT_CESS_PIT, "TEXT_BUBBLE_HELP_TEXT_272" },
            { eStructs.STRUCT_BURNING_STAKE, "TEXT_BUBBLE_HELP_TEXT_273" },
            { eStructs.STRUCT_GIBBET, "TEXT_BUBBLE_HELP_TEXT_274" },
            { eStructs.STRUCT_DUNGEON, "TEXT_BUBBLE_HELP_TEXT_275" },
            { eStructs.STRUCT_RACK_STRETCHING, "TEXT_BUBBLE_HELP_TEXT_276" },
            { eStructs.STRUCT_CHOPPING_BLOCK, "TEXT_BUBBLE_HELP_TEXT_278" },
            { eStructs.STRUCT_DUNKING_STOOL, "TEXT_BUBBLE_HELP_TEXT_279" },
            { eStructs.STRUCT_DOG_CAGE, "TEXT_BUBBLE_HELP_TEXT_280" },
            { eStructs.STRUCT_STATUE, "TEXT_BUBBLE_HELP_TEXT_281" },
            { eStructs.STRUCT_SHRINE, "TEXT_BUBBLE_HELP_TEXT_282" },
            { eStructs.STRUCT_DANCING_BEAR, "TEXT_BUBBLE_HELP_TEXT_284" },
            { eStructs.STRUCT_POND, "TEXT_BUBBLE_HELP_TEXT_285" },
            { eStructs.STRUCT_OUTPOST_BEDOUIN, "TEXT_BUBBLE_HELP_TEXT_041" },
            { eStructs.STRUCT_BEDOUIN_STOCKADE, "TEXT_BUBBLE_HELP_TEXT_349" },
        };

        private static bool TryGetLocalizedGameText(string translationKey, out string localizedName)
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
            catch (Exception ex)
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled) System.Diagnostics.Debug.WriteLine("GameTranslateAPI lookup failed: " + translationKey + " " + ex.Message);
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

        private static string GetBuildingNameTranslationKey(BuildingCostDefinition definition)
        {
            if (TryGetBuildMenuTranslationKey(definition, out string translationKey))
                return translationKey;

            switch (definition.Mapper)
            {
                case eMappers.MAPPER_HOVEL:
                    return "TEXT_IN_HOUSE_001";
                case eMappers.MAPPER_HEALER:
                    return "TEXT_IN_HEALERS_001";
                case eMappers.MAPPER_BARRACKS_WOOD:
                case eMappers.MAPPER_BARRACKS_STONE:
                    return "TEXT_IN_BARRACKS_001";
                case eMappers.MAPPER_CHURCH1:
                    return "TEXT_IN_CHURCH_001";
                case eMappers.MAPPER_CHURCH2:
                    return "TEXT_IN_CHURCH_004";
                case eMappers.MAPPER_CHURCH3:
                    return "TEXT_IN_CHURCH_005";
                case eMappers.MAPPER_TOWER1:
                case eMappers.MAPPER_TOWER2:
                case eMappers.MAPPER_TOWER3:
                case eMappers.MAPPER_TOWER4:
                case eMappers.MAPPER_TOWER5:
                    return "TEXT_IN_TOWER_001";
                case eMappers.MAPPER_MANGONEL:
                    return "TEXT_BUBBLE_HELP_TEXT_134";
                case eMappers.MAPPER_BALLISTA:
                    return "TEXT_BUBBLE_HELP_TEXT_198";
                case eMappers.MAPPER_GATE_MAIN:
                case eMappers.MAPPER_GATE_INNER:
                case eMappers.MAPPER_GATE_WOOD:
                    return "TEXT_IN_GATEHOUSE_001";
                case eMappers.MAPPER_GATE_POSTERN:
                    return "TEXT_IN_POSTERN_GATE_001";
                case eMappers.MAPPER_RACK_STRETCHING:
                    return "TEXT_IN_STRETCHING_RACK_001";
                case eMappers.MAPPER_RACK_FLOGGING:
                    return "TEXT_IN_FLOGGING_RACK_001";
                case eMappers.MAPPER_BEE_HIVE:
                    return "TEXT_IN_BEEHIVE_001";
                case eMappers.MAPPER_BRAZIER:
                    return "TEXT_BUBBLE_HELP_TEXT_017";
                case eMappers.MAPPER_OUTPOST_BEDOUIN:
                    return "TEXT_IN_OUTPOST_001";
                case eMappers.MAPPER_BEDOUIN_STOCKADE:
                    return "TEXT_IN_OUTPOST_010";
            }

            string structureName = definition.Structures[0].ToString();
            const string structurePrefix = "STRUCT_";
            if (structureName.StartsWith(structurePrefix, StringComparison.Ordinal))
                structureName = structureName.Substring(structurePrefix.Length);

            return "TEXT_IN_" + structureName + "_001";
        }

        internal static Dictionary<eMappers, BuildingCostDefinition> CreateBuildingCostDefinitions()
        {
            Dictionary<eMappers, BuildingCostDefinition> definitions = new Dictionary<eMappers, BuildingCostDefinition>();

            AddBuildingDefinition(definitions, "MAPPER_WOODSMAN", "woodcutters", new[] { "STRUCT_WOODCUTTERS_HUT" });
            AddBuildingDefinition(definitions, "MAPPER_HUNTER", "hunters", new[] { "STRUCT_HUNTERS_HUT" });
            AddBuildingDefinition(definitions, "MAPPER_OXENBASE", "ox tethers", new[] { "STRUCT_OXEN_BASE" });
            AddBuildingDefinition(definitions, "MAPPER_QUARRY", "quarries", new[] { "STRUCT_QUARRY" });
            AddBuildingDefinition(definitions, "MAPPER_IRON_MINE", "iron mines", new[] { "STRUCT_IRON_MINE" });
            AddBuildingDefinition(definitions, "MAPPER_PITCH_WORKINGS", "pitch rigs", new[] { "STRUCT_PITCH_DIGGER" });
            AddBuildingDefinition(definitions, "MAPPER_WHEATFARM", "wheat farms", new[] { "STRUCT_WHEATFARM" });
            AddBuildingDefinition(definitions, "MAPPER_HOPSFARM", "hop farms", new[] { "STRUCT_HOPSFARM" });
            AddBuildingDefinition(definitions, "MAPPER_APPLEFARM", "apple orchards", new[] { "STRUCT_APPLEFARM" });
            AddBuildingDefinition(definitions, "MAPPER_CATTLEFARM", "dairy farms", new[] { "STRUCT_CATTLEFARM" });
            AddBuildingDefinition(definitions, "MAPPER_MILL", "mills", new[] { "STRUCT_MILL" });
            AddBuildingDefinition(definitions, "MAPPER_BAKER", "bakeries", new[] { "STRUCT_BAKERS_WORKSHOP" });
            AddBuildingDefinition(definitions, "MAPPER_BREWER", "breweries", new[] { "STRUCT_BREWERS_WORKSHOP" });
            AddBuildingDefinition(definitions, "MAPPER_HOVEL", "hovels", new[] { "STRUCT_HOVEL" });
            AddBuildingDefinition(definitions, "MAPPER_GRANARY", "granaries", new[] { "STRUCT_GRANARY" });
            AddBuildingDefinition(definitions, "MAPPER_STORES", "stockpiles", new[] { "STRUCT_GOODS_YARD" });
            AddBuildingDefinition(definitions, "MAPPER_ARMOURY", "armouries", new[] { "STRUCT_ARMOURY" });
            AddBuildingDefinition(definitions, "MAPPER_TRADEPOST", "marketplaces", new[] { "STRUCT_TRADEPOST" });
            AddBuildingDefinition(definitions, "MAPPER_INN", "inns", new[] { "STRUCT_INN" });
            AddBuildingDefinition(definitions, "MAPPER_HEALER", "apothecaries", new[] { "STRUCT_HEALER" });
            AddBuildingDefinition(definitions, "MAPPER_FLETCHER", "fletchers", new[] { "STRUCT_FLETCHERS_WORKSHOP" });
            AddBuildingDefinition(definitions, "MAPPER_POLETURNER", "poleturners", new[] { "STRUCT_POLETURNERS_WORKSHOP" });
            AddBuildingDefinition(definitions, "MAPPER_BLACKSMITH", "blacksmiths", new[] { "STRUCT_BLACKSMITHS_WORKSHOP" });
            AddBuildingDefinition(definitions, "MAPPER_ARMOURER", "armourers", new[] { "STRUCT_ARMOURERS_WORKSHOP" });
            AddBuildingDefinition(definitions, "MAPPER_TANNER", "tanners", new[] { "STRUCT_TANNERS_WORKSHOP" });
            AddBuildingDefinition(definitions, "MAPPER_STABLES", "stables", new[] { "STRUCT_STABLES" });
            AddBuildingDefinition(definitions, "MAPPER_BARRACKS_WOOD", "wooden barracks", new[] { "STRUCT_BARRACKS_WOOD" });
            AddBuildingDefinition(definitions, "MAPPER_BARRACKS_STONE", "stone barracks", new[] { "STRUCT_BARRACKS_STONE" });
            AddBuildingDefinition(definitions, "MAPPER_ENGINEERS_GUILD", "engineers guilds", new[] { "STRUCT_ENGINEERS_GUILD" });
            AddBuildingDefinition(definitions, "MAPPER_TUNNELERS_GUILD", "tunnelers guilds", new[] { "STRUCT_TUNNELLERS_GUILD" });
            AddBuildingDefinition(definitions, "MAPPER_OIL_SMELTER", "oil smelters", new[] { "STRUCT_OIL_SMELTER" });
            AddBuildingDefinition(definitions, "MAPPER_WELL", "wells", new[] { "STRUCT_WELL" });
            AddBuildingDefinition(definitions, "MAPPER_WATERPOT", "water pots", new[] { "STRUCT_WATERPOT" });
            AddBuildingDefinition(definitions, "MAPPER_CHURCH1", "chapels", new[] { "STRUCT_CHURCH1" });
            AddBuildingDefinition(definitions, "MAPPER_CHURCH2", "churches", new[] { "STRUCT_CHURCH2" });
            AddBuildingDefinition(definitions, "MAPPER_CHURCH3", "cathedrals", new[] { "STRUCT_CHURCH3" });
            AddBuildingDefinition(definitions, "MAPPER_TOWER1", "lookout towers", new[] { "STRUCT_TOWER1" });
            AddBuildingDefinition(definitions, "MAPPER_TOWER2", "perimeter turrets", new[] { "STRUCT_TOWER2" });
            AddBuildingDefinition(definitions, "MAPPER_TOWER3", "defence turrets", new[] { "STRUCT_TOWER3" });
            AddBuildingDefinition(definitions, "MAPPER_TOWER4", "square towers", new[] { "STRUCT_TOWER4" });
            AddBuildingDefinition(definitions, "MAPPER_TOWER5", "round towers", new[] { "STRUCT_TOWER5" });
            AddBuildingDefinition(definitions, "MAPPER_GATE_MAIN", "large stone gatehouses",
                new[] { "STRUCT_GATE_MAIN", "STRUCT_GATE_STONE2A", "STRUCT_GATE_STONE2B" },
                new[] { "MAPPER_GATE_STONE2A", "MAPPER_GATE_STONE2B" });
            AddBuildingDefinition(definitions, "MAPPER_GATE_INNER", "small stone gatehouses",
                new[] { "STRUCT_GATE_INNER", "STRUCT_GATE_STONE1A", "STRUCT_GATE_STONE1B" },
                new[] { "MAPPER_GATE_STONE1A", "MAPPER_GATE_STONE1B" });
            AddBuildingDefinition(definitions, "MAPPER_GATE_WOOD", "wooden gatehouses",
                new[] { "STRUCT_GATE_WOOD", "STRUCT_GATE_WOOD1A", "STRUCT_GATE_WOOD1B", "STRUCT_GATE_WOOD1C", "STRUCT_GATE_WOOD1D" },
                new[] { "MAPPER_GATE_WOOD1A", "MAPPER_GATE_WOOD1B", "MAPPER_GATE_WOOD1C", "MAPPER_GATE_WOOD1D" });
            AddBuildingDefinition(definitions, "MAPPER_GATEHOUSE", "gatehouses", new[] { "STRUCT_GATEHOUSE" });
            AddBuildingDefinition(definitions, "MAPPER_GATE_POSTERN", "postern gates", new[] { "STRUCT_GATE_POSTERN" });
            AddBuildingDefinition(definitions, "MAPPER_DRAWBRIDGE", "drawbridges", new[] { "STRUCT_DRAWBRIDGE" });
            AddBuildingDefinition(definitions, "MAPPER_KILLING_PIT", "killing pits", new[] { "STRUCT_KILLING_PIT" });
            AddBuildingDefinition(definitions, "MAPPER_BRAZIER", "braziers", new[] { "STRUCT_BRAZIER" });
            AddBuildingDefinition(definitions, "MAPPER_MANGONEL", "tower mangonels", new[] { "STRUCT_MANGONEL" });
            AddBuildingDefinition(definitions, "MAPPER_BALLISTA", "tower ballistae", new[] { "STRUCT_BALLISTA" });
            AddBuildingDefinition(definitions, "MAPPER_MAYPOLE", "maypoles", new[] { "STRUCT_MAYPOLE" });
            AddBuildingDefinition(definitions, "MAPPER_GALLOWS", "gallows", new[] { "STRUCT_GALLOWS" });
            AddBuildingDefinition(definitions, "MAPPER_STOCKS", "stocks", new[] { "STRUCT_STOCKS" });
            AddBuildingDefinition(definitions, "MAPPER_GARDEN1", "gardens", new[] { "STRUCT_GARDEN" }, CreateNumberedNames("MAPPER_GARDEN", 2, 12));
            AddBuildingDefinition(definitions, "MAPPER_CESS_PIT1", "cesspits", new[] { "STRUCT_CESS_PIT" }, CreateNumberedNames("MAPPER_CESS_PIT", 2, 4));
            AddBuildingDefinition(definitions, "MAPPER_BURNING_STAKE", "burning stakes", new[] { "STRUCT_BURNING_STAKE" });
            AddBuildingDefinition(definitions, "MAPPER_GIBBET", "gibbets", new[] { "STRUCT_GIBBET" });
            AddBuildingDefinition(definitions, "MAPPER_DUNGEON", "dungeons", new[] { "STRUCT_DUNGEON" });
            AddBuildingDefinition(definitions, "MAPPER_RACK_STRETCHING", "stretching racks", new[] { "STRUCT_RACK_STRETCHING" });
            AddBuildingDefinition(definitions, "MAPPER_RACK_FLOGGING", "flogging racks", new[] { "STRUCT_RACK_FLOGGING" });
            AddBuildingDefinition(definitions, "MAPPER_CHOPPING_BLOCK", "chopping blocks", new[] { "STRUCT_CHOPPING_BLOCK" });
            AddBuildingDefinition(definitions, "MAPPER_DUNKING_STOOL", "dunking stools", new[] { "STRUCT_DUNKING_STOOL" });
            AddBuildingDefinition(definitions, "MAPPER_DOG_CAGE", "dog cages", new[] { "STRUCT_DOG_CAGE" });
            AddBuildingDefinition(definitions, "MAPPER_STATUE1", "statues", new[] { "STRUCT_STATUE" }, CreateNumberedNames("MAPPER_STATUE", 2, 5));
            AddBuildingDefinition(definitions, "MAPPER_SHRINE1", "shrines", new[] { "STRUCT_SHRINE" }, CreateNumberedNames("MAPPER_SHRINE", 2, 5));
            AddBuildingDefinition(definitions, "MAPPER_BEE_HIVE", "bee hives", new[] { "STRUCT_BEE_HIVE" });
            AddBuildingDefinition(definitions, "MAPPER_DANCING_BEAR", "dancing bears", new[] { "STRUCT_DANCING_BEAR" });
            AddBuildingDefinition(definitions, "MAPPER_POND1", "ponds", new[] { "STRUCT_POND" }, CreateNumberedNames("MAPPER_POND", 2, 4));
            AddBuildingDefinition(definitions, "MAPPER_BEAR_CAVE", "bear caves", new[] { "STRUCT_BEAR_CAVE" });
            AddBuildingDefinition(definitions, "MAPPER_OUTPOST_BEDOUIN", "Bedouin outposts", new[] { "STRUCT_OUTPOST_BEDOUIN" });
            AddBuildingDefinition(definitions, "MAPPER_BEDOUIN_STOCKADE", "Bedouin stockades", new[] { "STRUCT_BEDOUIN_STOCKADE" });

            return definitions;
        }

        private static void AddBuildingDefinition(
            Dictionary<eMappers, BuildingCostDefinition> definitions,
            string mapperName,
            string displayName,
            string[] structureNames,
            string[] aliasNames = null)
        {
            if (!Enum.TryParse(mapperName, out eMappers mapper))
                throw new InvalidOperationException("Unknown building cost mapper: " + mapperName);

            HashSet<eStructs> structures = new HashSet<eStructs>();
            foreach (string structureName in structureNames)
            {
                if (!Enum.TryParse(structureName, out eStructs structure))
                    throw new InvalidOperationException("Unknown building cost structure: " + structureName + " for " + mapperName);

                structures.Add(structure);
            }

            eStructs[] structureArray = new eStructs[structures.Count];
            structures.CopyTo(structureArray);
            BuildingCostDefinition definition = new BuildingCostDefinition(mapper, displayName, structureArray);
            definitions[mapper] = definition;
            if (aliasNames == null)
                return;

            foreach (string aliasName in aliasNames)
            {
                if (!Enum.TryParse(aliasName, out eMappers alias))
                    throw new InvalidOperationException("Unknown building cost mapper alias: " + aliasName + " for " + mapperName);

                definitions[alias] = definition;
            }
        }

        private static string[] CreateNumberedNames(string prefix, int first, int last)
        {
            string[] names = new string[last - first + 1];
            for (int number = first; number <= last; number++)
                names[number - first] = prefix + number;
            return names;
        }

        private static ConstructionCostValues ReadDefault(ConstructionCostTarget target)
        {
            if (!ConstructionCosts.TryGetDefault(target, out var costs, out string reason))
                throw new InvalidOperationException(reason);
            return costs;
        }

        private void EnsureHumanRegistration()
        {
            if (humanCosts == null && !HumanConstructionCosts.TryRegister(BuildingCostsPlugin.PluginGuid,
                "HumanBuildCosts", "human-construction-payments", out humanCosts, out string reason))
                throw new InvalidOperationException(reason);
        }

        private void ApplyHumanCosts()
        {
            EnsureHumanRegistration();
            humanCosts.OriginalsOnly = true;
            humanCosts.ClearCosts();
            variantCosts = BuildingCostsLobbyViewModel.ParseHumanCosts(settings.HumanExtraBuildingCosts);
            // Only historical success payouts are separate from the purchase. All
            // positive charges and normal discounts already belong to the quote.
            foreach (string key in settings.Adjustments.HumanTargets)
                if (Enum.TryParse(key, out eMappers mapper) &&
                    int.TryParse(settings.Adjustments.Read(key, false, Shared.CostProfiles.Credit), out int credit) && credit > 0)
                    humanCosts.SetCosts(ConstructionCostTarget.FromMapper(mapper),
                        new Dictionary<eGoods, int> { [eGoods.STORED_GOLD] = -credit });
            humanCosts.SetActive(EffectsEnabled);
            ResetTooltipCache();
        }

        private void LogDebug(string site, params object[] parts)
        {
            Shared.DebugLogHelper.LogDebugLimited(log, site, parts);
        }

        private void TryRunFeature(string featureName, Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BuildingCosts/BuildingCostsRuntime/TryRunFeature", "Building costs feature failed; independent features continue:", featureName, ex);
            }
        }
    }
}
