using APIShared.GameModes;
using APIShared.ModSettings;
using MessagePack;
using APIShared;
using BugfixesAndQoL;
using Pathfinding;
using ExtraFeatures;
using SerpsModsHost;
using Shared;
using SHCDESE.API;
using SHCDESE.API.Components.ModManager;
using SHCDESE.API.Components.Network;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.MapLoader;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;

internal static class Program
{
    private const int RemoteSentinel = 900001;
    private const int TrailSentinel = 900002;
    private const int AuthoritativeTrailSentinel = 900003;

    internal static string PresetFixtureInstallRoot;

    private static void TestSettingsOpacity()
    {
        GameNetworkAPI.LocalHost = true;
        GameNetworkAPI.Networked = true;
        GameNetworkAPI.MultiplayerGame = true;
        string assembly = Path.Combine(PresetFixtureInstallRoot, "Opacity.dll");
        var settings = new ActivationViewModel();
        settings.PreparePresets(null, assembly, "Opacity");
        settings.ActivatePresets();
        var changes = new List<string>();
        settings.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        settings.HostSettingsEnabled = false;
        Check(settings.HostSettingsOpacity == 0.65f && settings.ClientSettingsOpacity == 1f,
            "host switch did not dim only host settings");
        settings.ClientSettingsEnabled = false;
        Check(settings.ClientSettingsOpacity == 0.65f && settings.CanEditHostSettings && settings.CanEditClientSettings,
            "opacity introduced an editing lock");
        Check(settings.CanToggleHostSettings && settings.CanToggleClientSettings && settings.CanChangePreset && settings.CanResetSettings,
            "inactive settings blocked activation or preset actions");
        Check(changes.Contains(nameof(settings.HostSettingsOpacity)) && changes.Contains(nameof(settings.ClientSettingsOpacity)),
            "switches did not notify opacity bindings in an unchanged role");
        settings.HostNumber = 73;
        settings.ClientNumber = 84;
        settings.HostSettingsEnabled = true;
        settings.ClientSettingsEnabled = true;
        Check(settings.HostSettingsOpacity == 1f && settings.ClientSettingsOpacity == 1f &&
            settings.HostNumber == 73 && settings.ClientNumber == 84, "inactive edits were not retained on reactivation");
        var snapshot = settings.System_CreateCurrentWorkingSnapshot();
        snapshot[nameof(settings.EnableMod)] = MessagePackSerializer.Serialize(false);
        snapshot[nameof(settings.EnableClientFeatures)] = MessagePackSerializer.Serialize(false);
        changes.Clear();
        settings.System_ApplyWorkingSnapshot(snapshot);
        Check(settings.HostSettingsOpacity == 0.65f && settings.ClientSettingsOpacity == 0.65f &&
            changes.Contains(nameof(settings.HostSettingsOpacity)) && changes.Contains(nameof(settings.ClientSettingsOpacity)),
            "working snapshot did not refresh opacity");
        changes.Clear();
        settings.System_LoadModDefaults();
        Check(settings.HostSettingsOpacity == 1f && settings.ClientSettingsOpacity == 1f &&
            changes.Contains(nameof(settings.HostSettingsOpacity)) && changes.Contains(nameof(settings.ClientSettingsOpacity)),
            "reset did not refresh opacity");
        settings.System_EnterMissionPreset(snapshot, "Trail", false);
        Check(settings.HostSettingsOpacity == 0.65f && !settings.CanEditHostSettings && settings.CanEditClientSettings,
            "mission opacity changed read-only policy");
        settings.System_ExitMissionPreset();
        Check(settings.HostSettingsOpacity == 1f && settings.ClientSettingsOpacity == 1f,
            "mission exit did not restore opacity");
        GameNetworkAPI.LocalHost = false;
        settings.System_RefreshSettingsAccess();
        int localHostValue = settings.HostNumber;
        settings.HostSettingsEnabled = false;
        settings.HostNumber = 99;
        Check(settings.HostSettingsOpacity == 1f && settings.HostNumber == localHostValue && !settings.CanToggleHostSettings,
            "client was permitted to change host state");
        changes.Clear();
        GameXAMLManagerAPI.Instance.ApplyNetworkSync(settings, () => settings.EnableMod = false);
        Check(settings.HostSettingsOpacity == 0.65f && changes.Contains(nameof(settings.HostSettingsOpacity)) &&
            !settings.CanEditHostSettings, "incoming host activation did not refresh client presentation");
        settings.ClientSettingsEnabled = false;
        settings.ClientNumber = 91;
        Check(settings.ClientSettingsOpacity == 0.65f && settings.ClientNumber == 91 && settings.CanEditClientSettings,
            "host switch or client opacity blocked personal edits");
        var withoutSwitches = new HostOnlyViewModel();
        withoutSwitches.PreparePresets(null, Path.Combine(PresetFixtureInstallRoot, "OpacityNoSwitch.dll"), "OpacityNoSwitch");
        Check(withoutSwitches.HostSettingsOpacity == 1f && withoutSwitches.ClientSettingsOpacity == 1f,
            "missing activation switches dimmed the content");
        GameNetworkAPI.LocalHost = true;
        GameNetworkAPI.Networked = false;
        GameNetworkAPI.MultiplayerGame = false;
    }

    private static int Main(string[] args)
    {
        APIShared.Localization.UiText.Configure(() => "en-US");
        // Ordinary preset fixtures use the shared short work root. Long-path boundaries are
        // exercised separately; sandbox temp prefixes must not accidentally choose those cases.
        string documentsRoot = TestWorkDirectory.New("host-client");
        PresetFixtureInstallRoot = Path.Combine(documentsRoot, "installation");
        Directory.CreateDirectory(PresetFixtureInstallRoot);
        PersonalSettingsPaths.TestDocumentsDirectory = assembly =>
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return Path.Combine(documentsRoot, BitConverter.ToString(sha.ComputeHash(
                    System.Text.Encoding.UTF8.GetBytes(Path.GetDirectoryName(assembly)))).Replace("-", "").Substring(0, 12));
        };
        try
        {
            if (args != null && args.Length == 1 && args[0] == "save-contracts")
            {
                TestGatehouseAutomationSaveState();
                TestBoundedSaveStateDeserialization();
                TestPlagueFlagDiseaseRegistry();
                TestAIDefenseRebuildSaveState();
                Console.WriteLine("PASS ExtraFeatures gate, plague and defense save contracts");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "ai-hunter-prey")
            {
                AIHunterPreyPresetTests.Run();
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "personal-storage")
            {
                TestSteamInviteBlacklistStore();
                Console.WriteLine("PASS: existing blacklist persistence, validation, limits and explicit invalid-data recovery.");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "gameplay-gate")
            {
                TestGameplayGateSourceIntegration();
                Console.WriteLine("PASS: gameplay gate source integration and direct-editor HUD bootstrap.");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "spectator-modes")
            {
                TestGameplayFeatureModePolicy("Spectator_Serp");
                Console.WriteLine("PASS: Spectator statistics and gameplay-action permissions across mission modes, saves and restarts.");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "auto-send-settings")
            {
                AutoSendSettingsPresetTests.Run();
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "peace-proximity")
            {
                PeaceTimeProximityPresetTests.Run();
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "spectator-migration")
            {
                TestSurrenderAndStatisticsSettingAndPolicy();
                TestMultiplayerLobbyReturnPolicy();
                Console.WriteLine("PASS: retained surrender preference, host authority, packet contracts and lobby policy.");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "hud-chore-routes")
            {
                TestBugfixesChoreSender();
                TestSiegeAmmoRestockPolicyAndPacket();
                Console.WriteLine("PASS: HUD Chore route contracts, siege ammunition policy and maximum wire frame.");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "plague-height") { PlagueHeightPresetTests.Run(); return 0; }
            if (args != null && args.Length == 1 && args[0] == "castle-rotation")
            {
                TestCastleSpawnContentPolicy();
                TestCastleRotationPresets();
                TestBuildPreviewLocalIntegration();
                TestSnapshotCompletionHook();
                TestFreeCastleProtocol();
                Console.WriteLine("PASS: CastlePlanner rotation defaults, host rights, legacy presets, persistence, snapshots, content policy and protocol.");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "preview-identity")
            {
                TestPreviewIdentityFailureKinds();
                Console.WriteLine("PASS: preview identity availability, final mapping and conflict classification.");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "ai-sell-threshold") { AiSellThresholdPresetTests.Run(); return 0; }
            if (args != null && args.Length == 1 && args[0] == "lord-teleport") { LordReturnTeleportPresetTests.Run(); return 0; }
            if (args != null && args.Length == 1 && args[0] == "trapped-unit-rescue") { TrappedUnitRescuePresetTests.Run(); return 0; }
            if (args != null && args.Length == 1 && args[0] == "pitch-stairs") { PitchStairsPresetTests.Run(); return 0; }
            if (args != null && args.Length == 1 && args[0] == "crenel-owners") { CrenelOwnerPresetTests.Run(); return 0; }
            if (args != null && args.Length == 1 && args[0] == "settings-opacity")
            {
                TestSettingsOpacity();
                Console.WriteLine("PASS: settings opacity, activation notifications, editable values, snapshots and host/client authority.");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "random-events-chat")
            {
                RandomEventsChatPresetTests.Run();
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "extreme-powers-presets")
            {
                ExtremePowersPresetTests.Run();
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "resync-kick")
            {
                TestResyncHostKickPolicy();
                Console.WriteLine("PASS: resync kick selection and stale confirmation rejection.");
                return 0;
            }
            if (args != null && args.Length == 1 && args[0] == "preset-storage")
            {
                TestLobbySettingsRouting();
                TestPresetRegistrationWithoutExtenderPersistence();
                TestSharedPerPlayerLobbyConvergence();
                TestPersonalBundledExternalPresetSaveLoad();
                TestPresetLocalRoundTrip();
                TestDoNotPersistPresetExclusion();
                DynamicPresetTests.Run();
                Console.WriteLine("PASS: Documents storage, pre-binding registration, presets, authority and external configuration providers.");
                return 0;
            }

            if (args != null && args.Length == 1 && args[0] == "dynamic-presets") { DynamicPresetTests.Run(); return 0; }

            if (args != null && args.Length == 1 &&
                string.Equals(args[0], "fear-factor-preset", StringComparison.OrdinalIgnoreCase))
            {
                FearFactorPresetTests.Run();
            AssassinCapturedGatePresetTests.Run();
            EnemyGateRoutingPresetTests.Run();
                return 0;
            }

            if (args != null && args.Length == 1 &&
                string.Equals(args[0], "preset-source", StringComparison.OrdinalIgnoreCase))
            {
                TestPersonalBundledExternalPresetSaveLoad();
                Console.WriteLine("PASS: editable mission preset source status and normal-state isolation.");
                return 0;
            }

            if (args != null && args.Length == 1 &&
                string.Equals(args[0], "market-good-prices", StringComparison.OrdinalIgnoreCase))
            {
                TestMarketGoodPriceDefinition();
                Console.WriteLine("PASS: current market-good price mapping and multiplier contract.");
                return 0;
            }

            if (args != null && args.Length == 1 &&
                string.Equals(args[0], "market-goods-order", StringComparison.OrdinalIgnoreCase))
            {
                TestMarketGoodsOrderDefinition();
                TestArrayPerPlayerSetting();
                Console.WriteLine("PASS: market-goods order, unavailable neighbors and per-player snapshots.");
                return 0;
            }

            if (args != null && args.Length == 1 &&
                string.Equals(args[0], "temporary-gate-blockage", StringComparison.OrdinalIgnoreCase))
            {
                TestTemporaryGateBlockagePolicy();
                Console.WriteLine("PASS: current TemporaryGateBlockagePolicy contract.");
                return 0;
            }

            if (args != null && args.Length == 1 && args[0] == "kill-reward")
            {
                TestNoKillRewardHostSettings();
                Console.WriteLine("PASS: ExtraFeatures victory-loot host classifications, XAML and permanent-hook integration.");
                return 0;
            }

            PeaceTimeProximityPresetTests.Run();
            TrappedUnitRescuePresetTests.Run();
            PitchStairsPresetTests.Run();
            CrenelOwnerPresetTests.Run();
            FearFactorPresetTests.Run();
            AssassinCapturedGatePresetTests.Run();
            EnemyGateRoutingPresetTests.Run();
            TestLobbySettingsRouting();
            TestPresetRegistrationWithoutExtenderPersistence();
            TestSharedPerPlayerLobbyConvergence();
            TestSyncPerPlayerWorkspaceContracts();
            TestSharedLobbyLifecycle();
            TestSharedGameplaySessionLifecycle();
            TestFailedRegistrationStopsPerPlayerCoordinator();
            TestThrowingRegistrationStopsPerPlayerCoordinator();
            TestModSettingsHorizontalFocusScrollGuardRegistration();
            TestGameModeHelper();
            TestGameplayFeatureModePolicy();
            TestStartConditionsMapSessionState();
            TestStartGoldPolicy();
            TestP2aMigrationContracts();
            TestNoKillRewardHostSettings();
            TestGameplayGateSourceIntegration();
            TestLocalPerPlayerSetting();
            AutoSendSettingsPresetTests.Run();
            TestShiftRepairAllBuildingsPolicy();
            TestMarketGoodsOrderDefinition();
            TestResyncHostKickPolicy();
            TestAbruptHostMigrationPolicy();
            TestSelectedUnitHealthSummary();
            TestSurrenderAndStatisticsSettingAndPolicy();
            TestMultiplayerLobbyReturnPolicy();
            TestSteamLobbyInvitePolicy();
            TestSteamInviteBlacklistStore();
            TestMarketGoodPriceDefinition();
            TestAIMarketVanillaPricePolicy();
            TestEnemyProximityPolicy();
            TestAssassinClimbCancellationPolicy();
            TestAssassinClimbCostPolicy();
            TestAssassinCombatResumePolicy();
            TestAssassinCombatResumeNativeDefinition();
            TestTroopActionButtonLayoutPolicy();
            TestQuarryPileTargetSelectionPolicy();
            TestQuarryPileVanillaGroupPolicy();
            TestQuarryPileRotationReceipt();
            TestTemporaryGateBlockagePolicy();
            TestGatehouseAutomationSaveState();
            TestBoundedSaveStateDeserialization();
            TestPlagueFlagDiseaseRegistry();
            TestAIDefenseRebuildSaveState();
            TestAIMarketNativeResolution();
            TestAiStoneReserveNativeResolution();
            TestAiStoneReservePolicy();
            TestMultiplayerGameSpeedPolicyAndPacket();
            TestBugfixesChoreSender();
            TestExtraFeaturesChoreSenderAndApiWiring();
            TestSiegeAmmoRestockPolicyAndPacket();
            TestMarketTradeIntegration();
            TestGameSpeedRepeatScheduler();
            TestArrayPerPlayerSetting();
            TestMarketOrderPresetRoundTrip();
            TestPresetLocalRoundTrip();
            TestBuildPreviewLocalIntegration();
            TestDoNotPersistPresetExclusion();
            TestPersonalBundledExternalPresetSaveLoad();
            TestCastlePlannerBlueprintHudPolicies();
            TestCastleSpawnContentPolicy();
            TestCastleRotationPresets();
            TestSnapshotCompletionHook();
            RandomEventsChatPresetTests.Run();
            ExtremePowersPresetTests.Run();
            TestFreeCastleProtocol();
            TestModSettingsSearchPolicy();
            TestSettingsOpacity();
            TestUnitGoldCostSnapshot();
            TestSharedModSettingsSearchMatcher();

            string pluginPath = Path.Combine(PresetFixtureInstallRoot, "TestPlugin.dll");
            string settingsPath = new PersonalSettingsPaths(Path.Combine(PresetFixtureInstallRoot, "TestPlugin.dll"), "Tests.HostClientTest").SettingsFile;
            if (File.Exists(settingsPath))
                File.Delete(settingsPath);

            GameNetworkAPI.LocalHost = true;
            GameNetworkAPI.Networked = true;
            GameNetworkAPI.MultiplayerGame = true;
            var vm = new MixedViewModel();
            vm.PreparePresets(null, pluginPath, "HostClientTest");
            vm.ActivatePresets();
            vm.HostValue = 111;
            vm.ClientValue = 211;
            vm.LocalValue = 311;
            vm.HostValue = 122;
            vm.ClientValue = 222;
            vm.LocalValue = 322;

            AssertState(vm, host: true, mission: false, editable: false, true, true, true, "host normal");
            Check(vm.ActionsScopeNoticeVisibility == Noesis.Visibility.Visible, "mixed mod omitted the action-scope notice");
            Check(vm.ActionsScopeNoticeText.Contains("host settings"), "host received the client-only action-scope text");

            GameNetworkAPI.LocalHost = false;
            vm.System_RefreshSettingsAccess();
            AssertState(vm, host: false, mission: false, editable: false, false, true, true, "client normal");
            Check(vm.ActionsScopeNoticeText.Contains("only your local client settings"), "client received the host action-scope text");
            GameNetworkAPI.ThrowOnRoleQuery = true;
            vm.System_RefreshSettingsAccess();
            Check(!vm.IsLocalSettingsHost && !vm.CanEditHostSettings, "failed role query unlocked the client");
            GameNetworkAPI.ThrowOnRoleQuery = false;

            DateTime accessMarker = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(settingsPath, accessMarker);
            accessMarker = File.GetLastWriteTimeUtc(settingsPath);
            GameNetworkAPI.LocalHost = true;
            vm.System_RefreshSettingsAccess();
            Check(File.GetLastWriteTimeUtc(settingsPath) == accessMarker,
                "role/access notifications rewrote the msgpack file");
            GameNetworkAPI.LocalHost = false;
            vm.System_RefreshSettingsAccess();
            Check(File.GetLastWriteTimeUtc(settingsPath) == accessMarker,
                "restoring the client role rewrote the msgpack file");

            byte[] beforeReceive = File.ReadAllBytes(settingsPath);
            GameXAMLManagerAPI.Instance.ApplyNetworkSync(vm, () => vm.HostValue = RemoteSentinel);
            byte[] afterReceive = File.ReadAllBytes(settingsPath);
            Check(beforeReceive.SequenceEqual(afterReceive), "incoming host sync wrote the msgpack file");
            Check(vm.HostValue == RemoteSentinel, "authorised incoming host sync was rejected");

            int revertNotifications = 0;
            int dependentRevertNotifications = 0;
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(vm.HostValue))
                    revertNotifications++;
                if (args.PropertyName == nameof(vm.HostValueText))
                    dependentRevertNotifications++;
            };
            byte[] beforeRejectedEdit = File.ReadAllBytes(settingsPath);
            vm.HostValue = RemoteSentinel + 1;
            Check(vm.HostValue == RemoteSentinel, "client mutated a host-only backing field");
            Check(revertNotifications == 1, "rejected client edit did not raise exactly one revert notification");
            Check(dependentRevertNotifications == 1, "rejected client edit did not revert its editable proxy property");
            Check(beforeRejectedEdit.SequenceEqual(File.ReadAllBytes(settingsPath)), "revert notification wrote the msgpack file");
            AssertNoSentinel(settingsPath, RemoteSentinel + 1);
            AssertStoredHostValue(settingsPath, 122);
            GameXAMLManagerAPI.Instance.ApplyNetworkSync(vm, () => vm.HostValue = RemoteSentinel);

            vm.ClientValue = 233;
            vm.LocalValue = 333;
            Check(vm.ClientValue == 233, "client could not mutate its per-player setting");
            Check(vm.LocalValue == 333, "client could not mutate its preset-local setting");
            AssertNoSentinel(settingsPath, RemoteSentinel);
            AssertStoredHostValue(settingsPath, 122);

            vm.System_EnterMissionPreset(
                new Dictionary<string, byte[]> { [nameof(vm.HostValue)] = MessagePackSerializer.Serialize(TrailSentinel) },
                "Trail",
                editable: false);
            AssertState(vm, host: false, mission: true, editable: false, false, false, false, "client read-only Trail");
            vm.EphemeralChoice = true;
            Check(vm.EphemeralChoice && !vm.System_CreateCurrentWorkingSnapshot().ContainsKey(nameof(vm.EphemeralChoice)),
                "non-persistent personal option was locked or entered a stored snapshot");
            int ownPersonalHost = vm.PersonalHostValue;
            vm.PersonalHostValue = 909;
            Check(vm.PersonalHostValue == ownPersonalHost, "client edited a mission-independent host property");
            GameXAMLManagerAPI.Instance.ApplyNetworkSync(vm, () => vm.PersonalHostValue = 919);
            Check(vm.PersonalHostValue == 919, "authenticated independent host sync failed");
            AssertNoSentinel(settingsPath, 919);
            AssertNoSentinel(settingsPath, TrailSentinel);
            byte[] beforeTrailReceive = File.ReadAllBytes(settingsPath);
            GameXAMLManagerAPI.Instance.ApplyNetworkSync(
                vm,
                () => vm.HostValue = AuthoritativeTrailSentinel);
            Check(vm.HostValue == AuthoritativeTrailSentinel,
                "authorised host sync was rejected while the client had read-only Trail selected");
            Check(beforeTrailReceive.SequenceEqual(File.ReadAllBytes(settingsPath)),
                "authorised Trail host sync wrote the local msgpack file");
            AssertNoSentinel(settingsPath, AuthoritativeTrailSentinel);
            vm.HostValue = AuthoritativeTrailSentinel + 1;
            Check(vm.HostValue == AuthoritativeTrailSentinel,
                "client locally mutated a host-only value while read-only Trail was selected");
            vm.SelectedPreset = 1;
            Check(vm.HostValue == AuthoritativeTrailSentinel,
                "read-only Trail selection changed the authoritative host property");
            Check(vm.ClientValue == 233 && vm.LocalValue == 333,
                "read-only Trail selection changed personal settings");
            vm.SelectedPreset = 0;
            Check(vm.HostValue == AuthoritativeTrailSentinel && vm.ClientValue == 233 && vm.LocalValue == 333,
                "read-only Trail allowed switching to normal working settings");
            vm.SelectedPreset = 2;
            Check(vm.HostValue == AuthoritativeTrailSentinel && vm.ClientValue == 233 && vm.LocalValue == 333,
                "restoring the Trail preset lost authoritative host state or changed personal client settings");
            vm.ClientValue = 244;
            vm.LocalValue = 344;
            Check(vm.ClientValue == 244 && vm.LocalValue == 344,
                "read-only Trail rejected personal setting edits");
            AssertNoSentinel(settingsPath, TrailSentinel);
            AssertStoredHostValue(settingsPath, 122);

            vm.System_RefreshSettingsAccess();
            Check(vm.IsMissionPresetActive && !vm.CanEditHostSettings, "role refresh removed the Trail/client lock");
            vm.System_ExitMissionPreset();
            Check(!vm.IsMissionPresetActive && !vm.CanEditHostSettings, "Trail exit removed the multiplayer client lock");

            GameXAMLManagerAPI.Instance.ApplyNetworkSync(vm, () => vm.HostValue = RemoteSentinel + 2);
            vm.SelectedPreset = 1;
            Check(vm.HostValue == RemoteSentinel + 2, "client preset changed a host property");
            Check(vm.ClientValue == 244, "normal working client value reverted the personal mission edit");
            Check(vm.LocalValue == 344, "normal working local value reverted the personal mission edit");

            var compound = new CompoundViewModel();
            int originalMinimum = compound.Minimum;
            int originalMaximum = compound.Maximum;
            compound.Minimum = originalMaximum + 5;
            Check(compound.Minimum == originalMinimum && compound.Maximum == originalMaximum,
                "rejected compound setter mutated part of its min/max state");
            GameXAMLManagerAPI.Instance.ApplyNetworkSync(compound, () => compound.Minimum = originalMaximum + 5);
            Check(compound.Minimum == originalMaximum + 5 && compound.Maximum == originalMaximum + 5,
                "authorised compound setter did not apply its complete min/max state");

            var table = new NestedTableViewModel();
            int originalCell = table.Row.Value;
            string originalSerialized = table.Serialized;
            table.Row.ValueText = (originalCell + 1).ToString();
            Check(table.Row.Value == originalCell && table.Serialized == originalSerialized,
                "rejected table edit mutated a row before owner authorisation");
            GameXAMLManagerAPI.Instance.ApplyNetworkSync(table, () => table.Serialized = "42");
            Check(table.Row.Value == 42 && table.Serialized == "42",
                "authorised table update did not apply row and owner state atomically");

            GameNetworkAPI.LocalHost = true;
            vm.System_RefreshSettingsAccess();
            vm.System_EnterMissionPreset(
                new Dictionary<string, byte[]> { [nameof(vm.HostValue)] = MessagePackSerializer.Serialize(TrailSentinel) },
                "Trail",
                editable: false);
            AssertState(vm, host: true, mission: true, editable: false, false, false, false, "host read-only Trail");
            vm.PersonalHostValue = 929;
            Check(vm.PersonalHostValue == 929 && ReadInt(MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(File.ReadAllBytes(settingsPath)), nameof(vm.PersonalHostValue)) == 929,
                "locked mission did not personally persist the independent host setting");
            vm.SelectedPreset = 0;
            Check(vm.IsMissionPresetActive && !vm.CanEditHostSettings && vm.HostValue == TrailSentinel,
                "read-only Trail allowed switching to normal working settings");
            vm.System_ExitMissionPreset();
            vm.System_EnterMissionPreset(
                new Dictionary<string, byte[]> { [nameof(vm.HostValue)] = MessagePackSerializer.Serialize(TrailSentinel) },
                "Trail",
                editable: true);
            AssertState(vm, host: true, mission: true, editable: true, true, true, true, "host editable Trail");

            GameNetworkAPI.LocalHost = false;
            vm.System_RefreshSettingsAccess();
            AssertState(vm, host: false, mission: true, editable: true, false, true, true, "client editable Trail");

            GameNetworkAPI.MultiplayerGame = false;
            GameNetworkAPI.Networked = true;
            GameNetworkAPI.LocalHost = true;
            var singleplayer = new MixedViewModel();
            string singleplayerPath = new PersonalSettingsPaths(Path.Combine(PresetFixtureInstallRoot, "TestPlugin.dll"), "Tests.SingleplayerTrailTest").SettingsFile;
            if (File.Exists(singleplayerPath))
                File.Delete(singleplayerPath);
            singleplayer.PreparePresets(
                null,
                Path.Combine(PresetFixtureInstallRoot, "SingleplayerTrailTest.dll"),
                "SingleplayerTrailTest");
            singleplayer.ActivatePresets();

            GameNetworkAPI.LocalHost = false;
            singleplayer.System_RefreshSettingsAccess();
            Check(!singleplayer.IsLocalSettingsHost && !singleplayer.CanEditHostSettings,
                "singleplayer game-mode detection overrode the Extender authority result");
            GameNetworkAPI.LocalHost = true;
            singleplayer.System_RefreshSettingsAccess();

            singleplayer.HostValue = 511;
            singleplayer.System_EnterMissionPreset(
                new Dictionary<string, byte[]> { [nameof(singleplayer.HostValue)] = MessagePackSerializer.Serialize(TrailSentinel) },
                "Trail",
                editable: false);
            AssertState(singleplayer, host: true, mission: true, editable: false, false, false, false, "singleplayer Trail selected");
            Check(singleplayer.HostReadOnlyNoticeVisibility == Noesis.Visibility.Collapsed,
                "singleplayer displayed the multiplayer host-read-only notice");
            Check(singleplayer.ActionsScopeNoticeVisibility == Noesis.Visibility.Collapsed,
                "singleplayer displayed the multiplayer preset-scope notice");
            singleplayer.HostValue = TrailSentinel + 1;
            Check(singleplayer.HostValue == TrailSentinel,
                "read-only Trail preset accepted a direct host-setting edit");

            singleplayer.SelectedPreset = 0;
            Check(singleplayer.IsMissionPresetActive && !singleplayer.CanEditHostSettings,
                "singleplayer read-only Trail allowed switching to normal working settings");
            singleplayer.HostValue = 522;
            Check(singleplayer.HostValue == TrailSentinel,
                "singleplayer read-only Trail accepted an edit after a selection attempt");
            singleplayer.System_ExitMissionPreset();
            Check(singleplayer.CanEditHostSettings && singleplayer.HostValue == 511,
                "leaving the singleplayer Trail did not restore normal working settings");

            GameNetworkAPI.MultiplayerGame = true;

            var activation = new ActivationViewModel();
            activation.PreparePresets(null, Path.Combine(PresetFixtureInstallRoot, "Activation.dll"), "ActivationTest");
            GameNetworkAPI.LocalHost = true;
            activation.System_RefreshSettingsAccess();
            Check(activation.HasHostSettingsActivation && activation.HasClientSettingsActivation,
                "shared activation bindings did not detect both setting scopes");
            Check(activation.ClientSettingsActivationVisibility == Noesis.Visibility.Visible,
                "client activation remained hidden despite a persisted activation setting");
            Check(activation.CanToggleHostSettings && activation.CanToggleClientSettings,
                "shared activation bindings were unexpectedly locked for the host");
            activation.HostSettingsEnabled = false;
            activation.ClientSettingsEnabled = false;
            Check(!activation.EnableMod && !activation.EnableClientFeatures,
                "shared activation bindings did not update the scope properties");
            GameNetworkAPI.LocalHost = false;
            activation.System_RefreshSettingsAccess();
            Check(!activation.CanToggleHostSettings && activation.CanToggleClientSettings,
                "shared activation bindings did not preserve host/client authority");

            var hostOnly = new HostOnlyViewModel();
            hostOnly.PreparePresets(null, Path.Combine(PresetFixtureInstallRoot, "HostOnly.dll"), "HostOnlyTest");
            GameNetworkAPI.LocalHost = false;
            hostOnly.System_RefreshSettingsAccess();
            Check(!hostOnly.CanChangePreset, "pure host mod exposed a functional client preset");
            Check(hostOnly.HostReadOnlyNoticeVisibility == Noesis.Visibility.Visible, "pure host mod omitted its read-only notice");
            Check(hostOnly.ActionsScopeNoticeVisibility == Noesis.Visibility.Collapsed, "pure host mod displayed a client action-scope notice");
            Check(!hostOnly.HasHostSettingsActivation && !hostOnly.HostSettingsEnabled && !hostOnly.CanToggleHostSettings,
                "a host mod without an activation property exposed an enabled header switch");
            Check(hostOnly.ClientSettingsActivationVisibility == Noesis.Visibility.Collapsed,
                "a host-only mod exposed the client activation header");

            Check(vm.ClientSettingsActivationVisibility == Noesis.Visibility.Collapsed,
                "client settings without a dedicated activation property exposed an unusable header switch");

            var conflicting = new ConflictingAttributesViewModel();
            conflicting.PreparePresets(null, Path.Combine(PresetFixtureInstallRoot, "Conflicting.dll"), "ConflictingTest");
            Check(conflicting.HasHostSettings && !conflicting.HasClientSettings, "SyncHostOnly did not take precedence over a conflicting client attribute");

            Console.WriteLine("PASS: routing, authority, game modes, Trail/client locks, presets, and MessagePack sentinels");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL: " + exception);
            return 1;
        }
        finally
        {
            PersonalSettingsPaths.TestDocumentsDirectory = null;
            if (TestWorkDirectory.IsOwned(documentsRoot) && Directory.Exists(documentsRoot)) Directory.Delete(documentsRoot, true);
        }
    }

    private static void TestUnitGoldCostSnapshot()
    {
        Check(UnitCosts.UnitGoldCostSnapshotPolicy.SelectVanillaCost(true, 0, 75) == 75,
            "UnitCosts captured the current zero siege-tent cost instead of its Vanilla default");
        Check(UnitCosts.UnitGoldCostSnapshotPolicy.SelectVanillaCost(false, 40, 75) == 40,
            "UnitCosts replaced a regular unit cost with an unrelated siege-tent default");
        Check(UnitCosts.UnitGoldCostSnapshotPolicy.SelectVanillaCost(false, 0, 75) == 0,
            "UnitCosts did not preserve an explicit zero regular-unit cost");

        var snapshot = new UnitCosts.UnitGoldCostSnapshot<int>();
        Check(snapshot.CaptureIfMissing(1, () => 75, out Exception firstError) && firstError == null,
            "UnitCosts failed to capture an available Vanilla cost");
        Check(snapshot.CaptureIfMissing(1, () => 0, out Exception repeatError) && repeatError == null,
            "UnitCosts rejected an already captured Vanilla cost");
        Check(snapshot.TryGetValue(1, out int restoredCost) && restoredCost == 75,
            "UnitCosts overwrote the Vanilla snapshot while re-enabling the mod");

        Check(!snapshot.CaptureIfMissing(2, () => throw new InvalidOperationException("unavailable"), out Exception captureError) &&
              captureError is InvalidOperationException &&
              !snapshot.TryGetValue(2, out _),
            "UnitCosts stored a fabricated value after a failed Vanilla-cost read");
        Check(snapshot.CaptureIfMissing(2, () => 30, out Exception retryError) && retryError == null &&
              snapshot.TryGetValue(2, out int retriedCost) && retriedCost == 30,
            "UnitCosts did not retry a previously failed Vanilla-cost capture");
    }

    private static void TestModSettingsSearchPolicy()
    {
        Check(ModSettingsSearchPolicy.Rank("Gate closing distance", "Controls nearby enemies.", "gate closing", false) == 1,
            "mod-settings search did not rank a title prefix");
        Check(ModSettingsSearchPolicy.Rank("Gate closing distance", "Controls nearby enemies.", "GATE", false) < int.MaxValue,
            "mod-settings search became case-sensitive");
        Check(ModSettingsSearchPolicy.Rank("Apothecary range", "Search distance for plague clouds.", "plague distance", false) == int.MaxValue,
            "title-only search unexpectedly matched a tooltip");
        Check(ModSettingsSearchPolicy.Rank("Apothecary range", "Search distance for plague clouds.", "plague distance", true) == 3,
            "tooltip search did not require and match all query words");
        Check(ModSettingsSearchPolicy.Rank("Überbau-Regeln", "KI-Verhalten", "uberbau", false) < int.MaxValue,
            "localized search did not ignore diacritics");
        Check(ModSettingsSearchPolicy.Rank("Lord health", "Multiplier", "missing", true) == int.MaxValue,
            "mod-settings search returned an unrelated entry");
        Check(ModSettingsSearchPolicy.Rank("Buy prices", "Multiplier", "Market price multipliers", "market buy", false) < int.MaxValue,
            "mod-settings search did not combine section and setting titles");
        var matchedSections = new HashSet<string>(StringComparer.Ordinal) { "extra.section.market" };
        Check(ModSettingsSearchPolicy.ShouldIncludeCandidate(true, "extra.section.market", "extra.section.market", matchedSections),
            "global search omitted a directly matching section result");
        Check(!ModSettingsSearchPolicy.ShouldIncludeCandidate(false, "extra.market-buy", "extra.section.market", matchedSections),
            "global search did not suppress child settings for a pure section match");
        Check(ModSettingsSearchPolicy.ShouldIncludeCandidate(false, "extra.plague", "extra.section.plague", matchedSections),
            "global section deduplication suppressed an unrelated setting");
    }

    private static void TestSharedModSettingsSearchMatcher()
    {
        Check(ModSettingsSearchMatcher.IsMatch(" gate ", false, null, "gate", "Gate Closing", "Tooltip"),
            "shared search did not normalize whitespace or ignore title casing");
        Check(!ModSettingsSearchMatcher.IsMatch("plague", false, null, "range", "Apothecary Range", "Plague distance"),
            "shared search included tooltips while tooltip search was disabled");
        Check(ModSettingsSearchMatcher.IsMatch("plague", true, null, "range", "Apothecary Range", "Plague distance"),
            "shared search omitted tooltips while tooltip search was enabled");
        Check(ModSettingsSearchMatcher.IsMatch("uberbau regeln", false, null, "rules", "Überbau-Regeln", ""),
            "shared search did not normalize diacritics or multi-word text");
        Check(ModSettingsSearchMatcher.IsMatch("unrelated", false, "exact:key", "exact:key", "Duplicate title", ""),
            "shared exact-key search did not override normal text matching");
        Check(!ModSettingsSearchMatcher.IsMatch("Duplicate title", true, "missing:key", "exact:key", "Duplicate title", "Duplicate title"),
            "shared exact-key search fell back to duplicate title or tooltip text");
        Check(ModSettingsSearchMatcher.IsMatch(string.Empty, false, string.Empty, "key", "Title", "Tooltip"),
            "empty shared filter did not show all settings");
        Check(ModSettingsSearchMatcher.IsMatch(
                "market buy",
                false,
                string.Empty,
                "extra.market-buy",
                "Buy prices",
                "Multiplier",
                "extra.section.market",
                "Market price multipliers"),
            "shared search did not combine section and setting title terms");
        Check(ModSettingsSearchMatcher.IsMatch(
                "unrelated",
                false,
                "extra.section.market",
                "extra.market-buy",
                "Buy prices",
                "Multiplier",
                "extra.section.market",
                "Market price multipliers"),
            "shared exact-section search did not include a child setting");
        Check(!ModSettingsSearchMatcher.IsMatch(
                "market",
                false,
                "extra.section.other",
                "extra.market-buy",
                "Buy prices",
                "Multiplier",
                "extra.section.market",
                "Market price multipliers"),
            "shared exact-section search fell back to textual section matching");
        Check(ModSettingsSearchMatcher.IsSectionTitleMatch(" MARKET ", "Market price multipliers"),
            "shared section-title matching did not normalize case and whitespace");
    }

    private static void TestLobbySettingsRouting()
    {
        GameNetworkAPI.LocalHost = true;
        GameNetworkAPI.Networked = true;
        GameXAMLManagerAPI manager = GameXAMLManagerAPI.Instance;
        manager.ResetRoutingProbe();

        var viewModel = new RoutingProbeViewModel();
        manager.RegisterLobbyModSettings(
            new BepInEx.BaseUnityPlugin(),
            "RoutingProbe",
            viewModel,
            "unused.xaml");

        viewModel.UiOnlyValue = 2;
        viewModel.PresetOnlyValue = 3;
        Check(manager.BroadcastCount == 0 && manager.SaveCount == 0,
            "UI-only or PresetLocal notification entered the Extender protocol");

        viewModel.LocalValue = 4;
        Check(manager.BroadcastCount == 0 && manager.SaveCount == 1,
            "PersistLocal did not save exactly once without broadcasting");
        Check(manager.ReadStoredInt(nameof(viewModel.LocalValue)) == 4,
            "PersistLocal value was not stored");

        viewModel.TransientValue = 5;
        Check(manager.BroadcastCount == 1 && manager.SaveCount == 1,
            "sync plus DoNotPersist did not broadcast without storage");
        Check(!manager.HasStoredValue(nameof(viewModel.TransientValue)),
            "DoNotPersist value entered the storage snapshot");

        viewModel.PlayerValue = 6;
        Check(manager.BroadcastCount == 2 && manager.SaveCount == 2,
            "SyncPerPlayer did not broadcast and persist");

        manager.PrimeStoredInt(nameof(viewModel.HostValue), 17);
        manager.ResetRoutingCounts();
        GameNetworkAPI.LocalHost = false;
        manager.ApplyNetworkSync(viewModel, () => viewModel.HostValue = RemoteSentinel);
        Check(viewModel.HostValue == RemoteSentinel,
            "incoming host routing probe did not update runtime state");
        Check(manager.BroadcastCount == 0 && manager.SaveCount == 0,
            "incoming host routing probe was broadcast or persisted");

        viewModel.PlayerValue = 7;
        Check(manager.ReadStoredInt(nameof(viewModel.HostValue)) == 17,
            "client storage snapshot replaced the cached local host value");
        Check(manager.ReadStoredInt(nameof(viewModel.PlayerValue)) == 7,
            "client storage snapshot lost its per-player value");
    }

    private static void TestPresetRegistrationWithoutExtenderPersistence()
    {
        const string modName = "PresetStorageOptOutProbe";
        const string targetGuid = "tests.preset-storage-opt-out-probe";
        string pluginPath = Path.Combine(PresetFixtureInstallRoot, modName + ".dll");
        string settingsPath = Path.Combine(PresetFixtureInstallRoot,
            "LobbyModSettings", modName + ".msgpack");
        string migratedPresetPath = Path.Combine(new PersonalSettingsPaths(pluginPath, targetGuid).Presets,
            "preset_legacy-preset-1.json");
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
        if (File.Exists(migratedPresetPath))
            File.Delete(migratedPresetPath);
        File.WriteAllBytes(settingsPath, MessagePackSerializer.Serialize(
            new Dictionary<string, byte[]>
            {
                [nameof(HostOnlyViewModel.HostValue)] = MessagePackSerializer.Serialize(123)
            }));

        GameNetworkAPI.LocalHost = true;
        GameNetworkAPI.Networked = true;
        GameXAMLManagerAPI manager = GameXAMLManagerAPI.Instance;
        manager.ResetRoutingProbe();
        var plugin = new BepInEx.BaseUnityPlugin();
        plugin.Info.Location = pluginPath;
        plugin.Info.Metadata.GUID = targetGuid;
        var viewModel = new HostOnlyViewModel();
        LobbyModSettingsPresetRegistration.Register(plugin, null, modName, viewModel, "unused.xaml");
        settingsPath = new PersonalSettingsPaths(pluginPath, targetGuid).SettingsFile;
        Check(!manager.LastUseBuiltInPersistence &&
              viewModel.HostValue == 123,
            "preset registration did not restore legacy values before opting out of Extender persistence");
        AssertStoredHostValue(settingsPath, 123);

        int writes = viewModel.System_WorkingStateWriteCount;
        viewModel.HostValue = 124;
        Check(viewModel.System_WorkingStateWriteCount == writes + 1 && manager.SaveCount == 0 &&
              manager.BroadcastCount > 0,
            "one local edit did not produce exactly one owned write while retaining network sync");
        AssertStoredHostValue(settingsPath, 124);

        writes = viewModel.System_WorkingStateWriteCount;
        GameNetworkAPI.LocalHost = false;
        viewModel.System_RefreshSettingsAccess();
        manager.ApplyNetworkSync(viewModel, () => viewModel.HostValue = 999);
        Check(viewModel.HostValue == 999 && viewModel.System_WorkingStateWriteCount == writes,
            "incoming host update changed the locally owned preset file");
        AssertStoredHostValue(settingsPath, 124);

        GameNetworkAPI.LocalHost = true;
        viewModel.System_RefreshSettingsAccess();
        writes = viewModel.System_WorkingStateWriteCount;
        viewModel.System_EnterMissionPreset(new Dictionary<string, byte[]>
        {
            [nameof(HostOnlyViewModel.HostValue)] = MessagePackSerializer.Serialize(55)
        }, "Temporary mission", editable: true);
        viewModel.HostValue = 56;
        Check(viewModel.System_WorkingStateWriteCount == writes,
            "temporary mission values wrote the normal working-state file");
        AssertStoredHostValue(settingsPath, 124);
        viewModel.System_ExitMissionPreset();
        AssertStoredHostValue(settingsPath, 124);
    }

    private static void TestSharedPerPlayerLobbyConvergence()
    {
        GameNetworkAPI.LocalHost = false;
        GameNetworkAPI.Networked = true;
        GameNetworkAPI.MultiplayerGame = true;
        GameXAMLManagerAPI.Instance.ResetRoutingProbe();

        var viewModel = new SharedPerPlayerProbeViewModel();
        LobbyModSettingsPresetRegistration.Register(
            new BepInEx.BaseUnityPlugin(),
            null,
            "SharedPerPlayerProbe",
            viewModel,
            "unused.xaml");
        viewModel.Preference = new[] { 7, 8, 9 };
        viewModel.System_TestObservePerPlayerLobby(
            100,
            new Dictionary<int, ulong> { [1] = 11, [2] = 22 },
            false,
            2);

        Check(viewModel.LocalPlayerId == 2, "Shared did not bind the resolved local player ID");
        Check(viewModel.PreferenceData[1] == null, "Shared did not reset an unreported remote slot");
        Check(viewModel.PreferenceData[2].SequenceEqual(new[] { 7, 8, 9 }),
            "Shared did not publish the local personal value into its player slot");
        Check(!ReferenceEquals(viewModel.Preference, viewModel.PreferenceData[2]),
            "Shared aliased a mutable local value into the network companion array");
        Check(viewModel.RemoteDataChangeCount == 0,
            "Shared misreported its own stale-slot reset as a remote update");
        Check(!viewModel.IsPerPlayerLobbySettingsReady,
            "Shared reported readiness before the remote required value arrived");

        viewModel.PreferenceData[1] = new[] { 1, 2, 3 };
        viewModel.PreferenceData[2] = null;
        viewModel.System_TriggerUpdate(nameof(viewModel.PreferenceData));
        Check(!viewModel.IsPerPlayerLobbySettingsReady,
            "Shared reported readiness while the local required slot was empty");

        viewModel.Preference = new[] { 9, 8, 7 };
        Check(viewModel.PreferenceData[2].SequenceEqual(new[] { 9, 8, 7 }),
            "Shared did not mirror a local personal edit into the resolved companion slot");
        Check(!ReferenceEquals(viewModel.Preference, viewModel.PreferenceData[2]),
            "Shared aliased a mutable personal edit into the companion slot");
        Check(viewModel.RemoteDataChangeCount == 1,
            "Shared misreported its own local companion mirror as a remote update");
        Check(viewModel.IsPerPlayerLobbySettingsReady,
            "Shared did not refresh readiness after mirroring the final required local report");

        viewModel.System_RequestPerPlayerSettingsPublish();
        int lobbyChangesBeforeResolution = viewModel.LobbyChangeCount;
        viewModel.System_TestObservePerPlayerLobby(
            100,
            new Dictionary<int, ulong> { [1] = 11, [2] = 22 },
            true,
            2);
        Check(!viewModel.IsPerPlayerLobbySettingsReady,
            "Shared accepted a lobby with unresolved human identities");
        viewModel.System_TestObservePerPlayerLobby(
            100,
            new Dictionary<int, ulong> { [1] = 11, [2] = 22 },
            false,
            2);
        Check(viewModel.LobbyChangeCount == lobbyChangesBeforeResolution + 2 &&
              viewModel.LastLobbySnapshot != null &&
              !viewModel.LastLobbySnapshot.HasUnresolvedPlayers,
            "Shared did not publish resolution-only lobby state changes");

        int observationsBeforeMap = viewModel.ObservationCount;
        viewModel.System_RequestPerPlayerSettingsPublish();
        viewModel.System_TestObservePerPlayerLobby(
            null,
            null,
            false,
            2,
            preserveForMapTransition: true);
        Check(viewModel.ObservationCount == observationsBeforeMap,
            "Shared ran a domain settings observer during the map transition or active match");
        Check(viewModel.Preference.SequenceEqual(new[] { 9, 8, 7 }) &&
              viewModel.PreferenceData[2].SequenceEqual(new[] { 9, 8, 7 }),
            "multiplayer-save transition did not preserve the local persisted value and its companion slot");

        viewModel.PreferenceData[1] = new[] { 1, 2, 3 };
        viewModel.System_TriggerUpdate(nameof(viewModel.PreferenceData));
        Check(viewModel.RemoteDataChangeCount == 2,
            "Shared did not forward a real remote companion-array update");
        Check(viewModel.Preference.SequenceEqual(new[] { 9, 8, 7 }),
            "an incoming foreign companion value overwrote the locally persisted scalar");
        viewModel.System_TestObservePerPlayerLobby(
            100,
            new Dictionary<int, ulong> { [1] = 11, [2] = 22 },
            false,
            2);
        Check(viewModel.IsPerPlayerLobbySettingsReady,
            "Shared did not recognize a complete required per-player snapshot");

        int broadcastsBeforeSlotRemap = GameXAMLManagerAPI.Instance.BroadcastCount;
        Check(viewModel.System_TestRemapPerPlayerLobbyForMapTransition(
                new Dictionary<int, ulong> { [1] = 11, [3] = 22 },
                3,
                out string slotRemapError),
            "Shared could not remap lobby slots to final game slots: " + slotRemapError);
        Check(viewModel.LocalPlayerId == 3 &&
              viewModel.PreferenceData[2] == null &&
              viewModel.PreferenceData[3].SequenceEqual(new[] { 9, 8, 7 }),
            "Shared did not move personal settings with their Steam identity to the final game slot");
        Check(viewModel.Preference.SequenceEqual(new[] { 9, 8, 7 }),
            "final multiplayer-save remapping overwrote the local persisted scalar");
        Check(viewModel.System_ArePerPlayerSettingsReady(new[] { 1, 3 }, out _),
            "Shared did not accept the remapped final multiplayer roster");
        Check(GameXAMLManagerAPI.Instance.BroadcastCount == broadcastsBeforeSlotRemap,
            "Shared broadcast a local-only map-transition slot remap");
        Check(viewModel.System_TestRemapPerPlayerLobbyForMapTransition(
                new Dictionary<int, ulong> { [1] = 11, [2] = 22 },
                2,
                out slotRemapError),
            "Shared could not restore the synthetic lobby slots after the remap test: " + slotRemapError);

        viewModel.System_TestObservePerPlayerLobby(
            100,
            new Dictionary<int, ulong> { [1] = 33, [2] = 22 },
            false,
            2);
        Check(viewModel.PreferenceData[1] == null,
            "Shared retained a value after the same player slot was assigned to a different Steam user");
        Check(!viewModel.System_ArePerPlayerSettingsReady(new[] { 2 }, out _),
            "Shared accepted a requested player list that did not match the lobby roster");

        viewModel.System_TestObservePerPlayerLobby(null, null, false, 2);
        Check(viewModel.PreferenceData.Skip(1).All(value => value == null),
            "Shared retained per-player values after leaving the lobby");
        Check(viewModel.LastLobbySnapshot != null && !viewModel.LastLobbySnapshot.LobbyId.HasValue,
            "Shared did not publish an empty snapshot after leaving the lobby");

        ExpectInvalidPerPlayerRegistration(
            new MissingCompanionViewModel(),
            "missing companion array");
        ExpectInvalidPerPlayerRegistration(
            new ConflictingPerPlayerViewModel(),
            "conflicting classifications");
        ExpectInvalidPerPlayerRegistration(
            new MultidimensionalCompanionViewModel(),
            "multidimensional companion array");
        ExpectInvalidPerPlayerRegistration(
            new UnstableCompanionViewModel(),
            "unstable companion array instance");

        GameNetworkAPI.LocalHost = true;
    }

    private static void TestSyncPerPlayerWorkspaceContracts()
    {
        string root = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
        string bugfixes = string.Join(Environment.NewLine, Directory.GetFiles(
            Path.Combine(root, "BugfixesAndQoL", "src", "Settings"), "BugfixesAndQoLViewModel*.cs")
            .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText));
        var personalSettings = System.Text.RegularExpressions.Regex.Matches(
            bugfixes, @"\[SyncPerPlayer(?:\s*,[^\]]+)?\]\s*public\s+[\w<>,.\[\]\s]+?\s+(?<name>\w+)\s*\{");
        Check(personalSettings.Count > 0 && bugfixes.Contains("ConfigurePerPlayerLobbySettings("),
            "BugfixesAndQoL personal settings must use the shared lobby policy");
        // New personal options may extend this set; every option still needs its own companion.
        foreach (System.Text.RegularExpressions.Match setting in personalSettings)
        {
            string name = setting.Groups["name"].Value;
            Check(bugfixes.Contains(name + "Data"),
                "BugfixesAndQoL personal setting lost its companion array: " + name);
        }
        Check(System.Text.RegularExpressions.Regex.IsMatch(
                  bugfixes, @"\[SyncPerPlayer,\s*SHCDESE\.API\.Components\.ModManager\.DoNotPersist\]\s*public\s+string\s+MultiplayerSafetyCompatibilityReport\b") &&
              bugfixes.Contains("MultiplayerSafetyCompatibilityReportData") &&
              bugfixes.Contains("ResetSlotsWith(") &&
              bugfixes.Contains("RequireReport("),
            "BugfixesAndQoL compatibility report lost its non-persistent required-report contract");

        string extended = File.ReadAllText(Path.Combine(
            Environment.GetEnvironmentVariable("SHCDE_BRANCH_API_ROOT") ?? Path.Combine(root, "APIShared"),
            "src", "Trails", "ExtendedDataSettingsViewModel.cs"));
        Check(extended.Contains("[SyncPerPlayer, DoNotPersist]") &&
              extended.Contains("CoopPackageStatusData { get; } = new string[9]") &&
              extended.Contains("ResetSlotsWith(nameof(CoopPackageStatus), () => null)") &&
              extended.Contains("RequireReport("),
            "ExtendedData required status report lost its 0..8 reset/readiness contract");

        string extreme = File.ReadAllText(Path.Combine(
            root, "ExtremePowers", "src", "Settings", "ExtremePowersSettings.cs"));
        Check(extreme.Contains("[SyncPerPlayer, DoNotPersist]") &&
              extreme.Contains("ApiProtocolReportData { get; } = new string[9]") &&
              extreme.Contains("ResetSlotsWith(nameof(ApiProtocolReport), () => null)") &&
              extreme.Contains("RequireReport(nameof(ApiProtocolReport)"),
            "ExtremePowers required protocol report lost its 0..8 reset/readiness contract");

        Check(bugfixes.Contains("private bool enableNearestWaterboyTargeting = true;") &&
              bugfixes.Contains("[SyncHostOnly]" + Environment.NewLine +
                  "        public bool EnableNearestWaterboyTargeting") &&
              bugfixes.Contains("EnableNearestWaterboyTargeting = true;") &&
              !bugfixes.Contains("EnableNearestWaterboyTargetingData"),
            "Waterboy setting lost its default-enabled host-only contract");

        string castleSettings = File.ReadAllText(Path.Combine(
            root, "CastlePlanner", "src", "CastlePlannerSettingsViewModel.cs"));
        string castlePlugin = File.ReadAllText(Path.Combine(
            root, "CastlePlanner", "src", "CastlePlannerPlugin.cs"));
        Check(castleSettings.Contains("private sealed class RuntimePersistedState") &&
              castleSettings.Contains("runtimeStorage.Load(runtimeState)") &&
              castlePlugin.Contains("PluginGuid, Settings, \"ScriptExtenderUI/CastlePlannerSettings.xaml\"") &&
              !castlePlugin.Contains("PluginGuid, Settings.runtimeState"),
            "CastlePlanner HUD-position DTO must remain local and outside the registered settings view model");

        GameModeSnapshot multiplayerSave = GameModeHelper.CaptureMission(
            true, true, 0, -1, false, null, GameModeKind.Unknown);
        Check(multiplayerSave.IsRealMultiplayer && multiplayerSave.MultiplayerSave,
            "StartSave multiplayer restoration is no longer classified as a multiplayer save");
    }

    private static void TestFailedRegistrationStopsPerPlayerCoordinator()
    {
        GameXAMLManagerAPI.Instance.ResetRoutingProbe();
        GameXAMLManagerAPI.Instance.FailNextRegistration = true;
        var viewModel = new SharedPerPlayerProbeViewModel();
        LobbyModSettingsPresetRegistration.Register(
            new BepInEx.BaseUnityPlugin(),
            null,
            "FailedSharedPerPlayerProbe",
            viewModel,
            "missing.xaml");

        viewModel.System_TestObservePerPlayerLobby(
            200,
            new Dictionary<int, ulong> { [1] = 11 },
            false,
            1);
        Check(viewModel.LocalPlayerId == 0 && viewModel.LastLobbySnapshot == null,
            "Shared left the per-player coordinator active after lobby-settings registration failed");
    }

    private static void TestThrowingRegistrationStopsPerPlayerCoordinator()
    {
        GameXAMLManagerAPI.Instance.ResetRoutingProbe();
        GameXAMLManagerAPI.Instance.ThrowNextRegistration = true;
        var viewModel = new SharedPerPlayerProbeViewModel();
        bool threw = false;
        try
        {
            LobbyModSettingsPresetRegistration.Register(
                new BepInEx.BaseUnityPlugin(),
                null,
                "ThrowingSharedPerPlayerProbe",
                viewModel,
                "missing.xaml");
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        Check(threw, "Shared swallowed a lobby-settings registration exception");
        viewModel.System_TestObservePerPlayerLobby(
            201,
            new Dictionary<int, ulong> { [1] = 11 },
            false,
            1);
        Check(viewModel.LocalPlayerId == 0 && viewModel.LastLobbySnapshot == null,
            "Shared left the per-player coordinator active after lobby-settings registration threw");
    }

    private static void TestModSettingsHorizontalFocusScrollGuardRegistration()
    {
        GameXAMLManagerAPI.Instance.ResetRoutingProbe();
        ModSettingsHorizontalFocusScrollGuard.ResetForTests();

        var firstViewModel = new HostOnlyViewModel();
        LobbyModSettingsPresetRegistration.Register(
            new BepInEx.BaseUnityPlugin(),
            null,
            "HorizontalFocusGuardOne",
            firstViewModel,
            "one.xaml");
        Check(ModSettingsHorizontalFocusScrollGuard.AttachedViewCount == 1,
            "Shared did not attach the horizontal focus-scroll guard to a registered view");

        object firstView = GameXAMLManagerAPI.Instance.RegisteredModSettings[0].View;
        Check(!ModSettingsHorizontalFocusScrollGuard.Attach(
                firstView,
                null,
                "HorizontalFocusGuardOne"),
            "Shared attached the horizontal focus-scroll guard twice to the same view");

        LobbyModSettingsPresetRegistration.Register(
            new BepInEx.BaseUnityPlugin(),
            null,
            "HorizontalFocusGuardTwo",
            new HostOnlyViewModel(),
            "two.xaml");
        Check(ModSettingsHorizontalFocusScrollGuard.AttachedViewCount == 2,
            "Shared did not attach the horizontal focus-scroll guard to every registered view");
    }

    private static void ExpectInvalidPerPlayerRegistration(
        PresetLobbyModSettingsViewModel viewModel,
        string scenario)
    {
        bool rejected = false;
        try
        {
            LobbyModSettingsPresetRegistration.Register(
                new BepInEx.BaseUnityPlugin(),
                null,
                "Invalid" + viewModel.GetType().Name,
                viewModel,
                "unused.xaml");
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        Check(rejected, "Shared did not reject " + scenario);
    }

    // Persisted save-game contract: field order and bounds must stay readable by later versions.
    private static void TestAIDefenseRebuildSaveState()
    {
        var saved = new AIDefenseRebuildSaveState
        {
            Targets = new[]
            {
                new AIDefenseRebuildSaveRecord { PlayerId = 2, TileX = 427, TileY = 119, Family = 1,
                    Flags = AIDefenseRebuildSaveRecord.DestroyedFlag | AIDefenseRebuildSaveRecord.DelayFlag |
                        AIDefenseRebuildSaveRecord.DelayFromConfirmedDestructionFlag,
                    DestroyedTick = int.MaxValue - 5, DelayStartTick = int.MinValue + 7 },
                new AIDefenseRebuildSaveRecord { PlayerId = 8, TileX = 0, TileY = 799, Family = 2 }
            }
        };
        AIDefenseRebuildSaveState restored = MessagePackSerializer.Deserialize<AIDefenseRebuildSaveState>(
            MessagePackSerializer.Serialize(saved));
        Check(restored.Version == AIDefenseRebuildSaveState.CurrentVersion && restored.Targets.Length == 2,
            "AI defense rebuild state lost its version or records");
        for (int index = 0; index < 2; index++)
        {
            AIDefenseRebuildSaveRecord expected = saved.Targets[index], actual = restored.Targets[index];
            Check(actual.PlayerId == expected.PlayerId && actual.TileX == expected.TileX &&
                  actual.TileY == expected.TileY && actual.Family == expected.Family &&
                  actual.Flags == expected.Flags && actual.DestroyedTick == expected.DestroyedTick &&
                  actual.DelayStartTick == expected.DelayStartTick,
                "AI defense rebuild record " + index + " did not round-trip exactly");
        }
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<AIDefenseRebuildSaveState>(
                new byte[] { 0x92, 0x01, 0xDD, 0x7F, 0xFF, 0xFF, 0xFF }),
            "AI defense rebuild int.MaxValue record header was not rejected before allocation");
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<AIDefenseRebuildSaveState>(new byte[] { 0x91, 0x01 }),
            "AI defense rebuild root field count was not validated");
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<AIDefenseRebuildSaveState>(
                new byte[] { 0x92, 0x01, 0x91, 0x92, 0x01, 0x02 }),
            "AI defense rebuild record field count was not validated");
        Console.WriteLine("PASS: AI defense rebuild save state round-trip and bounded deserialization.");
    }

    private static void TestPlagueFlagDiseaseRegistry()
    {
        var registry = new PlagueFlagDiseaseRegistry();
        registry.Track(7, 7001);
        registry.Track(2, 2001);
        Check(registry.Count == 2 && registry.ContainsGlobalId(7001) && registry.ContainsGlobalId(2001),
            "AI flag disease identities were not tracked");

        registry.Track(7, 7002);
        Check(!registry.ContainsGlobalId(7001) && registry.ContainsGlobalId(7002),
            "projectile slot reuse retained the stale global ID");
        PlagueFlagDiseaseIdentity[] snapshot = registry.Snapshot();
        Check(snapshot.Length == 2 && snapshot[0].SlotId == 2 && snapshot[1].SlotId == 7,
            "AI flag disease snapshot was not deterministic");

        var records = snapshot.Select(identity => new PlagueFlagDiseaseSaveRecord
        {
            SlotId = identity.SlotId,
            GlobalId = identity.GlobalId
        }).ToArray();
        byte[] bytes = MessagePackSerializer.Serialize(new PlagueFlagDiseaseSaveState { Projectiles = records });
        PlagueFlagDiseaseSaveState roundTrip = MessagePackSerializer.Deserialize<PlagueFlagDiseaseSaveState>(bytes);
        var restoredIdentities = roundTrip.Projectiles
            .Select(record => new PlagueFlagDiseaseIdentity(record.SlotId, record.GlobalId))
            .ToArray();
        var restored = new PlagueFlagDiseaseRegistry();
        restored.Restore(restoredIdentities);
        Check(restored.Count == 2 && restored.ContainsGlobalId(2001) && restored.ContainsGlobalId(7002),
            "AI flag disease save state did not round-trip");

        restored.RemoveSlot(2);
        Check(restored.Count == 1 && !restored.ContainsGlobalId(2001),
            "projectile deletion did not remove the tracked identity");

        bool duplicateRejected = false;
        try
        {
            restored.Restore(new[]
            {
                new PlagueFlagDiseaseIdentity(3, 3001),
                new PlagueFlagDiseaseIdentity(4, 3001)
            });
        }
        catch (InvalidOperationException)
        {
            duplicateRejected = true;
        }
        Check(duplicateRejected && restored.Count == 0,
            "duplicate AI flag disease identities were not rejected fail-closed");
    }

    private static void TestGatehouseAutomationSaveState()
    {
        var locator = new GatehouseMapLocator
        {
            OwnerPlayerId = 3,
            BuildingType = 77,
            TileXBegin = 120,
            TileYBegin = 240,
            AccessTileX = 124,
            AccessTileY = 248
        };
        var state = new GatehouseAutomationSaveState
        {
            Version = GatehouseAutomationSaveState.CurrentVersion,
            ManualOnlyGateGlobalIds = Array.Empty<int>(),
            ManualOnlyGateLocators = new[] { locator }
        };

        byte[] bytes = MessagePackSerializer.Serialize(state);
        GatehouseAutomationSaveState roundTrip = MessagePackSerializer.Deserialize<GatehouseAutomationSaveState>(bytes);
        Check(roundTrip.Version == GatehouseAutomationSaveState.CurrentVersion,
            "current gatehouse save-state version did not round-trip");
        Check(roundTrip.ManualOnlyGateGlobalIds != null && roundTrip.ManualOnlyGateGlobalIds.Length == 0,
            "gatehouse empty global-ID state was not serialized explicitly");
        Check(roundTrip.ManualOnlyGateLocators != null && roundTrip.ManualOnlyGateLocators.Length == 1,
            "gatehouse map locator did not round-trip");
        GatehouseMapLocator restored = roundTrip.ManualOnlyGateLocators[0];
        Check(restored.OwnerPlayerId == locator.OwnerPlayerId && restored.BuildingType == locator.BuildingType &&
            restored.TileXBegin == locator.TileXBegin && restored.TileYBegin == locator.TileYBegin &&
            restored.AccessTileX == locator.AccessTileX && restored.AccessTileY == locator.AccessTileY,
            "gatehouse map locator identity changed during serialization");
        Check(locator.HasValidShape, "valid gatehouse map locator was rejected");
        Check(!new GatehouseMapLocator
            {
                OwnerPlayerId = 0,
                BuildingType = locator.BuildingType,
                TileXBegin = locator.TileXBegin,
                TileYBegin = locator.TileYBegin,
                AccessTileX = locator.AccessTileX,
                AccessTileY = locator.AccessTileY
            }.HasValidShape,
            "gatehouse locator accepted an invalid owner");
        Check(!new GatehouseMapLocator
            {
                OwnerPlayerId = locator.OwnerPlayerId,
                BuildingType = 0,
                TileXBegin = locator.TileXBegin,
                TileYBegin = locator.TileYBegin,
                AccessTileX = locator.AccessTileX,
                AccessTileY = locator.AccessTileY
            }.HasValidShape,
            "gatehouse locator accepted an invalid building type");
        Check(!new GatehouseMapLocator
            {
                OwnerPlayerId = locator.OwnerPlayerId,
                BuildingType = locator.BuildingType,
                TileXBegin = locator.TileXBegin,
                TileYBegin = locator.TileYBegin,
                AccessTileX = -1,
                AccessTileY = locator.AccessTileY
            }.HasValidShape,
            "gatehouse locator accepted an invalid access tile");
        Check(locator.IdentityKey == restored.IdentityKey,
            "gatehouse locator uniqueness key changed during serialization");
        var differentOriginLocator = new GatehouseMapLocator
        {
            OwnerPlayerId = locator.OwnerPlayerId,
            BuildingType = locator.BuildingType,
            TileXBegin = locator.TileXBegin + 1,
            TileYBegin = locator.TileYBegin,
            AccessTileX = locator.AccessTileX,
            AccessTileY = locator.AccessTileY
        };
        var differentAccessLocator = new GatehouseMapLocator
        {
            OwnerPlayerId = locator.OwnerPlayerId,
            BuildingType = locator.BuildingType,
            TileXBegin = locator.TileXBegin,
            TileYBegin = locator.TileYBegin,
            AccessTileX = locator.AccessTileX + 1,
            AccessTileY = locator.AccessTileY
        };
        Check(locator.IdentityKey != differentOriginLocator.IdentityKey &&
                locator.IdentityKey != differentAccessLocator.IdentityKey,
            "different gatehouse origins or access tiles produced the same uniqueness key");

        var emptyState = new GatehouseAutomationSaveState
        {
            Version = GatehouseAutomationSaveState.CurrentVersion,
            ManualOnlyGateGlobalIds = Array.Empty<int>(),
            ManualOnlyGateLocators = Array.Empty<GatehouseMapLocator>()
        };
        GatehouseAutomationSaveState emptyRoundTrip = MessagePackSerializer.Deserialize<GatehouseAutomationSaveState>(
            MessagePackSerializer.Serialize(emptyState));
        Check(emptyRoundTrip.ManualOnlyGateGlobalIds.Length == 0 && emptyRoundTrip.ManualOnlyGateLocators.Length == 0,
            "gatehouse empty state was lost instead of overwriting stale archive data");

        byte[] legacyBytes = { 0x92, 0x01, 0x92, 0x0C, 0x22 };
        GatehouseAutomationSaveState legacy = MessagePackSerializer.Deserialize<GatehouseAutomationSaveState>(legacyBytes);
        Check(legacy.Version == 1 && legacy.ManualOnlyGateGlobalIds.SequenceEqual(new[] { 12, 34 }) &&
            legacy.ManualOnlyGateLocators == null,
            "gatehouse v1 save payload is no longer readable");

        var changedRuntimeIds = new GatehouseAutomationSaveState
        {
            Version = GatehouseAutomationSaveState.CurrentVersion,
            ManualOnlyGateGlobalIds = new[] { 900001 },
            ManualOnlyGateLocators = new[] { locator }
        };
        GatehouseAutomationSaveState changedIdsRoundTrip = MessagePackSerializer.Deserialize<GatehouseAutomationSaveState>(
            MessagePackSerializer.Serialize(changedRuntimeIds));
        Check(changedIdsRoundTrip.ManualOnlyGateGlobalIds[0] == 900001 &&
            changedIdsRoundTrip.ManualOnlyGateLocators[0].TileXBegin == 120,
            "gatehouse map identity became dependent on the runtime global ID");
    }

    private static void TestBoundedSaveStateDeserialization()
    {
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<GatehouseAutomationSaveState>(
                new byte[] { 0x92, 0x01, 0xDD, 0x7F, 0xFF, 0xFF, 0xFF }),
            "gatehouse int.MaxValue array header was not rejected before allocation");
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<GatehouseAutomationSaveState>(
                new byte[] { 0x91, 0x02 }),
            "gatehouse root field count was not validated");
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<GatehouseAutomationSaveState>(
                new byte[] { 0x93, 0x02, 0x90, 0xDD, 0x7F, 0xFF, 0xFF, 0xFF }),
            "gatehouse int.MaxValue locator header was not rejected before allocation");

        int[] extendedGateIds = Enumerable.Range(1, 10001).ToArray();
        var extendedGateState = new GatehouseAutomationSaveState
        {
            Version = GatehouseAutomationSaveState.CurrentVersion,
            ManualOnlyGateGlobalIds = extendedGateIds,
            ManualOnlyGateLocators = Array.Empty<GatehouseMapLocator>()
        };
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Serialize(extendedGateState),
            "gatehouse default save limit accepted Maximum+1");
        using (GatehouseAutomationSaveLimitPolicy.Register(
            "tests.extended-gatehouses",
            () => new GatehouseAutomationSaveLimits(extendedGateIds.Length)))
        {
            GatehouseAutomationSaveState restored =
                MessagePackSerializer.Deserialize<GatehouseAutomationSaveState>(
                    MessagePackSerializer.Serialize(extendedGateState));
            Check(restored.ManualOnlyGateGlobalIds.Length == extendedGateIds.Length,
                "registered dynamic gatehouse save limit was not honored");
        }
        Check(GatehouseAutomationSaveLimitPolicy.GetCurrent().MaximumSavedGatehouses == 10000,
            "disposed gatehouse save-limit provider remained active");

        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<PlaguePopularitySaveState>(
                new byte[] { 0x93, 0x01, 0xDD, 0x7F, 0xFF, 0xFF, 0xFF }),
            "plague int.MaxValue managed-player header was not rejected before allocation");
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<PlaguePopularitySaveState>(
                new byte[] { 0x92, 0x01, 0x90 }),
            "plague root field count was not validated");
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<PlaguePopularitySaveState>(
                new byte[] { 0x93, 0x01, 0x90, 0xDD, 0x7F, 0xFF, 0xFF, 0xFF }),
            "plague int.MaxValue herd header was not rejected before allocation");
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<PlaguePopularitySaveState>(
                new byte[] { 0x93, 0x01, 0x90, 0x91, 0x93, 0x01, 0xDD, 0x7F, 0xFF, 0xFF, 0xFF }),
            "plague int.MaxValue projectile header was not rejected before allocation");
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<PlaguePopularitySaveState>(
                new byte[] { 0x93, 0x01, 0x90, 0x91, 0xC0 }),
            "plague null herd record was not rejected");
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Deserialize<PlaguePopularitySaveState>(
                new byte[] { 0x93, 0x01, 0x90, 0x91, 0x93, 0x01, 0x91, 0x01, 0x92 }),
            "plague parallel projectile arrays with different lengths were not rejected at the second header");

        int[] slots = Enumerable.Range(1, 11).ToArray();
        uint[] globals = slots.Select(value => (uint)(1000 + value)).ToArray();
        var extendedPlagueState = new PlaguePopularitySaveState
        {
            ManagedPlayerIds = new[] { 1 },
            Herds = new[]
            {
                new PlagueHerdSaveRecord
                {
                    PlayerId = 1,
                    ProjectileSlotIds = slots,
                    ProjectileGlobalIds = globals
                }
            }
        };
        ExpectMessagePackFailure(
            () => MessagePackSerializer.Serialize(extendedPlagueState),
            "plague default projectiles-per-herd limit accepted Maximum+1");
        int dynamicProjectilesPerHerd = 11;
        using (PlaguePopularitySaveLimitPolicy.Register(
            "tests.extended-plague-herd",
            () => new PlaguePopularitySaveLimits(9, 4097, dynamicProjectilesPerHerd, 10001, 10001)))
        {
            PlaguePopularitySaveLimits activeLimits = PlaguePopularitySaveLimitPolicy.GetCurrent();
            Check(activeLimits.MaximumManagedPlayers == 9 && activeLimits.MaximumHerds == 4097 &&
                activeLimits.MaximumProjectilesPerHerd == 11 && activeLimits.MaximumTotalProjectiles == 10001 &&
                activeLimits.MaximumProjectileSlotId == 10001,
                "registered plague save-limit provider did not vary every upper bound");
            PlaguePopularitySaveState restored =
                MessagePackSerializer.Deserialize<PlaguePopularitySaveState>(
                    MessagePackSerializer.Serialize(extendedPlagueState));
            Check(restored.Herds[0].ProjectileSlotIds.Length == dynamicProjectilesPerHerd,
                "registered dynamic plague save limit was not honored");
        }
        Check(PlaguePopularitySaveLimitPolicy.GetCurrent().MaximumProjectilesPerHerd == 10,
            "disposed plague save-limit provider remained active");
    }

    private static void ExpectMessagePackFailure(Action action, string message)
    {
        try
        {
            action();
        }
        catch (MessagePackSerializationException)
        {
            return;
        }
        Check(false, message);
    }

    private static void TestResyncHostKickPolicy()
    {
        Check(ResyncHostKickPolicy.MatchesPrompt(1011, 1011, 3, 3, true, true) &&
            !ResyncHostKickPolicy.MatchesPrompt(1011, 1011, 3, 3, false, true) &&
            !ResyncHostKickPolicy.MatchesPrompt(1011, 1011, 3, 4, true, true) &&
            !ResyncHostKickPolicy.MatchesPrompt(1011, 1012, 3, 3, true, true),
            "Only the same repair, warning and Steam player can consume the kick prompt");
        DateTime now = new DateTime(2026, 8, 21, 12, 0, 0, DateTimeKind.Utc);
        var candidates = new[]
        {
            new ResyncHostKickCandidate(1, "Self", now.AddMinutes(-1), true, true, false),
            new ResyncHostKickCandidate(2, "Fresh", now.AddSeconds(-4), false, true, false),
            new ResyncHostKickCandidate(3, "AI", now.AddMinutes(-2), false, false, false),
            new ResyncHostKickCandidate(4, "Kicked", now.AddMinutes(-3), false, true, true)
        };
        Check(!ResyncHostKickPolicy.TrySelect(candidates, now, out _),
            "resync host kick selected an ineligible or fresh player");

        var stale = new[]
        {
            new ResyncHostKickCandidate(5, "Later", now.AddSeconds(-8), false, true, false),
            new ResyncHostKickCandidate(4, "OldestTieHigh", now.AddSeconds(-12), false, true, false),
            new ResyncHostKickCandidate(2, "OldestTieLow", now.AddSeconds(-12), false, true, false),
            new ResyncHostKickCandidate(6, "Uninitialized", DateTime.MaxValue, false, true, false)
        };
        Check(ResyncHostKickPolicy.TrySelect(stale, now, out ResyncHostKickCandidate selected),
            "resync host kick did not select an overdue human player");
        Check(selected.PlayerId == 2 && selected.PlayerName == "OldestTieLow",
            "resync host kick did not select the oldest heartbeat with deterministic player-ID tie-breaking");

        var boundary = new[]
        {
            new ResyncHostKickCandidate(7, "Boundary", now - ResyncHostKickPolicy.HeartbeatTimeout, false, true, false)
        };
        Check(!ResyncHostKickPolicy.TrySelect(boundary, now, out _),
            "resync host kick treated the exact timeout boundary as overdue");
    }

    private static void TestAbruptHostMigrationPolicy()
    {
        var soleLocalSurvivor = new[]
        {
            new AbruptHostMigrationCandidate(1, false, true, true, false, false),
            new AbruptHostMigrationCandidate(2, true, false, true, false, false),
            new AbruptHostMigrationCandidate(3, false, false, false, false, false)
        };
        Check(AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  true, 1, false, true, true, false, false,
                  soleLocalSurvivor, out int successorPlayerId) && successorPlayerId == 2,
            "abrupt host migration did not select the sole local human survivor");

        Check(!AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  false, 1, false, true, true, false, false,
                  soleLocalSurvivor, out _),
            "disabled abrupt host migration selected a successor");
        Check(!AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  true, 1, false, false, true, false, false,
                  soleLocalSurvivor, out _),
            "abrupt host migration accepted a departing non-host");
        Check(!AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  true, 1, false, true, false, false, false,
                  soleLocalSurvivor, out _),
            "abrupt host migration accepted a non-human departing host");
        Check(!AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  true, 1, false, true, true, true, false,
                  soleLocalSurvivor, out _),
            "abrupt host migration repeated after the host was already kicked");
        Check(!AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  true, 1, false, true, true, false, true,
                  soleLocalSurvivor, out _),
            "abrupt host migration repeated for a pending host kick");
        Check(!AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  true, 0, false, true, true, false, false,
                  soleLocalSurvivor, out _),
            "abrupt host migration accepted an invalid departing player ID");

        var remoteSurvivor = new[]
        {
            new AbruptHostMigrationCandidate(1, false, true, true, false, false),
            new AbruptHostMigrationCandidate(2, false, false, true, false, false)
        };
        Check(!AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  true, 1, false, true, true, false, false,
                  remoteSurvivor, out _),
            "abrupt host migration promoted a remote successor");

        var multipleSurvivors = new[]
        {
            new AbruptHostMigrationCandidate(1, false, true, true, false, false),
            new AbruptHostMigrationCandidate(2, true, false, true, false, false),
            new AbruptHostMigrationCandidate(3, false, false, true, false, false)
        };
        Check(!AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  true, 1, false, true, true, false, false,
                  multipleSurvivors, out _),
            "abrupt host migration replaced Vanilla's multi-survivor selection");

        var ineligibleSurvivors = new[]
        {
            new AbruptHostMigrationCandidate(1, false, true, true, false, false),
            new AbruptHostMigrationCandidate(2, true, false, false, false, false),
            new AbruptHostMigrationCandidate(3, true, false, true, true, false),
            new AbruptHostMigrationCandidate(4, true, false, true, false, true),
            new AbruptHostMigrationCandidate(0, true, false, true, false, false)
        };
        Check(!AbruptHostMigrationPolicy.TrySelectLocalSuccessor(
                  true, 1, false, true, true, false, false,
                  ineligibleSurvivors, out _),
            "abrupt host migration selected an AI, kicked, pending, or invalid survivor");
    }

    private static void TestGameModeHelper()
    {
        APIShared.MissionLifecycleService.Snapshot = default;
        Check(GameModeHelper.Capture().Kind == GameModeKind.Unknown, "No mission must not inherit stale game flags");
        var cases = new[] {
            (Enums.eGameTypeModes.GAMETYPE_CAMPAIGN, -1, -1, 0, GameModeKind.Campaign),
            (Enums.eGameTypeModes.GAMETYPE_MAP, -1, -1, 0, GameModeKind.StandaloneMission),
            (Enums.eGameTypeModes.GAMETYPE_TUTORIAL, -1, -1, 0, GameModeKind.Tutorial),
            (Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER, 0, -1, 0, GameModeKind.CustomGame),
            (Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER, 1, 0, 0, GameModeKind.VanillaTrail),
            (Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER, 1, 11, 0, GameModeKind.SandsOfTime),
            (Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER, 2, -1, 0, GameModeKind.CustomTrail),
            (Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER, 0, -1, 2, GameModeKind.CoopTrail)
        };
        foreach (var item in cases)
        foreach (bool multiplayer in new[] { false, true })
        foreach (bool save in new[] { false, true })
        {
            var data = new EngineInterface.LoadMapReturnData {
                game_type = (int)item.Item1, skirmishGameType = item.Item2,
                skirmishTrail = item.Item3, coopTrailID = item.Item4 };
            var captured = GameModeHelper.CaptureMission(multiplayer, save, 0, -1, false, data, GameModeKind.Unknown);
            Check(captured.Kind == item.Item5 && captured.IsRealMultiplayer == multiplayer &&
                captured.MultiplayerSave == (multiplayer && save), "Central mode capture confused mode, network role or save origin");
            APIShared.MissionLifecycleService.Snapshot = captured;
            Check(GameModeHelper.Capture().Kind == item.Item5, "Consumer did not read the central snapshot");
        }
        var incompleteCustomGameData = new EngineInterface.LoadMapReturnData
        {
            game_type = (int)Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER,
            skirmishGameType = -1,
            skirmishTrail = -1,
            coopTrailID = 0
        };
        GameplayModActivationProfile extraFeaturesProfile =
            SerpsModProfiles.GetProfile("ExtraFeatures_Serp", "Extra Features");
        GameplayModActivationProfile buildingCostsProfile =
            SerpsModProfiles.GetProfile("BuildingCosts_Serp", "Building Costs");
        GameplayFeatureActivationProfile lordHealthProfile =
            GameplayFeatureModePolicy.GetProfile("ExtraFeatures_Serp", GameplayFeatureId.LordHealthMultipliers);
        foreach (bool multiplayer in new[] { false, true })
        {
            GameModeSnapshot incompleteCustomGame = GameModeHelper.CaptureMission(
                multiplayer, false, 0, -1, false, incompleteCustomGameData, GameModeKind.CustomGame);
            Check(incompleteCustomGame.Kind == GameModeKind.CustomGame &&
                  GameplayModModePolicy.IsAllowed(extraFeaturesProfile, incompleteCustomGame, out _) &&
                  GameplayModModePolicy.IsAllowed(buildingCostsProfile, incompleteCustomGame, out _) &&
                  GameplayFeatureModePolicy.IsAllowed(lordHealthProfile, incompleteCustomGame, out _),
                $"NativeLoaded lost the authoritative {(multiplayer ? "multiplayer" : "local")} CustomGame intent");
        }
        GameModeSnapshot unknownIntent = GameModeHelper.CaptureMission(
            true, false, 0, -1, false, incompleteCustomGameData, GameModeKind.Unknown);
        Check(unknownIntent.Kind == GameModeKind.Unknown &&
              !GameplayModModePolicy.IsAllowed(extraFeaturesProfile, unknownIntent, out _),
            "Incomplete native mode evidence with no managed intent did not fail closed");
        GameModeSnapshot concreteCampaign = GameModeHelper.CaptureMission(
            true, false, 0, -1, false,
            new EngineInterface.LoadMapReturnData
            {
                game_type = (int)Enums.eGameTypeModes.GAMETYPE_CAMPAIGN,
                skirmishGameType = -1,
                skirmishTrail = -1,
                coopTrailID = 0
            },
            GameModeKind.CustomGame);
        Check(concreteCampaign.Kind == GameModeKind.Campaign,
            "Managed intent overrode concrete native campaign evidence");
        GameModeSnapshot concreteCoop = GameModeHelper.CaptureMission(
            true, false, 0, -1, false,
            new EngineInterface.LoadMapReturnData
            {
                game_type = (int)Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER,
                skirmishGameType = -1,
                skirmishTrail = -1,
                coopTrailID = 2
            },
            GameModeKind.CustomGame);
        Check(concreteCoop.Kind == GameModeKind.CoopTrail,
            "Managed CustomGame intent overrode concrete native Coop evidence");
        GameModeSnapshot incompleteCustomTrail = GameModeHelper.CaptureMission(
            false, false, 0, -1, false, incompleteCustomGameData, GameModeKind.CustomTrail);
        Check(incompleteCustomTrail.Kind == GameModeKind.CustomTrail,
            "Incomplete native mode evidence lost the authoritative CustomTrail intent");
        var editor = CaptureModeFixture(editor: true);
        Check(editor.Kind == GameModeKind.MapEditor, "Explicit editor evidence was lost");
        for (int coop = 1; coop <= 4; coop++)
        {
            var earlyCoop = GameModeHelper.CaptureMission(false, false, 0, -1, false, null, GameModeKind.CoopTrail, coop);
            Check(earlyCoop.Kind == GameModeKind.CoopTrail && earlyCoop.CoopTrailId == coop && !earlyCoop.AllowsRegularGameplayMods,
                "Early local coop initialization was mistaken for unrestricted custom gameplay");
        }
        var tutorial = GameModeHelper.CaptureMission(false, false, 0, -1, false,
            new EngineInterface.LoadMapReturnData { game_type = (int)Enums.eGameTypeModes.GAMETYPE_TUTORIAL }, GameModeKind.Tutorial);
        Check(!GameplayModModePolicy.IsAllowed(SerpsModProfiles.GetProfile("ExtraFeatures_Serp", "Extra"), tutorial, out _),
            "Recognizing tutorials silently enabled regular gameplay mods");
        foreach (bool restored in new[] { false, true })
        {
            var origin = new ExternalCustomizedOrigin(ExternalCustomizedOrigin.CoopTrail, -1, 2, 4, restored, true);
            Check(GameModeHelper.ResolveLaunchVariant(GameModeKind.CoopTrail, false, -1, -1, true, origin) ==
                (restored ? GameModeLaunchVariant.RestoredCustomizedSave : GameModeLaunchVariant.Customized),
                "Customize provenance lost its save/new-game distinction");
            Check(GameModeHelper.ExternalOriginMatchesEvidence(origin, GameModeKind.CoopTrail, -1, 3, -1, false, -1, -1) &&
                !GameModeHelper.ExternalOriginMatchesEvidence(origin, GameModeKind.CoopTrail, -1, 2, -1, false, -1, -1),
                "Coop provenance failed to distinguish zero-based provider IDs from one-based native trail IDs");
            Check(GameModeHelper.ResolveLaunchVariant(GameModeKind.Campaign, false, -1, -1, false, origin) == GameModeLaunchVariant.Standard,
                "A foreign Customize origin reclassified a campaign");
        }
        var builtIn = new ExternalCustomizedOrigin(ExternalCustomizedOrigin.VanillaTrail, 0, 2, 2, false, true, supportsBuiltInOrigins: true);
        Check(!GameModeHelper.ExternalOriginMatchesEvidence(builtIn, GameModeKind.VanillaTrail, 1, 0, 1, true, 0, 2) &&
            !GameModeHelper.ExternalOriginMatchesEvidence(builtIn, GameModeKind.VanillaTrail, 0, 0, 0, true, 0, 3),
            "Conflicting Vanilla trail or mission evidence was accepted");
        APIShared.MissionLifecycleService.Snapshot = default;
    }

    private static GameModeSnapshot CaptureModeFixture(bool multiplayer = false, bool editor = false) =>
        GameModeHelper.CaptureMission(multiplayer, false, 0, -1, editor,
            new EngineInterface.LoadMapReturnData { game_type = (int)Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER,
                skirmishGameType = (int)Enums.eSkirmishGameMode.SKIRMISH_GAME_CUSTOM, skirmishTrail = -1 },
            editor ? GameModeKind.MapEditor : GameModeKind.CustomGame);


    private static void TestGameplayFeatureModePolicy(string modGuid = null)
    {
        CrusaderDE.MainViewModel.Reset();
        GamePlayerManagerAPI.Instance.MapEditor = false;
        Platform_Multiplayer.Instance.activeLobby = null;
        Platform_Multiplayer.Instance.gameMembers = null;
        Director.instance = null;
        GameNetworkAPI.Networked = true;
        GameNetworkAPI.MultiplayerGame = false;
        GameData.Instance = new GameData
        {
            game_type = (int)Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER,
            SkirmishGameType = (int)Enums.eSkirmishGameMode.SKIRMISH_GAME_CUSTOM,
            coopTrailID = 0
        };

        GameModeSnapshot customGame = CaptureModeFixture();
        GameModeSnapshot[] customizedModes =
        {
            customGame.WithModeEvidenceForTests(GameModeKind.VanillaTrail, GameModeLaunchVariant.Customized, (int)GameTrailType.FirstEdition),
            customGame.WithModeEvidenceForTests(GameModeKind.CustomTrail, GameModeLaunchVariant.Customized, -1),
            customGame.WithModeEvidenceForTests(GameModeKind.CoopTrail, GameModeLaunchVariant.Customized, -1),
            customGame.WithModeEvidenceForTests(GameModeKind.SandsOfTime, GameModeLaunchVariant.Customized, (int)GameTrailType.SandsOne)
        };
        GameModeSnapshot[] recognizedDirectModes =
        {
            customGame.WithModeEvidenceForTests(GameModeKind.Campaign, GameModeLaunchVariant.Standard, -1),
            customGame.WithModeEvidenceForTests(GameModeKind.StandaloneMission, GameModeLaunchVariant.Standard, -1),
            customGame.WithModeEvidenceForTests(GameModeKind.VanillaTrail, GameModeLaunchVariant.Standard, (int)GameTrailType.FirstEdition),
            customGame.WithModeEvidenceForTests(GameModeKind.CustomTrail, GameModeLaunchVariant.Standard, -1),
            customGame.WithModeEvidenceForTests(GameModeKind.CoopTrail, GameModeLaunchVariant.Standard, -1),
            customGame.WithModeEvidenceForTests(GameModeKind.SandsOfTime, GameModeLaunchVariant.Standard, (int)GameTrailType.SandsOne)
        };
        GameModeSnapshot conflicting =
            customGame.WithModeEvidenceForTests(GameModeKind.CustomGame, GameModeLaunchVariant.Standard, -1, true);

        GameNetworkAPI.MultiplayerGame = true;
        GameModeSnapshot realMultiplayerCustomGame = CaptureModeFixture(multiplayer: true);
        GameModeSnapshot[] realMultiplayerCustomizedModes =
        {
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.VanillaTrail, GameModeLaunchVariant.Customized, (int)GameTrailType.FirstEdition),
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.CustomTrail, GameModeLaunchVariant.Customized, -1),
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.CoopTrail, GameModeLaunchVariant.Customized, -1),
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.SandsOfTime, GameModeLaunchVariant.Customized, (int)GameTrailType.SandsOne)
        };
        GameModeSnapshot[] realMultiplayerDirectModes =
        {
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.Campaign, GameModeLaunchVariant.Standard, -1),
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.StandaloneMission, GameModeLaunchVariant.Standard, -1),
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.VanillaTrail, GameModeLaunchVariant.Standard, (int)GameTrailType.FirstEdition),
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.CustomTrail, GameModeLaunchVariant.Standard, -1),
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.CoopTrail, GameModeLaunchVariant.Standard, -1),
            realMultiplayerCustomGame.WithModeEvidenceForTests(GameModeKind.SandsOfTime, GameModeLaunchVariant.Standard, (int)GameTrailType.SandsOne)
        };
        GameNetworkAPI.MultiplayerGame = false;
        GamePlayerManagerAPI.Instance.MapEditor = true;
        GameModeSnapshot editor = CaptureModeFixture(editor: true);
        GamePlayerManagerAPI.Instance.MapEditor = false;

        var owners = new Dictionary<GameplayFeatureId, string>
        {
            { GameplayFeatureId.BuildingCostTooltip, "BuildingCosts_Serp" },
            { GameplayFeatureId.BuildingLimitEnforcement, "BuildingLimit_Serp" },
            { GameplayFeatureId.UnitCostEnforcement, "UnitCosts_Serp" },
            { GameplayFeatureId.UnitLimitEnforcement, "UnitLimit_Serp" },
            { GameplayFeatureId.LordHealthMultipliers, "ExtraFeatures_Serp" },
            { GameplayFeatureId.EndlessExtremePowersRecharge, "CheatMod_Serp" },
            { GameplayFeatureId.RandomEventsRuntime, "RandomEvents_Serp" },
            { GameplayFeatureId.ImprovedHunterTargetSelection, "ImprovedHunters_Serp" },
            { GameplayFeatureId.ImprovedHunterPathfinding, "ImprovedHunters_Serp" },
            { GameplayFeatureId.ImprovedHunterWildlifeRange, "ImprovedHunters_Serp" },
            { GameplayFeatureId.CastleSpawning, "CastlePlanner_Serp" },
            { GameplayFeatureId.FreeCastlePreview, "CastlePlanner_Serp" },
            { GameplayFeatureId.CastleBlueprints, "CastlePlanner_Serp" },
            { GameplayFeatureId.SpectatorGameplayActions, "Spectator_Serp" },
            { GameplayFeatureId.SpectatorStatistics, "Spectator_Serp" }
        };
        var editorAllowed = new HashSet<GameplayFeatureId>
        {
            GameplayFeatureId.CastleBlueprints
        };
        // Improved Hunters is allowed in real multiplayer, see ImprovedHunters/UpdateToNewDLL.md.
        var multiplayerBlocked = new HashSet<GameplayFeatureId>
        {
            GameplayFeatureId.SpectatorGameplayActions
        };

        GameplayModActivationProfile castlePlannerProfile =
            SerpsModProfiles.GetProfile("CastlePlanner_Serp", "Castle Planner");
        Check(recognizedDirectModes.All(mode =>
                  !GameplayModModePolicy.IsAllowed(castlePlannerProfile, mode, out _)),
            "CastlePlanner's general gameplay functions were enabled by the Blueprint-only direct-mode exception");

        foreach (KeyValuePair<GameplayFeatureId, string> entry in owners)
        {
            if (modGuid != null && entry.Value != modGuid) continue;
            GameplayFeatureActivationProfile profile =
                GameplayFeatureModePolicy.GetProfile(entry.Value, entry.Key);
            Check(GameplayFeatureModePolicy.IsAllowed(profile, customGame, out _) &&
                  customizedModes.All(mode => GameplayFeatureModePolicy.IsAllowed(profile, mode, out _)),
                $"feature policy rejected a regular gameplay context for {entry.Key}");
            bool allRecognizedModesAllowed = entry.Key == GameplayFeatureId.CastleBlueprints ||
                entry.Key == GameplayFeatureId.SpectatorStatistics ||
                entry.Key == GameplayFeatureId.ImprovedHunterWildlifeRange;
            Check(recognizedDirectModes.All(mode =>
                      GameplayFeatureModePolicy.IsAllowed(profile, mode, out _) == allRecognizedModesAllowed) &&
                  !GameplayFeatureModePolicy.IsAllowed(profile, default, out _) &&
                  !GameplayFeatureModePolicy.IsAllowed(profile, conflicting, out _),
                $"feature direct-mode or fail-closed policy is incorrect for {entry.Key}");
            Check(GameplayFeatureModePolicy.IsAllowed(profile, editor, out _) == editorAllowed.Contains(entry.Key),
                $"feature editor policy is incorrect for {entry.Key}");
            Check(GameplayFeatureModePolicy.IsAllowed(profile, realMultiplayerCustomGame, out _) == !multiplayerBlocked.Contains(entry.Key),
                $"feature multiplayer policy is incorrect for {entry.Key}");
            Check(realMultiplayerCustomizedModes.All(mode =>
                      GameplayFeatureModePolicy.IsAllowed(profile, mode, out _) == !multiplayerBlocked.Contains(entry.Key)),
                $"feature customize multiplayer policy is incorrect for {entry.Key}");
            Check(realMultiplayerDirectModes.All(mode =>
                      GameplayFeatureModePolicy.IsAllowed(profile, mode, out _) ==
                      allRecognizedModesAllowed),
                $"feature direct-mode multiplayer policy is incorrect for {entry.Key}");
        }

        var spectatorActions = GameplayFeatureModePolicy.GetProfile("Spectator_Serp", GameplayFeatureId.SpectatorGameplayActions);
        var spectatorStatistics = GameplayFeatureModePolicy.GetProfile("Spectator_Serp", GameplayFeatureId.SpectatorStatistics);
        foreach (GameModeSnapshot trail in recognizedDirectModes.Where(mode => mode.Kind != GameModeKind.Campaign &&
                     mode.Kind != GameModeKind.StandaloneMission))
        {
            foreach (GameModeLaunchVariant variant in new[] { GameModeLaunchVariant.Standard, GameModeLaunchVariant.RestoredCustomizedSave })
            {
                var saved = trail.WithModeEvidenceForTests(trail.Kind, variant, trail.EventTrailType);
                var restarted = customGame.WithRestartProvenance(saved);
                bool allowActions = variant == GameModeLaunchVariant.RestoredCustomizedSave;
                Check(GameplayFeatureModePolicy.IsAllowed(spectatorActions, saved, out _) == allowActions &&
                      GameplayFeatureModePolicy.IsAllowed(spectatorActions, restarted, out _) == allowActions &&
                      GameplayFeatureModePolicy.IsAllowed(spectatorStatistics, saved, out _) &&
                      GameplayFeatureModePolicy.IsAllowed(spectatorStatistics, restarted, out _),
                    $"Spectator lost save/restart provenance for {trail.Kind} ({variant})");
            }
        }
        var tutorial = customGame.WithModeEvidenceForTests(GameModeKind.Tutorial, GameModeLaunchVariant.Standard, -1);
        Check(!GameplayFeatureModePolicy.IsAllowed(spectatorActions, tutorial, out _) &&
              !GameplayFeatureModePolicy.IsAllowed(spectatorStatistics, tutorial, out _),
            "Spectator gave a gameplay or statistics grant to the tutorial");

        bool wrongOwnerRejected = false;
        try
        {
            GameplayFeatureModePolicy.GetProfile(
                "ExtraFeatures_Serp",
                GameplayFeatureId.BuildingCostTooltip);
        }
        catch (ArgumentOutOfRangeException)
        {
            wrongOwnerRejected = true;
        }
        Check(wrongOwnerRejected, "feature policy accepted a mismatched mod GUID");
        Check(!GameplayFeatureModePolicy.IsAllowed(
                  "ExtraFeatures_Serp",
                  GameplayFeatureId.BuildingCostTooltip,
                  customGame) &&
              !GameplayFeatureModePolicy.IsAllowed(
                  "BuildingCosts_Serp",
                  (GameplayFeatureId)int.MaxValue,
                  customGame),
            "feature policy evaluation did not fail closed for an unknown GUID/feature pair");

        GameplayFeatureModePolicy.ResetLoggedDecisionsForTests();
        Check(GameplayFeatureModePolicy.RecordDecisionForTests(GameplayFeatureId.RandomEventsRuntime, false) &&
              !GameplayFeatureModePolicy.RecordDecisionForTests(GameplayFeatureId.RandomEventsRuntime, false) &&
              GameplayFeatureModePolicy.RecordDecisionForTests(GameplayFeatureId.RandomEventsRuntime, true) &&
              !GameplayFeatureModePolicy.RecordDecisionForTests(GameplayFeatureId.RandomEventsRuntime, true),
            "feature decision logging was not deduplicated by effective mode decision");
    }

    private static void TestStartConditionsMapSessionState()
    {
        var state = new StartConditions.StartConditionsMapSessionState();
        Check(state.TryBeginNewMap() && state.IsHandled && !state.TryBeginNewMap(),
            "StartConditions allowed duplicate handling within one map");
        state.Reset();
        Check(state.TryBeginNewMap(),
            "StartConditions did not handle the next allowed map after an unload or gate reset");
        state.Reset();
        state.MarkSaveLoaded();
        Check(state.IsHandled && !state.TryBeginNewMap(),
            "StartConditions treated a loaded save as a fresh map");
        state.Reset();
        Check(!state.IsHandled && state.TryBeginNewMap(),
            "StartConditions did not recover after an allowed-blocked-allowed sequence");
    }

    private static void TestStartGoldPolicy()
    {
        Check(StartConditions.StartGoldPolicy.IsValidConfiguredValue(-1) &&
              StartConditions.StartGoldPolicy.IsValidConfiguredValue(0) &&
              StartConditions.StartGoldPolicy.IsValidConfiguredValue(StartConditions.StartGoldPolicy.MaximumGold),
            "StartConditions rejected valid signed start-gold boundaries");
        Check(!StartConditions.StartGoldPolicy.IsValidConfiguredValue(-2) &&
              !StartConditions.StartGoldPolicy.IsValidConfiguredValue(StartConditions.StartGoldPolicy.MaximumGold + 1) &&
              !StartConditions.StartGoldPolicy.IsValidConfiguredValue(int.MaxValue),
            "StartConditions accepted invalid or overflowing start-gold values");
    }

    private static void TestNoKillRewardHostSettings()
    {
        // Limited integration guardrail. Production behavior, migration and persistence
        // execute in ExtraFeatures.PresetTests; generated native stubs execute separately.
        string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
        string viewModel = File.ReadAllText(Path.Combine(root, "ExtraFeatures", "src", "ExtraFeaturesViewModel.KillReward.cs"));
        string runtime = File.ReadAllText(Path.Combine(root, "ExtraFeatures", "src", "ExtraFeaturesRuntime.cs"));
        string xaml = File.ReadAllText(Path.Combine(root, "ExtraFeatures", "Override", "ScriptExtenderUI", "ExtraFeaturesSettings.xaml"));
        foreach (string role in new[] { "Human", "AI" })
        foreach (string kind in new[] { "Gold", "Goods", "GoldMaximum" })
        {
            string property = "KillReward" + kind + role;
            Check(viewModel.Contains("[SyncHostOnly] public int " + property), property + " is host synchronized");
            Check(xaml.Contains("{Binding " + property + (kind == "GoldMaximum" ? "Text" : "") + ", Mode=TwoWay"), property + " is bound in the table");
            Check(runtime.Contains("settings." + property), property + " reaches the permanent hook");
        }
        Check(runtime.Contains("noKillRewardHook.Configure("), "Victory loot updates permanent hook configuration");
        Check(xaml.Contains("{Binding CanConfigureKillReward}"), "Victory loot respects mission and host editor locking");
    }

    private static void TestP2aMigrationContracts()
    {
        string workspaceRoot = Path.GetFullPath(
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
        string[,] mods =
        {
            { "BuildingCosts", "BuildingCostsPlugin.cs", "BuildingCosts_Serp" },
            { "BuildingLimit", "BuildingLimitPlugin.cs", "BuildingLimit_Serp" },
            { "CheatMod", "CheatModPlugin.cs", "CheatMod_Serp" },
            { "UnitCosts", "UnitCostsPlugin.cs", "UnitCosts_Serp" },
            { "UnitLimit", "UnitLimitPlugin.cs", "UnitLimit_Serp" },
        };

        for (int index = 0; index < mods.GetLength(0); index++)
        {
            string mod = mods[index, 0];
            string pluginSource = File.ReadAllText(Path.Combine(
                workspaceRoot,
                mod,
                "src",
                mods[index, 1]));
            string projectSource = File.ReadAllText(Path.Combine(
                workspaceRoot,
                mod,
                mod + ".csproj"));
            string manifestPath = Path.Combine(
                workspaceRoot,
                mod,
                "BepInEx",
                "plugins",
                mods[index, 2],
                "info.json");
            var manifest = DependencyFreeJson.Parse(File.ReadAllText(manifestPath))
                as Dictionary<string, object>;
            string minimumExtenderVersion = string.Empty;
            if (manifest != null &&
                manifest.TryGetValue("MinimumScriptExtenderVersion", out object minimumValue))
            {
                minimumExtenderVersion = minimumValue as string ?? string.Empty;
            }

            Check((minimumExtenderVersion.Length == 0 ||
                   pluginSource.Contains($"[BepInDependency(ScriptExtenderGuid, \"{minimumExtenderVersion}\")]")) &&
                  pluginSource.Contains("OnCrusaderLibraryLoaded(CrusaderLibraryLoadContext context)") &&
                  !pluginSource.Contains("OnCrusaderLibraryLoaded(IntPtr") &&
                  !projectSource.Contains("Zhuqiaomon"),
                mod + " does not use the manifest-selected Script Extender load contract");
            Check(manifest != null &&
                  manifest.TryGetValue("NetworkMode", out object networkMode) &&
                  Convert.ToInt64(networkMode) == 1,
                mod + " manifest has inconsistent NetworkMode metadata");
        }

        string buildingLimitCache = File.ReadAllText(Path.Combine(
            workspaceRoot,
            "BuildingLimit",
            "src",
            "ActiveBuildingCache.cs"));
        Check(!buildingLimitCache.Contains("args.BuildingId + 1"),
            "BuildingLimit retains the obsolete pre-1.45 OnTogglePause index correction");
    }

    private static void TestGameplayGateSourceIntegration()
    {
        string workspaceRoot = Path.GetFullPath(
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
        string[,] gameplayMods =
        {
            { "BuildingCosts", "BuildingCostsRuntime.cs", "BuildingCosts_Serp" },
            { "BuildingLimit", "BuildingLimitRuntime.cs", "BuildingLimit_Serp" },
            { "CastlePlanner", "CastlePlannerPlugin.cs", "CastlePlanner_Serp" },
            { "CheatMod", "CheatModRuntime.cs", "CheatMod_Serp" },
            { "ExtraFeatures", "ExtraFeaturesRuntime.cs", "ExtraFeatures_Serp" },
            { "ExtremePowers", "ExtremePowersPlugin.cs", "ExtremePowers_Serp" },
            { "ImprovedHunters", "ImprovedHuntersRuntime.cs", "ImprovedHunters_Serp" },
            { "RandomEvents", "RandomEventsRuntime.cs", "RandomEvents_Serp" },
            { "StartConditions", "StartConditionsRuntime.cs", "StartConditions_Serp" },
            { "UnitCosts", "UnitCostsRuntime.cs", "UnitCosts_Serp" },
            { "UnitLimit", "UnitLimitRuntime.cs", "UnitLimit_Serp" }
        };
        var foreignProfile = new GameplayModActivationProfile("Foreign.Author.Policy", "Foreign policy",
            GameplayModAllowedContext.CustomGame | GameplayModAllowedContext.MapEditor, allowRealMultiplayer: false);
        Check(GameplayModModePolicy.IsAllowed(foreignProfile, CaptureModeFixture(editor: true), out _),
            "foreign caller-defined profile must permit its chosen editor context");
        Check(!GameplayModModePolicy.IsAllowed(foreignProfile, default(GameModeSnapshot), out _),
            "foreign optional profile must reject unknown contexts");
        Check(!GameplayModModePolicy.IsAllowed(foreignProfile, CaptureModeFixture(multiplayer: true), out string multiplayerReason) &&
              multiplayerReason == "profile-does-not-allow-real-multiplayer",
            "foreign profile must reject real multiplayer even when its game context is permitted");
        Check(GameplayModModePolicy.IsAllowed(foreignProfile, CaptureModeFixture(), out _),
            "foreign profile must continue permitting ordinary local custom games");
        for (int index = 0; index < gameplayMods.GetLength(0); index++)
        {
            GameplayModActivationProfile profile = SerpsModProfiles.GetProfile(
                gameplayMods[index, 2], gameplayMods[index, 0]);
            Check(profile.ModGuid == gameplayMods[index, 2] &&
                  GameplayModModePolicy.IsAllowed(profile, CaptureModeFixture(), out _) &&
                  GameplayModModePolicy.IsAllowed(profile, CaptureModeFixture(editor: true), out _) &&
                  !GameplayModModePolicy.IsAllowed(profile, default(GameModeSnapshot), out _),
                gameplayMods[index, 0] + " permission profile changed during ownership migration");
        }

        string startConditionsRuntime = File.ReadAllText(
            Path.Combine(workspaceRoot, "StartConditions", "src", "StartConditionsRuntime.cs"));
        Check(startConditionsRuntime.Contains("GameplayModActivationGate.IsAllowed &&") &&
              startConditionsRuntime.Contains("ResetMapSession();") &&
              !startConditionsRuntime.Contains("handledCurrentMap"),
            "StartConditions mode precedence or map-session reset regressed");

        string hudCoordinatorSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "APIShared", "src", "Presentation", "TroopActions", "TroopActionHud.cs"));
        string bugfixRuntimeSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "BugfixesAndQoL", "src", "Core/Bootstrap/BugfixesAndQoLRuntime.cs"));
        string assassinClimbSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "Pathfinding", "src", "Assassins/AssassinClimbRuntime.cs"));
        Check(hudCoordinatorSource.Contains("A direct editor launch can build the HUD") &&
              bugfixRuntimeSource.Contains("BeginGameplaySession") &&
              bugfixRuntimeSource.Contains("Subscribe(_ => EndGameplaySession())") &&
              !bugfixRuntimeSource.Contains("BeginEditorMapIfApplicable") &&
              assassinClimbSource.Contains("initialized = true;") &&
              assassinClimbSource.Contains("RefreshButtonVisibility();") &&
              assassinClimbSource.Contains("TryRegisterBeforeRender") &&
              assassinClimbSource.Contains("UpdatePresentationDemand()") &&
              assassinClimbSource.Contains("lastRenderFrame == Time.frameCount") &&
              assassinClimbSource.Contains("APIShared.LocalSelectionAPI.TryCapture(") &&
              assassinClimbSource.Contains("editor && (!hasSnapshot || selected.Count > 0)") &&
              assassinClimbSource.Contains("RefreshButtonVisibilityCore(troopPanel, force: false)"),
            "direct-editor Assassin HUD bootstrap regressed");
    }

    private static void TestSurrenderAndStatisticsSettingAndPolicy()
    {
        const int testLordUnitId = 120;
        const int testLordGlobalId = 8120;
        var validLord = new SurrenderLordSnapshot(2, testLordUnitId, testLordGlobalId, 2, true);
        var missingLord = new SurrenderLordSnapshot(2, -1, -1, -1, false);
        var deadLord = new SurrenderLordSnapshot(2, testLordUnitId, testLordGlobalId, 2, false);
        var foreignLord = new SurrenderLordSnapshot(2, testLordUnitId, testLordGlobalId, 3, true);

        Check(LordUnitControlsPolicy.CanActivate(
                true, true, true, false, false, 1, testLordUnitId, 2, validLord),
            "full Lord troop HUD rejected the sole selected local Lord");
        Check(!LordUnitControlsPolicy.CanActivate(
                true, true, true, false, false, 2, testLordUnitId, 2, validLord),
            "Lord-only HUD mode accepted a mixed selection");
        Check(!LordUnitControlsPolicy.CanActivate(
                true, true, true, false, false, 1, testLordUnitId + 1, 2, validLord),
            "Lord-only HUD mode accepted a non-Lord selected unit");
        Check(!LordUnitControlsPolicy.CanActivate(
                true, true, true, false, false, 1, testLordUnitId, 3, validLord),
            "Lord-only HUD mode accepted another player's Lord");
        Check(!LordUnitControlsPolicy.CanActivate(
                true, true, true, false, true, 1, testLordUnitId, 2, validLord),
            "Lord-only HUD mode appeared for a spectator");
        Check(LordUnitControlsPolicy.CanActivate(
                true, true, false, true, false, 1, testLordUnitId, 2, validLord),
            "full Lord troop HUD rejected the controlled player's Lord in the map editor");
        Check(!LordUnitControlsPolicy.CanActivate(
                true, true, false, true, false, 1, testLordUnitId, 3, validLord),
            "Lord-only HUD mode accepted another player's Lord in the map editor");
        Check(!LordUnitControlsPolicy.CanActivate(
                true, true, true, false, false, 1, testLordUnitId, 2, deadLord),
            "Lord-only HUD mode accepted a dead Lord");
        Check(LordUnitControlsPolicy.CanShowDisband(true, true, false) &&
              !LordUnitControlsPolicy.CanShowDisband(true, false, false) &&
              !LordUnitControlsPolicy.CanShowDisband(true, true, true),
            "Lord disband visibility ignored surrender availability");
        Check(LordUnitControlsPolicy.ShouldReturnToDefaultHud(true, true, false) &&
              !LordUnitControlsPolicy.ShouldReturnToDefaultHud(false, true, false) &&
              !LordUnitControlsPolicy.ShouldReturnToDefaultHud(true, false, false) &&
              !LordUnitControlsPolicy.ShouldReturnToDefaultHud(true, true, true),
            "Lord troop HUD default-HUD transition policy was incorrect");
        Check(LordUnitControlsPolicy.GetDisbandAction(true, true, true, false, true) ==
              LordDisbandAction.RequestSurrender,
            "sole controlled Lord did not route Disband to synchronized surrender");
        Check(LordUnitControlsPolicy.GetDisbandAction(true, false, true, true, true) ==
              LordDisbandAction.UseVanilla,
            "validated mixed Lord selection did not retain Vanilla disband");
        Check(LordUnitControlsPolicy.GetDisbandAction(true, false, true, true, false) ==
              LordDisbandAction.RejectUnsafeMixedSelection,
            "unvalidated mixed Lord selection did not fail closed");
        Check(LordUnitControlsPolicy.GetDisbandAction(false, true, true, false, false) ==
              LordDisbandAction.UseVanilla &&
              LordUnitControlsPolicy.GetDisbandAction(true, false, false, true, false) ==
              LordDisbandAction.UseVanilla,
            "disabled or Lord-free selections did not remain Vanilla");
        Check(LordUnitControlsPolicy.GetStanceTooltipAction(true, "GuardStanceButton") ==
              LordStanceTooltipAction.ShowVanillaBehavior,
            "Lord guard stance did not select the custom Vanilla-behavior rollover");
        Check(LordUnitControlsPolicy.GetStanceTooltipAction(true, "DefensiveStanceButton") ==
              LordStanceTooltipAction.UseVanillaStandGround &&
              LordUnitControlsPolicy.GetStanceTooltipAction(true, "AggressiveStanceButton") ==
              LordStanceTooltipAction.UseVanillaStandGround,
            "non-zero Lord stances did not select Vanilla's stand-ground rollover");
        Check(LordUnitControlsPolicy.GetStanceTooltipAction(false, "GuardStanceButton") ==
              LordStanceTooltipAction.UseVanilla &&
              LordUnitControlsPolicy.GetStanceTooltipAction(true, "UnitAttackHere") ==
              LordStanceTooltipAction.UseVanilla &&
              LordUnitControlsPolicy.GetStanceTooltipAction(true, null) ==
              LordStanceTooltipAction.UseVanilla,
            "normal troop, unrelated, or invalid rollovers did not remain Vanilla");

        Check(SurrenderPolicy.CanShowButton(true, true, false, false, validLord),
            "surrender button rejected an active player with a living lord");
        Check(!SurrenderPolicy.CanShowButton(false, true, false, false, validLord),
            "disabled surrender setting exposed the button");
        Check(!SurrenderPolicy.CanShowButton(true, true, false, false, missingLord),
            "surrender button accepted a missing lord");
        Check(!SurrenderPolicy.CanShowButton(true, true, false, false, deadLord),
            "surrender button accepted a dead lord");
        Check(!SurrenderPolicy.CanShowButton(true, true, false, false, foreignLord),
            "surrender button accepted a foreign lord");
        Check(!SurrenderPolicy.CanShowButton(true, true, true, false, validLord),
            "surrender button appeared in the map editor");
        Check(!SurrenderPolicy.CanShowButton(true, true, false, true, validLord),
            "surrender button appeared for a spectator");
        Check(!SurrenderPolicy.CanEnableButton(true, true, false),
            "multiplayer surrender remained enabled without Chore transport");
        Check(SurrenderPolicy.CanEnableButton(true, false, false),
            "singleplayer surrender incorrectly required Chore transport");

        Check(SurrenderPolicy.CanAcceptRequest(true, true, true, true, true, validLord),
            "host rejected an authenticated human surrender request");
        Check(!SurrenderPolicy.CanAcceptRequest(true, true, true, false, true, validLord),
            "host accepted an unknown surrender sender");
        Check(!SurrenderPolicy.CanAcceptRequest(true, true, true, true, false, validLord),
            "host accepted a non-human surrender sender");
        Check(!SurrenderPolicy.CanAcceptRequest(true, true, false, true, true, validLord),
            "non-host accepted a surrender request");

        Check(SurrenderPolicy.IsChoreDelivery(false),
            "surrender execution rejected Chore delivery without a Steam sender");
        Check(!SurrenderPolicy.IsChoreDelivery(true),
            "surrender execution accepted direct non-Chore delivery with a Steam sender");
        Check(SurrenderPolicy.CanExecute(2, validLord, testLordUnitId),
            "valid surrender execution was rejected");
        Check(!SurrenderPolicy.CanExecute(3, validLord, testLordUnitId),
            "forged player ID was accepted");
        Check(!SurrenderPolicy.CanExecute(0, validLord, testLordUnitId),
            "invalid surrender player slot was accepted");
        Check(!SurrenderPolicy.CanExecute(2, deadLord, testLordUnitId),
            "dead surrender lord was accepted");
        Check(!SurrenderPolicy.CanExecute(2, foreignLord, testLordUnitId),
            "foreign surrender lord was accepted");
        Check(!SurrenderPolicy.CanExecute(2, validLord, testLordUnitId - 1),
            "mismatched local global-ID resolution was accepted");

        var request = new SurrenderRequestPacket { ProtocolVersion = 1, RequestId = 17 };
        SurrenderRequestPacket requestRoundTrip = MessagePackSerializer.Deserialize<SurrenderRequestPacket>(
            MessagePackSerializer.Serialize(request));
        Check(requestRoundTrip.ProtocolVersion == 1 && requestRoundTrip.RequestId == 17,
            "surrender request packet did not round-trip");
        Check(typeof(SurrenderRequestPacket).GetFields().All(field => field.Name != "PlayerId"),
            "client surrender request contains a target player ID");

        var execution = new SurrenderExecutionPacket
        {
            PlayerId = 2
        };
        SurrenderExecutionPacket executionRoundTrip = MessagePackSerializer.Deserialize<SurrenderExecutionPacket>(
            MessagePackSerializer.Serialize(execution));
        Check(executionRoundTrip.PlayerId == 2,
            "surrender execution packet did not round-trip");
        byte[] observedSurrenderBody = MessagePackSerializer.Serialize(new SurrenderExecutionPacket
        {
            PlayerId = 1
        });
        Check(observedSurrenderBody.SequenceEqual(new byte[] { 0x01 }),
            "surrender execution body is no longer the expected one-byte minimal payload");

        string pluginPath = Path.Combine(PresetFixtureInstallRoot, "SurrenderAndStatisticsSetting.dll");
        string settingsPath = new PersonalSettingsPaths(Path.Combine(PresetFixtureInstallRoot, "TestPlugin.dll"), "Tests.SurrenderAndStatisticsSettingTest").SettingsFile;
        if (File.Exists(settingsPath))
            File.Delete(settingsPath);

        GameNetworkAPI.Networked = true;
        GameNetworkAPI.MultiplayerGame = true;
        GameNetworkAPI.LocalHost = true;
        var setting = new SurrenderAndStatisticsSettingViewModel();
        setting.PreparePresets(null, pluginPath, "SurrenderAndStatisticsSettingTest");
        setting.ActivatePresets();
        Check(setting.EnableGatehouseLivingCaptureFix, "gatehouse fix did not default to true" );
        Check(setting.EnableDrawbridgeDestructionFix, "drawbridge fix did not default to true" );
        Check(setting.EnableTreeBlightDecayFix, "tree-blight decay fix did not default to true" );
        Check(setting.EnableAssassinGatehouseClimbFix, "gatehouse fix did not default to true" );
        Check(setting.EnableAiFixes, "EnableAiFixes did not default to true");
        Check(setting.EnableSurrenderAndStatistics, "EnableSurrenderAndStatistics did not default to true");
        Check(setting.EnableLordUnitControls, "EnableLordUnitControls did not default to true");
        Check(setting.EnableAbruptHostMigrationFix,
            "EnableAbruptHostMigrationFix did not default to true");
        Check(setting.EnableReturnToMultiplayerLobby,
            "EnableReturnToMultiplayerLobby did not default to true");
        Check(setting.AllowFullAiMultiplayerLobby,
            "AllowFullAiMultiplayerLobby did not default to true");
        Check(typeof(SurrenderAndStatisticsSettingViewModel).GetProperty("EnableSurrender") == null,
            "obsolete EnableSurrender property remains present");
        setting.EnableGatehouseLivingCaptureFix = false;
        setting.EnableDrawbridgeDestructionFix = false;
        setting.EnableTreeBlightDecayFix = false;
        setting.EnableAssassinGatehouseClimbFix = false;
        setting.EnableAiFixes = false;
        setting.EnableSurrenderAndStatistics = false;
        setting.EnableLordUnitControls = false;
        setting.EnableAbruptHostMigrationFix = false;
        setting.EnableReturnToMultiplayerLobby = false;
        setting.AllowFullAiMultiplayerLobby = false;
        Check(!setting.EnableGatehouseLivingCaptureFix, "gatehouse false did not round-trip through presets");
        Check(!setting.EnableDrawbridgeDestructionFix, "drawbridge false did not round-trip through presets");
        Check(!setting.EnableTreeBlightDecayFix, "tree-blight decay false did not round-trip through presets");
        Check(!setting.EnableAssassinGatehouseClimbFix, "gatehouse false did not round-trip through presets");
        Check(!setting.EnableAiFixes, "EnableAiFixes did not round-trip through presets");
        Check(!setting.EnableSurrenderAndStatistics, "shared host value did not round-trip through presets");
        Check(!setting.EnableLordUnitControls, "Lord-controls host value did not round-trip through presets");
        Check(!setting.EnableAbruptHostMigrationFix,
            "abrupt host-migration value did not round-trip through presets");
        Check(!setting.EnableReturnToMultiplayerLobby,
            "lobby-return host value did not round-trip through presets");
        Check(!setting.AllowFullAiMultiplayerLobby,
            "full-AI-lobby host value did not round-trip through presets");

        Dictionary<string, byte[]> stalePayload =
            MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(File.ReadAllBytes(settingsPath));
        Dictionary<string, byte[]> stalePreset =
            MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(stalePayload["__SerpCurrentSettings"]);
        // Keep this stale-property fixture independent from the preceding live working-state checks.
        stalePreset[nameof(setting.EnableAiFixes)] = MessagePackSerializer.Serialize(false);
        stalePreset[nameof(setting.EnableSurrenderAndStatistics)] = MessagePackSerializer.Serialize(false);
        stalePreset["EnableCustomLordExtendedPackages"] = MessagePackSerializer.Serialize(true);
        stalePayload["__SerpCurrentSettings"] = MessagePackSerializer.Serialize(stalePreset);
        File.WriteAllBytes(settingsPath, MessagePackSerializer.Serialize(stalePayload));
        bool storedAiFixes = MessagePackSerializer.Deserialize<bool>(stalePreset[nameof(setting.EnableAiFixes)]);
        bool storedSurrender = MessagePackSerializer.Deserialize<bool>(stalePreset[nameof(setting.EnableSurrenderAndStatistics)]);
        Check(!storedAiFixes && !storedSurrender,
            $"the stale-key fixture lost the current preset values before reload " +
            $"(EnableAiFixes={storedAiFixes}, EnableSurrenderAndStatistics={storedSurrender})");

        var migratedSetting = new SurrenderAndStatisticsSettingViewModel();
        migratedSetting.PreparePresets(null, pluginPath, "SurrenderAndStatisticsSettingTest");
        migratedSetting.ActivatePresets();
        Check(!migratedSetting.EnableAiFixes && !migratedSetting.EnableSurrenderAndStatistics,
            $"an obsolete Custom Lord preset key prevented current settings from loading " +
            $"(EnableAiFixes={migratedSetting.EnableAiFixes}, " +
            $"EnableSurrenderAndStatistics={migratedSetting.EnableSurrenderAndStatistics}, " +
            $"SelectedPreset={migratedSetting.SelectedPreset})");
        Check(!migratedSetting.EnableGatehouseLivingCaptureFix, "stored gatehouse false did not survive reload");
        Check(!migratedSetting.EnableDrawbridgeDestructionFix, "stored drawbridge false did not survive reload");
        Check(!migratedSetting.EnableTreeBlightDecayFix, "stored tree-blight decay false did not survive reload");
        Check(!migratedSetting.EnableAssassinGatehouseClimbFix, "stored gatehouse false did not survive reload");
        stalePreset.Remove(nameof(setting.EnableGatehouseLivingCaptureFix));
        stalePreset.Remove(nameof(setting.EnableDrawbridgeDestructionFix));
        stalePreset.Remove(nameof(setting.EnableTreeBlightDecayFix));
        stalePreset.Remove(nameof(setting.EnableAssassinGatehouseClimbFix));
        stalePayload["__SerpCurrentSettings"] = MessagePackSerializer.Serialize(stalePreset);
        File.WriteAllBytes(settingsPath, MessagePackSerializer.Serialize(stalePayload));
        var missingGatehouseSetting = new SurrenderAndStatisticsSettingViewModel();
        missingGatehouseSetting.PreparePresets(null, pluginPath, "SurrenderAndStatisticsSettingTest");
        missingGatehouseSetting.ActivatePresets();
        Check(missingGatehouseSetting.EnableGatehouseLivingCaptureFix, "missing gatehouse preset key did not retain true default");
        Check(missingGatehouseSetting.EnableDrawbridgeDestructionFix, "missing drawbridge preset key did not retain true default");
        Check(missingGatehouseSetting.EnableTreeBlightDecayFix, "missing tree-blight decay preset key did not retain true default");
        Check(missingGatehouseSetting.EnableAssassinGatehouseClimbFix, "missing gatehouse preset key did not retain true default");
        string workspaceRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
        string bugfixesViewModelSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "BugfixesAndQoL", "src", "Settings/BugfixesAndQoLViewModel.cs"));
        Check(!bugfixesViewModelSource.Contains("EnableCustomLordExtendedPackages"),
            "the obsolete Custom Lord package setting remains in the BugfixesAndQoL view model");
        string normalizedBugfixesViewModelSource = bugfixesViewModelSource.Replace(Environment.NewLine, "\n");
        string pathfindingViewModelSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "Pathfinding", "src", "Settings/PathfindingViewModel.cs"));
        Check(pathfindingViewModelSource.Contains("private bool enableAllMeleeAttack = false;") &&
              pathfindingViewModelSource.Contains("[SyncHostOnly] public bool EnableAllMeleeAttack") &&
              pathfindingViewModelSource.Contains("EnableAllMeleeAttack = false;"),
            "All-melee attacks must be a host option disabled initially and after reset");
        Check(pathfindingViewModelSource.Contains("enableAssassinCombatResumeFix = true") &&
              pathfindingViewModelSource.Contains("[SyncHostOnly] public bool EnableAssassinCombatResumeFix") &&
              pathfindingViewModelSource.Contains("EnableAssassinCombatResumeFix = true;"),
            "Assassin combat resume is not a default-enabled, resettable host setting");
        Check(pathfindingViewModelSource.Contains("enableMountedStockpileMovementFix = true") &&
              pathfindingViewModelSource.Contains("[SyncHostOnly] public bool EnableMountedStockpileMovementFix") &&
              pathfindingViewModelSource.Contains("EnableMountedStockpileMovementFix = true;"),
            "mounted stockpile movement is not a default-enabled, resettable host setting");
        Check(pathfindingViewModelSource.Contains("enableImprovedManualUnitCommands = true") &&
              pathfindingViewModelSource.Contains("[SyncHostOnly] public bool EnableImprovedManualUnitCommands") &&
              pathfindingViewModelSource.Contains("EnableImprovedManualUnitCommands = true;") &&
              !pathfindingViewModelSource.Contains("public int FriendlyMoatMovementMode"),
            "manual commands are not a default-enabled, resettable host setting");
        Check(normalizedBugfixesViewModelSource.Contains("private bool enableShiftRepairAllBuildings = true;") &&
              normalizedBugfixesViewModelSource.Contains("[SyncHostOnly]\n        public bool EnableShiftRepairAllBuildings") &&
              bugfixesViewModelSource.Contains("EnableShiftRepairAllBuildings = true;"),
            "Shift-repair all buildings is not a default-enabled, resettable host setting");
        Check(normalizedBugfixesViewModelSource.Contains("private bool enableGatehouseLivingCaptureFix = true;") &&
              normalizedBugfixesViewModelSource.Contains("[SyncHostOnly]\n        public bool EnableGatehouseLivingCaptureFix") &&
              bugfixesViewModelSource.Contains("EnableGatehouseLivingCaptureFix = true;") &&
              bugfixesViewModelSource.Contains("SetSetting(ref enableGatehouseLivingCaptureFix, value, nameof(EnableGatehouseLivingCaptureFix))"),
            "gatehouse production setting is not default-enabled, resettable and host-managed");
        Check(normalizedBugfixesViewModelSource.Contains("private bool enableDrawbridgeDestructionFix = true;") &&
              normalizedBugfixesViewModelSource.Contains("[SyncHostOnly]\n        public bool EnableDrawbridgeDestructionFix") &&
              bugfixesViewModelSource.Contains("EnableDrawbridgeDestructionFix = true;") &&
              bugfixesViewModelSource.Contains("SetSetting(ref enableDrawbridgeDestructionFix, value, nameof(EnableDrawbridgeDestructionFix))"),
            "drawbridge production setting is not default-enabled, resettable and host-managed");
        string pathfindingRuntimeSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "Pathfinding", "src", "PathfindingRuntime.cs"));
        Check(pathfindingRuntimeSource.Contains(
                  "settings.EnableMod && settings.EnableMountedStockpileMovementFix") &&
              pathfindingRuntimeSource.Contains("mountedStockpileMovementPatch.SetEnabled(wanted)") &&
              pathfindingRuntimeSource.Contains("new MountedStockpileMovementPatch("),
            "mounted stockpile movement is not reconciled with its host setting and EnableMod");
        string shiftRepairHookSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "BugfixesAndQoL", "src", "Buildings/ShiftRepairAllBuildingsHook.cs"));
        Check(shiftRepairHookSource.Contains("original(self, parameter);") &&
              shiftRepairHookSource.IndexOf("original(self, parameter);", StringComparison.Ordinal) <
              shiftRepairHookSource.IndexOf("QueueAdditionalRepairs(self);", StringComparison.Ordinal),
            "Shift-repair does not execute the selected building's Vanilla action first");
        Check(shiftRepairHookSource.Contains("GetBuildingShowRepair") &&
              shiftRepairHookSource.Contains("Enums.GameActionCommand.RepairBuilding") &&
              shiftRepairHookSource.Contains("PlayerRelationship.Self"),
            "Shift-repair does not reuse Vanilla repair classification/action for owned buildings");
        string combatResumeRuntimeSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "Pathfinding", "src", "Assassins/AssassinCombatResumeRuntime.cs"));
        Check(combatResumeRuntimeSource.Contains("settings.EnableAssassinCombatResumeFix") &&
              !combatResumeRuntimeSource.Contains("EnableImprovedAssassinPathfinding"),
            "Assassin combat resume is not initialized independently from improved pathfinding");

        Check(normalizedBugfixesViewModelSource.Contains(
                "[SyncHostOnly]\n        public bool EnableAiRaidTunnelers") &&
              bugfixesViewModelSource.Contains("private bool enableAiRaidTunnelers = true;") &&
              bugfixesViewModelSource.Contains("EnableAiRaidTunnelers = true;"),
            "AI raid tunnelers are not default-enabled, resettable and host-managed");

        string[] movedBooleanSettings =
        {
            "EnableAiRaidRetargetFix",
            "EnableSingleBuildingPause",
            "EnableQuarryPileRelocation",
            "EnableAIQuarryPileTowardsKeep",
            "PreventAIPause",
            "PreventEmergencyDemolition",
            "PreventHovelDeletion"
        };
        foreach (string propertyName in movedBooleanSettings)
        {
            Check(normalizedBugfixesViewModelSource.Contains(
                    "[SyncHostOnly]\n        public bool " + propertyName),
                propertyName + " is not classified as a synchronized host setting");
            Check(bugfixesViewModelSource.Contains(propertyName + " = true;"),
                propertyName + " does not reset to its migrated default true value");
        }
        string[] pathfindingOwnedSettings =
        {
            "EnableFastRecruitRallyMovement",
            "EnableRallyTerrainSlowdownFix",
            "RequireReachableEnemyForAutomaticGateClosing"
        };
        foreach (string propertyName in pathfindingOwnedSettings)
        {
            Check(pathfindingViewModelSource.Contains("[SyncHostOnly] public bool " + propertyName),
                propertyName + " is not classified as a synchronized host setting");
            Check(pathfindingViewModelSource.Contains(propertyName + " = true;"),
                propertyName + " does not reset to its migrated default true value");
            Check(!bugfixesViewModelSource.Contains("public bool " + propertyName),
                propertyName + " still has an active BugfixesAndQoL setting");
        }
        Check(normalizedBugfixesViewModelSource.Contains(
                "[SyncHostOnly]\n        public int InaccessibleAIBuildingDemolitionProtection"),
            "inaccessible AI building protection is not classified as a synchronized host setting");
        Check(bugfixesViewModelSource.Contains(
                "TemporaryGateBlockagePolicy.ImprovedReachabilityMode;"),
            "inaccessible AI building protection does not default to improved reachability");

        string extraFeaturesViewModelSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "ExtraFeatures", "src", "ExtraFeaturesViewModel.cs"));
        foreach (string propertyName in movedBooleanSettings.Concat(pathfindingOwnedSettings))
        {
            Check(!extraFeaturesViewModelSource.Contains("public bool " + propertyName),
                propertyName + " still has an active ExtraFeatures setting");
        }
        Check(!extraFeaturesViewModelSource.Contains(
                "public int InaccessibleAIBuildingDemolitionProtection"),
            "inaccessible AI building protection still has an active ExtraFeatures setting");

        string[] unrestrictedMovedRuntimeFiles =
        {
            "AIEconomyProtectionHook.cs",
            "BugfixesAndQoLRuntime.BuildingAndEconomy.cs",
            "QuarryPileRelocationRuntime.cs",
            "QuarryPileTargetSearch.cs",
            "SingleBuildingPauseHook.cs"
        };
        foreach (string fileName in unrestrictedMovedRuntimeFiles)
        {
            string source = File.ReadAllText(
                Directory.GetFiles(Path.Combine(workspaceRoot, "BugfixesAndQoL", "src"), fileName, SearchOption.AllDirectories).Single());
            Check(!source.Contains("GameplayModActivationGate") &&
                  !source.Contains("GameplayFeatureModePolicy"),
                fileName + " still restricts a transferred BugfixesAndQoL feature by game mode");
        }
        string gatehouseSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "Pathfinding", "src", "GateRouting", "ReachableEnemyGatehouseRuntime.cs"));
        Check(!gatehouseSource.Contains("GameplayModActivationGate") &&
              !gatehouseSource.Contains("GameplayFeatureModePolicy"),
            "ReachableEnemyGatehouseRuntime.cs restricts a transferred feature by game mode");
        GameNetworkAPI.LocalHost = false;
        setting.System_RefreshSettingsAccess();
        byte[] beforeClientMutation = File.ReadAllBytes(settingsPath);
        setting.EnableAiFixes = true;
        setting.EnableSurrenderAndStatistics = true;
        setting.EnableLordUnitControls = true;
        setting.EnableAbruptHostMigrationFix = true;
        setting.EnableReturnToMultiplayerLobby = true;
        setting.AllowFullAiMultiplayerLobby = true;
        Check(!setting.EnableAiFixes, "client mutated the host-only EnableAiFixes setting");
        Check(beforeClientMutation.SequenceEqual(File.ReadAllBytes(settingsPath)),
            "client EnableAiFixes mutation changed the local preset file");
        Check(!setting.EnableSurrenderAndStatistics, "client mutated the host-only EnableSurrenderAndStatistics setting");
        Check(!setting.EnableLordUnitControls, "client mutated the host-only EnableLordUnitControls setting");
        Check(!setting.EnableAbruptHostMigrationFix,
            "client mutated the host-only EnableAbruptHostMigrationFix setting");
        Check(!setting.EnableReturnToMultiplayerLobby,
            "client mutated the host-only EnableReturnToMultiplayerLobby setting");
        setting.EnableGatehouseLivingCaptureFix = true;
        setting.EnableDrawbridgeDestructionFix = true;
        setting.EnableTreeBlightDecayFix = true;
        setting.EnableAssassinGatehouseClimbFix = true;
        Check(!setting.EnableGatehouseLivingCaptureFix, "client changed the gatehouse host setting");
        Check(!setting.EnableDrawbridgeDestructionFix, "client changed the drawbridge host setting");
        Check(!setting.EnableTreeBlightDecayFix, "client changed the tree-blight decay host setting");
        Check(!setting.EnableAssassinGatehouseClimbFix, "client changed the gatehouse host setting");
        Check(!setting.AllowFullAiMultiplayerLobby,
            "client mutated the host-only AllowFullAiMultiplayerLobby setting");
        GameXAMLManagerAPI.Instance.ApplyNetworkSync(setting, () =>
        {
            setting.EnableGatehouseLivingCaptureFix = true;
            setting.EnableDrawbridgeDestructionFix = true;
            setting.EnableTreeBlightDecayFix = true;
            setting.EnableAssassinGatehouseClimbFix = true;
            setting.EnableAiFixes = true;
            setting.EnableSurrenderAndStatistics = true;
            setting.EnableLordUnitControls = true;
            setting.EnableAbruptHostMigrationFix = true;
            setting.EnableReturnToMultiplayerLobby = true;
            setting.AllowFullAiMultiplayerLobby = true;
        });
        Check(setting.EnableGatehouseLivingCaptureFix, "host sync did not update gatehouse fix");
        Check(setting.EnableDrawbridgeDestructionFix, "host sync did not update drawbridge fix");
        Check(setting.EnableTreeBlightDecayFix, "host sync did not update tree-blight decay fix");
        GameXAMLManagerAPI.Instance.ApplyNetworkSync(setting, () =>
        {
            setting.EnableDrawbridgeDestructionFix = false;
            setting.EnableTreeBlightDecayFix = false;
            setting.ResetSurrenderAndStatistics();
        });
        Check(setting.EnableDrawbridgeDestructionFix, "reset did not restore drawbridge true default" );
        Check(setting.EnableTreeBlightDecayFix, "reset did not restore tree-blight decay true default" );
        Check(setting.EnableAssassinGatehouseClimbFix, "host sync did not update gatehouse fix");
        Check(setting.EnableAiFixes, "authoritative host sync did not update EnableAiFixes");
        Check(setting.EnableSurrenderAndStatistics, "authoritative host sync did not update EnableSurrenderAndStatistics");
        Check(setting.EnableLordUnitControls, "authoritative host sync did not update EnableLordUnitControls");
        Check(setting.EnableAbruptHostMigrationFix,
            "authoritative host sync did not update EnableAbruptHostMigrationFix");
        Check(setting.EnableReturnToMultiplayerLobby,
            "authoritative host sync did not update EnableReturnToMultiplayerLobby");
        Check(setting.AllowFullAiMultiplayerLobby,
            "authoritative host sync did not update AllowFullAiMultiplayerLobby");

        setting.System_EnterMissionPreset(
            new Dictionary<string, byte[]>
            {
                [nameof(setting.EnableDrawbridgeDestructionFix)] = MessagePackSerializer.Serialize(false),
                [nameof(setting.EnableTreeBlightDecayFix)] = MessagePackSerializer.Serialize(false),
                [nameof(setting.EnableAiFixes)] = MessagePackSerializer.Serialize(false),
                [nameof(setting.EnableSurrenderAndStatistics)] = MessagePackSerializer.Serialize(false),
                [nameof(setting.EnableLordUnitControls)] = MessagePackSerializer.Serialize(false),
                [nameof(setting.EnableAbruptHostMigrationFix)] = MessagePackSerializer.Serialize(false),
                [nameof(setting.EnableReturnToMultiplayerLobby)] = MessagePackSerializer.Serialize(false),
                [nameof(setting.AllowFullAiMultiplayerLobby)] = MessagePackSerializer.Serialize(false)
            },
            "Trail",
            editable: false);
        Check(!setting.EnableAiFixes, "read-only Trail did not apply EnableAiFixes");
        Check(!setting.EnableDrawbridgeDestructionFix, "read-only Trail did not apply drawbridge option");
        Check(!setting.EnableTreeBlightDecayFix, "read-only Trail did not apply tree-blight decay option");
        setting.EnableDrawbridgeDestructionFix = true;
        setting.EnableTreeBlightDecayFix = true;
        setting.ResetSurrenderAndStatistics();
        Check(!setting.EnableDrawbridgeDestructionFix, "read-only Trail allowed drawbridge editing/reset" );
        Check(!setting.EnableTreeBlightDecayFix, "read-only Trail allowed tree-blight decay editing/reset" );
        Check(!setting.EnableSurrenderAndStatistics && !setting.CanEditHostSettings,
            "read-only Trail did not apply and lock EnableSurrenderAndStatistics");
        Check(!setting.EnableLordUnitControls, "read-only Trail did not apply EnableLordUnitControls");
        Check(!setting.EnableAbruptHostMigrationFix,
            "read-only Trail did not apply EnableAbruptHostMigrationFix");
        Check(!setting.EnableReturnToMultiplayerLobby,
            "read-only Trail did not apply EnableReturnToMultiplayerLobby");
        Check(!setting.AllowFullAiMultiplayerLobby,
            "read-only Trail did not apply AllowFullAiMultiplayerLobby");
        setting.EnableAiFixes = true;
        setting.EnableSurrenderAndStatistics = true;
        setting.EnableLordUnitControls = true;
        setting.EnableAbruptHostMigrationFix = true;
        setting.EnableReturnToMultiplayerLobby = true;
        setting.AllowFullAiMultiplayerLobby = true;
        Check(!setting.EnableAiFixes, "client changed EnableAiFixes inside a read-only Trail");
        Check(!setting.EnableSurrenderAndStatistics, "client changed EnableSurrenderAndStatistics inside a read-only Trail");
        Check(!setting.EnableLordUnitControls, "client changed EnableLordUnitControls inside a read-only Trail");
        Check(!setting.EnableAbruptHostMigrationFix,
            "client changed EnableAbruptHostMigrationFix inside a read-only Trail");
        Check(!setting.EnableReturnToMultiplayerLobby,
            "client changed EnableReturnToMultiplayerLobby inside a read-only Trail");
        Check(!setting.AllowFullAiMultiplayerLobby,
            "client changed AllowFullAiMultiplayerLobby inside a read-only Trail");
        setting.System_ExitMissionPreset();

        GameNetworkAPI.LocalHost = true;
        setting.System_RefreshSettingsAccess();
        setting.ResetSurrenderAndStatistics();
        Check(setting.EnableAiFixes, "EnableAiFixes reset value was not true");
        Check(setting.EnableSurrenderAndStatistics, "EnableSurrenderAndStatistics reset value was not true");
        Check(setting.EnableLordUnitControls, "EnableLordUnitControls reset value was not true");
        Check(setting.EnableAbruptHostMigrationFix,
            "EnableAbruptHostMigrationFix reset value was not true");
        Check(setting.EnableReturnToMultiplayerLobby,
            "EnableReturnToMultiplayerLobby reset value was not true");
        Check(setting.AllowFullAiMultiplayerLobby,
            "AllowFullAiMultiplayerLobby reset value was not true");
    }

    private static void TestMultiplayerLobbyReturnPolicy()
    {
        Check(MultiplayerLobbyReturnPolicy.IsSupportedSession(true, true, true, 0),
            "normal multiplayer was rejected for post-game lobby return");
        Check(!MultiplayerLobbyReturnPolicy.IsSupportedSession(false, true, true, 0) &&
              !MultiplayerLobbyReturnPolicy.IsSupportedSession(true, false, true, 0) &&
              !MultiplayerLobbyReturnPolicy.IsSupportedSession(true, true, false, 0),
            "disabled or non-multiplayer sessions enabled post-game lobby return");
        Check(!MultiplayerLobbyReturnPolicy.IsSupportedSession(true, true, true, 1),
            "Coop Trail incorrectly enabled the normal post-game lobby return");

        Check(MultiplayerLobbyReturnPolicy.ShouldCreateLobby(true, true, true, false),
            "current host did not create the first replacement lobby");
        Check(!MultiplayerLobbyReturnPolicy.ShouldCreateLobby(true, false, true, false) &&
              !MultiplayerLobbyReturnPolicy.ShouldCreateLobby(true, true, false, false) &&
              !MultiplayerLobbyReturnPolicy.ShouldCreateLobby(true, true, true, true),
            "invalid, client, or repeated game-over state created a replacement lobby");

        long frequency = 1000;
        long start = 5000;
        Check(!MultiplayerLobbyReturnPolicy.HasTimedOut(
                  start,
                  start + (MultiplayerLobbyReturnPolicy.ExitWaitTimeoutSeconds * frequency) - 1,
                  frequency) &&
              MultiplayerLobbyReturnPolicy.HasTimedOut(
                  start,
                  start + MultiplayerLobbyReturnPolicy.ExitWaitTimeoutSeconds * frequency,
                  frequency),
            "post-game lobby wait timeout boundary was incorrect");
    }

    private static void TestShiftRepairAllBuildingsPolicy()
    {
        Check(ShiftRepairAllBuildingsPolicy.ShouldQueueAdditionalRepair(
                2, 1, 3, 3, true, 50, 100, 10, true),
            "eligible owned damaged repairable building was rejected");
        Check(!ShiftRepairAllBuildingsPolicy.ShouldQueueAdditionalRepair(
                1, 1, 3, 3, true, 50, 100, 10, true),
            "selected building was queued a second time");
        Check(!ShiftRepairAllBuildingsPolicy.ShouldQueueAdditionalRepair(
                2, 1, 4, 3, true, 50, 100, 10, true),
            "foreign building was accepted");
        Check(!ShiftRepairAllBuildingsPolicy.ShouldQueueAdditionalRepair(
                2, 1, 3, 3, false, 50, 100, 10, true),
            "dead building was accepted");
        Check(!ShiftRepairAllBuildingsPolicy.ShouldQueueAdditionalRepair(
                2, 1, 3, 3, true, 100, 100, 10, true),
            "undamaged building was accepted");
        Check(!ShiftRepairAllBuildingsPolicy.ShouldQueueAdditionalRepair(
                2, 1, 3, 3, true, 50, 100, 10, false),
            "building without Vanilla repair support was accepted");
        Check(!ShiftRepairAllBuildingsPolicy.ShouldQueueAdditionalRepair(
                2, 1, 3, 0, true, 50, 100, 10, true),
            "building was accepted without a controlled player");
        Check(!ShiftRepairAllBuildingsPolicy.ShouldQueueAdditionalRepair(
                2, 1, 3, 3, true, 50, 100, 0, true),
            "building without a live global identity was accepted");
    }

    private static void TestLocalPerPlayerSetting()
    {
        var setting = new LocalPerPlayerSetting<bool>(true);
        Check(setting.SetValue(false), "local per-player default could not be changed before an ID was available");
        Check(setting.Data.Skip(1).All(value => value),
            "an unavailable local player ID was silently treated as synchronized slot 1");
        Check(!setting.TrySetLocalPlayerId(0) && !setting.TrySetLocalPlayerId(9),
            "an invalid local player ID was accepted");

        Check(setting.TrySetLocalPlayerId(2) && !setting.Data[2],
            "the local value was not assigned to validated player slot 2");
        Check(setting.SetValue(true) && setting.Data[2],
            "a local change did not update validated player slot 2");
        setting.Data[1] = false;
        Check(setting.Value,
            "a remote player slot replaced the local persisted preference");

        Check(setting.TrySetLocalPlayerId(7) && setting.Data[7],
            "the local value was not assigned to validated player slot 7");
        Check(setting.SetValue(false) && !setting.Data[7] && setting.Data[2],
            "a local change updated the wrong validated player slot");
    }

    private static void TestSelectedUnitHealthSummary()
    {
        var empty = new SelectedUnitHealthSummary();
        Check(!empty.HasUnits, "empty selected-unit health summary reported units");

        var single = new SelectedUnitHealthSummary();
        single.Add(83, 120);
        Check(single.HasUnits && single.UnitCount == 1 &&
              single.FormatCurrent() == "8" && single.FormatMaximum() == "12",
            "single-unit health summary was incorrect");
        Check(single.Band == SelectedUnitHealthBand.Yellow,
            "health at 69 percent was not classified as yellow");

        var lordDisplay = new SelectedUnitHealthSummary();
        lordDisplay.Add(750000, 750000);
        Check(lordDisplay.FormatCurrent() == "75000" && lordDisplay.FormatMaximum() == "75000",
            "Lord-sized health values were not scaled through the shared display path");

        var thresholds = new SelectedUnitHealthSummary();
        thresholds.Add(75, 100);
        Check(thresholds.Band == SelectedUnitHealthBand.Green,
            "health at the 75-percent threshold was not classified as green");

        thresholds = new SelectedUnitHealthSummary();
        thresholds.Add(40, 100);
        Check(thresholds.Band == SelectedUnitHealthBand.Yellow,
            "health at the 40-percent threshold was not classified as yellow");

        thresholds = new SelectedUnitHealthSummary();
        thresholds.Add(39, 100);
        Check(thresholds.Band == SelectedUnitHealthBand.Red,
            "health below the 40-percent threshold was not classified as red");

        var multiple = new SelectedUnitHealthSummary();
        multiple.Add(83, 120);
        multiple.Add(1657, 1980);
        Check(multiple.UnitCount == 2 &&
              multiple.FormatCurrent() == "174" && multiple.FormatMaximum() == "210",
            "multi-unit health summary did not sum current and maximum health");

        multiple.Add(-1, 100);
        multiple.Add(10, 0);
        Check(multiple.UnitCount == 2 &&
              multiple.FormatCurrent() == "174" && multiple.FormatMaximum() == "210",
            "invalid or dead health entries changed the summary");

        Check(SelectedUnitHealthSummary.ScaleForDisplay(4) == 0 &&
              SelectedUnitHealthSummary.ScaleForDisplay(5) == 1 &&
              SelectedUnitHealthSummary.ScaleForDisplay(14) == 1 &&
              SelectedUnitHealthSummary.ScaleForDisplay(15) == 2,
            "selected-unit health display scaling did not round halves away from zero");

        var large = new SelectedUnitHealthSummary();
        large.Add(int.MaxValue, int.MaxValue);
        large.Add(int.MaxValue, int.MaxValue);
        Check(large.CurrentHealth == 4294967294L && large.MaximumHealth == 4294967294L,
            "selected-unit health totals overflowed 32-bit values");
        Check(large.FormatCurrent() == "429496729" && large.FormatMaximum() == "429496729",
            "large selected-unit health display scaling was incorrect");
        Check(large.Band == SelectedUnitHealthBand.Green,
            "large selected-unit health totals overflowed during color classification");

        var byType = new SelectedUnitHealthSummary[89];
        byType[22].Add(500, 1000);
        byType[22].Add(750, 1000);
        byType[24].Add(2000, 2000);
        Check(byType[22].FormatCurrent() == "125" && byType[22].FormatMaximum() == "200" &&
              byType[22].Band == SelectedUnitHealthBand.Yellow &&
              byType[24].FormatCurrent() == "200" && byType[24].FormatMaximum() == "200" &&
              byType[24].Band == SelectedUnitHealthBand.Green,
            "health totals or colors were not kept separate by troop type");

        var selectedTypes = new int[89];
        for (int type = 1; type <= 35; type++)
            selectedTypes[type] = 1;
        selectedTypes[55] = 1;

        int[] page1 = SelectedUnitHealthPageLayout.GetVisibleTypes(selectedTypes, 0);
        int[] page2 = SelectedUnitHealthPageLayout.GetVisibleTypes(selectedTypes, 1);
        int[] page3 = SelectedUnitHealthPageLayout.GetVisibleTypes(selectedTypes, 2);
        int[] page4 = SelectedUnitHealthPageLayout.GetVisibleTypes(selectedTypes, 3);
        int[] page5 = SelectedUnitHealthPageLayout.GetVisibleTypes(selectedTypes, 4);
        Check(page1.SequenceEqual(new[] { 1, 2, 3, 4, 5, 6, 7, 8 }) &&
              page2.SequenceEqual(new[] { 9, 10, 11, 12, 13, 14, 15, 16 }) &&
              page3.SequenceEqual(new[] { 17, 18, 19, 20, 21, 22, 23, 24 }) &&
              page4.SequenceEqual(new[] { 25, 26, 27, 28, 29, 30, 31, 32 }) &&
              page5.SequenceEqual(new[] { 33, 34, 35, 55, -1, -1, -1, -1 }),
            "shared troop/health page slots were not contiguous or omitted the Lord");

        var reusablePage = Enumerable.Repeat(999, SelectedUnitHealthPageLayout.SlotCount).ToArray();
        SelectedUnitHealthPageLayout.FillVisibleTypes(selectedTypes, 4, reusablePage);
        Check(reusablePage.SequenceEqual(page5),
            "buffer-based selected-unit health paging differed from the compatible allocating path");

        SelectedUnitHealthPageLayout.FillVisibleTypes(selectedTypes, 4, reusablePage, 55);
        Check(reusablePage.SequenceEqual(new[] { 33, 34, 35, -1, -1, -1, -1, -1 }),
            "buffer-based paging did not exclude the Lord without changing the source counts");
        Check(selectedTypes[55] == 1,
            "buffer-based Lord exclusion mutated the authoritative selected-type array");

        foreach (int typeCount in new[] { 7, 8, 9, 17 })
        {
            var boundary = new int[89];
            for (int type = 0; type < typeCount - 1; type++)
                boundary[type] = 1;
            boundary[55] = 1;
            int expectedPages = (typeCount + 7) / 8;
            Check(SelectedUnitHealthPageLayout.CountVisibleTypes(boundary) == typeCount &&
                  SelectedUnitHealthPageLayout.GetVisibleTypes(
                      boundary,
                      expectedPages - 1).Contains(55),
                $"Lord page boundary layout failed for {typeCount} selected types");
        }

        int[] emptyPage = SelectedUnitHealthPageLayout.GetVisibleTypes(null, 0);
        Check(emptyPage.Length == SelectedUnitHealthPageLayout.SlotCount && emptyPage.All(type => type == -1),
            "an empty selected-unit health page exposed occupied slots");
    }

    private static void TestMarketGoodsOrderDefinition()
    {
        int[] hd = MarketGoodsOrderDefinition.CreateHdOrder();
        Check(MarketGoodsOrderDefinition.IsValid(hd), "HD market order was rejected");

        int[] duplicate = (int[])hd.Clone();
        duplicate[1] = duplicate[0];
        Check(!MarketGoodsOrderDefinition.IsValid(duplicate), "duplicate market good was accepted");
        Check(!MarketGoodsOrderDefinition.IsValid(hd.Take(hd.Length - 1).ToArray()),
            "short market order was accepted");
        int[] unknown = (int[])hd.Clone();
        unknown[0] = 999;
        Check(!MarketGoodsOrderDefinition.IsValid(unknown), "unknown market good was accepted");
        Check(MarketGoodsOrderDefinition.AreEqual(
                MarketGoodsOrderDefinition.CloneOrDefault(duplicate),
                hd),
            "invalid market order did not fall back to HD");

        int first = hd[0];
        int last = hd[hd.Length - 1];
        int[] wrapped = MarketGoodsOrderDefinition.SwapGoodWithNeighbor(hd, first, -1);
        Check(wrapped[0] == last && wrapped[wrapped.Length - 1] == first,
            "position 1 did not swap cyclically with position 20");
        Check(hd[0] == first && hd[hd.Length - 1] == last,
            "cyclic swap mutated its input array");

        int current = hd[3];
        int expected = hd[7];
        Check(MarketGoodsOrderDefinition.TryGetTradeableNeighbor(
                hd,
                current,
                1,
                good => good == expected,
                out int neighbor) && neighbor == expected,
            "market navigation did not skip unavailable goods");
        Check(!MarketGoodsOrderDefinition.TryGetTradeableNeighbor(
                hd,
                current,
                1,
                good => false,
                out _),
            "market navigation found a neighbor when every good was unavailable");

        int[] reordered = MarketGoodsOrderDefinition.SwapGoodWithNeighbor(hd, hd[18], 1);
        foreach (int[] order in new[] { hd, reordered })
        {
            for (int index = 0; index < order.Length; index++)
            {
                foreach (int direction in new[] { -1, 1 })
                {
                    int unavailableIndex = (index + direction + order.Length) % order.Length;
                    int expectedIndex = (index + 2 * direction + 2 * order.Length) % order.Length;
                    bool found = MarketGoodsOrderDefinition.TryGetTradeableNeighborValidated(
                        order, order[index], direction,
                        candidate => candidate != order[unavailableIndex], out int actual);
                    Check(found && actual == order[expectedIndex],
                        $"market snapshot skipped the wrong neighbor for position {index} and direction {direction}");
                }
            }
        }
    }

    private static void TestArrayPerPlayerSetting()
    {
        int[] hd = MarketGoodsOrderDefinition.CreateHdOrder();
        var setting = new LocalPerPlayerSetting<int[]>(
            hd,
            MarketGoodsOrderDefinition.CloneOrDefault);
        Check(setting.TrySetLocalPlayerId(2), "array setting rejected valid player slot 2");
        setting.Data[1][0] = 999;
        Check(setting.Value[0] == hd[0] && setting.Data[2][0] == hd[0],
            "per-player array slots shared a mutable instance");

        int[] moved = MarketGoodsOrderDefinition.SwapGoodWithNeighbor(hd, hd[4], 1);
        Check(setting.SetValue(moved), "local array value was not updated");
        Check(MarketGoodsOrderDefinition.AreEqual(setting.Value, moved) &&
              MarketGoodsOrderDefinition.AreEqual(setting.Data[2], moved),
            "local array change did not reach its validated player slot");
        Check(!ReferenceEquals(setting.Value, setting.Data[2]),
            "local array and synchronized slot reused the same instance");

        setting.Data[7] = MarketGoodsOrderDefinition.CreateHdOrder();
        setting.Data[7][0] = 777;
        Check(setting.Value[0] == moved[0],
            "remote array slot replaced or mutated the local preference");
    }

    private static void TestMarketGoodPriceDefinition()
    {
        Check(MarketGoodPriceDefinition.Count == 20, "market price editor does not expose all 20 tradeable goods");
        int[] goods = Enumerable.Range(0, MarketGoodPriceDefinition.Count)
            .Select(MarketGoodPriceDefinition.GetGood)
            .ToArray();
        Check(goods.Distinct().Count() == goods.Length, "market price editor contains duplicate goods");
        eGoods[] expectedGoods =
        {
            eGoods.STORED_FOOD_MEAT, eGoods.STORED_FOOD_CHEESE, eGoods.STORED_FOOD_FRUIT,
            eGoods.STORED_FOOD_BREAD, eGoods.STORED_RAW_WHEAT, eGoods.STORED_FLOUR,
            eGoods.STORED_WOOD_PLANKS, eGoods.STORED_STONE_BLOCKS, eGoods.STORED_IRON_INGOTS,
            eGoods.STORED_PITCH_RAW, eGoods.STORED_SPEARS, eGoods.STORED_BOWS,
            eGoods.STORED_MACES, eGoods.STORED_CROSSBOWS, eGoods.STORED_PIKES,
            eGoods.STORED_SWORDS, eGoods.STORED_LEATHER_ARMOUR, eGoods.STORED_METAL_ARMOUR,
            eGoods.STORED_FOOD_ALE, eGoods.STORED_RAW_HOPS
        };
        Check(goods.SequenceEqual(expectedGoods.Select(good => (int)good)),
            "market price editor does not use the exact Vanilla trade-good enums and order");
        Check(goods[9] == (int)eGoods.STORED_PITCH_RAW,
            "saved pitch multiplier position does not target raw market pitch");
        Check(MarketGoodPriceDefinition.FindGoodIndex((int)eGoods.STORED_PITCH_RAW) == 9 &&
              MarketGoodPriceDefinition.FindGoodIndex((int)eGoods.STORED_PITCH_REFINED) == -1,
            "pitch multiplier lookup targets refined pitch or misses raw market pitch");
        Check(!goods.Contains((int)eGoods.STORED_WOOD_LOGS) &&
              !goods.Contains((int)eGoods.STORED_COW_HIDES) &&
              !goods.Contains((int)eGoods.STORED_PITCH_REFINED),
            "market price editor exposes an intermediate good");

        double[] defaults = MarketGoodPriceDefinition.CreateDefaultMultipliers();
        Check(defaults.Length == 20 && defaults.All(value => value == 1.0),
            "per-good market multipliers do not default to 1.0");
        defaults[0] = 4.0;
        Check(MarketGoodPriceDefinition.CreateDefaultMultipliers()[0] == 1.0,
            "per-good market multiplier defaults share mutable state");

        double[] invalid = MarketGoodPriceDefinition.NormalizeMultipliers(new[] { 2.0 });
        Check(invalid.All(value => value == 1.0), "invalid market multiplier arrays were not reset safely");
        double[] values = MarketGoodPriceDefinition.CreateDefaultMultipliers();
        values[0] = -1.0;
        values[1] = 7.0;
        values[2] = 1.26;
        values[3] = double.NaN;
        double[] normalized = MarketGoodPriceDefinition.NormalizeMultipliers(values);
        Check(normalized[0] == 0.0 && normalized[1] == 5.0 && normalized[2] == 1.3 && normalized[3] == 1.0,
            "per-good market multipliers were not clamped and rounded correctly");
        Check(Math.Abs(MarketGoodPriceDefinition.CombineMultipliers(1.5, 2.0) - 3.0) < 0.0001,
            "general and per-good market multipliers were not combined multiplicatively");
    }

    private static void TestAIMarketVanillaPricePolicy()
    {
        int[] basePrices = { 0, 1, 4, 5, 6, 9, 10, 17, int.MaxValue, int.MinValue };
        int[] amounts = { 0, 1, 5, 25, 37, int.MaxValue, int.MinValue };
        foreach (int basePrice in basePrices)
        {
            foreach (int amount in amounts)
            {
                int expected = unchecked((basePrice / 5) * amount);
                Check(
                    AIMarketVanillaPricePolicy.CalculateTradeTotal(basePrice, amount) == expected,
                    $"AI Vanilla market arithmetic diverged for basePrice={basePrice}, amount={amount}");
            }
        }

        for (int mask = 0; mask < 32; mask++)
        {
            bool modEnabled = (mask & 1) != 0;
            bool alsoForAI = (mask & 2) != 0;
            bool validPlayer = (mask & 4) != 0;
            bool validGood = (mask & 8) != 0;
            bool isAI = (mask & 16) != 0;
            bool expected = modEnabled && !alsoForAI && validPlayer && validGood && isAI;
            Check(
                AIMarketVanillaPricePolicy.ShouldUseVanillaPrice(
                    modEnabled, alsoForAI, validPlayer, validGood, isAI) == expected,
                $"AI Vanilla market routing diverged for mask={mask}");
        }
    }

    private static void TestEnemyProximityPolicy()
    {
        Check(EnemyProximityPolicy.SelectConfiguredRadius(false, 31, 16) == 31 &&
              EnemyProximityPolicy.SelectConfiguredRadius(true, 31, 16) == 16, "Independent SP/MP radii");
        Check(EnemyProximityPolicy.ConfiguredContribution(-1) == null, "Vanilla mode contributes no category, so the context-specific radius stays");
        Check(EnemyProximityPolicy.ConfiguredContribution(0) == 0 && EnemyProximityPolicy.ConfiguredContribution(100) == 100, "Zero and maximum category radii");
        foreach (int original in new[] { 3, 5, 15, 30 })
            Check(EnemyProximityPolicy.IsOrdinaryHumanRadius(original) == (original == 15 || original == 30), "Special human placement scope preserved");
    }

    private static void TestAssassinClimbCostPolicy()
    {
        Check(AssassinClimbTransitionPolicy.CanUseStartTile(false, 0, 0),
            "Assassin climb transition policy rejected Vanilla's free start tile");
        Check(!AssassinClimbTransitionPolicy.CanUseStartTile(false, 42, byte.MaxValue),
            "disabled improved Assassin pathfinding relaxed a reserved start tile");
        Check(AssassinClimbTransitionPolicy.CanUseStartTile(true, 42, 1) &&
              AssassinClimbTransitionPolicy.CanUseStartTile(true, 42, byte.MaxValue),
            "improved Assassin pathfinding rejected a walkable reserved start tile");
        Check(!AssassinClimbTransitionPolicy.CanUseStartTile(true, 42, 0),
            "improved Assassin pathfinding accepted an impassable building start tile");
        Check(AssassinClimbTransitionPolicy.CanUseTargetTile(false, 0, 0),
            "Assassin climb transition policy rejected Vanilla's free target tile");
        Check(!AssassinClimbTransitionPolicy.CanUseTargetTile(false, 42, byte.MaxValue),
            "disabled improved Assassin pathfinding relaxed a reserved target tile");
        Check(AssassinClimbTransitionPolicy.CanUseTargetTile(true, 42, 1) &&
              AssassinClimbTransitionPolicy.CanUseTargetTile(true, 42, byte.MaxValue),
            "improved Assassin pathfinding rejected a walkable reserved target tile");
        Check(!AssassinClimbTransitionPolicy.CanUseTargetTile(true, 42, 0),
            "improved Assassin pathfinding accepted an impassable building target tile");
        Check(AssassinClimbTransitionPolicy.ShouldRelaxPathReconstruction(true, true, true),
            "enabled improved Assassin pathfinding did not relax Vanilla's matching reconstruction guard");
        Check(!AssassinClimbTransitionPolicy.ShouldRelaxPathReconstruction(false, true, true) &&
              !AssassinClimbTransitionPolicy.ShouldRelaxPathReconstruction(true, false, true) &&
              !AssassinClimbTransitionPolicy.ShouldRelaxPathReconstruction(true, true, false),
            "Assassin reconstruction guard was relaxed outside the fully installed enabled feature");

        Check(AssassinClimbCostPolicy.GetCardinalMovementTicks(1) == 16,
            "Assassin cardinal movement did not include eight Vanilla substeps and the delay threshold");
        Check(AssassinClimbCostPolicy.GetDiagonalMovementTicks(1) == 23,
            "Assassin diagonal movement did not use deterministic sqrt(2) scaling");
        Check(AssassinClimbCostPolicy.MinimumClimbTicks / AssassinClimbCostPolicy.GetCardinalMovementTicks(1) == 5 &&
              AssassinClimbCostPolicy.LowWallClimbTicks / AssassinClimbCostPolicy.GetCardinalMovementTicks(1) == 15 &&
              AssassinClimbCostPolicy.NormalWallClimbTicks / AssassinClimbCostPolicy.GetCardinalMovementTicks(1) == 25,
            "Assassin climb break-even field counts changed unexpectedly");
        Check(AssassinClimbCostPolicy.GetAdditionalTicks(false, 90, false, true, false) == 0,
            "ordinary Assassin movement received a climbing surcharge");
        Check(AssassinClimbCostPolicy.GetAdditionalTicks(true, 0, false, true, false) == 0,
            "level Assassin wall movement received a climbing surcharge");
        Check(AssassinClimbCostPolicy.GetAdditionalTicks(true, -90, false, true, false) == 80,
            "Assassin descent did not cost 80 ticks");
        Check(AssassinClimbCostPolicy.GetAdditionalTicks(true, 25, true, true, false) == 240,
            "Assassin low-wall ascent did not cost 240 ticks");
        Check(AssassinClimbCostPolicy.GetAdditionalTicks(true, 90, false, true, false) == 400,
            "Assassin normal-wall ascent did not cost 400 ticks");
        Check(AssassinClimbCostPolicy.GetAdditionalTicks(true, 1, false, true, true) == 80,
            "Assassin stair ascent did not enforce the 80-tick startup minimum");
        Check(AssassinClimbCostPolicy.GetAdditionalTicks(true, 45, false, true, true) == 200,
            "Assassin stair ascent was not interpolated by height");
        Check(AssassinClimbCostPolicy.GetAdditionalTicks(true, 135, false, true, true) == 600,
            "Assassin high stair ascent did not continue the interpolation slope");
    }

    private static void TestAssassinCombatResumePolicy()
    {
        Check(AssassinCombatResumePolicy.TryConvertUnitIdToSpanIndex(1, 10000, out int firstSpanIndex) &&
              firstSpanIndex == 0 &&
              AssassinCombatResumePolicy.TryConvertUnitIdToSpanIndex(10000, 10000, out int lastSpanIndex) &&
              lastSpanIndex == 9999 &&
              AssassinCombatResumePolicy.TryConvertUnitIdToSpanIndex(7, 10000, out int observedSpanIndex) &&
              observedSpanIndex == 6,
            "Assassin combat resume did not convert one-based unit IDs exactly once");
        Check(!AssassinCombatResumePolicy.TryConvertUnitIdToSpanIndex(0, 10000, out _) &&
              !AssassinCombatResumePolicy.TryConvertUnitIdToSpanIndex(-1, 10000, out _) &&
              !AssassinCombatResumePolicy.TryConvertUnitIdToSpanIndex(10001, 10000, out _) &&
              !AssassinCombatResumePolicy.TryConvertUnitIdToSpanIndex(1, 0, out _),
            "Assassin combat resume accepted an invalid one-based unit ID");

        Check(AssassinCombatResumePolicy.ShouldProcessPostCombatPathRequest(true, true, true, true),
            "eligible Assassin post-combat caller did not enter unit inspection");
        Check(!AssassinCombatResumePolicy.ShouldProcessPostCombatPathRequest(false, true, true, true) &&
              !AssassinCombatResumePolicy.ShouldProcessPostCombatPathRequest(true, false, true, true) &&
              !AssassinCombatResumePolicy.ShouldProcessPostCombatPathRequest(true, true, false, true) &&
              !AssassinCombatResumePolicy.ShouldProcessPostCombatPathRequest(true, true, true, false),
            "Assassin post-combat caller gate did not fail closed outside its enabled audited context");
        foreach (bool combatResumeEnabled in new[] { false, true })
        {
            foreach (bool improvedPathfindingEnabled in new[] { false, true })
            {
                bool resumes = AssassinCombatResumePolicy.ShouldProcessPostCombatPathRequest(
                    true, combatResumeEnabled, true, true);
                Check(resumes == combatResumeEnabled,
                    $"combat-resume gate incorrectly depended on improved pathfinding={improvedPathfindingEnabled}");
            }
        }

        Check(AssassinCombatResumePolicy.IsEligibleAssassin(
                true, AliveState.IsAlive, eChimps.CHIMP_TYPE_ARAB_ASSASIN, 106),
            "eligible living Assassin in state 106 was rejected");
        Check(!AssassinCombatResumePolicy.IsEligibleAssassin(
                false, AliveState.IsAlive, eChimps.CHIMP_TYPE_ARAB_ASSASIN, 106) &&
              !AssassinCombatResumePolicy.IsEligibleAssassin(
                true, AliveState.MarkedForDeletion, eChimps.CHIMP_TYPE_ARAB_ASSASIN, 106) &&
              !AssassinCombatResumePolicy.IsEligibleAssassin(
                true, AliveState.IsAlive, eChimps.CHIMP_TYPE_KNIGHT, 106) &&
              !AssassinCombatResumePolicy.IsEligibleAssassin(
                true, AliveState.IsAlive, eChimps.CHIMP_TYPE_ARAB_ASSASIN, 101),
            "Assassin post-combat unit gate accepted an unresolved, dead, foreign, or wrong-state unit");

    }

    private static void TestAssassinCombatResumeNativeDefinition()
    {
        const string dllPath = @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll";
        byte[] file = File.ReadAllBytes(dllPath);
        string hash;
        using (System.Security.Cryptography.SHA256 sha256 = System.Security.Cryptography.SHA256.Create())
            hash = BitConverter.ToString(sha256.ComputeHash(file)).Replace("-", string.Empty);
        Check(
            string.Equals(hash, AssassinCombatResumeNativeDefinition.ReferenceSha256, StringComparison.OrdinalIgnoreCase),
            "canonical CrusaderDE.dll hash changed for the Assassin combat-resume contract");

        byte[] image = LoadPeImage(file);
        NativeResolution state106Callsite = NativePatternResolver.ResolveUnique(
            image,
            AssassinCombatResumeNativeDefinition.State106CombatFinishCallSequence,
            AssassinCombatResumeNativeDefinition.State106CombatFinishCallSequenceRva,
            referenceHashMatches: false,
            "test Assassin state-106 combat-finish callsite");
        int state106CallRva = state106Callsite.Rva +
            AssassinCombatResumeNativeDefinition.State106CombatFinishCallOffset;
        int state106CallTarget = NativePatternResolver.ResolveRelativeTarget(
            image, state106CallRva + 1, state106CallRva + 5);
        Check(
            state106Callsite.Method == "signature-fallback" &&
            state106CallRva == AssassinCombatResumeNativeDefinition.State106CombatFinishCallRva &&
            state106CallRva + 5 == AssassinCombatResumeNativeDefinition.State106CombatFinishReturnRva &&
            state106CallTarget == AssassinCombatResumeNativeDefinition.CombatFinishHelperRva,
            "Assassin state 106 no longer enters the audited combat-finish helper");

        NativeResolution combatFinish = NativePatternResolver.ResolveUnique(
            image,
            AssassinCombatResumeNativeDefinition.CombatFinishHelperSequence,
            AssassinCombatResumeNativeDefinition.CombatFinishHelperSequenceRva,
            referenceHashMatches: false,
            "test combat-finish resume helper callsite");
        int resumeCallRva = combatFinish.Rva +
            AssassinCombatResumeNativeDefinition.CombatFinishResumeCallOffset;
        int resumeCallTarget = NativePatternResolver.ResolveRelativeTarget(
            image, resumeCallRva + 1, resumeCallRva + 5);
        Check(
            combatFinish.Method == "signature-fallback" &&
            resumeCallRva == AssassinCombatResumeNativeDefinition.CombatFinishResumeCallRva &&
            resumeCallRva + 5 == AssassinCombatResumeNativeDefinition.CombatFinishResumeReturnRva &&
            resumeCallTarget == AssassinCombatResumeNativeDefinition.PostCombatRepathRva,
            "combat-finish helper no longer enters the audited post-combat repath helper");

        NativeResolution repathPrologue = NativePatternResolver.ResolveUnique(
            image,
            AssassinCombatResumeNativeDefinition.PostCombatRepathPrologueSequence,
            AssassinCombatResumeNativeDefinition.PostCombatRepathPrologueRva,
            referenceHashMatches: false,
            "test post-combat repath helper prologue");
        Check(
            repathPrologue.Method == "signature-fallback" &&
            repathPrologue.Rva == AssassinCombatResumeNativeDefinition.PostCombatRepathRva &&
            AssassinCombatResumeNativeDefinition.PostCombatCallerReturnAddressStackOffset ==
                sizeof(ulong) + 0x30,
            "post-combat repath prologue no longer preserves its caller return address at RSP+0x38");

        NativeResolution pathRequest = NativePatternResolver.ResolveUnique(
            image,
            AssassinCombatResumeNativeDefinition.PostCombatPathRequestSequence,
            AssassinCombatResumeNativeDefinition.PostCombatPathRequestSequenceRva,
            referenceHashMatches: false,
            "test post-combat saved-state path request");
        int pathRequestCallRva = pathRequest.Rva +
            AssassinCombatResumeNativeDefinition.PostCombatPathRequestCallOffset;
        int pathRequestTarget = NativePatternResolver.ResolveRelativeTarget(
            image, pathRequestCallRva + 1, pathRequestCallRva + 5);
        int finalizeCallRva = pathRequest.Rva +
            AssassinCombatResumeNativeDefinition.PostCombatFinalizeCallOffset;
        int finalizeTarget = NativePatternResolver.ResolveRelativeTarget(
            image, finalizeCallRva + 1, finalizeCallRva + 5);
        Check(
            pathRequest.Method == "signature-fallback" &&
            pathRequestCallRva == AssassinCombatResumeNativeDefinition.PostCombatPathRequestCallRva &&
            pathRequestCallRva == pathRequest.Rva +
                AssassinCombatResumeNativeDefinition.PostCombatPathRequestCallOffset &&
            pathRequestTarget == AssassinCombatResumeNativeDefinition.CommonPathRequestRva &&
            finalizeCallRva == AssassinCombatResumeNativeDefinition.PostCombatFinalizeCallRva &&
            finalizeTarget == AssassinCombatResumeNativeDefinition.PostPathRequestRva,
            "post-combat helper no longer restores the saved state and target through the audited path calls");
        Check(
            AssassinCombatResumeNativeDefinition.PostCombatPathContextHookLength ==
                AssassinCombatResumeNativeDefinition.PostCombatPathContextHookBytes.Length &&
            AssassinCombatResumeNativeDefinition.PostCombatPathContextHookLength >=
                AssassinCombatResumeNativeDefinition.InlineHookMinimumOverwriteLength &&
            image.Skip(AssassinCombatResumeNativeDefinition.PostCombatPathContextHookRva)
                .Take(AssassinCombatResumeNativeDefinition.PostCombatPathContextHookLength)
                .SequenceEqual(AssassinCombatResumeNativeDefinition.PostCombatPathContextHookBytes) &&
            AssassinCombatResumeNativeDefinition.PostCombatPathContextHookRva +
                AssassinCombatResumeNativeDefinition.PostCombatPathContextHookLength ==
                AssassinCombatResumeNativeDefinition.PostCombatRestoredStateWriteRva &&
            image.Skip(AssassinCombatResumeNativeDefinition.PostCombatRestoredStateWriteRva)
                .Take(AssassinCombatResumeNativeDefinition.PostCombatRestoredStateWriteBytes.Length)
                .SequenceEqual(AssassinCombatResumeNativeDefinition.PostCombatRestoredStateWriteBytes) &&
            AssassinCombatResumeNativeDefinition.PostCombatRestoredStateWriteRva +
                AssassinCombatResumeNativeDefinition.PostCombatRestoredStateWriteBytes.Length ==
                AssassinCombatResumeNativeDefinition.PostCombatPathRequestCallRva,
            "post-combat Assassin context hook no longer preserves complete instruction boundaries before the path call");

        NativeResolution contextRead = NativePatternResolver.ResolveUnique(
            image,
            AssassinCombatResumeNativeDefinition.CommonPathContextReadSequence,
            AssassinCombatResumeNativeDefinition.CommonPathContextReadRva,
            referenceHashMatches: false,
            "test common path Assassin-context read");
        int readFlagTarget = NativePatternResolver.ResolveRelativeTarget(
            image,
            contextRead.Rva + 3,
            contextRead.Rva + 7);
        Check(
            readFlagTarget == AssassinCombatResumeNativeDefinition.AssassinPathContextFlagRva,
            "the common path request no longer reads the audited Assassin context flag");

        NativeResolution successClear = NativePatternResolver.ResolveUnique(
            image,
            AssassinCombatResumeNativeDefinition.CommonPathSuccessClearSequence,
            AssassinCombatResumeNativeDefinition.CommonPathSuccessClearSequenceRva,
            referenceHashMatches: false,
            "test common path success context clear");
        int successClearInstruction = successClear.Rva +
            AssassinCombatResumeNativeDefinition.CommonPathSuccessFlagClearOffset;
        int successClearTarget = NativePatternResolver.ResolveRelativeTarget(
            image,
            successClearInstruction + 3,
            successClearInstruction + 7);
        NativeResolution failureClear = NativePatternResolver.ResolveUnique(
            image,
            AssassinCombatResumeNativeDefinition.CommonPathFailureClearSequence,
            AssassinCombatResumeNativeDefinition.CommonPathFailureClearRva,
            referenceHashMatches: false,
            "test common path failure context clear");
        int failureClearTarget = NativePatternResolver.ResolveRelativeTarget(
            image,
            failureClear.Rva + 3,
            failureClear.Rva + 7);
        Check(
            successClearTarget == AssassinCombatResumeNativeDefinition.AssassinPathContextFlagRva &&
            failureClearTarget == AssassinCombatResumeNativeDefinition.AssassinPathContextFlagRva,
            "the common path request no longer clears the Assassin context on both audited exits");

        NativeResolution dispatcher = NativePatternResolver.ResolveUnique(
            image,
            AssassinCombatResumeNativeDefinition.DispatcherAssassinBranchPattern,
            AssassinCombatResumeNativeDefinition.DispatcherAssassinBranchRva,
            referenceHashMatches: false,
            "test Assassin path-builder dispatcher branch");
        int assassinBuilderTarget = NativePatternResolver.ResolveRelativeTarget(
            image,
            dispatcher.Rva + AssassinCombatResumeNativeDefinition.DispatcherAssassinBuilderCallOffset + 1,
            dispatcher.Rva + AssassinCombatResumeNativeDefinition.DispatcherAssassinBuilderCallOffset + 5);
        Check(
            assassinBuilderTarget == AssassinCombatResumeNativeDefinition.AssassinPathBuilderRva,
            "path dispatcher no longer routes the special context to the Assassin path builder");
    }

    private static void TestAssassinClimbCancellationPolicy()
    {
        Check(AssassinClimbCancellationPolicy.ShouldHandleCommand(
                true, true, true, true, EventHookPhase.Pre,
                (uint)TribeAICommand.UnitStop),
            "Assassin climb cancellation rejected the Script Extender Pre event for Vanilla's synchronized UnitStop command");
        Check(!AssassinClimbCancellationPolicy.ShouldHandleCommand(
                false, true, true, true, EventHookPhase.Pre,
                (uint)TribeAICommand.UnitStop) &&
              !AssassinClimbCancellationPolicy.ShouldHandleCommand(
                true, false, true, true, EventHookPhase.Pre,
                (uint)TribeAICommand.UnitStop) &&
              !AssassinClimbCancellationPolicy.ShouldHandleCommand(
                true, true, false, true, EventHookPhase.Pre,
                (uint)TribeAICommand.UnitStop) &&
              !AssassinClimbCancellationPolicy.ShouldHandleCommand(
                true, true, true, false, EventHookPhase.Pre,
                (uint)TribeAICommand.UnitStop) &&
              !AssassinClimbCancellationPolicy.ShouldHandleCommand(
                true, true, true, true, EventHookPhase.Post,
                (uint)TribeAICommand.UnitStop) &&
              !AssassinClimbCancellationPolicy.ShouldHandleCommand(
                true, true, true, true, EventHookPhase.Pre,
                (uint)TribeAICommand.UnitStop + 1),
            "Assassin climb cancellation did not fail closed outside the enabled, layout-validated UnitStop Pre event");
        Check(AssassinClimbCancellationPolicy.IsClimbingState(126) &&
              AssassinClimbCancellationPolicy.IsClimbingState(127) &&
              AssassinClimbCancellationPolicy.IsClimbingState(128) &&
              AssassinClimbCancellationPolicy.IsClimbingState(129) &&
              !AssassinClimbCancellationPolicy.IsClimbingState(125) &&
              !AssassinClimbCancellationPolicy.IsClimbingState(130),
            "Assassin climb-stop state filter does not cover exactly states 126 through 129");
    }

    private static void TestTroopActionButtonLayoutPolicy()
    {
        Check(!APIShared.Presentation.TroopActionHudLayoutPolicy.IsEffectivelyOccupied(false, true) &&
              !APIShared.Presentation.TroopActionHudLayoutPolicy.IsEffectivelyOccupied(true, false) &&
              APIShared.Presentation.TroopActionHudLayoutPolicy.IsEffectivelyOccupied(true, true),
            "shared troop action collision policy did not require effective visibility and interactivity");

        Check(APIShared.Presentation.TroopActionHudLayoutPolicy.TryResolveIdentity(
                "SerpTroopAction_Host", 1, "Example.Mod.Action", 150,
                out int explicitPriority, out string explicitActionId) &&
              explicitPriority == 150 && explicitActionId == "Example.Mod.Action",
            "shared troop action metadata contract rejected valid explicit metadata");
        Check(APIShared.Presentation.TroopActionHudLayoutPolicy.TryResolveIdentity(
                "SerpTroopAction_0125_LegacyAction", null, null, null,
                out int legacyPriority, out string legacyActionId) &&
              legacyPriority == 125 && legacyActionId == "LegacyAction",
            "shared troop action metadata contract rejected the legacy host format");
        Check(!APIShared.Presentation.TroopActionHudLayoutPolicy.TryResolveIdentity(
                "SerpTroopAction_Host", 2, "Example.Mod.Action", 150, out _, out _) &&
              !APIShared.Presentation.TroopActionHudLayoutPolicy.TryResolveIdentity(
                "SerpTroopAction_Host", 1, "Example.Mod.Action", null, out _, out _),
            "shared troop action metadata contract accepted an unknown version or incomplete metadata");

        var knight = new APIShared.Presentation.TroopActionRequest("ExtraFeatures_Serp.KnightTransform", 100, true);
        var assassin = new APIShared.Presentation.TroopActionRequest("BugfixesAndQoL_Serp.AssassinClimb", 200, true);
        APIShared.Presentation.TroopActionLayoutDecision bothFree = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[] { assassin, knight }, false, false);
        Check(bothFree.Assignments.Select(value => $"{value.ActionId}:{value.Slot}").SequenceEqual(new[]
        {
            "ExtraFeatures_Serp.KnightTransform:BottomRight",
            "BugfixesAndQoL_Serp.AssassinClimb:BottomMiddle"
        }), "shared troop actions did not use priority order for the two free slots");

        APIShared.Presentation.TroopActionLayoutDecision reverseOrder = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[] { knight, assassin }, false, false);
        Check(reverseOrder.Assignments.Select(value => $"{value.ActionId}:{value.Slot}")
                .SequenceEqual(bothFree.Assignments.Select(value => $"{value.ActionId}:{value.Slot}")),
            "shared troop action assignment depended on registration or mod load order");

        APIShared.Presentation.TroopActionLayoutDecision rightOccupied = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[] { assassin, knight }, true, false);
        Check(rightOccupied.Assignments.Count == 1 &&
              rightOccupied.Assignments[0].ActionId == knight.ActionId &&
              rightOccupied.Assignments[0].Slot == APIShared.Presentation.TroopActionSlot.BottomMiddle &&
              rightOccupied.OverflowActionIds.SequenceEqual(new[] { assassin.ActionId }),
            "shared troop actions did not give the remaining middle slot to the highest priority action");

        APIShared.Presentation.TroopActionLayoutDecision middleOccupied = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[] { assassin, knight }, false, true);
        Check(middleOccupied.Assignments.Count == 1 &&
              middleOccupied.Assignments[0].ActionId == knight.ActionId &&
              middleOccupied.Assignments[0].Slot == APIShared.Presentation.TroopActionSlot.BottomRight,
            "shared troop actions did not preserve the working bottom-right Knight slot");

        APIShared.Presentation.TroopActionLayoutDecision bothOccupied = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[] { assassin, knight }, true, true);
        Check(bothOccupied.Assignments.Count == 0 && bothOccupied.OverflowActionIds.Count == 2,
            "shared troop actions overlaid occupied Vanilla/foreign slots");

        APIShared.Presentation.TroopActionLayoutDecision assassinOnly = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[] { assassin }, false, false);
        Check(assassinOnly.Assignments.Count == 1 &&
              assassinOnly.Assignments[0].Slot == APIShared.Presentation.TroopActionSlot.BottomRight,
            "a lone Assassin action did not receive the preferred bottom-right slot");

        APIShared.Presentation.TroopActionLayoutDecision knightOnly = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[] { knight }, false, false);
        Check(knightOnly.Assignments.Count == 1 &&
              knightOnly.Assignments[0].ActionId == knight.ActionId &&
              knightOnly.Assignments[0].Slot == APIShared.Presentation.TroopActionSlot.BottomRight,
            "a lone Knight action did not receive the preferred bottom-right slot");

        APIShared.Presentation.TroopActionLayoutDecision threeActions = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[]
            {
                new APIShared.Presentation.TroopActionRequest("Example.Mod.Third", 300, true),
                assassin,
                knight
            },
            false,
            false);
        Check(threeActions.Assignments.Count == 2 &&
              threeActions.OverflowActionIds.SequenceEqual(new[] { "Example.Mod.Third" }),
            "shared troop action overflow did not hide the lowest priority third action");

        APIShared.Presentation.TroopActionLayoutDecision tied = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[]
            {
                new APIShared.Presentation.TroopActionRequest("Example.Mod.B", 100, true),
                new APIShared.Presentation.TroopActionRequest("Example.Mod.A", 100, true)
            },
            false,
            false);
        Check(tied.Assignments[0].ActionId == "Example.Mod.A" &&
              tied.Assignments[1].ActionId == "Example.Mod.B",
            "equal troop action priorities were not resolved by ordinal action id");

        APIShared.Presentation.TroopActionLayoutDecision duplicate = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[]
            {
                new APIShared.Presentation.TroopActionRequest("Example.Mod.Duplicate", 100, true),
                new APIShared.Presentation.TroopActionRequest("Example.Mod.Duplicate", 200, true),
                knight
            },
            false,
            false);
        Check(duplicate.DuplicateActionIds.SequenceEqual(new[] { "Example.Mod.Duplicate" }) &&
              duplicate.Assignments.Count == 1 && duplicate.Assignments[0].ActionId == knight.ActionId,
            "duplicate troop action ids did not fail closed without blocking unrelated actions");
        APIShared.Presentation.TroopActionLayoutDecision hiddenDuplicate = APIShared.Presentation.TroopActionHudLayoutPolicy.CreateDecision(
            new[]
            {
                new APIShared.Presentation.TroopActionRequest("Example.Mod.HiddenDuplicate", 100, true),
                new APIShared.Presentation.TroopActionRequest("Example.Mod.HiddenDuplicate", 200, false)
            },
            false,
            false);
        Check(hiddenDuplicate.DuplicateActionIds.SequenceEqual(new[] { "Example.Mod.HiddenDuplicate" }) &&
              hiddenDuplicate.Assignments.Count == 0,
            "a hidden duplicate troop action id did not make the shared contract fail closed");
    }

    private static void TestTemporaryGateBlockagePolicy()
    {
        const int improved = TemporaryGateBlockagePolicy.ImprovedReachabilityMode;
        Check(TemporaryGateBlockagePolicy.ResolveAccessibilityResult(
                TemporaryGateBlockagePolicy.VanillaMode, true,
                0, true, true) == 0 &&
            TemporaryGateBlockagePolicy.ResolveAccessibilityResult(
                improved, true,
                1, true, true) == 1,
            "AI accessibility policy preserves Vanilla mode and accessible results");
        Check(TemporaryGateBlockagePolicy.ResolveAccessibilityResult(
                improved, true, 2, true, true) == 1 &&
            TemporaryGateBlockagePolicy.ResolveAccessibilityResult(
                improved, true, 2, true, false) == 2 &&
            TemporaryGateBlockagePolicy.ResolveAccessibilityResult(
                improved, true, 2, false, true) == 2 &&
            TemporaryGateBlockagePolicy.ResolveAccessibilityResult(
                improved, true, 0, true, true) == 0,
            "improved AI accessibility only relaxes result 2 with a proven friendly portal route");
        Check(TemporaryGateBlockagePolicy.ResolveAccessibilityResult(
                TemporaryGateBlockagePolicy.AlwaysPreventMode, true,
                0, false, false) == 1 &&
            TemporaryGateBlockagePolicy.ResolveAccessibilityResult(
                TemporaryGateBlockagePolicy.AlwaysPreventMode, true,
                2, false, false) == 1 &&
            TemporaryGateBlockagePolicy.ResolveAccessibilityResult(
                TemporaryGateBlockagePolicy.AlwaysPreventMode, false,
                2, true, true) == 2,
            "always-prevent remains scoped to living AI buildings and results 0/2");

        var portals = new List<PclPortalConnection>
        {
            new PclPortalConnection(10, 20, 30, ownerId: 2, buildingId: 100),
            new PclPortalConnection(30, 40, ownerId: 3, buildingId: 200)
        };
        GateBlockageEvaluation throughThirdAndMultiple =
            TemporaryGateBlockagePolicy.Evaluate(10, 40, portals);
        Check(throughThirdAndMultiple.Kind == GateBlockageEvaluationKind.ReachableViaFriendlyGate &&
                throughThirdAndMultiple.UsedPortalIndices.Length == 2 &&
                throughThirdAndMultiple.UsedPortalIndices[0] == 0 &&
                throughThirdAndMultiple.UsedPortalIndices[1] == 1,
            "friendly portal graph follows a third PCL and a multiple-gate chain");
        Check(TemporaryGateBlockagePolicy.Evaluate(
                10, 99, portals).Kind ==
                GateBlockageEvaluationKind.UnreachableEvenWithFriendlyGates &&
            TemporaryGateBlockagePolicy.Evaluate(
                10, 10, portals).Kind ==
                GateBlockageEvaluationKind.ReachableWithoutFriendlyGate,
            "friendly portal graph distinguishes permanent separation and an existing PCL connection");

        Func<int, bool> validPlayer = id => id >= 1 && id <= 8;
        Func<int, int, bool> allied = (first, second) => first == 2 && second == 3;
        Check(TemporaryGateBlockagePolicy.IsFriendlyPortalOwner(2, 2, validPlayer, allied) &&
                TemporaryGateBlockagePolicy.IsFriendlyPortalOwner(2, 3, validPlayer, allied) &&
                !TemporaryGateBlockagePolicy.IsFriendlyPortalOwner(2, 4, validPlayer, allied),
            "portal ownership accepts own and allied gates but rejects enemy gates");
        Check(TemporaryGateBlockagePolicy.IsGateOrDrawbridge(eStructs.STRUCT_GATE_MAIN) &&
                TemporaryGateBlockagePolicy.IsGateOrDrawbridge(eStructs.STRUCT_DRAWBRIDGE) &&
                !TemporaryGateBlockagePolicy.IsGateOrDrawbridge(eStructs.STRUCT_SIEGE_TOWER),
            "portal type policy includes gates and drawbridges but excludes unrelated linkages");
    }

    private static void TestQuarryPileTargetSelectionPolicy()
    {
        var candidates = new List<QuarryPileTargetCandidate>
        {
            new QuarryPileTargetCandidate(20, 20, 1, 0, true),
            new QuarryPileTargetCandidate(12, 10, 1, 4, false),
            new QuarryPileTargetCandidate(10, 10, 1, 5, false)
        };
        Check(QuarryPileTargetSelectionPolicy.TrySelectNearestAtPlacementTry(candidates, 1, 20, 20, out QuarryPileTargetCandidate nearest) &&
              nearest.X == 10 && nearest.Y == 10 && !nearest.IsCurrentPosition,
            "AI quarry-pile selection did not choose the valid candidate nearest to the Keep center");

        // A blocked closer position is absent because the runtime supplies only validated candidates.
        candidates = new List<QuarryPileTargetCandidate>
        {
            new QuarryPileTargetCandidate(20, 20, 1, 0, true),
            new QuarryPileTargetCandidate(12, 10, 1, 4, false)
        };
        Check(QuarryPileTargetSelectionPolicy.TrySelectNearestAtPlacementTry(candidates, 1, 20, 20, out nearest) &&
              nearest.X == 12 && nearest.Y == 10,
            "AI quarry-pile selection did not ignore a blocked nearer candidate");

        candidates = new List<QuarryPileTargetCandidate>
        {
            new QuarryPileTargetCandidate(9, 10, 2, 0, false),
            new QuarryPileTargetCandidate(11, 10, 1, 23, false),
            new QuarryPileTargetCandidate(10, 9, 1, 2, false)
        };
        Check(QuarryPileTargetSelectionPolicy.TrySelectNearestAtPlacementTry(candidates, 1, 20, 20, out nearest) &&
              nearest.X == 10 && nearest.Y == 9,
            "AI quarry-pile equal-distance tie did not use Vanilla try and candidate order");

        candidates = new List<QuarryPileTargetCandidate>
        {
            new QuarryPileTargetCandidate(10, 10, 1, 3, true),
            new QuarryPileTargetCandidate(15, 15, 1, 4, false)
        };
        Check(QuarryPileTargetSelectionPolicy.TrySelectNearestAtPlacementTry(candidates, 1, 20, 20, out nearest) &&
              nearest.IsCurrentPosition,
            "AI quarry-pile selection replaced an already optimal current position");

        candidates = new List<QuarryPileTargetCandidate>
        {
            new QuarryPileTargetCandidate(12, 10, 1, 4, false),
            new QuarryPileTargetCandidate(10, 10, 9, 5, false)
        };
        Check(QuarryPileTargetSelectionPolicy.TrySelectNearestAtPlacementTry(candidates, 1, 20, 20, out nearest) &&
              nearest.X == 12 && nearest.Y == 10 && nearest.PlacementTry == 1,
            "AI quarry-pile selection allowed a Keep-nearer outer Vanilla try to override try 1");

        candidates = new List<QuarryPileTargetCandidate>
        {
            new QuarryPileTargetCandidate(10, 10, 9, 5, true)
        };
        Check(!QuarryPileTargetSelectionPolicy.TrySelectNearestAtPlacementTry(candidates, 1, 20, 20, out _),
            "AI quarry-pile selection treated an outer current position as an allowed try-1 position");
        Check(!QuarryPileTargetSelectionPolicy.TrySelectNearestAtPlacementTry(
                Array.Empty<QuarryPileTargetCandidate>(),
                1,
                20,
                20,
                out _),
            "AI quarry-pile selection accepted an empty valid-candidate set");
    }

    private static void TestQuarryPileRotationReceipt()
    {
        var committed = new QuarryPileRotationReceipt(2, 100, 101, 40, 50, 7);
        Check(committed.Matches(2, 100, 101, 40, 50),
            "an identical request recognizes the committed replacement");
        Check(!committed.Matches(2, 100, 101, 41, 50) &&
            !committed.Matches(2, 100, 102, 40, 50) &&
            !committed.Matches(1, 100, 101, 40, 50) &&
            !committed.Matches(2, 99, 101, 40, 50),
            "a different request or live replacement cannot reuse the receipt");
        Check(!default(QuarryPileRotationReceipt).Matches(2, 100, 101, 40, 50),
            "a failed first attempt or a new mission has no matching receipt");
    }

    private static void TestQuarryPileVanillaGroupPolicy()
    {
        QuarryPileVanillaGroupResolution valid = QuarryPileVanillaGroupPolicy.Resolve(700, 700);
        Check(valid.Status == QuarryPileVanillaGroupStatus.Valid && valid.CanUse &&
              !valid.RepairsPileGroup && valid.GroupId == 700,
            "matching Vanilla quarry-pile groups were not accepted");

        QuarryPileVanillaGroupResolution missingPile = QuarryPileVanillaGroupPolicy.Resolve(701, 0);
        Check(missingPile.Status == QuarryPileVanillaGroupStatus.RepairMissingPileGroup &&
              missingPile.CanUse && missingPile.RepairsPileGroup && missingPile.GroupId == 701,
            "a missing legacy pile group was not resolved from its quarry");

        QuarryPileVanillaGroupResolution missingQuarry = QuarryPileVanillaGroupPolicy.Resolve(0, 701);
        QuarryPileVanillaGroupResolution conflict = QuarryPileVanillaGroupPolicy.Resolve(701, 702);
        Check(!missingQuarry.CanUse && missingQuarry.Status == QuarryPileVanillaGroupStatus.MissingQuarryGroup &&
              !conflict.CanUse && conflict.Status == QuarryPileVanillaGroupStatus.ConflictingGroups,
            "missing or conflicting Vanilla structure groups were not rejected fail-closed");

        var repairs = new List<QuarryPileVanillaGroupRepair>();
        var ambiguities = new List<int>();
        QuarryPileVanillaGroupRepairSummary summary = QuarryPileVanillaGroupPolicy.PlanRepairs(
            new[]
            {
                new QuarryPileVanillaGroupCandidate(10, 20, 500, 500, 0, true),
                new QuarryPileVanillaGroupCandidate(11, 21, 501, 0, 11, true),
                new QuarryPileVanillaGroupCandidate(12, 22, 502, 502, 12, true),
                new QuarryPileVanillaGroupCandidate(13, 23, 0, 0, 0, true),
                new QuarryPileVanillaGroupCandidate(14, 0, 504, 0, 0, false)
            },
            repairs,
            ambiguities);
        Check(summary.ValidPairs == 4 && summary.AlreadyValid == 1 &&
              summary.PlannedRepairs == 2 && summary.InvalidCandidates == 1 &&
              summary.AmbiguousPiles == 0 && summary.RejectedGroups == 1,
            "Vanilla quarry-pile group repair summary was incorrect");
        Check(repairs.Count == 2 &&
              repairs[0].QuarryId == 11 && repairs[0].PileId == 21 && repairs[0].GroupId == 501 &&
              repairs[0].AssignPileGroup && repairs[0].ClearLegacyReverseLink &&
              repairs[1].QuarryId == 12 && repairs[1].PileId == 22 && !repairs[1].AssignPileGroup &&
              repairs[1].ClearLegacyReverseLink,
            "missing Vanilla groups and legacy reverse links were not repaired deterministically");
        Check(QuarryPileVanillaGroupPolicy.IsLegacyReverseLink(11, 11) &&
              !QuarryPileVanillaGroupPolicy.IsLegacyReverseLink(11, 12) &&
              !QuarryPileVanillaGroupPolicy.IsLegacyReverseLink(0, 0),
            "legacy 1.0.84 reverse-link detection was not sufficiently narrow");

        repairs.Clear();
        ambiguities.Clear();
        summary = QuarryPileVanillaGroupPolicy.PlanRepairs(
            new[]
            {
                new QuarryPileVanillaGroupCandidate(30, 40, 600, 0, 30, true),
                new QuarryPileVanillaGroupCandidate(31, 40, 601, 0, 31, true),
                new QuarryPileVanillaGroupCandidate(32, 41, 602, 0, 32, false)
            },
            repairs,
            ambiguities);
        Check(repairs.Count == 0 && ambiguities.Count == 1 && ambiguities[0] == 40 &&
              summary.AmbiguousPiles == 1 && summary.InvalidCandidates == 1,
            "ambiguous or invalid Vanilla quarry-pile groups were not rejected fail-closed");
    }

    private static void TestGameSpeedRepeatScheduler()
    {
        const long frequency = 1000;
        var repeat = new GameSpeedRepeatScheduler();
        Check(!repeat.Update(true, true, false, false, 1000, frequency),
            "initial game-speed press incorrectly emitted a repeat");
        Check(!repeat.Update(true, false, false, false, 1249, frequency),
            "game-speed repeat fired before 250 ms");
        Check(repeat.Update(true, false, false, false, 1250, frequency),
            "game-speed repeat did not fire at 250 ms");
        Check(repeat.Update(true, false, false, false, 2000, frequency),
            "delayed game-speed repeat did not fire once");
        Check(!repeat.Update(true, false, false, false, 2001, frequency) &&
              !repeat.Update(true, false, false, false, 2249, frequency) &&
              repeat.Update(true, false, false, false, 2250, frequency),
            "game-speed repeat caught up in a burst instead of rescheduling from execution");

        repeat.Reset();
        repeat.Update(true, true, false, false, 3000, frequency);
        Check(!repeat.Update(true, false, true, false, 3250, frequency) &&
              !repeat.Update(true, false, false, false, 4000, frequency),
            "simultaneous opposite keys did not cancel until release");
        repeat.Update(false, false, false, false, 4001, frequency);
        Check(!repeat.Update(true, true, false, false, 5000, frequency) &&
              repeat.Update(true, false, false, false, 5250, frequency),
            "release did not re-arm game-speed repeat");

        repeat.Reset();
        Check(!repeat.Update(true, true, false, true, 6000, frequency) &&
              !repeat.Update(true, false, false, false, 7000, frequency),
            "boundary saturation resumed before key release");
        repeat.Reset();
        Check(!repeat.Update(true, true, false, false, 8000, frequency) &&
              !repeat.Update(true, false, false, true, 8250, frequency) &&
              !repeat.Update(true, false, false, false, 9000, frequency),
            "repeat reaching a boundary resumed before key release");
        repeat.Reset();
        Check(!repeat.Update(true, true, false, false, long.MaxValue - 10, frequency),
            "overflow-safe repeat arming emitted an action");

        Check(MultiplayerGameSpeedPolicy.TryResolve(
                40,
                MultiplayerGameSpeedPolicy.IncreaseAction,
                0,
                out int normalRepeatSpeed) && normalRepeatSpeed == 45 &&
              MultiplayerGameSpeedPolicy.TryResolve(
                normalRepeatSpeed,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                out int shiftedRepeatSpeed) && shiftedRepeatSpeed == 70 &&
              MultiplayerGameSpeedPolicy.TryResolve(
                shiftedRepeatSpeed,
                MultiplayerGameSpeedPolicy.IncreaseAction,
                0,
                out int unshiftedRepeatSpeed) && unshiftedRepeatSpeed == 75,
            "switching Shift during held repeats did not select 5/25/5 steps");
    }

    private static void TestBugfixesChoreSender()
    {
        var packet = new SurrenderExecutionPacket { PlayerId = 3 };
        byte[] first = GameNetworkAPI.Serialize(packet);
        byte[] second = GameNetworkAPI.Serialize(packet);
        Check(first.SequenceEqual(second),
            "the same unchanged BugfixesAndQoL Chore packet did not serialize deterministically twice");

        string workspaceRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
        string[] senderFiles =
        {
            "MultiplayerGameSpeedRuntime.cs",
            "QuarryPileRelocationRuntime.cs"
        };
        foreach (string fileName in senderFiles)
        {
            string source = File.ReadAllText(Directory.GetFiles(Path.Combine(workspaceRoot, "BugfixesAndQoL", "src"), fileName, SearchOption.AllDirectories).Single());
            Check(source.Contains("APIShared.Networking.ChoreTransport.TrySend("),
                fileName + " does not use the fail-closed Chore sender contract");
            Check(!source.Contains("ChoreNetworkTransport") && !source.Contains("SendRawBlob"),
                fileName + " retains the removed raw Chore transport");
        }
        string surrender = File.ReadAllText(Path.Combine(workspaceRoot, "BugfixesAndQoL", "src", "Multiplayer", "SurrenderFeature.cs"));
        Check(surrender.Contains("RegisterStableChore<SurrenderExecutionPacket>") &&
              surrender.Contains("executionChannel.Send(packet)") && !surrender.Contains("SendRawBlob"),
            "surrender execution must stay on the stable Chore sender contract");
        foreach (string fileName in new[] { "SiegeAmmoRestockFeature.cs", "SingleBuildingPauseHook.cs" })
        {
            string source = File.ReadAllText(Directory.GetFiles(Path.Combine(workspaceRoot, "BugfixesAndQoL", "src"), fileName, SearchOption.AllDirectories).Single());
            Check(source.Contains("RegisterStableAuthenticatedChore<") && source.Contains(".Send(packet)") &&
                  source.Contains("packet.PlayerId != message.SenderPlayerId") && !source.Contains("GetPacketEventFor<"),
                fileName + " must bind the acting player to the stable Chore issuer before applying state");
        }
        // The reset must enter the multiplayer queue before the engine's type toggle.
        // This source boundary constrains submission order, independently of native execution timing.
        string pause = File.ReadAllText(Path.Combine(workspaceRoot, "BugfixesAndQoL", "src", "Buildings", "SingleBuildingPauseHook.cs"));
        int typeToggle = pause.IndexOf("private unsafe void ToggleSelectedBuildingTypeMultiplayer(", StringComparison.Ordinal);
        int submitReset = pause.IndexOf("if (!TrySendPauseChore(", typeToggle, StringComparison.Ordinal);
        int vanillaToggle = pause.IndexOf("buttonTrampoline(self, parameter);", typeToggle, StringComparison.Ordinal);
        Check(submitReset > typeToggle && vanillaToggle > submitReset &&
            pause.Substring(submitReset, vanillaToggle - submitReset).Contains("ResetBuildingTypeAction"),
            "single-building overrides must enqueue their reset before the Vanilla type toggle");
        string climbSender = File.ReadAllText(Path.Combine(workspaceRoot, "Pathfinding", "src", "Assassins", "AssassinClimbRuntime.cs"));
        // API boundary guard only; Pathfinding's actual send/receive behavior is covered by its runtime fixtures.
        Check(climbSender.Contains(".RegisterStableAuthenticatedChore<AssassinClimbStatePacket>("),
            "AssassinClimbRuntime.cs does not register the authenticated Chore contract");
        Check(!climbSender.Contains("ChoreNetworkTransport") && !climbSender.Contains("SendRawBlob"),
            "AssassinClimbRuntime.cs retains the removed raw Chore transport");

    }

    private static void TestExtraFeaturesChoreSenderAndApiWiring()
    {
        var packet = new SurrenderExecutionPacket { PlayerId = 4 };
        byte[] first = GameNetworkAPI.Serialize(packet);
        byte[] second = GameNetworkAPI.Serialize(packet);
        Check(first.SequenceEqual(second),
            "the same unchanged ExtraFeatures Chore packet did not serialize deterministically twice");

        string workspaceRoot = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
        // The knight runtime is one partial class spread over KnightDismountRuntime*.cs.
        string extraSource = Path.Combine(workspaceRoot, "ExtraFeatures", "src");
        string knight = string.Join("\n", Directory.GetFiles(extraSource, "KnightDismountRuntime*.cs").Select(File.ReadAllText));
        string gatehouse = File.ReadAllText(Path.Combine(extraSource, "GatehouseAutomationRuntime.cs"));
        Check(knight.Contains("APIShared.Networking.ChoreTransport.TrySend("),
            "Knight command/save interception does not use the fail-closed Chore sender contract");
        Check(gatehouse.Contains(".RegisterStableChore<GatehouseAutomationPacket>(") &&
              gatehouse.Contains("packetChannel.Send(packet)") &&
              !gatehouse.Contains(".GetPacketEventFor<GatehouseAutomationPacket>()"),
            "Gatehouse toggles do not use the order-independent Chore channel");
        foreach (string source in new[] { knight, gatehouse })
            Check(!source.Contains("ChoreNetworkTransport") && !source.Contains("SendRawBlob"),
                "ExtraFeatures retains a raw Chore transport");
        Check(knight.Contains("APIShared.LocalSelectionSnapshot selection") && knight.Contains("selection[i].UnitId") &&
              knight.Contains("i < selection.Count") &&
              !knight.Contains("return GamePlayerManagerAPI.Instance.GetSelectedChimps();"),
            "ExtraFeatures selected-unit wrapper does not project UnitId values in order");
        Check(gatehouse.Contains("TryValidateGameId(") && gatehouse.Contains("int eventUnitId = args.UnitId;") &&
              !gatehouse.Contains("TryConvertSpanIndexToGameId") && !gatehouse.Contains("unitSpanIndex"),
            "ExtraFeatures Gatehouse query still applies the obsolete pre-1.45 index conversion");
        string manifest = File.ReadAllText(Path.Combine(workspaceRoot, "ExtraFeatures", "info.json"));
        string extraPlugin = File.ReadAllText(Path.Combine(workspaceRoot, "ExtraFeatures", "src", "ExtraFeaturesPlugin.cs"));
        string extraVersion = System.Text.RegularExpressions.Regex.Match(
            extraPlugin, "PluginVersion\\s*=\\s*\"([^\"]+)\"").Groups[1].Value;
        Check(!string.IsNullOrEmpty(extraVersion) && manifest.Contains("\"Version\": \"" + extraVersion + "\"") &&
              manifest.Contains("\"NetworkMode\": 1"),
            "ExtraFeatures manifest must match the plugin version and retain gameplay NetworkMode 1");
    }

    private static void TestSiegeAmmoRestockPolicyAndPacket()
    {
        // The shared rational planner must preserve the uniform water-fill contract,
        // including tie breaks and partial packages, independently of selection order.
        var roster = new[] { new SiegeAmmoRestockTarget(4, 5), new SiegeAmmoRestockTarget(1, 2),
            new SiegeAmmoRestockTarget(2, 1), new SiegeAmmoRestockTarget(3, 5) };
        foreach (SiegeAmmoRestockModifier mode in Enum.GetValues(typeof(SiegeAmmoRestockModifier)))
        foreach (int price in new[] { 1, 8, 10, 23 })
        foreach (int yieldCount in new[] { 1, 7, 20, 33, 65535 })
        foreach (int stock in new[] { 0, 1, 9, 10, 15, 200 })
        {
            bool uniform = SiegeAmmoRestockPolicy.TryCreatePlan(price, yieldCount, mode, stock, roster, out var baseline);
            bool rational = SiegeAmmoRestockPolicy.TryPlanQuoted(roster, new[] { price, price, price, price },
                new[] { yieldCount, yieldCount, yieldCount, yieldCount }, mode, stock, out var actual);
            Check(uniform == rational && (!uniform || baseline.StoneCost == actual.StoneCost &&
                baseline.AmmunitionAdded == actual.AmmunitionAdded && baseline.Targets.All(t =>
                    actual.Targets.Single(r => r.GlobalUnitId == t.GlobalUnitId).Ammunition == t.Ammunition)),
                "uniform and per-device plans disagree");
        }
        var mixed = new[] { new SiegeAmmoRestockTarget(2, 0), new SiegeAmmoRestockTarget(1, 0) };
        Check(SiegeAmmoRestockPolicy.TryPlanQuoted(mixed, new[] { 8, 10 }, new[] { 40, 20 },
            SiegeAmmoRestockModifier.Normal, 10, out var quoted) && quoted.StoneCost == 10 &&
            quoted.Targets[0].Ammunition == 14 && quoted.Targets[1].Ammunition == 13,
            "mixed rates spend one exact package with a single rounded debit");
        Check(SiegeAmmoRestockPolicy.TryPlanQuoted(mixed, new[] { 0, 10 }, new[] { 40, 20 },
            SiegeAmmoRestockModifier.Control, 0, out var free) && free.StoneCost == 0 &&
            free.Targets[0].Ammunition == 8 && free.Targets[1].Ammunition == 0, "free mixed refill");
        Check(!SiegeAmmoRestockPolicy.TryPlanQuoted(mixed, new[] { 0, 0 }, new[] { 0, 0 },
            SiegeAmmoRestockModifier.Shift, 10, out _), "zero yield is never billed");
        AssertRestock(
            new[] { new SiegeAmmoRestockTarget(20, 20), new SiegeAmmoRestockTarget(10, 30) },
            10, 20, SiegeAmmoRestockModifier.Normal, 100, 10, 20,
            new Dictionary<int, ushort> { [10] = 35, [20] = 35 },
            "20+30 normal pool");
        AssertRestock(
            new[] { new SiegeAmmoRestockTarget(1, 0), new SiegeAmmoRestockTarget(2, 100) },
            10, 20, SiegeAmmoRestockModifier.Normal, 100, 10, 20,
            new Dictionary<int, ushort> { [1] = 20, [2] = 100 },
            "strongly unequal stocks");
        AssertRestock(
            new[] { new SiegeAmmoRestockTarget(3, 5), new SiegeAmmoRestockTarget(1, 5), new SiegeAmmoRestockTarget(2, 5) },
            10, 5, SiegeAmmoRestockModifier.Normal, 100, 10, 5,
            new Dictionary<int, ushort> { [1] = 7, [2] = 7, [3] = 6 },
            "stable-ID remainder");
        AssertRestock(
            new[] { new SiegeAmmoRestockTarget(1, 20) },
            10, 20, SiegeAmmoRestockModifier.Shift, 100, 50, 100,
            new Dictionary<int, ushort> { [1] = 120 },
            "Shift modifier");
        AssertRestock(
            new[] { new SiegeAmmoRestockTarget(1, 20) },
            10, 20, SiegeAmmoRestockModifier.Control, 100, 2, 4,
            new Dictionary<int, ushort> { [1] = 24 },
            "Ctrl modifier");
        AssertRestock(
            new[] { new SiegeAmmoRestockTarget(1, 20) },
            10, 20, SiegeAmmoRestockModifier.ShiftAndControl, 100, 10, 20,
            new Dictionary<int, ushort> { [1] = 40 },
            "combined modifier");
        AssertRestock(
            new[] { new SiegeAmmoRestockTarget(1, 0), new SiegeAmmoRestockTarget(2, 0) },
            10, 20, SiegeAmmoRestockModifier.Normal, 3, 3, 6,
            new Dictionary<int, ushort> { [1] = 3, [2] = 3 },
            "scarce stone");
        AssertRestock(
            new[] { new SiegeAmmoRestockTarget(1, 0) },
            7, 13, SiegeAmmoRestockModifier.Control, 100, 2, 2,
            new Dictionary<int, ushort> { [1] = 2 },
            "Tweaker ratio and rounded Ctrl pool");
        AssertRestock(
            new[] { new SiegeAmmoRestockTarget(2, (ushort)short.MaxValue), new SiegeAmmoRestockTarget(1, short.MaxValue - 1) },
            10, 20, SiegeAmmoRestockModifier.Normal, 100, 1, 1,
            new Dictionary<int, ushort> { [1] = (ushort)short.MaxValue, [2] = (ushort)short.MaxValue },
            "native signed-16 saturation");

        AssertRestock(new[] { new SiegeAmmoRestockTarget(1, 32760) },
            10, 20, SiegeAmmoRestockModifier.Normal, 100, 4, 7,
            new Dictionary<int, ushort> { [1] = 32767 }, "positive native ammunition boundary");
        foreach (ushort invalid in new ushort[] { 32768, 65535 })
            Check(!SiegeAmmoRestockPolicy.TryCreatePlan(10, 20, SiegeAmmoRestockModifier.Normal, 100,
                new[] { new SiegeAmmoRestockTarget(1, invalid), new SiegeAmmoRestockTarget(2, 0) }, out _),
                "invalid native ammunition rejects the whole mixed batch before billing");
        Check(!SiegeAmmoRestockPolicy.TryCreatePlan(10, 20, SiegeAmmoRestockModifier.Normal, 100,
            new[] { new SiegeAmmoRestockTarget(1, 32767) }, out _), "full positive native ammunition is a no-op");
        AssertRestock(new[] { new SiegeAmmoRestockTarget(1, 0), new SiegeAmmoRestockTarget(2, 0) },
            10, 40000, SiegeAmmoRestockModifier.Normal, 100, 10, 40000,
            new Dictionary<int, ushort> { [1] = 20000, [2] = 20000 }, "large package remains valid across devices");
        Check(!SiegeAmmoRestockPolicy.TryCreatePlan(10, 20, SiegeAmmoRestockModifier.Normal, 0,
                new[] { new SiegeAmmoRestockTarget(1, 0) }, out _),
            "zero stone created a plan");
        Check(!SiegeAmmoRestockPolicy.TryCreatePlan(0, 20, SiegeAmmoRestockModifier.Normal, 10,
                new[] { new SiegeAmmoRestockTarget(1, 0) }, out _),
            "zero-cost Tweaker package created free ammunition");
        Check(!SiegeAmmoRestockPolicy.TryCreatePlan(10, 20, SiegeAmmoRestockModifier.Normal, 10,
                new[] { new SiegeAmmoRestockTarget(1, 0), new SiegeAmmoRestockTarget(1, 0) }, out _),
            "duplicate global IDs were accepted");
        Check(!SiegeAmmoRestockPolicy.TryCreatePlan(int.MaxValue, int.MaxValue, SiegeAmmoRestockModifier.Shift, int.MaxValue,
                new[] { new SiegeAmmoRestockTarget(1, 0) }, out SiegeAmmoRestockPlan overflowPlan) ||
              overflowPlan.AmmunitionAdded <= short.MaxValue,
            "overflow bypassed target capacity");

        var packet = new SiegeAmmoRestockPacket
        {
            ProtocolVersion = SiegeAmmoRestockPacket.CurrentProtocolVersion,
            PlayerId = 3,
            OperationId = 77,
            Modifier = (int)SiegeAmmoRestockModifier.Control,
            BaseStoneCost = 7,
            BaseAmmunitionAmount = 13,
            GlobalUnitIds = new[] { 11, 22, 33 }
        };
        SiegeAmmoRestockPacket decoded = MessagePackSerializer.Deserialize<SiegeAmmoRestockPacket>(
            MessagePackSerializer.Serialize(packet));
        Check(decoded.ProtocolVersion == packet.ProtocolVersion && decoded.PlayerId == packet.PlayerId &&
              decoded.OperationId == packet.OperationId && decoded.Modifier == packet.Modifier &&
              decoded.BaseStoneCost == packet.BaseStoneCost &&
              decoded.BaseAmmunitionAmount == packet.BaseAmmunitionAmount &&
              decoded.GlobalUnitIds.SequenceEqual(packet.GlobalUnitIds),
            "siege-ammunition packet formatter lost fields");

        packet.PlayerId = 8;
        packet.OperationId = int.MinValue;
        packet.BaseStoneCost = packet.BaseAmmunitionAmount = ushort.MaxValue;
        packet.GlobalUnitIds = Enumerable.Range(int.MaxValue - SiegeAmmoRestockPolicy.MaximumTargetCount + 1,
            SiegeAmmoRestockPolicy.MaximumTargetCount).ToArray();
        byte[] fullBody = MessagePackSerializer.Serialize(packet);
        var route = new APIShared.Networking.StablePacketKey("BugfixesAndQoL_Serp", SiegeAmmoRestockPacket.RouteId,
            APIShared.Networking.StablePacketTransport.AuthenticatedChore, SiegeAmmoRestockPacket.CurrentProtocolVersion);
        var envelope = new APIShared.Networking.StablePacketEnvelope(route, fullBody);
        byte[] capturedFrame = null;
        var result = APIShared.Networking.ChoreSendPolicy.SendSerializedOnce(envelope, 1004, true,
            value => MessagePackSerializer.Serialize(value), frame => { capturedFrame = frame; return true; },
            APIShared.Networking.ChoreSendPolicy.MaximumPayloadBytes);
        Check(result.Submitted && capturedFrame != null && capturedFrame.Length <= 1200,
            "128 maximum-width siege-ammunition target IDs must fit the stable Chore frame");

        packet.GlobalUnitIds = Enumerable.Range(1, SiegeAmmoRestockPolicy.MaximumTargetCount + 1).ToArray();
        bool oversizedRejected = false;
        try
        {
            MessagePackSerializer.Deserialize<SiegeAmmoRestockPacket>(MessagePackSerializer.Serialize(packet));
        }
        catch (MessagePackSerializationException)
        {
            oversizedRejected = true;
        }
        Check(oversizedRejected, "oversized siege-ammunition unit list was accepted");
        Check(SiegeAmmoRestockPolicy.ReplaceFirstTwoNumbers(
                "Reload (20 rocks for 10 stone)", 100, 50) ==
              "Reload (100 rocks for 50 stone)",
            "siege-ammunition tooltip numbers were not replaced");
        Check(SiegeAmmoRestockPolicy.ReplaceFirstTwoNumbers(
                "Nachladen (20 Felsen für 10 Steine)", 4, 2) ==
              "Nachladen (4 Felsen für 2 Steine)",
            "localized siege-ammunition tooltip numbers were not replaced");
        Check(SiegeAmmoRestockPolicy.ReplaceFirstTwoNumbers("Reload", 100, 50) == "Reload",
            "numberless siege-ammunition tooltip was corrupted");
    }

    private static void AssertRestock(
        SiegeAmmoRestockTarget[] targets,
        int baseCost,
        int baseAmount,
        SiegeAmmoRestockModifier modifier,
        int availableStone,
        int expectedCost,
        int expectedAdded,
        Dictionary<int, ushort> expected,
        string label)
    {
        Check(SiegeAmmoRestockPolicy.TryCreatePlan(
                baseCost, baseAmount, modifier, availableStone, targets, out SiegeAmmoRestockPlan plan),
            $"{label}: no plan");
        Check(plan.StoneCost == expectedCost && plan.AmmunitionAdded == expectedAdded,
            $"{label}: totals differ ({plan.StoneCost}/{plan.AmmunitionAdded})");
        Check(plan.Targets.Length == expected.Count &&
              plan.Targets.All(target => expected.TryGetValue(target.GlobalUnitId, out ushort ammunition) &&
                                         ammunition == target.Ammunition),
            $"{label}: distribution differs");
        long before = targets.Sum(target => (long)target.Ammunition);
        long after = plan.Targets.Sum(target => (long)target.Ammunition);
        Check(after - before == plan.AmmunitionAdded, $"{label}: ammunition conservation failed");
    }

    private static void TestMultiplayerGameSpeedPolicyAndPacket()
    {
        Check(MultiplayerGameSpeedPolicy.MaximumSpeed == 1500,
            "Script Extender default maximum game speed is not 1500");
        Check(MultiplayerGameSpeedPolicy.ProtocolVersion == 2,
            "multiplayer time-control protocol is not version 2");

        byte[] legacyDisabled = MessagePackSerializer.Serialize(false);
        byte[] legacyEveryone = MessagePackSerializer.Serialize(true);
        Check(MessagePackSerializer.Deserialize<MultiplayerTimeControlPermission>(legacyDisabled) ==
                MultiplayerTimeControlPermission.Disabled &&
              MessagePackSerializer.Deserialize<MultiplayerTimeControlPermission>(legacyEveryone) ==
                MultiplayerTimeControlPermission.Everyone,
            "legacy Boolean multiplayer time-control values were not migrated");
        foreach (MultiplayerTimeControlPermission permission in new[]
        {
            MultiplayerTimeControlPermission.Disabled,
            MultiplayerTimeControlPermission.OnlyHost,
            MultiplayerTimeControlPermission.Everyone
        })
        {
            byte[] permissionBytes = MessagePackSerializer.Serialize(permission);
            Check(MessagePackSerializer.Deserialize<MultiplayerTimeControlPermission>(permissionBytes) == permission,
                $"multiplayer time-control permission [{permission}] did not round-trip");
        }

        bool invalidPermissionTypeRejected = false;
        try
        {
            MessagePackSerializer.Deserialize<MultiplayerTimeControlPermission>(
                MessagePackSerializer.Serialize("invalid"));
        }
        catch (MessagePackSerializationException)
        {
            invalidPermissionTypeRejected = true;
        }
        Check(invalidPermissionTypeRejected,
            "invalid multiplayer time-control MessagePack type was accepted");

        bool invalidPermissionValueRejected = false;
        try
        {
            MessagePackSerializer.Deserialize<MultiplayerTimeControlPermission>(
                MessagePackSerializer.Serialize(3));
        }
        catch (MessagePackSerializationException)
        {
            invalidPermissionValueRejected = true;
        }
        Check(invalidPermissionValueRejected,
            "invalid multiplayer time-control enum value was accepted");

        bool invalidPermissionSerializationRejected = false;
        try
        {
            MessagePackSerializer.Serialize((MultiplayerTimeControlPermission)3);
        }
        catch (MessagePackSerializationException)
        {
            invalidPermissionSerializationRejected = true;
        }
        Check(invalidPermissionSerializationRejected,
            "invalid multiplayer time-control enum value was serialized");

        Check(!MultiplayerTimeControlPolicy.CanRequest(MultiplayerTimeControlPermission.Disabled, false) &&
              !MultiplayerTimeControlPolicy.CanRequest(MultiplayerTimeControlPermission.Disabled, true) &&
              !MultiplayerTimeControlPolicy.CanRequest(MultiplayerTimeControlPermission.OnlyHost, false) &&
              MultiplayerTimeControlPolicy.CanRequest(MultiplayerTimeControlPermission.OnlyHost, true) &&
              MultiplayerTimeControlPolicy.CanRequest(MultiplayerTimeControlPermission.Everyone, false) &&
              MultiplayerTimeControlPolicy.CanRequest(MultiplayerTimeControlPermission.Everyone, true),
            "multiplayer time-control host/client permission matrix is incorrect");

        Check(MultiplayerGameSpeedPolicy.TryResolvePausePacket(
                MultiplayerGameSpeedPolicy.ProtocolVersion,
                MultiplayerGameSpeedPolicy.PauseAction,
                0,
                0,
                out bool running) && !running &&
              MultiplayerGameSpeedPolicy.TryResolvePausePacket(
                MultiplayerGameSpeedPolicy.ProtocolVersion,
                MultiplayerGameSpeedPolicy.PauseAction,
                0,
                1,
                out bool paused) && paused,
            "valid multiplayer pause targets were rejected");
        Check(!MultiplayerGameSpeedPolicy.TryResolvePausePacket(
                MultiplayerGameSpeedPolicy.ProtocolVersion,
                MultiplayerGameSpeedPolicy.PauseAction,
                0,
                2,
                out _) &&
              !MultiplayerGameSpeedPolicy.TryResolvePausePacket(
                MultiplayerGameSpeedPolicy.ProtocolVersion,
                MultiplayerGameSpeedPolicy.PauseAction,
                10,
                1,
                out _),
            "invalid multiplayer pause payload was accepted");
        Check(!MultiplayerGameSpeedPolicy.TryResolvePacket(
                40,
                MultiplayerGameSpeedPolicy.ProtocolVersion,
                MultiplayerGameSpeedPolicy.IncreaseAction,
                0,
                1,
                MultiplayerGameSpeedPolicy.MaximumSpeed,
                out _),
            "game-speed action accepted a pause target");

        Check(MultiplayerGameSpeedPolicy.TryResolveDelivery(
                MultiplayerGameSpeedPolicy.PauseAction,
                0,
                1,
                out MultiplayerTimeControlDelivery pauseDelivery) &&
              pauseDelivery == MultiplayerTimeControlDelivery.Chore,
            "multiplayer pause did not select Chore delivery");
        Check(MultiplayerGameSpeedPolicy.TryResolveDelivery(
                MultiplayerGameSpeedPolicy.PauseAction,
                0,
                0,
                out MultiplayerTimeControlDelivery unpauseDelivery) &&
              unpauseDelivery == MultiplayerTimeControlDelivery.Direct,
            "multiplayer unpause did not select direct delivery");
        foreach (int speedAction in new[]
        {
            MultiplayerGameSpeedPolicy.IncreaseAction,
            MultiplayerGameSpeedPolicy.DecreaseAction,
            MultiplayerGameSpeedPolicy.SetAction,
            MultiplayerGameSpeedPolicy.FastIncreaseAction,
            MultiplayerGameSpeedPolicy.FastDecreaseAction
        })
        {
            int target = speedAction == MultiplayerGameSpeedPolicy.SetAction ? 70 : 0;
            Check(MultiplayerGameSpeedPolicy.TryResolveDelivery(
                    speedAction,
                    target,
                    0,
                    out MultiplayerTimeControlDelivery speedDelivery) &&
                  speedDelivery == MultiplayerTimeControlDelivery.Chore,
                $"multiplayer game-speed action [{speedAction}] did not retain Chore delivery");
        }
        Check(!MultiplayerGameSpeedPolicy.TryResolveDelivery(
                MultiplayerGameSpeedPolicy.PauseAction,
                10,
                0,
                out _) &&
              !MultiplayerGameSpeedPolicy.TryResolveDelivery(
                MultiplayerGameSpeedPolicy.PauseAction,
                0,
                2,
                out _) &&
              !MultiplayerGameSpeedPolicy.TryResolveDelivery(
                MultiplayerGameSpeedPolicy.IncreaseAction,
                0,
                1,
                out _) &&
              !MultiplayerGameSpeedPolicy.TryResolveDelivery(999, 0, 0, out _),
            "invalid or mixed multiplayer time-control payload selected a delivery");
        Check(MultiplayerGameSpeedPolicy.ShouldApplyPauseState(true, false) &&
              !MultiplayerGameSpeedPolicy.ShouldApplyPauseState(false, false) &&
              MultiplayerGameSpeedPolicy.ShouldApplyPauseState(false, true) &&
              !MultiplayerGameSpeedPolicy.ShouldApplyPauseState(true, true),
            "multiplayer pause idempotency policy is incorrect");

        Check(MultiplayerGameSpeedPolicy.TryResolvePacket(
                40,
                MultiplayerGameSpeedPolicy.ProtocolVersion,
                MultiplayerGameSpeedPolicy.IncreaseAction,
                0,
                out int increased) && increased == 45,
            "multiplayer game-speed increase did not advance one step");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                40,
                MultiplayerGameSpeedPolicy.DecreaseAction,
                0,
                out int decreased) && decreased == 35,
            "multiplayer game-speed decrease did not retreat one step");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                10,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                out int fastFromMinimum) && fastFromMinimum == 35,
            "fast game-speed increase from minimum did not advance 25");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                15,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                out int fastFromFifteen) && fastFromFifteen == 40,
            "fast game-speed increase from 15 did not advance 25");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                20,
                MultiplayerGameSpeedPolicy.FastDecreaseAction,
                0,
                out int fastBelowMinimum) && fastBelowMinimum == MultiplayerGameSpeedPolicy.MinimumSpeed,
            "fast game-speed decrease did not clamp to the lower bound");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                20,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                out int fastFromTwenty) && fastFromTwenty == 45,
            "fast game-speed increase from 20 did not advance 25");
        Check(MultiplayerGameSpeedPolicy.TryResolvePacket(
                75,
                MultiplayerGameSpeedPolicy.ProtocolVersion,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                out int fastAboveNinety) && fastAboveNinety == 100,
            "fast synchronized game-speed increase was incorrectly clamped at 90");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                75,
                MultiplayerGameSpeedPolicy.FastDecreaseAction,
                0,
                out int fastDecreaseFromSeventyFive) && fastDecreaseFromSeventyFive == 50,
            "fast game-speed decrease from 75 did not retreat 25");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                80,
                MultiplayerGameSpeedPolicy.FastDecreaseAction,
                0,
                out int fastFromEighty) && fastFromEighty == 55,
            "fast game-speed decrease from 80 did not retreat 25");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                85,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                out int fastFromEightyFive) && fastFromEightyFive == 110,
            "fast game-speed increase from 85 did not advance beyond 90");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                90,
                MultiplayerGameSpeedPolicy.FastDecreaseAction,
                0,
                out int fastFromMaximum) && fastFromMaximum == 65,
            "fast game-speed decrease from maximum did not retreat 25");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                90,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                out int fastAboveVanillaMaximum) && fastAboveVanillaMaximum == 115,
            "fast game-speed increase was incorrectly clamped at Vanilla's upper bound");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                1490,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                out int fastAtConfiguredMaximum) &&
              fastAtConfiguredMaximum == MultiplayerGameSpeedPolicy.MaximumSpeed,
            "fast game-speed increase did not clamp to Script Extender's default maximum");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                920,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                925,
                out int fastAtDeliberateCustomMaximum) && fastAtDeliberateCustomMaximum == 925,
            "fast game-speed increase ignored a deliberately different Script Extender maximum");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                75,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                90,
                out int fastAtCustomMaximum) && fastAtCustomMaximum == 90,
            "fast game-speed increase ignored a custom Script Extender maximum");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                85,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                0,
                92,
                out int fastAtNonStepMaximum) && fastAtNonStepMaximum == 92,
            "fast game-speed increase did not retain a non-step Script Extender maximum");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                10,
                MultiplayerGameSpeedPolicy.FastDecreaseAction,
                0,
                out int fastAtMinimum) && fastAtMinimum == MultiplayerGameSpeedPolicy.MinimumSpeed,
            "fast game-speed decrease exceeded the lower bound at 10");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                MultiplayerGameSpeedPolicy.MaximumSpeed,
                MultiplayerGameSpeedPolicy.IncreaseAction,
                0,
                out int maximum) && maximum == MultiplayerGameSpeedPolicy.MaximumSpeed,
            "multiplayer game-speed increase exceeded the upper bound");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                MultiplayerGameSpeedPolicy.MinimumSpeed,
                MultiplayerGameSpeedPolicy.DecreaseAction,
                0,
                out int minimum) && minimum == MultiplayerGameSpeedPolicy.MinimumSpeed,
            "multiplayer game-speed decrease exceeded the lower bound");
        Check(MultiplayerGameSpeedPolicy.TryResolve(
                40,
                MultiplayerGameSpeedPolicy.SetAction,
                65,
                out int absolute) && absolute == 65,
            "multiplayer game-speed absolute target was not retained");
        Check(!MultiplayerGameSpeedPolicy.TryResolve(40, 999, 0, out _),
            "unknown multiplayer game-speed action was accepted");
        Check(!MultiplayerGameSpeedPolicy.TryResolve(
                40,
                MultiplayerGameSpeedPolicy.IncreaseAction,
                MultiplayerGameSpeedPolicy.MinimumSpeed,
                out _),
            "multiplayer game-speed increase accepted a target reserved for Set");
        Check(!MultiplayerGameSpeedPolicy.TryResolve(
                40,
                MultiplayerGameSpeedPolicy.DecreaseAction,
                MultiplayerGameSpeedPolicy.MaximumSpeed,
                out _),
            "multiplayer game-speed decrease accepted a target reserved for Set");
        Check(!MultiplayerGameSpeedPolicy.TryResolve(
                40,
                MultiplayerGameSpeedPolicy.FastIncreaseAction,
                MultiplayerGameSpeedPolicy.MaximumSpeed,
                out _),
            "fast multiplayer game-speed increase accepted a target reserved for Set");
        Check(!MultiplayerGameSpeedPolicy.TryResolve(
                40,
                MultiplayerGameSpeedPolicy.FastDecreaseAction,
                MultiplayerGameSpeedPolicy.MinimumSpeed,
                out _),
            "fast multiplayer game-speed decrease accepted a target reserved for Set");
        Check(!MultiplayerGameSpeedPolicy.TryResolve(40, MultiplayerGameSpeedPolicy.SetAction, 64, out _),
            "non-step multiplayer game-speed target was accepted");
        Check(!MultiplayerGameSpeedPolicy.TryResolve(
                40,
                MultiplayerGameSpeedPolicy.SetAction,
                MultiplayerGameSpeedPolicy.MaximumSpeed + MultiplayerGameSpeedPolicy.SpeedStep,
                out _),
            "out-of-range multiplayer game-speed target was accepted");
        Check(!MultiplayerGameSpeedPolicy.TryResolvePacket(
                40,
                MultiplayerGameSpeedPolicy.ProtocolVersion + 1,
                MultiplayerGameSpeedPolicy.IncreaseAction,
                0,
                out _),
            "unknown multiplayer game-speed protocol was accepted");

        var packet = new MultiplayerGameSpeedChangePacket
        {
            ProtocolVersion = MultiplayerGameSpeedPolicy.ProtocolVersion,
            Action = MultiplayerGameSpeedPolicy.SetAction,
            TargetSpeed = 70,
            PauseState = 0
        };
        byte[] serialized = MessagePackSerializer.Serialize(packet);
        MultiplayerGameSpeedChangePacket roundTrip =
            MessagePackSerializer.Deserialize<MultiplayerGameSpeedChangePacket>(serialized);
        Check(roundTrip.ProtocolVersion == packet.ProtocolVersion &&
            roundTrip.Action == packet.Action &&
            roundTrip.TargetSpeed == packet.TargetSpeed &&
            roundTrip.PauseState == packet.PauseState,
            "multiplayer game-speed packet did not round-trip");

        byte[] forwardBuffer = MessagePackSerializer.Serialize(new FutureMultiplayerGameSpeedPacket
        {
            ProtocolVersion = MultiplayerGameSpeedPolicy.ProtocolVersion,
            Action = MultiplayerGameSpeedPolicy.SetAction,
            TargetSpeed = 75,
            PauseState = 0,
            FutureField = "future-field"
        });
        MultiplayerGameSpeedChangePacket forwardPacket =
            MessagePackSerializer.Deserialize<MultiplayerGameSpeedChangePacket>(forwardBuffer);
        Check(forwardPacket.ProtocolVersion == MultiplayerGameSpeedPolicy.ProtocolVersion &&
            forwardPacket.Action == MultiplayerGameSpeedPolicy.SetAction &&
            forwardPacket.TargetSpeed == 75 &&
            forwardPacket.PauseState == 0,
            "multiplayer game-speed formatter rejected an unknown trailing field");
    }

    private static void TestMarketTradeIntegration()
    {
        int beginPlayer = -1;
        int beginGood = -1;
        int endPlayer = -1;
        int endGood = -1;
        Action<int, int> begin = (playerId, good) =>
        {
            beginPlayer = playerId;
            beginGood = good;
        };
        Action<int, int> end = (playerId, good) =>
        {
            endPlayer = playerId;
            endGood = good;
        };

        MarketTradeIntegration.RegisterSingleBuyGuards(begin, end);
        Check(MarketTradeIntegration.HasSingleBuyGuards,
            "market-trade integration did not retain registered guards");
        MarketTradeIntegration.BeginSingleBuy(3, 7);
        MarketTradeIntegration.EndSingleBuy(3, 7);
        Check(beginPlayer == 3 && beginGood == 7 && endPlayer == 3 && endGood == 7,
            "market-trade integration did not forward the guarded purchase identity");

        MarketTradeIntegration.UnregisterSingleBuyGuards((_, __) => { });
        Check(MarketTradeIntegration.HasSingleBuyGuards,
            "a non-owner removed the market-trade integration callbacks");
        MarketTradeIntegration.UnregisterSingleBuyGuards(begin);
        Check(!MarketTradeIntegration.HasSingleBuyGuards,
            "the market-trade integration owner could not unregister its callbacks");
    }

    private static void TestAIMarketNativeResolution()
    {
        byte[] buy = ParseHex(AIMarketVanillaPricePolicy.BuyPriceFunctionPattern);
        byte[] sell = ParseHex(AIMarketVanillaPricePolicy.SellPriceFunctionPattern);
        byte[] referenceImage = CreateExecutableTestImage(0xD1000);
        CopyAt(referenceImage, AIMarketVanillaPricePolicy.BuyPriceFunctionRva, buy);
        CopyAt(referenceImage, AIMarketVanillaPricePolicy.SellPriceFunctionRva, sell);
        CopyAt(referenceImage, 0x2000, buy);

        NativeResolution reference = NativePatternResolver.ResolveUnique(
            referenceImage,
            AIMarketVanillaPricePolicy.BuyPriceFunctionPattern,
            AIMarketVanillaPricePolicy.BuyPriceFunctionRva,
            referenceHashMatches: true,
            "test buy helper");
        Check(
            reference.Rva == AIMarketVanillaPricePolicy.BuyPriceFunctionRva &&
            reference.Method == "reference-rva",
            "matching hash did not use the validated reference RVA exclusively");

        byte[] fallbackImage = CreateExecutableTestImage(0x10000);
        CopyAt(fallbackImage, 0x3000, buy);
        CopyAt(fallbackImage, 0x5000, sell);
        NativeResolution fallbackBuy = NativePatternResolver.ResolveUnique(
            fallbackImage,
            AIMarketVanillaPricePolicy.BuyPriceFunctionPattern,
            AIMarketVanillaPricePolicy.BuyPriceFunctionRva,
            referenceHashMatches: false,
            "test buy helper");
        NativeResolution fallbackSell = NativePatternResolver.ResolveUnique(
            fallbackImage,
            AIMarketVanillaPricePolicy.SellPriceFunctionPattern,
            AIMarketVanillaPricePolicy.SellPriceFunctionRva,
            referenceHashMatches: false,
            "test sell helper");
        Check(
            fallbackBuy.Rva == 0x3000 && fallbackSell.Rva == 0x5000 &&
            fallbackBuy.Method == "signature-fallback" && fallbackSell.Method == "signature-fallback",
            "unknown hash did not resolve both unique executable signatures");

        byte[] missingImage = CreateExecutableTestImage(0x10000);
        CopyAt(missingImage, 0x3000, buy);
        ExpectInvalidOperation(
            () => NativePatternResolver.ResolveUnique(
                missingImage,
                AIMarketVanillaPricePolicy.SellPriceFunctionPattern,
                AIMarketVanillaPricePolicy.SellPriceFunctionRva,
                referenceHashMatches: false,
                "missing sell helper"),
            "missing AI market signature was accepted");

        byte[] ambiguousImage = CreateExecutableTestImage(0x10000);
        CopyAt(ambiguousImage, 0x3000, buy);
        CopyAt(ambiguousImage, 0x5000, buy);
        ExpectInvalidOperation(
            () => NativePatternResolver.ResolveUnique(
                ambiguousImage,
                AIMarketVanillaPricePolicy.BuyPriceFunctionPattern,
                AIMarketVanillaPricePolicy.BuyPriceFunctionRva,
                referenceHashMatches: false,
                "ambiguous buy helper"),
            "ambiguous AI market signature was accepted");
    }

    private static void TestAiStoneReserveNativeResolution()
    {
        string pattern = AiStoneReserveNativeDefinition.SellerReservePattern;
        int referenceRva = AiStoneReserveNativeDefinition.SellerReservePatternRva;
        byte[] bytes = MaterializePattern(pattern, 0x5A);
        Check(
            AiStoneReserveNativeDefinition.SellerReserveHookRva == 0x3F156 &&
            AiStoneReserveNativeDefinition.SellerReserveOverwriteLength == 20 &&
            bytes[AiStoneReserveNativeDefinition.SellerReserveHookOffset] == 0x42 &&
            bytes[AiStoneReserveNativeDefinition.SellerReserveHookOffset + 1] == 0x8D &&
            bytes[AiStoneReserveNativeDefinition.SellerReserveHookOffset + 2] == 0x14 &&
            bytes[AiStoneReserveNativeDefinition.SellerReserveHookOffset + 3] == 0x18,
            "AI stone-reserve hook offset does not point at the verified common threshold block");

        byte[] referenceImage = CreateExecutableTestImage(referenceRva + 0x1000);
        CopyAt(referenceImage, referenceRva, bytes);
        CopyAt(referenceImage, 0x3000, bytes);
        NativeResolution reference = NativePatternResolver.ResolveUnique(
            referenceImage,
            pattern,
            referenceRva,
            referenceHashMatches: true,
            "test AI seller stone reserve");
        Check(reference.Rva == referenceRva && reference.Method == "reference-rva",
            "AI stone-reserve matching hash did not use only the validated reference RVA");

        byte[] fallbackImage = CreateExecutableTestImage(0x10000);
        CopyAt(fallbackImage, 0x3000, bytes);
        NativeResolution fallback = NativePatternResolver.ResolveUnique(
            fallbackImage,
            pattern,
            referenceRva,
            referenceHashMatches: false,
            "test AI seller stone reserve");
        Check(fallback.Rva == 0x3000 && fallback.Method == "signature-fallback",
            "AI stone-reserve unknown hash did not use its unique executable signature");

        ExpectInvalidOperation(
            () => NativePatternResolver.ResolveUnique(
                CreateExecutableTestImage(0x10000),
                pattern,
                referenceRva,
                referenceHashMatches: false,
                "missing AI seller stone reserve"),
            "missing AI stone-reserve signature was accepted");

        byte[] ambiguousImage = CreateExecutableTestImage(0x10000);
        CopyAt(ambiguousImage, 0x3000, bytes);
        CopyAt(ambiguousImage, 0x5000, bytes);
        ExpectInvalidOperation(
            () => NativePatternResolver.ResolveUnique(
                ambiguousImage,
                pattern,
                referenceRva,
                referenceHashMatches: false,
                "ambiguous AI seller stone reserve"),
            "ambiguous AI stone-reserve signature was accepted");

        TestAiStoneLayoutSignature(
            AiStoneReserveNativeDefinition.AivSlotLayoutPattern,
            AiStoneReserveNativeDefinition.AivSlotLayoutPatternRva,
            "AIV slot layout");
        TestAiStoneLayoutSignature(
            AiStoneReserveNativeDefinition.AivStepLayoutPattern,
            AiStoneReserveNativeDefinition.AivStepLayoutPatternRva,
            "AIV step layout");
        TestAiStoneLayoutSignature(
            AiStoneReserveNativeDefinition.AivHighestFramePattern,
            AiStoneReserveNativeDefinition.AivHighestFramePatternRva,
            "AIV highest-frame layout");
        TestAiStoneLayoutSignature(
            AiStoneReserveNativeDefinition.AivInitialFirstBuildStatePattern,
            AiStoneReserveNativeDefinition.AivInitialFirstBuildStatePatternRva,
            "AIV initial first-build state");
        TestAiStoneLayoutSignature(
            AiStoneReserveNativeDefinition.AivResourceShortageReturnPattern,
            AiStoneReserveNativeDefinition.AivResourceShortageReturnPatternRva,
            "AIV resource-shortage state preservation");
        TestAiStoneLayoutSignature(
            AiStoneReserveNativeDefinition.AivFirstBuildSuccessPattern,
            AiStoneReserveNativeDefinition.AivFirstBuildSuccessPatternRva,
            "AIV first-build success state");
        TestAiStoneLayoutSignature(
            AiStoneReserveNativeDefinition.AivPlacementRetryPattern,
            AiStoneReserveNativeDefinition.AivPlacementRetryPatternRva,
            "AIV placement-retry state");
    }

    private static void TestAiStoneLayoutSignature(string pattern, int referenceRva, string name)
    {
        byte[] bytes = MaterializePattern(pattern, 0x5A);
        byte[] referenceImage = CreateExecutableTestImage(referenceRva + bytes.Length + 0x1000);
        CopyAt(referenceImage, referenceRva, bytes);
        NativeResolution reference = NativePatternResolver.ResolveUnique(
            referenceImage,
            pattern,
            referenceRva,
            referenceHashMatches: true,
            name);
        Check(reference.Rva == referenceRva && reference.Method == "reference-rva",
            $"AI stone-reserve {name} did not resolve at its reference RVA");

        byte[] fallbackImage = CreateExecutableTestImage(0x10000);
        CopyAt(fallbackImage, 0x3000, bytes);
        NativeResolution fallback = NativePatternResolver.ResolveUnique(
            fallbackImage,
            pattern,
            referenceRva,
            referenceHashMatches: false,
            name);
        Check(fallback.Rva == 0x3000 && fallback.Method == "signature-fallback",
            $"AI stone-reserve {name} did not resolve by unique fallback signature");

        ExpectInvalidOperation(
            () => NativePatternResolver.ResolveUnique(
                CreateExecutableTestImage(0x10000),
                pattern,
                referenceRva,
                referenceHashMatches: false,
                name),
            $"missing AI stone-reserve {name} signature was accepted");

        byte[] ambiguousImage = CreateExecutableTestImage(0x10000);
        CopyAt(ambiguousImage, 0x3000, bytes);
        CopyAt(ambiguousImage, 0x5000, bytes);
        ExpectInvalidOperation(
            () => NativePatternResolver.ResolveUnique(
                ambiguousImage,
                pattern,
                referenceRva,
                referenceHashMatches: false,
                name),
            $"ambiguous AI stone-reserve {name} signature was accepted");
    }

    private static void TestAiStoneReservePolicy()
    {
        Check(
            AiStoneReservePolicy.TryGetPlayerId(
                3UL * AiStoneReservePolicy.PlayerResourceStrideElements,
                out int playerId) && playerId == 3,
            "AI stone-reserve policy did not decode a valid seller player offset");
        Check(
            !AiStoneReservePolicy.TryGetPlayerId(
                3UL * AiStoneReservePolicy.PlayerResourceStrideElements + 1,
                out _) &&
            !AiStoneReservePolicy.TryGetPlayerId(0, out _) &&
            !AiStoneReservePolicy.TryGetPlayerId(
                9UL * AiStoneReservePolicy.PlayerResourceStrideElements,
                out _),
            "AI stone-reserve policy accepted an invalid seller player offset");

        int[] ownerPlayerIds = new int[AiStoneReservePolicy.LiveAivSlotCount];
        ownerPlayerIds[3] = 3;
        Check(
            AiStoneReservePolicy.TryFindUniquePlayerSlot(
                ownerPlayerIds, 3, out int liveSlotIndex) && liveSlotIndex == 3,
            "AI stone-reserve policy did not find the unique player AIV slot");
        Check(
            !AiStoneReservePolicy.TryFindUniquePlayerSlot(ownerPlayerIds, 9, out _) &&
            !AiStoneReservePolicy.TryFindUniquePlayerSlot(new int[7], 3, out _),
            "AI stone-reserve policy accepted an invalid player or live-slot view");
        ownerPlayerIds[4] = 3;
        Check(
            !AiStoneReservePolicy.TryFindUniquePlayerSlot(ownerPlayerIds, 3, out _),
            "AI stone-reserve policy accepted duplicate player AIV slots");

        Check(
            AiStoneReservePolicy.IsValidMaximumBuildStep(0, 1) &&
            AiStoneReservePolicy.IsValidMaximumBuildStep(999, 1000) &&
            !AiStoneReservePolicy.IsValidMaximumBuildStep(-1, 1000) &&
            !AiStoneReservePolicy.IsValidMaximumBuildStep(1000, 1000) &&
            !AiStoneReservePolicy.IsValidMaximumBuildStep(0, 0),
            "AI stone-reserve maximum build-step validation is incorrect");

        var costs = new Dictionary<short, int?>
        {
            { 100, 20 },
            { 101, 40 },
            { 102, null },
            { 103, 0 },
            { 104, -1 }
        };
        int reserve = 0;
        Check(
            AiStoneReservePolicy.TryAccumulateReserve(0, 100, type => costs[type], ref reserve) &&
            AiStoneReservePolicy.TryAccumulateReserve(3, 100, type => costs[type], ref reserve) &&
            AiStoneReservePolicy.TryAccumulateReserve(4, 100, type => costs[type], ref reserve) &&
            AiStoneReservePolicy.TryAccumulateReserve(5, 100, type => costs[type], ref reserve) &&
            AiStoneReservePolicy.TryAccumulateReserve(1, 100, type => costs[type], ref reserve) &&
            reserve == 20,
            "AI stone-reserve policy included a state other than Vanilla's initial first-build state");

        Check(
            AiStoneReservePolicy.TryAccumulateReserve(1, 101, type => costs[type], ref reserve) &&
            reserve == 40,
            "AI stone-reserve policy did not select the largest pending first-build cost");

        costs[100] = 65;
        Check(
            AiStoneReservePolicy.TryAccumulateReserve(1, 100, type => costs[type], ref reserve) &&
            reserve == 65,
            "AI stone-reserve policy cached a stale building cost");

        Check(
            AiStoneReservePolicy.TryAccumulateReserve(1, 102, type => costs[type], ref reserve) &&
            AiStoneReservePolicy.TryAccumulateReserve(1, 103, type => costs[type], ref reserve) &&
            reserve == 65,
            "AI stone-reserve policy did not ignore commands without a positive stone cost");

        int invalidReserve = 0;
        Check(
            !AiStoneReservePolicy.TryAccumulateReserve(2, 100, type => costs[type], ref invalidReserve) &&
            !AiStoneReservePolicy.TryAccumulateReserve(1, 104, type => costs[type], ref invalidReserve) &&
            !AiStoneReservePolicy.TryAccumulateReserve(1, 100, null, ref invalidReserve),
            "AI stone-reserve policy accepted an unknown state, negative cost, or missing resolver");

        Check(
            AiStoneReservePolicy.TryValidateThreshold(200, 10, 40) &&
            !AiStoneReservePolicy.TryValidateThreshold(int.MaxValue, 0, 1) &&
            !AiStoneReservePolicy.TryValidateThreshold(200, 10, -1),
            "AI stone-reserve threshold overflow validation is incorrect");
    }

    private static byte[] CreateExecutableTestImage(int length)
    {
        byte[] image = new byte[length];
        image[0] = 0x4D;
        image[1] = 0x5A;
        WriteInt32(image, 0x3C, 0x80);
        image[0x80] = 0x50;
        image[0x81] = 0x45;
        image[0x86] = 1;
        image[0x94] = 0xF0;
        int section = 0x80 + 24 + 0xF0;
        WriteInt32(image, section + 8, length - 0x1000);
        WriteInt32(image, section + 12, 0x1000);
        WriteInt32(image, section + 16, length - 0x1000);
        WriteInt32(image, section + 36, unchecked((int)0x20000000));
        return image;
    }

    private static byte[] LoadPeImage(byte[] file)
    {
        int peOffset = BitConverter.ToInt32(file, 0x3C);
        int sectionCount = BitConverter.ToUInt16(file, peOffset + 6);
        int optionalHeaderSize = BitConverter.ToUInt16(file, peOffset + 20);
        int sizeOfImage = BitConverter.ToInt32(file, peOffset + 24 + 56);
        int sizeOfHeaders = BitConverter.ToInt32(file, peOffset + 24 + 60);
        byte[] image = new byte[sizeOfImage];
        Buffer.BlockCopy(file, 0, image, 0, Math.Min(sizeOfHeaders, file.Length));
        int sectionTable = peOffset + 24 + optionalHeaderSize;
        for (int index = 0; index < sectionCount; index++)
        {
            int header = sectionTable + index * 40;
            int virtualAddress = BitConverter.ToInt32(file, header + 12);
            int rawSize = BitConverter.ToInt32(file, header + 16);
            int rawOffset = BitConverter.ToInt32(file, header + 20);
            if (rawSize <= 0)
                continue;
            Buffer.BlockCopy(file, rawOffset, image, virtualAddress, rawSize);
        }
        return image;
    }

    private static byte[] ParseHex(string pattern) =>
        pattern.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(value => Convert.ToByte(value, 16))
            .ToArray();

    private static byte[] MaterializePattern(string pattern, byte wildcardValue) =>
        pattern.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(value => value == "?" || value == "??" ? wildcardValue : Convert.ToByte(value, 16))
            .ToArray();

    private static void CopyAt(byte[] destination, int offset, byte[] source) =>
        Array.Copy(source, 0, destination, offset, source.Length);

    private static void WriteInt32(byte[] destination, int offset, int value)
    {
        byte[] bytes = BitConverter.GetBytes(value);
        Array.Copy(bytes, 0, destination, offset, bytes.Length);
    }

    private static void ExpectInvalidOperation(Action action, string failureMessage)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return;
        }

        throw new InvalidOperationException(failureMessage);
    }

    private static void TestMarketOrderPresetRoundTrip()
    {
        string pluginPath = Path.Combine(PresetFixtureInstallRoot, "MarketOrderPresetTest.dll");
        string settingsPath = new PersonalSettingsPaths(Path.Combine(PresetFixtureInstallRoot, "TestPlugin.dll"), "Tests.MarketOrderPresetTest").SettingsFile;
        if (File.Exists(settingsPath))
            File.Delete(settingsPath);

        int[] hd = MarketGoodsOrderDefinition.CreateHdOrder();
        int[] preset1 = MarketGoodsOrderDefinition.SwapGoodWithNeighbor(hd, hd[2], 1);

        var first = new MarketOrderPresetViewModel();
        first.PreparePresets(null, pluginPath, "MarketOrderPresetTest");
        first.ActivatePresets();
        first.Order = preset1;
        Check(MarketGoodsOrderDefinition.AreEqual(first.Order, preset1),
            "editable working state did not retain its market order");

        var restored = new MarketOrderPresetViewModel();
        restored.PreparePresets(null, pluginPath, "MarketOrderPresetTest");
        restored.ActivatePresets();
        Check(MarketGoodsOrderDefinition.AreEqual(restored.Order, preset1),
            "persisted working-state market order did not survive restart");

        int[] getterCopy = restored.Order;
        getterCopy[0] = 123456;
        Check(restored.Order[0] != 123456,
            "market-order getter exposed mutable persisted state");
    }

    private static void TestBuildPreviewLocalIntegration()
    {
        // Production metadata/default/reset checks live in BFQoL's Modsettings.Tests.
        // This probe exercises the shared local-preset and client authority contract for both controls.
        foreach (string option in new[] { nameof(BuildPreviewPresetProbe.EnableImprovedBuildPreview), nameof(BuildPreviewPresetProbe.EnablePitchMoatLines) })
            TestLocalBuildingControlPreset(option);
    }

    private static void TestLocalBuildingControlPreset(string option)
    {
        string pluginPath=Path.Combine(PresetFixtureInstallRoot,"BuildPreviewPresetProbe.dll");
        string settingsPath=new PersonalSettingsPaths(Path.Combine(PresetFixtureInstallRoot, "TestPlugin.dll"), "Tests.BuildPreviewPresetProbe").SettingsFile;
        if(File.Exists(settingsPath)) File.Delete(settingsPath);
        GameNetworkAPI.LocalHost=true;GameNetworkAPI.Networked=true;GameNetworkAPI.MultiplayerGame=true;
        var vm=new BuildPreviewPresetProbe();
        vm.PreparePresets(null,pluginPath,"BuildPreviewPresetProbe");vm.ActivatePresets();
        var property = typeof(BuildPreviewPresetProbe).GetProperty(option);
        Check((bool)property.GetValue(vm),"Local building control defaults to enabled: " + option);
        var manager=GameXAMLManagerAPI.Instance;manager.ResetRoutingProbe();
        manager.RegisterLobbyModSettings(new BepInEx.BaseUnityPlugin(),"BuildPreviewPresetProbe",vm,"unused.xaml");
        property.SetValue(vm, false);
        Check(manager.BroadcastCount==0 && manager.SaveCount==0,"Local building control bypasses Extender network/host protocol: " + option);
        Check(!vm.System_CreateDisabledMissionPresetSnapshot().ContainsKey(option),"Local building control is excluded from host mission snapshot: " + option);
        string path=vm.System_SavePersonalPreset("preview-off","Preview off","local probe",new[] { new PresetSaveSelection { PropertyName=option, Mode=PublishedPresetValueMode.Fixed } },overwrite:true);
        property.SetValue(vm, true);
        var saved=vm.System_TestPublishedPresets.Single(item=>item.Id=="preview-off");
        vm.System_TestLoadPreset(saved.StableId);
        Check(!(bool)property.GetValue(vm),"Local building control follows preset selection: " + option);
        GameNetworkAPI.LocalHost=false;vm.System_RefreshSettingsAccess();
        property.SetValue(vm, true);
        Check((bool)property.GetValue(vm),"Client can independently enable local building control: " + option);
        property.SetValue(vm, false);
        var restored=new BuildPreviewPresetProbe();restored.PreparePresets(null,pluginPath,"BuildPreviewPresetProbe");restored.ActivatePresets();
        Check(!(bool)property.GetValue(restored),"Local building control persists across restart: " + option);
        GameNetworkAPI.LocalHost=true;
    }

    private static void TestPresetLocalRoundTrip()
    {
        string pluginPath = Path.Combine(PresetFixtureInstallRoot, "PresetLocalRoundTrip.dll");
        string settingsPath = new PersonalSettingsPaths(Path.Combine(PresetFixtureInstallRoot, "TestPlugin.dll"), "Tests.PresetLocalRoundTrip").SettingsFile;
        if (File.Exists(settingsPath))
            File.Delete(settingsPath);

        GameNetworkAPI.LocalHost = true;
        var first = new MixedViewModel();
        first.PreparePresets(null, pluginPath, "PresetLocalRoundTrip");
        first.ActivatePresets();
        first.LocalValue = 411;
        first.LocalValue = 422;

        var restored = new MixedViewModel();
        restored.PreparePresets(null, pluginPath, "PresetLocalRoundTrip");
        restored.ActivatePresets();
        Check(restored.LocalValue == 422,
            "PresetLocal working value did not survive restart");

        string castlePlannerPluginPath = Path.Combine(
            PresetFixtureInstallRoot,
            "CastlePlannerPresetProbe.dll");
        string castlePlannerSettingsPath = new PersonalSettingsPaths(Path.Combine(PresetFixtureInstallRoot, "TestPlugin.dll"), "Tests.CastlePlannerPresetProbe").SettingsFile;
        if (File.Exists(castlePlannerSettingsPath))
            File.Delete(castlePlannerSettingsPath);

        GameNetworkAPI.LocalHost = true;
        GameNetworkAPI.Networked = true;
        GameNetworkAPI.MultiplayerGame = true;
        var castlePlanner = new CastlePlannerPresetProbeViewModel();
        castlePlanner.PreparePresets(
            null,
            castlePlannerPluginPath,
            "CastlePlannerPresetProbe");
        castlePlanner.ActivatePresets();
        Check(castlePlanner.Blueprints,
            "CastlePlanner Blueprint code default was not enabled");
        Check(castlePlanner.AllBlueprintCategoriesEnabled,
            "CastlePlanner Blueprint category defaults were not enabled");
        Check(castlePlanner.SpawnFortifications,
            "CastlePlanner SpawnFortifications default was not enabled");
        castlePlanner.SpawnFortifications = false;
        castlePlanner.BlueprintShowFortifications = false;
        castlePlanner.BlueprintShowDefensiveGroundFeatures = false;
        castlePlanner.BlueprintShowBuildings = false;
        castlePlanner.BlueprintShowFearFactorBuildings = false;

        GameNetworkAPI.LocalHost = false;
        castlePlanner.System_RefreshSettingsAccess();
        GameNetworkAPI.LocalHost = true;
        castlePlanner.System_RefreshSettingsAccess();
        Check(castlePlanner.Blueprints &&
              !castlePlanner.SpawnFortifications &&
              !castlePlanner.BlueprintShowFortifications &&
              !castlePlanner.BlueprintShowBuildings &&
              !castlePlanner.BlueprintShowDefensiveGroundFeatures &&
              !castlePlanner.BlueprintShowFearFactorBuildings,
            "CastlePlanner local Blueprint filters changed during multiplayer role refresh");

        var restoredCastlePlanner = new CastlePlannerPresetProbeViewModel();
        restoredCastlePlanner.PreparePresets(
            null,
            castlePlannerPluginPath,
            "CastlePlannerPresetProbe");
        restoredCastlePlanner.ActivatePresets();
        Check(restoredCastlePlanner.Blueprints &&
              !restoredCastlePlanner.SpawnFortifications &&
              !restoredCastlePlanner.BlueprintShowFortifications &&
              !restoredCastlePlanner.BlueprintShowBuildings &&
              !restoredCastlePlanner.BlueprintShowDefensiveGroundFeatures &&
              !restoredCastlePlanner.BlueprintShowFearFactorBuildings,
            "CastlePlanner Blueprint working values did not survive restart");
    }

    private static void TestDoNotPersistPresetExclusion()
    {
        string pluginPath = Path.Combine(PresetFixtureInstallRoot, "DoNotPersistPreset.dll");
        string settingsPath = new PersonalSettingsPaths(Path.Combine(PresetFixtureInstallRoot, "TestPlugin.dll"), "Tests.DoNotPersistPreset").SettingsFile;
        if (File.Exists(settingsPath))
            File.Delete(settingsPath);

        GameNetworkAPI.LocalHost = true;
        var viewModel = new MixedViewModel();
        viewModel.PreparePresets(null, pluginPath, "DoNotPersistPreset");
        viewModel.ActivatePresets();
        viewModel.LocalValue = 734;
        viewModel.TransientHostValue = 733;

        Dictionary<string, byte[]> disabledSnapshot = viewModel.System_CreateDisabledMissionPresetSnapshot();
        Check(!disabledSnapshot.ContainsKey(nameof(viewModel.TransientHostValue)),
            "DoNotPersist host value entered the mission snapshot");

        Dictionary<string, byte[]> payload = MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(
            File.ReadAllBytes(settingsPath));
        Check(!payload.ContainsKey(nameof(viewModel.TransientHostValue)),
            "DoNotPersist host value entered the top-level preset payload");
        foreach (string key in new[] { "__SerpCurrentSettings" })
        {
            if (!payload.TryGetValue(key, out byte[] bytes))
                continue;
            Dictionary<string, byte[]> preset = MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(bytes);
            Check(!preset.ContainsKey(nameof(viewModel.TransientHostValue)),
                "DoNotPersist host value entered " + key);
        }
    }

    private static void TestPersonalBundledExternalPresetSaveLoad()
    {
        const string modName = "PresetCatalogProbe";
        const string targetGuid = "Tests.PresetCatalogProbe";
        string root = Path.Combine(Path.GetTempPath(), "PresetCatalogProbe-" + Guid.NewGuid().ToString("N"));
        string pluginPath = Path.Combine(root, "Probe.dll");
        string personalDirectory = new PersonalSettingsPaths(pluginPath, targetGuid).Presets;
        string bundledDirectory = Path.Combine(root, "Override", targetGuid);
        string externalRoot = Path.Combine(root, "ExternalProvider");
        string externalDirectory = Path.Combine(externalRoot, "Override", targetGuid);
        Directory.CreateDirectory(personalDirectory);
        Directory.CreateDirectory(bundledDirectory);
        Directory.CreateDirectory(externalDirectory);
        GameAssetModManager.RegisteredAssetDirectories.Clear();
        GameAssetModManager.RegisteredAssetDirectories.Add(new KeyValuePair<ModInfo, string>(
            new ModInfo { GUID = "Tests.ExternalProvider", Name = "External Provider" },
            externalRoot));
        try
        {
            bool rejectedUnsafeTarget = false;
            try
            {
                var unsafeTarget = new MixedViewModel();
                unsafeTarget.PreparePresets(
                    null,
                    pluginPath,
                    modName,
                    "..",
                    new Version(1, 0, 0));
            }
            catch (InvalidDataException)
            {
                rejectedUnsafeTarget = true;
            }
            Check(rejectedUnsafeTarget,
                "preset preparation accepted an unsafe target GUID before building personal paths");

            WritePreset(Path.Combine(personalDirectory, "preset_personal.json"), targetGuid, "personal", "Same name", 501);
            WritePreset(Path.Combine(bundledDirectory, "preset_bundled.json"), targetGuid, "bundled", "Same name", 502);
            var externalSettings = new Dictionary<string, PublishedPresetSetting>(StringComparer.Ordinal)
            {
                [nameof(MixedViewModel.HostValue)] = new PublishedPresetSetting { Mode = PublishedPresetValueMode.Fixed, Value = 503L },
                [nameof(MixedViewModel.ClientValue)] = new PublishedPresetSetting { Mode = PublishedPresetValueMode.Player },
                [nameof(MixedViewModel.LocalValue)] = new PublishedPresetSetting { Mode = PublishedPresetValueMode.ModDefault },
            };
            string externalPath = Path.Combine(externalDirectory, "preset_external.json");
            File.WriteAllText(externalPath,
                ModSettingsPresetJson.Serialize(targetGuid, "external", "Same name", "", "", "", externalSettings));

            GameNetworkAPI.LocalHost = true;
            var vm = new MixedViewModel();
            vm.PreparePresets(null, pluginPath, modName);
            vm.ActivatePresets();
            PublishedModSettingsPreset[] catalog = vm.System_TestPublishedPresets.ToArray();
            Check(catalog.Length == 3 && catalog.Select(item => item.SourceKind).Distinct().Count() == 3,
                "personal, bundled and external presets were not discovered as separate sources");
            Check(catalog.Select(item => item.StableId).Distinct(StringComparer.Ordinal).Count() == 3,
                "same-name presets did not receive distinct stable identities");
            Check(catalog.Single(item => item.SourceKind == ModSettingsPresetSourceKind.Personal).CanOverwrite &&
                  catalog.Where(item => item.SourceKind != ModSettingsPresetSourceKind.Personal).All(item => !item.CanOverwrite),
                "non-personal preset source was exposed as overwriteable");

            vm.ClientValue = 611;
            vm.LocalValue = 612;
            PublishedModSettingsPreset external = catalog.Single(item => item.SourceKind == ModSettingsPresetSourceKind.External);
            vm.System_TestLoadPreset(external.StableId);
            Check(vm.HostValue == 503 && vm.ClientValue == 611 && vm.LocalValue == 301,
                "fixed/player/default load modes did not materialize the editable working state");
            vm.HostValue = 504;
            Dictionary<string, byte[]> payload = MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(
                File.ReadAllBytes(new PersonalSettingsPaths(pluginPath, targetGuid).SettingsFile));
            Check(MessagePackSerializer.Deserialize<bool>(payload["__SerpPresetDirty"]),
                "editing loaded values did not persist the modified state");

            string personalCopy = vm.System_SavePersonalPreset(
                "external-copy",
                "Same name",
                "personal copy",
                new[] { new PresetSaveSelection { PropertyName = nameof(MixedViewModel.HostValue), Mode = PublishedPresetValueMode.Fixed } },
                overwrite: false);
            PublishedModSettingsPreset unchangedExternal = ModSettingsPresetJson.Parse(
                File.ReadAllText(externalPath), "Tests.ExternalProvider", "External Provider", targetGuid, externalPath);
            Check(File.Exists(personalCopy) && unchangedExternal.Id == "external" && unchangedExternal.Settings.Count == 3,
                "saving an external preset did not create an independent personal file");
            Check(vm.System_TestPublishedPresets.Count == 4 &&
                  vm.System_TestPublishedPresets.Count(item => item.Name == "Same name") == 4,
                "catalog did not refresh immediately or rejected duplicate display names");

            bool refusedUnconfirmedOverwrite = false;
            try
            {
                vm.System_SavePersonalPreset(
                    "external-copy",
                    "Same name",
                    "unconfirmed replacement",
                    new[] { new PresetSaveSelection { PropertyName = nameof(MixedViewModel.HostValue), Mode = PublishedPresetValueMode.Fixed } },
                    overwrite: false);
            }
            catch (PresetSaveFileExistsException)
            {
                refusedUnconfirmedOverwrite = true;
            }
            Check(refusedUnconfirmedOverwrite,
                "an existing personal preset was overwritten without explicit confirmation");
            vm.HostValue = 505;
            vm.System_SavePersonalPreset(
                "external-copy",
                "Same name",
                "confirmed replacement",
                new[] { new PresetSaveSelection { PropertyName = nameof(MixedViewModel.HostValue), Mode = PublishedPresetValueMode.Fixed } },
                overwrite: true);
            PublishedModSettingsPreset overwrittenPersonal = ModSettingsPresetJson.Parse(
                File.ReadAllText(personalCopy), "personal:" + targetGuid, "Personal", targetGuid, personalCopy);
            PublishedModSettingsPreset stillUnchangedExternal = ModSettingsPresetJson.Parse(
                File.ReadAllText(externalPath), "Tests.ExternalProvider", "External Provider", targetGuid, externalPath);
            Check(overwrittenPersonal.Description == "confirmed replacement" &&
                  Convert.ToInt64(overwrittenPersonal.Settings[nameof(MixedViewModel.HostValue)].Value) == 505L &&
                  stillUnchangedExternal.Settings.Count == 3,
                "confirmed personal overwrite changed the wrong source or did not replace the personal file");

            string normalStatus = vm.System_TestPresetStatusText;
            Check(normalStatus.Contains("Based on: Same name"),
                "normal lobby preset status lost its published source");
            byte[] normalWorkingFile = File.ReadAllBytes(new PersonalSettingsPaths(pluginPath, targetGuid).SettingsFile);
            vm.System_EnterMissionPreset(
                new Dictionary<string, byte[]> { [nameof(MixedViewModel.HostValue)] = MessagePackSerializer.Serialize(900) },
                "Trail",
                editable: true);
            Check(vm.System_TestPresetStatusText == "Trail",
                "editable Trail did not initially show its mission source");
            vm.System_TestLoadPreset(external.StableId);
            Check(vm.HostValue == 503 && vm.ClientValue == 611 && vm.LocalValue == 301,
                "Customize load did not resolve player values from the suspended normal working state");
            Check(vm.System_TestPresetStatusText == "Trail · Based on: Same name · External presets: External Provider",
                "loading a preset into editable Trail lost its mission context or actual preset source");
            Check(normalWorkingFile.SequenceEqual(File.ReadAllBytes(new PersonalSettingsPaths(pluginPath, targetGuid).SettingsFile)),
                "loading a preset into editable Trail changed the normal working-state file");
            vm.HostValue = 777;
            Check(vm.System_TestPresetStatusText == "Trail · Based on: Same name · External presets: External Provider (modified)",
                "editing the loaded Trail working copy did not mark its preset source modified");
            vm.System_ApplyMissionPresetSnapshot(vm.System_CreatePlayerMissionPresetSnapshot(), "Personal Settings");
            Check(vm.HostValue == 505 && vm.ClientValue == 611 && vm.LocalValue == 301 && vm.IsMissionPresetActive,
                "personal reset used the published/mission values or left the mission context");
            Check(vm.System_TestPresetStatusText == "Trail · Based on: Personal Settings" &&
                  normalWorkingFile.SequenceEqual(File.ReadAllBytes(new PersonalSettingsPaths(pluginPath, targetGuid).SettingsFile)),
                "personal reset changed personal storage or lost source attribution");
            vm.System_ApplyMissionPresetSnapshot(
                new Dictionary<string, byte[]> { [nameof(MixedViewModel.HostValue)] = MessagePackSerializer.Serialize(900) },
                "Trail");
            Check(vm.HostValue == 900 && vm.ClientValue == 611 && vm.LocalValue == 301,
                "loading the Trail source did not recover its Customize working snapshot");
            Check(vm.System_TestPresetStatusText == "Trail",
                "resetting to Trail did not restore the Trail source label");
            vm.System_ApplyMissionPresetSnapshot(new Dictionary<string, byte[]>(), "Map");
            Check(vm.System_TestPresetStatusText == "Trail · Based on: Map",
                "resetting to Map retained the previous published preset source");
            vm.System_ApplyMissionPresetSnapshot(new Dictionary<string, byte[]>(), "Mod defaults");
            Check(vm.System_TestPresetStatusText == "Trail · Based on: Mod defaults",
                "resetting to Mod defaults retained the previous published preset source");
            Check(normalWorkingFile.SequenceEqual(File.ReadAllBytes(new PersonalSettingsPaths(pluginPath, targetGuid).SettingsFile)),
                "editing or resetting the Trail working copy changed the normal working-state file");
            vm.System_ExitMissionPreset();
            Check(vm.HostValue == 505 && vm.ClientValue == 611 && vm.LocalValue == 301,
                "leaving Customize did not restore the normal working values and edits");
            Check(vm.System_TestPresetStatusText == normalStatus,
                "leaving Customize did not restore the previous normal source status");
            vm.System_EnterMissionPreset(
                new Dictionary<string, byte[]> { [nameof(MixedViewModel.HostValue)] = MessagePackSerializer.Serialize(900) },
                "Trail", editable: false);
            bool readOnlyLoadRejected = false;
            try { vm.System_TestLoadPreset(external.StableId); }
            catch (InvalidOperationException) { readOnlyLoadRejected = true; }
            Check(readOnlyLoadRejected && vm.System_TestPresetStatusText == "Trail",
                "read-only Trail accepted a preset load or changed its source label");
            vm.System_ExitMissionPreset();
        }
        finally
        {
            GameAssetModManager.RegisteredAssetDirectories.Clear();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void WritePreset(string path, string targetGuid, string id, string name, int hostValue)
    {
        var settings = new Dictionary<string, PublishedPresetSetting>(StringComparer.Ordinal)
        {
            [nameof(MixedViewModel.HostValue)] = new PublishedPresetSetting
            {
                Mode = PublishedPresetValueMode.Fixed,
                Value = (long)hostValue,
            },
        };
        File.WriteAllText(path, ModSettingsPresetJson.Serialize(targetGuid, id, name, "", "", "", settings));
    }

    private static void TestCastlePlannerBlueprintHudPolicies()
    {
        Check(
            CastlePlanner.BlueprintHudStatePolicy.Resolve(false, false, 0, 0) ==
                CastlePlanner.BlueprintHudDisplayState.Unavailable,
            "Blueprint HUD did not reserve unavailable for a missing Keep");
        Check(
            CastlePlanner.BlueprintHudStatePolicy.Resolve(true, false, 0, 0) ==
                CastlePlanner.BlueprintHudDisplayState.Off,
            "Blueprint HUD treated a hidden or suppressed layout as unavailable");
        Check(
            CastlePlanner.BlueprintHudStatePolicy.Resolve(true, true, 1, 2) ==
                CastlePlanner.BlueprintHudDisplayState.Loading,
            "Blueprint HUD omitted the loading state");
        Check(
            CastlePlanner.BlueprintHudStatePolicy.Resolve(true, true, 2, 2) ==
                CastlePlanner.BlueprintHudDisplayState.On,
            "Blueprint HUD omitted the on state");

    }

    private static void TestCastleSpawnContentPolicy()
    {
        Check(
            CastlePlanner.CastleSpawnContentPolicy.DefaultFortifications &&
            CastlePlanner.CastleSpawnContentPolicy.DefaultBuildings &&
            CastlePlanner.CastleSpawnContentPolicy.DefaultDefensiveGroundFeatures &&
            !CastlePlanner.CastleSpawnContentPolicy.DefaultFearFactorBuildings &&
            !CastlePlanner.CastleSpawnContentPolicy.DefaultSiegeEngines,
            "CastlePlanner castle-content defaults changed unexpectedly");
        Check(
            CastlePlanner.CastleSpawnContentPolicy.ShouldResetBeforeEnabling(
                false,
                true,
                true),
            "CastlePlanner did not reset content before an authoritative spawn enable");
        Check(
            !CastlePlanner.CastleSpawnContentPolicy.ShouldResetBeforeEnabling(
                false,
                true,
                false),
            "CastlePlanner allowed a client to reset host content");
        Check(
            CastlePlanner.CastleSpawnContentPolicy.ShouldDisableBeforeContentChange(
                true,
                true,
                false,
                false,
                false,
                false,
                false,
                false),
            "CastlePlanner retained an enabled spawn without host content");
        Check(
            !CastlePlanner.CastleSpawnContentPolicy.ShouldDisableBeforeContentChange(
                true,
                false,
                false,
                false,
                false,
                false,
                false,
                false),
            "CastlePlanner allowed a client to derive a host spawn change");
        Check(
            !CastlePlanner.CastleSpawnContentPolicy.ShouldDisableBeforeContentChange(
                true,
                true,
                false,
                true,
                false,
                false,
                false,
                false),
            "CastlePlanner disabled spawning while a host content category remained enabled");
        Check(
            !CastlePlanner.CastleSpawnContentPolicy.ShouldDisableBeforeContentChange(
                true,
                true,
                false,
                false,
                false,
                false,
                false,
                true),
            "CastlePlanner disabled spawning while host-controlled braziers and flags remained enabled");
    }

    private static void TestCastleRotationPresets()
    {
        // Probe the shared preset engine using the production default. Production
        // runtime settings are separately checked by the scoped manifest/XAML audit.
        GameNetworkAPI.LocalHost = true;
        GameNetworkAPI.Networked = true;
        GameNetworkAPI.MultiplayerGame = true;
        string pluginPath = Path.Combine(PresetFixtureInstallRoot, "CastleRotationProbe.dll");
        var vm = new CastlePlannerPresetProbeViewModel();
        vm.PreparePresets(null, pluginPath, "CastleRotationProbe");
        vm.ActivatePresets();
        Check(vm.AllowRotation, "Allow Rotation is not default-enabled");
        var legacySnapshot = vm.System_CreateCurrentWorkingSnapshot();
        legacySnapshot.Remove(nameof(vm.AllowRotation));
        vm.System_ApplyWorkingSnapshot(legacySnapshot);
        Check(vm.AllowRotation, "legacy settings disabled the new rotation option");
        vm.AllowRotation = false;
        var snapshot = vm.System_CreateCurrentWorkingSnapshot();
        var restored = new CastlePlannerPresetProbeViewModel();
        restored.PreparePresets(null, pluginPath, "CastleRotationProbe");
        restored.ActivatePresets();
        Check(!restored.AllowRotation, "Allow Rotation was not persisted");
        restored.AllowRotation = true;
        restored.System_ApplyWorkingSnapshot(snapshot);
        Check(!restored.AllowRotation, "snapshot lost the host rotation option");
        GameNetworkAPI.LocalHost = false;
        restored.System_RefreshSettingsAccess();
        restored.AllowRotation = true;
        Check(!restored.AllowRotation, "a client could enable host rotation");
        GameXAMLManagerAPI.Instance.ApplyNetworkSync(restored, () => restored.AllowRotation = true);
        Check(restored.AllowRotation, "a client did not apply synchronized rotation permission");
        GameNetworkAPI.LocalHost = true;
        restored.System_RefreshSettingsAccess();
        restored.System_LoadModDefaults();
        Check(restored.AllowRotation, "reset did not restore the rotation default");
        Check(!CastlePlanner.CastleSpawnContentPolicy.ShouldDisableBeforeContentChange(
            true, true, false, false, false, false, false, false, true),
            "rotation-only spawn was automatically disabled");
        Check(CastlePlanner.CastleSpawnContentPolicy.ShouldDisableBeforeContentChange(
            true, true, false, false, false, false, false, false, false),
            "spawn remained enabled with every function disabled");
    }

    private static void TestSnapshotCompletionHook()
    {
        GameNetworkAPI.LocalHost = true;
        var viewModel = new SnapshotCompletionProbeViewModel();
        viewModel.PreparePresets(
            null,
            Path.Combine(
                PresetFixtureInstallRoot,
                "SnapshotCompletionProbe.dll"),
            "SnapshotCompletionProbe");
        viewModel.ActivatePresets();
        Check(viewModel.CompletionCount == 1,
            "Shared snapshot completion hook did not run exactly once during activation");
        Check(!viewModel.ObservedApplyingState,
            "Shared snapshot completion hook ran before snapshot application ended");
    }

    private static void AssertState(MixedViewModel vm, bool host, bool mission, bool editable, bool canEditHost, bool canReset, bool canChangePreset, string context)
    {
        Check(vm.IsLocalSettingsHost == host, context + ": host role");
        Check(vm.IsMissionPresetActive == mission, context + ": mission state");
        Check(vm.MissionPresetEditable == editable, context + ": editable state");
        Check(vm.CanEditHostSettings == canEditHost, context + ": host editability");
        Check(vm.CanEditClientSettings, context + ": client editability");
        Check(vm.CanResetSettings == canReset, context + ": reset availability");
        Check(vm.CanChangePreset == canChangePreset, context + ": preset availability");
    }

    private static void AssertNoSentinel(string path, int sentinel)
    {
        Dictionary<string, byte[]> payload = MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(File.ReadAllBytes(path));
        Check(!ContainsInt(payload, sentinel), "sentinel appeared in top-level msgpack");
        foreach (string key in new[] { "__SerpCurrentSettings" })
        {
            if (payload.TryGetValue(key, out byte[] bytes))
                Check(!ContainsInt(MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(bytes), sentinel), "sentinel appeared in " + key);
        }
    }

    private static void AssertStoredHostValue(string path, int expected)
    {
        Dictionary<string, byte[]> payload = MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(File.ReadAllBytes(path));
        Check(ReadInt(payload, nameof(MixedViewModel.HostValue)) == expected,
            "top-level local host working value was not preserved");
        Check(ReadInt(
                MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(payload["__SerpCurrentSettings"]),
                nameof(MixedViewModel.HostValue)) == expected,
            "nested local host working value changed");
    }

    private static bool ContainsInt(Dictionary<string, byte[]> values, int sentinel) =>
        values.Values.Any(bytes => bytes != null && TryReadInt(bytes, out int value) && value == sentinel);

    private static int ReadInt(Dictionary<string, byte[]> values, string key) => MessagePackSerializer.Deserialize<int>(values[key]);

    private static bool TryReadInt(byte[] bytes, out int value)
    {
        try { value = MessagePackSerializer.Deserialize<int>(bytes); return true; }
        catch { value = 0; return false; }
    }

    private static void TestPreviewIdentityFailureKinds()
    {
        foreach (bool multiplayer in new[] { false, true })
        {
            var missing = PlayerIdentityHelper.ResolveLocalPlayerId(multiplayer, false, 0, 0, 0);
            Check(!missing.IsResolved && !missing.IsConflict, "temporary missing identity must be retryable");
        }
        var mismatch = PlayerIdentityHelper.ResolveLocalPlayerId(true, true, 4, 3, 3);
        Check(!mismatch.IsResolved && mismatch.IsConflict, "native/roster mismatch must abort rather than wait");
        mismatch = PlayerIdentityHelper.ResolveLocalPlayerId(true, true, 3, 3, 2);
        Check(!mismatch.IsResolved && mismatch.IsConflict, "final lobby/roster mismatch must abort rather than wait");
        var ready = PlayerIdentityHelper.ResolveLocalPlayerId(true, true, 3, 3, 3);
        Check(ready.IsResolved && ready.PlayerId == 3 && !ready.IsConflict, "matching final MP identity must be accepted");
        var provisional = PlayerIdentityHelper.ResolveLocalPlayerId(true, false, 4, 0, 3);
        Check(provisional.IsResolved && provisional.PlayerId == 3, "lobby capture must retain final lobby precedence over stale native state");
    }

    private static void TestFreeCastleProtocol()
    {
        string workspaceRoot = Path.GetFullPath(
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
        string identityHelperSource = File.ReadAllText(
            Path.Combine(workspaceRoot, "Shared", "Adapters", "APIShared", "PlayerIdentityHelper.cs"));
        Check(!identityHelperSource.Contains("GameNetworkAPI.GetLocalPlayerId()"),
            "Shared identity capture must not call the warning-producing network fallback");

        PlayerIdentityResolution identity = PlayerIdentityHelper.ResolveLocalPlayerId(
                realMultiplayer: true,
                hasInGameHumanRoster: true,
                nativePlayerId: 3,
                gameMemberPlayerId: 3,
                lobbyPlayerId: 3);
        Check(identity.IsResolved && identity.PlayerId == 3 && string.IsNullOrEmpty(identity.Diagnostic),
            "Shared identity must accept matching native, game-roster, and lobby sources");
        identity = PlayerIdentityHelper.ResolveLocalPlayerId(
                realMultiplayer: true,
                hasInGameHumanRoster: true,
                nativePlayerId: 4,
                gameMemberPlayerId: 3,
                lobbyPlayerId: 3);
        Check(!identity.IsResolved && identity.Error.Contains("Authoritative"),
            "Shared identity must reject conflicting native and Steam-roster sources");
        identity = PlayerIdentityHelper.ResolveLocalPlayerId(
                realMultiplayer: true,
                hasInGameHumanRoster: false,
                nativePlayerId: 4,
                gameMemberPlayerId: 0,
                lobbyPlayerId: 3);
        Check(identity.IsResolved && identity.PlayerId == 3,
            "Shared identity must ignore stale native state and use Vanilla's final mapping in the lobby phase");
        identity = PlayerIdentityHelper.ResolveLocalPlayerId(
                realMultiplayer: true,
                hasInGameHumanRoster: true,
                nativePlayerId: 3,
                gameMemberPlayerId: 3,
                lobbyPlayerId: 2);
        Check(!identity.IsResolved && identity.Error.Contains("Final lobby mapping"),
            "Shared identity must reject a final lobby mapping that conflicts with the in-game slot");
        identity = PlayerIdentityHelper.ResolveLocalPlayerId(
                realMultiplayer: true,
                hasInGameHumanRoster: false,
                nativePlayerId: 0,
                gameMemberPlayerId: 0,
                lobbyPlayerId: 0);
        Check(!identity.IsResolved && identity.Error.Contains("No local multiplayer player ID"),
            "Shared identity must fail closed when no authoritative multiplayer source is available");

        var finalPlayers = new Dictionary<int, ulong>
        {
            [1] = 1001UL,
            [3] = 1003UL
        };
        identity = PlayerIdentityHelper.ResolvePlayerIdForSteamId(1003UL, finalPlayers);
        Check(identity.IsResolved && identity.PlayerId == 3,
            "Shared Steam identity resolution did not return the final client slot after an interleaved AI");
        identity = PlayerIdentityHelper.ResolveAuthenticatedPerPlayerTarget(
            1003UL,
            payloadPlayerId: 2,
            finalPlayers);
        Check(identity.IsResolved && identity.PlayerId == 3 &&
              identity.Diagnostic.Contains("claimed slot 2"),
            "authenticated per-player resolution trusted the provisional payload slot instead of final slot 3");
        identity = PlayerIdentityHelper.ResolvePlayerIdForSteamId(1002UL, finalPlayers);
        Check(!identity.IsResolved && identity.Error.Contains("not part"),
            "Shared Steam identity resolution fell back to a plausible but foreign lobby slot");
        identity = PlayerIdentityHelper.ResolvePlayerIdForSteamId(
            1003UL,
            new Dictionary<int, ulong> { [2] = 1003UL, [3] = 1003UL });
        Check(!identity.IsResolved && identity.Error.Contains("multiple"),
            "Shared Steam identity resolution accepted a duplicated Steam identity");
        identity = PlayerIdentityHelper.ResolvePlayerIdForSteamId(
            1003UL,
            new Dictionary<int, ulong> { [9] = 1003UL });
        Check(!identity.IsResolved && identity.Error.Contains("invalid"),
            "Shared Steam identity resolution accepted an invalid player slot");
        Check(CastlePlanner.FreeCastlePacketRouting.IsOperationBootstrap(
                CastlePlanner.FreeCastlePacketKind.AbortRequest,
                receiverIsHost: true,
                senderIsHost: false),
            "Client abort requests must reach the host before operation IDs converge");
        Check(CastlePlanner.FreeCastlePacketRouting.IsOperationBootstrap(
                CastlePlanner.FreeCastlePacketKind.Reject,
                receiverIsHost: false,
                senderIsHost: true),
            "Host abort broadcasts must reach clients before operation IDs converge");
        Check(!CastlePlanner.FreeCastlePacketRouting.IsOperationBootstrap(
                CastlePlanner.FreeCastlePacketKind.Commit,
                receiverIsHost: false,
                senderIsHost: true),
            "Commit packets must remain bound to the converged operation ID");
        Check(CastlePlanner.FreeCastlePacketRouting.CanHostAcceptPreviewReady(
                awaitingGameplay: true,
                loading: false,
                selecting: false),
            "The host must retain authenticated readiness from a client that reaches gameplay first");
        Check(!CastlePlanner.FreeCastlePacketRouting.CanHostAcceptPreviewReady(
                awaitingGameplay: false,
                loading: false,
                selecting: false),
            "The host must reject PreviewReady outside the preview startup/selection phases");

        var selections = new[]
        {
            new CastlePlanner.FreeCastleSelection
            {
                Mode = CastlePlanner.FreeCastleSelectionMode.Castle,
                PlayerId = 2,
                Rotation = 6,
                SpawnBraziersAndFlags = true,
                FlagProjectileType = 22,
                DisplayName = "Second Castle",
                RawData = new short[] { 4, -2, 9 }
            },
            new CastlePlanner.FreeCastleSelection
            {
                Mode = CastlePlanner.FreeCastleSelectionMode.Castle,
                PlayerId = 1,
                Rotation = 0,
                SpawnBraziersAndFlags = false,
                FlagProjectileType = ushort.MaxValue,
                DisplayName = "First Castle",
                RawData = new short[] { 1, 2, 3 }
            }
        };
        byte[] encoded = CastlePlanner.FreeCastleProtocol.EncodeSelections(selections);
        byte[] compressed = CastlePlanner.FreeCastleProtocol.Compress(encoded);
        byte[] restored = CastlePlanner.FreeCastleProtocol.Decompress(compressed, encoded.Length);
        List<CastlePlanner.FreeCastleSelection> decoded =
            CastlePlanner.FreeCastleProtocol.DecodeSelections(restored);
        Check(decoded.Count == 2 && decoded[0].PlayerId == 1 && decoded[1].Rotation == 6 &&
              decoded[0].Mode == CastlePlanner.FreeCastleSelectionMode.Castle &&
              decoded[1].Mode == CastlePlanner.FreeCastleSelectionMode.Castle &&
              !decoded[0].SpawnBraziersAndFlags && decoded[1].SpawnBraziersAndFlags &&
              decoded[0].FlagProjectileType == ushort.MaxValue &&
              decoded[1].FlagProjectileType == 22,
            "free-castle canonical transfer did not preserve player order and fixed rotation");
        Check(!string.Equals(
                CastlePlanner.FreeCastleProtocol.HashSelectionContent(new short[] { 1, 2, 3 }, 9),
                CastlePlanner.FreeCastleProtocol.HashSelectionContent(new short[] { 1, 2, 3 }, 22),
                StringComparison.OrdinalIgnoreCase),
            "free-castle content hash does not distinguish Lord flag types");

        CastlePlanner.FreeCastleSelection tampered = decoded[1].Clone();
        tampered.FlagProjectileType = 9;
        bool rejectedFlagTampering = false;
        try
        {
            CastlePlanner.FreeCastleProtocol.ValidateSelection(tampered);
        }
        catch (InvalidDataException)
        {
            rejectedFlagTampering = true;
        }
        Check(rejectedFlagTampering,
            "free-castle protocol accepted a flag type changed after hashing");
        Check(CastlePlanner.FreeCastleSelectionLookup.TryGetRotation(decoded, 2, out int spawnedRotation) &&
              spawnedRotation == 6,
            "spawned-castle blueprint did not recover the controlled player's committed rotation");
        Check(!CastlePlanner.FreeCastleSelectionLookup.TryGetRotation(decoded, 8, out _),
            "spawned-castle blueprint recovered a rotation for an absent player");
        Check(CastlePlanner.FreeCastleProtocol.Split(new byte[
                CastlePlanner.FreeCastleProtocol.MaximumChunkBytes + 1]).Count == 2,
            "free-castle transfer did not fragment at the configured boundary");
        var packet = new CastlePlanner.FreeCastlePacket
        {
            ProtocolVersion = CastlePlanner.FreeCastleProtocol.ProtocolVersion,
            Kind = (int)CastlePlanner.FreeCastlePacketKind.SelectionChunk,
            OperationId = 42,
            PlayerId = 2,
            Rotation = 6,
            ContentHash = new string('A', 64),
            ChunkIndex = 3,
            ChunkCount = 7,
            DataBase64 = "AQID"
        };
        CastlePlanner.FreeCastlePacket packetRoundTrip =
            MessagePackSerializer.Deserialize<CastlePlanner.FreeCastlePacket>(
                MessagePackSerializer.Serialize(packet));
        Check(packetRoundTrip.OperationId == 42 && packetRoundTrip.PlayerId == 2 &&
              packetRoundTrip.Rotation == 6 && packetRoundTrip.ChunkIndex == 3,
            "free-castle explicit numeric-key packet formatter did not round-trip");
        bool rejected = false;
        try
        {
            CastlePlanner.FreeCastleProtocol.ValidateSelection(new CastlePlanner.FreeCastleSelection
            {
                Mode = CastlePlanner.FreeCastleSelectionMode.RotateKeepOnly,
                PlayerId = 1,
                Rotation = 1,
                DisplayName = string.Empty,
                RawData = Array.Empty<short>()
            });
        }
        catch (InvalidDataException)
        {
            rejected = true;
        }
        Check(rejected, "free-castle protocol accepted a non-native fixed rotation");

        const ulong host = 76561190000000001UL;
        const ulong client = 76561190000000002UL;
        var ready = new HashSet<ulong> { host };
        Check(CastlePlanner.FreeCastleParticipantReadiness.AreAllReady(
                new[] { host }, ready),
            "one-human multiplayer did not complete after host readiness");
        Check(!CastlePlanner.FreeCastleParticipantReadiness.AreAllReady(
                new[] { host, client }, ready),
            "multiplayer completed before a remote human was ready");
        ready.Add(client);
        Check(CastlePlanner.FreeCastleParticipantReadiness.AreAllReady(
                new[] { host, client }, ready),
            "multiplayer did not complete after every human was ready");
    }

    private static void TestCastleSpawnCompatibility()
    {
        const string sharedHash = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        const string otherHash = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";
        Check(CastlePlanner.CastleSpawnCompatibility.NormalizeSelection(
                "[Workshop] Later.aivjson",
                Array.Empty<string>(),
                catalogComplete: false) == "[Workshop] Later.aivjson",
            "CastlePlanner discarded a persisted Workshop selection before Steam was ready");
        Check(CastlePlanner.CastleSpawnCompatibility.NormalizeSelection(
                "[Workshop] Later.aivjson",
                new[] { "[Workshop] Later.aivjson" },
                catalogComplete: true) == "[Workshop] Later.aivjson",
            "CastlePlanner rejected a persisted Workshop selection after catalog discovery");
        Check(CastlePlanner.CastleSpawnCompatibility.NormalizeSelection(
                "[Workshop] Removed.aivjson",
                Array.Empty<string>(),
                catalogComplete: true) == string.Empty,
            "CastlePlanner retained a removed selection after the complete catalog refresh");
        var first = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["[Mod] Castle One.aivjson"] = sharedHash,
            ["[Mod] Local Only.aivjson"] = otherHash
        };
        var second = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["[Mod] Castle One.aivjson"] = sharedHash
        };
        string[] manifests = new string[9];
        manifests[1] = CastlePlanner.CastleSpawnCompatibility.EncodeManifest(first);
        manifests[2] = CastlePlanner.CastleSpawnCompatibility.EncodeManifest(second);
        string[] selections = new string[9];
        selections[1] = "[Mod] Castle One.aivjson";
        selections[2] = "[Mod] Castle One.aivjson";

        Check(CastlePlanner.CastleSpawnCompatibility.TryResolvePlayerReports(
                false,
                new[] { 2 },
                "[Mod] Local Only.aivjson",
                manifests[1],
                new string[9],
                new string[9],
                out Dictionary<int, CastlePlanner.CastleSpawnPlayerReport> localReports,
                out _) &&
              localReports.Count == 1 &&
              localReports[2].Selection == "[Mod] Local Only.aivjson" &&
              localReports[2].Manifest == manifests[1],
            "CastlePlanner singleplayer routing required empty synchronized companion slots");
        Check(!CastlePlanner.CastleSpawnCompatibility.TryResolvePlayerReports(
                false,
                Array.Empty<int>(),
                string.Empty,
                manifests[1],
                selections,
                manifests,
                out _,
                out _),
            "CastlePlanner accepted singleplayer spawning without an active human");
        Check(!CastlePlanner.CastleSpawnCompatibility.TryResolvePlayerReports(
                false,
                new[] { 1, 2 },
                string.Empty,
                manifests[1],
                selections,
                manifests,
                out _,
                out _),
            "CastlePlanner inferred singleplayer from local values with multiple humans");
        Check(CastlePlanner.CastleSpawnCompatibility.TryResolvePlayerReports(
                false,
                new[] { 1 },
                string.Empty,
                manifests[1],
                selections,
                manifests,
                out Dictionary<int, CastlePlanner.CastleSpawnPlayerReport> noCastleReports,
                out _) &&
              noCastleReports[1].Selection == string.Empty,
            "CastlePlanner rejected the local No castle selection in singleplayer");
        Check(CastlePlanner.CastleSpawnCompatibility.TryResolvePlayerReports(
                true,
                new[] { 1 },
                "[Mod] Local Only.aivjson",
                "v1",
                selections,
                manifests,
                out Dictionary<int, CastlePlanner.CastleSpawnPlayerReport> multiplayerReports,
                out _) &&
              multiplayerReports[1].Selection == selections[1] &&
              multiplayerReports[1].Manifest == manifests[1],
            "CastlePlanner used local values in a one-human multiplayer game");
        string[] missingMultiplayerManifests = (string[])manifests.Clone();
        missingMultiplayerManifests[1] = null;
        Check(!CastlePlanner.CastleSpawnCompatibility.TryResolvePlayerReports(
                true,
                new[] { 1 },
                "[Mod] Local Only.aivjson",
                manifests[1],
                selections,
                missingMultiplayerManifests,
                out _,
                out _),
            "CastlePlanner accepted a missing report in one-human multiplayer");

        Dictionary<string, string> decoded =
            CastlePlanner.CastleSpawnCompatibility.DecodeManifest(manifests[1]);
        Check(decoded.Count == 2 && decoded["[Mod] Castle One.aivjson"] == sharedHash,
            "CastlePlanner inventory manifest did not round-trip names and hashes");
        Check(CastlePlanner.CastleSpawnCompatibility.IsAvailableToAll(
                "[Mod] Castle One.aivjson", new[] { 1, 2 }, manifests, out string resolvedHash) &&
              resolvedHash == sharedHash,
            "CastlePlanner rejected an identical multiplayer AIVJSON");
        first["[Mod] Unselected Host Only.aivjson"] = otherHash;
        manifests[1] = CastlePlanner.CastleSpawnCompatibility.EncodeManifest(first);
        Check(CastlePlanner.CastleSpawnCompatibility.IsAvailableToAll(
                "[Mod] Castle One.aivjson", new[] { 1, 2 }, manifests, out resolvedHash) &&
              resolvedHash == sharedHash,
            "CastlePlanner rejected a selected AIVJSON because an unrelated inventory entry differed");
        Check(!CastlePlanner.CastleSpawnCompatibility.IsAvailableToAll(
                "[Mod] Local Only.aivjson", new[] { 1, 2 }, manifests, out _),
            "CastlePlanner accepted an AIVJSON missing on one peer");
        second["[Mod] Castle One.aivjson"] = otherHash;
        manifests[2] = CastlePlanner.CastleSpawnCompatibility.EncodeManifest(second);
        Check(!CastlePlanner.CastleSpawnCompatibility.IsAvailableToAll(
                "[Mod] Castle One.aivjson", new[] { 1, 2 }, manifests, out _),
            "CastlePlanner accepted equal names with different SHA-256 values");
        Check(CastlePlanner.CastleSpawnCompatibility.IsAvailableToAll(
                string.Empty, new[] { 1, 2 }, manifests, out _),
            "CastlePlanner rejected the explicit No castle selection");
        Check(CastlePlanner.CastleSpawnCompatibility.DecodeManifest(
                "v2\n" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Castle")) +
                "|" + sharedHash).Count == 0,
            "CastlePlanner accepted an unsupported inventory-manifest version");
        Check(CastlePlanner.CastleSpawnCompatibility.DecodeManifest(
                "v1\n" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Castle")) +
                "|" + new string('Z', 64)).Count == 0,
            "CastlePlanner accepted a non-hexadecimal SHA-256 value");
        Check(CastlePlanner.CastleSpawnCompatibility.TryDecodeManifest(
                "v1", out Dictionary<string, string> emptyInventory) &&
              emptyInventory.Count == 0,
            "CastlePlanner rejected a valid empty inventory manifest");
        Check(!CastlePlanner.CastleSpawnCompatibility.TryDecodeManifest(
                "v2\n" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Castle")) +
                "|" + sharedHash, out _),
            "CastlePlanner strictly decoded an unsupported inventory-manifest version");
        string encodedDuplicateName =
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Castle"));
        string encodedCaseDuplicateName =
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("CASTLE"));
        Check(!CastlePlanner.CastleSpawnCompatibility.TryDecodeManifest(
                "v1\n" + encodedDuplicateName + "|" + sharedHash + "\n" +
                encodedCaseDuplicateName + "|" + sharedHash, out _),
            "CastlePlanner accepted case-insensitively duplicate manifest names");
        Check(!CastlePlanner.CastleSpawnCompatibility.TryDecodeManifest(
                "v1\nmalformed-entry", out _),
            "CastlePlanner silently skipped a malformed manifest entry");
        Check(!CastlePlanner.CastleSpawnCompatibility.TryDecodeManifest(
                "v1\n" + encodedDuplicateName + "| " + sharedHash, out _),
            "CastlePlanner normalized whitespace around a malformed manifest hash");

        var largeInventory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < 2500; index++)
            largeInventory[$"[Workshop] Castle {index:0000}.aivjson"] = sharedHash;
        string largeManifest = CastlePlanner.CastleSpawnCompatibility.EncodeManifest(largeInventory);
        var decodedInventories = new Dictionary<int, IReadOnlyDictionary<string, string>>
        {
            [1] = CastlePlanner.CastleSpawnCompatibility.DecodeManifest(largeManifest),
            [2] = CastlePlanner.CastleSpawnCompatibility.DecodeManifest(largeManifest)
        };
        Check(CastlePlanner.CastleSpawnCompatibility.IsAvailableToAll(
                "[Workshop] Castle 2499.aivjson",
                new[] { 1, 2 },
                decodedInventories,
                out resolvedHash) && resolvedHash == sharedHash,
            "CastlePlanner rejected a matching entry in a large predecoded inventory");
    }

    private static void TestSteamLobbyInvitePolicy()
    {
        SteamInviteValidationInput input = ValidSteamInviteInput();
        Check(SteamLobbyInvitePolicy.Validate(input) == SteamInviteRejectionReason.None,
            "valid Steam-friend invite was rejected");
        Check(SteamLobbyInvitePolicy.IsLobbyMetadataUpdate(109775240900000001UL, 109775240900000001UL),
            "matching lobby metadata callback was ignored");
        Check(!SteamLobbyInvitePolicy.IsLobbyMetadataUpdate(109775240900000001UL, 76561198000000001UL),
            "member-data callback was incorrectly treated as a lobby validation result");
        Check(!SteamLobbyInvitePolicy.IsLobbyMetadataUpdate(0UL, 0UL),
            "invalid zero lobby callback was incorrectly treated as a lobby validation result");

        AssertSteamInviteReason(input, SteamInviteRejectionReason.ClientFeaturesDisabled,
            value => { value.ClientFeaturesEnabled = false; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.PromptDisabled,
            value => { value.PromptEnabled = false; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.InvalidInviterId,
            value => { value.InviterIdValid = false; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.InvalidLobbyId,
            value => { value.LobbyIdValid = false; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.InvalidGameId,
            value => { value.GameIdValid = false; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.WrongApp,
            value => { value.InviteAppId = value.CurrentAppId + 1; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.SelfInvite,
            value => { value.IsSelfInvite = true; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.SteamBlocked,
            value => { value.Relationship = SteamInviteRelationshipKind.BlockedOrIgnored; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.NotFriend,
            value => { value.Relationship = SteamInviteRelationshipKind.Other; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.BlacklistUnavailable,
            value => { value.BlacklistUsable = false; return value; });
        AssertSteamInviteReason(input, SteamInviteRejectionReason.LocallyBlacklisted,
            value => { value.LocallyBlacklisted = true; return value; });

        SteamInviteValidationInput missingGameId = input;
        missingGameId.GameIdPresent = false;
        missingGameId.GameIdValid = false;
        missingGameId.InviteAppId = 0;
        Check(SteamLobbyInvitePolicy.Validate(missingGameId) == SteamInviteRejectionReason.None,
            "missing Steam invite game ID was not deferred to lobby metadata validation");
        Check(SteamLobbyInvitePolicy.HasRequiredFallbackLobbyMarker(false, "true"),
            "zero game ID fallback rejected the SHCDE-SE lobby marker");
        Check(!SteamLobbyInvitePolicy.HasRequiredFallbackLobbyMarker(false, string.Empty),
            "zero game ID fallback accepted a lobby without the SHCDE-SE marker");
        Check(SteamLobbyInvitePolicy.HasRequiredFallbackLobbyMarker(true, string.Empty),
            "validated nonzero game ID incorrectly required the SHCDE-SE fallback marker");

        foreach (SteamInviteRejectionReason reason in Enum.GetValues(typeof(SteamInviteRejectionReason)))
        {
            if (reason != SteamInviteRejectionReason.None)
                Check(!string.IsNullOrWhiteSpace(SteamLobbyInvitePolicy.Describe(reason)),
                    "Steam invite rejection reason has no log description: " + reason);
        }

        string warning = SteamLobbyInvitePolicy.FormatWarning(
            SteamInviteRejectionReason.NotFriend,
            "InitialValidation",
            76561198000000001UL,
            109775240900000001UL,
            3024040UL,
            3024040U,
            3024040U,
            "relationship=None" + Environment.NewLine + "untrusted detail");
        Check(warning.Contains("reason=NotFriend") &&
              warning.Contains("phase=InitialValidation") &&
              warning.Contains("inviterId=76561198000000001") &&
              warning.Contains("lobbyId=109775240900000001") &&
              warning.Contains("gameId=3024040") &&
              warning.Contains("inviteAppId=3024040") &&
               warning.Contains("currentAppId=3024040") &&
               warning.StartsWith("Suppressed in-game Steam lobby-invite popup:", StringComparison.Ordinal) &&
               warning.Contains("description='") &&
              !warning.Contains("\r") && !warning.Contains("\n"),
            "Steam invite rejection warning omitted fields or retained line breaks");
    }

    private static SteamInviteValidationInput ValidSteamInviteInput() =>
        new SteamInviteValidationInput
        {
            ClientFeaturesEnabled = true,
            PromptEnabled = true,
            InviterIdValid = true,
            LobbyIdValid = true,
            GameIdPresent = true,
            GameIdValid = true,
            InviteAppId = 3024040,
            CurrentAppId = 3024040,
            Relationship = SteamInviteRelationshipKind.Friend,
            BlacklistUsable = true,
        };

    private static void AssertSteamInviteReason(
        SteamInviteValidationInput valid,
        SteamInviteRejectionReason expected,
        Func<SteamInviteValidationInput, SteamInviteValidationInput> mutate)
    {
        SteamInviteValidationInput changed = mutate(valid);
        Check(SteamLobbyInvitePolicy.Validate(changed) == expected,
            "Steam invite policy did not return " + expected);
    }

    private static void TestSteamInviteBlacklistStore()
    {
        string directory = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "SteamInviteBlacklistTests-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "SteamInviteBlacklist.json");
        try
        {
            var store = new SteamInviteBlacklistStore(path);
            Check(store.IsUsable && store.Count == 0, "missing Steam invite blacklist was not treated as empty");
            Check(store.TryAdd(76561198000000001UL, out string error) && error.Length == 0,
                "could not add a Steam invite blacklist entry");
            Check(store.TryAdd(76561198000000001UL, out error) && store.Count == 1,
                "duplicate Steam invite blacklist entry changed the set");
            Check(store.TryAdd(76561198000000002UL, out error) && store.Count == 2,
                "could not add the second Steam invite blacklist entry: " + error);
            Check(File.ReadAllText(path).Contains("\"76561198000000001\""),
                "Steam ID was not serialized as a JSON string");

            var reloaded = new SteamInviteBlacklistStore(path);
            Check(reloaded.IsUsable && reloaded.Count == 2 && reloaded.Contains(76561198000000002UL),
                "Steam invite blacklist did not round-trip");
            Check(reloaded.TryClear(out error) && reloaded.IsUsable && reloaded.Count == 0,
                "Steam invite blacklist could not be cleared");

            File.WriteAllText(path, "{}" + Environment.NewLine);
            var invalid = new SteamInviteBlacklistStore(path);
            Check(!invalid.IsUsable && invalid.LoadError.Length > 0,
                "invalid Steam invite blacklist did not fail closed");
            Check(!invalid.TryAdd(76561198000000003UL, out error) && error.Length > 0,
                "invalid Steam invite blacklist accepted a new entry");
            Check(invalid.TryClear(out error) && invalid.IsUsable && invalid.Count == 0,
                "explicit clear did not recover an invalid Steam invite blacklist");

            File.WriteAllText(
                path,
                "{\"version\":1,\"blockedSteamIds\":[\"76561198000000004\",\"76561198000000004\"]}" +
                Environment.NewLine);
            var duplicateFile = new SteamInviteBlacklistStore(path);
            Check(duplicateFile.IsUsable && duplicateFile.Count == 1,
                "Steam invite blacklist did not deduplicate persisted Steam IDs");

            var maximumIds = new List<object>();
            for (ulong index = 1; index <= SteamInviteBlacklistStore.MaximumEntries; index++)
                maximumIds.Add((76561198000100000UL + index).ToString());
            var maximumRoot = new Dictionary<string, object>
            {
                ["version"] = 1,
                ["blockedSteamIds"] = maximumIds,
            };
            File.WriteAllText(path, DependencyFreeJson.Serialize(maximumRoot));
            var full = new SteamInviteBlacklistStore(path);
            Check(full.IsUsable && full.Count == SteamInviteBlacklistStore.MaximumEntries,
                "maximum-size Steam invite blacklist did not load");
            Check(!full.TryAdd(76561198000999999UL, out error) && error.Contains("limit"),
                "Steam invite blacklist accepted an entry beyond its limit");

            File.WriteAllText(path, new string(' ', (int)SteamInviteBlacklistStore.MaximumStoreBytes + 1));
            var oversized = new SteamInviteBlacklistStore(path);
            Check(!oversized.IsUsable && oversized.LoadError.Contains("large"),
                "oversized Steam invite blacklist did not fail closed");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void TestSharedLobbyLifecycle()
    {
        LobbyLifecycle.System_TestReset();
        var order = new List<string>();
        var requested = new Platform_Multiplayer.MPLobby
        {
            id = new Platform_Multiplayer.TestSteamId { m_SteamID = 1234 }
        };
        Platform_Multiplayer.Instance.activeLobby = requested;

        IDisposable first = LobbyLifecycle.SubscribeJoined(null, _ => order.Add("first"));
        IDisposable throwing = LobbyLifecycle.SubscribeJoined(null, _ => throw new InvalidOperationException("expected"));
        IDisposable second = LobbyLifecycle.SubscribeJoined(null, _ => order.Add("second"));
        Check(LobbyLifecycle.System_TestInstallCount == 1,
            "Shared lobby lifecycle installed more than one process-wide hook");

        LobbyLifecycle.System_TestCompleteJoin(requested, () => order.Add("vanilla"));
        Check(order.SequenceEqual(new[] { "vanilla", "first", "second" }),
            "Shared lobby lifecycle changed callback order or stopped after a subscriber exception");

        first.Dispose();
        order.Clear();
        LobbyLifecycle.System_TestCompleteJoin(requested, () => order.Add("vanilla"));
        Check(order.SequenceEqual(new[] { "vanilla", "second" }),
            "Shared lobby lifecycle removed the wrong subscriber");

        order.Clear();
        Platform_Multiplayer.Instance.activeLobby = null;
        LobbyLifecycle.System_TestCompleteJoin(requested, () => order.Add("vanilla"));
        Check(order.SequenceEqual(new[] { "vanilla" }),
            "Shared lobby lifecycle notified subscribers after a failed join");

        order.Clear();
        Platform_Multiplayer.Instance.activeLobby = new Platform_Multiplayer.MPLobby
        {
            id = new Platform_Multiplayer.TestSteamId { m_SteamID = 5678 }
        };
        LobbyLifecycle.System_TestCompleteJoin(requested, () => order.Add("vanilla"));
        Check(order.SequenceEqual(new[] { "vanilla" }),
            "Shared lobby lifecycle accepted a different active lobby");

        throwing.Dispose();
        second.Dispose();
        LobbyLifecycle.System_TestReset();
    }

    private static void TestSharedGameplaySessionLifecycle()
    {
        MissionEvents.ResetForTests();
        var state = new APIShared.MissionLifecycleState(_ => { });
        state.Register("adapter", "test", MissionEvents.PublishForTests);
        var order = new List<string>();
        MissionEvents.SetGate(e => order.Add("gate:" + e.Kind));
        var observed = new List<GameplaySessionStartedContext>();
        var start = GameplaySessionLifecycle.SubscribeStarted(null, e => {
            Check(order.Last() == "gate:Start", "Feature ran before its activation gate");
            observed.Add(e);
        });
        var seed = new APIShared.MissionContext(0, APIShared.MissionStartKind.LoadedSave,
            CaptureModeFixture(), "save.sav", "map", false);
        long id = state.Begin(seed);
        state.Checkpoint(id, seed, APIShared.MissionInitializationPhase.NativeLoaded);
        Check(observed.Count == 0, "Native load was exposed as a completed managed session");
        state.Ready(id, seed);
        Check(observed.Count == 1 && observed[0].IsLoadedSave, "Save load did not start exactly once");
        int replay = 0;
        var late = GameplaySessionLifecycle.SubscribeStarted(null, e => { if(e.IsReplay) replay++; });
        Check(replay == 1, "Late subscriber did not receive exactly one marked replay");
        state.End(APIShared.MissionEndReason.Unloaded);
        int stale = 0;
        var after = GameplaySessionLifecycle.SubscribeStarted(null, _ => stale++);
        Check(stale == 0, "Ended session leaked into a late registration");
        start.Dispose(); late.Dispose(); after.Dispose();
        MissionEvents.ResetForTests();
        TestSharedEditorSessionLifecycle();
    }


    private static void TestSharedEditorSessionLifecycle()
    {
        var order = new List<string>();
        MissionEvents.SetGate(e => order.Add("gate:" + e.Kind));
        var state = new APIShared.MissionLifecycleState(_ => { });
        state.Register("adapter", "editor", MissionEvents.PublishForTests);
        var subscription = GameplaySessionLifecycle.SubscribeStarted(null, context => {
            Check(context.IsEditor && !context.IsLoadedSave && order.Last() == "gate:Start", "Editor contract/gate order changed");
            order.Add("feature:Start");
        }, () => order.Add("feature:End"));
        foreach (var kind in new[] { APIShared.MissionStartKind.EditorCreated, APIShared.MissionStartKind.EditorLoaded })
        {
            var seed = new APIShared.MissionContext(0, kind, CaptureModeFixture(editor:true), "test.map", "map", false);
            long id = state.Begin(seed);
            state.Checkpoint(id, seed, APIShared.MissionInitializationPhase.NativeLoaded);
            state.Ready(id, seed);
            state.End(APIShared.MissionEndReason.Unloaded);
            Check(order.Skip(order.Count-2).SequenceEqual(new[]{"gate:End","feature:End"}), "Editor cleanup preceded its gate reset");
        }
        subscription.Dispose();
        MissionEvents.ResetForTests();
    }


}

[MessagePackObject]
public sealed class FutureMultiplayerGameSpeedPacket
{
    [Key(0)] public int ProtocolVersion;
    [Key(1)] public int Action;
    [Key(2)] public int TargetSpeed;
    [Key(3)] public int PauseState;
    [Key(4)] public string FutureField;
}

internal sealed class RoutingProbeViewModel : SHCDESE.ViewModels.LobbyModSettingsBaseViewModel
{
    private int hostValue = 1;
    private int playerValue = 1;
    private int localValue = 1;
    private int transientValue = 1;
    private int presetOnlyValue = 1;
    private int uiOnlyValue = 1;

    [SyncHostOnly]
    public int HostValue { get => hostValue; set => Set(ref hostValue, value, nameof(HostValue)); }

    [SyncPerPlayer]
    public int PlayerValue { get => playerValue; set => Set(ref playerValue, value, nameof(PlayerValue)); }

    [PersistLocal]
    public int LocalValue { get => localValue; set => Set(ref localValue, value, nameof(LocalValue)); }

    [SyncPerPlayer, DoNotPersist]
    public int TransientValue { get => transientValue; set => Set(ref transientValue, value, nameof(TransientValue)); }

    [PresetLocal]
    public int PresetOnlyValue { get => presetOnlyValue; set => Set(ref presetOnlyValue, value, nameof(PresetOnlyValue)); }

    public int UiOnlyValue { get => uiOnlyValue; set => Set(ref uiOnlyValue, value, nameof(UiOnlyValue)); }

    private void Set(ref int field, int value, string propertyName)
    {
        if (field == value)
            return;
        field = value;
        OnPropertyChanged(propertyName);
    }
}

internal sealed class MixedViewModel : PresetLobbyModSettingsViewModel
{
    private int hostValue = 101;
    private int clientValue = 201;
    private int localValue = 301;
    private int transientHostValue = 401;
    private int personalHostValue = 501;
    private bool ephemeralChoice;
    [PresetLocal, DoNotPersist]
    public bool EphemeralChoice { get => ephemeralChoice; set { if (!CanMutateSetting()) return; ephemeralChoice = value; OnPropertyChanged(nameof(EphemeralChoice)); } }
    [SyncHostOnly, MissionIndependent]
    public int PersonalHostValue { get => personalHostValue; set { if (!CanMutateSetting() || personalHostValue == value) return; personalHostValue = value; OnPropertyChanged(nameof(PersonalHostValue)); } }

    [SyncHostOnly]
    public int HostValue
    {
        get => hostValue;
        set
        {
            if (!CanMutateSettingWithDependents(nameof(HostValue), nameof(HostValueText)))
                return;
            if (hostValue == value)
                return;
            hostValue = value;
            OnPropertyChanged(nameof(HostValue));
            OnPropertyChanged(nameof(HostValueText));
        }
    }

    public string HostValueText => HostValue.ToString();

    [SyncPerPlayer]
    public int ClientValue { get => clientValue; set { if (!CanMutateSetting(nameof(ClientValue)) || clientValue == value) return; clientValue = value; OnPropertyChanged(nameof(ClientValue)); } }

    [PresetLocal]
    public int LocalValue { get => localValue; set { if (!CanMutateSetting(nameof(LocalValue)) || localValue == value) return; localValue = value; OnPropertyChanged(nameof(LocalValue)); } }

    [SyncHostOnly, DoNotPersist]
    public int TransientHostValue
    {
        get => transientHostValue;
        set
        {
            if (!CanMutateSetting(nameof(TransientHostValue)) || transientHostValue == value)
                return;
            transientHostValue = value;
            OnPropertyChanged(nameof(TransientHostValue));
        }
    }
}

internal sealed class CastlePlannerPresetProbeViewModel : PresetLobbyModSettingsViewModel
{
    private bool allowRotation = CastlePlanner.CastleSpawnContentPolicy.DefaultAllowRotation;

    [SyncHostOnly]
    public bool AllowRotation
    {
        get => allowRotation;
        set
        {
            if (!CanMutateSetting(nameof(AllowRotation)) || allowRotation == value)
                return;
            allowRotation = value;
            OnPropertyChanged(nameof(AllowRotation));
        }
    }

    private bool blueprints = true;
    private bool spawnFortifications = true;
    private bool blueprintShowFortifications = true;
    private bool blueprintShowBuildings = true;
    private bool blueprintShowDefensiveGroundFeatures = true;
    private bool blueprintShowFearFactorBuildings = true;

    public bool AllBlueprintCategoriesEnabled =>
        BlueprintShowFortifications &&
        BlueprintShowBuildings &&
        BlueprintShowDefensiveGroundFeatures &&
        BlueprintShowFearFactorBuildings;

    [SyncHostOnly]
    public bool SpawnFortifications
    {
        get => spawnFortifications;
        set
        {
            if (!CanMutateSetting(nameof(SpawnFortifications)) ||
                spawnFortifications == value)
            {
                return;
            }

            spawnFortifications = value;
            OnPropertyChanged(nameof(SpawnFortifications));
        }
    }

    [PresetLocal]
    public bool Blueprints
    {
        get => blueprints;
        set
        {
            if (blueprints == value)
                return;
            blueprints = value;
            OnPropertyChanged(nameof(Blueprints));
        }
    }

    [PresetLocal]
    public bool BlueprintShowFortifications
    {
        get => blueprintShowFortifications;
        set => SetBlueprintOption(
            ref blueprintShowFortifications,
            value,
            nameof(BlueprintShowFortifications));
    }

    [PresetLocal]
    public bool BlueprintShowBuildings
    {
        get => blueprintShowBuildings;
        set => SetBlueprintOption(
            ref blueprintShowBuildings,
            value,
            nameof(BlueprintShowBuildings));
    }

    [PresetLocal]
    public bool BlueprintShowDefensiveGroundFeatures
    {
        get => blueprintShowDefensiveGroundFeatures;
        set => SetBlueprintOption(
            ref blueprintShowDefensiveGroundFeatures,
            value,
            nameof(BlueprintShowDefensiveGroundFeatures));
    }

    [PresetLocal]
    public bool BlueprintShowFearFactorBuildings
    {
        get => blueprintShowFearFactorBuildings;
        set => SetBlueprintOption(
            ref blueprintShowFearFactorBuildings,
            value,
            nameof(BlueprintShowFearFactorBuildings));
    }

    private void SetBlueprintOption(
        ref bool field,
        bool value,
        string propertyName)
    {
        if (field == value)
            return;
        field = value;
        OnPropertyChanged(propertyName);
    }
}

internal sealed class SnapshotCompletionProbeViewModel : PresetLobbyModSettingsViewModel
{
    private bool value = true;

    internal int CompletionCount { get; private set; }
    internal bool ObservedApplyingState { get; private set; }

    [SyncHostOnly]
    public bool Value
    {
        get => value;
        set
        {
            if (!CanMutateSetting(nameof(Value)) || this.value == value)
                return;
            this.value = value;
            OnPropertyChanged(nameof(Value));
        }
    }

    protected override void OnSettingsSnapshotApplied()
    {
        CompletionCount++;
        ObservedApplyingState = IsApplyingSettingsSnapshot;
    }
}

internal sealed class SurrenderAndStatisticsSettingViewModel : PresetLobbyModSettingsViewModel
{
    private bool enableAiFixes = true;
    private bool enableDrawbridgeDestructionFix = true;
    private bool enableTreeBlightDecayFix = true;
    private bool enableGatehouseLivingCaptureFix = true;
    private bool enableAssassinGatehouseClimbFix = true;
    private bool enableSurrenderAndStatistics = true;
    private bool enableLordUnitControls = true;
    private bool enableAbruptHostMigrationFix = true;
    private bool enableReturnToMultiplayerLobby = true;
    private bool allowFullAiMultiplayerLobby = true;

    [SyncHostOnly]
    public bool EnableDrawbridgeDestructionFix
    {
        get { return enableDrawbridgeDestructionFix; }
        set
        {
            if (!CanMutateSetting(nameof(EnableDrawbridgeDestructionFix)) || enableDrawbridgeDestructionFix == value)
                return;
            enableDrawbridgeDestructionFix = value;
            OnPropertyChanged(nameof(EnableDrawbridgeDestructionFix));
        }
    }

    [SyncHostOnly]
    public bool EnableTreeBlightDecayFix
    {
        get { return enableTreeBlightDecayFix; }
        set
        {
            if (!CanMutateSetting(nameof(EnableTreeBlightDecayFix)) || enableTreeBlightDecayFix == value)
                return;
            enableTreeBlightDecayFix = value;
            OnPropertyChanged(nameof(EnableTreeBlightDecayFix));
        }
    }

    [SyncHostOnly]
    public bool EnableGatehouseLivingCaptureFix
    {
        get => enableGatehouseLivingCaptureFix;
        set
        {
            if (!CanMutateSetting(nameof(EnableGatehouseLivingCaptureFix)) || enableGatehouseLivingCaptureFix == value)
                return;
            enableGatehouseLivingCaptureFix = value;
            OnPropertyChanged(nameof(EnableGatehouseLivingCaptureFix));
        }
    }

    [SyncHostOnly]
    public bool EnableAssassinGatehouseClimbFix
    {
        get => enableAssassinGatehouseClimbFix;
        set
        {
            if (!CanMutateSetting(nameof(EnableAssassinGatehouseClimbFix)) || enableAssassinGatehouseClimbFix == value)
                return;
            enableAssassinGatehouseClimbFix = value;
            OnPropertyChanged(nameof(EnableAssassinGatehouseClimbFix));
        }
    }

    [SyncHostOnly]
    public bool EnableAiFixes
    {
        get => enableAiFixes;
        set
        {
            if (!CanMutateSetting(nameof(EnableAiFixes)) || enableAiFixes == value)
                return;
            enableAiFixes = value;
            OnPropertyChanged(nameof(EnableAiFixes));
        }
    }

    [SyncHostOnly]
    public bool EnableSurrenderAndStatistics
    {
        get => enableSurrenderAndStatistics;
        set
        {
            if (!CanMutateSetting(nameof(EnableSurrenderAndStatistics)) || enableSurrenderAndStatistics == value)
                return;
            enableSurrenderAndStatistics = value;
            OnPropertyChanged(nameof(EnableSurrenderAndStatistics));
        }
    }

    [SyncHostOnly]
    public bool EnableLordUnitControls
    {
        get => enableLordUnitControls;
        set
        {
            if (!CanMutateSetting(nameof(EnableLordUnitControls)) || enableLordUnitControls == value)
                return;
            enableLordUnitControls = value;
            OnPropertyChanged(nameof(EnableLordUnitControls));
        }
    }

    [SyncHostOnly]
    public bool EnableAbruptHostMigrationFix
    {
        get => enableAbruptHostMigrationFix;
        set
        {
            if (!CanMutateSetting(nameof(EnableAbruptHostMigrationFix)) ||
                enableAbruptHostMigrationFix == value)
            {
                return;
            }
            enableAbruptHostMigrationFix = value;
            OnPropertyChanged(nameof(EnableAbruptHostMigrationFix));
        }
    }

    [SyncHostOnly]
    public bool EnableReturnToMultiplayerLobby
    {
        get => enableReturnToMultiplayerLobby;
        set
        {
            if (!CanMutateSetting(nameof(EnableReturnToMultiplayerLobby)) ||
                enableReturnToMultiplayerLobby == value)
            {
                return;
            }
            enableReturnToMultiplayerLobby = value;
            OnPropertyChanged(nameof(EnableReturnToMultiplayerLobby));
        }
    }

    [SyncHostOnly]
    public bool AllowFullAiMultiplayerLobby
    {
        get => allowFullAiMultiplayerLobby;
        set
        {
            if (!CanMutateSetting(nameof(AllowFullAiMultiplayerLobby)) ||
                allowFullAiMultiplayerLobby == value)
            {
                return;
            }
            allowFullAiMultiplayerLobby = value;
            OnPropertyChanged(nameof(AllowFullAiMultiplayerLobby));
        }
    }

    internal void ResetSurrenderAndStatistics()
    {
        EnableDrawbridgeDestructionFix = true;
        EnableTreeBlightDecayFix = true;
        EnableAiFixes = true;
        EnableSurrenderAndStatistics = true;
        EnableLordUnitControls = true;
        EnableAbruptHostMigrationFix = true;
        EnableReturnToMultiplayerLobby = true;
        AllowFullAiMultiplayerLobby = true;
    }
}

internal sealed class MarketOrderPresetViewModel : PresetLobbyModSettingsViewModel
{
    private readonly LocalPerPlayerSetting<int[]> order =
        new LocalPerPlayerSetting<int[]>(
            MarketGoodsOrderDefinition.CreateHdOrder(),
            MarketGoodsOrderDefinition.CloneOrDefault);

    public int[][] OrderData => order.Data;

    [SyncPerPlayer]
    public int[] Order
    {
        get => MarketGoodsOrderDefinition.CloneOrDefault(order.Value);
        set
        {
            if (!CanMutateSetting(nameof(Order)))
                return;
            int[] normalized = MarketGoodsOrderDefinition.CloneOrDefault(value);
            if (MarketGoodsOrderDefinition.AreEqual(order.Value, normalized))
                return;
            order.SetValue(normalized);
            OnPropertyChanged(nameof(Order));
        }
    }
}

internal sealed class SharedPerPlayerProbeViewModel : PresetLobbyModSettingsViewModel
{
    private int[] preference = { 4, 5, 6 };

    public int LocalPlayerId { get; private set; }
    public int ObservationCount { get; private set; }
    public int LobbyChangeCount { get; private set; }
    public int RemoteDataChangeCount { get; private set; }
    public PerPlayerLobbySnapshot LastLobbySnapshot { get; private set; }
    public int[][] PreferenceData { get; } = new int[9][];

    [SyncPerPlayer]
    public int[] Preference
    {
        get => (int[])preference.Clone();
        set
        {
            preference = value == null ? null : (int[])value.Clone();
            OnPropertyChanged(nameof(Preference));
        }
    }

    protected override void ConfigurePerPlayerLobbySettings(PerPlayerLobbySettingsBuilder settings)
    {
        settings
            .ResetSlotsWith(nameof(Preference), () => null)
            .RequireReport(nameof(Preference))
            .WhenLocalPlayerResolved(id => LocalPlayerId = id)
            .WhenLobbyChanged(snapshot =>
            {
                LobbyChangeCount++;
                LastLobbySnapshot = snapshot;
            })
            .WhenRemoteDataChanged(_ => RemoteDataChangeCount++)
            .OnObservation(() => ObservationCount++);
    }
}

internal sealed class MissingCompanionViewModel : PresetLobbyModSettingsViewModel
{
    [SyncPerPlayer]
    public int Value { get; set; }
}

internal sealed class ConflictingPerPlayerViewModel : PresetLobbyModSettingsViewModel
{
    public int[] ValueData { get; } = new int[9];

    [SyncHostOnly, SyncPerPlayer]
    public int Value { get; set; }
}

internal sealed class MultidimensionalCompanionViewModel : PresetLobbyModSettingsViewModel
{
    public int[,] ValueData { get; } = new int[9, 1];

    [SyncPerPlayer]
    public int Value { get; set; }
}

internal sealed class UnstableCompanionViewModel : PresetLobbyModSettingsViewModel
{
    public int[] ValueData => new int[9];

    [SyncPerPlayer]
    public int Value { get; set; }
}

internal sealed class HostOnlyViewModel : PresetLobbyModSettingsViewModel
{
    private int hostValue;

    [SyncHostOnly]
    public int HostValue
    {
        get => hostValue;
        set
        {
            if (!CanMutateSetting(nameof(HostValue)) || hostValue == value)
                return;
            hostValue = value;
            OnPropertyChanged(nameof(HostValue));
        }
    }
}

internal sealed class ActivationViewModel : PresetLobbyModSettingsViewModel
{
    private bool enableMod = true;
    private bool enableClientFeatures = true;
    private int hostNumber;
    private int clientNumber;

    [SyncHostOnly]
    public int HostNumber
    {
        get => hostNumber;
        set
        {
            if (!CanMutateSetting(nameof(HostNumber)) || hostNumber == value) return;
            hostNumber = value;
            OnPropertyChanged(nameof(HostNumber));
        }
    }

    [PresetLocal]
    public int ClientNumber
    {
        get => clientNumber;
        set
        {
            if (!CanMutateSetting(nameof(ClientNumber)) || clientNumber == value) return;
            clientNumber = value;
            OnPropertyChanged(nameof(ClientNumber));
        }
    }

    [SyncHostOnly]
    public bool EnableMod
    {
        get => enableMod;
        set
        {
            if (!CanMutateSetting(nameof(EnableMod)) || enableMod == value)
                return;
            enableMod = value;
            OnPropertyChanged(nameof(EnableMod));
        }
    }

    [PresetLocal]
    public bool EnableClientFeatures
    {
        get => enableClientFeatures;
        set
        {
            if (!CanMutateSetting(nameof(EnableClientFeatures)) || enableClientFeatures == value)
                return;
            enableClientFeatures = value;
            OnPropertyChanged(nameof(EnableClientFeatures));
        }
    }
}

internal sealed class ConflictingAttributesViewModel : PresetLobbyModSettingsViewModel
{
    private int hostValue;

    [SyncHostOnly, SyncPerPlayer]
    public int HostValue
    {
        get => hostValue;
        set
        {
            if (!CanMutateSetting(nameof(HostValue)) || hostValue == value)
                return;
            hostValue = value;
            OnPropertyChanged(nameof(HostValue));
        }
    }
}

internal sealed class CompoundViewModel : PresetLobbyModSettingsViewModel
{
    private int minimum = 1;
    private int maximum = 10;

    [SyncHostOnly]
    public int Minimum
    {
        get => minimum;
        set
        {
            if (!CanMutateSetting(nameof(Minimum)))
                return;

            int normalized = Math.Max(1, value);
            bool minimumChanged = minimum != normalized;
            bool maximumChanged = maximum < normalized;
            if (!minimumChanged && !maximumChanged)
                return;

            minimum = normalized;
            if (maximumChanged)
                maximum = normalized;
            if (minimumChanged)
                OnPropertyChanged(nameof(Minimum));
            if (maximumChanged)
                OnPropertyChanged(nameof(Maximum));
        }
    }

    [SyncHostOnly]
    public int Maximum
    {
        get => maximum;
        set
        {
            if (!CanMutateSetting(nameof(Maximum)) || maximum == value)
                return;
            maximum = value;
            OnPropertyChanged(nameof(Maximum));
        }
    }
}

internal sealed class NestedTableViewModel : PresetLobbyModSettingsViewModel
{
    private string serialized = "7";

    public NestedTableViewModel()
    {
        Row = new NestedRowViewModel(
            7,
            () => CanMutateSetting(nameof(Serialized)),
            value =>
            {
                serialized = value.ToString();
                OnPropertyChanged(nameof(Serialized));
            });
    }

    public NestedRowViewModel Row { get; }

    [SyncHostOnly]
    public string Serialized
    {
        get => serialized;
        set
        {
            if (!CanMutateSetting(nameof(Serialized)))
                return;
            if (serialized == value || !int.TryParse(value, out int parsed))
                return;
            serialized = value;
            Row.SetValueFromOwner(parsed);
            OnPropertyChanged(nameof(Serialized));
        }
    }
}

internal sealed class NestedRowViewModel : INotifyPropertyChanged
{
    private readonly Func<bool> canEdit;
    private readonly Action<int> changed;
    private int value;

    public NestedRowViewModel(int value, Func<bool> canEdit, Action<int> changed)
    {
        this.value = value;
        this.canEdit = canEdit;
        this.changed = changed;
    }

    public event PropertyChangedEventHandler PropertyChanged;

    public int Value => value;

    public string ValueText
    {
        get => value.ToString();
        set
        {
            if (!int.TryParse(value, out int parsed))
            {
                OnPropertyChanged(nameof(ValueText));
                return;
            }
            SetValue(parsed, true);
        }
    }

    public void SetValueFromOwner(int newValue) => SetValue(newValue, false);

    private void SetValue(int newValue, bool notifyOwner)
    {
        if (!canEdit())
        {
            OnPropertyChanged(nameof(ValueText));
            return;
        }
        if (value == newValue)
            return;
        value = newValue;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(ValueText));
        if (notifyOwner)
            changed(value);
    }

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

namespace BepInEx
{
    public class BaseUnityPlugin { public PluginInfo Info { get; } = new PluginInfo(); }
    public sealed class PluginInfo
    {
        public string Location { get; set; } = typeof(Program).Assembly.Location;
        public PluginMetadata Metadata { get; } = new PluginMetadata();
    }
    public sealed class PluginMetadata
    {
        public string GUID { get; set; } = "host-client-preset-tests";
        public Version Version { get; set; } = new Version(1, 0, 0);
    }
}

namespace BepInEx.Logging { public sealed class ManualLogSource { public void LogMessage(object data) { } } }

namespace Noesis
{
    public enum Visibility { Visible, Hidden, Collapsed }
    public sealed class ComboBoxItem { public object Content { get; set; } public Visibility Visibility { get; set; } public bool IsEnabled { get; set; } = true; }
}

namespace SHCDESE.Interop
{
    public enum eStructs : ushort
    {
        STRUCT_WOODCUTTERS_HUT = 3,
        STRUCT_STABLES = 35,
        STRUCT_GATE_MAIN = 45,
        STRUCT_GATE_INNER = 46,
        STRUCT_GATE_WOOD = 47,
        STRUCT_GATE_POSTERN = 48,
        STRUCT_DRAWBRIDGE = 49,
        STRUCT_GATEHOUSE = 60,
        STRUCT_SIEGE_TOWER = 69
    }

    public enum eGoods : short
    {
        STORED_WOOD_LOGS = 1,
        STORED_WOOD_PLANKS = 2,
        STORED_RAW_HOPS = 3,
        STORED_STONE_BLOCKS = 4,
        STORED_COW_HIDES = 5,
        STORED_IRON_INGOTS = 6,
        STORED_PITCH_RAW = 7,
        STORED_PITCH_REFINED = 8,
        STORED_RAW_WHEAT = 9,
        STORED_FOOD_BREAD = 10,
        STORED_FOOD_CHEESE = 11,
        STORED_FOOD_MEAT = 12,
        STORED_FOOD_FRUIT = 13,
        STORED_FOOD_ALE = 14,
        STORED_FLOUR = 16,
        STORED_BOWS = 17,
        STORED_CROSSBOWS = 18,
        STORED_SPEARS = 19,
        STORED_PIKES = 20,
        STORED_MACES = 21,
        STORED_SWORDS = 22,
        STORED_LEATHER_ARMOUR = 23,
        STORED_METAL_ARMOUR = 24
    }

    public enum eChimps : ushort
    {
        CHIMP_TYPE_KNIGHT = 28,
        CHIMP_TYPE_ARAB_ASSASIN = 73,
        CHIMP_TYPE_LORD = 55,
        // Animal vocabulary used by the complete linked ImprovedHunters settings model.
        CHIMP_TYPE_DEER = 44, CHIMP_TYPE_RABBIT = 46, CHIMP_TYPE_CAMEL = 47,
        CHIMP_TYPE_CHICKEN = 62, CHIMP_TYPE_GOAT = 86
    }
}

namespace SHCDESE.Interop.Enums
{
    // Boundary double for the linked climb policy; values match Extender TileProperty.cs.
    // Preset tests exercise settings, while the Assassin suite tests real tile flags.
    [Flags]
    public enum TilePropertyFlag : uint
    {
        GoodsyardRelated = 1u << 1,
        IsWall = 1u << 8
    }

    public enum AliveState : short
    {
        None = 0,
        NeedsInit = 1,
        IsAlive = 2,
        MarkedForDeletion = 3
    }

    public enum TribeAICommand : uint
    {
        UnitStop = 31
    }
}

namespace SHCDESE.EventAPI
{
    public enum EventHookPhase
    {
        Pre,
        Post
    }
}

namespace SHCDESE.ViewModels
{
    public class LobbyModSettingsBaseViewModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        internal bool IsSuppressingSync { get; private set; }
        internal bool IsApplyingAuthorisedUpdate { get; private set; }

        protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        public void System_TriggerUpdate(string name) => OnPropertyChanged(name);
        internal void BeginAuthorisedUpdate() => IsApplyingAuthorisedUpdate = true;
        internal void EndAuthorisedUpdate() => IsApplyingAuthorisedUpdate = false;

        protected bool CanEdit(string propertyName)
        {
            if (string.IsNullOrEmpty(propertyName) || IsApplyingAuthorisedUpdate)
                return true;

            PropertyInfo property = GetType().GetProperty(propertyName);
            if (property?.GetCustomAttribute<SyncHostOnlyAttribute>() == null ||
                !GameNetworkAPI.IsNetworkedEnvironment() ||
                GameNetworkAPI.IsLocalHost())
            {
                return true;
            }

            NotifyRevert(propertyName);
            return false;
        }

        private void NotifyRevert(string propertyName)
        {
            IsSuppressingSync = true;
            try
            {
                OnPropertyChanged(propertyName);
            }
            finally
            {
                IsSuppressingSync = false;
            }
        }
    }
}

namespace SHCDESE.API.Components.Network
{
    [AttributeUsage(AttributeTargets.Property)] public sealed class SyncHostOnlyAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Property)] public sealed class SyncPerPlayerAttribute : Attribute { }
}

namespace SHCDESE.API.Components.ModManager
{
    [AttributeUsage(AttributeTargets.Property)] public sealed class PersistLocalAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Property)] public sealed class DoNotPersistAttribute : Attribute { }

    public enum LobbyModSettingsChangeOrigin { Local, IncomingNetwork, InitialLoad, UiRevert }

    public sealed class LobbyModSettingsStorage
    {
        public const string STORAGE_FOLDER_NAME = "LobbyModSettings";
        public const string FILE_EXTENSION = ".msgpack";

        private readonly string filePath;

        public LobbyModSettingsStorage(string pluginAssemblyLocation, string modName)
        {
            string safeName = string.Concat(modName.Split(Path.GetInvalidFileNameChars()));
            filePath = Path.Combine(Path.GetDirectoryName(pluginAssemblyLocation),
                STORAGE_FOLDER_NAME, safeName + FILE_EXTENSION);
        }

        public void Load(object viewModel)
        {
            if (!File.Exists(filePath))
                return;
            Dictionary<string, byte[]> payload =
                MessagePackSerializer.Deserialize<Dictionary<string, byte[]>>(File.ReadAllBytes(filePath));
            foreach (PropertyInfo property in viewModel.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                bool persisted = (property.GetCustomAttribute<SHCDESE.API.Components.Network.SyncHostOnlyAttribute>() != null ||
                    property.GetCustomAttribute<SHCDESE.API.Components.Network.SyncPerPlayerAttribute>() != null ||
                    property.GetCustomAttribute<PersistLocalAttribute>() != null) &&
                    property.GetCustomAttribute<DoNotPersistAttribute>() == null;
                if (persisted && property.CanWrite && payload.TryGetValue(property.Name, out byte[] bytes))
                    property.SetValue(viewModel, MessagePackSerializer.Deserialize(property.PropertyType, bytes));
            }
        }
    }

    public sealed class ModInfo
    {
        public string GUID { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    public sealed class GameAssetModManager
    {
        public static GameAssetModManager Instance { get; } = new GameAssetModManager();

        public static List<KeyValuePair<ModInfo, string>> RegisteredAssetDirectories { get; } =
            new List<KeyValuePair<ModInfo, string>>();

        public IEnumerable<KeyValuePair<ModInfo, string>> GetRegisteredAssetDirectories() =>
            RegisteredAssetDirectories;
    }
}

namespace SHCDESE.API
{
    public static class GameNetworkAPI
    {
        public static bool LocalHost = true;
        public static bool Networked = true;
        public static bool ThrowOnRoleQuery;
        public static bool MultiplayerGame
        {
            get => Platform_Multiplayer.MPGameActive;
            set => Platform_Multiplayer.MPGameActive = value;
        }
        public static bool IsNetworkedEnvironment() => Networked;
        public static bool IsMultiplayerGame() => Platform_Multiplayer.MPGameActive;
        public static byte[] Serialize<T>(T packet) => MessagePackSerializer.Serialize(packet);
        public static bool IsLocalHost()
        {
            if (ThrowOnRoleQuery)
                throw new InvalidOperationException("simulated unavailable network singleton");
            return LocalHost;
        }
    }
    public sealed class GameXAMLManagerAPI
    {
        private Dictionary<string, byte[]> routingCache =
            new Dictionary<string, byte[]>(StringComparer.Ordinal);

        public static GameXAMLManagerAPI Instance { get; } = new GameXAMLManagerAPI();
        public SHCDESE.API.Components.ModManager.LobbyModSettingsChangeOrigin CurrentLobbyModSettingsChangeOrigin { get; private set; }
        // External boundary double: preserve the installed Extender's origin stack
        // and swallowed-callback behavior; the production wrapper must rethrow.
        internal void RunWithChangeOrigin(SHCDESE.API.Components.ModManager.LobbyModSettingsChangeOrigin origin, Action action)
        {
            var previous = CurrentLobbyModSettingsChangeOrigin;
            CurrentLobbyModSettingsChangeOrigin = origin;
            try { action(); }
            catch { }
            finally { CurrentLobbyModSettingsChangeOrigin = previous; }
        }
        public List<Registration> RegisteredModSettings { get; } = new List<Registration>();
        public int BroadcastCount { get; private set; }
        public int SaveCount { get; private set; }
        public bool LastUseBuiltInPersistence { get; private set; }
        public bool FailNextRegistration { get; set; }
        public bool ThrowNextRegistration { get; set; }

        public void RegisterLobbyModSettings(global::BepInEx.BaseUnityPlugin plugin, string name, object vm, string xaml)
            => RegisterLobbyModSettings(plugin, name, vm, xaml, true);

        public void RegisterLobbyModSettings(global::BepInEx.BaseUnityPlugin plugin, string name, object vm, string xaml,
            bool useBuiltInPersistence)
        {
            if (ThrowNextRegistration)
            {
                ThrowNextRegistration = false;
                throw new InvalidOperationException("Synthetic registration failure.");
            }
            if (FailNextRegistration)
            {
                FailNextRegistration = false;
                return;
            }
            LastUseBuiltInPersistence = useBuiltInPersistence;
            RegisteredModSettings.Add(new Registration
            {
                ViewModel = vm,
                View = new object()
            });
            if (!(vm is INotifyPropertyChanged notify))
                return;

            notify.PropertyChanged += (sender, args) =>
            {
                if (CurrentLobbyModSettingsChangeOrigin == SHCDESE.API.Components.ModManager.LobbyModSettingsChangeOrigin.IncomingNetwork ||
                    CurrentLobbyModSettingsChangeOrigin == SHCDESE.API.Components.ModManager.LobbyModSettingsChangeOrigin.InitialLoad ||
                    sender is SHCDESE.ViewModels.LobbyModSettingsBaseViewModel revertingVm && revertingVm.IsSuppressingSync ||
                    sender == null ||
                    string.IsNullOrEmpty(args.PropertyName))
                {
                    return;
                }

                PropertyInfo property = sender.GetType().GetProperty(args.PropertyName);
                if (property == null)
                    return;

                bool hostOnly = property.GetCustomAttribute<SHCDESE.API.Components.Network.SyncHostOnlyAttribute>() != null;
                bool perPlayer = property.GetCustomAttribute<SHCDESE.API.Components.Network.SyncPerPlayerAttribute>() != null;
                bool synced = hostOnly || perPlayer;
                bool persisted =
                    (synced || property.GetCustomAttribute<SHCDESE.API.Components.ModManager.PersistLocalAttribute>() != null) &&
                    property.GetCustomAttribute<SHCDESE.API.Components.ModManager.DoNotPersistAttribute>() == null;
                if (!synced && !persisted)
                    return;
                if (hostOnly && GameNetworkAPI.IsNetworkedEnvironment() && !GameNetworkAPI.IsLocalHost())
                    return;

                if (synced && GameNetworkAPI.IsNetworkedEnvironment())
                    BroadcastCount++;
                if (persisted && useBuiltInPersistence)
                    SaveSnapshot(sender);
            };
        }

        public void ResetRoutingProbe()
        {
            RegisteredModSettings.Clear();
            FailNextRegistration = false;
            ThrowNextRegistration = false;
            LastUseBuiltInPersistence = false;
            routingCache = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            ResetRoutingCounts();
        }

        public void ResetRoutingCounts()
        {
            BroadcastCount = 0;
            SaveCount = 0;
        }

        public void PrimeStoredInt(string propertyName, int value) =>
            routingCache[propertyName] = MessagePackSerializer.Serialize(value);

        public bool HasStoredValue(string propertyName) => routingCache.ContainsKey(propertyName);

        public int ReadStoredInt(string propertyName) =>
            MessagePackSerializer.Deserialize<int>(routingCache[propertyName]);

        private void SaveSnapshot(object viewModel)
        {
            var payload = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (PropertyInfo property in viewModel.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                bool hostOnly = property.GetCustomAttribute<SHCDESE.API.Components.Network.SyncHostOnlyAttribute>() != null;
                bool synced = hostOnly ||
                    property.GetCustomAttribute<SHCDESE.API.Components.Network.SyncPerPlayerAttribute>() != null;
                bool persisted =
                    (synced || property.GetCustomAttribute<SHCDESE.API.Components.ModManager.PersistLocalAttribute>() != null) &&
                    property.GetCustomAttribute<SHCDESE.API.Components.ModManager.DoNotPersistAttribute>() == null;
                if (!property.CanRead || !persisted)
                    continue;

                if (hostOnly && !GameNetworkAPI.IsLocalHost())
                {
                    if (routingCache.TryGetValue(property.Name, out byte[] cached))
                        payload[property.Name] = (byte[])cached.Clone();
                    continue;
                }

                object value = property.GetValue(viewModel);
                if (value != null)
                    payload[property.Name] = MessagePackSerializer.Serialize(property.PropertyType, value);
            }

            routingCache = payload;
            SaveCount++;
        }

        public void ApplyNetworkSync(SHCDESE.ViewModels.LobbyModSettingsBaseViewModel viewModel, Action action)
        {
            SHCDESE.API.Components.ModManager.LobbyModSettingsChangeOrigin previous = CurrentLobbyModSettingsChangeOrigin;
            CurrentLobbyModSettingsChangeOrigin = SHCDESE.API.Components.ModManager.LobbyModSettingsChangeOrigin.IncomingNetwork;
            viewModel.BeginAuthorisedUpdate();
            try
            {
                action();
            }
            finally
            {
                viewModel.EndAuthorisedUpdate();
                CurrentLobbyModSettingsChangeOrigin = previous;
            }
        }
        public sealed class Registration
        {
            public object ViewModel { get; set; }
            public object View { get; set; }
        }
    }
}

#pragma warning disable 0649
internal sealed class Director
{
    public static Director instance;
    public bool MultiplayerGame;
    public bool SkirmishModeGame;
}

internal sealed class GameData
{
    public static GameData Instance;
    public int game_type = -1;
    public int SkirmishGameType = -1;
    public int SkirmishTrailType = -1;
    public int coopTrailID = -1;
    public Enums.GameModes mapType = Enums.GameModes.BUILD;
    public bool IsSandsOfTime() =>
        game_type == (int)Enums.eGameTypeModes.GAMETYPE_MULTIPLAYER &&
        SkirmishGameType == (int)Enums.eSkirmishGameMode.SKIRMISH_GAME_TRAIL &&
        SkirmishTrailType >= (int)APIShared.GameModes.GameTrailType.SandsOne &&
        SkirmishTrailType <= (int)APIShared.GameModes.GameTrailType.SandsEight;
}

internal static class Enums
{
    internal enum eGameTypeModes
    {
        GAMETYPE_CAMPAIGN = 0,
        GAMETYPE_BUILDER = 1,
        GAMETYPE_MAP = 2,
        GAMETYPE_MULTIPLAYER = 3,
        GAMETYPE_TUTORIAL = 4,
    }

    internal enum eSkirmishGameMode
    {
        SKIRMISH_GAME_NOT_SKIRMISH = -1,
        SKIRMISH_GAME_CUSTOM = 0,
        SKIRMISH_GAME_TRAIL = 1,
        SKIRMISH_GAME_CUSTOM_TRAIL = 2,
        SKIRMISH_GAME_TEST_MISSION = 3,
    }

    internal enum GameModes
    {
        BUILD = 0,
        ECO = 1,
        SIEGE = 2,
        INVASION = 3,
        MAP_EDITOR = 10,
    }
}

public sealed class Platform_Multiplayer
{
    public static Platform_Multiplayer instance = new Platform_Multiplayer();
    public static Platform_Multiplayer Instance => instance;
    public static bool MPGameActive;

    public MPLobby activeLobby;
    public List<MPGameMember> gameMembers;
    public bool IsHost;

    public struct TestSteamId
    {
        public ulong m_SteamID;
    }

    public sealed class MPLobby
    {
        public TestSteamId id;
        public List<MPLobbyMember> members;
    }

    public sealed class MPLobbyMember
    {
        public bool SkirmishMember;
    }

    public sealed class MPGameMember
    {
        public bool skirmishAI;
        public ulong steamID;
    }
}
#pragma warning restore 0649

namespace SHCDESE.API
{
    public sealed class GamePlayerManagerAPI
    {
        // Same value as the installed Script Extender API (SHCDESE.dll).
        public const int MAX_PLAYERS = 8;
        public static GamePlayerManagerAPI Instance { get; } = new GamePlayerManagerAPI();
        public bool MapEditor { get; set; }
        public bool IsInMapEditor() => MapEditor;
    }
}

namespace SHCDESE.EventAPI.MapLoader
{
    internal sealed class MapStartEventArgs
    {
        public EventHookPhase Phase { get; set; }
        public byte bMultiplayerSave { get; set; }
        public int CampaignMapId { get; set; }
    }

    internal sealed class MapLoadEventArgs
    {
        public uint CampaignMapID { get; set; }
        public byte bMultiplayerSave { get; set; }
        public int TrailType { get; set; }
    }

    internal sealed class LoadSaveGameEventArgs
    {
        public LoadSaveGameEventArgs(bool loadingEditorMap) => LoadingEditorMap = loadingEditorMap;
        public EventHookPhase Phase { get; set; }
        public long ReturnValue { get; set; }
        public string FileName { get; set; }
        public bool LoadingEditorMap { get; }
    }
}

namespace SHCDESE.BepInEx.Bootstrap
{
    public static class Plugin { public static SHCDESE.ViewModels.LobbyModSettingsBaseViewModel ModSettingsHubViewModel { get; } = new SHCDESE.ViewModels.LobbyModSettingsBaseViewModel(); }
}

namespace CrusaderDE
{
    public sealed class MainViewModel
    {
        private static readonly MainViewModel Value = new MainViewModel();
        public static bool viewModelLoaded;
        public static int InstanceReadCount { get; private set; }
        public bool IsMapEditorMode { get; set; }

        public static MainViewModel Instance
        {
            get
            {
                InstanceReadCount++;
                if (!viewModelLoaded)
                    throw new InvalidOperationException("MainViewModel is not loaded.");
                return Value;
            }
        }

        public static void Reset()
        {
            viewModelLoaded = false;
            InstanceReadCount = 0;
            Value.IsMapEditorMode = false;
        }
    }

    public sealed class Translate
    {
        public static Translate Instance { get; } = new Translate();
        public Dictionary<string, string> GameTexts { get; } = new Dictionary<string, string>();
    }
}

namespace Shared
{
    internal static class DebugLogHelper
    {
        public static bool DiagnosticsEnabled => false;
        public static void LogDebug(BepInEx.Logging.ManualLogSource log, string text) { }
        public static void LogDebug(BepInEx.Logging.ManualLogSource log, Func<string> text) { }
        public static void LogInfo(BepInEx.Logging.ManualLogSource log, string text) { }
        public static void LogWarning(BepInEx.Logging.ManualLogSource log, string text) { }
        public static void LogError(BepInEx.Logging.ManualLogSource log, string text) { }
    }
}

namespace APIShared.Internal
{
    // API logging boundary double; the APIShared tests exercise its real logger.
    internal static class DebugLogHelper
    {
        public static void LogDebug(BepInEx.Logging.ManualLogSource log, string text) { }
        public static void LogDebug(BepInEx.Logging.ManualLogSource log, Func<string> text) { }
        public static void LogInfo(BepInEx.Logging.ManualLogSource log, string text) { }
        public static void LogWarning(BepInEx.Logging.ManualLogSource log, string text) { }
        public static void LogError(BepInEx.Logging.ManualLogSource log, string text) { }
    }
}

namespace APIShared
{
    // API logging boundary double (APIShared's single logging entry point); its real logger is tested in APIShared.
    internal static class NativeApiLog
    {
        public static void Debug(BepInEx.Logging.ManualLogSource log, string message) { }
        public static void Info(BepInEx.Logging.ManualLogSource log, string message) { }
        public static void Warning(BepInEx.Logging.ManualLogSource log, string message) { }
        public static void Error(BepInEx.Logging.ManualLogSource log, string message) { }
    }
}

internal sealed class BuildPreviewPresetProbe : PresetLobbyModSettingsViewModel
{
    private bool enableImprovedBuildPreview=true;
    private bool enablePitchMoatLines=true;
    [PresetLocal]
    public bool EnableImprovedBuildPreview
    {
        get=>enableImprovedBuildPreview;
        set
        {
            if(!CanMutateSetting(nameof(EnableImprovedBuildPreview)) || enableImprovedBuildPreview==value) return;
            enableImprovedBuildPreview=value;
            OnPropertyChanged(nameof(EnableImprovedBuildPreview));
        }
    }
    [PresetLocal]
    public bool EnablePitchMoatLines
    {
        get => enablePitchMoatLines;
        set
        {
            if (!CanMutateSetting(nameof(EnablePitchMoatLines)) || enablePitchMoatLines == value) return;
            enablePitchMoatLines = value;
            OnPropertyChanged(nameof(EnablePitchMoatLines));
        }
    }
}
