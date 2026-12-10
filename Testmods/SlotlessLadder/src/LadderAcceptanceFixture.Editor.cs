using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Automation;
using APIShared.Pathfinding;
using APIShared.Savegames;
using BepInEx;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        private readonly int editorUnityThread = Thread.CurrentThread.ManagedThreadId;
        private FieldInfo editorMonitor;

        internal static IEnumerable<AutomationStep> CreateEditorSteps(Action<string> note, Guid runId, bool saveDuringClimb,
            Func<AutomationRun, IEnumerable<AutomationWait>> returnToMenu, bool startAsSkirmish = false) =>
            new LadderAcceptanceFixture(expectSlotless: true, note).EditorSteps(runId, saveDuringClimb, returnToMenu, startAsSkirmish);

        private IEnumerable<AutomationStep> EditorSteps(Guid runId, bool saveDuringClimb,
            Func<AutomationRun, IEnumerable<AutomationWait>> returnToMenu, bool startAsSkirmish)
        {
            string directory = Path.Combine(Paths.BepInExRootPath, "SerpAutomationRollback");
            string input = Path.Combine(directory, $"SerpAcceptance-{runId:N}-editor-source.map");
            string output = Path.Combine(directory, $"SerpAcceptance-{runId:N}-editor-climb.map");
            yield return new AutomationStep("load an owned copy of Back to Back into the editor", TimeSpan.FromSeconds(90),
                run => StartEditor(run, input));
            yield return new AutomationStep("editor castle mode and ordinary wall", TimeSpan.FromSeconds(45), PrepareEditor, true);
            yield return new AutomationStep("editor native ladder placement uses zero portals", TimeSpan.FromSeconds(65),
                run => InstallAt(run, wallY, inEditor: true), true);
            yield return new AutomationStep("one editor troop movement click reaches the slotless climb", TimeSpan.FromSeconds(90),
                run => ClickEditorMove(run, saveDuringClimb ? output : null), true);
            if (saveDuringClimb)
            {
                yield return new AutomationStep("return to menu after saving the active editor climb", TimeSpan.FromSeconds(35), returnToMenu);
                if (startAsSkirmish)
                {
                    yield return new AutomationStep("launch the untouched map copy as ordinary Skirmish", TimeSpan.FromSeconds(135),
                        run => PlayEditorMap(run, input, runId, control: true));
                    yield return new AutomationStep("return from the untouched map control", TimeSpan.FromSeconds(35), returnToMenu);
                    yield return new AutomationStep("launch the exact saved editor map via the ordinary Skirmish lobby", TimeSpan.FromSeconds(135),
                        run => PlayEditorMap(run, output, runId));
                }
                else
                    yield return new AutomationStep("reload the same editor map and resume the original climb", TimeSpan.FromSeconds(120),
                        run => ReloadEditorClimb(run, output));
            }
        }

        private IEnumerable<AutomationWait> StartEditor(AutomationRun run, string path)
        {
            Require(Directory.Exists(Path.GetDirectoryName(path)), "the standard in-game runner's rollback directory is missing");
            string source = Path.Combine(UnityEngine.Application.streamingAssetsPath, "Maps", MapName);
            Require(File.Exists(source), "the bundled Back to Back map is missing");
            File.Copy(source, path);
            foreach (var wait in LoadEditor(run, path))
                yield return wait;
        }

        private IEnumerable<AutomationWait> LoadEditor(AutomationRun run, string path)
        {
            yield return AutomationWait.Until("ready main menu for exact editor map", () => run.CurrentMission == null &&
                MainViewModel.viewModelLoaded && FatControler.currentScene == Enums.SceneIDS.FrontEnd &&
                MainViewModel.Instance.Show_Frontend_MainMenu && !MainViewModel.Instance.Show_IntroSequence &&
                EditorDirector.instance != null && Director.instance != null);
            var header = MapFileManager.Instance.GetFileInfoFromFileName(path, path, 0, true);
            Require(header != null && header.isMapEditable(), "Vanilla rejected the exact editable map header: " + path);
            GameData.Instance.SetMissionTextFromHeader(header);
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.MapEditor);
            Director.instance.SetPausedState(false);
            Require(EditorDirector.instance.loadMapIntoEditor(header.filePath, header.standAlone_filename),
                "the public editor load callback rejected " + path);
            yield return AutomationWait.Until("new local editor mission", () => run.CurrentMission != null);
            var mission = run.CurrentMission;
            Require(mission.Mode.IsMapEditor && !mission.Mode.IsRealMultiplayer && mission.FilePath != null &&
                string.Equals(Path.GetFullPath(mission.FilePath), path, StringComparison.OrdinalIgnoreCase),
                "unexpected editor mission provenance: " + mission.FilePath);
            yield return run.WaitForPlayState(mission);
            note($"SLOTLESS_EDITOR_LOADED session={mission.SessionId} mode={mission.Mode.Kind} file={path}");
        }

        private IEnumerable<AutomationWait> PrepareEditor(AutomationRun run)
        {
            var mission = run.CurrentMission;
            var view = MainViewModel.Instance;
            const int editorCastleAndTroops = 1;
            view.MEMode = editorCastleAndTroops;
            yield return run.WaitForTicks(mission, 20);
            InEditorSimulation(run, mission, () =>
            {
                owner = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
                opponent = 2;
                Require(owner == 1, $"unexpected local editor player {owner}");
                // This parcel was covered by the matched Back to Back ladder control.
                wallX = 132;
                wallY = 282;
                Require(PathComponentRefresh.TryRefresh(force: true, out _, out string failure), failure);
                Require(IsFlatSite(wallX, wallY, 3, WallHalfLength, WallHalfLength),
                    "the fixed Back to Back wall footprint is occupied, sloped or disconnected");
                EditorDirector.instance.SetEditorPlayerID(opponent);
                int mapper = (int)eMappers.MAPPER_WALL;
                int firstY = wallY - WallHalfLength;
                int lastY = wallY + WallHalfLength;
                int action = EngineInterface.StartMapperItem(mapper);
                Require(action >= 0, "the native editor could not select the wall mapper");
                MainControls.instance.CurrentAction = 5;
                if (action > 0) MainControls.instance.CurrentSubAction = action;
                EngineInterface.DLL_MapAction(mapper, wallX, firstY, 0, opponent, false, true, 0);
                EngineInterface.DLL_MapAction(mapper, wallX, firstY, 0, opponent, false, true, 1);
                for (int y = firstY; y <= lastY; y++)
                    EngineInterface.DLL_MapAction(mapper, wallX, y, 0, opponent, false, true, 2);
                EngineInterface.DLL_MapAction(mapper, wallX, lastY, 0, opponent, false, true, 3);
                MainControls.instance.StopAllPlacement();
                EditorDirector.instance.SetEditorPlayerID(owner);
                return true;
            });
            yield return run.WaitForTicks(mission, 30);
            note(InEditorSimulation(run, mission, () =>
            {
                for (int y = wallY - WallHalfLength; y <= wallY + WallHalfLength; y++)
                {
                    int tile = Tile(wallX, y);
                    var flags = Tiles.GetTilePropertyFlag(tile);
                    Require((flags & (TilePropertyFlag.IsWall | TilePropertyFlag.CrenelatedLow |
                        TilePropertyFlag.CrenelatedHigh | TilePropertyFlag.IsStairs)) == TilePropertyFlag.IsWall &&
                        (Tiles.GetWallOwnerLayer()[tile] & 7) + 1 == opponent, $"normal editor wall missing at ({wallX},{y}) flags={flags}");
                }
                Require(PathComponentRefresh.TryRefresh(force: true, out _, out string failure), failure);
                groundRegion = Region(Tile(wallX - 5, wallY));
                crownRegion = Region(Destination);
                before = ReadPortals();
                Require(groundRegion > 0 && crownRegion > 0 && groundRegion != crownRegion && before.Length == 0 &&
                    Pathing.FindNextComponentTowardDestination(owner, groundRegion, crownRegion,
                        PathConnectionQueryMode.ExcludeLadderClimb) == 0,
                    "the editor wall requires distinct regions and a zero-portal disconnected baseline");
                spearman = Spawn(owner, eChimps.CHIMP_TYPE_SPEARMAN, wallX - 5, wallY);
                return $"SLOTLESS_EDITOR_WALL wall={wallX},{wallY} actor={spearman} ground={groundRegion} crown={crownRegion} portals=0";
            }));
            yield return AutomationWait.Until("editor spearman initialized", () => InEditorSimulation(run, mission, () => Read(spearman).Live));
        }

        private T InEditorSimulation<T>(AutomationRun run, MissionContext expected, Func<T> action)
        {
            Require(Thread.CurrentThread.ManagedThreadId == editorUnityThread && expected != null &&
                run.CurrentMission?.SessionId == expected.SessionId && expected.Mode.IsMapEditor && !expected.Mode.IsRealMultiplayer,
                "expected the current local editor mission on Unity");
            editorMonitor ??= typeof(EngineInterface).GetField("threadLock", BindingFlags.NonPublic | BindingFlags.Static);
            Require(editorMonitor?.FieldType == typeof(object) && editorMonitor.IsPrivate, "the engine input monitor changed");
            object monitor = editorMonitor.GetValue(null);
            Require(monitor != null && Monitor.TryEnter(monitor, 100), "the editor simulation monitor is busy or unavailable");
            try
            {
                Require(run.CurrentMission?.SessionId == expected.SessionId && ReferenceEquals(editorMonitor.GetValue(null), monitor) &&
                    Director.instance != null && Director.instance.SimRunning && GameData.Instance.lastGameState != null,
                    "the editor mission or simulation changed before sampling");
                return action();
            }
            finally { Monitor.Exit(monitor); }
        }

        private IEnumerable<AutomationWait> ClickEditorMove(AutomationRun run, string output)
        {
            var mission = run.CurrentMission;
            var player = GamePlayerManagerAPI.Instance;
            int x = wallX, y = wallY + 3;
            Require(MainViewModel.Instance.IsMapEditorMode && MainViewModel.Instance.MEMode == 1 &&
                MainControls.instance.CurrentAction == 0, "the native editor must be in castle/troop mode without a placement tool");
            Require(player.SetSelectedChimps(new List<int> { spearman.Id }), "editor spearman selection refused");
            player.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x, y));
            int tribe = 0, primaryPre = 0, primaryPost = 0;
            long result = 0;
            bool wrongTarget = false;
            using var observer = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (tribe == 0 || args.TribeId != tribe)
                    return;
                if (args.Phase == EventHookPhase.Pre)
                {
                    primaryPre++;
                    wrongTarget |= (args.TileX, args.TileY) != (x, y);
                }
                else if (args.Phase == EventHookPhase.Post)
                {
                    primaryPost++;
                    result = args.ReturnValue;
                }
            });
            using (var input = new LadderMapInput(x, y))
            {
                yield return AutomationWait.Until("native editor cursor and exact selected Spearman", () =>
                    InEditorSimulation(run, mission, () =>
                    {
                        tribe = ReadSelectedAttackerTribe(spearman);
                        if (tribe == 0 || !CursorMatches(x, y))
                            return false;
                        input.Click();
                        return true;
                    }));
                yield return AutomationWait.Until("native group move from the editor map click", () =>
                    input.ClickConsumed && InEditorSimulation(run, mission, () => primaryPost > 0));
            }
            Require(primaryPre == 1 && primaryPost == 1 && result == 1 && !wrongTarget,
                "the editor needs exactly one accepted native Move to the original tile from the click");
            note($"SLOTLESS_EDITOR_CLICK session={mission.SessionId} actor={spearman} tribe={tribe} destination={x},{y} " +
                $"native={primaryPre}/{primaryPost} result={result}");

            Observation entry = default;
            yield return AutomationWait.Until("positive private editor climb on the original ladder", () =>
                InEditorSimulation(run, mission, () =>
                {
                    var state = Read(spearman);
                    Require(state.Live && state.Region == groundRegion && ReadPortals().Length == 0 && primaryPre == 1,
                        $"the editor actor left the approach before climbing, received a new move or acquired a native portal: {state}");
                    if (!state.Climbing || state.Progress <= 0)
                        return false;
                    entry = ReadEditorClimb(1, out uint serial);
                    note($"SLOTLESS_EDITOR_CLIMB actor={spearman} ladder={ladder} portals=0 nativeSlot=0 privateSerial={serial} {entry}");
                    return true;
                }));
            if (output != null)
            {
                foreach (var wait in SaveEditorClimb(run, mission, output, entry))
                    yield return wait;
                yield break;
            }
            foreach (var wait in FinishEditorOrder(run, mission, entry, () => primaryPre - 1, "SLOTLESS_EDITOR_ARRIVAL"))
                yield return wait;
        }

        private IEnumerable<AutomationWait> SaveEditorClimb(AutomationRun run, MissionContext mission, string output, Observation entry)
        {
            var binding = VersionedSaveData.GetAtomicWriteBinding(PreCaptureSaveRoute.EditorMap, out string reason);
            Require(binding == AtomicSaveRouteBinding.FrameworkBound && NativeWorldRestoreEvents.IsAvailable,
                $"the editor save or pre-tick restore is unavailable: {binding} {reason}");
            Require(!File.Exists(output), "the run-owned editor output already exists");
            Director.instance.SetPausedState(true);
            yield return AutomationWait.Until("quiescent director for the editor map save", () => Director.instance.SafeToSave());
            Director.instance.FinishedSaving();
            sourceSession = mission.SessionId;
            var checkpoint = InEditorSimulation(run, mission, () =>
            {
                var state = ReadEditorClimb(entry.Progress, out uint serial);
                return (state, serial);
            });
            savedTransition = checkpoint.state;
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            Require(EngineInterface.SaveSaveGame(output, screen.x, screen.y, centreX, centreY, false, false, true),
                "the ordinary editor .map writer returned failure");
            Require(File.Exists(output) && new FileInfo(output).Length > 0, "the editor .map is missing or empty");
            var paused = InEditorSimulation(run, mission, () => ReadEditorClimb(savedTransition.Progress, out _));
            Require(paused.Tick == savedTransition.Tick && paused.Progress == savedTransition.Progress,
                $"the editor did not hold the climb while saving: {savedTransition} -> {paused}");
            savedHash = ReadSaveHash(output);
            note($"SLOTLESS_EDITOR_SAVED sourceSession={sourceSession} source={mission.FilePath} file={output} bytes={new FileInfo(output).Length} " +
                $"sha256={savedHash} actor={spearman} ladder={ladder} destination={wallX},{wallY + 3} portals=0 " +
                $"nativeSlot=0 privateSerial={checkpoint.serial} {savedTransition}");
        }

        private IEnumerable<AutomationWait> ReloadEditorClimb(AutomationRun run, string path)
        {
            Require(ReadSaveHash(path) == savedHash, "the exact editor save changed before reload");
            int newGroupOrders = 0;
            using var observer = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && IsClimberTribe(args.TribeId))
                    newGroupOrders++;
            });
            foreach (var wait in LoadEditor(run, path))
                yield return wait;
            var mission = run.CurrentMission;
            Require(mission.SessionId != sourceSession, "the exact editor archive needs a new session");
            var restored = InEditorSimulation(run, mission, () =>
            {
                var state = ReadEditorClimb(savedTransition.Progress, out uint serial);
                return (state, serial);
            });
            note($"SLOTLESS_EDITOR_RESTORED loadedSession={mission.SessionId} sourceSession={sourceSession} file={mission.FilePath} " +
                $"actor={spearman} ladder={ladder} portals=0 nativeSlot=0 privateSerial={restored.serial} {restored.state}");
            foreach (var wait in FinishEditorOrder(run, mission, restored.state, () => newGroupOrders, "SLOTLESS_EDITOR_SAVE_ARRIVAL"))
                yield return wait;
            Require(ReadSaveHash(path) == savedHash, "the exact editor save changed during reload");
        }

        private unsafe Observation ReadEditorClimb(int minimumProgress, out uint serial)
        {
            var state = Read(spearman);
            Require(UnitAccess.TryGetById(spearman.Id, out GameUnit* unit, out _) &&
                state.Live && state.Climbing && state.Progress >= minimumProgress && state.Tile == installedFoot &&
                state.Region == groundRegion && ReadPortals().Length == 0 &&
                unit->r_SelectedConnectionRecordId == 0 && unit->r_SelectedConnectionRecordGlobalId != 0 &&
                unit->r_TargetTilePositionX2 == wallX && unit->r_TargetTilePositionY2 == wallY + 3 &&
                SlotlessLadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry) &&
                geometry.Owner == owner && geometry.Foot == installedFoot && geometry.CrestComponent == crownRegion,
                $"the original editor actor or ladder did not retain a private climb to the original wall goal: {state}");
            serial = unit->r_SelectedConnectionRecordGlobalId;
            return state;
        }

        private IEnumerable<AutomationWait> FinishEditorOrder(AutomationRun run, MissionContext mission, Observation start,
            Func<int> newOrders, string marker)
        {
            Observation arrival = default;
            yield return AutomationWait.Until("the original editor movement reaches the wall tile with zero native portals", () =>
                InEditorSimulation(run, mission, () =>
                {
                    arrival = Read(spearman);
                    Require(arrival.Live && ReadPortals().Length == 0 && newOrders() == 0,
                        $"the editor actor disappeared, acquired a portal or received another group move: {arrival}");
                    Require(!arrival.Climbing || arrival.Progress >= start.Progress, $"the editor climb regressed: {arrival}");
                    return !arrival.Climbing && arrival.Region == crownRegion && arrival.Tile == Destination;
                }));
            Require(arrival.Tick > start.Tick && arrival.Height > start.Height, $"the editor actor did not finish above its climb checkpoint: {arrival}");
            note($"{marker} session={mission.SessionId} actor={spearman} destination={wallX},{wallY + 3} " +
                $"newGroupOrders={newOrders()} portals=0 {arrival}");
        }
    }
}
