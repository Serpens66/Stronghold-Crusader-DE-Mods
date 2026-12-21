using System;
using System.IO;
using Path = System.IO.Path;
using SHCDESE.Interop;
using System.Reflection;
using System.Collections.Generic;
using APIShared;
using APIShared.Automation;
using APIShared.Presentation;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using Noesis;
using SHCDESE.API;

namespace HudOverlayTest
{
    [BepInPlugin(Id, "HUD Overlay Test", "0.1.0")]
    [BepInDependency("000shcdese", "2.14.4")]
    [BepInDependency("APIShared_Serp", "0.101.0")]
    [BepInDependency("BugfixesAndQoL_Serp", "1.0.272")]
    [BepInDependency("Spectator_Serp", "0.2.13")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private const string Id = "HudOverlayTest_Serp";
        private const string Groups = "BugfixesAndQoL.ControlGroupOverlay, BugfixesAndQoL";
        private const string Stats = "Spectator.LordOverview.OverviewRuntime, Spectator";
        private static ManualLogSource log;
        private static string screenshot;

        private void Awake()
        {
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Id + ".run");
            if (!File.Exists(request)) return;
            var lines = File.ReadAllLines(request);
            if (lines.Length < 2 || lines[1] != "hud-stack" || !Guid.TryParseExact(lines[0], "N", out var runId)) return;
            log = Logger;
            screenshot = Path.Combine(Path.GetTempPath(), "hud-" + lines[0] + ".png");
            var api = ApiShared.ForMod(Id);
            api.WhenReady(_ => api.Ui.TryPost(() => {
                File.Delete(request);
                api.Automation.Start(runId, new[] { new AutomationStep("hud-stack", TimeSpan.FromSeconds(110), Test) },
                    log, result => log.LogInfo(result.Status + " " + result.Detail), quitWhenDone: true);
            }));
        }

        private static T Read<T>(string type, string field) => (T)Type.GetType(type, true)
            .GetField(field, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

        private static int Digits()
        {
            var numbers = Read<object>(Groups, "numbers");
            var surface = (UnityEngine.MeshRenderer)numbers.GetType().GetField("surface",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(numbers);
            return surface == null || !surface.enabled ? 0 :
                surface.GetComponent<UnityEngine.MeshFilter>().sharedMesh.vertexCount / 4;
        }

        private static void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException(detail);
            log.LogInfo("HUD PASS " + detail);
        }

        private static void Click(Button button)
        {
            Check(button?.IsVisible == true && button.IsHitTestVisible && button.IsEnabled, "button available");
            var p = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            int x = (int)p.X, y = (int)p.Y;
            log.LogInfo("HUD click " + x + "," + y);
            var view = FatControler.instance.NGview;
            view.MouseMove(x, y);
            try { view.MouseButtonDown(x, y, MouseButton.Left); }
            finally { view.MouseButtonUp(x, y, MouseButton.Left); }
        }

        private static IEnumerable<AutomationWait> Test(AutomationRun run)
        {
            var opponent = new SkirmishAiSlot(AILords.SK_RAT) { Placement = new SkirmishSlotPlacement(1, 2) };
            var options = new SkirmishStartOptions("4spielerkarte.map", new[] { opponent })
                { Human = new SkirmishSlotPlacement(0, 1), GameSpeed = 40, AutosaveMinutes = 0 };
            foreach (var wait in run.StartSkirmish(options)) yield return wait;
            yield return run.WaitForPlayState(run.CurrentMission);
            if (MainViewModel.Instance.Show_HUD_Briefing) MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("active mission", () => !MainViewModel.Instance.Show_HUD_Briefing && Director.instance.SimRunning);
            foreach (var wait in run.SetPause(run.CurrentMission, false)) yield return wait;
            yield return run.WaitForTicks(run.CurrentMission, 24);
            var main = MainViewModel.Instance;
            var units = run.InSimulation(run.CurrentMission, () => {
                var ids = new List<int>();
                var player = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
                var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(player);
                var tiles = GameTileManagerAPI.Instance;
                var types = new[] { eChimps.CHIMP_TYPE_ARCHER, eChimps.CHIMP_TYPE_SPEARMAN,
                    eChimps.CHIMP_TYPE_MACEMAN, eChimps.CHIMP_TYPE_PIKEMAN,
                    eChimps.CHIMP_TYPE_SWORDSMAN, eChimps.CHIMP_TYPE_ARCHER };
                // Two staggered rows on open ground within the initial 1280x720 view.
                for (int row = 0; row < 2; row++)
                for (int col = 0; col < 3; col++)
                {
                    int x = door.X - 6 + row * 3 + col * 2, y = door.Y + 9 - row * 3;
                    if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                    int tile = tiles.GetTileId(x, y);
                    if (!tiles.IsTileWalkableAndUnoccupied(tile)) continue;
                    int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(player, player, x, y,
                        tiles.GetTileHeight(tile), types[row * 3 + col]));
                    if (id > 0) ids.Add(id);
                }
                return ids;
            });
            yield return run.WaitForTicks(run.CurrentMission, 6);
            Check(units.Count == 6, "starting troops " + units.Count);
            Check(run.InSimulation(run.CurrentMission, () => GamePlayerManagerAPI.Instance.SetSelectedChimps(units)), "select troops");
            yield return run.WaitForTicks(run.CurrentMission, 6);
            if (!main.Show_HUD_Troops) main.TroopsSelectedGameAction(true);
            if (!main.Show_HUD_ControlGroups) HUD_ControlGroups.ToggleMenu();
            var settle = AutomationWait.Delay(TimeSpan.FromMilliseconds(650));
            yield return settle;
            var pin = Read<Button>(Groups, "toggle");
            var groups = Read<HudOverlay>(Groups, "placement");
            var stats = Read<HudOverlay>(Stats, "placement");
            log.LogInfo("HUD pin " + pin?.ActualWidth + " troops " + main.Show_HUD_Troops + " menu " + main.Show_HUD_ControlGroups);
            var numbersButton = Read<Button>(Groups, "numbersButton");
            Click(numbersButton);
            yield return settle;
            Check(Read<bool>(Groups, "showNumbers") && !groups.IsOpen && Digits() == 0, "numbers independent with empty groups");
            Click(pin);
            yield return settle;
            Check(groups.IsOpen && groups.State == HudOverlayState.Hidden, "empty pin " + groups.State);
            HUD_ControlGroups.ToggleMenu();
            Click(Read<Button>(Stats, "crownButton"));
            yield return settle;
            Check(stats.State == HudOverlayState.Visible, "statistics " + stats.State);
            if (!main.Show_HUD_Goods) main.ButtonExtendedFeaturesFunction("Goods");
            yield return settle;
            Check(stats.State == HudOverlayState.Visible && main.Show_HUD_Goods, "goods + statistics");
            for (int i = 0; i < units.Count; i++)
            {
                int id = units[i];
                Check(run.InSimulation(run.CurrentMission, () => GamePlayerManagerAPI.Instance.SetSelectedChimps(new List<int>{id})), "selected " + id);
                yield return run.WaitForTicks(run.CurrentMission, 3);
                main.HUDControlGroups.ButtonClicked("Create_" + (i + 1));
                yield return run.WaitForTicks(run.CurrentMission, 4);
                yield return settle;
                Check(Read<int>(Groups, "mask") == (2 << i) - 1, "mask " + Read<int>(Groups, "mask") + " after " + (i+1));
            }
            var panel = Read<Grid>(Stats, "panel");
            var border = Read<Border>(Groups, "background");
            Check(!border.IsHitTestVisible && groups.State == HudOverlayState.Visible && stats.State == HudOverlayState.Visible &&
                Canvas.GetBottom(border) >= Canvas.GetBottom(panel) + panel.ActualHeight && Canvas.GetBottom(panel) > 0, "stacked passive groups");
            Check(Canvas.GetLeft(panel) == 0 && Canvas.GetLeft(border) == 0, "flush left above the buttons");
            var both = Read<StackPanel[]>(Groups, "columns");
            Check(both[0].Children.Count == 5 && both[1].Children.Count == 1, "two columns");
            HUD_ControlGroups.ToggleMenu();
            yield return settle;
            FatControler.instance.NGview.MouseMove(0, 0);
            yield return settle;
            Check(run.TryCaptureScreenshot(screenshot, out string reason), screenshot + " " + reason);
            yield return AutomationWait.Until("screenshot", () => File.Exists(screenshot));
            yield return AutomationWait.NextFrame;
            bool measured = false, above = false;
            Check(ApiShared.ForMod(Id).Ui.TryRegisterBeforeRender("measure", () =>
            {
                try
                {
                    var sprites = (Dictionary<int, Chimp>)typeof(GameMap).GetField("chimps",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(GameMap.instance);
                    foreach (var id in units)
                        Check(sprites.TryGetValue(id, out var sprite) && sprite.sprRenderer.isVisible, "unit in view " + id);
                    Check(sprites[units[5]].image5 > 0 && sprites[units[0]].image5 == 0, "selected and unselected bar states");
                    var numbers = Read<object>(Groups, "numbers");
                    var mesh = (UnityEngine.Mesh)numbers.GetType().GetField("mesh",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(numbers);
                    var vertices = mesh.vertices;
                    var bar = sprites[units[5]].sprRenderer5.bounds;

                    for (int v = 0; v < vertices.Length; v += 4)
                    {
                        var center = (vertices[v] + vertices[v + 2]) * .5f;
                        var camera = UnityEngine.Camera.main;
                        float size = (vertices[v+2].y - vertices[v].y) * camera.pixelHeight / (2 * camera.orthographicSize);
                        Check(Math.Abs(size - 13.5f * UnityEngine.Mathf.Clamp(camera.pixelHeight / 800f, 1.25f, 2.25f)) < .01f,
                            "enlarged marker height " + size);
                        log.LogInfo("HUD marker x=" + center.x + " y=" + vertices[v].y + " expected x=" + bar.center.x + " y>" + bar.max.y);
                        if (Math.Abs(center.x - bar.center.x) < .001f && vertices[v].y > bar.max.y &&
                            vertices[v].y - bar.max.y <= 3 * UnityEngine.Camera.main.orthographicSize / UnityEngine.Camera.main.pixelHeight)
                            above = true;
                    }
                }
                finally { measured = true; }
            }, out var measurement, out var diagnostic, 100), "register measurement " + diagnostic);
            measurement.Request();
            yield return AutomationWait.Until("geometry", () => measured);
            Check(above, "digit centered just above the health bar");
            Check(Digits() == 6, "six individual markers, actual " + Digits());
            main.ButtonExtendedFeaturesFunction("Goods");
            yield return settle;
            Check(!main.Show_HUD_Goods && Canvas.GetLeft(panel) == 40 && Canvas.GetLeft(border) == 0,
                "only statistics beside the buttons");
            Click(Read<Button>(Stats, "crownButton"));
            yield return settle;
            Check(!stats.IsOpen && Canvas.GetLeft(border) == 40, "groups avoid buttons at bottom");
            Click(Read<Button>(Stats, "crownButton"));
            main.ButtonExtendedFeaturesFunction("Goods");
            yield return settle;
            Check(Canvas.GetLeft(panel) == 0 && Canvas.GetLeft(border) == 0, "left edge reclaimed");
            main.Show_InGameUI = false;
            yield return settle;
            Check(groups.IsOpen && groups.State == HudOverlayState.Hidden && Digits() == 0, "hide with HUD");
            main.Show_InGameUI = true;
            yield return settle;
            Check(groups.State == HudOverlayState.Visible && stats.State == HudOverlayState.Visible, "restore with HUD");

            var probe = HudOverlay.Register(Id, "probe", 300, () => "Test");
            var box = new Border { Width = 50, Height = 20 };
            var layer = probe.Attach(Read<FrameworkElement>(Stats, "sourceHost"), box);
            probe.Show();
            yield return settle;
            Check(probe.State == HudOverlayState.Visible, "small panel fits");
            box.Height = layer.ActualHeight;
            yield return settle;
            Check(probe.IsOpen && probe.State == HudOverlayState.Hidden && groups.State == HudOverlayState.Visible &&
                stats.State == HudOverlayState.Visible, "growing panel suspended");
            box.Height = 20;
            yield return settle;
            Check(probe.State == HudOverlayState.Visible, "suspended panel returns");
            probe.Hide();
            box.Height = layer.ActualHeight;
            probe.Show();
            yield return settle;
            Check(!probe.IsOpen && stats.IsOpen && groups.IsOpen, "oversized opening rejected");
            Check(main.Show_HUD_MPChatMessages && main.MPChat_Text[4].Contains("Test") &&
                !main.MPChat_Text[4].Contains("{Name}"), "local notice " + main.MPChat_Text[4]);
            probe.Detach();
            main.HUDControlGroups.ButtonClicked("Delete_6");
            yield return settle;
            var columns = Read<StackPanel[]>(Groups, "columns");
            Check(columns[0].Children.Count == 5 && columns[1].Children.Count == 0, "back to one column");
            Click(pin);
            yield return settle;
            Check(!groups.IsOpen && stats.IsOpen && main.Show_HUD_Goods && Digits() == 5, "unpin preserves other panels and numbers");
            main.HUDControlGroups.ButtonClicked("Create_0");
            yield return settle;
            Check(Digits() == 6, "group zero shown without pinned list");
            Click(numbersButton);
            yield return settle;
            Check(Digits() == 0 && !Read<bool>(Groups, "showNumbers"), "numbers off");

            // Reuse the same six units as one group with five distinct troop types.
            foreach (int group in new[] { 0, 1, 2, 3, 4, 5 })
            {
                main.HUDControlGroups.ButtonClicked("Delete_" + group);
                yield return run.WaitForTicks(run.CurrentMission, 3);
            }
            Check(run.InSimulation(run.CurrentMission, () => GamePlayerManagerAPI.Instance.SetSelectedChimps(units)), "select mixed troops");
            yield return run.WaitForTicks(run.CurrentMission, 6);
            main.HUDControlGroups.ButtonClicked("Create_1");
            yield return settle;
            if (!main.Show_HUD_ControlGroups) HUD_ControlGroups.ToggleMenu();
            yield return settle;
            Click(pin);
            Click(numbersButton);
            FatControler.instance.NGview.MouseMove(0, 0);
            yield return settle;
            yield return AutomationWait.Until("local notice expired", () => !main.Show_HUD_MPChatMessages);
            var mixed = Path.ChangeExtension(screenshot, "mixed.png");
            Check(run.TryCaptureScreenshot(mixed, out reason), mixed + " " + reason);
            yield return AutomationWait.Until("mixed screenshot", () => File.Exists(mixed));
            yield return AutomationWait.NextFrame;
            Check(Read<int>(Groups, "mask") == 1 && Digits() == 6, "six units in one mixed group");
            var rowPanel = (StackPanel)columns[0].Children[0];
            Check(rowPanel.Children.Count == 6 && ((TextBlock)rowPanel.Children[5]).Text == "+1",
                "mixed row with remainder");
            var samples = GroupDesignPreview.Build(rowPanel, Type.GetType(Groups, true));
            var canvas = (Canvas)VisualTreeHelper.GetParent(border);
            Canvas.SetLeft(samples, canvas.ActualWidth - 350);
            Canvas.SetTop(samples, 40);
            canvas.Children.Add(samples);
            try
            {
                yield return settle;
                var designs = Path.ChangeExtension(screenshot, "counts.png");
                Check(run.TryCaptureScreenshot(designs, out reason), designs + " " + reason);
                yield return AutomationWait.Until("count sizes", () => File.Exists(designs));
                yield return AutomationWait.NextFrame;
                GroupDesignPreview.Verify(samples, message => log.LogInfo("HUD " + message));
            }
            finally { canvas.Children.Remove(samples); }
        }
    }
}
