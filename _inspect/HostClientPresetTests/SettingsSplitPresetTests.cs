using APIShared.ModSettings;
using MessagePack;
using Shared;
using SHCDESE.API;
using Spectator;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Localization is a presentation boundary; persistence exercises the real setters/controller.
internal static class SerpLocalization
{
    internal const string ResetToDefault = "Common.ResetToDefault", ResetToDefaultHelp = "Common.ResetToDefaultHelp";
    internal static string Get(string key) => key;
}

internal static class SettingsSplitPresetTests
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static readonly string[] SpectatorOptions = { "EnableTestTools" };

    private static T Prepare<T>(string file, string id) where T : PresetLobbyModSettingsViewModel, new()
    {
        var model = new T();
        model.PreparePresets(null, file, id);
        model.ActivatePresets();
        return model;
    }
    private static bool Get(object model, string name) => (bool)model.GetType().GetProperty(name).GetValue(model, null);
    private static void Set(object model, string name, bool value) => model.GetType().GetProperty(name).SetValue(model, value, null);
    private static void Role(bool host)
    {
        GameNetworkAPI.LocalHost = host;
        GameNetworkAPI.Networked = true;
        GameNetworkAPI.MultiplayerGame = true;
    }
    // Saves the non-default value of every option and checks preset, restart, reset and old snapshots.
    private static void RoundTrip<T>(string root, string id, string[] options, bool defaultValue = true) where T : PresetLobbyModSettingsViewModel, new()
    {
        Role(true);
        string file = Path.Combine(root, id + ".dll");
        T vm = Prepare<T>(file, id);
        foreach (string name in options) Check(Get(vm, name) == defaultValue, id + " default " + defaultValue + ": " + name);
        foreach (string name in options) Set(vm, name, !defaultValue);
        var saved = vm.System_CreateCurrentWorkingSnapshot();
        var selection = options.Select(name => new PresetSaveSelection { PropertyName = name, Mode = PublishedPresetValueMode.Fixed }).ToArray();
        vm.System_SavePersonalPreset("split-values", "Split values", "", selection, false);
        foreach (string name in options) Set(vm, name, defaultValue);
        var preset = vm.System_TestPublishedPresets.Single(item => item.Id == "split-values");
        vm.System_TestLoadPreset(preset.StableId);
        foreach (string name in options) Check(Get(vm, name) != defaultValue, id + " named preset retains non-default: " + name);
        T restart = Prepare<T>(file, id);
        foreach (string name in options) Check(Get(restart, name) != defaultValue, id + " restart retains non-default: " + name);
        restart.System_LoadModDefaults();
        foreach (string name in options) Check(Get(restart, name) == defaultValue, id + " reset to default: " + name);

        var legacy = new Dictionary<string, byte[]>(saved);
        foreach (string name in options) legacy.Remove(name);
        T oldPreset = Prepare<T>(Path.Combine(root, id + "-old.dll"), id + "-old");
        oldPreset.System_ApplyWorkingSnapshot(legacy);
        foreach (string name in options) Check(Get(oldPreset, name) == defaultValue, id + " missing old key uses default: " + name);
    }
    public static int Main()
    {
        try
        {
            string root = TestWorkDirectory.New("SettingsSplitPresets");
            Program.PresetFixtureInstallRoot = Path.Combine(root, "installation");
            Directory.CreateDirectory(Program.PresetFixtureInstallRoot);
            PersonalSettingsPaths.TestDocumentsDirectory = _ => Path.Combine(root, "documents");
            RoundTrip<SpectatorViewModel>(Program.PresetFixtureInstallRoot, "ViewsSplit",
                new[] { "EnableStatistics", "EnableSpectatorPerspective", "EnableClientFeatures" });
            RoundTrip<SpectatorViewModel>(Program.PresetFixtureInstallRoot, "SpectatorSplit", SpectatorOptions, false);

            Role(true);
            var vm = Prepare<SpectatorViewModel>(Path.Combine(root, "roles.dll"), "SplitRoles");
            vm.EnableStatistics = false;
            vm.HostSettingsEnabled = false;
            Check(vm.Activation.Perspective && !vm.Activation.Defeat, "host switch keeps local perspective active");
            vm.HostSettingsEnabled = true;
            vm.ClientSettingsEnabled = false;
            Check(!vm.EnableStatistics && !vm.Activation.Perspective && vm.Activation.Defeat,
                "main switches retain suboptions and do not suppress the opposite category");
            Role(false); vm.System_RefreshSettingsAccess();
            vm.EnableEliminatedPlayersBecomeSpectators = false;
            Check(vm.EnableEliminatedPlayersBecomeSpectators, "client cannot change promotion");
            vm.EnableStatistics = true;
            vm.EnableSpectatorPerspective = false;
            Check(vm.EnableStatistics && !vm.EnableSpectatorPerspective, "client can edit both local options");
            GameXAMLManagerAPI.Instance.ApplyNetworkSync(vm, () => {
                vm.EnableMod = false;
                vm.EnableEliminatedPlayersBecomeSpectators = false;
            });
            Check(!vm.EnableMod && !vm.EnableEliminatedPlayersBecomeSpectators && vm.EnableStatistics &&
                !vm.EnableSpectatorPerspective, "authoritative update never replaces local preferences");

            // Spectator's host options are mission-independent. Exercise mission locks
            // with the shared fixture's mission-scoped host value instead.
            Role(true);
            var mixed = Prepare<MixedViewModel>(Path.Combine(root, "trail.dll"), "SplitTrail");
            mixed.System_EnterMissionPreset(new Dictionary<string, byte[]> {
                { nameof(mixed.HostValue), MessagePackSerializer.Serialize(47) }
            }, "Trail", false);
            Check(mixed.HostValue == 47, "read-only Trail applied");
            mixed.HostValue = 48;
            Check(mixed.HostValue == 47, "read-only Trail rejects host mission setter commands");
            mixed.LocalValue = 307;
            Check(mixed.LocalValue == 307, "read-only Trail keeps personal Local options editable");
            mixed.System_ExitMissionPreset();

            Role(true);
            var spectator = Prepare<SpectatorViewModel>(Path.Combine(root, "spectator-roles.dll"), "SpectatorRoles");
            Role(false); spectator.System_RefreshSettingsAccess();
            // Promotion is host-only; statistics, views and tools are local (Spectator 0.1.0).
            spectator.EnableEliminatedPlayersBecomeSpectators = false;
            Check(spectator.EnableEliminatedPlayersBecomeSpectators, "Spectator setter cannot bypass host authority");
            spectator.EnableClientFeatures = false;
            spectator.EnableTestTools = false;
            Check(spectator.Activation.Defeat && !spectator.Activation.Statistics && !spectator.Activation.TestTools,
                "host promotion survives the local opt-out, which gates local views and tools");
            Console.WriteLine("PASS: " + checks + " real consumer preset, defaults, persistence and role checks. Fixture: " + root);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
