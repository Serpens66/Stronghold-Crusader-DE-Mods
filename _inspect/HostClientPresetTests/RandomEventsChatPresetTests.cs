using APIShared.ModSettings;
using MessagePack;
using RandomEvents;
using SHCDESE.API;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

internal static class RandomEventsChatPresetTests
{
    internal static void Run()
    {
        GameNetworkAPI.ThrowOnRoleQuery = false;
        GameNetworkAPI.Networked = true;
        GameNetworkAPI.MultiplayerGame = true;
        GameNetworkAPI.LocalHost = true;
        string plugin = Path.Combine(Program.PresetFixtureInstallRoot, "RandomEvents.dll");
        TestSchedulePresets(plugin);
        var host = Prepare(plugin, "RandomEventsChatHost");
        Check(host.ShowEventChatMessages, "new settings must enable chat");
        Check(typeof(RandomEventsSettingsViewModel).GetProperty(nameof(host.ShowEventChatMessages))
            .GetCustomAttribute<PresetLocalAttribute>() != null, "chat must be a local preset property");
        host.ShowEventChatMessages = false;
        var restored = Prepare(plugin, "RandomEventsChatHost");
        Check(!restored.ShowEventChatMessages, "local chat preference did not survive persistence/restart");
        restored.System_LoadModDefaults();
        Check(restored.ShowEventChatMessages, "mod-default reset did not restore chat");

        // An old working snapshot has no chat property: preserve the production default.
        var legacy = Prepare(plugin, "RandomEventsChatLegacy");
        var legacySnapshot = legacy.System_CreateCurrentWorkingSnapshot();
        legacySnapshot.Remove(nameof(legacy.ShowEventChatMessages));
        legacy.System_ApplyWorkingSnapshot(legacySnapshot);
        Check(legacy.ShowEventChatMessages, "missing legacy value disabled chat");

        GameNetworkAPI.LocalHost = false;
        var client = Prepare(plugin, "RandomEventsChatClient");
        Check(client.CanEditClientSettings && !client.CanEditHostSettings, "client role gates are incorrect");
        int interval = client.IntervalMonths;
        client.ShowEventChatMessages = false;
        client.IntervalMonths = interval + 1;
        client.SeparateIntervals = true;
        client.PositiveIntervalMonths = 40;
        client.StartDelayMonths = 12;
        client.LimitAll = true;
        Check(!client.ShowEventChatMessages && client.IntervalMonths == interval,
            "client cannot edit local chat independently of protected host settings");
        Check(!client.SeparateIntervals && client.PositiveIntervalMonths == 6 && client.StartDelayMonths == 0 && !client.LimitAll,
            "client changed a host-owned scheduling setting");
        GameXAMLManagerAPI.Instance.ApplyNetworkSync(client, () =>
        {
            client.IncludeAIPlayers = true;
            client.SeparateIntervals = true;
            client.PositiveIntervalMonths = 8;
            client.NegativeIntervalMonths = 13;
            client.PositiveStartDelayMonths = 7;
            client.NegativeStartDelayMonths = 11;
            client.EventLimitModeIndex = (int)RandomEventLimitMode.Negative;
        });
        Check(!client.ShowEventChatMessages && client.IncludeAIPlayers,
            "incoming host settings overwrote the local chat preference");
        Check(client.SeparateIntervals && client.PositiveIntervalMonths == 8 && client.NegativeIntervalMonths == 13 &&
            client.PositiveStartDelayMonths == 7 && client.NegativeStartDelayMonths == 11 &&
            client.LimitNegative && !client.LimitAll && !client.LimitPositive, "client did not receive the host schedule and limit");
        client.ResetToDefaultCommand.Execute(null);
        Check(client.ShowEventChatMessages && client.IntervalMonths == interval,
            "client reset failed to restore chat or modified host settings");

        client.ShowEventChatMessages = false;
        client.System_EnterMissionPreset(new Dictionary<string, byte[]>
        {
            [nameof(client.IncludeAIPlayers)] = MessagePackSerializer.Serialize(false)
        }, "Legacy mission", false);
        Check(!client.ShowEventChatMessages, "host-only mission snapshot changed local chat");
        client.System_ExitMissionPreset();
        Check(!client.ShowEventChatMessages, "mission exit lost the personal chat preference");
        Check(!host.ShowEventChatMessages, "another player's reset changed the host preference");

        GameNetworkAPI.LocalHost = true;
        GameNetworkAPI.Networked = false;
        GameNetworkAPI.MultiplayerGame = false;
        Console.WriteLine("PASS: RandomEvents local chat default, persistence, reset, legacy snapshots and host/client independence.");
    }

    private static void TestSchedulePresets(string plugin)
    {
        var host = Prepare(plugin, "RandomEventsScheduleHost");
        Check(!host.SeparateIntervals && host.IntervalMonths == 6 && host.PositiveIntervalMonths == 6 &&
            host.NegativeIntervalMonths == 12 && !host.LimitAll && !host.LimitNegative && !host.LimitPositive,
            "schedule defaults switched existing play to new rules");
        Check(host.SharedIntervalVisibility == Noesis.Visibility.Visible &&
            host.SeparateIntervalsVisibility == Noesis.Visibility.Collapsed, "default must show the combined slider");
        host.IntervalMonths = 9;
        host.SeparateIntervals = true;
        host.PositiveIntervalMonthsValueText = "17";
        host.NegativeIntervalMonths = 38;
        host.StartDelayMonths = 12;
        host.PositiveStartDelayMonthsValueText = "7";
        host.NegativeStartDelayMonths = 94;
        host.LimitAll = true;
        host.LimitPositive = true;
        Check(host.LimitPositive && !host.LimitAll && !host.LimitNegative, "activating another checkbox did not clear the first");
        host.LimitPositive = false;
        Check(host.EventLimitModeIndex == 0, "unchecking the active checkbox did not clear the limit");
        host.LimitNegative = true;
        Check(host.SharedIntervalVisibility == Noesis.Visibility.Collapsed &&
            host.SeparateIntervalsVisibility == Noesis.Visibility.Visible, "split mode must show the two interval sliders");

        host.SeparateIntervals = false;
        var restored = Prepare(plugin, "RandomEventsScheduleHost");
        Check(!restored.SeparateIntervals && restored.IntervalMonths == 9 && restored.LimitNegative,
            "the combined interval and limit did not survive persistence");
        restored.SeparateIntervals = true;
        Check(restored.PositiveIntervalMonths == 17 && restored.NegativeIntervalMonths == 38 && restored.IntervalMonths == 9,
            "switching interval modes or restarting lost stored months");
        Check(restored.StartDelayMonths == 12 && restored.PositiveStartDelayMonths == 7 && restored.NegativeStartDelayMonths == 90,
            "start delays must clamp, persist and survive switching interval modes");

        var oldSnapshot = restored.System_CreateCurrentWorkingSnapshot();
        oldSnapshot.Remove(nameof(host.SeparateIntervals));
        oldSnapshot.Remove(nameof(host.PositiveIntervalMonths));
        oldSnapshot.Remove(nameof(host.NegativeIntervalMonths));
        oldSnapshot.Remove(nameof(host.EventLimitModeIndex));
        oldSnapshot.Remove(nameof(host.StartDelayMonths));
        oldSnapshot.Remove(nameof(host.PositiveStartDelayMonths));
        oldSnapshot.Remove(nameof(host.NegativeStartDelayMonths));
        restored.System_EnterMissionPreset(oldSnapshot, "Legacy save", false);
        Check(!restored.SeparateIntervals && restored.IntervalMonths == 9 && restored.PositiveIntervalMonths == 6 &&
            restored.NegativeIntervalMonths == 12 && restored.EventLimitModeIndex == 0,
            "legacy mission must keep its interval with the new properties defaulted");
        Check(restored.StartDelayMonths == 0 && restored.PositiveStartDelayMonths == 0 && restored.NegativeStartDelayMonths == 0,
            "legacy mission must use zero start delays");
        restored.System_ExitMissionPreset();
        Check(restored.SeparateIntervals && restored.LimitNegative && restored.PositiveIntervalMonths == 17,
            "leaving the old mission did not restore the current host settings");

        restored.System_ApplyWorkingSnapshot(oldSnapshot);
        Check(!restored.SeparateIntervals && restored.EventLimitModeIndex == 0 && restored.IntervalMonths == 9,
            "older preset must default missing properties and preserve the common interval");
        Check(restored.StartDelayMonths == 0 && restored.PositiveStartDelayMonths == 0 && restored.NegativeStartDelayMonths == 0,
            "older preset must use zero start delays");
        restored.StartDelayMonths = 3;
        restored.PositiveStartDelayMonths = 6;
        restored.NegativeStartDelayMonths = 9;
        restored.ResetToDefaultCommand.Execute(null);
        Check(!restored.SeparateIntervals && restored.IntervalMonths == 6 && restored.PositiveIntervalMonths == 6 &&
            restored.NegativeIntervalMonths == 12 && restored.EventLimitModeIndex == 0, "reset failed to restore schedule defaults");
        Check(restored.StartDelayMonths == 0 && restored.PositiveStartDelayMonths == 0 && restored.NegativeStartDelayMonths == 0,
            "reset failed to restore start-delay defaults");
    }

    private static RandomEventsSettingsViewModel Prepare(string plugin, string id)
    {
        var settings = new RandomEventsSettingsViewModel();
        settings.PreparePresets(null, plugin, id);
        settings.ActivatePresets();
        return settings;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("RandomEvents chat: " + message);
    }
}

namespace RandomEvents
{
    // Translation is a presentation boundary; use the real production settings/controller.
    internal static class SerpLocalization
    {
        internal static string Get(string key) => key;
    }
}
