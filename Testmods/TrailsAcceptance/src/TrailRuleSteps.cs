using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using CrusaderDE;
using APIShared.ModSettings;

namespace InGameTestFramework
{
    internal static partial class TrailRoundTripSteps
    {
        private static IEnumerable<Wait> Existing(Step step)
        {
            string root = step.Args.Length == 3
                ? Path.GetFullPath(Path.Combine(BepInEx.Paths.GameRootPath, "..", "..", "workshop", "content", "3024040", step.Arg(2), step.Arg(0)))
                : Path.Combine(ConfigSettings.GetUserCustomTrailsPath(), step.Arg(0));
            int mission = int.Parse(step.Arg(1));
            string path = Path.Combine(root, "CoopMissions", "Assets", mission.ToString("00"), "mission.trail");
            string json = Path.Combine(root, "CoopMissions", mission.ToString("00") + ".coopmission.json");
            var map = (Dictionary<string, object>)ReadJsonObject(json)["map"];
            if (Equals(map["source"], "builtIn")) path = null;
            else Runner.Require(File.Exists(path), "Expected original mission " + path);
            foreach (var wait in StartExportedCoop(MainViewModel.Instance, root, path, mission, true)) yield return wait;
        }

        private static object Hunters => Chainloader.PluginInfos["ImprovedHunters_Serp"].Instance.GetType()
            .GetField("persistentSettings", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

        private static int Meat => Convert.ToInt32(Hunters.GetType().GetProperty("ChickenMeat").GetValue(Hunters));

        private static void VerifyLoadedSettings(string path, bool checkGold = false)
        {
            var mods = (Dictionary<string, object>)ReadJsonObject(path)["mods"];
            bool hunters = !checkGold && mods.ContainsKey("ImprovedHunters_Serp");
            string mod = hunters ? "ImprovedHunters_Serp" : "StartConditions_Serp";
            string name = hunters ? "ChickenMeat" : "SetStartGoldHuman";
            var values = (Dictionary<string, object>)((Dictionary<string, object>)mods[mod])["overrides"];
            var plugin = Chainloader.PluginInfos[mod].Instance;
            object model = hunters ? Hunters : plugin.GetType().GetProperty("Settings").GetValue(plugin);
            int actual = Convert.ToInt32(model.GetType().GetProperty(name).GetValue(model));
            AcceptLog.Info("TRAIL_VALUE " + name + "=" + actual + " expected=" + values[name]);
            Runner.Require(actual == Convert.ToInt32(values[name]), "Wrong mission value: " + name);
        }

        // Copy only the input mission. No user folder is a save target.
        private static readonly Stack<Action> scanRestore = new Stack<Action>();
        private static IEnumerable<Wait> MakerCopy(Step step)
        {
            yield return new Until("initialized Trail Maker", () => FRONT_ManageTrail.Instance != null);
            var source = Environment.GetEnvironmentVariable("SHCDE_TRAIL_ACCEPTANCE_FIXTURE");
            Runner.Require(File.Exists(source), "Missing .trail source");
            makerRoot = Path.Combine(Path.GetTempPath(), "TM" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(makerRoot);
            foreach (var file in new[] {MissionFile, SettingsFile, LordsFile})
                File.Copy(Path.Combine(Path.GetDirectoryName(source), file), Path.Combine(makerRoot, file));
            InstallPathOverrides();
            RedirectScanPath(scanRestore, "TrailMakerPath", makerRoot, MapFileManager.Instance.RescanTrailMakerFolder);
            MapFileManager.Instance.RescanTrailMakerFolder();
            FRONT_ManageTrail.Show(false);
            FRONT_ManageTrail.Instance.ButtonClicked("1");
            CheckCopy();
            FRONT_ManageTrail.Instance.ButtonClicked("Load");
            yield return new Until("maker lobby", () => !MainViewModel.Instance.Show_ManageTrail &&
                MainViewModel.Instance.FRONTMultiplayer?.trailMakerMode == true);
            VerifyLoadedSettings(Path.Combine(makerRoot, SettingsFile));
        }

        private static void CheckCopy()
        {
            var header = MapFileManager.Instance.GetHeaderFromTrailMaker(Path.GetFileNameWithoutExtension(MissionFile));
            Runner.Require(makerRoot != null && SamePath(ReadPath(nameof(ConfigSettings.GetUserTrailMakerPath)), makerRoot)
                && header != null && SamePath(header.filePath, Path.Combine(makerRoot, MissionFile)), "Private path required");
            AcceptLog.Info("TRAIL_COPY " + makerRoot);
        }

        private static IEnumerable<Noesis.ComboBox> Rules()
        {
            foreach (var view in UnityEngine.Object.FindObjectsOfType<NoesisView>())
            {
                if (view?.Content == null) continue;
                var queue = new Queue<Noesis.DependencyObject>();
                queue.Enqueue(view.Content);
                while (queue.Count > 0)
                {
                    var node = queue.Dequeue();
                    if (node is Noesis.ComboBox box && TrailRule.GetKey(box)?.StartsWith("ImprovedHunters_Serp|") == true)
                        yield return box;
                    for (int i = 0; i < Noesis.VisualTreeHelper.GetChildrenCount(node); i++)
                        queue.Enqueue(Noesis.VisualTreeHelper.GetChild(node, i));
                }
            }
        }

        private static IEnumerable<Wait> Selectors(Step step)
        {
            var boxes = Rules().ToArray();
            AcceptLog.Info("TRAIL_BOXES total=" + boxes.Length + " visible=" + boxes.Count(b => b.IsVisible));
            Runner.Require(boxes.Length > 0, "Settings page missing");
            if (step.Arg(0) == "hidden")
            {
                Runner.Require(!boxes.Any(b => b.IsVisible), "Author rules leaked into Skirmish");
                yield break;
            }
            var byName = boxes.Where(b => b.IsVisible).ToDictionary(b => TrailRule.GetKey(b).Split('|')[1]);
            var all = byName["*"];
            var chicken = byName.Single(pair => pair.Key.Split(',').Contains("ChickenMeat")).Value;
            var host = byName["ImprovedTargetSelection"];
            var tip = (Noesis.ToolTip)Noesis.ToolTipService.GetToolTip(host);
            AcceptLog.Info("TRAIL_TIP " + tip.Content);
            Runner.Require(tip.Content.ToString().Contains("Aut"), "Missing rule help");
            if (step.Arg(0) == "player" || step.Arg(0) == "standard" || step.Arg(0) == "back")
            {
                bool back = step.Arg(0) == "back";
                bool player = step.Arg(0) == "player";
                if (back) Runner.Require(chicken.SelectedIndex != 2, "Lost rule after test");
                chicken.SelectedIndex = back ? 2 : player ? 1 : 0;
                yield return new Delay(350);
                int expected = back ? 37 : player ? 11 : 1;
                AcceptLog.Info("MAKER_PREVIEW " + step.Arg(0) + " actual=" + Meat + " expected=" + expected);
                Runner.Require(Meat == expected, "Unexpected test preview or return value");
                if (!back && !player)
                {
                    var model = (PresetLobbyModSettingsViewModel)Hunters;
                    model.System_SelectedSettingsSource = model.System_SettingsSources.Single(x => x.Kind == ModSettingsWorkingSourceKind.Personal);
                    model.System_LoadSettingsSourceCommand.Execute(null);
                    yield return new Delay(350);
                    AcceptLog.Info("MAKER_RESET standard=" + Meat + " selector=" + chicken.SelectedIndex);
                    Runner.Require(Meat == expected && chicken.SelectedIndex == 0,
                        "Personal reset changed a locked Standard value or its rule");
                }
                if (back)
                {
                    var path = makerRoot;
                    makerRoot = null;
                    while (scanRestore.Count > 0) scanRestore.Pop()();
                    Directory.Delete(path, true);
                }
                yield break;
            }
            if (step.Arg(0) == "help")
            {
                foreach (var box in new[]{ all, host })
                {
                    var help = ((Noesis.ToolTip)Noesis.ToolTipService.GetToolTip(box)).Content.ToString();
                    Runner.Require(help.Contains("Aut") && help.Contains("Host") && (help.Contains("Standard") || help.Contains("Default")), "Incomplete rule help");
                    var input = FatControler.instance.NGview;
                    var point = box.PointToScreen(new Noesis.Point(box.ActualWidth / 2, box.ActualHeight / 2));
                    input.MouseMove((int)point.X, (int)point.Y);
                    yield return new Delay(1600);
                    GameSteps.CaptureScreenshot(box == all ? "all" : "one");
                    yield return new Delay(500);
                    input.MouseMove(0, 0);
                    yield return new Delay(350);
                }
                yield break;
            }
            if (step.Arg(0) == "edit")
            {
                int value = Meat;
                all.SelectedIndex = 0;
                yield return NextFrame.Instance;
                Runner.Require(byName.Values.All(b => b.SelectedIndex == 0), "Default did not propagate");
                var group = Visible<Noesis.FrameworkElement>().First(e => TrailRule.GetInput(e) == TrailRule.GetKey(chicken));
                AcceptLog.Info("DEFAULT_VALUE " + Meat + " enabled=" + group.IsEnabled);
                Runner.Require(Meat == 1 && !group.IsEnabled, "Default preview or table lock failed");
                GameSteps.CaptureScreenshot("default");
                yield return new Delay(500);
                chicken.SelectedIndex = 2;
                host.SelectedIndex = 1;
                yield return NextFrame.Instance;
                Runner.Require(group.IsEnabled && Meat == value && value == 37, "Author value not restored");
                chicken.SelectedIndex = 1;
                yield return NextFrame.Instance;
                AcceptLog.Info("PLAYER_VALUE " + Meat + " enabled=" + group.IsEnabled);
                Runner.Require(!group.IsEnabled && Meat == 11, "Personal preview or lock failed");
                chicken.SelectedIndex = 2;
                Runner.Require(Meat == 37 && group.IsEnabled, "Lost author value after player preview");
                host.IsDropDownOpen = true;
            }
            else
            {
                Runner.Require(Meat == 23, "Saved value not restored: " + Meat);
                var rule = byName["ImprovedPathfinding"];
                var property = Hunters.GetType().GetProperty("ImprovedPathfinding");
                var standard = property.GetValue(Hunters);
                rule.SelectedIndex = 2;
                Runner.Require(Equals(standard, property.GetValue(Hunters)), "First author selection changed value");
                rule.SelectedIndex = 0;
            }
            Runner.Require(all.SelectedIndex == 3 && chicken.SelectedIndex == 2 && host.SelectedIndex == 1 &&
                byName["ImprovedPathfinding"].SelectedIndex == 0, "Unexpected mixed rules");
        }

        private static IEnumerable<Wait> SaveCopy(Step step)
        {
            var view = MainViewModel.Instance;
            var maker = FRONT_ManageTrail.Instance;
            view.FRONTMultiplayer.ButtonClicked("TMManage");
            yield return new Until("manage trail", () => view.Show_ManageTrail);
            maker.ButtonClicked("1");
            CheckCopy();
            maker.ButtonClicked("Save");
            yield return new Until("confirm overwrite", () => view.Show_HUD_ConfirmationMP);
            view.ButtonConfirmationCommand.Execute("1");
            yield return new Delay(600);
            string file = Path.Combine(makerRoot, SettingsFile);
            var mods = (Dictionary<string, object>)ReadJsonObject(file)["mods"];
            var entry = (Dictionary<string, object>)mods["ImprovedHunters_Serp"];
            AcceptLog.Info("TRAIL_SAVED " + Shared.DependencyFreeJson.Serialize(entry));
            var values = (Dictionary<string, object>)entry["overrides"];
            Runner.Require(values.Count == 10 && Convert.ToInt32(values["ChickenMeat"]) == 23 &&
                ((List<object>)entry["playerSettings"]).SequenceEqual(new object[]{"ImprovedTargetSelection"}), "Unexpected saved rules");
            var meat = Hunters.GetType().GetProperty("ChickenMeat");
            meat.SetValue(Hunters, Convert.ChangeType(11, meat.PropertyType));
            Runner.Require(Meat == 11, "Cannot establish distinct input before reload");
            if (!view.Show_ManageTrail) view.FRONTMultiplayer.ButtonClicked("TMManage");
            yield return new Until("manage saved mission", () => view.Show_ManageTrail);
            maker.ButtonClicked("1");
            CheckCopy();
            maker.ButtonClicked("Load");
            yield return new Until("reloaded maker lobby", () => !view.Show_ManageTrail && view.FRONTMultiplayer.trailMakerMode);
            VerifyLoadedSettings(file);
            var path = makerRoot;
            makerRoot = null;
            while (scanRestore.Count > 0) scanRestore.Pop()();
            Directory.Delete(path, true);
        }
    }
}
