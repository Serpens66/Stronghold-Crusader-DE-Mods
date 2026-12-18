using System;
using System.Collections.Generic;
using System.Linq;
using ExtendedData.Core;

internal static class DeferredSettingsTests
{
    internal static void Run()
    {
        var original = new ModSettingsDefinition();
        original.Mods["absentA"] = new ModSettingsEntry { PlayerSettings = new[] { "Speed" } };
        original.Mods["absentB"] = new ModSettingsEntry { Overrides = new() { ["Value"] = 42 } };
        var target = new ModSettingsDefinition();
        target.Mods["installed"] = new ModSettingsEntry { Overrides = new() { ["Enabled"] = true } };
        var prompt = new ExtendedData.MissingModSaveChoice();
        int saves = 0, cancels = 0;
        void Save(ExtendedData.MissingModSaveChoice.Choice[] choices)
        {
            saves++;
            ExtendedData.MissingModSaveChoice.Merge(target, original, choices);
        }
        prompt.Ask(original, true, true, Save, () => cancels++);
        Require(prompt.Entries.Length == 2 && prompt.Entries.All(x => x.Keep) && saves == 0, "Default to retain before confirmation");
        prompt.Entries[0].Keep = false;
        CrusaderDE.HUD_ConfirmationPopup.Cancel();
        Require(cancels == 1 && saves == 0 && original.Mods.Count == 2, "Cancel before write");
        prompt.Ask(original, true, false, Save, () => cancels++);
        prompt.Entries.Single(x => x.Name == "absentB").Keep = false;
        CrusaderDE.HUD_ConfirmationPopup.Accept();
        CrusaderDE.HUD_ConfirmationPopup.Accept();
        Require(saves == 1 && target.Mods.Count == 2 && target.Mods["absentA"].PlayerSettings.Single() == "Speed"
            && target.Mods.ContainsKey("installed") && original.Mods.Count == 2, "Keep selection, source and available mods");
        prompt.Ask(original, false, false, choices => Require(choices.Length == 0, "Opt out"), () => cancels++);
        CrusaderDE.HUD_ConfirmationPopup.Accept();
        var state = new ExtendedData.TrailRules();
        Require(state.Current("mod", "A") == TrailSettingMode.Fixed, "first use");
        state.Select("mod", new[] { "A", "B" }, TrailSettingMode.Player);
        var old = new ModSettingsDefinition();
        old.Mods["mod"] = new ModSettingsEntry { Overrides = new() { ["A"] = true, ["B"] = true } };
        state.Load(old, false);
        Require(state.Current("mod", "A") == TrailSettingMode.Fixed, "existing rule");
        Require(state.Current("mod", "C") == TrailSettingMode.ModDefault, "omitted rule");
        state.Select("mod", new[] { "A" }, TrailSettingMode.ModDefault);
        var restored = new ExtendedData.TrailRules();
        restored.Import(state.Export());
        restored.Load(old, false, "other");
        Require(restored.Current("mod", "B") == TrailSettingMode.Player && restored.Current("new", "C") == TrailSettingMode.Fixed, "isolated partial reset");
        restored.Load(null, true);
        Require(restored.Current("mod", "A") == TrailSettingMode.ModDefault && restored.Current("mod", "B") == TrailSettingMode.Player, "last manual choices");
        Require(old.Mods["mod"].Overrides.Count == 2, "original mutated");
    }
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
}

// Managed stand-ins for testing the actual production selection model without Noesis native UI.
namespace Noesis
{
    public enum Visibility { Visible, Collapsed }
    public sealed class ComboBoxItem : FrameworkElement
    {
        public static int Created;
        public ComboBoxItem() { Created++; }
        public object Content { get; set; }
        public bool IsEnabled { get; set; } = true;
        public FrameworkTemplate Template = new FrameworkTemplate();
    }
}
namespace SHCDESE.NoesisUtil { internal sealed class NamespaceMarker { } }
internal static class SerpLocalization { public static string Get(string key) => key; }
