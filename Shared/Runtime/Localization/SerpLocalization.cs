using SHCDESE.API;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

public static class SerpLocalization
{
    public const string ResetToDefault = "Common.ResetToDefault";
    public const string EnableMod = "Common.EnableMod";
    public const string HostActivationLabel = "Common.HostActivationLabel";
    public const string ClientActivationLabel = "Common.ClientActivationLabel";
    public const string HostSettingsActivationHelp = "Common.HostSettingsActivationHelp";
    public const string ClientSettingsActivationHelp = "Common.ClientSettingsActivationHelp";
    public const string HostOptions = "Common.HostOptions";
    public const string ClientOptions = "Common.ClientOptions";
    public const string HostReadOnly = "Common.HostReadOnly";
    public const string ResetToDefaultHelp = "Common.ResetToDefaultHelp";
    public const string EnableModHelp = "Common.EnableModHelp";
    public const string PresetHelp = "Common.PresetHelp";
    public const string Preset = "Common.Preset";
    public const string ActionsScopeHost = "Common.ActionsScopeHost";
    public const string ActionsScopeClient = "Common.ActionsScopeClient";
    public const string Ai = "Common.Ai";
    public const string Human = "Common.Human";
    public const string LegacySomeSettingsWarning = "Common.LegacySomeSettingsWarning";
    public const string Limit = "Common.Limit";
    public const string Max = "Common.Max";
    public const string UnitLimitsTitle = "UnitLimit.Title";
    public const string UnitLimitsHelp = "UnitLimit.Help";
    public const string UnitLimitCrusaderDeTweakerWarning = "UnitLimit.CrusaderDeTweakerWarning";
    public const string BuildingsProductionTitle = "SomeSettings.BuildingsProductionTitle";
    public const string CampfirePeasants = "SomeSettings.CampfirePeasants";
    public const string CampfirePeasantsHelp = "SomeSettings.CampfirePeasantsHelp";
    public const string BuildingLimitsTitle = "BuildingLimit.Title";
    public const string BuildingLimitsHelp = "BuildingLimit.Help";
    public const string BuildingLimitCrusaderDeTweakerWarning = "BuildingLimit.CrusaderDeTweakerWarning";
    public const string UnitCostsTitle = "UnitCosts.Title";
    public const string UnitCostsHelp = "UnitCosts.Help";
    public const string UnitCostsNoWeapons = "UnitCosts.NoWeapons";
    public const string UnitCostsNoWeaponsHelp = "UnitCosts.NoWeaponsHelp";
    public const string UnitCostsExtraTitle = "UnitCosts.ExtraTitle";
    public const string UnitCostsExtraHelp = "UnitCosts.ExtraHelp";
    public const string UnitHeader = "UnitCosts.UnitHeader";
    public const string Slot1Header = "UnitCosts.Slot1Header";
    public const string Slot2Header = "UnitCosts.Slot2Header";
    public const string Slot3Header = "UnitCosts.Slot3Header";
    public const string None = "UnitCosts.None";
    public const string Horse = "UnitCosts.Horse";
    public const string ResourcesMissing = "UnitCosts.ResourcesMissing";
    public const string BuildingCostsTitle = "BuildingCosts.Title";
    public const string BuildingCostsHelp = "BuildingCosts.Help";
    public const string BuildingHeader = "BuildingCosts.BuildingHeader";
    public const string Vanilla = "BuildingCosts.Vanilla";
    public const string VanillaNoCosts = "BuildingCosts.VanillaNoCosts";
    public const string StartGoldTitle = "StartConditions.StartGoldTitle";
    public const string StartGoodsTitle = "StartConditions.StartGoodsTitle";
    public const string StartTroopsTitle = "StartConditions.StartTroopsTitle";
    public const string UnchangedRangeHelp = "StartConditions.UnchangedRangeHelp";
    public const string NormalCrusade = "StartConditions.NormalCrusade";
    public const string Deathmatch = "StartConditions.Deathmatch";
    public const string SetStartGold = "StartConditions.SetStartGold";
    public const string SetStartGoldHelp = "StartConditions.SetStartGoldHelp";
    public const string AddStartGold = "StartConditions.AddStartGold";
    public const string AddStartGoldHelp = "StartConditions.AddStartGoldHelp";
    public const string MultiplyStartTroops = "StartConditions.MultiplyStartTroops";
    public const string StartTroopsMultiplierHelp = "StartConditions.StartTroopsMultiplierHelp";
    public const string StartTroopsMultiplierToolTip = "StartConditions.StartTroopsMultiplierToolTip";
    public const string ExtraStartUnitsHelp = "StartConditions.ExtraStartUnitsHelp";
    public const string AlwaysActiveTitle = "SomeSettings.AlwaysActiveTitle";
    public const string AlwaysActiveHelp = "SomeSettings.AlwaysActiveHelp";
    public const string MarketKeyMainTradeMenuHelp = "SomeSettings.MarketKeyMainTradeMenuHelp";
    public const string AllowMinimapWhilePlacingBuilding = "SomeSettings.AllowMinimapWhilePlacingBuilding";
    public const string AllowMinimapWhilePlacingBuildingHelp = "SomeSettings.AllowMinimapWhilePlacingBuildingHelp";
    public const string AllowCameraMovementWithModifiers = "SomeSettings.AllowCameraMovementWithModifiers";
    public const string AllowCameraMovementWithModifiersHelp = "SomeSettings.AllowCameraMovementWithModifiersHelp";
    public const string HdMarketView = "SomeSettings.HdMarketView";
    public const string HdMarketViewHelp = "SomeSettings.HdMarketViewHelp";
    public const string MarketGoodsOrderTitle = "BugfixesAndQoL.MarketGoodsOrderTitle";
    public const string MarketGoodsOrderHelp = "BugfixesAndQoL.MarketGoodsOrderHelp";
    public const string MarketGoodsOrderRestoreHd = "BugfixesAndQoL.MarketGoodsOrderRestoreHd";
    public const string MarketGoodsOrderRestoreHdHelp = "BugfixesAndQoL.MarketGoodsOrderRestoreHdHelp";
    public const string MarketGoodsOrderMovePreviousHelp = "BugfixesAndQoL.MarketGoodsOrderMovePreviousHelp";
    public const string MarketGoodsOrderMoveNextHelp = "BugfixesAndQoL.MarketGoodsOrderMoveNextHelp";
    public const string MarketGoodsOrderPositionHelp = "BugfixesAndQoL.MarketGoodsOrderPositionHelp";
    public const string BulldozeTitle = "SomeSettings.BulldozeTitle";
    public const string BulldozeHelp = "SomeSettings.BulldozeHelp";
    public const string WoodRefund = "SomeSettings.WoodRefund";
    public const string StoneRefund = "SomeSettings.StoneRefund";
    public const string IronRefund = "SomeSettings.IronRefund";
    public const string PitchRefund = "SomeSettings.PitchRefund";
    public const string GoldRefund = "SomeSettings.GoldRefund";
    public const string VanillaValue50 = "SomeSettings.VanillaValue50";
    public const string KeepStorageContent = "SomeSettings.KeepStorageContent";
    public const string KeepStorageContentHelp = "SomeSettings.KeepStorageContentHelp";
    public const string EconomyBuffsTitle = "SomeSettings.EconomyBuffsTitle";
    public const string LordHealthTitle = "SomeSettings.LordHealthTitle";
    public const string LordHealthHelp = "SomeSettings.LordHealthHelp";
    public const string HealthTitle = "ExtraFeatures.HealthTitle";
    public const string HealthHelp = "ExtraFeatures.HealthHelp";
    public const string SoldierHealthTitle = "ExtraFeatures.SoldierHealthTitle";
    public const string SoldierHealthHelp = "ExtraFeatures.SoldierHealthHelp";
    public const string CivilianHealthTitle = "ExtraFeatures.CivilianHealthTitle";
    public const string CivilianHealthHelp = "ExtraFeatures.CivilianHealthHelp";
    public const string BuildingHealthTitle = "ExtraFeatures.BuildingHealthTitle";
    public const string BuildingHealthHelp = "ExtraFeatures.BuildingHealthHelp";
    public const string MultiplyGoodsGain = "SomeSettings.MultiplyGoodsGain";
    public const string MultiplyGoodsGainHelp = "SomeSettings.MultiplyGoodsGainHelp";
    public const string MultiplyGoodsAsMoney = "SomeSettings.MultiplyGoodsAsMoney";
    public const string MultiplyGoodsAsMoneyHelp = "SomeSettings.MultiplyGoodsAsMoneyHelp";
    public const string MarketPriceMultipliersTitle = "SomeSettings.MarketPriceMultipliersTitle";
    public const string MarketGoodPriceMultipliersHelp = "SomeSettings.MarketGoodPriceMultipliersHelp";
    public const string MarketGoodPriceMultiplierHelp = "SomeSettings.MarketGoodPriceMultiplierHelp";
    public const string MarketBuyPriceMultiplier = "SomeSettings.MarketBuyPriceMultiplier";
    public const string MarketBuyPriceMultiplierHelp = "SomeSettings.MarketBuyPriceMultiplierHelp";
    public const string MarketSellPriceMultiplier = "SomeSettings.MarketSellPriceMultiplier";
    public const string MarketSellPriceMultiplierHelp = "SomeSettings.MarketSellPriceMultiplierHelp";
    public const string MarketPricesAlsoForAI = "SomeSettings.MarketPricesAlsoForAI";
    public const string MarketPricesAlsoForAIHelp = "SomeSettings.MarketPricesAlsoForAIHelp";
    public const string RememberAiAivSettings = "SomeSettings.RememberAiAivSettings";
    public const string RememberAiAivSettingsHelp = "SomeSettings.RememberAiAivSettingsHelp";
    public const string EnableCtrlSingleMarketTrade = "SomeSettings.EnableCtrlSingleMarketTrade";
    public const string EnableCtrlSingleMarketTradeHelp = "SomeSettings.EnableCtrlSingleMarketTradeHelp";
    public const string EnableClientFeatures = "SomeSettings.EnableClientFeatures";
    public const string EnableClientFeaturesHelp = "SomeSettings.EnableClientFeaturesHelp";
    public const string EnableAllyGoodsAmountModifiers = "SomeSettings.EnableAllyGoodsAmountModifiers";
    public const string EnableAllyGoodsAmountModifiersHelp = "SomeSettings.EnableAllyGoodsAmountModifiersHelp";
    public const string EnableSingleBuildingPause = "BugfixesAndQoL.EnableSingleBuildingPause";
    public const string EnableSingleBuildingPauseHelp = "BugfixesAndQoL.EnableSingleBuildingPauseHelp";
    public const string EnableNearestWaterboyTargeting = "BugfixesAndQoL.EnableNearestWaterboyTargeting";
    public const string EnableNearestWaterboyTargetingHelp = "BugfixesAndQoL.EnableNearestWaterboyTargetingHelp";
    public const string EnableMultiplayerGameSpeedChanges = "SomeSettings.EnableMultiplayerGameSpeedChanges";
    public const string EnableMultiplayerGameSpeedChangesHelp = "SomeSettings.EnableMultiplayerGameSpeedChangesHelp";
    public const string MultiplayerGameSpeedMaximum = "SomeSettings.MultiplayerGameSpeedMaximum";
    public const string MultiplayerGameSpeedMaximumHelp = "SomeSettings.MultiplayerGameSpeedMaximumHelp";
    public const string MultiplayerTimeControlDisabled = "SomeSettings.MultiplayerTimeControlDisabled";
    public const string MultiplayerTimeControlOnlyHost = "SomeSettings.MultiplayerTimeControlOnlyHost";
    public const string MultiplayerTimeControlEveryone = "SomeSettings.MultiplayerTimeControlEveryone";
    public const string EnableShiftGameSpeedSteps = "SomeSettings.EnableShiftGameSpeedSteps";
    public const string EnableShiftGameSpeedStepsHelp = "SomeSettings.EnableShiftGameSpeedStepsHelp";
    public const string EnableAiStoneReserveFix = "BugfixesAndQoL.EnableAiStoneReserveFix";
    public const string EnableAiStoneReserveFixHelp = "BugfixesAndQoL.EnableAiStoneReserveFixHelp";
    public const string EnablePlaguePopularityFix = "SomeSettings.EnablePlaguePopularityFix";
    public const string EnablePlaguePopularityFixHelp = "SomeSettings.EnablePlaguePopularityFixHelp";
    public const string EnablePlagueCloudRemovalFix = "SomeSettings.EnablePlagueCloudRemovalFix";
    public const string EnablePlagueCloudRemovalFixHelp = "SomeSettings.EnablePlagueCloudRemovalFixHelp";
    public const string EnableStuckApothecaryFix = "SomeSettings.EnableStuckApothecaryFix";
    public const string EnableStuckApothecaryFixHelp = "SomeSettings.EnableStuckApothecaryFixHelp";
    public const string EnablePlagueTargetReservationFix = "SomeSettings.EnablePlagueTargetReservationFix";
    public const string EnablePlagueTargetReservationFixHelp = "SomeSettings.EnablePlagueTargetReservationFixHelp";
    public const string EnableFearFactorNeutralization = "SomeSettings.EnableFearFactorNeutralization";
    public const string EnableFearFactorNeutralizationHelp = "SomeSettings.EnableFearFactorNeutralizationHelp";
    public const string EnableMonksAlwaysRun = "SomeSettings.EnableMonksAlwaysRun";
    public const string EnableMonksAlwaysRunHelp = "SomeSettings.EnableMonksAlwaysRunHelp";
    public const string EnableKnightDismount = "SomeSettings.EnableKnightDismount";
    public const string EnableKnightDismountHelp = "SomeSettings.EnableKnightDismountHelp";
    public const string EnableTrailCustomizationButtons = "BugfixesAndQoL.EnableTrailCustomizationButtons";
    public const string EnableTrailCustomizationButtonsHelp = "BugfixesAndQoL.EnableTrailCustomizationButtonsHelp";
    public const string AssassinClimbingToggleTooltip = "BugfixesAndQoL.AssassinClimbingToggleTooltip";
    public const string AssassinClimbingActiveTooltipBody = "BugfixesAndQoL.AssassinClimbingActiveTooltipBody";
    public const string AssassinClimbingForbiddenTooltipBody = "BugfixesAndQoL.AssassinClimbingForbiddenTooltipBody";
    public const string InstantHorse = "SomeSettings.InstantHorse";
    public const string InstantHorseHelp = "SomeSettings.InstantHorseHelp";
    public const string KnightTransformationGoldCost = "SomeSettings.KnightTransformationGoldCost";
    public const string KnightTransformationGoldCostHelp = "SomeSettings.KnightTransformationGoldCostHelp";
    public const string KnightTransformationDelay = "SomeSettings.KnightTransformationDelay";
    public const string KnightTransformationDelayHelp = "SomeSettings.KnightTransformationDelayHelp";
    public const string KnightTransformationTooltipGold = "SomeSettings.KnightTransformationTooltipGold";
    public const string KnightTransformationTooltipDelay = "SomeSettings.KnightTransformationTooltipDelay";
    public const string KnightDismountTooltip = "SomeSettings.KnightDismountTooltip";
    public const string KnightDismountTooltipBody = "SomeSettings.KnightDismountTooltipBody";
    public const string KnightMountTooltip = "SomeSettings.KnightMountTooltip";
    public const string KnightMountTooltipBody = "SomeSettings.KnightMountTooltipBody";
    public const string EnableQuarryPileRelocation = "BugfixesAndQoL.EnableQuarryPileRelocation";
    public const string EnableQuarryPileRelocationHelp = "BugfixesAndQoL.EnableQuarryPileRelocationHelp";
    public const string EnableAIQuarryPileTowardsKeep = "BugfixesAndQoL.EnableAIQuarryPileTowardsKeep";
    public const string EnableAIQuarryPileTowardsKeepHelp = "BugfixesAndQoL.EnableAIQuarryPileTowardsKeepHelp";
    public const string EnableExtraChurchPriests = "SomeSettings.EnableExtraChurchPriests";
    public const string EnableExtraChurchPriestsHelp = "SomeSettings.EnableExtraChurchPriestsHelp";
    public const string PlagueDurationMultiplier = "SomeSettings.PlagueDurationMultiplier";
    public const string PlagueDurationMultiplierHelp = "SomeSettings.PlagueDurationMultiplierHelp";
    public const string ApothecaryPlagueSearchDistance = "SomeSettings.ApothecaryPlagueSearchDistance";
    public const string ApothecaryPlagueSearchDistanceHelp = "SomeSettings.ApothecaryPlagueSearchDistanceHelp";
    public const string QuarryPileRelocationTooltip = "BugfixesAndQoL.QuarryPileRelocationTooltip";
    public const string QuarryPileRelocationTooltipBody = "BugfixesAndQoL.QuarryPileRelocationTooltipBody";
    public const string AiEconomyProtectionTitle = "BugfixesAndQoL.AIEconomyProtectionTitle";
    public const string PreventAIPause = "BugfixesAndQoL.PreventAIPause";
    public const string PreventAIPauseHelp = "BugfixesAndQoL.PreventAIPauseHelp";
    public const string PreventEmergencyDemolition = "BugfixesAndQoL.PreventEmergencyDemolition";
    public const string PreventEmergencyDemolitionHelp = "BugfixesAndQoL.PreventEmergencyDemolitionHelp";
    public const string PreventHovelDeletion = "BugfixesAndQoL.PreventHovelDeletion";
    public const string AllowAiStablesWithoutAccess = "BugfixesAndQoL.AllowAiStablesWithoutAccess";
    public const string AllowAiStablesWithoutAccessHelp = "BugfixesAndQoL.AllowAiStablesWithoutAccessHelp";
    public const string InaccessibleAIBuildingDemolitionProtection = "BugfixesAndQoL.InaccessibleAIBuildingDemolitionProtection";
    public const string InaccessibleAIBuildingDemolitionProtectionHelp = "BugfixesAndQoL.InaccessibleAIBuildingDemolitionProtectionHelp";
    public const string InaccessibleAIBuildingDemolitionModeVanilla = "BugfixesAndQoL.InaccessibleAIBuildingDemolitionModeVanilla";
    public const string InaccessibleAIBuildingDemolitionModeTemporary = "BugfixesAndQoL.InaccessibleAIBuildingDemolitionModeTemporary";
    public const string InaccessibleAIBuildingDemolitionModeAlways = "BugfixesAndQoL.InaccessibleAIBuildingDemolitionModeAlways";
    public const string SerpsModsStatusTitle = "SerpsModsHost.StatusTitle";
    public const string SerpsModsGameModeNotice = "SerpsModsHost.GameModeNotice";
    public const string SerpsModsSummaryTitle = "SerpsModsHost.SummaryTitle";
    public const string SerpsModsErrorsTitle = "SerpsModsHost.ErrorsTitle";
    public const string SerpsModsHookFailureNotice = "SerpsModsHost.HookFailureNotice";
    public const string SerpsModsReinstallDuplicates = "SerpsModsHost.ReinstallDuplicates";
    public const string SerpsModsRepairUpdater = "SerpsModsHost.RepairUpdater";
    public const string SerpsModsReinstallAll = "SerpsModsHost.ReinstallAll";
    public const string SerpsModsRefresh = "SerpsModsHost.Refresh";
    public const string SerpsModsRefreshHelp = "SerpsModsHost.RefreshHelp";
    public const string SerpsModsClearErrors = "SerpsModsHost.ClearErrors";
    public const string SerpsModsClearErrorsHelp = "SerpsModsHost.ClearErrorsHelp";
    public const string SerpsModsNoErrors = "SerpsModsHost.NoErrors";
    public const string SerpsModsSummaryFormat = "SerpsModsHost.SummaryFormat";
    public const string SerpsModsScriptExtenderRangeWarning = "SerpsModsHost.ScriptExtenderRangeWarning";
    public const string SerpsModsScriptExtenderMinimumWarning = "SerpsModsHost.ScriptExtenderMinimumWarning";
    public const string SerpsModsScriptExtenderCheckFailed = "SerpsModsHost.ScriptExtenderCheckFailed";
    public const string SerpsModsScriptExtenderIssuesHeader = "SerpsModsHost.ScriptExtenderIssuesHeader";
    public const string SerpsModsScriptExtenderRequiredAction = "SerpsModsHost.ScriptExtenderRequiredAction";
    public const string SerpsModsScriptExtenderComponentMinimum = "SerpsModsHost.ScriptExtenderComponentMinimum";
    public const string SerpsModsScriptExtenderComponentMaximum = "SerpsModsHost.ScriptExtenderComponentMaximum";
    public const string SerpsModsScriptExtenderComponentRange = "SerpsModsHost.ScriptExtenderComponentRange";
    public const string SerpsModsScriptExtenderInvalidMinimum = "SerpsModsHost.ScriptExtenderInvalidMinimum";
    public const string SerpsModsScriptExtenderInvalidMaximum = "SerpsModsHost.ScriptExtenderInvalidMaximum";
    public const string SerpsModsScriptExtenderInvalidRange = "SerpsModsHost.ScriptExtenderInvalidRange";
    public const string SerpsModsScriptExtenderComponentCheckFailed = "SerpsModsHost.ScriptExtenderComponentCheckFailed";
    public const string SerpsModsLobbyHashMismatch = "SerpsModsHost.LobbyHashMismatch";
    public const string SerpsModsLobbyHostOnly = "SerpsModsHost.LobbyHostOnly";
    public const string SerpsModsLobbyClientOnly = "SerpsModsHost.LobbyClientOnly";
    public const string SerpsModsLobbyVersions = "SerpsModsHost.LobbyVersions";
    public const string SerpsModsLobbyMoreDifferences = "SerpsModsHost.LobbyMoreDifferences";
    public const string SerpsModsLobbyInventoryUnavailable = "SerpsModsHost.LobbyInventoryUnavailable";
    public const string SerpsModsLobbyHashFolders = "SerpsModsHost.LobbyHashFolders";
    public const string SerpsModsSearchLabel = "SerpsModsHost.SearchLabel";
    public const string SerpsModsSearchHelp = "SerpsModsHost.SearchHelp";
    public const string SerpsModsSearchClearHelp = "SerpsModsHost.SearchClearHelp";
    public const string SerpsModsSearchModFilterHelp = "SerpsModsHost.SearchModFilterHelp";
    public const string SerpsModsSearchIncludeToolTips = "SerpsModsHost.SearchIncludeToolTips";
    public const string SerpsModsSearchIncludeToolTipsHelp = "SerpsModsHost.SearchIncludeToolTipsHelp";
    public const string SerpsModsSearchResultsTitle = "SerpsModsHost.SearchResultsTitle";
    public const string SerpsModsSearchNoResults = "SerpsModsHost.SearchNoResults";
    public const string SerpsModsSearchResultCount = "SerpsModsHost.SearchResultCount";
    public const string SerpsModsSearchAllMods = "SerpsModsHost.SearchAllMods";
    public const string SerpsModsSearchOpenResultHelp = "SerpsModsHost.SearchOpenResultHelp";
    public const string SerpsModsResetSettingsTo = "SerpsModsHost.ResetSettingsTo";
    public const string SerpsModsResetSettings = "SerpsModsHost.ResetSettings";
    public const string SerpsModsResetSettingsHelp = "SerpsModsHost.ResetSettingsHelp";
    public const string SerpsModsResetSettingsConfirmTitle = "SerpsModsHost.ResetSettingsConfirmTitle";
    public const string SerpsModsResetSettingsConfirm = "SerpsModsHost.ResetSettingsConfirm";
    public const string SerpsModsResetSettingsConfirmButton = "SerpsModsHost.ResetSettingsConfirmButton";
    public const string SerpsModsResetSettingsCancelButton = "SerpsModsHost.ResetSettingsCancelButton";
    public const string SerpsModsResetSettingsFailed = "SerpsModsHost.ResetSettingsFailed";
    public const string SerpsModsResetSettingsDismiss = "SerpsModsHost.ResetSettingsDismiss";
    public const string PreventHovelDeletionHelp = "BugfixesAndQoL.PreventHovelDeletionHelp";
    public const string AivPlacementComplete = "CastlePlanner.AIVPlacement.Complete";
    public const string AivPlacementPartial = "CastlePlanner.AIVPlacement.Partial";
    public const string AivPlacementImpossible = "CastlePlanner.AIVPlacement.Impossible";
    public const string AivPlacementNotEvaluable = "CastlePlanner.AIVPlacement.NotEvaluable";
    public const string AivPlacementPreBuildUnsupported = "CastlePlanner.AIVPlacement.PreBuildUnsupported";
    public const string AivPlacementHostOnly = "CastlePlanner.AIVPlacement.HostOnly";
    public const string AivPlacementChecking = "CastlePlanner.AIVPlacement.Checking";
    public const string AivPlacementTimedOut = "CastlePlanner.AIVPlacement.TimedOut";
    public const string AivPlacementRotationResults = "CastlePlanner.AIVPlacement.RotationResults";
    public const string AivPlacementAutoSelected = "CastlePlanner.AIVPlacement.AutoSelected";
    public const string AivPlacementAutoDifferent = "CastlePlanner.AIVPlacement.AutoDifferent";
    public const string AivPlacementAutoUnknown = "CastlePlanner.AIVPlacement.AutoUnknown";
    public const string AivPlacementAutoImpossible = "CastlePlanner.AIVPlacement.AutoImpossible";
    public const string AivPlacementHighBuildUnknown = "CastlePlanner.AIVPlacement.HighBuildUnknown";
    public const string AivPlacementHighMoatRisk = "CastlePlanner.AIVPlacement.HighMoatRisk";
    public const string AivPlacementHighDrawbridgeRisk = "CastlePlanner.AIVPlacement.HighDrawbridgeRisk";
    public const string AivPlacementHighBothRisk = "CastlePlanner.AIVPlacement.HighBothRisk";
    public const string AivPlacementPriorKeepRisk = "CastlePlanner.AIVPlacement.PriorKeepRisk";
    public const string AivPlacementPlannedOverlap = "CastlePlanner.AIVPlacement.PlannedOverlap";
    public const string AivPlacementVanillaFit = "CastlePlanner.AIVPlacement.VanillaFit";
    public const string AivPlacementPreBuildShort = "CastlePlanner.AIVPlacement.PreBuildShort";
    public const string AivPlacementPracticeRotations = "CastlePlanner.AIVPlacement.PracticeRotations";
    public const string AivPlacementPracticeEstimateRotations = "CastlePlanner.AIVPlacement.PracticeEstimateRotations";
    public const string AivPlacementPracticeUnknown = "CastlePlanner.AIVPlacement.PracticeUnknown";
    public const string AivPlacementSoftOverlap = "CastlePlanner.AIVPlacement.SoftOverlap";
    public const string AivPlacementUnknownGeometry = "CastlePlanner.AIVPlacement.UnknownGeometry";
    public const string AivPlacementOtherFootprintUnknown = "CastlePlanner.AIVPlacement.OtherFootprintUnknown";
    public const string AivPlacementMixedZeroAndPositive = "CastlePlanner.AIVPlacement.MixedZeroAndPositive";

    private const string DefaultLocale = "en-US";
    private const string SteamAppId = "3024040";
    private static Dictionary<string, string> loadedTexts;
    private static string loadedLocale;
    private static string cachedSteamLanguage;
    private static string cachedSteamLanguageSource;
    private static BepInEx.Logging.ManualLogSource localizationLog;
    private static bool routineLoggingEnabled = true;

    internal static void SetRoutineLoggingEnabled(bool enabled)
    {
        routineLoggingEnabled = enabled;
    }

    private static readonly Dictionary<string, string> SteamLanguageLocales =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "arabic", "ar" },
            { "brazilian", "pt-BR" },
            { "czech", "cs-CZ" },
            { "dutch", "nl-NL" },
            { "english", "en-US" },
            { "french", "fr-FR" },
            { "german", "de-DE" },
            { "greek", "el-GR" },
            { "hungarian", "hu-HU" },
            { "italian", "it-IT" },
            { "japanese", "ja-JP" },
            { "koreana", "ko-KR" },
            { "latam", "es-ES" },
            { "polish", "pl-PL" },
            { "portuguese", "pt-BR" },
            { "russian", "ru-RU" },
            { "schinese", "zh-CN" },
            { "spanish", "es-ES" },
            { "swedish", "sv-SE" },
            { "tchinese", "zh-HK" },
            { "thai", "th-TH" },
            { "turkish", "tr-TR" },
            { "ukrainian", "uk-UA" }
        };

    private static readonly Dictionary<string, string> EnglishFallbacks = new Dictionary<string, string>
    {
        { SerpsModsStatusTitle, "Serps Mods diagnostics" },
        { SerpsModsGameModeNotice, "Most mods are disabled in trails/sand of time/campaigns, use the 'customize' button to still use mods for most of them." },
        { SerpsModsSummaryTitle, "PACK STATUS" },
        { SerpsModsErrorsTitle, "ERRORS" },
        { SerpsModsHookFailureNotice, "A mod hook failed on this PC. Do not start a match, or stop the current match. Report the error with this PC's BepInEx LogOutput.log." },
        { SerpsModsReinstallDuplicates, "Multiple copies detected for {Count} mods. Close the game and back up your settings. Remove the old copies listed in LogOutput.log, then reinstall the affected mods using one source per mod. Do not copy over old files." },
        { SerpsModsRepairUpdater, "Workshop updates are blocked after repeated Script Extender installation attempts. Check LogOutput.log for the deployment error. Close the game, back up your settings and fix the installation problem before following the retry instructions in the log." },
        { SerpsModsReinstallAll, "Multiple copies detected for {Count} mods and Workshop updates are blocked. Close the game and back up settings and personal files. Resolve the Script Extender deployment problem shown in LogOutput.log. Remove the old mods and reinstall all mods cleanly using one source per mod. Keep your saves." },
        { SerpsModsRefresh, "Refresh" },
        { SerpsModsRefreshHelp, "Checks whether all expected child plugins are loaded with the packaged versions." },
        { SerpsModsClearErrors, "Clear displayed errors" },
        { SerpsModsClearErrorsHelp, "Clears only this diagnostic display. The BepInEx log remains unchanged." },
        { SerpsModsNoErrors, "No errors recorded." },
        { SerpsModsSummaryFormat, "Pack {Version}: expected {Expected}, validated {Validated}, registered {Registered}." },
        { SerpsModsScriptExtenderRangeWarning, "WARNING: Script Extender {Installed} is not supported by this Serps Mods version. Install a Script Extender version between {Minimum} and {Maximum} (inclusive) to make sure all mods work correctly." },
        { SerpsModsScriptExtenderMinimumWarning, "WARNING: Script Extender {Installed} is not supported by this Serps Mods version. Install Script Extender {Minimum} or newer to make sure all mods work correctly." },
        { SerpsModsScriptExtenderCheckFailed, "WARNING: Script Extender compatibility could not be verified. Make sure a supported Script Extender version is installed. Reason: {Reason}" },
        { SerpsModsScriptExtenderIssuesHeader, "WARNING: Script Extender {Installed} is incompatible with or could not be verified for these Serps Mods components:" },
        { SerpsModsScriptExtenderRequiredAction, "Required action: install a Script Extender version that satisfies every requirement below, then restart the game." },
        { SerpsModsScriptExtenderComponentMinimum, "- {Name}: requires Script Extender {Minimum} or newer." },
        { SerpsModsScriptExtenderComponentMaximum, "- {Name}: requires Script Extender {Maximum} or older." },
        { SerpsModsScriptExtenderComponentRange, "- {Name}: supports Script Extender {Minimum} through {Maximum} (inclusive)." },
        { SerpsModsScriptExtenderInvalidMinimum, "- {Name}: has an invalid minimum Script Extender version '{Minimum}'." },
        { SerpsModsScriptExtenderInvalidMaximum, "- {Name}: has an invalid maximum Script Extender version '{Maximum}'." },
        { SerpsModsScriptExtenderInvalidRange, "- {Name}: declares the invalid Script Extender range {Minimum} through {Maximum}." },
        { SerpsModsScriptExtenderComponentCheckFailed, "- {Name}: compatibility metadata could not be read. Reason: {Reason}" },
        { SerpsModsLobbyHashMismatch, "ERROR: Mods differ: {Player} vs lobby host {Host}." },
        { SerpsModsLobbyHostOnly, "Host only" },
        { SerpsModsLobbyClientOnly, "Only {Player}" },
        { SerpsModsLobbyVersions, "Different versions" },
        { SerpsModsLobbyMoreDifferences, "+{Count} more differences." },
        { SerpsModsLobbyInventoryUnavailable, "Exact mod list unavailable." },
        { SerpsModsLobbyHashFolders, "Check BepInEx\\plugins and CustomLords (local + Workshop). Full details: BepInEx log." },
        { SerpsModsSearchLabel, "Search settings" },
        { SerpsModsSearchHelp, "Searches the localized setting titles of all registered mods." },
        { SerpsModsSearchClearHelp, "Clears the mod-settings search." },
        { SerpsModsSearchModFilterHelp, "Limits search results to one registered mod." },
        { SerpsModsSearchIncludeToolTips, "Include tooltips" },
        { SerpsModsSearchIncludeToolTipsHelp, "Also searches the detailed help text shown in setting tooltips." },
        { SerpsModsSearchResultsTitle, "Search results" },
        { SerpsModsSearchNoResults, "No matching settings found." },
        { SerpsModsSearchResultCount, "{Count} results" },
        { SerpsModsSearchAllMods, "All mods" },
        { SerpsModsSearchOpenResultHelp, "Open this setting in its mod." },
        { SerpsModsResetSettingsTo, "Reset ALL modsettings to:" },
        { "Common.SettingsSourcePersonal", "Personal Settings" },
        { SerpsModsResetSettings, "Reset" },
        { SerpsModsResetSettingsHelp, "Resets all compatible Serps mods to the selected source. Personal presets are not changed. In multiplayer, only the host can do this." },
        { SerpsModsResetSettingsConfirmTitle, "Reset settings for all Serps mods?" },
        { SerpsModsResetSettingsConfirm, "All compatible Serps mods will be reset to '{Source}'. Personal presets are not changed." },
        { SerpsModsResetSettingsConfirmButton, "Reset" },
        { SerpsModsResetSettingsCancelButton, "Cancel" },
        { SerpsModsResetSettingsFailed, "The Serps mod settings could not be reset: {Reason}" },
        { SerpsModsResetSettingsDismiss, "Close" },
        { ResetToDefault, "Reset to Default" },
        { EnableMod, "Enable Mod" },
        { HostActivationLabel, "(Host-)" },
        { ClientActivationLabel, "(Client settings)" },
        { HostSettingsActivationHelp, "Enables or disables all host-controlled settings of this mod." },
        { ClientSettingsActivationHelp, "Enables or disables all local and personal client settings of this mod." },
        { HostOptions, "HOST OPTIONS" },
        { ClientOptions, "LOCAL CLIENT OPTIONS" },
        { HostReadOnly, "Values from host - read-only" },
        { ResetToDefaultHelp, "Resets the settings you can control in the current context." },
        { EnableModHelp, "Enables or disables this mod for the match." },
        { EnableTrailCustomizationButtons, "Customize buttons for Custom and Coop Trails" },
        { EnableTrailCustomizationButtonsHelp, "Shows Customize for Custom Trails and adds it to all four Coop Trails. The host can open the normal skirmish setup before starting the selected mission." },
        { "ExtendedData.HostOptions", "HOST OPTIONS" },
        { "ExtendedData.SupportedTrailSettings", "MOD SETTINGS IN MAPS AND CUSTOM TRAILS" },
        { "ExtendedData.SupportedTrailSettingsHelp", "Choose whether each host-controlled setting uses the mod default, the normal player/host preset, or a fixed creator value when Maps and Custom Trail missions are saved." },
        { "ExtendedData.IncompatibleTrailMods", "Installed mods with incompatible mod settings:" },
        { "ExtendedData.CompatibilityGuide", "How can mod authors add compatibility?" },
        { "ExtendedData.CompatibilityGuideHelp", "Opens the Extended Data compatibility guide in your browser." },
        { "ExtendedData.CoopPackage", "Active Coop Trail package" },
        { "ExtendedData.CoopPackageHelp", "Selects the installed Coop Trail package used by the host. Missions 1-10 use Coop Trail 1, 11-20 Trail 2, 21-30 Trail 3 and 31-40 Trail 4. Missions beyond the package length are unavailable until Vanilla is selected." },
        { "ExtendedData.CustomCoopTrailEndNotice", "This custom Coop Trail ends after mission {Count}. There are no further missions." },
        { "ExtendedData.CustomCoopMissionProgress", "{Current}/{Count} Missions" },
        { "ExtendedData.NoCustomCoopMissions", "No missions in this custom Coop Trail" },
        { "ExtendedData.CoopPackageStatusLabel", "Local package status:" },
        { "ExtendedData.HostReadOnlyNotice", "The host controls the active Coop Trail package." },
        { "ExtendedData.StatusVanilla", "Vanilla Coop Trails are active." },
        { "ExtendedData.StatusReady", "Package validated and ready." },
        { "ExtendedData.StatusChecking", "Waiting for the host package information." },
        { "ExtendedData.VanillaPackage", "Vanilla - no custom package" },
        { "ExtendedData.ErrorModDisabled", "Extended Data is disabled locally." },
        { "ExtendedData.ErrorPackageMissing", "The selected Coop Trail package is not installed:" },
        { "ExtendedData.ErrorFingerprintMismatch", "The local package contents differ from the host package." },
        { "ExtendedData.CoopWorkshopUpdatePending", "Steam has an update for this Coop Trail. Wait for the download to finish, then restart the game." },
        { "ExtendedData.CoopWorkshopRestartHint", "Steam has updated this Coop Trail. Restart the game to load the new version." },
        { "ExtendedData.CoopWorkshopLocalConflict", "The local export and the Workshop subscription contain different versions of this Coop Trail." },
        { "ExtendedData.ErrorPackageInvalid", "The selected Coop Trail package is invalid:" },
        { "ExtendedData.ErrorPackageNotReady", "The selected Coop Trail package is not ready." },
        { "ExtendedData.ErrorParticipantNotReady", "At least one participant is missing the selected package or has different contents." },
        { "ExtendedData.ErrorParticipantsMissing", "Package missing for:" },
        { "ExtendedData.ErrorParticipantsMismatch", "Package contents differ for:" },
        { "ExtendedData.ErrorParticipantsNotReady", "Package status not ready for:" },
        { "ExtendedData.StartBlockedTitle", "Coop Trail cannot start" },
        { "ExtendedData.TrailMakerCoop", "Coop Trail" },
        { "ExtendedData.TrailMakerCoopHelp", "Exports the first 40 existing missions as a portable Coop package. Missions 1-10 become Coop Trail 1, 11-20 Trail 2, 21-30 Trail 3 and 31-40 Trail 4. Later missions remain normal Custom Trail missions. The first two occupied player slots become host and guest." },
        { "ExtendedData.ExportFailedTitle", "Trail export failed" },
        { "ExtendedData.ExportFailedLog", "An error occurred during export. See the BepInEx log (LogOutput.log) for details." },
        { "ExtendedData.ExportFailed", "The normal Trail was not exported because the Coop package could not be created." },
        { "ExtendedData.MapModSettingsErrorTitle", "Map mod settings unavailable" },
        { "ExtendedData.MapModSettingsUnavailable", "The selected Map contains no valid embedded mod settings." },
        { "ExtendedData.MapModSettingsMissingTitle", "Map mods missing" },
        { "ExtendedData.MapModSettingsMissing", "The Map mentions mods that are not installed:" },
        { PresetHelp, "Selects a saved preset. Clients change only their personal settings." },
        { Preset, "Preset" },
        { ActionsScopeHost, "Preset and reset affect host settings and your local client settings." },
        { ActionsScopeClient, "Preset and reset affect only your local client settings." },
        { "Common.Clear", "Clear" },
        { "CastlePlanner.Title", "HUMAN CASTLE" },
        { "CastlePlanner.Help", "Displays the selected AIVJSON as a local blueprint and/or spawns it in a new singleplayer game. Blueprints are local; Spawn Castle is controlled by the host." },
        { "CastlePlanner.LocalOptions", "LOCAL CLIENT OPTIONS" },
        { "CastlePlanner.Castle", "AIVJSON castle" },
        { "CastlePlanner.CastleHelp", "Selects the AIVJSON castle used for the local blueprint or singleplayer spawn." },
        { "CastlePlanner.Inventory", "{0} local AIVJSON files found. The selection remains local in multiplayer." },
        { "CastlePlanner.Mode", "Mode" },
        { "CastlePlanner.ModeHelp", "Shows the selected castle as a local blueprint or spawns it in a new singleplayer game." },
        { "CastlePlanner.Mode.Blueprint", "Blueprint" },
        { "CastlePlanner.Mode.Spawn", "Spawn castle" },
        { "CastlePlanner.Blueprints", "Blueprints" },
        { "CastlePlanner.BlueprintsHelp", "Displays the selected castle as a local blueprint without changing the game simulation." },
        { "CastlePlanner.SpawnCastle", "Spawn Castle" },
        { "CastlePlanner.SpawnCastleHelp", "Host setting: pauses each new supported skirmish or Trail so every human player can choose Nothing, rotate only their Keep, or preview, rotate, and confirm one free castle. Enabling this restores the default castle-content choices." },
        { "CastlePlanner.CastleSelectionTimeout", "Castle selection time" },
        { "CastlePlanner.CastleSelectionTimeoutHelp", "Host setting: real-time limit for choosing a castle at game start, from 60 to 600 seconds." },
        { "CastlePlanner.CastleSelectionTimeoutValue", "{0} s" },
        { "CastlePlanner.SpawnFortifications", "Also spawn fortifications" },
        { "CastlePlanner.SpawnFortificationsHelp", "Spawns walls, crenels, towers, gates, drawbridges, and stairs from the selected AIV." },
        { "CastlePlanner.SpawnBuildings", "Also spawn buildings" },
        { "CastlePlanner.SpawnBuildingsHelp", "Spawns all ordinary AIV buildings, including outposts." },
        { "CastlePlanner.Hotkey", "Blueprint toggle key" },
        { "CastlePlanner.HotkeyHelp", "Assigns the key or mouse button that toggles the blueprint display." },
        { "CastlePlanner.ClearHelp", "Removes the assigned blueprint toggle key." },
        { "CastlePlanner.NotAssigned", "Not assigned" },
        { "CastlePlanner.PressAnyKey", "Press any key..." },
        { "CastlePlanner.AssignKey", "Assign key" },
        { "CastlePlanner.Hud.Settings", "Blueprint settings" },
        { "CastlePlanner.Hud.Search", "Search" },
        { "CastlePlanner.Hud.SearchHelp", "Filters the AIVJSON list by file name." },
        { "CastlePlanner.Hud.IconScale", "Icon scale" },
        { "CastlePlanner.Hud.IconAlpha", "Icon opacity" },
        { "CastlePlanner.Hud.ShowFortifications", "Show fortifications" },
        { "CastlePlanner.Hud.ShowFortificationsHelp", "Shows walls, crenels, towers, gates, drawbridges, and stairs in the Blueprint." },
        { "CastlePlanner.Hud.ShowBuildings", "Show buildings" },
        { "CastlePlanner.Hud.ShowBuildingsHelp", "Shows regular castle buildings in the Blueprint." },
        { "CastlePlanner.Hud.ShowDefensiveGroundFeatures", "Show traps and ground defenses" },
        { "CastlePlanner.Hud.ShowDefensiveGroundFeaturesHelp", "Shows Killing Pits, Pitch Ditches, and Moats in the Blueprint." },
        { "CastlePlanner.Hud.ShowFearFactorBuildings", "Show Fearfactor buildings" },
        { "CastlePlanner.Hud.ShowFearFactorBuildingsHelp", "Shows positive and negative Fearfactor buildings in the Blueprint." },
        { "CastlePlanner.Hud.Unavailable", "Blueprint: unavailable" },
        { "CastlePlanner.Hud.Loading", "Blueprint: loading {0}/{1}" },
        { "CastlePlanner.Hud.On", "Blueprint: on" },
        { "CastlePlanner.Hud.Off", "Blueprint: off" },
        { "CastlePlanner.CastleSectionTitle", "Castle Blueprint" },
        { "CastlePlanner.PlacementControlsTitle", "Placement and Controls" },
        { "RandomEvents.Interval", "Interval (Vanilla months)" },
        { "RandomEvents.MonthsValueFormat", "{0} months" },
        { "RandomEvents.GroupsValueFormat", "{0} groups" },
        { "RandomEvents.ScheduleTitle", "SCHEDULE" },
        { "RandomEvents.MultiplayerTitle", "MULTIPLAYER" },
        { "RandomEvents.IntervalHelp", "The first roll happens after one complete interval. Every event rolls independently." },
        { "RandomEvents.Cooldown", "Cooldown of an event (months)" },
        { "RandomEvents.CooldownHelp", "After a specific event has triggered, it will not trigger again for this many months." },
        { "RandomEvents.ChancesTitle", "EVENT CHANCES (%)" },
        { "RandomEvents.PositiveEventsTitle", "Positive Events" },
        { "RandomEvents.NegativeEventsTitle", "Negative Events" },
        { "RandomEvents.ChanceHelp", "Each event rolls independently whenever an interval completes: a random value from 0 to 99 must be lower than this percentage, and the event must be off cooldown. Multiple events can trigger in the same interval." },
        { "RandomEvents.StrengthTitle", "EVENT STRENGTH" },
        { "RandomEvents.ScaledStrengthHelp", "When bandits or archers trigger, a factor between the selected minimum and maximum is rolled in increments of 0.1. Units = floor(elapsed game months since map start × factor ÷ 3). A result of 0 spawns no units." },
        { "RandomEvents.PlagueStrengthHelp", "Sets the minimum and maximum plague strength. A value in this range is rolled when the event triggers." },
        { "RandomEvents.LionStrengthHelp", "Sets the minimum and maximum number of lion groups. A value in this range is rolled when the event triggers." },
        { "RandomEvents.TheftStrengthHelp", "Sets the minimum and maximum percentage of granary food stolen. A value in this range is rolled when the event triggers." },
        { "RandomEvents.FireStrengthHelp", "Sets the minimum and maximum fire-event strength. A value in this range is rolled when the event triggers." },
        { "RandomEvents.Minimum", "Min" },
        { "RandomEvents.Maximum", "Max" },
        { "RandomEvents.MultiplayerMode", "Multiplayer event distribution" },
        { "RandomEvents.MultiplayerModeHelp", "Shared events use one roll and strength for every eligible living player. Individual rolls give each eligible player separate chance and strength rolls. By default only humans are eligible; the AI option includes AI players. Both modes execute the resolved actions through the same tick-aligned Chore sequence to keep the simulation synchronized." },
        { "RandomEvents.MultiplayerShared", "Shared events" },
        { "RandomEvents.MultiplayerIndividual", "Individual rolls" },
        { "RandomEvents.IncludeAIPlayers", "Also affect AI players" },
        { "RandomEvents.IncludeAIPlayersHelp", "Includes living AI players in random-event targeting. Shared events use the same roll and strength for humans and AI; individual rolls are made separately for every player. Events affecting only AI players are not shown to human players." },
        { "RandomEvents.Event.Fair", "Fair" },
        { "RandomEvents.Event.Plague", "Plague" },
        { "RandomEvents.Event.WheatInfestation", "Wheat infestation" },
        { "RandomEvents.Event.HopsBeetles", "Hops beetles" },
        { "RandomEvents.Event.AppleBlight", "Apple blight" },
        { "RandomEvents.Event.TreeBlight", "Tree blight" },
        { "RandomEvents.Event.Rabbits", "Rabbit infestation" },
        { "RandomEvents.Event.LionAttack", "Lion attack" },
        { "RandomEvents.Event.Bandits", "Bandits" },
        { "RandomEvents.Event.MadCows", "Mad cows" },
        { "RandomEvents.Event.Archers", "Archers" },
        { "RandomEvents.Event.Marriage", "Marriage" },
        { "RandomEvents.Event.Bard", "Bard" },
        { "RandomEvents.Event.GranaryTheft", "Granary theft" },
        { "RandomEvents.Event.Fire", "Fire" },
        { "BugfixesAndQoL.InterfaceTitle", "Interface and Controls" },
        { "BugfixesAndQoL.AiAivTitle", "AI and AIV" },
        { "BugfixesAndQoL.TroopMovementTitle", "Troop Movement" },
        { "BugfixesAndQoL.EnableHealerAttackCommandFix", "Keep Healers out of melee attack groups" },
        { "BugfixesAndQoL.EnableHealerAttackCommandFixHelp", "Prevents Bedouin Healers from following melee units into combat when a mixed selection is ordered to attack an enemy unit." },
        { "BugfixesAndQoL.PlagueTitle", "Plague" },
        { "BugfixesAndQoL.EnableClientFeatures", "Enable local client features" },
        { "BugfixesAndQoL.EnableClientFeaturesHelp", "Enables or disables this mod's local interface and control features for you." },
        { "BugfixesAndQoL.EnableDisbandedUnitControlGroupCleanup", "Remove disbanded units from control groups" },
        { "BugfixesAndQoL.EnableDisbandedUnitControlGroupCleanupHelp", "Immediately removes disbanded units from your local control groups so their peasants or later recruits cannot inherit the old group membership. This setting is local and is not synchronized in multiplayer." },
        { "BugfixesAndQoL.EnableHostFeatures", "Enable host features" },
        { "BugfixesAndQoL.EnableHostFeaturesHelp", "Enables or disables the host-controlled fixes for the match." },
        { "SomeSettings.NewFeaturesTitle", "New Gameplay Features" },
        { "SomeSettings.NoKillReward", "No Kill Reward" },
        { "SomeSettings.NoKillRewardHumanHelp", "Human players receive no gold or goods for defeating an enemy Lord." },
        { "SomeSettings.NoKillRewardAIHelp", "AI players receive no gold or goods for defeating an enemy Lord." },
        { "SomeSettings.TilesValueFormat", "{0} tiles" },
        { "SomeSettings.PlagueTitle", "Plague" },
        { "ImprovedHunters.BehaviorTitle", "Behavior" },
        { "ImprovedHunters.MeatHelp", "Final meat amount from one collected animal. -1 keeps Vanilla yield for deer and goats. Allowed range: -1 to 100 for deer and goats, otherwise 0 to 100." },
        { "ImprovedHunters.ImprovedTargetSelection", "Improved Target Selection" },
        { "ImprovedHunters.ImprovedTargetSelectionHelp", "Ranks reachable prey by expected meat output and estimated hunting-cycle cost." },
        { "ImprovedHunters.ImprovedPathfinding", "Improved Pathfinding" },
        { "ImprovedHunters.ImprovedPathfindingHelp", "Improves obstacle visibility handling, pursuit continuation, moving-target replanning and Hunter speed selection from the actual remaining path." },
        { "ImprovedHunters.RabbitsOnlyOnOrder", "Rabbits only on attack order" },
        { "ImprovedHunters.RabbitsOnlyOnOrderHelp", "Melee units no longer attack rabbits on their own. After an attack order on a rabbit they also attack rabbits nearby until their next order, as ranged units already do." },
        { "ImprovedHunters.ReliableHunterProjectiles", "Reliable Hunter Projectiles" },
        { "ImprovedHunters.ReliableHunterProjectilesHelp", "Retries Vanilla ranged damage for a validated matching Hunter arrow when it stalls, reaches its target or is deleted without resolving the hit." },
        { "ImprovedHunters.ChickenPopulationTitle", "Chickens" },
        { "ImprovedHunters.ChickensPerPlayer", "Chickens per player" },
        { "ImprovedHunters.ChickensPerPlayerHelp", "Number of chickens each player keeps, independent of food, as long as the player owns a granary, bakery or mill. Surplus chickens are removed, also at zero. Only applies while chicken hunting is enabled." },
        { "ImprovedHunters.ChickensPerPlayerValueFormat", "{0} chickens" },
        { "ImprovedHunters.TargetsYieldTitle", "Targets and Meat Yield" },
        { "StartConditions.StartTroopArmiesTitle", "Start-troop armies" },
        { "StartConditions.ExtraStartUnitsTitle", "Additional start units" },
        { Ai, "AI" },
        { Human, "Human" },
        { LegacySomeSettingsWarning, "ERROR: The obsolete mod SomeSettings_Serp is also loaded. Please uninstall SomeSettings_Serp to avoid duplicate or conflicting features." },
        { Limit, "Limit" },
        { Max, "Max" },
        { UnitLimitsTitle, "Unit Limits (Human)" },
        { UnitLimitsHelp, "Only for Human! -1 = unlimited. Allowed range: -1 to 10000. Existing living units count against the limit." },
        { UnitLimitCrusaderDeTweakerWarning, "Crusader DE Tweaker is loaded. Configure unit limits in only one of the two mods; if both define limits, the stricter limit applies." },
        { BuildingsProductionTitle, "Buildings and Production" },
        { CampfirePeasants, "Peasants waiting at the campfire" },
        { CampfirePeasantsHelp, "-1 = unchanged. Allowed range: -1 to 500. Sets the maximum peasants waiting at the campfire." },
        { BuildingLimitsTitle, "Building Limits (Human)" },
        { BuildingLimitsHelp, "Only for Human! -1 = unlimited. Allowed range: -1 to 10000. Variants such as gardens, statues, shrines and ponds are counted together." },
        { BuildingLimitCrusaderDeTweakerWarning, "Crusader DE Tweaker is loaded. Configure building limits in only one of the two mods; if both define limits, the stricter limit applies." },
        { UnitCostsTitle, "Base Costs (Human and AI)" },
        { UnitCostsHelp, "Gold -1 keeps the original cost. No Weapons removes all four European recruitment requirements, including the knight's horse, for human and AI players." },
        { UnitCostsNoWeapons, "No Weapons" },
        { UnitCostsNoWeaponsHelp, "{0}: Removes all four weapon and horse requirements for human and AI recruitment. Uncheck to restore the original requirements." },
        { UnitCostsExtraTitle, "Additional Costs (Human only)" },
        { UnitCostsExtraHelp, "0 = no extra cost. Positive values are charged in addition; negative gold refunds up to the current gold cost. A checked horse reserves one available stable horse for the recruited unit. AI players ignore this table." },
        { UnitHeader, "Unit" },
        { Slot1Header, "Slot 1" },
        { Slot2Header, "Slot 2" },
        { Slot3Header, "Slot 3" },
        { None, "none" },
        { Horse, "Horse" },
        { ResourcesMissing, "Resources missing" },
        { "BuildingCosts.BaseTitle", "Base costs (Human + AI)" },
        { "BuildingCosts.HumanTitle", "Extra costs (Human)" },
        { "BuildingCosts.HumanHelp", "Additional costs apply only to human players. 0 = no extra cost. Resources are charged only for successful construction. Paid extra costs follow the current demolition refund policy. Gold may be negative to grant a construction reward." },
        { "BuildingCosts.HumanCellHelp", "0 = no extra cost; materials: 0 to 100; gold: -10000 to 10000. Negative gold is granted after successful construction." },
        { BuildingCostsTitle, "Building Costs" },
        { BuildingCostsHelp, "-1 = unchanged. Values 0 to 1000 set the native construction cost for that material (Human and AI)." },
        { BuildingHeader, "Building" },
        { Vanilla, "Vanilla" },
        { VanillaNoCosts, "no costs" },
        { StartGoldTitle, "Start Gold" },
        { StartGoodsTitle, "Start Goods" },
        { StartTroopsTitle, "Start Troops" },
        { UnchangedRangeHelp, "-1 = unchanged. Allowed range: -1 to 100000." },
        { NormalCrusade, "Normal/Crusade" },
        { Deathmatch, "Deathmatch" },
        { SetStartGold, "Set start gold (-1 = unchanged)" },
        { SetStartGoldHelp, "Sets the initial amount of gold for each player. -1 means unchanged." },
        { AddStartGold, "Add start gold" },
        { AddStartGoldHelp, "Adds the specified amount of gold to the initial amount for each player." },
        { MultiplyStartTroops, "Multiply Start Troop armies" },
        { StartTroopsMultiplierHelp, "Multiplier: 0 = remove official start troops after 20 seconds, 1 = unchanged, 2 = double. Allowed range: 0 to 100." },
        { StartTroopsMultiplierToolTip, "Multiplier for Start Troop armies. Applied after {DelayedStartTroopCountMilliseconds} ms, currently {DelayedStartTroopCountSeconds} seconds after map start. 0 = remove, 1 = unchanged, 2 = double. Allowed range: 0 to 100." },
        { ExtraStartUnitsHelp, "Extra Start Units: -1 or 0 = no extra units. Allowed range: -1 to 100000." },
        { AlwaysActiveTitle, "Always active (if mod enabled)" },
        { AlwaysActiveHelp, "Minimap dragging follows the mouse cursor directly. Pressing the market keybind while the market is selected returns the menu to the main trade menu. The bulldoze icon changes when the cursor is near enemies." },
        { MarketKeyMainTradeMenuHelp, "Pressing the market keybind while the market is already selected returns the menu to the main trade menu." },
        { AllowMinimapWhilePlacingBuilding, "Allow minimap while placing buildings" },
        { AllowMinimapWhilePlacingBuildingHelp, "When enabled, left-clicking the minimap moves the camera even while a building is selected for placement. This is a per-player setting." },
        { AllowCameraMovementWithModifiers, "Allow camera movement while holding Ctrl or Alt" },
        { AllowCameraMovementWithModifiersHelp, "When enabled, keyboard and edge scrolling continue to move the camera while Ctrl or Alt is held. This is a per-player setting." },
        { HdMarketView, "Use configured market-goods order" },
        { HdMarketViewHelp, "Uses the configured order in the detailed market view. Disable this option to restore the Definitive Edition order. This is a per-player setting." },
        { MarketGoodsOrderTitle, "Market-goods order" },
        { MarketGoodsOrderHelp, "The numbered icons show the circular market order. Use the arrow buttons to swap a good with its previous or next neighbor." },
        { MarketGoodsOrderRestoreHd, "Restore HD order" },
        { MarketGoodsOrderRestoreHdHelp, "Restores only the market-goods order used by Stronghold Crusader HD." },
        { MarketGoodsOrderMovePreviousHelp, "Move {Good} one position earlier in the circular market order." },
        { MarketGoodsOrderMoveNextHelp, "Move {Good} one position later in the circular market order." },
        { MarketGoodsOrderPositionHelp, "Position {Position}: {Good}" },
        { BulldozeTitle, "Building Demolition" },
        { BulldozeHelp, "-1 = unchanged. Refund values are percentages from 0 to 100." },
        { WoodRefund, "Wood refund %" },
        { StoneRefund, "Stone refund %" },
        { IronRefund, "Iron refund %" },
        { PitchRefund, "Pitch refund %" },
        { GoldRefund, "Gold refund %" },
        { VanillaValue50, "Vanilla value: 50%." },
        { KeepStorageContent, "Keep Storage Content" },
        { KeepStorageContentHelp, "When enabled, bulldozing a granary, armory, or stockpile keeps the goods stored inside by adding them back as incoming goods.\nIf Granary was built for free can't credit goods back (happens when building it while no wood is on stock)" },
        { EconomyBuffsTitle, "Economy Bonuses" },
        { LordHealthTitle, "Lord Health" },
        { HealthTitle, "Health" },
        { HealthHelp, "Health multipliers are applied once when an object is created, changes unit type or is loaded. Capturing an object later does not change its maximum health. Safe game limits can reduce the effective multiplier. The map editor is unchanged. New health categories remain inactive in old saves without shared health data." },
        { SoldierHealthTitle, "Soldier health" },
        { SoldierHealthHelp, "Multiplies soldier health, including mobile siege engines, engineers and other military support. Siege towers and their linked structure share one safe multiplier. Lords, animals and decorative people are excluded. 100% adds no extra multiplier." },
        { CivilianHealthTitle, "Civilian health" },
        { CivilianHealthHelp, "Multiplies the health of peasants and functional civilian workers. Animals and passive decorative people are excluded. 100% adds no extra multiplier." },
        { BuildingHealthTitle, "Building health" },
        { BuildingHealthHelp, "Multiplies ordinary building health, including towers and gatehouses. Walls and objects without health are unchanged. Mobile siege towers use the soldier multiplier. Safe game limits can reduce the effective value. 100% adds no extra multiplier." },
        { LordHealthHelp, "Multiplies Lord health when the Lord is initialized or loaded. Human and AI Lords are configured separately; individual AI Lord health differences remain intact. Later capture does not change maximum health. Safe game limits apply. 100% adds no extra multiplier." },
        { MultiplyGoodsGain, "Multiply goods gain" },
        { MultiplyGoodsGainHelp, "Multiplier for gained goods. 1 = unchanged, 2 = double, 3 = triple. Values 1 or lower add nothing." },
        { MultiplyGoodsAsMoney, "Multiply goods as money" },
        { MultiplyGoodsAsMoneyHelp, "Extra gold payouts based on sell value of gained goods. 0 = unchanged, 1 = one sell-value payout, 2 = two payouts." },
        { MarketPriceMultipliersTitle, "Market Prices" },
        { MarketGoodPriceMultipliersHelp, "For each good, the upper slider controls buying and the lower slider controls selling. Each individual factor is multiplied by the corresponding general factor; 1.0x leaves that good unchanged." },
        { MarketGoodPriceMultiplierHelp, "{Good} - {Direction}: {Value}. This individual factor is multiplied by the corresponding general market factor." },
        { MarketBuyPriceMultiplier, "Buy prices" },
        { MarketBuyPriceMultiplierHelp, "Multiplier for all market buy prices. 1.0 = unchanged, 0.0 = free, 5.0 = five times the vanilla price." },
        { MarketSellPriceMultiplier, "Sell prices" },
        { MarketSellPriceMultiplierHelp, "Multiplier for all market sell prices. 1.0 = unchanged, 0.0 = no gold from selling, 5.0 = five times the vanilla price." },
        { MarketPricesAlsoForAI, "Also apply to AI" },
        { MarketPricesAlsoForAIHelp, "When enabled, AI players use the configured market prices for their decisions, purchases, and sales. When disabled, AI players use Vanilla prices. The configured market prices affect the Economy Bonuses setting independently of this option." },
        { RememberAiAivSettings, "Remember AI castle/settings selection" },
        { RememberAiAivSettingsHelp, "When enabled, the last AIV, rotation, and custom lord settings selected for each AI lord are applied automatically when that AI is added to a skirmish lobby." },
        { EnableCtrlSingleMarketTrade, "Ctrl trades one market unit" },
        { EnableCtrlSingleMarketTradeHelp, "Hold Ctrl while buying or selling to trade exactly one unit. Ctrl+Shift uses the normal five-unit amount." },
        { EnableClientFeatures, "Enable local client features" },
        { EnableClientFeaturesHelp, "Enables or disables this mod's local interface and control features only for you." },
        { EnableAllyGoodsAmountModifiers, "Modify ally goods-transfer amounts" },
        { EnableAllyGoodsAmountModifiersHelp, "In the ally goods-transfer panel, hold Shift for 5x or Ctrl for 0.2x the clicked amount. Holding both uses the normal amount." },
        { EnableSingleBuildingPause, "Enable single-building pause" },
        { EnableSingleBuildingPauseHelp, "Hold Ctrl while toggling a production building's pause state to affect only the selected building. Multiplayer actions use Script Extender's tick-aligned Chore transport." },
        { EnableNearestWaterboyTargeting, "Send the nearest water carrier to each fire" },
        { EnableNearestWaterboyTargetingHelp, "Assign each fire to one water carrier from a well or water pot. A strictly closer idle carrier may take over while the assigned carrier is still walking; a carrier already extinguishing keeps the assignment. This option is controlled by the host." },
        { EnableMultiplayerGameSpeedChanges, "Multiplayer game speed and pause controls" },
        { EnableMultiplayerGameSpeedChangesHelp, "Chooses who may change game speed or pause a running multiplayer game. Speed changes use the normal increase/decrease keybinds or the in-game options slider; pause uses the normal pause keybind. Changes are executed for all players through Script Extender's tick-aligned Chore transport. The lobby starting speed remains unchanged and is not saved as the local singleplayer default." },
        { MultiplayerGameSpeedMaximum, "Max." },
        { MultiplayerGameSpeedMaximumHelp, "Limits speed changes during a running multiplayer match with at least two connected human players. A value from 90 to 120 is recommended. Excessive values can cause tick lag and disconnects reported as a poor connection." },
        { MultiplayerTimeControlDisabled, "Disabled" },
        { MultiplayerTimeControlOnlyHost, "Only Host" },
        { MultiplayerTimeControlEveryone, "Everyone" },
        { EnableShiftGameSpeedSteps, "Enable 25-step game-speed keybinds" },
        { EnableShiftGameSpeedStepsHelp, "Press or hold the normal increase/decrease game-speed keybind. The first change is immediate and repeats every 0.25 seconds while held; hold Shift for 25 instead of 5 per step, up to Script Extender's configured maximum. The options slider keeps its 5-step increments. Multiplayer changes use Script Extender's tick-aligned Chore transport." },
        { EnableAiStoneReserveFix, "Preserve stone for pending AI castle buildings" },
        { EnableAiStoneReserveFixHelp, "Preserves stone for the most expensive castle building that has not completed its first build before the AI sells stone." },
        { EnablePlaguePopularityFix, "Plague Popularity Fix" },
        { EnablePlaguePopularityFixHelp, "Applies exactly -1 popularity for each active plague outbreak and removes it once all associated plague clouds have expired naturally or been removed by an apothecary." },
        { EnablePlagueCloudRemovalFix, "Plague Cloud Removal Fix" },
        { EnablePlagueCloudRemovalFixHelp, "Ensures every plague cloud affected by an apothecary treatment enters Vanilla's fade-out phase instead of becoming active again." },
        { EnableStuckApothecaryFix, "Stuck Apothecary Fix" },
        { EnableStuckApothecaryFixHelp, "Completes Vanilla's building-exit transition when an apothecary finds a plague target, preventing it from remaining stuck at the building." },
        { EnablePlagueTargetReservationFix, "Apothecary Target Reservation Fix" },
        { EnablePlagueTargetReservationFixHelp, "Prevents different apothecaries from selecting plague clouds covered by the same expected area treatment." },
        { "BugfixesAndQoL.EnableRallyTerrainSlowdownFix", "Fix Rally Point Terrain Slowdown" },
        { "BugfixesAndQoL.EnableRallyTerrainSlowdownFixHelp", "Units moving to rally points retain Vanilla slowdown in swamps, fords and while climbing. Applies to human and AI units, including loaded games. Independent of Recruits Run to Rally Points; does not add a running bonus." },
        { EnableFearFactorNeutralization, "Disable fear-factor effects on soldiers" },
        { EnableFearFactorNeutralizationHelp, "Fear factor no longer has any effect on soldiers' combat strength." },
        { EnableMonksAlwaysRun, "Monks Always Run" },
        { EnableMonksAlwaysRunHelp, "Lets Monks use the normal troop running decision and running animation instead of their special walking restriction. Applies to both the Fighting Monk and Temple Guard skins." },
        { EnableKnightDismount, "Enable knight mount/dismount buttons" },
        { EnableKnightDismountHelp, "Adds command buttons to mount swordsmen and dismount mounted knights. Multiplayer actions use Script Extender's tick-aligned Chore transport." },
        { AssassinClimbingToggleTooltip, "Toggle global climbing mode" },
        { AssassinClimbingActiveTooltipBody, "Is active" },
        { AssassinClimbingForbiddenTooltipBody, "Is forbidden" },
        { InstantHorse, "Instant Horse" },
        { InstantHorseHelp, "Makes a horse immediately available again after a mounted knight dismounts, instead of requiring the stable to replenish it first." },
        { KnightTransformationGoldCost, "Mount/dismount gold cost" },
        { KnightTransformationGoldCostHelp, "Gold paid per unit when mounting or dismounting. The cost is reserved immediately and refunded if the delayed action is cancelled." },
        { KnightTransformationDelay, "Mount/dismount delay" },
        { KnightTransformationDelayHelp, "Game-time seconds before mounting or dismounting completes. Affected units cannot move during the delay but continue fighting in place." },
        { KnightTransformationTooltipGold, "Gold cost per unit: {0}" },
        { KnightTransformationTooltipDelay, "Delay: {0} seconds" },
        { KnightDismountTooltip, "Dismount" },
        { KnightDismountTooltipBody, "Turns selected mounted knights into swordsmen at the same position." },
        { KnightMountTooltip, "Mount" },
        { KnightMountTooltipBody, "Turns selected swordsmen into mounted knights. Requires available horses in a stable." },
        { EnableQuarryPileRelocation, "Enable quarry pile rotation button" },
        { EnableQuarryPileRelocationHelp, "Adds a button to selected quarries that rotates their linked stone pile clockwise to the next valid position. The existing pile is kept if no valid replacement can be created. Multiplayer actions use Script Extender's tick-aligned Chore transport." },
        { EnableAIQuarryPileTowardsKeep, "Place AI quarry piles towards their Keep" },
        { EnableAIQuarryPileTowardsKeepHelp, "Moves each newly built AI quarry's linked stone pile to the valid Vanilla position nearest to that AI player's Keep. Existing quarries are not changed. Multiplayer actions use Script Extender's tick-aligned Chore transport." },
        { EnableExtraChurchPriests, "Enable extra priests for churches" },
        { EnableExtraChurchPriestsHelp, "When enabled, churches receive two priests and cathedrals receive three priests." },
        { "SomeSettings.PlagueDamageSurfaces", "Plague clouds also damage units standing on:" },
        { "SomeSettings.PlagueDamageWalls", "Walls" },
        { "SomeSettings.PlagueDamageGates", "Gates" },
        { "SomeSettings.PlagueDamageTowers", "Towers" },
        { "SomeSettings.PlagueDamageKeeps", "Keep" },
        { "SomeSettings.PlagueDamageWallsHelp", "Allows plague damage on low and high walls and their stairs. Cloud and unit standing heights must differ by at most 20 native height units. Unit-type immunity, damage and apothecary protection remain unchanged. Off preserves Vanilla exclusions for this category." },
        { "SomeSettings.PlagueDamageGatesHelp", "Allows plague damage on walkable gatehouses. Cloud and unit standing heights must differ by at most 20 native height units. Unit-type immunity, damage and apothecary protection remain unchanged. Off preserves Vanilla exclusions for this category." },
        { "SomeSettings.PlagueDamageTowersHelp", "Allows plague damage on defensive towers. Cloud and unit standing heights must differ by at most 20 native height units. Unit-type immunity, damage and apothecary protection remain unchanged. Off preserves Vanilla exclusions for this category." },
        { "SomeSettings.PlagueDamageKeepsHelp", "Allows plague damage on keep platforms. Cloud and unit standing heights must differ by at most 20 native height units. Unit-type immunity, damage and apothecary protection remain unchanged. Off preserves Vanilla exclusions for this category." },
        { PlagueDurationMultiplier, "Plague cloud duration" },
        { PlagueDurationMultiplierHelp, "Multiplier for the active lifetime of all plague clouds. 1.0x keeps the Vanilla duration; higher values also extend how long clouds can cause damage." },
        { ApothecaryPlagueSearchDistance, "Apothecary plague-search range" },
        { ApothecaryPlagueSearchDistanceHelp, "Maximum Manhattan distance from an apothecary's assigned building to a plague cloud. 30 keeps the Vanilla range." },
        { QuarryPileRelocationTooltip, "Move stone pile" },
        { QuarryPileRelocationTooltipBody, "Moves the linked stone pile clockwise to the next valid position around this quarry." },
        { AiEconomyProtectionTitle, "AI Economy Protection" },
        { PreventAIPause, "Prevent AI building pauses" },
        { PreventAIPauseHelp, "Prevents AI-controlled players from putting their own production buildings to sleep." },
        { PreventEmergencyDemolition, "Prevent AI panic demolition" },
        { PreventEmergencyDemolitionHelp, "Skips the AI emergency resource-recovery demolition block, which can otherwise remove useful buildings under pressure." },
        { PreventHovelDeletion, "Prevent AI hovel deletion" },
        { PreventHovelDeletionHelp, "Blocks direct deletes of living AI-owned hovels while still allowing normal destruction by damage." },
        { AllowAiStablesWithoutAccess, "Allow AI stables in inaccessible areas" },
        { AllowAiStablesWithoutAccessHelp, "AI lords can build and keep stables without a route to the keep." },
        { InaccessibleAIBuildingDemolitionProtection, "Demolition of unreachable AI buildings" },
        { InaccessibleAIBuildingDemolitionProtectionHelp, "Controls only demolitions caused by Vanilla classifying an AI building as unreachable. Vanilla does not intervene. Improved reachability check treats all living own and allied gatehouses and their associated drawbridges as passable regardless of their current state; Vanilla may demolish only if the building is still unreachable. Always prevent blocks every demolition for unreachability. Other demolition reasons remain unchanged." },
        { InaccessibleAIBuildingDemolitionModeVanilla, "Vanilla" },
        { InaccessibleAIBuildingDemolitionModeTemporary, "Improved reachability check" },
        { InaccessibleAIBuildingDemolitionModeAlways, "Always prevent" },
        { AivPlacementComplete, "Complete fit" },
        { AivPlacementPartial, "Partial fit: {FitPercentage}%, sequential score {SequentialBuildScore}" },
        { AivPlacementImpossible, "Does not fit" },
        { AivPlacementNotEvaluable, "Not evaluable: {Reason}" },
        { AivPlacementPreBuildUnsupported, "A prior AI castle was pre-built; its live tile state is not available in the lobby." },
        { AivPlacementHostOnly, "Only the host evaluates AI castle placement." },
        { AivPlacementChecking, "The best AI castle is still being checked." },
        { AivPlacementTimedOut, "The lobby evaluation did not finish. Change the lobby setup to retry." },
        { AivPlacementRotationResults, "Rotations: {Results}" },
        { AivPlacementAutoSelected, "Vanilla automatic choice: this AIV at {Rotation}" },
        { AivPlacementAutoDifferent, "Vanilla automatic choice: another AIV" },
        { AivPlacementAutoUnknown, "Vanilla automatic choice: AIV or rotation cannot be predicted uniquely" },
        { AivPlacementAutoImpossible, "Vanilla automatic choice: no fitting AIV" },
        { AivPlacementHighBuildUnknown, "Moat/drawbridge build rule on high ground is unknown." },
        { AivPlacementHighMoatRisk, "Moat cannot be placed on high ground: {Rotations}." },
        { AivPlacementHighDrawbridgeRisk, "Drawbridge cannot be placed on high ground: {Rotations}." },
        { AivPlacementHighBothRisk, "Moat and drawbridge cannot be placed on high ground: {Rotations}." },
        { AivPlacementPriorKeepRisk, "An earlier Keep may be removed when this AI starts." },
        { AivPlacementPlannedOverlap, "Planned AIV building areas overlap an earlier AI plan." },
        { AivPlacementVanillaFit, "Vanilla fit: {Result}" },
        { AivPlacementPreBuildShort, "cannot be reconstructed exactly after completed castles" },
        { AivPlacementPracticeRotations, "Practice: {Results}" },
        { AivPlacementPracticeEstimateRotations, "Practice (geometric estimate): {Results}" },
        { AivPlacementPracticeUnknown, "Practice: cannot be evaluated" },
        { AivPlacementSoftOverlap, "Planned walls or moats overlap other building areas." },
        { AivPlacementUnknownGeometry, "Castle geometry or starting fit is unknown." },
        { AivPlacementOtherFootprintUnknown, "Another lord's building area is unknown." },
        { AivPlacementMixedZeroAndPositive, "Some possible rotations have no fitting space." }
    };

    public static string Get(string key)
    {
        EnsureLoaded();

        if (loadedTexts.TryGetValue(key, out string localized))
            return localized;

        return EnglishFallbacks.TryGetValue(key, out string fallback) ? fallback : key;
    }

    public static string Get(string key, params object[] replacements)
    {
        string text = Get(key);
        if (replacements == null)
            return text;

        for (int i = 0; i + 1 < replacements.Length; i += 2)
        {
            string name = Convert.ToString(replacements[i]);
            if (string.IsNullOrWhiteSpace(name))
                continue;

            string value = Convert.ToString(replacements[i + 1]);
            text = text.Replace("{" + name + "}", value ?? string.Empty);
        }

        return text;
    }

    internal static string GetActiveLocale()
    {
        string source;
        string rawLanguage;
        string configuredProvider;
        string extenderLanguage;
        return GetCurrentLocale(
            out source,
            out rawLanguage,
            out configuredProvider,
            out extenderLanguage);
    }

    private static void EnsureLoaded()
    {
        string source;
        string rawLanguage;
        string configuredProvider;
        string extenderLanguage;
        string locale = GetCurrentLocale(
            out source,
            out rawLanguage,
            out configuredProvider,
            out extenderLanguage);
        if (loadedTexts != null && string.Equals(loadedLocale, locale, StringComparison.OrdinalIgnoreCase))
            return;

        Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string pluginDirectory = GetPluginDirectory();
        string englishPath = Path.Combine(pluginDirectory, "Locales", DefaultLocale + ".txt");
        string localePath = Path.Combine(pluginDirectory, "Locales", locale + ".txt");
        LoadLocaleFile(texts, englishPath);

        if (!string.Equals(locale, DefaultLocale, StringComparison.OrdinalIgnoreCase))
            LoadLocaleFile(texts, localePath);

        loadedTexts = texts;
        loadedLocale = locale;
        LogLocaleSelection(
            pluginDirectory,
            locale,
            source,
            rawLanguage,
            configuredProvider,
            extenderLanguage,
            englishPath,
            localePath);
    }

    private static void LoadLocaleFile(Dictionary<string, string> target, string path)
    {
        if (!Shared.RuntimeFiles.Exists(path))
            return;

        foreach (string rawLine in Shared.RuntimeFiles.ReadAllLines(path))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                continue;

            int separator = line.IndexOf('=');
            if (separator <= 0)
                continue;

            string key = line.Substring(0, separator).Trim();
            string value = line.Substring(separator + 1).Trim();
            if (key.Length > 0)
                target[key] = value.Replace("\\n", Environment.NewLine);
        }
    }

    private static string GetPluginDirectory()
    {
        try
        {
            string assemblyLocation = Assembly.GetExecutingAssembly().Location;
            if (!string.IsNullOrEmpty(assemblyLocation))
                return Path.GetDirectoryName(assemblyLocation);
        }
        catch
        {
        }

        return AppDomain.CurrentDomain.BaseDirectory;
    }

    private static string GetCurrentLocale(
        out string source,
        out string rawLanguage,
        out string configuredProvider,
        out string extenderLanguage)
    {
        configuredProvider = GetConfiguredLanguageProvider();
        extenderLanguage = GetScriptExtenderLanguage();

        // An explicit Script Extender override remains authoritative. Its "detect"
        // mode reflects the OS culture, however, not the language selected for this game.
        if (!string.IsNullOrWhiteSpace(configuredProvider) &&
            !string.Equals(configuredProvider, "detect", StringComparison.OrdinalIgnoreCase))
        {
            source = "script-extender override";
            rawLanguage = configuredProvider;
            return NormalizeLocale(configuredProvider);
        }

        string steamLanguage;
        string steamSource;
        if (TryGetSteamGameLanguage(out steamLanguage, out steamSource))
        {
            source = steamSource;
            rawLanguage = steamLanguage;
            return NormalizeLocale(steamLanguage);
        }

        source = "script-extender fallback";
        rawLanguage = extenderLanguage;
        return string.IsNullOrWhiteSpace(extenderLanguage)
            ? DefaultLocale
            : NormalizeLocale(extenderLanguage);
    }

    private static string GetConfiguredLanguageProvider()
    {
        try
        {
            SHCDESE.BepInEx.Bootstrap.Plugin plugin = SHCDESE.BepInEx.Bootstrap.Plugin.Instance;
            // Startup destroys the Unity component, but its managed configuration remains
            // process-rooted. Unity's overloaded null check would discard an explicit override.
            if (!ReferenceEquals(plugin, null) && plugin.LanguageProvider != null)
                return plugin.LanguageProvider.Value;
        }
        catch
        {
        }

        return string.Empty;
    }

    private static string GetScriptExtenderLanguage()
    {
        try
        {
            return GameAssetManagerAPI.Instance.CurrentLanguage ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool TryGetSteamGameLanguage(out string language, out string source)
    {
        if (!string.IsNullOrWhiteSpace(cachedSteamLanguage))
        {
            language = cachedSteamLanguage;
            source = cachedSteamLanguageSource;
            return true;
        }

        if (TryGetSteamRuntimeLanguage(out language))
        {
            cachedSteamLanguage = language;
            cachedSteamLanguageSource = "Steam runtime";
            source = cachedSteamLanguageSource;
            return true;
        }

        if (TryGetSteamManifestLanguage(out language))
        {
            cachedSteamLanguage = language;
            cachedSteamLanguageSource = "Steam app manifest";
            source = cachedSteamLanguageSource;
            return true;
        }

        language = string.Empty;
        source = string.Empty;
        return false;
    }

    private static bool TryGetSteamRuntimeLanguage(out string language)
    {
        language = string.Empty;

        try
        {
            Type steamAppsType = Type.GetType(
                "Steamworks.SteamApps, com.rlabrecque.steamworks.net",
                throwOnError: false);
            MethodInfo getLanguage = steamAppsType?.GetMethod(
                "GetCurrentGameLanguage",
                BindingFlags.Public | BindingFlags.Static);
            language = getLanguage?.Invoke(null, null) as string;
            return !string.IsNullOrWhiteSpace(language);
        }
        catch
        {
            // Steam may not be initialized yet while BepInEx loads plugins.
            language = string.Empty;
            return false;
        }
    }

    private static bool TryGetSteamManifestLanguage(out string language)
    {
        language = string.Empty;

        try
        {
            string directory = Shared.RuntimeFiles.FullPath(BepInEx.Paths.GameRootPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            while (!string.IsNullOrEmpty(directory) &&
                   !string.Equals(Path.GetFileName(directory), "common", StringComparison.OrdinalIgnoreCase))
            {
                directory = Path.GetDirectoryName(directory);
            }

            string steamApps = string.IsNullOrEmpty(directory) ? null : Path.GetDirectoryName(directory);
            if (string.IsNullOrEmpty(steamApps))
                return false;

            string manifestPath = Path.Combine(
                steamApps,
                "appmanifest_" + SteamAppId + ".acf");
            if (!Shared.RuntimeFiles.Exists(manifestPath))
                return false;

            string[] lines = Shared.RuntimeFiles.ReadAllLines(manifestPath);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!string.Equals(lines[i].Trim(), "\"UserConfig\"", StringComparison.OrdinalIgnoreCase))
                    continue;

                for (int j = i + 1; j < lines.Length; j++)
                {
                    string line = lines[j].Trim();
                    if (line == "}")
                        break;

                    string[] parts = line.Split('"');
                    if (parts.Length >= 4 &&
                        string.Equals(parts[1], "language", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(parts[3]))
                    {
                        language = parts[3];
                        return true;
                    }
                }
            }
        }
        catch
        {
        }

        return false;
    }

    private static void LogLocaleSelection(
        string pluginDirectory,
        string locale,
        string source,
        string rawLanguage,
        string configuredProvider,
        string extenderLanguage,
        string englishPath,
        string localePath)
    {
        if (!routineLoggingEnabled || !Shared.DebugLogHelper.DiagnosticsEnabled)
            return;

        try
        {
            if (localizationLog == null)
                localizationLog = BepInEx.Logging.Logger.CreateLogSource("Serp Localization");

            Shared.DebugLogHelper.LogDebug(localizationLog, () =>
                $"Locale selected: locale={locale}, " +
                $"source={source}, rawLanguage={rawLanguage}, configuredProvider={configuredProvider}, " +
                $"scriptExtenderLanguage={extenderLanguage}, pluginDirectory={pluginDirectory}, " +
                $"englishFileExists={Shared.RuntimeFiles.Exists(englishPath)}, " +
                $"localeFileExists={Shared.RuntimeFiles.Exists(localePath)}.");
        }
        catch
        {
        }
    }

    private static string NormalizeLocale(string locale)
    {
        locale = locale.Trim().Replace('_', '-');
        string mappedLocale;
        if (SteamLanguageLocales.TryGetValue(locale, out mappedLocale))
            return mappedLocale;

        if (locale.Length == 4 && locale.IndexOf('-') < 0)
            return locale.Substring(0, 2).ToLowerInvariant() + "-" + locale.Substring(2, 2).ToUpperInvariant();

        int separator = locale.IndexOf('-');
        if (separator == 2 && locale.Length == 5)
            return locale.Substring(0, 2).ToLowerInvariant() + "-" + locale.Substring(3, 2).ToUpperInvariant();

        return locale;
    }
}
