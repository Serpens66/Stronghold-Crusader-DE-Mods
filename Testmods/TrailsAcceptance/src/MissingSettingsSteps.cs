using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CrusaderDE;
using SHCDESE.API.Components.Archive;

namespace InGameTestFramework
{
    internal static partial class TrailRoundTripSteps
    {
        private const string MissingA = "UiMissingA_Serp", MissingB = "UiMissingB_Serp";
        private const string MapEntry = "_SE_ModData_ExtendedData-MapModSettings.msgpack";

        private static IEnumerable<T> Visible<T>() where T : Noesis.FrameworkElement
        {
            foreach (var view in UnityEngine.Object.FindObjectsOfType<NoesisView>())
            {
                if (view?.Content == null) continue;
                var queue = new Queue<Noesis.DependencyObject>();
                queue.Enqueue(view.Content);
                while (queue.Count > 0)
                {
                    var node = queue.Dequeue();
                    if (node is T element && element.IsVisible) yield return element;
                    for (int i = 0; i < Noesis.VisualTreeHelper.GetChildrenCount(node); i++)
                        queue.Enqueue(Noesis.VisualTreeHelper.GetChild(node, i));
                }
            }
        }

        private static IEnumerable<Wait> MissingDialog(string mode, string label)
        {
            var view = MainViewModel.Instance;
            yield return new Delay(450);
            // Vanilla selects the first map before the user can choose another one.
            if (mode == "initial")
            {
                if (!GameSteps.ConfirmationVisible()) yield break;
                Runner.Require(view.ConfirmationMessage.Contains(MissingA), "Unexpected initial popup " + view.ConfirmationMessage);
                AcceptLog.Info("INITIAL_MAP_WARNING " + view.ConfirmationMessage);
                view.ButtonConfirmationCommand.Execute("-1");
                yield return new Delay(350);
                Runner.Require(!GameSteps.ConfirmationVisible(), "Initial map dialog still open");
                yield break;
            }
            if (mode == "none")
            {
                Runner.Require(!GameSteps.ConfirmationVisible(), "Unexpected popup for a map without missing mods");
                yield break;
            }
            AcceptLog.Info("MISSING_DIALOG " + label + " visible=" + GameSteps.ConfirmationVisible() +
                " message=" + view.ConfirmationMessage);
            GameSteps.CaptureScreenshot(label);
            yield return new Delay(500);
            Runner.Require(GameSteps.ConfirmationVisible() && view.ConfirmationMessage.Contains(MissingA) &&
                view.ConfirmationMessage.Contains(MissingB), "Missing warning for both unavailable mods");
            if (mode == "play")
                Runner.Require(Visible<Noesis.TextBlock>().Any(text => text.Text?.Contains(MissingA) == true &&
                    text.Text.Contains(MissingB)), "The active screen did not show the missing mods.");
            if (mode == "keep" || mode == "remove" || mode == "cancel")
            {
                var boxes = Visible<Noesis.CheckBox>().Where(box =>
                    Equals(box.Content, MissingA) || Equals(box.Content, MissingB)).ToArray();
                Runner.Require(boxes.Length == 2 && boxes.All(box => box.IsChecked == true),
                    "Expected two checked entries, visible=" + boxes.Length);
                if (mode == "remove")
                {
                    boxes.Single(box => Equals(box.Content, MissingB)).IsChecked = false;
                    yield return new Delay(250);
                    GameSteps.CaptureScreenshot(label + "-selection");
                    yield return new Delay(450);
                }
            }
            view.ButtonConfirmationCommand.Execute(mode == "cancel" ? "2" : label == "map-play" ? "-1" : "1");
            yield return new Delay(400);
        }

        private static void CheckEntries(Dictionary<string,object> document, string mode)
        {
            var mods = (Dictionary<string, object>)document["mods"];
            var a = (Dictionary<string, object>)mods[MissingA];
            Runner.Require(Convert.ToInt32(((Dictionary<string,object>)a["overrides"])["Count"]) == 73 &&
                ((List<object>)a["playerSettings"]).SequenceEqual(new object[]{"Level"}), "Saved data changed");
            Runner.Require(mods.ContainsKey(MissingB) == (mode == "keep"), "Unexpected removal result");
            if (mode == "keep")
                Runner.Require(Equals(((Dictionary<string,object>)((Dictionary<string,object>)mods[MissingB])["overrides"])["Active"], true), "Lost flag");
            AcceptLog.Info("MISSING_RESULT mode=" + mode + " preserved=A retainedB=" + mods.ContainsKey(MissingB));
        }

        private static IEnumerable<Wait> MissingSaveTrail(Step step)
        {
            var view = MainViewModel.Instance;
            var maker = FRONT_ManageTrail.Instance;
            string file = Path.Combine(makerRoot, SettingsFile);
            var prior = File.ReadAllBytes(file);
            string mission = Path.Combine(makerRoot, MissionFile);
            var priorMission = File.ReadAllBytes(mission);
            view.FRONTMultiplayer.ButtonClicked("TMManage");
            yield return new Until("manage trail", () => view.Show_ManageTrail);
            maker.ButtonClicked("1");
            CheckCopy();
            maker.ButtonClicked("Save");
            yield return new Until("confirm overwrite", () => view.Show_HUD_ConfirmationMP);
            view.ButtonConfirmationCommand.Execute("1");
            string mode = step.Arg(0);
            foreach (var wait in MissingDialog(mode, "trail-" + mode)) yield return wait;
            if (mode == "cancel")
                Runner.Require(File.ReadAllBytes(file).SequenceEqual(prior) &&
                    File.ReadAllBytes(mission).SequenceEqual(priorMission), "Cancel changed the mission");
            else
            {
                CheckEntries(ReadJsonObject(file), mode);
                VerifyLoadedSettings(file);
            }
            var path = makerRoot;
            makerRoot = null;
            while (scanRestore.Count > 0) scanRestore.Pop()();
            Directory.Delete(path, true);
        }

        private static IEnumerable<Wait> MapAuthorRules(Step step)
        {
            ExtendedRuntime(out object settings);
            settings.GetType().GetProperty("TrailPreferences").SetValue(settings, new[]{
                "2ImprovedHunters_Serp\u001fChickenMeat", "1ImprovedHunters_Serp\u001fImprovedTargetSelection",
                "0ImprovedHunters_Serp\u001fImprovedPathfinding" });
            yield break;
        }

        private static IEnumerable<Wait> SaveEditorCopy(Step step)
        {
            Runner.Require(FrameworkPlugin.LastContext?.IsEditor == true, "Ordinary editor session required");
            var view = MainViewModel.Instance;
            string mode = step.Arg(0);
            Runner.Require(new[]{"keep","remove","cancel","off","new","plain","replace","again","broken"}.Contains(mode), "Unknown map save mode");
            string name = "UiMap99" + mode;
            string file = Path.Combine(ConfigSettings.GetUserMapsPath(), name + ".map");
            Runner.Require(!File.Exists(file), "Target already exists: " + file);
            yield return new Until("ready to save map", () => Director.instance.SafeToSave());
            HUD_IngameMenu.SaveMapEditor(false);
            yield return new Until("map save dialog", () => view.Show_HUD_LoadSaveRequester);
            yield return new Delay(450);
            var box = Visible<Noesis.ComboBox>().Single(b => b.DataContext?.GetType().Name == "EditorModSettingsSaveOptionsViewModel");
            bool missing = mode != "new" && mode != "plain";
            AcceptLog.Info("MAP_OPTION initial=" + box.SelectedIndex + " entries=" + box.Items.Count + " meat=" + Meat);
            Runner.Require(box.SelectedIndex == (missing ? 0 : 1) && box.Items.Count == (missing ? 3 : 2),
                "Map dropdown did not reflect source archive");
            if (mode == "keep" || mode == "replace")
            {
                box.IsDropDownOpen = true;
                yield return new Delay(450);
                GameSteps.CaptureScreenshot("choices");
                yield return new Delay(500);
                box.IsDropDownOpen = false;
            }
            if (mode == "off") box.SelectedIndex = 2;
            if (mode == "replace") box.SelectedIndex = 1;
            if (mode == "new") box.SelectedIndex = 0;
            view.LoadSaveFileName = name;
            yield return new Delay(350);
            GameSteps.CaptureScreenshot("editor-" + mode);
            yield return new Delay(500);
            Runner.Require(view.LoadSaveFileName == name && !File.Exists(file), "Unexpected map target");
            view.HUDLoadSaveRequester.ButtonClicked(1, false);
            if (mode == "broken")
            {
                yield return new Delay(650);
                Runner.Require(GameSteps.ConfirmationVisible() && !File.Exists(file) &&
                    !string.IsNullOrEmpty(view.ConfirmationMessage), "Damaged settings were silently replaced");
                GameSteps.CaptureScreenshot("read-error");
                yield return new Delay(450);
                view.ButtonConfirmationCommand.Execute("-1");
                yield break;
            }
            if (missing)
                foreach (var wait in MissingDialog(mode == "replace" || mode == "again" ? "keep" : mode, "map-" + mode)) yield return wait;
            if (mode == "cancel")
            {
                Runner.Require(!File.Exists(file) && view.Show_HUD_LoadSaveRequester, "Cancel wrote a file or lost save dialog");
                view.HUDLoadSaveRequester.ButtonClicked(2, false);
                yield break;
            }
            yield return new Until("saved map file", () => File.Exists(file));
            Runner.Require(MapArchive.TryLoad(file, out var archive), "No map archive");
            using (archive)
            {
                var bytes = archive.TryReadBinaryFile(MapEntry, true);
                if (mode == "off" || mode == "plain")
                {
                    Runner.Require(bytes == null, "Map contains settings despite opt-out");
                    yield break;
                }
                Runner.Require(bytes?.Length > 0, "Settings missing in map");
                var doc = (Dictionary<string,object>)Shared.DependencyFreeJson.Parse(Encoding.UTF8.GetString(bytes));
                if (missing) CheckEntries(doc, mode == "replace" || mode == "again" ? "keep" : mode);
                if (mode == "keep" || mode == "again")
                {
                    string source = mode == "again" ? "UiMap99replace.map" : "UiMap99Seed.map";
                    Runner.Require(MapArchive.TryLoad(Path.Combine(ConfigSettings.GetUserMapsPath(), source), out var seed), "Seed");
                    using (seed) Runner.Require(bytes.SequenceEqual(seed.TryReadBinaryFile(MapEntry, true)), "Preserve changed original bytes");
                }
                var mods = (Dictionary<string,object>)doc["mods"];
                var entry = (Dictionary<string,object>)mods["ImprovedHunters_Serp"];
                var values = (Dictionary<string,object>)entry["overrides"];
                AcceptLog.Info("MAP_VALUES meat=" + values["ChickenMeat"] + " host=" + Shared.DependencyFreeJson.Serialize(entry["playerSettings"]));
                Runner.Require(Convert.ToInt32(values["ChickenMeat"]) == (mode == "keep" || mode == "remove" ? 37 : 23) && !values.ContainsKey("ImprovedPathfinding") &&
                    ((List<object>)entry["playerSettings"]).Contains("ImprovedTargetSelection"), "Wrong fixed, host or default rule");
            }
        }
    }
}
