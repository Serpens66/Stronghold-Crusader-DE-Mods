using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using APIShared;
using APIShared.Automation;
using APIShared.Savegames;
using CrusaderDE;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.Interop;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        private Observation savedTransition;
        private long sourceSession;
        private string savedPath, savedHash;
        private string savedNativeBinding;

        internal static IEnumerable<AutomationStep> CreateSaveSteps(Action<string> note, Guid runId,
            Func<AutomationRun, IEnumerable<AutomationWait>> returnToMenu, bool saveOnApproach = false) =>
            new LadderAcceptanceFixture(expectSlotless: true, note).SaveSteps(runId, returnToMenu, saveOnApproach);

        internal static IEnumerable<AutomationStep> CreateVanillaSaveSteps(Action<string> note, Guid runId) =>
            new LadderAcceptanceFixture(expectSlotless: false, note).SaveSteps(runId, returnToMenu: null, saveOnApproach: false);

        private IEnumerable<AutomationStep> SaveSteps(Guid runId, Func<AutomationRun, IEnumerable<AutomationWait>> returnToMenu,
            bool saveOnApproach)
        {
            if (!expectSlotless)
                yield return new AutomationStep("confirm Vanilla archive producer layout", TimeSpan.FromSeconds(10), _ =>
                {
                    Require(!BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("Pathfinding_Serp"),
                        "the Vanilla archive producer must run without the Pathfinding plugin");
                    return Array.Empty<AutomationWait>();
                });
            yield return new AutomationStep("save acceptance fixed skirmish", TimeSpan.FromSeconds(120), Start);
            yield return new AutomationStep("save acceptance wall and portal baseline", TimeSpan.FromSeconds(45), Prepare, true);
            yield return new AutomationStep("save acceptance installs the ladder", TimeSpan.FromSeconds(65), Install, true);
            yield return new AutomationStep(saveOnApproach ? "save the moving ground approach through the normal writer"
                : "save a positive-progress climb through the normal writer",
                TimeSpan.FromSeconds(65), run => SaveClimber(run, runId, saveOnApproach), true);
            if (!expectSlotless)
                yield break;
            yield return new AutomationStep("return to menu before loading the owned save", TimeSpan.FromSeconds(35), returnToMenu);
            yield return new AutomationStep("reload the same climber and let its existing order finish",
                TimeSpan.FromSeconds(120), run => ReloadClimber(run, saveOnApproach));
        }

        private IEnumerable<AutomationWait> SaveClimber(AutomationRun run, Guid runId, bool saveOnApproach)
        {
            var mission = run.CurrentMission;
            sourceSession = mission.SessionId;
            savedPath = Path.GetFullPath(Path.Combine(ConfigSettings.GetSavesPath(), $"SerpAcceptance-{runId:N}.sav"));
            Require(!File.Exists(savedPath), "the run-owned acceptance save already exists");
            if (expectSlotless)
            {
                var binding = VersionedSaveData.GetAtomicWriteBinding(PreCaptureSaveRoute.NormalSave, out string reason);
                Require(binding == AtomicSaveRouteBinding.FrameworkBound, $"normal protected save route is not bound: {binding} {reason}");
                Require(NativeWorldRestoreEvents.IsAvailable, "pre-tick native world restore is unavailable");
            }
            Require(before.Length == 0, "the save fixture must start without active native portal records");

            int origin = run.InSimulation(mission, () => Read(spearman).Tile);
            foreach (var wait in CheckMoveCursor(run, spearman, saveOnApproach ? "save-approach" : "save-acceptance", canClimb: true))
                yield return wait;
            yield return AutomationWait.Until(saveOnApproach ? "spearman moves on the ground leg toward the ladder foot"
                : "spearman advances up the installed ladder", () =>
                run.InSimulation(mission, () =>
                {
                    var state = Read(spearman);
                    Require(state.Live && state.Region == groundRegion, $"climber left the source before the save trigger: {state}");
                    if (saveOnApproach)
                    {
                        Require(!state.Climbing && state.Tile != installedFoot, $"missed the ground approach: {state}");
                        return state.Tile != origin;
                    }
                    return state.Climbing && state.Progress > 0;
                }));
            foreach (var wait in run.SetPause(mission, true))
                yield return wait;

            // Balance the readiness scope before the normal save wrapper opens its own and takes the engine monitor.
            yield return AutomationWait.Until("quiescent director for the normal save", () => Director.instance.SafeToSave());
            Director.instance.FinishedSaving();
            savedTransition = run.InSimulation(mission, () => CheckSaveTransition(saveOnApproach, savedProgress: 1));
            Require(!saveOnApproach || savedTransition.Tile != origin, "the saved approach has not left its original tile");
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            Require(EngineInterface.SaveSaveGame(savedPath, screen.x, screen.y, centreX, centreY, false, false, false),
                "the normal in-game save returned failure");
            Require(File.Exists(savedPath) && new FileInfo(savedPath).Length > 0, "the normal save is missing or empty");
            var stillPaused = run.InSimulation(mission, () => CheckSaveTransition(saveOnApproach, savedTransition.Progress));
            Require(stillPaused.Tick == savedTransition.Tick && stillPaused.Progress == savedTransition.Progress &&
                stillPaused.Tile == savedTransition.Tile,
                $"the actor advanced while the save was created: {savedTransition} -> {stillPaused}");
            savedHash = ReadSaveHash(savedPath);
            string marker = !expectSlotless ? "VANILLA_CLIMB_SAVE" : saveOnApproach ? "APPROACH_SAVE" : "CLIMB_SAVE";
            string inventory = expectSlotless ? "portals=0" : $"portals=1 {savedNativeBinding}";
            note($"{marker} sourceSession={sourceSession} actor={spearman} ladder={ladder} " +
                $"destination={wallX},{wallY + 3} {inventory} sha256={savedHash} {savedTransition}");
        }

        private IEnumerable<AutomationWait> ReloadClimber(AutomationRun run, bool saveOnApproach)
        {
            Require(ReadSaveHash(savedPath) == savedHash, "the acceptance save changed before reload");
            int newGroupOrders = 0;
            using var observer = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && IsClimberTribe(args.TribeId))
                    newGroupOrders++;
            });
            foreach (var wait in run.LoadSave(savedPath))
                yield return wait;
            var loaded = run.CurrentMission;
            Require(loaded.SessionId != sourceSession, "the exact save must start a separate local gameplay session");
            foreach (var wait in PauseLoadedSave(run))
                yield return wait;
            var restored = run.InSimulation(loaded, () => CheckSaveTransition(saveOnApproach, savedTransition.Progress));
            Require(restored.Tick >= savedTransition.Tick && (saveOnApproach || restored.Tile == savedTransition.Tile),
                $"the loaded actor is not at the saved transition: saved={savedTransition} loaded={restored}");
            note($"{(saveOnApproach ? "APPROACH_RESTORE" : "CLIMB_RESTORE")} loadedSession={loaded.SessionId} " +
                $"actor={spearman} ladder={ladder} portals=0 {restored}");

            foreach (var wait in run.SetPause(loaded, false))
                yield return wait;
            Observation arrival = default, climbAfterApproach = default;
            yield return AutomationWait.Until("restored actor arrives at the original wall target without a new order", () =>
                run.InSimulation(loaded, () =>
                {
                    arrival = Read(spearman);
                    Require(arrival.Live && newGroupOrders == 0 && ReadPortals().Length == 0,
                        $"restored actor disappeared, received a group order or acquired a native portal: {arrival}");
                    if (arrival.Climbing)
                    {
                        if (!saveOnApproach)
                            Require(arrival.Progress >= restored.Progress, $"the climb regressed after load: {arrival}");
                        else if (!climbAfterApproach.Live && arrival.Progress > 0)
                        {
                            Require(arrival.Tile == installedFoot && arrival.Region == groundRegion,
                                $"the restored approach began climbing away from the original foot: {arrival}");
                            climbAfterApproach = arrival;
                        }
                    }
                    Require(!saveOnApproach || climbAfterApproach.Live || arrival.Region == groundRegion,
                        $"the restored approach exited the source without positive climbing progress: {arrival}");
                    return !arrival.Climbing && arrival.Tile == Destination && arrival.Region == crownRegion;
                }));
            Require(arrival.Tick > restored.Tick && arrival.Height > savedTransition.Height && ReadSaveHash(savedPath) == savedHash,
                $"the restored order did not finish above its saved position from the exact save: {arrival}");
            if (saveOnApproach)
                note($"APPROACH_RESUMED_CLIMB actor={spearman} ladder={ladder} portals=0 {climbAfterApproach}");
            // The common hidden runner archives and cleans up this one run-owned file.
            note($"{(saveOnApproach ? "APPROACH_SAVE_ARRIVAL" : "CLIMB_SAVE_ARRIVAL")} actor={spearman} destination={wallX},{wallY + 3} " +
                $"newGroupOrders={newGroupOrders} portals=0 sha256={savedHash} {arrival}");
        }

        private static IEnumerable<AutomationWait> PauseLoadedSave(AutomationRun run)
        {
            var loaded = run.CurrentMission;
            Require(loaded.IsSave && !loaded.IsEditor && !loaded.Mode.IsRealMultiplayer,
                "expected a local gameplay session loaded from a save");
            yield return run.WaitForPlayState(loaded);
            var view = MainViewModel.Instance;
            if (view.Show_HUD_Briefing)
                view.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("loaded briefing closed", () => !view.Show_HUD_Briefing);
            foreach (var wait in run.SetPause(loaded, true))
                yield return wait;
        }

        private unsafe Observation CheckSaveTransition(bool saveOnApproach, int savedProgress)
        {
            Require(SlotlessLadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry) &&
                geometry.Owner == owner && geometry.Foot == installedFoot && geometry.Crest != Destination &&
                geometry.CrestComponent == Region(Destination), "the original installed ladder has no separate crown destination");
            // Region numbering is rebuilt on load. Resolve both sides from the live tiles.
            groundRegion = geometry.FootComponent;
            crownRegion = geometry.CrestComponent;
            var state = Read(spearman);
            Require(UnitAccess.TryGetById(spearman.Id, out GameUnit* unit, out _) &&
                state.Live && state.Region == groundRegion, $"unexpected actor or source region at save/restore: actor={spearman} {state}");
            if (expectSlotless)
                Require(ReadPortals().Length == 0 && unit->r_SelectedConnectionRecordId == 0,
                    $"slotless actor has a native portal at save/restore: actor={spearman} {state}");
            else
            {
                var record = ReadNativeLadderPortal(unit->r_SelectedConnectionRecordId);
                Require(ReadPortals().Length == 1 && record.r_UnitId == ladder.Id && record.r_SubjectGlobalId == ladder.GlobalId &&
                    unit->r_SelectedConnectionRecordGlobalId == record.r_RecordGlobalId &&
                    record.r_EntryTileId == geometry.Foot && record.r_ExitTileId == geometry.Crest,
                    "the Vanilla climber must own the one active native ladder binding");
                string binding = DescribeNativeBinding(unit->r_SelectedConnectionRecordId, record);
                Require(savedNativeBinding == null || savedNativeBinding == binding, "the Vanilla binding changed while saving");
                savedNativeBinding = binding;
            }
            if (saveOnApproach)
            {
                var (footX, footY) = geometry.GetEntryCoordinates(installedFoot);
                Require(!state.Climbing && state.Tile != installedFoot &&
                    unit->r_TargetTilePositionX2 == footX && unit->r_TargetTilePositionY2 == footY &&
                    unit->r_PathPlanStateBitFlags != 0 && unit->r_CurrentPathPlanIndex < unit->r_PathPlanLength,
                    $"no active slotless ground route to the original foot at save/restore: actor={spearman} {state}");
            }
            else
                Require(state.Climbing && state.Progress >= savedProgress && state.Tile == installedFoot &&
                    unit->r_TargetTilePositionX2 == wallX && unit->r_TargetTilePositionY2 == wallY + 3,
                    $"no active climb to the original target at save/restore: actor={spearman} {state}");
            return state;
        }

        private unsafe bool IsClimberTribe(int tribeId) =>
            tribeId != 0 && UnitAccess.TryGetById(spearman.Id, out GameUnit* unit, out _) &&
            unit->r_GlobalId == spearman.GlobalId && unit->r_TribeId == tribeId;

        private static string ReadSaveHash(string path)
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }
    }
}
