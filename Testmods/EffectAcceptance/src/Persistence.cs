using System;
using System.Collections.Generic;
using System.IO;
using APIShared;
using APIShared.Modifiers;
using SHCDESE.API.LowLevel;
using APIShared.Automation;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private static string path;
        private static int original;
        private static EffectSubject saved;
        private static EffectHandle previous;
        private static IEnumerable<AutomationWait> Save(AutomationRun run, System.Guid id)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int fixture = run.InSimulation(mission, () => Spawn(player, -30, eChimps.CHIMP_TYPE_SWORDSMAN));
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                int swordsman = fixture;
                Require(GameEffects.TryGet(EffectDomain.Unit, swordsman, out saved), "Missing swordsman " + swordsman + " for player " + player);
                original = Maximum(swordsman, saved);
                previous = GameEffects.Current.For(A);
                Require(previous.TryApply("save", EffectCatalog.MaximumHealth, new EffectTarget(saved), 2,
                    state: new byte[] { 52 }), "Failed to apply before save.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            yield return AutomationWait.Until("safe save", () => Director.instance.SafeToSave());
            Require(run.InSimulation(mission, () => Maximum(saved.Id, saved)) == original * 2, "Wrong maximum before save.");
            WriteSave(id);
        }

        private static void WriteSave(System.Guid id)
        {
            path = Path.GetFullPath(Path.Combine(ConfigSettings.GetSavesPath(), "SerpAcceptance-" + id.ToString("N") + ".sav"));
            Require(!File.Exists(path), "Save path occupied.");
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int x = -1, y = -1;
            GameMap.instance.getRotationCentre(ref x, ref y);
            Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, x, y, false, false, false), "Save failed.");
        }
        private static EffectInstance restored;
        private static int notifications;

        // Copy the preceding runner's archived save to obj/TestPackage/EffectAcceptance_Serp/provider.sav.
        // Run effects, absent (twice), then return, each in a fresh game process.
        private static IEnumerable<AutomationWait> RestoreProvider(AutomationRun run, System.Guid id, bool returning, ManualLogSource log)
        {
            var input = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "provider.sav");
            Require(File.Exists(input), "Missing provider.sav from previous acceptance run.");
            foreach (var wait in run.LoadSave(input)) yield return wait;
            var mission = run.CurrentMission;
            Require(mission.IsSave && mission.Mode.IsSingleplayerSkirmish, "Wrong save mode.");
            yield return run.WaitForPlayState(mission);
            foreach (var wait in run.SetPause(mission, false)) yield return wait;
            yield return run.WaitForTicks(mission, 25);
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            var subject = run.InSimulation(mission, () =>
            {
                var ids = new List<int>();
                GameUnitManagerAPI.Instance.GetAllUnits(ids, unitType: eChimps.CHIMP_TYPE_SWORDSMAN);
                var found = new List<EffectSubject>();
                foreach (int unit in ids)
                    if (GameEffects.TryGet(EffectDomain.Unit, unit, out var s) && s.Owner == player) found.Add(s);
                Require(found.Count == 1, "Expected one local swordsman, found " + found.Count);
                var target = found[0];
                Require(Maximum(target.Id, target) == 25000 && GameEffects.Current.GetActive(target).Length == 0,
                    "Unconfirmed effect was applied.");
                if (returning)
                {
                    var handle = GameEffects.Current.For(A);
                    var entries = handle.GetSuspended();
                    Require(notifications == 1 && entries.Length == 1 && entries[0] == restored && restored.InactiveTicks >= 25 &&
                        handle.GetState("save")?[0] == 52, "Invalid restored provider, events=" + notifications + " ticks=" + restored?.InactiveTicks);
                    Require(handle.TryResume(restored) && !handle.TryResume(restored), "Expected exactly one successful resume.");
                    log.LogInfo("Verified provider return ticks=" + restored.InactiveTicks);
                }
                return target;
            });
            if (!returning)
            {
                yield return AutomationWait.Until("safe save", () => Director.instance.SafeToSave());
                WriteSave(id);
                yield break;
            }
            yield return run.WaitForTicks(mission, 4);
            Require(run.InSimulation(mission, () => Maximum(subject.Id, subject) == 50000 &&
                GameEffects.Current.For(A).TryRemove("save")), "Resumed HP missing.");
            yield return run.WaitForTicks(mission, 4);
            Require(run.InSimulation(mission, () => Maximum(subject.Id, subject) == 25000 && notifications == 1), "Baseline drift.");
        }

        private static IEnumerable<AutomationWait> Reload(AutomationRun run)
        {
            var view = MainViewModel.Instance;
            view.HUDIngameMenu.restartSkirmishMapInfo = null;
            view.HUDmain.InGameOptions(null, null);
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonIngameMenuCommand.Execute("6");
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonConfirmationCommand.Execute("1");
            yield return AutomationWait.Until("main menu", () => run.CurrentMission == null &&
                FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu);
            foreach (var wait in run.LoadSave(path)) yield return wait;
            var mission = run.CurrentMission;
            Require(mission.IsSave, "Expected saved mission.");
            yield return run.WaitForPlayState(mission);
            foreach (var wait in run.SetPause(mission, false)) yield return wait;
            yield return run.WaitForTicks(mission, 5);
            run.InSimulation(mission, () =>
            {
                Require(!previous.TryRemove("save"), "Old session handle accepted.");
                var handle = GameEffects.Current.For(A);
                Require(Maximum(saved.Id, saved) == original * 2 && handle.GetState("save")?[0] == 52 &&
                    handle.TryRemove("save"), "Failed to restore active effect once.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            Require(run.InSimulation(mission, () => Maximum(saved.Id, saved)) == original, "Restored baseline changed.");
        }
    }
}
