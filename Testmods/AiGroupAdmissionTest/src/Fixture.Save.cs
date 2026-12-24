using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using APIShared.Simulation;
using APIShared.Automation;
using APIShared.Units.AiMilitary;
using CrusaderDE;

namespace AiGroupAdmissionTest
{
    internal sealed partial class Fixture
    {
        // Save and reload: the second round then joins groups that already have members and whose
        // current order comes from the save (or is unknown), the case the controller handoff covers.
        private IEnumerable<AutomationWait> SaveReload(AutomationRun run)
        {
            string path = AcceptanceSavePath;
            foreach (var wait in WriteLocalAcceptanceSave()) yield return wait;

            foreach (var wait in ReturnToMainMenu()) yield return wait;
            foreach (var wait in run.LoadSave(path)) yield return wait;
            foreach (var wait in EnterMission(run)) yield return wait;
            Require(run.InSimulation(run.CurrentMission, FindOwner), "AI owner not available after load");
            int restored = run.InSimulation(run.CurrentMission, () =>
            {
                int count = 0;
                foreach (var probe in Current("fresh"))
                    if (probe.Checked && api.TryGetState(probe.Unit, out var state) && state.Status == AiMilitaryAssignmentStatus.Applied) count++;
                return count;
            });
            log("loaded owner=" + owner + " restoredAppliedStates=" + restored);
        }

        private string AcceptanceSavePath => Path.Combine(ConfigSettings.GetSavesPath(),
            "SerpAcceptance-" + runId.ToString("N") + ".sav");

        private IEnumerable<AutomationWait> WriteLocalAcceptanceSave()
        {
            // Only this run-owned name is permitted; the runner archives and removes it afterwards.
            string path = AcceptanceSavePath;
            Require(!File.Exists(path), "Owned acceptance save already exists");
            yield return AutomationWait.Until("safe paused save", () => Director.instance.SafeToSave());
            // SafeToSave opens a pause scope; balance it before SaveSaveGame opens its own.
            Director.instance.FinishedSaving();
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int cx = -1, cy = -1;
            GameMap.instance.getRotationCentre(ref cx, ref cy);
            Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, cx, cy, false, false, false), "Native save writer rejected the fixture");
            Require(File.Exists(path) && new FileInfo(path).Length > 0, "Acceptance save missing or empty");
            log("saved path=" + path);
        }

#if ENGAGE_MELEE_OBSERVATION
        private const int EngageReconsiderationTicks = 200;
        private const int EngageSaveSpeed = 20;
        private int engageSaveTick, engageReloadTick, engageFirstReloadOrderTick;
        private long engageSavedSession;

        private IEnumerable<AutomationWait> SaveEngageFailureWindow(AutomationRun run)
        {
            foreach (var wait in run.SetPause(engageMission, false)) yield return wait;
            yield return AutomationWait.Until("the live failed Engage order", () => Volatile.Read(ref blockedFailureTick) != 0);
            yield return run.WaitForTicks(engageMission, 1);
            foreach (var wait in run.SetPause(engageMission, true)) yield return wait;
            engageSaveTick = run.InSimulation(engageMission, () => ValidateEngageSaveCheckpoint(expectReload: false));
            engageSavedSession = engageMission.SessionId;
            foreach (var wait in WriteLocalAcceptanceSave()) yield return wait;
            Require(run.InSimulation(engageMission, () => ValidateEngageSaveCheckpoint(expectReload: false)) == engageSaveTick,
                "The native clock changed while saving the pending Engage target.");
            EmitEngage("PENDING_SAVE mapTick=" + engageSaveTick + " sourceSession=" + engageSavedSession +
                " failureTick=" + blockedFailureTick + " cached=" + BlockedTarget + "/" + BlockedTargetGlobal);
            StopEngageObservation();
        }

        private IEnumerable<AutomationWait> ReloadEngageFailureWindow(AutomationRun run)
        {
            foreach (var wait in ReturnToMainMenu()) yield return wait;
            foreach (var wait in run.LoadSave(AcceptanceSavePath)) yield return wait;
            engageMission = run.CurrentMission;
            Require(engageMission.IsSave && !engageMission.IsEditor && !engageMission.Mode.IsRealMultiplayer &&
                engageMission.SessionId != engageSavedSession, "Expected a separate loaded single-player session.");
            yield return run.WaitForPlayState(engageMission);
            if (MainViewModel.Instance.Show_HUD_Briefing)
                MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("loaded Engage briefing closed", () => !MainViewModel.Instance.Show_HUD_Briefing);
            foreach (var wait in run.SetPause(engageMission, true)) yield return wait;
            run.InSimulation(engageMission, () =>
            {
                engageReloadTick = ValidateEngageSaveCheckpoint(expectReload: true);
                engageWrapperBuilding = 0;
                engagePhaseCurrent = true;
                engageLastSampleTick = -1;
                engageActive = true;
                EmitEngage("PENDING_RELOAD mapTick=" + engageReloadTick + " session=" + engageMission.SessionId +
                    " savedAt=" + engageSaveTick + " cached=" + BlockedTarget + "/" + BlockedTargetGlobal);
                return true;
            });
            Director.instance.SetEngineFrameRate(speed);
        }

        private unsafe int ValidateEngageSaveCheckpoint(bool expectReload)
        {
            int tick = 0;
            Require(blockedFailureTick > 0 && blockedReplacementTick == 0 &&
                SimulationClock.TryGetCurrentTick(engageMission, out tick) &&
                TryReadEngageGroup(out var group, out int phase, out int victim, out uint attempt) &&
                phase == engagePhase && victim == blockedVictim && attempt == engageFixtureAttempt &&
                group.Id == engageFixtureGroupId && group.Global == engageFixtureGroupGlobal &&
                group.BuildingId == BlockedTarget && group.BuildingGlobal == BlockedTargetGlobal &&
                TryReadBlockedTarget(victim, out _) && CheckPersistentGateAccess(report: false),
                "The pending Engage target, group, or controlled gate changed before reconsideration.");
            // The scoped save must carry a settled failure while the producer still holds the old identity.
            Require(tick > blockedFailureTick && tick < blockedFailureTick + EngageReconsiderationTicks &&
                (!expectReload || tick >= engageSaveTick), "The save or reload missed the pending Engage window.");
            return tick;
        }
#endif

        private static IEnumerable<AutomationWait> ReturnToMainMenu()
        {
            var view = MainViewModel.Instance;
            if (view.HUDIngameMenu.restartSkirmishMapInfo != null) view.HUDIngameMenu.restartSkirmishMapInfo = null;
            view.HUDmain.InGameOptions(null, null);
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonIngameMenuCommand.Execute("6");
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonConfirmationCommand.Execute("1");
            yield return AutomationWait.Until("quit to front end", () => FatControler.currentScene == Enums.SceneIDS.FrontEnd);
            yield return AutomationWait.Delay(TimeSpan.FromSeconds(1));
            for (int attempt = 0; attempt < 10 && !MainMenuReady(); attempt++)
            {
                view = MainViewModel.Instance;
                if (view.Show_HUD_Confirmation || view.Show_HUD_ConfirmationMP || view.Show_HUD_ConfirmationSM || view.Show_HUD_ConfirmationSands)
                    view.ButtonConfirmationCommand.Execute("1");
                else if (view.FRONTMultiplayer != null && view.FRONTMultiplayer.panelActive && view.Show_MPGameCreation)
                    view.FRONTMultiplayer.ButtonClicked("Back");
                else view.FrontEndMenu.ButtonClicked("BackMain");
                yield return AutomationWait.Delay(TimeSpan.FromSeconds(1));
            }
            yield return AutomationWait.Until("ready main menu", MainMenuReady);
        }

        private static bool MainMenuReady() => MainViewModel.viewModelLoaded &&
            FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu &&
            !MainViewModel.Instance.Show_IntroSequence;
    }
}
