using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using APIShared.ModSettings;
using CrusaderDE;

namespace UiAcceptance
{
    internal static partial class GameSteps
    {
        // The runner starts with the user's personal mod settings (for example CastlePlanner's castle spawn). This
        // presses every loaded mod's own "reset to default" command (ResetToDefaultCommand on its settings object,
        // found on the plugin instance or behind a static/instance "Settings" member), so a scenario starts from the
        // mods' defaults and then sets what it needs. Front end only; the run script restores the personal files.
        private static IEnumerable<Wait> ModSettingsDefaults(Step step)
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd, "settings change only outside missions");
            var skip = new HashSet<string>(step.Args ?? new string[0]);
            var reset = new List<string>();
            var without = new List<string>();
            foreach (var info in BepInEx.Bootstrap.Chainloader.PluginInfos.Values.OrderBy(i => i.Metadata.GUID, StringComparer.Ordinal))
            {
                // A destroyed plugin component compares equal to null in Unity but its settings object lives on.
                if (ReferenceEquals(info.Instance, null) || skip.Contains(info.Metadata.GUID)) continue;
                object settings = FindResettable(info.Instance);
                if (settings == null) { without.Add(info.Metadata.GUID); continue; }
                object command = settings.GetType().GetProperty("ResetToDefaultCommand").GetValue(settings, null);
                MethodInfo execute = command?.GetType().GetMethod("Execute", new[] { typeof(object) });
                Runner.Require(execute != null, info.Metadata.GUID + " has no executable ResetToDefaultCommand");
                execute.Invoke(command, new object[] { null });
                reset.Add(info.Metadata.GUID);
            }
            AcceptLog.Info("SETTINGS_DEFAULTS reset=[" + string.Join(",", reset) + "] without=[" + string.Join(",", without) + "]");
            Runner.Require(reset.Count > 0, "no mod settings were reset");
            yield break;
        }

        private const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        // Save a new personal preset, then load it after a process restart from a known opposite value.
        private static IEnumerable<Wait> ActivationPreset(Step step)
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd, "presets require the front end");
            string guid = step.Arg(0), action = step.Arg(1), name = step.Arg(2);
            Runner.Require(action == "save" || action == "load", "expected save or load");
            Runner.Require(!string.IsNullOrWhiteSpace(name), "missing test preset name");
            Runner.Require(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(guid, out var info), "missing " + guid);
            var model = FindResettable(info.Instance) as PresetLobbyModSettingsViewModel;
            Runner.Require(model != null, "no preset model for " + guid);
            PropertyInfo enabled = model.GetType().GetProperty("EnableMod");
            Runner.Require(enabled?.PropertyType == typeof(bool) && enabled.CanWrite, "no activation switch for " + guid);
            Runner.Require((bool)enabled.GetValue(model, null), guid + " should be enabled after reset");
            if (action == "save")
            {
                enabled.SetValue(model, false, null);
                model.System_OpenPresetSaveCommand.Execute(null);
                Runner.Require(model.System_SelectedPresetSaveTarget?.IsNew == true, "refusing to overwrite a preset");
                model.System_PresetSaveName = name;
                var row = model.System_PresetSaveSettings.SingleOrDefault(r => r.PropertyName == enabled.Name);
                Runner.Require(row != null, guid + " missing activation row");
                row.SelectedModeIndex = (int)PublishedPresetValueMode.Fixed;
                Runner.Require(model.System_CanConfirmPresetSave, "cannot save " + guid);
                model.System_ConfirmPresetSaveCommand.Execute(null);
            }
            model.System_OpenPresetLoadCommand.Execute(null);
            var entry = model.System_PresetLoadEntries.SingleOrDefault(e => e.CanDelete && e.Name == name);
            Runner.Require(entry != null, guid + " missing personal preset " + name);
            if (action == "load")
            {
                model.System_SelectedPresetLoadEntry = entry;
                model.System_ConfirmPresetLoadCommand.Execute(null);
            }
            else model.System_CancelPresetLoadCommand.Execute(null);
            Runner.Require(!(bool)enabled.GetValue(model, null), guid + " activation did not change");
            AcceptLog.Info("ACTIVATION_PRESET " + action + " " + guid + " " + entry.StableId);
            yield break;
        }

        // The registered XAML catalog is stable across tab transitions. Never walk a retiring Noesis tree.
        private static Noesis.CheckBox FindWeaponSetting(object entry)
        {
            foreach (var view in UnityEngine.Object.FindObjectsOfType<NoesisView>())
            {
                if (view == null || view.Content == null) continue;
                var nodes = new Queue<Noesis.DependencyObject>();
                nodes.Enqueue(view.Content);
                while (nodes.Count > 0)
                {
                    var node = nodes.Dequeue();
                    if (node is Noesis.CheckBox box && box.IsVisible && box.IsEnabled &&
                        ReferenceEquals(box.DataContext, entry)) return box;
                    for (int i = 0; i < Noesis.VisualTreeHelper.GetChildrenCount(node); ++i)
                        nodes.Enqueue(Noesis.VisualTreeHelper.GetChild(node, i));
                }
            }
            return null;
        }

        private static IEnumerable<Wait> SearchCatalog(Step step)
        {
            string guid = step.Arg(0);
            var tab = SHCDESE.BepInEx.Bootstrap.Plugin.ModSettingsHubViewModel.SelectedTab;
            Runner.Require(tab != null && tab.Name == guid, "wrong selected tab for " + guid);
            var model = FindResettable(tab.Plugin) as PresetLobbyModSettingsViewModel;
            Runner.Require(model != null, "missing settings model for " + guid);
            var entries = model.System_GetModSettingsSearchEntries(null).Where(e => !e.IsSection).ToArray();
            Runner.Require(entries.Length > 0 && entries.All(e => !string.IsNullOrWhiteSpace(e.Key)), "empty search catalog or key");
            Runner.Require(entries.Select(e => e.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == entries.Length,
                "duplicate search key in " + guid);
            var hit = entries.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.ToolTip) && !string.IsNullOrWhiteSpace(e.Title));
            object row = null;
            PropertyInfo weapons = null;
            bool original = false;
            if (guid == "UnitCosts_Serp")
            {
                hit = entries.First(e => e.Key.EndsWith(".NoWeapons", StringComparison.Ordinal));
                var rows = (System.Collections.IEnumerable)model.GetType().GetProperty("CostEntries").GetValue(model, null);
                row = rows.Cast<object>().Single(r => (string)r.GetType().GetProperty("NoWeaponsSearchKey").GetValue(r, null) == hit.Key);
                weapons = row.GetType().GetProperty("NoWeapons");
                original = (bool)weapons.GetValue(row, null);
            }
            Runner.Require(hit != null, "missing search result with tooltip for " + guid);
            Runner.Require(!ModSettingsSearch.HasMatches(model, "UiAcceptanceNonexistent925817", true, null), "unexpected search match");
            Runner.Require(ModSettingsSearch.HasMatches(model, hit.Title, false, null), "title not found");
            Runner.Require(ModSettingsSearch.HasMatches(model, hit.ToolTip, true, null), "tooltip not found");
            try
            {
                Runner.Require(model.System_ApplyModSettingsSearchTarget(hit.Key, hit.Title), "navigation rejected");
                yield return new Delay(350);
                Runner.Require(model.System_ModSettingsSearchHasActiveFilter &&
                    ModSettingsSearch.HasMatches(model, model.System_ModSettingsSearchText, false, model.System_ModSettingsSearchExactKey),
                    "lost search target " + hit.Key);
                if (row != null)
                {
                    Noesis.CheckBox box = null;
                    yield return new Until("filtered equipment checkbox", () => (box = FindWeaponSetting(row)) != null);
                    Runner.Require(box.IsChecked == original, "unexpected initial checkbox");
                    box.IsChecked = !original;
                    yield return new Delay(300);
                    Runner.Require((bool)weapons.GetValue(row, null) != original, "filtered edit did not reach settings");
                    model.System_ClearModSettingsSearchCommand.Execute(null);
                    yield return new Delay(350);
                    var normal = FindWeaponSetting(row);
                    Runner.Require(!model.System_ModSettingsSearchHasActiveFilter && normal != null &&
                        normal.IsChecked == !original && (bool)weapons.GetValue(row, null) != original, "edit lost after clearing filter");
                    weapons.SetValue(row, original, null);
                    yield return new Delay(200);
                    Runner.Require(normal.IsChecked == original, "checkbox not restored");
                    AcceptLog.Info("SEARCH_EDIT key=" + hit.Key + " restored=" + original);
                }
                AcceptLog.Info("SEARCH_CATALOG " + guid + " count=" + entries.Length + " key=" + hit.Key + " title=" + hit.Title);
            }
            finally
            {
                if (weapons != null && (bool)weapons.GetValue(row, null) != original)
                    weapons.SetValue(row, original, null);
                model.System_ClearModSettingsSearchCommand.Execute(null);
            }
            Runner.Require(!model.System_ModSettingsSearchHasActiveFilter, "filter retained on " + guid);
        }

        // Check the rows actually used by the table, not just the list of known players.
        private static IEnumerable<Wait> OverviewRows(Step step)
        {
            Type runtime = FindType("Spectator.LordOverview.OverviewRuntime")
                ?? throw new StepFailure("Lord overview unavailable");
            object Field(string name) => Read(runtime, null, name, BindingFlags.Static);
            void Command(string name)
            {
                MethodInfo method = runtime.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic);
                Runner.Require(method != null, "missing overview command " + name);
                method.Invoke(null, null);
            }
            if (step.Arg(0) == "settings")
            {
                Command("OpenOverview");
                yield return new Until("visible overview panel", () => (Field("panel") as Noesis.FrameworkElement)?.IsVisible == true);
                yield return new Delay(350);
                Command("OpenSettingsMenu");
                yield return new Until("visible overview settings", () =>
                    (Field("settingsWindow") as Noesis.FrameworkElement)?.IsVisible == true);
                yield break;
            }
            if (step.Arg(0) == "close")
            {
                Command("Close");
                Runner.Require((int)Field("shown") == 0, "overview did not close");
                yield break;
            }
            string columns = step.Arg(0);
            string expected = step.Arg(1);
            long session = (long)Field("session");
            Runner.Require(session > 0, "no overview session");
            Command("OpenOverview");
            string actual = null, roster = null, previous = null;
            yield return new Until("visible overview with " + columns + " and players " + expected, () =>
            {
                if ((int)Field("shown") == 0 || (long)Field("lastSampleSession") != session) return false;
                var metrics = Field("realizedColumns") as Array;
                if (metrics == null) return false;
                actual = string.Join(",", metrics.Cast<object>());
                var rows = ((System.Collections.IEnumerable)Field("orderedRows")).Cast<object>();
                roster = string.Join(",", rows.Select(row =>
                {
                    int id = (int)Read(row.GetType(), row, "Player", BindingFlags.Instance);
                    bool alive = (bool)Read(row.GetType(), row, "Alive", BindingFlags.Instance);
                    return id.ToString(System.Globalization.CultureInfo.InvariantCulture) + (alive ? "" : "-");
                }).OrderBy(id => id, StringComparer.Ordinal));
                if (previous != actual + ":" + roster)
                {
                    previous = actual + ":" + roster;
                    AcceptLog.Info("OVERVIEW_SAMPLE session=" + session + " " + previous);
                }
                return actual == columns && roster == expected;
            });
            yield return new Delay(850);
            var panel = Field("panel") as Noesis.FrameworkElement;
            Runner.Require(panel?.IsVisible == true && panel.ActualWidth > 0 && panel.ActualHeight > 0 &&
                (long)Field("session") == session, "overview not visible after layout");
            AcceptLog.Info("OVERVIEW_ROWS session=" + session + " columns=" + actual + " players=" + roster);
        }

        private static object FindResettable(object plugin)
        {
            if (HasReset(plugin)) return plugin;
            foreach (object value in Members(plugin.GetType(), plugin))
            {
                if (HasReset(value)) return value;
                if (value == null) continue;
                foreach (object inner in Members(value.GetType(), value).Where(v => v != null))
                    if (HasReset(inner)) return inner;
            }
            return null;
        }

        // Values of members named Settings, processRoot or persistentSettings (the conventions of the workspace mods).
        private static IEnumerable<object> Members(Type type, object instance)
        {
            foreach (string name in new[] { "Settings", "processRoot", "persistentSettings" })
            {
                PropertyInfo property = type.GetProperty(name, AnyMember);
                if (property != null && property.GetIndexParameters().Length == 0)
                    yield return property.GetGetMethod(true).IsStatic ? property.GetValue(null, null) : property.GetValue(instance, null);
                FieldInfo field = type.GetField(name, AnyMember);
                if (field != null) yield return field.IsStatic ? field.GetValue(null) : field.GetValue(instance);
            }
        }

        private static bool HasReset(object value) => value != null && value.GetType().GetProperty("ResetToDefaultCommand") != null;
    }
}
