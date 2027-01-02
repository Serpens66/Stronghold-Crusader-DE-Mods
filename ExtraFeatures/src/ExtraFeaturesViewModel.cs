using APIShared.ModSettings;
// Feature: Lobby settings model for all Extra Features options.
using APIShared;
using BepInEx.Logging;
using CrusaderDE;
using Noesis;
using SHCDESE.API;
using SHCDESE.API.Components.Network;
using SHCDESE.Interop;
using SHCDESE.NoesisUtil;
using SHCDESE.ViewModels;
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace ExtraFeatures
{
    public sealed partial class ExtraFeaturesViewModel : APIShared.ModSettings.PresetLobbyModSettingsViewModel
    {
        public event Action<string> SettingChanged;

        public ModSettingsPresentation SettingsPresentation { get; }
        public string SoldierBehaviorTitleText => SerpLocalization.Get("ExtraFeatures.SettingsLayout.SoldierBehavior");
        public string KnightTransformationTitleText => SerpLocalization.Get("ExtraFeatures.SettingsLayout.KnightTransformation");
        public string GateControlTitleText => SerpLocalization.Get("ExtraFeatures.SettingsLayout.GateControl");
        public string GateReopenDelayTitleText => SerpLocalization.Get("ExtraFeatures.SettingsLayout.ReopenDelay");
        public string GateClosingDistanceTitleText => SerpLocalization.Get("ExtraFeatures.SettingsLayout.ClosingDistance");
        public string SingleplayerText => SerpLocalization.Get("ExtraFeatures.SettingsLayout.Singleplayer");
        public string MultiplayerText => SerpLocalization.Get("ExtraFeatures.SettingsLayout.Multiplayer");
        private string settingsSearchLanguage;
        private string settingsSearchGoodsTitles;

        private void OnSettingsPresentationPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(CanEditHostSettings))
            {
                NormalizeOwnedKillReward();
                OnPropertyChanged(nameof(CanConfigurePeriodicGold));
                OnPropertyChanged(nameof(CanConfigureTreeRespawn));
                OnPropertyChanged(nameof(CanConfigureMatureTreeHarvest));
                OnPropertyChanged(nameof(CanConfigureFixedProductionBonus));
                OnPropertyChanged(nameof(CanConfigureProductionGoods));
                OnPropertyChanged(nameof(CanConfigureKillReward));
                OnPropertyChanged(nameof(CanConfigureEnemyProximity));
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
            settingsSearchLanguage = GameAssetManagerAPI.Instance.CurrentLanguage;
            settingsSearchGoodsTitles = GetSettingsSearchGoodsTitles();
            RefreshSettingsPresentation();
        }

        private string GetSettingsSearchGoodsTitles() => string.Join("\u001f",
            MarketGoodPriceItems.Select(item => item.BuySearchTitle));

        // Called by the existing settings-hub UI event, after goods names/icons are refreshed.
        // Catalog item metadata is a snapshot; replace it when language or resolved names change.
        internal void RefreshSettingsSearchSource(ManualLogSource log)
        {
            if (!ModSettingsSearchCatalog.IsRegistered(this)) return;
            string language = GameAssetManagerAPI.Instance.CurrentLanguage;
            if (string.Equals(settingsSearchLanguage, language, StringComparison.Ordinal) &&
                string.Equals(settingsSearchGoodsTitles, GetSettingsSearchGoodsTitles(), StringComparison.Ordinal)) return;
            if (GameAssetManagerAPI.Instance.GetModifiedFilePath("ScriptExtenderUI/ExtraFeaturesSettings.xaml", out string path))
                ModSettingsSearchCatalog.RegisterSource(this, path, Shared.DebugLogHelper.ForExternalCode(log),
                    ExtraFeaturesPlugin.PluginName, System_ApplyModSettingsSearchTarget);
        }

        private void RefreshSettingsPresentation()
        {
            ModSettingsSearchCatalog.TryGetEntries(this, out var entries);
            SettingsPresentation.RefreshSearch(System_ModSettingsSearchText, System_ModSettingsSearchIncludeToolTips,
                System_ModSettingsSearchExactKey, entries, System_ModSettingsSearchStateFilter, this);
        }

        private bool enableMod = true;
        private int woodRefundPercent = -1;
        private int stoneRefundPercent = -1;
        private int ironRefundPercent = -1;
        private int pitchRefundPercent = -1;
        private int goldRefundPercent = -1;
        private double multiplyGoodsGainAI = 1.0;
        private double multiplyGoodsGainHuman = 1.0;
        private double multiplyGoodsGainInMoneyAI;
        private double multiplyGoodsGainInMoneyHuman;
        private double marketBuyPriceMultiplier = 1.0;
        private double marketSellPriceMultiplier = 1.0;
        private bool marketPricesAlsoForAI;
        private double[] marketGoodBuyPriceMultipliers = MarketGoodPriceDefinition.CreateDefaultMultipliers();
        private double[] marketGoodSellPriceMultipliers = MarketGoodPriceDefinition.CreateDefaultMultipliers();
        private bool plagueDamageWalls = true;
        private bool plagueDamageGates = true;
        private bool plagueDamageTowers = true;
        private bool plagueDamageKeeps = false;
        private double plagueDurationMultiplier = 4.0;
        private int apothecaryPlagueSearchDistance = 50;
        private int campfirePeasantsLimit = -1;
        private int keepBuildRange = -1;
        private int vanillaPeaceTimeMinutes;
        private int humanLordHealthPercent = HealthMultiplierPolicy.DefaultPercent;
        private int aiLordHealthPercent = HealthMultiplierPolicy.DefaultPercent;
        private int humanSoldierHealthPercent = HealthMultiplierPolicy.DefaultPercent;
        private int aiSoldierHealthPercent = HealthMultiplierPolicy.DefaultPercent;
        private int humanCivilianHealthPercent = HealthMultiplierPolicy.DefaultPercent;
        private int aiCivilianHealthPercent = HealthMultiplierPolicy.DefaultPercent;
        private int humanBuildingHealthPercent = HealthMultiplierPolicy.DefaultPercent;
        private int aiBuildingHealthPercent = HealthMultiplierPolicy.DefaultPercent;
        private bool keepStorageContent = true;
        private bool enableMonksAlwaysRun;
        private bool enableFearFactorNeutralization;
        private bool allowElevatedMoatAI = true;
        private bool allowElevatedMoatHuman;
        private bool synchronizeElevatedMoatsInMultiplayer = true;
        private bool healCivilianTargets;
        private bool healSiegeTargets;
        private bool enableKnightDismount = true;
        private bool instantHorse;
        private int knightTransformationGoldCost;
        private int knightTransformationDelaySeconds = 10;
        private bool enableExtraChurchPriests = true;
        private bool enableBuildingRepair = true;
        private bool enableAiCivilRepair = false;
        private double humanGateReopenDelaySeconds = GatehouseTimingValues.VanillaHumanDelaySeconds;
        private double aiGateReopenDelaySeconds = GatehouseTimingValues.VanillaAiDelaySeconds;
        private double humanGateClosingDistanceTiles = GatehouseTimingValues.VanillaHumanDistanceTiles;
        private double aiGateClosingDistanceTiles = GatehouseTimingValues.VanillaAiDistanceTiles;
        private int humanEnemyProximitySingleplayer = EnemyProximityPolicy.VanillaMode;
        private int humanEnemyProximityMultiplayer = EnemyProximityPolicy.VanillaMode;
        private int aiEnemyProximitySingleplayer = EnemyProximityPolicy.VanillaMode;
        private int aiEnemyProximityMultiplayer = EnemyProximityPolicy.VanillaMode;
        private int aiTowerGateRebuildDelaySeconds = 60;
        private bool marketGoodPriceVisualsResolved;
        private string marketGoodPriceVisualsLanguage;
        private ImageSource buildingRepairIcon;

        protected override string ResolveSettingsUiText(string key, string fallback) =>
            SerpLocalization.Get(key);

        public ExtraFeaturesViewModel(bool legacySomeSettingsLoaded)
        {
            SettingsPresentation = new ModSettingsPresentation();
            InitializePopularitySettings();
            ((System.ComponentModel.INotifyPropertyChanged)this).PropertyChanged += OnSettingsPresentationPropertyChanged;
            ModSettingsSearchCatalog.SourceChanged += OnSettingsSearchSourceChanged;
            LegacyModWarningVisibility = legacySomeSettingsLoaded ? Visibility.Visible : Visibility.Collapsed;
            ResetToDefaultCommand = new RelayCommand(ResetToDefault);
        }

        public RelayCommand ResetToDefaultCommand { get; }
        public ObservableCollection<MarketGoodPriceItemViewModel> MarketGoodPriceItems { get; } =
            new ObservableCollection<MarketGoodPriceItemViewModel>();
        public Visibility LegacyModWarningVisibility { get; }
        public string LegacyModWarningText => SerpLocalization.Get(SerpLocalization.LegacySomeSettingsWarning);
        public string EnableModText => SerpLocalization.Get(SerpLocalization.EnableMod);
        public string ResetToDefaultText => SerpLocalization.Get(SerpLocalization.ResetToDefault);
        public ImageSource WoodRefundIcon => GetGoodIconImage(eGoods.STORED_WOOD_PLANKS);
        public ImageSource StoneRefundIcon => GetGoodIconImage(eGoods.STORED_STONE_BLOCKS);
        public ImageSource IronRefundIcon => GetGoodIconImage(eGoods.STORED_IRON_INGOTS);
        public ImageSource PitchRefundIcon => GetGoodIconImage(eGoods.STORED_PITCH_RAW);
        public ImageSource GoldRefundIcon => GetGoodIconImage(eGoods.STORED_GOLD);
        public ImageSource KeepStorageFruitIcon => GetGoodIconImage(eGoods.STORED_FOOD_FRUIT);
        public ImageSource KeepStorageWoodIcon => GetGoodIconImage(eGoods.STORED_WOOD_PLANKS);
        public ImageSource KeepStorageBowsIcon => GetGoodIconImage(eGoods.STORED_BOWS);
        public ImageSource BuildingRepairIcon => buildingRepairIcon;
        public string EnableFearFactorNeutralizationText => SerpLocalization.Get(SerpLocalization.EnableFearFactorNeutralization);
        public string EnableFearFactorNeutralizationHelpText => SerpLocalization.Get(SerpLocalization.EnableFearFactorNeutralizationHelp);
        public string AllowElevatedMoatText => SerpLocalization.Get("SomeSettings.AllowElevatedMoat");
        public string AllowElevatedMoatHelpText => SerpLocalization.Get("SomeSettings.AllowElevatedMoatHelp");
        public string SynchronizeElevatedMoatsInMultiplayerText =>
            SerpLocalization.Get("ExtraFeatures.SynchronizeElevatedMoatsInMultiplayer");
        public string SynchronizeElevatedMoatsInMultiplayerHelpText =>
            SerpLocalization.Get("ExtraFeatures.SynchronizeElevatedMoatsInMultiplayerHelp");
        public string HealerTargetsText => SerpLocalization.Get("ExtraFeatures.HealerTargets");
        public string HealerTargetsCivilianText => SerpLocalization.Get("ExtraFeatures.HealerTargetsCivilian");
        public string HealerTargetsSiegeText => SerpLocalization.Get("ExtraFeatures.HealerTargetsSiege");
        public string HealerTargetsHelpText => SerpLocalization.Get("ExtraFeatures.HealerTargetsHelp");
        public string EnableMonksAlwaysRunText => SerpLocalization.Get(SerpLocalization.EnableMonksAlwaysRun);
        public string EnableMonksAlwaysRunHelpText => SerpLocalization.Get(SerpLocalization.EnableMonksAlwaysRunHelp);
        public string EnableKnightDismountText => SerpLocalization.Get(SerpLocalization.EnableKnightDismount);
        public string EnableKnightDismountHelpText => SerpLocalization.Get(SerpLocalization.EnableKnightDismountHelp);
        public string InstantHorseText => SerpLocalization.Get(SerpLocalization.InstantHorse);
        public string InstantHorseHelpText => SerpLocalization.Get(SerpLocalization.InstantHorseHelp);
        public string KnightTransformationGoldCostText => SerpLocalization.Get(SerpLocalization.KnightTransformationGoldCost);
        public string KnightTransformationGoldCostHelpText => SerpLocalization.Get(SerpLocalization.KnightTransformationGoldCostHelp);
        public string KnightTransformationDelayText => SerpLocalization.Get(SerpLocalization.KnightTransformationDelay);
        public string KnightTransformationDelayHelpText => SerpLocalization.Get(SerpLocalization.KnightTransformationDelayHelp);
        public string EnableExtraChurchPriestsText => SerpLocalization.Get(SerpLocalization.EnableExtraChurchPriests);
        public string EnableExtraChurchPriestsHelpText => SerpLocalization.Get(SerpLocalization.EnableExtraChurchPriestsHelp);
        public string CampfirePeasantsText => SerpLocalization.Get(SerpLocalization.CampfirePeasants);
        public string CampfirePeasantsHelpText => SerpLocalization.Get(SerpLocalization.CampfirePeasantsHelp);
        public string EnableBuildingRepairText => SerpLocalization.Get("ExtraFeatures.EnableBuildingRepair");
        public string EnableAiCivilRepairText => SerpLocalization.Get("ExtraFeatures.EnableAiCivilRepair");
        public string EnableBuildingRepairHelpText => SerpLocalization.Get("ExtraFeatures.EnableBuildingRepairHelp");
        public string EnableAiCivilRepairHelpText => SerpLocalization.Get("ExtraFeatures.EnableAiCivilRepairHelp");
        [Obsolete("Peace Time is now configured through Vanilla Game Options in BugfixesAndQoL.")]
        public string VanillaPeaceTimeText => SerpLocalization.Get("SomeSettings.VanillaPeaceTime");
        [Obsolete("Peace Time is now configured through Vanilla Game Options in BugfixesAndQoL.")]
        public string VanillaPeaceTimeHelpText => SerpLocalization.Get("SomeSettings.VanillaPeaceTimeHelp");
        public string PlagueDurationMultiplierText => SerpLocalization.Get(SerpLocalization.PlagueDurationMultiplier);
        public string PlagueDurationMultiplierHelpText => SerpLocalization.Get(SerpLocalization.PlagueDurationMultiplierHelp);
        public string ApothecaryPlagueSearchDistanceText => SerpLocalization.Get(SerpLocalization.ApothecaryPlagueSearchDistance);
        public string ApothecaryPlagueSearchDistanceHelpText => SerpLocalization.Get(SerpLocalization.ApothecaryPlagueSearchDistanceHelp);
        public string BulldozeTitleText => SerpLocalization.Get(SerpLocalization.BulldozeTitle);
        public string NewFeaturesTitleText => SerpLocalization.Get("SomeSettings.NewFeaturesTitle");
        public string LordHealthTitleText => SerpLocalization.Get(SerpLocalization.LordHealthTitle);
        public string LordHealthHelpText => SerpLocalization.Get(SerpLocalization.LordHealthHelp);
        public string HealthTitleText => SerpLocalization.Get(SerpLocalization.HealthTitle);
        public string HealthHelpText => SerpLocalization.Get(SerpLocalization.HealthHelp);
        public string SoldierHealthTitleText => SerpLocalization.Get(SerpLocalization.SoldierHealthTitle);
        public string SoldierHealthHelpText => SerpLocalization.Get(SerpLocalization.SoldierHealthHelp);
        public string CivilianHealthTitleText => SerpLocalization.Get(SerpLocalization.CivilianHealthTitle);
        public string CivilianHealthHelpText => SerpLocalization.Get(SerpLocalization.CivilianHealthHelp);
        public string BuildingHealthTitleText => SerpLocalization.Get(SerpLocalization.BuildingHealthTitle);
        public string BuildingHealthHelpText => SerpLocalization.Get(SerpLocalization.BuildingHealthHelp);
        public string BuildingsProductionTitleText => SerpLocalization.Get(SerpLocalization.BuildingsProductionTitle);
        public string PlagueDamageSurfacesText => SerpLocalization.Get("SomeSettings.PlagueDamageSurfaces");
        public string PlagueDamageWallsText => SerpLocalization.Get("SomeSettings.PlagueDamageWalls");
        public string PlagueDamageWallsHelpText => SerpLocalization.Get("SomeSettings.PlagueDamageWallsHelp");
        [SyncHostOnly] public bool PlagueDamageWalls { get => plagueDamageWalls; set => SetSetting(ref plagueDamageWalls, value, nameof(PlagueDamageWalls)); }
        public string PlagueDamageGatesText => SerpLocalization.Get("SomeSettings.PlagueDamageGates");
        public string PlagueDamageGatesHelpText => SerpLocalization.Get("SomeSettings.PlagueDamageGatesHelp");
        [SyncHostOnly] public bool PlagueDamageGates { get => plagueDamageGates; set => SetSetting(ref plagueDamageGates, value, nameof(PlagueDamageGates)); }
        public string PlagueDamageTowersText => SerpLocalization.Get("SomeSettings.PlagueDamageTowers");
        public string PlagueDamageTowersHelpText => SerpLocalization.Get("SomeSettings.PlagueDamageTowersHelp");
        [SyncHostOnly] public bool PlagueDamageTowers { get => plagueDamageTowers; set => SetSetting(ref plagueDamageTowers, value, nameof(PlagueDamageTowers)); }
        public string PlagueDamageKeepsText => SerpLocalization.Get("SomeSettings.PlagueDamageKeeps");
        public string PlagueDamageKeepsHelpText => SerpLocalization.Get("SomeSettings.PlagueDamageKeepsHelp");
        [SyncHostOnly] public bool PlagueDamageKeeps { get => plagueDamageKeeps; set => SetSetting(ref plagueDamageKeeps, value, nameof(PlagueDamageKeeps)); }
        public string PlagueTitleText => SerpLocalization.Get("SomeSettings.PlagueTitle");
        public string BulldozeHelpText => SerpLocalization.Get(SerpLocalization.BulldozeHelp);
        public string WoodRefundText => SerpLocalization.Get(SerpLocalization.WoodRefund);
        public string StoneRefundText => SerpLocalization.Get(SerpLocalization.StoneRefund);
        public string IronRefundText => SerpLocalization.Get(SerpLocalization.IronRefund);
        public string PitchRefundText => SerpLocalization.Get(SerpLocalization.PitchRefund);
        public string GoldRefundText => SerpLocalization.Get(SerpLocalization.GoldRefund);
        public string VanillaValue50Text => SerpLocalization.Get(SerpLocalization.VanillaValue50);
        public string KeepStorageContentText => SerpLocalization.Get(SerpLocalization.KeepStorageContent);
        public string KeepStorageContentHelpText => SerpLocalization.Get(SerpLocalization.KeepStorageContentHelp);
        public string EconomyBuffsTitleText => SerpLocalization.Get(SerpLocalization.EconomyBuffsTitle);
        public string AiText => SerpLocalization.Get(SerpLocalization.Ai);
        public string HumanText => SerpLocalization.Get(SerpLocalization.Human);
        public string MultiplyGoodsGainText => SerpLocalization.Get(SerpLocalization.MultiplyGoodsGain);
        public string MultiplyGoodsGainHelpText => SerpLocalization.Get(SerpLocalization.MultiplyGoodsGainHelp);
        public string MultiplyGoodsAsMoneyText => SerpLocalization.Get(SerpLocalization.MultiplyGoodsAsMoney);
        public string MultiplyGoodsAsMoneyHelpText => SerpLocalization.Get(SerpLocalization.MultiplyGoodsAsMoneyHelp);
        public string MarketPriceMultipliersTitleText => SerpLocalization.Get(SerpLocalization.MarketPriceMultipliersTitle);
        public string MarketBuyPriceMultiplierText => SerpLocalization.Get(SerpLocalization.MarketBuyPriceMultiplier);
        public string MarketBuyPriceMultiplierHelpText => SerpLocalization.Get(SerpLocalization.MarketBuyPriceMultiplierHelp);
        public string MarketSellPriceMultiplierText => SerpLocalization.Get(SerpLocalization.MarketSellPriceMultiplier);
        public string MarketSellPriceMultiplierHelpText => SerpLocalization.Get(SerpLocalization.MarketSellPriceMultiplierHelp);
        public string MarketPricesAlsoForAIText => SerpLocalization.Get(SerpLocalization.MarketPricesAlsoForAI);
        public string MarketPricesAlsoForAIHelpText => SerpLocalization.Get(SerpLocalization.MarketPricesAlsoForAIHelp);
        public string MarketGoodPriceMultipliersHelpText => SerpLocalization.Get(SerpLocalization.MarketGoodPriceMultipliersHelp);
        public string GatehousesTitleText => SerpLocalization.Get("SomeSettings.GatehousesTitle");
        public string HumanGateReopenDelayText => SerpLocalization.Get("SomeSettings.HumanGateReopenDelay");
        public string AIGateReopenDelayText => SerpLocalization.Get("SomeSettings.AIGateReopenDelay");
        public string GateReopenDelayHelpText => SerpLocalization.Get("SomeSettings.GateReopenDelayHelp");
        public string HumanGateClosingDistanceText => SerpLocalization.Get("SomeSettings.HumanGateClosingDistance");
        public string AIGateClosingDistanceText => SerpLocalization.Get("SomeSettings.AIGateClosingDistance");
        public string GateClosingDistanceHelpText => SerpLocalization.Get("SomeSettings.GateClosingDistanceHelp");
        public string EnemyProximityTitleText => SerpLocalization.Get("SomeSettings.EnemyProximityTitle");
        public string HumanEnemyProximitySingleplayerText => SerpLocalization.Get("SomeSettings.HumanEnemyProximitySingleplayer");
        public string HumanEnemyProximityMultiplayerText => SerpLocalization.Get("SomeSettings.HumanEnemyProximityMultiplayer");
        public string AIEnemyProximitySingleplayerText => SerpLocalization.Get("SomeSettings.AIEnemyProximitySingleplayer");
        public string AIEnemyProximityMultiplayerText => SerpLocalization.Get("SomeSettings.AIEnemyProximityMultiplayer");
        public string HumanCivilianEnemyProximitySingleplayerHelpText => SerpLocalization.Get("SomeSettings.HumanCivilianEnemyProximitySingleplayerHelp");
        public string AICivilianEnemyProximitySingleplayerHelpText => SerpLocalization.Get("SomeSettings.AICivilianEnemyProximitySingleplayerHelp");
        public string HumanMilitaryEnemyProximitySingleplayerHelpText => SerpLocalization.Get("SomeSettings.HumanMilitaryEnemyProximitySingleplayerHelp");
        public string AIMilitaryEnemyProximitySingleplayerHelpText => SerpLocalization.Get("SomeSettings.AIMilitaryEnemyProximitySingleplayerHelp");
        public string HumanCivilianEnemyProximityMultiplayerHelpText => SerpLocalization.Get("SomeSettings.HumanCivilianEnemyProximityMultiplayerHelp");
        public string AICivilianEnemyProximityMultiplayerHelpText => SerpLocalization.Get("SomeSettings.AICivilianEnemyProximityMultiplayerHelp");
        public string HumanMilitaryEnemyProximityMultiplayerHelpText => SerpLocalization.Get("SomeSettings.HumanMilitaryEnemyProximityMultiplayerHelp");
        public string AIMilitaryEnemyProximityMultiplayerHelpText => SerpLocalization.Get("SomeSettings.AIMilitaryEnemyProximityMultiplayerHelp");
        public string AITowerGateRebuildDelayText => SerpLocalization.Get("SomeSettings.AITowerGateRebuildDelay");
        public string AITowerGateRebuildDelayHelpText => SerpLocalization.Get("SomeSettings.AITowerGateRebuildDelayHelp");

        [SyncHostOnly] public bool EnableMod { get => enableMod; set => SetSetting(ref enableMod, value, nameof(EnableMod)); }
        [SyncHostOnly] public int WoodRefundPercent { get => woodRefundPercent; set => SetIntSetting(ref woodRefundPercent, value, -1, 100, nameof(WoodRefundPercent), nameof(WoodRefundPercentValueText)); }
        [SyncHostOnly] public int StoneRefundPercent { get => stoneRefundPercent; set => SetIntSetting(ref stoneRefundPercent, value, -1, 100, nameof(StoneRefundPercent), nameof(StoneRefundPercentValueText)); }
        [SyncHostOnly] public int IronRefundPercent { get => ironRefundPercent; set => SetIntSetting(ref ironRefundPercent, value, -1, 100, nameof(IronRefundPercent), nameof(IronRefundPercentValueText)); }
        [SyncHostOnly] public int PitchRefundPercent { get => pitchRefundPercent; set => SetIntSetting(ref pitchRefundPercent, value, -1, 100, nameof(PitchRefundPercent), nameof(PitchRefundPercentValueText)); }
        [SyncHostOnly] public int GoldRefundPercent { get => goldRefundPercent; set => SetIntSetting(ref goldRefundPercent, value, -1, 100, nameof(GoldRefundPercent), nameof(GoldRefundPercentValueText)); }
        [SyncHostOnly] public bool KeepStorageContent { get => keepStorageContent; set => SetSetting(ref keepStorageContent, value, nameof(KeepStorageContent)); }

        public string WoodRefundPercentValueText { get => FormatRefundPercent(WoodRefundPercent); set => SetIntValueText(value, parsed => WoodRefundPercent = parsed, nameof(WoodRefundPercentValueText)); }
        public string StoneRefundPercentValueText { get => FormatRefundPercent(StoneRefundPercent); set => SetIntValueText(value, parsed => StoneRefundPercent = parsed, nameof(StoneRefundPercentValueText)); }
        public string IronRefundPercentValueText { get => FormatRefundPercent(IronRefundPercent); set => SetIntValueText(value, parsed => IronRefundPercent = parsed, nameof(IronRefundPercentValueText)); }
        public string PitchRefundPercentValueText { get => FormatRefundPercent(PitchRefundPercent); set => SetIntValueText(value, parsed => PitchRefundPercent = parsed, nameof(PitchRefundPercentValueText)); }
        public string GoldRefundPercentValueText { get => FormatRefundPercent(GoldRefundPercent); set => SetIntValueText(value, parsed => GoldRefundPercent = parsed, nameof(GoldRefundPercentValueText)); }

        [SyncHostOnly] public double MultiplyGoodsGainAI { get => multiplyGoodsGainAI; set { if (!fixedProductionBonusMissionLocked || IsApplyingMissionSettingsSnapshot) SetDoubleSetting(ref multiplyGoodsGainAI, value, 0.0, 5.0, nameof(MultiplyGoodsGainAI), nameof(MultiplyGoodsGainAIText)); } }
        [SyncHostOnly] public double MultiplyGoodsGainHuman { get => multiplyGoodsGainHuman; set { if (!fixedProductionBonusMissionLocked || IsApplyingMissionSettingsSnapshot) SetDoubleSetting(ref multiplyGoodsGainHuman, value, 0.0, 5.0, nameof(MultiplyGoodsGainHuman), nameof(MultiplyGoodsGainHumanText)); } }
        [SyncHostOnly] public double MultiplyGoodsGainInMoneyAI { get => multiplyGoodsGainInMoneyAI; set { if (!fixedProductionBonusMissionLocked || IsApplyingMissionSettingsSnapshot) SetDoubleSetting(ref multiplyGoodsGainInMoneyAI, value, 0.0, 5.0, nameof(MultiplyGoodsGainInMoneyAI), nameof(MultiplyGoodsGainInMoneyAIText)); } }
        [SyncHostOnly] public double MultiplyGoodsGainInMoneyHuman { get => multiplyGoodsGainInMoneyHuman; set { if (!fixedProductionBonusMissionLocked || IsApplyingMissionSettingsSnapshot) SetDoubleSetting(ref multiplyGoodsGainInMoneyHuman, value, 0.0, 5.0, nameof(MultiplyGoodsGainInMoneyHuman), nameof(MultiplyGoodsGainInMoneyHumanText)); } }
        [SyncHostOnly] public double MarketBuyPriceMultiplier { get => marketBuyPriceMultiplier; set => SetDoubleSetting(ref marketBuyPriceMultiplier, value, 0.0, 5.0, nameof(MarketBuyPriceMultiplier), nameof(MarketBuyPriceMultiplierValueText)); }
        [SyncHostOnly] public double MarketSellPriceMultiplier { get => marketSellPriceMultiplier; set => SetDoubleSetting(ref marketSellPriceMultiplier, value, 0.0, 5.0, nameof(MarketSellPriceMultiplier), nameof(MarketSellPriceMultiplierValueText)); }
        [SyncHostOnly] public bool MarketPricesAlsoForAI { get => marketPricesAlsoForAI; set => SetSetting(ref marketPricesAlsoForAI, value, nameof(MarketPricesAlsoForAI)); }
        [SyncHostOnly]
        public double[] MarketGoodBuyPriceMultipliers
        {
            get => (double[])marketGoodBuyPriceMultipliers.Clone();
            set => SetMarketGoodMultiplierArray(
                ref marketGoodBuyPriceMultipliers,
                value,
                nameof(MarketGoodBuyPriceMultipliers));
        }
        [SyncHostOnly]
        public double[] MarketGoodSellPriceMultipliers
        {
            get => (double[])marketGoodSellPriceMultipliers.Clone();
            set => SetMarketGoodMultiplierArray(
                ref marketGoodSellPriceMultipliers,
                value,
                nameof(MarketGoodSellPriceMultipliers));
        }
        [SyncHostOnly] public double PlagueDurationMultiplier { get => plagueDurationMultiplier; set => SetDoubleSetting(ref plagueDurationMultiplier, value, PlagueDurationPatch.MinimumMultiplier, PlagueDurationPatch.MaximumMultiplier, nameof(PlagueDurationMultiplier), nameof(PlagueDurationMultiplierValueText)); }
        [SyncHostOnly] public int ApothecaryPlagueSearchDistance { get => apothecaryPlagueSearchDistance; set => SetIntSetting(ref apothecaryPlagueSearchDistance, value, PlagueApothecarySearchRangePatch.MinimumDistance, PlagueApothecarySearchRangePatch.MaximumDistance, nameof(ApothecaryPlagueSearchDistance), nameof(ApothecaryPlagueSearchDistanceValueText)); }
        [SyncHostOnly] public int CampfirePeasantsLimit { get => campfirePeasantsLimit; set => SetIntSetting(ref campfirePeasantsLimit, value, -1, ExtraFeaturesRuntime.CampfirePeasantsMaximum,nameof(CampfirePeasantsLimit), nameof(CampfirePeasantsLimitText)); }
        [Obsolete("Peace Time is now configured through Vanilla Game Options in BugfixesAndQoL.")]
        [SHCDESE.API.Components.ModManager.DoNotPersist]
        public int VanillaPeaceTimeMinutes
        {
            get => vanillaPeaceTimeMinutes;
            set => SetLegacyPeaceTimeMinutes(value);
        }
        [SyncHostOnly] public int HumanLordHealthPercent { get => humanLordHealthPercent; set => SetIntSetting(ref humanLordHealthPercent, value, HealthMultiplierPolicy.MinimumPercent, HealthMultiplierPolicy.MaximumPercent, nameof(HumanLordHealthPercent), nameof(HumanLordHealthPercentText)); }
        [SyncHostOnly] public int AILordHealthPercent { get => aiLordHealthPercent; set => SetIntSetting(ref aiLordHealthPercent, value, HealthMultiplierPolicy.MinimumPercent, HealthMultiplierPolicy.MaximumPercent, nameof(AILordHealthPercent), nameof(AILordHealthPercentText)); }
        [SyncHostOnly] public int HumanSoldierHealthPercent { get => humanSoldierHealthPercent; set => SetIntSetting(ref humanSoldierHealthPercent, value, HealthMultiplierPolicy.MinimumPercent, HealthMultiplierPolicy.MaximumPercent, nameof(HumanSoldierHealthPercent), nameof(HumanSoldierHealthPercentText)); }
        [SyncHostOnly] public int AISoldierHealthPercent { get => aiSoldierHealthPercent; set => SetIntSetting(ref aiSoldierHealthPercent, value, HealthMultiplierPolicy.MinimumPercent, HealthMultiplierPolicy.MaximumPercent, nameof(AISoldierHealthPercent), nameof(AISoldierHealthPercentText)); }
        [SyncHostOnly] public int HumanCivilianHealthPercent { get => humanCivilianHealthPercent; set => SetIntSetting(ref humanCivilianHealthPercent, value, HealthMultiplierPolicy.MinimumPercent, HealthMultiplierPolicy.MaximumPercent, nameof(HumanCivilianHealthPercent), nameof(HumanCivilianHealthPercentText)); }
        [SyncHostOnly] public int AICivilianHealthPercent { get => aiCivilianHealthPercent; set => SetIntSetting(ref aiCivilianHealthPercent, value, HealthMultiplierPolicy.MinimumPercent, HealthMultiplierPolicy.MaximumPercent, nameof(AICivilianHealthPercent), nameof(AICivilianHealthPercentText)); }
        [SyncHostOnly] public int HumanBuildingHealthPercent { get => humanBuildingHealthPercent; set => SetIntSetting(ref humanBuildingHealthPercent, value, HealthMultiplierPolicy.MinimumPercent, HealthMultiplierPolicy.MaximumPercent, nameof(HumanBuildingHealthPercent), nameof(HumanBuildingHealthPercentText)); }
        [SyncHostOnly] public int AIBuildingHealthPercent { get => aiBuildingHealthPercent; set => SetIntSetting(ref aiBuildingHealthPercent, value, HealthMultiplierPolicy.MinimumPercent, HealthMultiplierPolicy.MaximumPercent, nameof(AIBuildingHealthPercent), nameof(AIBuildingHealthPercentText)); }
        [SyncHostOnly] public bool EnableFearFactorNeutralization { get => enableFearFactorNeutralization; set => SetSetting(ref enableFearFactorNeutralization, value, nameof(EnableFearFactorNeutralization)); }
        [SyncHostOnly] public bool AllowElevatedMoatAI { get => allowElevatedMoatAI; set => SetSetting(ref allowElevatedMoatAI, value, nameof(AllowElevatedMoatAI)); }
        [SyncHostOnly] public bool AllowElevatedMoatHuman { get => allowElevatedMoatHuman; set => SetSetting(ref allowElevatedMoatHuman, value, nameof(AllowElevatedMoatHuman)); }

        [SyncHostOnly, MissionIndependent]
        public bool SynchronizeElevatedMoatsInMultiplayer
        {
            get => synchronizeElevatedMoatsInMultiplayer;
            set => SetSetting(ref synchronizeElevatedMoatsInMultiplayer, value, nameof(SynchronizeElevatedMoatsInMultiplayer));
        }
        [SyncHostOnly] public bool HealCivilianTargets { get => healCivilianTargets; set => SetSetting(ref healCivilianTargets, value, nameof(HealCivilianTargets)); }
        [SyncHostOnly] public bool HealSiegeTargets { get => healSiegeTargets; set => SetSetting(ref healSiegeTargets, value, nameof(HealSiegeTargets)); }
        [SyncHostOnly] public bool EnableMonksAlwaysRun { get => enableMonksAlwaysRun; set => SetSetting(ref enableMonksAlwaysRun, value, nameof(EnableMonksAlwaysRun)); }
        [SyncHostOnly] public bool EnableKnightDismount { get => enableKnightDismount; set => SetSetting(ref enableKnightDismount, value, nameof(EnableKnightDismount)); }
        [SyncHostOnly] public bool InstantHorse { get => instantHorse; set => SetSetting(ref instantHorse, value, nameof(InstantHorse)); }
        // 1000 / 120 must match KnightTransformationTooltipPolicy.MaximumGoldCost / MaximumDelaySeconds
        // (that file is not part of the preset test build that compiles this view model).
        [SyncHostOnly] public int KnightTransformationGoldCost { get => knightTransformationGoldCost; set => SetIntSetting(ref knightTransformationGoldCost, value, 0, 1000, nameof(KnightTransformationGoldCost), nameof(KnightTransformationGoldCostValueText)); }
        [SyncHostOnly] public int KnightTransformationDelaySeconds { get => knightTransformationDelaySeconds; set => SetIntSetting(ref knightTransformationDelaySeconds, value, 0, 120, nameof(KnightTransformationDelaySeconds), nameof(KnightTransformationDelayValueText)); }
        public string KnightTransformationGoldCostValueText { get => KnightTransformationGoldCost.ToString(CultureInfo.InvariantCulture); set => SetIntValueText(value, parsed => KnightTransformationGoldCost = parsed, nameof(KnightTransformationGoldCostValueText)); }
        public string KnightTransformationDelayValueText { get => KnightTransformationDelaySeconds.ToString(CultureInfo.InvariantCulture); set => SetIntValueText(value, parsed => KnightTransformationDelaySeconds = parsed, nameof(KnightTransformationDelayValueText)); }
        [SyncHostOnly] public bool EnableExtraChurchPriests { get => enableExtraChurchPriests; set => SetSetting(ref enableExtraChurchPriests, value, nameof(EnableExtraChurchPriests)); }
        [SyncHostOnly] public bool EnableBuildingRepair { get => enableBuildingRepair; set => SetSetting(ref enableBuildingRepair, value, nameof(EnableBuildingRepair)); }
        [SyncHostOnly] public bool EnableAiCivilRepair { get => enableAiCivilRepair; set => SetSetting(ref enableAiCivilRepair, value, nameof(EnableAiCivilRepair)); }
        [SyncHostOnly] public double HumanGateReopenDelaySeconds { get => humanGateReopenDelaySeconds; set => SetDoubleSetting(ref humanGateReopenDelaySeconds, RoundToStep(value, 0.5), GatehouseTimingValues.MinimumHumanDelaySeconds, GatehouseTimingValues.MaximumHumanDelaySeconds, nameof(HumanGateReopenDelaySeconds), nameof(HumanGateReopenDelayValueText)); }
        [SyncHostOnly] public double AIGateReopenDelaySeconds { get => aiGateReopenDelaySeconds; set => SetDoubleSetting(ref aiGateReopenDelaySeconds, RoundToStep(value, 2.5), GatehouseTimingValues.MinimumAiDelaySeconds, GatehouseTimingValues.MaximumAiDelaySeconds, nameof(AIGateReopenDelaySeconds), nameof(AIGateReopenDelayValueText)); }
        [SyncHostOnly] public double HumanGateClosingDistanceTiles { get => humanGateClosingDistanceTiles; set => SetDoubleSetting(ref humanGateClosingDistanceTiles, RoundToStep(value, 0.5), GatehouseTimingValues.MinimumDistanceTiles, GatehouseTimingValues.MaximumDistanceTiles, nameof(HumanGateClosingDistanceTiles), nameof(HumanGateClosingDistanceValueText)); }
        [SyncHostOnly] public double AIGateClosingDistanceTiles { get => aiGateClosingDistanceTiles; set => SetDoubleSetting(ref aiGateClosingDistanceTiles, RoundToStep(value, 0.5), GatehouseTimingValues.MinimumDistanceTiles, GatehouseTimingValues.MaximumDistanceTiles, nameof(AIGateClosingDistanceTiles), nameof(AIGateClosingDistanceValueText)); }
        [System.ComponentModel.Browsable(false)] [SyncHostOnly] public int HumanEnemyProximitySingleplayer { get => humanEnemyProximitySingleplayer; set { if (CanMutateSetting(nameof(HumanEnemyProximitySingleplayer))) humanEnemyProximitySingleplayer = Math.Max(-1, Math.Min(100, value)); } }
        [System.ComponentModel.Browsable(false)] [SyncHostOnly] public int HumanEnemyProximityMultiplayer { get => humanEnemyProximityMultiplayer; set { if (CanMutateSetting(nameof(HumanEnemyProximityMultiplayer))) humanEnemyProximityMultiplayer = Math.Max(-1, Math.Min(100, value)); } }
        [System.ComponentModel.Browsable(false)] [SyncHostOnly] public int AIEnemyProximitySingleplayer { get => aiEnemyProximitySingleplayer; set { if (CanMutateSetting(nameof(AIEnemyProximitySingleplayer))) aiEnemyProximitySingleplayer = Math.Max(-1, Math.Min(100, value)); } }
        [System.ComponentModel.Browsable(false)] [SyncHostOnly] public int AIEnemyProximityMultiplayer { get => aiEnemyProximityMultiplayer; set { if (CanMutateSetting(nameof(AIEnemyProximityMultiplayer))) aiEnemyProximityMultiplayer = Math.Max(-1, Math.Min(100, value)); } }
        [SyncHostOnly]
        public int AITowerGateRebuildDelaySeconds
        {
            get => aiTowerGateRebuildDelaySeconds;
            set => SetIntSetting(ref aiTowerGateRebuildDelaySeconds, value,
                -1, 300, nameof(AITowerGateRebuildDelaySeconds), nameof(AITowerGateRebuildDelayValueText));
        }

        public string MultiplyGoodsGainAIText { get => FormatDecimalMultiplier(MultiplyGoodsGainAI); set => SetDoubleValueText(value, parsed => MultiplyGoodsGainAI = parsed, nameof(MultiplyGoodsGainAIText)); }
        public string MultiplyGoodsGainHumanText { get => FormatDecimalMultiplier(MultiplyGoodsGainHuman); set => SetDoubleValueText(value, parsed => MultiplyGoodsGainHuman = parsed, nameof(MultiplyGoodsGainHumanText)); }
        public string MultiplyGoodsGainInMoneyAIText { get => FormatDecimalMultiplier(MultiplyGoodsGainInMoneyAI); set => SetDoubleValueText(value, parsed => MultiplyGoodsGainInMoneyAI = parsed, nameof(MultiplyGoodsGainInMoneyAIText)); }
        public string MultiplyGoodsGainInMoneyHumanText { get => FormatDecimalMultiplier(MultiplyGoodsGainInMoneyHuman); set => SetDoubleValueText(value, parsed => MultiplyGoodsGainInMoneyHuman = parsed, nameof(MultiplyGoodsGainInMoneyHumanText)); }
        public string MarketBuyPriceMultiplierValueText { get => MarketBuyPriceMultiplier.ToString("0.0", CultureInfo.InvariantCulture) + "x"; set => SetDoubleValueText(value, parsed => MarketBuyPriceMultiplier = parsed, nameof(MarketBuyPriceMultiplierValueText)); }
        public string MarketSellPriceMultiplierValueText { get => MarketSellPriceMultiplier.ToString("0.0", CultureInfo.InvariantCulture) + "x"; set => SetDoubleValueText(value, parsed => MarketSellPriceMultiplier = parsed, nameof(MarketSellPriceMultiplierValueText)); }
        public string PlagueDurationMultiplierValueText { get => PlagueDurationMultiplier.ToString("0.0", CultureInfo.InvariantCulture) + "x"; set => SetDoubleValueText(value, parsed => PlagueDurationMultiplier = parsed, nameof(PlagueDurationMultiplierValueText)); }
        public string ApothecaryPlagueSearchDistanceValueText
        {
            get => string.Format(
                CultureInfo.CurrentCulture,
                SerpLocalization.Get("SomeSettings.TilesValueFormat"),
                ApothecaryPlagueSearchDistance);
            set => SetIntValueText(value, parsed => ApothecaryPlagueSearchDistance = parsed, nameof(ApothecaryPlagueSearchDistanceValueText));
        }
        public string CampfirePeasantsLimitText { get => CampfirePeasantsLimit.ToString(CultureInfo.InvariantCulture); set => SetIntValueText(value, parsed => CampfirePeasantsLimit = parsed, nameof(CampfirePeasantsLimitText)); }
        [SyncHostOnly] public int KeepBuildRange { get => keepBuildRange; set => SetIntSetting(ref keepBuildRange, value, -1, 500, nameof(KeepBuildRange), nameof(KeepBuildRangeValueText)); }
        public string KeepBuildRangeText => SerpLocalization.Get("SomeSettings.KeepBuildRange");
        public string KeepBuildRangeHelpText => SerpLocalization.Get("SomeSettings.KeepBuildRangeHelp");
        public string KeepBuildRangeValueText { get => FormatWholeTiles(KeepBuildRange); set => SetIntValueText(value, parsed => KeepBuildRange = parsed, nameof(KeepBuildRangeValueText)); }
        [Obsolete("Peace Time is now configured through Vanilla Game Options in BugfixesAndQoL.")]
        public string VanillaPeaceTimeMinutesText
        {
            get => vanillaPeaceTimeMinutes.ToString(CultureInfo.InvariantCulture);
            set => SetIntValueText(value, SetLegacyPeaceTimeMinutes, nameof(VanillaPeaceTimeMinutesText));
        }
        public string HumanGateReopenDelayValueText { get => FormatSeconds(HumanGateReopenDelaySeconds); set => SetDoubleValueText(value, parsed => HumanGateReopenDelaySeconds = parsed, nameof(HumanGateReopenDelayValueText)); }
        public string AIGateReopenDelayValueText { get => FormatSeconds(AIGateReopenDelaySeconds); set => SetDoubleValueText(value, parsed => AIGateReopenDelaySeconds = parsed, nameof(AIGateReopenDelayValueText)); }
        public string HumanGateClosingDistanceValueText { get => FormatTiles(HumanGateClosingDistanceTiles); set => SetDoubleValueText(value, parsed => HumanGateClosingDistanceTiles = parsed, nameof(HumanGateClosingDistanceValueText)); }
        public string AIGateClosingDistanceValueText { get => FormatTiles(AIGateClosingDistanceTiles); set => SetDoubleValueText(value, parsed => AIGateClosingDistanceTiles = parsed, nameof(AIGateClosingDistanceValueText)); }
        public string AITowerGateRebuildDelayValueText { get => FormatWholeSeconds(AITowerGateRebuildDelaySeconds); set => SetIntValueText(value, parsed => AITowerGateRebuildDelaySeconds = parsed, nameof(AITowerGateRebuildDelayValueText)); }
        public string HumanLordHealthPercentText { get => FormatPercent(HumanLordHealthPercent); set => SetIntValueText(value, parsed => HumanLordHealthPercent = parsed, nameof(HumanLordHealthPercentText)); }
        public string AILordHealthPercentText { get => FormatPercent(AILordHealthPercent); set => SetIntValueText(value, parsed => AILordHealthPercent = parsed, nameof(AILordHealthPercentText)); }
        public string HumanSoldierHealthPercentText { get => FormatPercent(HumanSoldierHealthPercent); set => SetIntValueText(value, parsed => HumanSoldierHealthPercent = parsed, nameof(HumanSoldierHealthPercentText)); }
        public string AISoldierHealthPercentText { get => FormatPercent(AISoldierHealthPercent); set => SetIntValueText(value, parsed => AISoldierHealthPercent = parsed, nameof(AISoldierHealthPercentText)); }
        public string HumanCivilianHealthPercentText { get => FormatPercent(HumanCivilianHealthPercent); set => SetIntValueText(value, parsed => HumanCivilianHealthPercent = parsed, nameof(HumanCivilianHealthPercentText)); }
        public string AICivilianHealthPercentText { get => FormatPercent(AICivilianHealthPercent); set => SetIntValueText(value, parsed => AICivilianHealthPercent = parsed, nameof(AICivilianHealthPercentText)); }
        public string HumanBuildingHealthPercentText { get => FormatPercent(HumanBuildingHealthPercent); set => SetIntValueText(value, parsed => HumanBuildingHealthPercent = parsed, nameof(HumanBuildingHealthPercentText)); }
        public string AIBuildingHealthPercentText { get => FormatPercent(AIBuildingHealthPercent); set => SetIntValueText(value, parsed => AIBuildingHealthPercent = parsed, nameof(AIBuildingHealthPercentText)); }

        private void SetLegacyPeaceTimeMinutes(int value)
        {
            int normalized = value < 0 ? 0 : value > 60 ? 60 : value;
            if (vanillaPeaceTimeMinutes == normalized)
                return;
            vanillaPeaceTimeMinutes = normalized;
#pragma warning disable CS0618 // Notify legacy bindings while keeping the compatibility API obsolete for callers.
            OnPropertyChanged(nameof(VanillaPeaceTimeMinutes));
            OnPropertyChanged(nameof(VanillaPeaceTimeMinutesText));
#pragma warning restore CS0618
        }

        private void ResetToDefault()
        {
            if (CanEditHostSettings)
            {
                ResetPopularityDefaults();
                EnableMod = true;
                WoodRefundPercent = -1;
                StoneRefundPercent = -1;
                IronRefundPercent = -1;
                PitchRefundPercent = -1;
                GoldRefundPercent = -1;
                KeepStorageContent = true;
                MultiplyGoodsGainAI = 1;
                MultiplyGoodsGainHuman = 1;
                MultiplyGoodsGainInMoneyAI = 0;
                MultiplyGoodsGainInMoneyHuman = 0;
                FixedProductionBonusPercent = 50;
                PeriodicGoldHuman = 0;
                PeriodicGoldAI = 0;
                TreeRespawnMinutes = TreeRespawnState.Off;
                MatureTreesOnly = true;
                MarketBuyPriceMultiplier = 1.0;
                MarketSellPriceMultiplier = 1.0;
                MarketPricesAlsoForAI = false;
                MarketGoodBuyPriceMultipliers = MarketGoodPriceDefinition.CreateDefaultMultipliers();
                MarketGoodSellPriceMultipliers = MarketGoodPriceDefinition.CreateDefaultMultipliers();
                PlagueDamageWalls = true;
                PlagueDamageGates = true;
                PlagueDamageTowers = true;
                PlagueDamageKeeps = false;
                PlagueDurationMultiplier = 4.0;
                ApothecaryPlagueSearchDistance = 50;
                CampfirePeasantsLimit = -1;
                KeepBuildRange = -1;
                HumanLordHealthPercent = HealthMultiplierPolicy.DefaultPercent;
                AILordHealthPercent = HealthMultiplierPolicy.DefaultPercent;
                HumanSoldierHealthPercent = HealthMultiplierPolicy.DefaultPercent;
                AISoldierHealthPercent = HealthMultiplierPolicy.DefaultPercent;
                HumanCivilianHealthPercent = HealthMultiplierPolicy.DefaultPercent;
                AICivilianHealthPercent = HealthMultiplierPolicy.DefaultPercent;
                HumanBuildingHealthPercent = HealthMultiplierPolicy.DefaultPercent;
                AIBuildingHealthPercent = HealthMultiplierPolicy.DefaultPercent;
                EnableMonksAlwaysRun = false;
                EnableFearFactorNeutralization = false;
                AllowElevatedMoatAI = true;
                AllowElevatedMoatHuman = false;
                SynchronizeElevatedMoatsInMultiplayer = true;
                ResetKillRewardDefaults();
                HealCivilianTargets = false;
                HealSiegeTargets = false;
                EnableKnightDismount = true;
                InstantHorse = false;
                KnightTransformationGoldCost = 0;
                KnightTransformationDelaySeconds = 10;
                EnableExtraChurchPriests = true;
                EnableBuildingRepair = true;
                EnableAiCivilRepair = false;
                HumanGateReopenDelaySeconds = GatehouseTimingValues.VanillaHumanDelaySeconds;
                AIGateReopenDelaySeconds = GatehouseTimingValues.VanillaAiDelaySeconds;
                HumanGateClosingDistanceTiles = GatehouseTimingValues.VanillaHumanDistanceTiles;
                AIGateClosingDistanceTiles = GatehouseTimingValues.VanillaAiDistanceTiles;
                ResetEnemyProximityDefaults();
                HumanEnemyProximitySingleplayer = EnemyProximityPolicy.VanillaMode;
                HumanEnemyProximityMultiplayer = EnemyProximityPolicy.VanillaMode;
                AIEnemyProximitySingleplayer = EnemyProximityPolicy.VanillaMode;
                AIEnemyProximityMultiplayer = EnemyProximityPolicy.VanillaMode;
                AITowerGateRebuildDelaySeconds = 60;
            }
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

        private void SetDoubleSetting(
            ref double field,
            double value,
            double minimum,
            double maximum,
            string propertyName,
            string textPropertyName)
        {
            if (!CanMutateSettingWithDependents(propertyName, textPropertyName))
                return;

            double clamped = ClampMultiplier(value, minimum, maximum);
            if (Math.Abs(field - clamped) < 0.0001)
                return;
            field = clamped;
            SettingChanged?.Invoke(propertyName);
            OnPropertyChanged(propertyName);
            OnPropertyChanged(textPropertyName);
        }

        private void SetMarketGoodMultiplierArray(
            ref double[] field,
            double[] value,
            string propertyName)
        {
            if (!CanMutateSetting(propertyName))
                return;

            double[] normalized = MarketGoodPriceDefinition.NormalizeMultipliers(value);
            if (AreMultiplierArraysEqual(field, normalized))
            {
                RefreshMarketGoodPriceItems();
                return;
            }

            field = normalized;
            RefreshMarketGoodPriceItems();
            SettingChanged?.Invoke(propertyName);
            OnPropertyChanged(propertyName);
        }

        private void ChangeMarketGoodMultiplier(int goodId, bool buyPrice, double value)
        {
            int index = MarketGoodPriceDefinition.FindGoodIndex(goodId);
            if (index < 0)
                return;

            double[] updated = buyPrice
                ? (double[])marketGoodBuyPriceMultipliers.Clone()
                : (double[])marketGoodSellPriceMultipliers.Clone();
            updated[index] = MarketGoodPriceDefinition.NormalizeMultiplier(value);
            if (buyPrice)
                MarketGoodBuyPriceMultipliers = updated;
            else
                MarketGoodSellPriceMultipliers = updated;
        }

        internal double GetMarketGoodPriceMultiplier(eGoods good, bool buyPrice)
        {
            int index = MarketGoodPriceDefinition.FindGoodIndex((int)good);
            if (index < 0)
                return 1.0;
            return buyPrice
                ? marketGoodBuyPriceMultipliers[index]
                : marketGoodSellPriceMultipliers[index];
        }

        internal void InitializeMarketGoodPriceEditor(ManualLogSource log)
        {
            if (MarketGoodPriceItems.Count == 0)
            {
                for (int index = 0; index < MarketGoodPriceDefinition.Count; index++)
                {
                    int good = MarketGoodPriceDefinition.GetGood(index);
                    MarketGoodPriceItems.Add(new MarketGoodPriceItemViewModel(
                        good,
                        ((Enums.Goods)good).ToString(),
                        ChangeMarketGoodMultiplier));
                }
            }

            RefreshMarketGoodPriceItems();
            RefreshMarketGoodPriceVisuals();
        }

        internal void RefreshMarketGoodPriceVisuals()
        {
            string language = GameAssetManagerAPI.Instance.CurrentLanguage;
            if ((marketGoodPriceVisualsResolved && string.Equals(marketGoodPriceVisualsLanguage, language, StringComparison.Ordinal)) ||
                !MainViewModel.viewModelLoaded)
                return;

            MainViewModel viewModel = MainViewModel.Instance;
            if (viewModel?.GameSprites == null)
                return;

            int resolvedIconCount = 0;
            int resolvedNameCount = 0;
            foreach (MarketGoodPriceItemViewModel item in MarketGoodPriceItems)
            {
                if (TryResolveMarketGoodName(item.GoodId, out string name))
                    resolvedNameCount++;
                if (TryResolveMarketGoodIcon(viewModel, item.GoodId, out ImageSource icon))
                    resolvedIconCount++;
                item.UpdateVisuals(name, icon);
            }

            marketGoodPriceVisualsResolved =
                resolvedIconCount == MarketGoodPriceDefinition.Count &&
                resolvedNameCount == MarketGoodPriceDefinition.Count;
            marketGoodPriceVisualsLanguage = language;
        }

        internal void RefreshBuildingRepairIcon()
        {
            if (buildingRepairIcon != null || !MainViewModel.viewModelLoaded)
                return;

            MainViewModel viewModel = MainViewModel.Instance;
            if (viewModel == null)
                return;

            const string assetPath = "Assets/GUI/Sprites/ExtraFeatures_RepairHammer.png";
            if (!GameAssetManagerAPI.Instance.GetFileBinaryContent(assetPath, out byte[] imageBytes) ||
                imageBytes == null || imageBytes.Length == 0)
                throw new InvalidOperationException("Building repair settings icon asset is unavailable: " + assetPath);

            ImageSource icon = viewModel.LoadImageFile(imageBytes);
            if (icon == null)
                throw new InvalidOperationException("Building repair settings icon could not be decoded: " + assetPath);

            buildingRepairIcon = icon;
            OnPropertyChanged(nameof(BuildingRepairIcon));
        }

        private void RefreshMarketGoodPriceItems()
        {
            for (int index = 0;
                index < MarketGoodPriceItems.Count && index < MarketGoodPriceDefinition.Count;
                index++)
            {
                MarketGoodPriceItems[index].UpdateMultipliers(
                    marketGoodBuyPriceMultipliers[index],
                    marketGoodSellPriceMultipliers[index]);
            }
        }

        private static bool TryResolveMarketGoodName(int good, out string name)
        {
            try
            {
                name = Translate.Instance?.lookUpText(Enums.eTextSections.TEXT_GOODS, good);
                if (!string.IsNullOrWhiteSpace(name))
                    return true;
            }
            catch
            {
            }

            name = ((Enums.Goods)good).ToString();
            return false;
        }

        private static bool TryResolveMarketGoodIcon(
            MainViewModel viewModel,
            int good,
            out ImageSource icon)
        {
            icon = null;
            try
            {
                int spriteId = (int)viewModel.goodsSpriteEnumFromGoodsEnum((Enums.Goods)good);
                if (spriteId < 0 || spriteId >= viewModel.GameSprites.Count)
                    return false;

                icon = viewModel.GameSprites[spriteId];
                return (BaseComponent)(object)icon != (BaseComponent)null;
            }
            catch
            {
                icon = null;
                return false;
            }
        }

        private static bool AreMultiplierArraysEqual(double[] left, double[] right)
        {
            if (left == null || right == null || left.Length != right.Length)
                return false;
            for (int index = 0; index < left.Length; index++)
            {
                if (Math.Abs(left[index] - right[index]) >= 0.0001)
                    return false;
            }
            return true;
        }

        private void SetIntSetting(ref int field, int value, int minimum, int maximum, string propertyName, string textPropertyName = null)
        {
            if (!CanMutateSettingWithDependents(propertyName, textPropertyName))
                return;

            int clamped = Math.Max(minimum, Math.Min(maximum, value));
            if (field == clamped)
                return;
            field = clamped;
            SettingChanged?.Invoke(propertyName);
            OnPropertyChanged(propertyName);
            if (!string.IsNullOrEmpty(textPropertyName))
                OnPropertyChanged(textPropertyName);
        }

        private void SetIntValueText(string text, Action<int> setValue, string textPropertyName)
        {
            if (Shared.NumericTextInput.TryParseInt(text, out int parsed))
                setValue(parsed);

            // Invalid and clamped input returns to the authoritative formatted value.
            OnPropertyChanged(textPropertyName);
        }

        private void SetDoubleValueText(string text, Action<double> setValue, string textPropertyName)
        {
            if (Shared.NumericTextInput.TryParseDouble(text, out double parsed))
                setValue(parsed);

            OnPropertyChanged(textPropertyName);
        }

        private static string FormatRefundPercent(int percent) =>
            percent < 0 ? "-1" : percent.ToString(CultureInfo.InvariantCulture) + "%";

        private static string FormatPercent(int percent) =>
            percent.ToString(CultureInfo.InvariantCulture) + "%";

        private static string FormatSeconds(double seconds) =>
            string.Format(
                CultureInfo.CurrentCulture,
                SerpLocalization.Get("SomeSettings.SecondsAtGamespeed40ValueFormat"),
                seconds);

        private static string FormatTiles(double tiles) =>
            string.Format(
                CultureInfo.CurrentCulture,
                SerpLocalization.Get("SomeSettings.DecimalTilesValueFormat"),
                tiles);

        private static string FormatWholeTiles(int tiles) =>
            string.Format(
                CultureInfo.CurrentCulture,
                SerpLocalization.Get("SomeSettings.TilesValueFormat"),
                tiles);

        private static string FormatWholeSeconds(int seconds) =>
            string.Format(
                CultureInfo.CurrentCulture,
                SerpLocalization.Get("SomeSettings.WholeSecondsAtGamespeed40ValueFormat"),
                seconds);

        private static double RoundToStep(double value, double step)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return value;
            return Math.Round(value / step, MidpointRounding.AwayFromZero) * step;
        }

        private static double ClampMultiplier(double value, double minimum, double maximum)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return 1.0;
            return Math.Max(minimum, Math.Min(maximum, Math.Round(value, 1, MidpointRounding.AwayFromZero)));
        }

        private static string FormatDecimalMultiplier(double value) =>
            ClampMultiplier(value, 0.0, 5.0).ToString("0.0", CultureInfo.InvariantCulture) + "x";

        private static ImageSource GetGoodIconImage(eGoods good)
        {
            try
            {
                if (!CrusaderDE.MainViewModel.viewModelLoaded)
                    return null;

                return CrusaderDE.MainViewModel.Instance?.getSmallGoodsIcon((int)good);
            }
            catch
            {
                return null;
            }
        }
    }
}
