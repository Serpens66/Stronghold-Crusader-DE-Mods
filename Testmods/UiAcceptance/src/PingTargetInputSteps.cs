using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using APIShared.Input;
using APIShared.Patching;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using SHCDESE.API;
using SHCDESE.Interop;
using UnityEngine;
using Label = System.Reflection.Emit.Label;

namespace UiAcceptance
{
    internal static class PingTargetInputSteps
    {
        private enum Edge { Down, Held, Up }
        private sealed class Sample
        {
            internal int Button = -1;
            internal Edge Edge;
            internal Vector3 Pointer;
            internal bool Radar, Shift, Escape;
        }

        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly MethodInfo RawDown = Query(nameof(UnityEngine.Input.GetMouseButtonDown), typeof(int));
        private static readonly MethodInfo RawHeld = Query(nameof(UnityEngine.Input.GetMouseButton), typeof(int));
        private static readonly MethodInfo RawUp = Query(nameof(UnityEngine.Input.GetMouseButtonUp), typeof(int));
        private static readonly MethodInfo MousePosition = AccessTools.PropertyGetter(typeof(UnityEngine.Input), nameof(UnityEngine.Input.mousePosition));
        private static readonly MethodInfo EditorUpdate = typeof(EditorDirector).GetMethod("Update", Instance);
        private static readonly HashSet<string> Applied = new HashSet<string>();
        private static Sample active;

        internal static void Register() => Runner.Register("PingTest.TargetInput", Verify);

        private static IEnumerable<Wait> Verify(Step step)
        {
            var mission = UiAcceptancePlugin.Missions.Current;
            Runner.Require(Runner.Active.Role == "sp" && mission != null && !mission.Mode.IsRealMultiplayer,
                "target input needs a local mission");
            object runtime = PingTestSteps.Runtime();
            var view = Read(runtime, "view");
            var editor = EditorDirector.instance;
            var controls = MainControls.instance;
            int x = step.Int(0), y = step.Int(1);
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x, y));
            yield return new Until("ping readiness and a visible target", () =>
                (bool)Read(runtime, "Ready") && TryWorldPointer(x, y, out _) &&
                Read(view, "minimapButton") is Button button && button.IsVisible && button.IsEnabled);
            var capture = runtime.GetType().Assembly.GetType("BugfixesAndQoL.MapPings.RadarCapture", true);
            var readProjection = capture.GetMethod("TryGet", Static);
            var projection = new object[] { null };
            yield return new Until("presented radar projection", () =>
                (bool)readProjection.Invoke(null, projection));

            if (Applied.Count == 0) Install(runtime);
            bool originalControls = ConfigSettings.Settings_SH1RTSControls;
            int oldAction = controls.CurrentAction, oldSubAction = controls.CurrentSubAction;
            int oldEditorMouse = (int)Read(editor, "editorMouseState");
            var tiles = GameTileManagerAPI.Instance;
            int brushTile = 0, brushHeight = 0;
            IList markers = (IList)Read(view, "markers");
            Runner.Require(markers.Count == 0, "a prior marker is still active");
            var sample = new Sample();
            try
            {
                active = sample;
                if (mission.IsEditor)
                {
                    Runner.Require(oldEditorMouse == 0 && tiles.IsTileInsideMapBounds(x, y),
                        "the height brush needs an idle tool and an editable fixture tile");
                    brushTile = tiles.GetTileId(x, y);
                    brushHeight = tiles.GetTileHeight(brushTile);
                    int mapper = (int)eMappers.MAPPER_RAISE;
                    Runner.Require(EngineInterface.StartMapperItem(mapper) == mapper, "Vanilla declined the height brush");
                    controls.CurrentAction = 3; // Vanilla changeLand starts a continuous editor tool.
                    controls.CurrentSubAction = mapper;
                }

                foreach (bool classic in new[] { true, false })
                {
                    ConfigSettings.Settings_SH1RTSControls = classic;
                    int place = classic ? 0 : 1, cancel = 1 - place;
                    int count = markers.Count;
                    yield return Arm(view, runtime);
                    Gesture(cancel);
                    Check(count, false);

                    yield return Arm(view, runtime);
                    sample.Escape = true;
                    try { InvokePingKeyboard(runtime); }
                    finally { sample.Escape = false; }
                    Check(count, false);

                    yield return Arm(view, runtime);
                    sample.Shift = true;
                    Gesture(place);
                    Check(++count, true, (x, y));
                    yield return NextFrame.Instance;
                    var radarTile = Gesture(place, onRadar: true);
                    Check(++count, true, radarTile);
                    yield return NextFrame.Instance;
                    sample.Shift = false;
                    Gesture(place);
                    Check(++count, false, (x, y));
                    if (mission.IsEditor)
                        Runner.Require(tiles.GetTileHeight(brushTile) == brushHeight, "the ping changed terrain height");
                    AcceptLog.Info($"PING_TARGET_INPUT editor={mission.IsEditor} classic={classic} place={place} cancel={cancel} " +
                        $"world={x},{y} radar={radarTile.X},{radarTile.Y} shift-series=3 engine-neutral=true brush-unchanged={mission.IsEditor}");
                }
            }
            finally
            {
                active = null;
                Call(runtime, "Cancel");
                ConfigSettings.Settings_SH1RTSControls = originalControls;
                if (mission.IsEditor)
                {
                    EngineInterface.StartMapperItem((int)eMappers.MAPPER_NULL);
                    controls.CurrentAction = oldAction;
                    controls.CurrentSubAction = oldSubAction;
                }
            }

            (int X, int Y) Gesture(int button, bool onRadar = false)
            {
                Vector3 pointer;
                var target = (X: x, Y: y);
                if (onRadar)
                {
                    pointer = RadarPointer();
                    var radarArgs = new object[] { pointer, null };
                    Runner.Require((bool)Call(runtime, "TryRadarPointer", radarArgs) &&
                        (bool)readProjection.Invoke(null, projection), "pointer misses the presented radar");
                    var uv = radarArgs[1];
                    var tile = new object[] { Read(uv, "X"), Read(uv, "Y"), 0, 0 };
                    Runner.Require((bool)Call(projection[0], "TryTile", tile), "radar pointer does not resolve to a tile");
                    target = ((int)tile[2], (int)tile[3]);
                    Runner.Require(target != (x, y), "world and radar clicks need distinct tiles");
                }
                else Runner.Require(TryWorldPointer(x, y, out pointer), "the requested tile is not under the test pointer");
                sample.Pointer = pointer;
                sample.Radar = onRadar;
                sample.Button = button;
                try
                {
                    foreach (Edge edge in new[] { Edge.Down, Edge.Held, Edge.Up })
                    {
                        sample.Edge = edge;
                        lock (HuntSteps.Engine())
                        {
                            EditorUpdate.Invoke(editor, null);
                            Runner.Require(editor.peekleftMouseStateForEngine() == 0 &&
                                !(bool)Read(editor, "rightDownForEngine") && !(bool)Read(editor, "rightUpForEngine") &&
                                !(bool)Read(editor, "upPending"), $"engine received button {button} {edge}");
                            if (mission.IsEditor)
                                Runner.Require(controls.CurrentAction == 3 && controls.CurrentSubAction == (int)eMappers.MAPPER_RAISE &&
                                    (int)Read(editor, "editorMouseState") == oldEditorMouse, "editor brush received the ping gesture");
                        }
                    }
                }
                finally
                {
                    sample.Button = -1;
                    sample.Radar = false;
                }
                return target;
            }

            void Check(int count, bool armed, (int X, int Y)? tile = null)
            {
                Runner.Require((bool)Read(runtime, "armed") == armed && markers.Count == count, "unexpected target state or ping count");
                if (!tile.HasValue) return;
                object last = markers[count - 1];
                Runner.Require((int)Read(last, "X") == tile.Value.X && (int)Read(last, "Y") == tile.Value.Y,
                    "ping was placed on a different tile");
            }
        }

        // The iterator's first MoveNext sends the Noesis click synchronously.
        private static Wait Arm(object view, object runtime)
        {
            using (var click = InputSteps.ClickElement((Button)Read(view, "minimapButton"), "Map ping target input").GetEnumerator())
                click.MoveNext();
            Runner.Require((bool)Read(runtime, "armed"), "the minimap button did not arm target input");
            return NextFrame.Instance;
        }

        private static bool TryWorldPointer(int x, int y, out Vector3 pointer)
        {
            pointer = default;
            var map = GameMap.instance;
            map.mapGameTileToTilemapCoord(x, y, out int cellX, out int cellY);
            var tile = map.getMapTile(cellX, cellY);
            if (tile == null || tile.gameMapX != x || tile.gameMapY != y || Camera.main == null) return false;
            float wx = 0, wy = 0;
            TilemapManager.instance.translateTileToScreenCoords(cellX, cellY, 1, ref wx, ref wy);
            pointer = Camera.main.WorldToScreenPoint(new Vector3(wx, wy + tile.testHeight, 0));
            if (pointer.z <= 0 || pointer.x <= 0 || pointer.x >= Screen.width || pointer.y <= 0 || pointer.y >= Screen.height)
                return false;
            Vector3 world = default;
            Vector3Int cell = default;
            int depth = 0;
            map.CalcMapTileFromMousePos(pointer, ref world, ref cell, ref depth);
            return cell.x == cellX && cell.y == cellY;
        }

        private static Vector3 RadarPointer()
        {
            var radar = MainViewModel.Instance.HUDRoot.RefRadarMapImage;
            var point = radar.PointToScreen(new Point((float)radar.ActualWidth * .58f, (float)radar.ActualHeight * .5f));
            return new Vector3(point.X, Screen.height - point.Y);
        }

        private static object Read(object owner, string name) =>
            GameSteps.Read(owner.GetType(), owner, name, BindingFlags.Instance);
        private static object Call(object owner, string name, params object[] args) =>
            owner.GetType().GetMethod(name, Instance).Invoke(owner, args);

        private static void InvokePingKeyboard(object runtime)
        {
            var keys = KeyManager.instance;
            var ignore = typeof(KeyManager).GetField("ignoreNextEscape", Instance);
            var before = (DateTime)ignore.GetValue(keys);
            var prefix = InputType(runtime).GetMethod("BeforeKeyboard", Static);
            var args = new object[] { keys };
            try
            {
                prefix.Invoke(null, args);
                var after = (DateTime)ignore.GetValue(keys);
                Runner.Require(after != before && after > DateTime.UtcNow, "Escape did not reach Vanilla's input veto");
            }
            finally
            {
                active.Escape = false;
                prefix.Invoke(null, args);
                ignore.SetValue(keys, before);
            }
        }

        private static Type InputType(object runtime) => runtime.GetType().Assembly.GetType("BugfixesAndQoL.MapPings.PingInput", true);
        private static MethodInfo Query(string method, Type arg) => AccessTools.Method(typeof(UnityEngine.Input), method, new[] { arg });
        private static MethodInfo TestMethod(string method) => typeof(PingTargetInputSteps).GetMethod(method, Static);

        private static void Install(object runtime)
        {
            Type input = InputType(runtime);
            var targets = new[] { "BeforeEditor", "AfterEditor", "MouseDown", "MouseHeld", "PrimaryUp", "BeforeKeyboard" }
                .Select(name => input.GetMethod(name, Static))
                .Concat(new[] { runtime.GetType().GetMethod("CanTarget", Instance),
                    Read(runtime, "view").GetType().GetProperty("MinimapButtonUnderPointer", Instance).GetGetMethod(true), EditorUpdate })
                .ToArray();
            foreach (MethodInfo method in targets)
            {
                var instructions = PatchProcessor.GetOriginalInstructions(method);
                if (method == EditorUpdate)
                {
                    Runner.Require(instructions.Count(code => code.Calls(RawUp)) == 3 &&
                        instructions.Count(code => code.Calls(MousePosition)) == 15, "Vanilla editor input shape changed");
                }
                else Rewrite(method, instructions);
            }
            foreach (MethodInfo method in targets)
                UiAcceptancePlugin.Harmony.Patch(method, transpiler: new HarmonyMethod(TestMethod(nameof(Transpile))) { priority = Priority.Last });
            Runner.Require(Applied.Count == targets.Length, "not all managed input substitutions were applied");
        }

        private static IEnumerable<CodeInstruction> Transpile(MethodBase __originalMethod, IEnumerable<CodeInstruction> instructions,
            ILGenerator generator) => SafeTranspiler.Run(UiAcceptancePlugin.Guid, "ping-input-" + __originalMethod.Name, instructions,
            code => __originalMethod == EditorUpdate ? RewriteEditor(code, generator) : Rewrite(__originalMethod, code),
            UiAcceptancePlugin.Log, applied =>
            {
                if (applied) Applied.Add(__originalMethod.Name);
                else Applied.Remove(__originalMethod.Name);
            });

        private static List<CodeInstruction> Rewrite(MethodBase method, IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            switch (method.Name)
            {
                case "BeforeEditor":
                    Replace(code, RawDown, nameof(Down), 3);
                    Replace(code, RawHeld, nameof(Held), 2);
                    Replace(code, RawUp, nameof(Up), 2);
                    Replace(code, MousePosition, nameof(Pointer), 1);
                    Replace(code, AccessTools.PropertyGetter(typeof(InputState), nameof(InputState.PhysicalShiftHeld)), nameof(Shift), 1);
                    Replace(code, AccessTools.Method(typeof(FatControler), nameof(FatControler.overNoesisGUI)), nameof(OverUi), 1);
                    break;
                case "AfterEditor": Replace(code, RawUp, nameof(Up), 2); break;
                case "MouseDown": Replace(code, RawDown, nameof(Down), 1); break;
                case "MouseHeld": Replace(code, RawHeld, nameof(Held), 1); break;
                case "PrimaryUp": Replace(code, RawUp, nameof(Up), 1); break;
                case "BeforeKeyboard":
                    Replace(code, Query(nameof(UnityEngine.Input.GetKey), typeof(KeyCode)), nameof(KeyHeld), 1);
                    Replace(code, Query(nameof(UnityEngine.Input.GetKeyDown), typeof(KeyCode)), nameof(KeyDown), 1);
                    break;
                case "CanTarget":
                    Replace(code, AccessTools.PropertyGetter(typeof(Application), nameof(Application.isFocused)), nameof(Focused), 1);
                    break;
                case "get_MinimapButtonUnderPointer":
                    Replace(code, MousePosition, nameof(Pointer), 1);
                    break;
                default: throw new InvalidOperationException("unexpected ping test input method");
            }
            return code;
        }

        private static IEnumerable<CodeInstruction> RewriteEditor(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            Replace(code, AccessTools.Method(typeof(FatControler), nameof(FatControler.overNoesisGUI)), nameof(OverUi), 1);
            Replace(code, MousePosition, nameof(Pointer), 15);
            int rawUp = code.FindIndex(instruction => instruction.Calls(RawUp));
            if (rawUp < 1 || code.Count(instruction => instruction.Calls(RawUp)) != 1 ||
                !code[rawUp - 1].LoadsConstant(1) ||
                !(code[rawUp + 1].operand is Label noRelease) ||
                (code[rawUp + 1].opcode != OpCodes.Brfalse && code[rawUp + 1].opcode != OpCodes.Brfalse_S))
                throw new InvalidOperationException("expected composed Vanilla right-button release after ping ownership check");
            Label release = generator.DefineLabel();
            code[rawUp + 2].labels.Add(release);
            var inject = new CodeInstruction(OpCodes.Call, TestMethod(nameof(InjectRight)));
            inject.labels.AddRange(code[rawUp - 1].labels);
            code[rawUp - 1].labels.Clear();
            // The placement-cancel IL hook recognizes the original raw call and branch.
            code.InsertRange(rawUp - 1, new[] { inject, new CodeInstruction(OpCodes.Brtrue, release),
                new CodeInstruction(OpCodes.Call, TestMethod(nameof(Simulated))), new CodeInstruction(OpCodes.Brtrue, noRelease) });
            return code;
        }

        private static void Replace(List<CodeInstruction> code, MethodInfo source, string destination, int count)
        {
            var sites = code.Where(instruction => instruction.Calls(source)).ToArray();
            if (sites.Length != count)
                throw new InvalidOperationException($"{source?.Name} has {sites.Length} sites, expected {count}");
            foreach (var site in sites)
            {
                site.opcode = OpCodes.Call;
                site.operand = TestMethod(destination);
            }
        }

        private static bool Match(int button, Edge edge) => active.Button == button &&
            (active.Edge == edge || edge == Edge.Held && active.Edge == Edge.Down);
        private static bool Down(int button) => active == null ? UnityEngine.Input.GetMouseButtonDown(button) : Match(button, Edge.Down);
        private static bool Held(int button) => active == null ? UnityEngine.Input.GetMouseButton(button) : Match(button, Edge.Held);
        private static bool Up(int button) => active == null ? UnityEngine.Input.GetMouseButtonUp(button) : Match(button, Edge.Up);
        private static bool InjectRight() => active != null && Match(1, Edge.Up);
        private static bool Simulated() => active != null;
        private static Vector3 Pointer() => active?.Pointer ?? UnityEngine.Input.mousePosition;
        private static bool Shift() => active?.Shift ?? InputState.PhysicalShiftHeld;
        private static bool Focused() => active != null || Application.isFocused;
        private static bool OverUi(FatControler game) => active?.Radar ?? game.overNoesisGUI();
        private static bool KeyHeld(KeyCode key) => active == null ? UnityEngine.Input.GetKey(key) : key == KeyCode.Escape && active.Escape;
        private static bool KeyDown(KeyCode key) => active == null ? UnityEngine.Input.GetKeyDown(key) : key == KeyCode.Escape && active.Escape;
    }
}
