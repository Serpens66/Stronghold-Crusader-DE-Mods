using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using APIShared;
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
        private static bool rightClick, shiftClick;
        private static (int X, int Y, int Mapper, int Owner)? buildingHover;
        private static bool synchronizeBuildingCursor;
        private static readonly FieldInfo MouseTileMapVector = AccessTools.Field(typeof(MainControls), "mouseTileMapVector");
        private static readonly FieldInfo MouseOffWorld = AccessTools.Field(typeof(MainControls), "offWorld");
        private static (int X, int Y)? mapHover;
        private static int mapHoverUnit;
        private static bool mapHoverUnitPicked;
        private static readonly FieldInfo MapTroopVisuals = AccessTools.Field(typeof(GameMap), "chimps");
        private static int? previousMapBuildingDepth;

        internal static void HoverMapTile(int x, int y)
        {
            EnsureMapInput();
            mapHover = (x, y);
            mapHoverUnit = 0;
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
        }
        private static bool patched;
        internal static int BuildingHoverCalls { get; private set; }
        internal static int BuildingHoverStatus { get; private set; }
        private static IEnumerable<Wait> MapClick(Step step) => ClickTile(step.Int(0), step.Int(1));

        internal static IEnumerable<Wait> ClickTile(int x, int y, bool rightButton = false, bool shift = false)
        {
            EnsureMapInput();
            EditorDirector director;
            bool previousShift;
            lock (HuntSteps.Engine())
            {
                director = EditorDirector.instance;
                previousShift = director != null && director.shiftPressed;
                clickX = x; clickY = y; rightClick = rightButton; shiftClick = shift;
                clickState = 1;
            }
            try
            {
                // At high speed the engine can read down and up between rendered frames.
                yield return new Until("engine read the button-down", () => clickState != 1);
                yield return new Until("engine read the button-up", () => clickState == 0);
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
                    if (shift && director != null) director.shiftPressed = previousShift;
                }
            }
            yield return new Delay(200);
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

        private static void EnsureMapInput()
        {
            if (!patched)
            {
                var harmony = UiAcceptancePlugin.Harmony;
                harmony.Patch(AccessTools.Method(typeof(EditorDirector), "preDLLCallActions"),
                    prefix: new HarmonyMethod(typeof(InputSteps), nameof(PickMapHoverUnit)) { priority = Priority.First },
                    postfix: new HarmonyMethod(typeof(InputSteps), nameof(AfterPreDll)) { priority = Priority.First });
                harmony.Patch(AccessTools.Method(typeof(EditorDirector), "getMouseStateForEngine"),
                    postfix: new HarmonyMethod(typeof(InputSteps), nameof(AfterMouseState)) { priority = Priority.First });
                patched = true;
            }
        }

        private static unsafe void PickMapHoverUnit(EditorDirector __instance, ref int[] ___underCursorChimpList)
        {
            mapHoverUnitPicked = false;
            if (mapHoverUnit == 0) return;
            var camera = UnityEngine.Camera.main;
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
                return;
            }
            if (picked == null || picked.Length == 0 || picked[0] != mapHoverUnit) return;
            if (!UnitAccess.TryGetById(mapHoverUnit, out var unit, out _) || unit == null ||
                !UnitAccess.IsReallyAlive(unit)) return;
            // These are the real managed picker outputs consumed by TroopSelection and DLL_RunTick respectively.
            mapHoverUnitPicked = true;
            mapHover = (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
            ___underCursorChimpList = picked;
            __instance.lastTroopOverDepth = depth;
            if (mapHover is { } tile && MainControls.instance != null)
            {
                var tiles = GameTileManagerAPI.Instance;
                if (tiles.GetTileBuildingId(tiles.GetTileId(tile.X, tile.Y)) == 0)
                {
                    // This synthetic cursor is on exposed ground. Discard the real OS cursor's building depth;
                    // EngineInterface.run passes mouseTileClickDepth minus 49 to the native object picker.
                    previousMapBuildingDepth ??= MainControls.instance.mouseTileClickDepth;
                    MainControls.instance.mouseTileClickDepth = short.MinValue + 1 + 49;
                }
            }
        }

        private static void AfterPreDll(EditorDirector __instance, ref int mouseOverX, ref int mouseOverY, ref bool ___overNoesisUI)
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
            if (clickX < 0 || clickState == 0 || (mapHoverUnit != 0 && !mapHoverUnitPicked))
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
