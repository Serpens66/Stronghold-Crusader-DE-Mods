using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared;
using APIShared.Patching;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using UnityEngine;

namespace UiAcceptance
{
    // Synthetic input without the real mouse: Noesis hit-test clicks/typing, an engine-boundary
    // map click and (only for the focus test) Win32 minimize/restore of the game window.
    internal static class InputSteps
    {
        internal static void Register()
        {
            Runner.Register("NoesisClick", NoesisClick);
            Runner.Register("NoesisType", NoesisType);
            Runner.Register("MapClick", MapClick);
            Runner.Register("FocusCycle", FocusCycle);
            Runner.Register("Resolution", Resolution);
            Runner.Register("Camera", Camera);
            Runner.Register("Input.VerifyKeyReleaseVeto", VerifyKeyReleaseVeto);
        }

        private static IEnumerable<Wait> VerifyKeyReleaseVeto(Step step)
        {
            const KeyCode key = KeyCode.F13;
            // KeyManager's legacy input state uses idle=0, held=2, released=3.
            const int idle = 0, held = 2, released = 3;
            var keyboard = KeyManager.instance;
            Runner.Require(Runner.Active.Role == "sp" && UiAcceptancePlugin.Missions.Current?.IsEditor == false,
                "key release verification needs a local singleplayer mission");
            Runner.Require(keyboard != null && !keyboard.HotKeySelectorMode && !Input.GetKey(key),
                "the normal KeyManager input path is unavailable or the test key is physically down");
            var values = ReadKeyArray(keyboard, "values");
            var states = ReadKeyArray(keyboard, "keys");
            int index = Array.IndexOf(values, (int)key);
            Runner.Require(index >= 0 && Array.LastIndexOf(values, (int)key) == index && states.Length == values.Length,
                "the test key does not resolve to exactly one key-state slot");

            foreach (bool veto in new[] { false, true, false })
            {
                Runner.Require(states[index] == idle && !keyboard.IsKeyReleased(key) && !Input.GetKey(key),
                    "the test key is not idle");
                var events = new List<(EventHookPhase Phase, bool Result, int State, int Frame)>();
                using (InputR3EventHooks.OnKeyUp.Observable.Subscribe(args =>
                {
                    if (args.Key != key) return;
                    events.Add((args.Phase, args.Result, states[index], Time.frameCount));
                    if (veto && args.Phase == EventHookPhase.Pre) args.Result = false;
                }))
                {
                    try
                    {
                        // Seed the preceding held state. The next real Unity Update detects release,
                        // publishes Pre/Post through SE and applies any veto before this reader runs.
                        states[index] = held;
                        yield return new Until("the real KeyManager release events", () => events.Count >= 2);
                        int frame = Time.frameCount;
                        bool visible = keyboard.IsKeyReleased(key);
                        Runner.Require(events.Count == 2 &&
                            events[0] == (EventHookPhase.Pre, true, released, frame) &&
                            events[1] == (EventHookPhase.Post, !veto, released, frame) &&
                            states[index] == (veto ? idle : released) && visible == !veto,
                            $"unexpected key release: veto={veto}, frame={frame}, state={states[index]}, visible={visible}, " +
                            $"events={string.Join(", ", events)}");
                        AcceptLog.Info($"INPUT_KEY_RELEASE key={key} veto={veto} frame={frame} " +
                            $"state={states[index]} visible={visible} events={string.Join(", ", events)}");
                    }
                    finally { states[index] = idle; }
                }
                yield return NextFrame.Instance;
            }
        }

        private static int[] ReadKeyArray(KeyManager keyboard, string name)
        {
            var field = typeof(KeyManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            return field?.GetValue(keyboard) as int[] ??
                throw new StepFailure("KeyManager key-state array is unavailable: " + name);
        }

        // The same public engine/map commands Vanilla's rotate and flatten keys use.
        private static IEnumerable<Wait> Camera(Step step)
        {
            switch (step.Arg(0))
            {
                case "rotate-left": GameMap.instance.RotateMapLeft(); break;
                case "rotate-right": GameMap.instance.RotateMapRight(); break;
                case "flatten": EngineInterface.toggleFlattenedLandscapeMode(); break;
                default: throw new StepFailure("Camera expects rotate-left|rotate-right|flatten");
            }
            yield return new Delay(800);
        }

        // NoesisView (Noesis Unity component) exposes the injection methods itself.
        private static NoesisView NoesisView() => FatControler.instance?.NGview ?? throw new StepFailure("no Noesis view");

        // Move, press and release within one frame so the real cursor cannot move the hit point between them.
        private static IEnumerable<Wait> NoesisClick(Step step)
        {
            Noesis.FrameworkElement element = null;
            yield return new Until("element " + step.Arg(0), () => (element = GameXAMLManagerAPI.Instance.FindGlobalElement(step.Arg(0))) != null && element.IsVisible);
            foreach (var wait in ClickElement(element, step.Arg(0))) yield return wait;
        }

        // A left click in the element's middle, sent to Noesis directly (the Windows cursor stays where it is).
        internal static IEnumerable<Wait> ClickElement(Noesis.FrameworkElement element, string name)
        {
            Noesis.Point center = element.PointToScreen(new Noesis.Point((float)element.ActualWidth / 2, (float)element.ActualHeight / 2));
            int x = (int)center.X, y = (int)center.Y;
            NoesisView view = NoesisView();
            view.MouseMove(x, y);
            view.MouseButtonDown(x, y, Noesis.MouseButton.Left);
            view.MouseButtonUp(x, y, Noesis.MouseButton.Left);
            AcceptLog.Info("NOESIS_CLICK " + name + " at " + x + "," + y);
            yield return new Delay(200);
        }

        private static IEnumerable<Wait> NoesisType(Step step)
        {
            NoesisView view = NoesisView();
            foreach (char c in step.Arg(0)) { view.Char(c); yield return NextFrame.Instance; }
        }

        // One left click on a game tile: preDLLCallActions publishes the tile, getMouseStateForEngine
        // the button state (1 = down, then 3 = up). Priority.First lets Spectator's own postfixes see it.
        // Vanilla's overNoesisUI (EditorDirector.Update, FatControler.overNoesisGUI) hit-tests Noesis at the real Windows
        // cursor (Input.mousePosition), which a map click does not move. During the click the preDLLCallActions postfix
        // clears it for that pass, as a real click on the map would; otherwise the result depends on where the user's
        // cursor happens to be, and on a hidden desktop it always counts as over the UI.
        private static int clickX = -1, clickY = -1, clickState;
        private static bool rightClick, shiftClick, interruptUnitPick;
        private static (int X, int Y, int Mapper, int Owner)? buildingHover;
        private static bool synchronizeBuildingCursor;
        private static readonly FieldInfo MouseTileMapVector = AccessTools.Field(typeof(MainControls), "mouseTileMapVector");
        private static readonly FieldInfo MouseOffWorld = AccessTools.Field(typeof(MainControls), "offWorld");
        private static (int X, int Y)? mapHover;
        private static int mapHoverUnit;
        private static bool mapHoverUnitPicked, previousPassPickedHoverUnit;
        private static bool? mapHoverTopHalf;
        private static readonly FieldInfo MapTroopVisuals = AccessTools.Field(typeof(GameMap), "chimps");
        private static int? previousMapBuildingDepth;

        // Deterministic hover/click: EditorDirector.Update (Unity main thread) rewrites underCursorChimpList,
        // lastTroopOverDepth and shiftPressed every frame without EngineInterface.threadLock, so a value written
        // by the preDLLCallActions prefix can be replaced before the engine thread reads it. Transpilers swap the
        // engine-thread reads (preDLLCallActions: underCursorChimpList; run: shiftPressed, mouseTileClickDepth,
        // lastTroopOverDepth) for helpers that return this pass's synthetic values while a test hover/click is
        // armed and otherwise the unchanged field. All pass state below is written and read only on the engine
        // thread inside one EngineInterface.run pass (threadLock held); ClickTile touches it under the same lock.
        private const int ExposedGroundClickDepth = short.MinValue + 1 + 49;
        private static readonly AccessTools.FieldRef<EditorDirector, int[]> UnderCursorField =
            AccessTools.FieldRefAccess<EditorDirector, int[]>("underCursorChimpList");
        private static readonly HashSet<string> deterministicReads = new HashSet<string>();
        private static int[] passPicked;
        private static int passDepth;
        private static bool passGroundDepth;
        // Click depth of a hovered unit on a building tile (e.g. a Keep roof); null when not derived this pass.
        private static int? passBuildingDepth;
        // Outcome of the last synthetic unit pick (diagnostics for hover misses).
        internal static string LastPick => tracePick;

        // Per-click diagnostics, only for clicks made while a map hover is armed: one line per engine pass.
        private const int ClickTraceTailPasses = 2, ClickTraceCapacity = 64;
        private static List<string> clickTrace;
        private static int clickCycle, clickTracePass, clickTraceTail;
        private static bool tracingPass, traceShift;
        private static string tracePick, traceSelection;
        private static (int X, int Y) traceTile;
        private static int traceClickDepth;

        // overTopHalf: fixed GameMap.overTopHalf for this hover (DLL_TroopSelection arg 12, native byte 0x2D4D78).
        // Unity derives it from the real OS cursor over the structure sprite; on a wall the native hover uses it for
        // mixed selections (0x8E8A8: mode-0 move query only with the upper half). null keeps the Unity value.
        internal static void HoverMapTile(int x, int y, bool? overTopHalf = null)
        {
            EnsureMapInput();
            mapHover = (x, y);
            mapHoverUnit = 0;
            previousPassPickedHoverUnit = false;
            mapHoverTopHalf = overTopHalf;
        }

        internal static void HoverMapUnit(int x, int y, int unitId)
        {
            HoverMapTile(x, y);
            mapHoverUnit = unitId;
        }

        internal static void ClearMapHover()
        {
            if (previousMapBuildingDepth.HasValue && MainControls.instance != null)
                MainControls.instance.mouseTileClickDepth = previousMapBuildingDepth.Value;
            previousMapBuildingDepth = null;
            mapHover = null;
            mapHoverUnit = 0;
            mapHoverTopHalf = null;
        }
        private static bool patched;
        internal static int BuildingHoverCalls { get; private set; }
        internal static int BuildingHoverStatus { get; private set; }
        private static IEnumerable<Wait> MapClick(Step step) => ClickTile(step.Int(0), step.Int(1));

        internal static IEnumerable<Wait> ClickTile(int x, int y, bool rightButton = false, bool shift = false,
            bool missUnitPickAfterPress = false)
        {
            EnsureMapInput();
            EditorDirector director;
            bool previousShift, released = false;
            int cycle = 0;
            lock (HuntSteps.Engine())
            {
                director = EditorDirector.instance;
                previousShift = director != null && director.shiftPressed;
                clickX = x; clickY = y; rightClick = rightButton; shiftClick = shift;
                clickState = 1;
                interruptUnitPick = missUnitPickAfterPress;
                if (mapHover.HasValue)
                {
                    cycle = ++clickCycle;
                    clickTrace = new List<string>();
                    clickTracePass = 0;
                    clickTraceTail = ClickTraceTailPasses;
                }
                else clickTrace = null;
            }
            try
            {
                // At high speed the engine can read down and up between rendered frames.
                yield return new Until("engine read the button-down", () => clickState != 1);
                yield return new Until("engine read the button-up", () => clickState == 0);
                Runner.Require(!interruptUnitPick, "the requested unit pick interruption did not occur");
                released = true;
            }
            finally
            {
                // Reading the release precedes preDLLCallActions' postfix and DLL_RunTick.
                // Leave Shift armed until that entire engine pass has consumed the release.
                lock (HuntSteps.Engine())
                {
                    clickX = clickY = -1;
                    clickState = 0;
                    shiftClick = false;
                    interruptUnitPick = false;
                    if (shift && director != null) director.shiftPressed = previousShift;
                }
                if (!released) FlushClickTrace(cycle, "aborted");
            }
            // The tail passes after the release show the cursor feedback after the issuing tick.
            yield return new Delay(200);
            FlushClickTrace(cycle, "released");
        }

        private static void FlushClickTrace(int cycle, string outcome)
        {
            List<string> lines;
            lock (HuntSteps.Engine())
            {
                lines = clickTrace;
                clickTrace = null;
            }
            if (lines == null || cycle == 0) return;
            AcceptLog.Info($"INPUT_CLICK_TRACE cycle={cycle} outcome={outcome} passes={lines.Count}" +
                (lines.Count >= ClickTraceCapacity ? " (truncated)" : ""));
            foreach (string line in lines) AcceptLog.Info($"INPUT_CLICK_TRACE cycle={cycle} {line}");
        }

        internal static void HoverBuilding(int x, int y, int mapper, int owner, bool synchronizeCursor = false)
        {
            if (synchronizeCursor)
                Runner.Require(MouseTileMapVector?.FieldType == typeof(Vector3Int) && MouseOffWorld?.FieldType == typeof(bool),
                    "the managed building cursor contract has changed");
            EnsureMapInput();
            BuildingHoverCalls = 0;
            BuildingHoverStatus = int.MinValue;
            synchronizeBuildingCursor = synchronizeCursor;
            buildingHover = (x, y, mapper, owner);
        }

        internal static void ClearHoverTile() => buildingHover = null;

        private static readonly FieldInfo UnderCursorList = AccessTools.Field(typeof(EditorDirector), "underCursorChimpList");
        private static readonly FieldInfo TroopDepth = AccessTools.Field(typeof(EditorDirector), nameof(EditorDirector.lastTroopOverDepth));
        private static readonly FieldInfo ShiftPressed = AccessTools.Field(typeof(EditorDirector), nameof(EditorDirector.shiftPressed));
        private static readonly FieldInfo TileClickDepth = AccessTools.Field(typeof(MainControls), nameof(MainControls.mouseTileClickDepth));
        private static MethodInfo PreDll => AccessTools.Method(typeof(EditorDirector), "preDLLCallActions");
        private static MethodInfo EngineRun => AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.run), new[] { typeof(bool) });

        private static void EnsureMapInput()
        {
            if (!patched)
            {
                // Set first: a failed validation must not install the prefix/postfix twice on a later call.
                patched = true;
                var harmony = UiAcceptancePlugin.Harmony;
                // Validate the original IL before patching so a changed game fails here instead of silently racing.
                // preDLLCallActions: the two reads of `underCursorChimpList == null ? new int[0] : underCursorChimpList`.
                // run: exactly one read each, all inside the DLL_RunTick argument list.
                ReplaceFieldReads(PatchProcessor.GetOriginalInstructions(PreDll), PreDll);
                ReplaceFieldReads(PatchProcessor.GetOriginalInstructions(EngineRun), EngineRun);
                harmony.Patch(PreDll,
                    prefix: new HarmonyMethod(typeof(InputSteps), nameof(PickMapHoverUnit)) { priority = Priority.First },
                    postfix: new HarmonyMethod(typeof(InputSteps), nameof(AfterPreDll)) { priority = Priority.First },
                    transpiler: new HarmonyMethod(typeof(InputSteps), nameof(TranspileFieldReads)));
                harmony.Patch(AccessTools.Method(typeof(EditorDirector), "getMouseStateForEngine"),
                    postfix: new HarmonyMethod(typeof(InputSteps), nameof(AfterMouseState)) { priority = Priority.First });
                // Read-only diagnostics; TroopSelection is called only from preDLLCallActions.
                harmony.Patch(AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.TroopSelection)),
                    prefix: new HarmonyMethod(typeof(InputSteps), nameof(ObserveTroopSelection)) { priority = Priority.Last });
                harmony.Patch(EngineRun, transpiler: new HarmonyMethod(typeof(InputSteps), nameof(TranspileFieldReads)));
            }
            // SafeTranspiler reports every rebuild; a later rebuild that dropped the edit fails the next click.
            lock (deterministicReads)
                Runner.Require(deterministicReads.Contains(PreDll.Name) && deterministicReads.Contains(EngineRun.Name),
                    "deterministic map-input reads are not installed (see the Patching error in the log)");
        }

        private static IEnumerable<CodeInstruction> TranspileFieldReads(MethodBase __originalMethod, IEnumerable<CodeInstruction> instructions) =>
            SafeTranspiler.Run(UiAcceptancePlugin.Guid, "map-input-" + __originalMethod.Name, instructions,
                code => ReplaceFieldReads(code, __originalMethod), UiAcceptancePlugin.Log, applied =>
                {
                    lock (deterministicReads)
                    {
                        if (applied) deterministicReads.Add(__originalMethod.Name);
                        else deterministicReads.Remove(__originalMethod.Name);
                    }
                });

        // Each `ldfld F` (stack: owner -> value) becomes `call Helper(owner) -> value` on the same instruction,
        // so labels, exception blocks and the stack shape stay exactly as in the original.
        private static List<CodeInstruction> ReplaceFieldReads(IEnumerable<CodeInstruction> instructions, MethodBase method)
        {
            var code = instructions.ToList();
            if (method.Name == "preDLLCallActions")
                ReplaceFieldRead(code, UnderCursorList, nameof(UnderCursorForPass), 2);
            else if (method.Name == nameof(EngineInterface.run))
            {
                ReplaceFieldRead(code, ShiftPressed, nameof(ShiftForTick), 1);
                ReplaceFieldRead(code, TileClickDepth, nameof(ClickDepthForTick), 1);
                ReplaceFieldRead(code, TroopDepth, nameof(TroopDepthForTick), 1);
            }
            else throw new InvalidOperationException("unexpected map-input transpiler target " + method.Name);
            return code;
        }

        private static void ReplaceFieldRead(List<CodeInstruction> code, FieldInfo field, string helper, int count)
        {
            if (field == null) throw new MissingFieldException("map-input field for " + helper);
            var sites = code.Where(instruction => instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, field)).ToArray();
            if (sites.Length != count)
                throw new InvalidOperationException($"{field.DeclaringType?.Name}.{field.Name} has {sites.Length} reads, expected {count}");
            var target = typeof(InputSteps).GetMethod(helper, BindingFlags.Static | BindingFlags.NonPublic) ??
                throw new MissingMethodException(nameof(InputSteps), helper);
            foreach (var site in sites)
            {
                site.opcode = OpCodes.Call;
                site.operand = target;
            }
        }

        // preDLLCallActions copies this array for EngineInterface.TroopSelection.
        private static int[] UnderCursorForPass(EditorDirector director) =>
            mapHoverUnitPicked ? passPicked : UnderCursorField(director);

        // The DLL_RunTick arguments, evaluated in this order after preDLLCallActions has returned.
        private static bool ShiftForTick(EditorDirector director)
        {
            bool value = director.shiftPressed || (clickX >= 0 && shiftClick);
            if (tracingPass) traceShift = value;
            return value;
        }

        private static int ClickDepthForTick(MainControls controls)
        {
            int value = !mapHoverUnitPicked ? controls.mouseTileClickDepth : passGroundDepth ? ExposedGroundClickDepth :
                passBuildingDepth ?? controls.mouseTileClickDepth;
            if (tracingPass) traceClickDepth = value;
            return value;
        }

        private static int TroopDepthForTick(EditorDirector director)
        {
            int field = director.lastTroopOverDepth;
            int value = mapHoverUnitPicked ? passDepth : field;
            if (tracingPass) RecordTracePass(value, field);
            return value;
        }

        private static void RecordTracePass(int depth, int fieldDepth)
        {
            if (clickTrace == null || clickTrace.Count >= ClickTraceCapacity) return;
            string feedback;
            try { feedback = PathfindingHoverSteps.ReadCursorFeedback().ToString(); }
            catch (Exception error) { feedback = "unavailable: " + error.Message; }
            clickTrace.Add($"pass={++clickTracePass} at={DateTime.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture)} " +
                $"tick={Volatile.Read(ref UiAcceptancePlugin.Ticks)} click={clickState}/{(clickX >= 0 ? $"{clickX},{clickY}" : "off")} " +
                $"hoverUnit={mapHoverUnit} pick={tracePick} selection={traceSelection ?? "not-called"} " +
                $"tile={traceTile} shift={traceShift} clickDepth={traceClickDepth} troopDepth={depth} fieldDepth={fieldDepth} " +
                $"feedbackBeforeTick={feedback}");
        }

        private static void ObserveTroopSelection(int mouseState, bool rightDown, bool rightUp, int[] selectedChimps, int[] underCursorChimps,
            ref bool overTopHalf)
        {
            if (mapHover.HasValue && mapHoverTopHalf is bool fixedHalf) overTopHalf = fixedHalf;
            if (!tracingPass) return;
            traceSelection = $"mouse={mouseState} rightDown={rightDown} rightUp={rightUp} selected={Ids(selectedChimps)} underCursor={Ids(underCursorChimps)} " +
                $"overTopHalf={overTopHalf}";
        }

        private static string Ids(int[] ids) => ids == null ? "null" : "[" + string.Join(",", ids) + "]";

        private static unsafe void PickMapHoverUnit(EditorDirector __instance, ref int[] ___underCursorChimpList)
        {
            previousPassPickedHoverUnit = mapHoverUnitPicked && passPicked?.Length > 0;
            mapHoverUnitPicked = false;
            passPicked = null;
            passGroundDepth = false;
            passBuildingDepth = null;
            tracingPass = clickTrace != null && (clickX >= 0 || clickTraceTail-- > 0);
            traceSelection = null;
            tracePick = "tile-hover";
            if (mapHoverUnit == 0) return;
            if (interruptUnitPick && clickState == 3)
            {
                interruptUnitPick = false;
                mapHoverUnitPicked = true;
                passPicked = Array.Empty<int>();
                passDepth = short.MinValue + 1;
                tracePick = "test-pick-interruption";
                return;
            }
            var camera = UnityEngine.Camera.main;
            tracePick = "unit-not-drawn";
            if (GameMap.instance == null || camera == null ||
                !(MapTroopVisuals?.GetValue(GameMap.instance) is Dictionary<int, Chimp> drawn) ||
                !drawn.TryGetValue(mapHoverUnit, out Chimp actor)) return;
            // Same body-center input as Relay.PickCheck. The API position alone points at the sprite foot.
            var screen = camera.WorldToScreenPoint(actor.position + new Vector3(0, actor.bodyHeight / 2f, 0));
            var center = new Vector2(screen.x, screen.y);
            var margin = new Vector2(12f, 12f);
            int[] picked = null;
            int depth = -1;
            try
            {
                GameMap.instance.grabTroopsOnScreen(center - margin, center + margin, ref picked, center, ref depth);
            }
            catch (InvalidOperationException failure) when (failure.Message.IndexOf("Collection was modified", StringComparison.Ordinal) >= 0)
            {
                // The render thread changed the visual list. Leave this tick to the normal picker and retry next tick.
                tracePick = "visuals-changed";
                return;
            }
            if (picked == null || picked.Length == 0 || picked[0] != mapHoverUnit)
            {
                tracePick = $"foreign-first list={Ids(picked)} depth={depth}";
                return;
            }
            tracePick = "unit-dead";
            if (!UnitAccess.TryGetById(mapHoverUnit, out var unit, out _) || unit == null ||
                !UnitAccess.IsReallyAlive(unit)) return;
            // These are the real managed picker outputs consumed by TroopSelection and DLL_RunTick respectively.
            // The fields are still written for any other reader; the transpiled engine reads use the pass copies.
            mapHoverUnitPicked = true;
            passPicked = picked;
            passDepth = depth;
            mapHover = (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
            ___underCursorChimpList = picked;
            __instance.lastTroopOverDepth = depth;
            if (tracingPass) tracePick = $"picked list={Ids(picked)} depth={depth}";
            if (mapHover is { } tile && MainControls.instance != null)
            {
                var tiles = GameTileManagerAPI.Instance;
                if (tiles.GetTileBuildingId(tiles.GetTileId(tile.X, tile.Y)) == 0)
                {
                    // This synthetic cursor is on exposed ground. Discard the real OS cursor's building depth;
                    // EngineInterface.run passes mouseTileClickDepth minus 49 to the native object picker.
                    previousMapBuildingDepth ??= MainControls.instance.mouseTileClickDepth;
                    MainControls.instance.mouseTileClickDepth = ExposedGroundClickDepth;
                    passGroundDepth = true;
                }
                else
                {
                    // A unit on a building (Keep roof): the real cursor at the unit's body centre would report the
                    // building sprite's depth there (MainControls.computeMouseMapPosition, default branch). Derive that
                    // depth for the same screen point instead of the real OS cursor's depth elsewhere (run 043: the
                    // unit on the AI Keep roof lost the native pick to the Keep).
                    Vector3 mapVector = Vector3.zero;
                    Vector3Int tileVector = default;
                    int clickDepth = -32767;
                    GameMap.instance.CalcMapTileFromMousePos(new Vector3(screen.x, screen.y, 0f), ref mapVector, ref tileVector, ref clickDepth);
                    previousMapBuildingDepth ??= MainControls.instance.mouseTileClickDepth;
                    MainControls.instance.mouseTileClickDepth = clickDepth;
                    passBuildingDepth = clickDepth;
                    if (tracingPass) tracePick += $" buildingDepth={clickDepth}";
                }
            }
        }

        private static void AfterPreDll(EditorDirector __instance, ref int mouseOverX, ref int mouseOverY, ref bool ___overNoesisUI)
        {
            ApplyPreDll(__instance, ref mouseOverX, ref mouseOverY, ref ___overNoesisUI);
            if (tracingPass) traceTile = (mouseOverX, mouseOverY);
        }

        private static void ApplyPreDll(EditorDirector __instance, ref int mouseOverX, ref int mouseOverY, ref bool ___overNoesisUI)
        {
            if (buildingHover is { } hover)
            {
                // The Vanilla hover action runs under the engine lock immediately before rendering the native frame.
                mouseOverX = hover.X; mouseOverY = hover.Y;
                if (synchronizeBuildingCursor)
                {
                    GameMap.instance.mapGameTileToTilemapCoord(hover.X, hover.Y, out int mapX, out int mapY);
                    var controls = MainControls.instance;
                    MouseTileMapVector.SetValue(controls, new Vector3Int(mapX, mapY, 0));
                    MouseOffWorld.SetValue(controls, false);
                    controls.overGUI = false;
                    ___overNoesisUI = false;
                }
                BuildingHoverStatus = EngineInterface.DLL_MapAction(hover.Mapper, hover.X, hover.Y, 0, hover.Owner,
                    inGameNotMapEditor: true, constructingOnly: true, mouseState: 0);
                BuildingHoverCalls++;
            }
            if (mapHover is { } tile)
            {
                ___overNoesisUI = false;
                mouseOverX = tile.X; mouseOverY = tile.Y;
            }
            if (clickX < 0) return;
            if (shiftClick) __instance.shiftPressed = true;
            ___overNoesisUI = false;
            (mouseOverX, mouseOverY) = mapHoverUnitPicked && mapHover is { } unitTile ? unitTile : (clickX, clickY);
        }

        private static void AfterMouseState(ref int __result, ref bool rightDown, ref bool rightUp)
        {
            // After a picker miss, give the native input pipeline one complete pass over the
            // recovered unit before injecting button-up.
            if (clickX < 0 || clickState == 0 ||
                (mapHoverUnit != 0 && (!mapHoverUnitPicked || passPicked?.Length == 0 ||
                    (clickState == 3 && !previousPassPickedHoverUnit))))
            {
                if (mapHover.HasValue)
                {
                    __result = 0;
                    rightDown = rightUp = false;
                }
                return;
            }
            __result = rightClick ? 0 : clickState;
            if (rightClick)
            {
                rightDown = clickState == 1;
                rightUp = clickState == 3;
            }
            clickState = clickState == 1 ? 3 : 0;
        }

        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);

        // The game's own top-level window, independent of which window currently has focus (the user
        // may keep working on the PC). Restoring re-activates the game only if it was in front before.
        private static IEnumerable<Wait> FocusCycle(Step step)
        {
            IntPtr window = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
            Runner.Require(window != IntPtr.Zero, "game main window not found");
            bool wasForeground = GetForegroundWindow() == window;
            long from = AcceptLog.Position;
            ShowWindow(window, 6); // SW_MINIMIZE
            yield return new Delay(step.Int(0, 1500));
            ShowWindow(window, wasForeground ? 9 : 4); // SW_RESTORE, else SW_SHOWNOACTIVATE
            yield return new Until("window restored", () => !IsIconic(window));
            yield return new Delay(1500);
            IntPtr after = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
            Runner.Require(after == window, "main window changed after the focus cycle");
            int recovery = AcceptLog.Count(from, new System.Text.RegularExpressions.Regex("after two rendered frames"));
            AcceptLog.Info("FOCUS_CYCLE window=0x" + window.ToInt64().ToString("X") + " wasForeground=" + wasForeground +
                " focused=" + Application.isFocused + " recoveryMarkers=" + recovery + " screen=" + Screen.width + "x" + Screen.height);
        }

        // args: width, height, [set|check]. Logs the effective mode and the settings.cfg values; a
        // deviation is a FAIL with details (windowed mode may ignore FullWidth/FullHeight).
        // "cfg" as the only argument expects the FullWidth/FullHeight the runner wrote into settings.cfg.
        private static IEnumerable<Wait> Resolution(Step step)
        {
            int width, height;
            if (step.Arg(0) == "cfg")
            {
                width = height = -1;
                foreach (string line in System.IO.File.ReadAllLines(System.IO.Path.Combine(Application.persistentDataPath, "settings.cfg")))
                {
                    if (line.StartsWith("FullWidth:")) width = int.Parse(line.Substring(10));
                    if (line.StartsWith("FullHeight:")) height = int.Parse(line.Substring(11));
                }
                Runner.Require(width > 0 && height > 0, "settings.cfg has no FullWidth/FullHeight");
            }
            else { width = step.Int(0); height = step.Int(1); }
            if (step.Arg(2, "check") == "set") Screen.SetResolution(width, height, Screen.fullScreenMode);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 5000 && !(Screen.width == width && Screen.height == height))
                yield return NextFrame.Instance;
            string configured = "unknown";
            try
            {
                string file = System.IO.Path.Combine(Application.persistentDataPath, "settings.cfg");
                var values = new List<string>();
                foreach (string line in System.IO.File.ReadAllLines(file))
                    if (line.StartsWith("FullWidth:") || line.StartsWith("FullHeight:") || line.StartsWith("FullscreenType:")) values.Add(line);
                configured = string.Join(" ", values);
            }
            catch (Exception error) { configured = "unreadable: " + error.Message; }
            string detail = "screen=" + Screen.width + "x" + Screen.height + " mode=" + Screen.fullScreenMode +
                " display=" + Screen.currentResolution.width + "x" + Screen.currentResolution.height + " cfg=" + configured;
            AcceptLog.Info("RESOLUTION expected=" + width + "x" + height + " " + detail);
            Runner.Require(Screen.width == width && Screen.height == height, "resolution deviates: " + detail);
        }
    }
}
