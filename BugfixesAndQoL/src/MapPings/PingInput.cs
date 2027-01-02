using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using APIShared.Input;
#if !VANILLA_QOL_STANDALONE
using APIShared.Patching;
#endif
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace BugfixesAndQoL.MapPings
{
    internal static class PingInput
    {
        private static readonly MethodInfo Down = AccessTools.Method(typeof(Input), nameof(Input.GetMouseButtonDown), new[] { typeof(int) });
        private static readonly MethodInfo Held = AccessTools.Method(typeof(Input), nameof(Input.GetMouseButton), new[] { typeof(int) });
        private static readonly MethodInfo Up = AccessTools.Method(typeof(Input), nameof(Input.GetMouseButtonUp), new[] { typeof(int) });
        private static PingRuntime runtime;
        private static ManualLogSource log;
        private static bool installed, transformed, escapeOwned;
        private static readonly ClickOwnership Ownership = new ClickOwnership();

        internal static bool Available => installed && transformed;

        internal static void Install(PingRuntime owner, ManualLogSource logger)
        {
            log = logger;
            MethodInfo editor = AccessTools.DeclaredMethod(typeof(EditorDirector), "Update");
            MethodInfo keyboard = AccessTools.DeclaredMethod(typeof(KeyManager), "Update");
            if (editor == null || keyboard == null) throw new MissingMethodException("Game mouse and keyboard boundaries");
            Edit(PatchProcessor.GetOriginalInstructions(editor));
            var harmony = new Harmony(BugfixesAndQoLPlugin.PluginGuid + ".MapPings.Input");
#if VANILLA_QOL_STANDALONE
            // VanillaQoL excludes APIShared and owns the editor patch in its standalone process.
            harmony.Patch(editor,
#else
            APIShared.Patching.GameEdits.Install(BugfixesAndQoLPlugin.PluginGuid, "map-pings", editor,
#endif
                prefix: new HarmonyMethod(typeof(PingInput), nameof(BeforeEditor)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(PingInput), nameof(AfterEditor)) { priority = Priority.Last },
                transpiler: new HarmonyMethod(typeof(PingInput), nameof(Transpile)) { priority = Priority.First });
            harmony.Patch(keyboard, prefix: new HarmonyMethod(typeof(PingInput), nameof(BeforeKeyboard)),
                postfix: new HarmonyMethod(typeof(PingInput), nameof(AfterKeyboard)));
            if (!transformed) throw new InvalidOperationException("The composed mouse boundary was unavailable.");
            runtime = owner;
            installed = true;
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions) =>
            SafeTranspiler.Run(BugfixesAndQoLPlugin.PluginGuid, "editor-mouse", instructions, Edit, log, applied => transformed = applied);

        private static IEnumerable<CodeInstruction> Edit(IEnumerable<CodeInstruction> input)
        {
            var code = input.ToList();
            Rewrite(code, Down, nameof(MouseDown), 6);
            Rewrite(code, Held, nameof(MouseHeld), 1);
            var releases = code.Where(instruction => instruction.Calls(Up)).ToArray();
            if (releases.Length != 3) throw new InvalidOperationException("Unexpected EditorDirector release boundaries.");
            foreach (var release in releases)
            {
                int index = code.IndexOf(release);
                var button = code[index - 1];
                if (button.LoadsConstant(0))
                {
                    release.operand = AccessTools.DeclaredMethod(typeof(PingInput), nameof(PrimaryUp));
                    continue;
                }
                var branch = code[index + 1];
                if (!button.LoadsConstant(1) ||
                    (branch.opcode != OpCodes.Brfalse_S && branch.opcode != OpCodes.Brfalse) ||
                    !(branch.operand is Label destination) || button.blocks.Count != 0)
                    throw new InvalidOperationException("Unexpected EditorDirector right release branch.");
                // Keep the original raw call and following branch contiguous for the
                // BugfixesAndQoL placement-cancel IL matcher.
                var guard = new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(PingInput), nameof(OwnsRight)));
                guard.labels.AddRange(button.labels);
                button.labels.Clear();
                code.Insert(index - 1, guard);
                code.Insert(index, new CodeInstruction(OpCodes.Brtrue, destination));
            }
            return code;
        }

        private static void Rewrite(IEnumerable<CodeInstruction> code, MethodInfo source, string destination, int expected)
        {
            var sites = code.Where(instruction => instruction.Calls(source)).ToArray();
            if (sites.Length != expected)
                throw new InvalidOperationException($"Unexpected EditorDirector.{source.Name} call count {sites.Length} (expected {expected}).");
            MethodInfo replacement = AccessTools.DeclaredMethod(typeof(PingInput), destination);
            foreach (var site in sites) site.operand = replacement;
        }

        private static void BeforeEditor()
        {
            if (!Available) return;
            try
            {
                if (Ownership.Active)
                    Ownership.RecoverLostRelease(Input.GetMouseButton(0), Input.GetMouseButtonUp(0),
                        Input.GetMouseButton(1), Input.GetMouseButtonUp(1));
                if (runtime.Enabled && Input.GetMouseButtonDown(0) && runtime.MinimapButtonUnderPointer)
                {
                    // Noesis still receives the click. Only suppress the raw world gesture.
                    Ownership.Claim(0);
                    return;
                }
                if (!runtime.CanTarget()) return;
                var buttons = new PingMouseButtons(ConfigSettings.Settings_SH1RTSControls);
                bool placePressed = Input.GetMouseButtonDown(buttons.Place);
                if (Input.GetMouseButtonDown(buttons.Cancel))
                {
                    Ownership.Claim(buttons.Cancel);
                    if (placePressed) Ownership.Claim(buttons.Place);
                    runtime.Cancel();
                    return;
                }
                if (!placePressed) return;
                if (runtime.MinimapButtonUnderPointer)
                {
                    Ownership.Claim(buttons.Place);
                    return;
                }
                Vector3 pointer = Input.mousePosition;
                bool radar = runtime.TryRadarPointer(pointer, out PingPoint uv);
                if (!radar && FatControler.instance.overNoesisGUI()) return;
                Ownership.Claim(buttons.Place);
                runtime.Place(pointer, radar, uv, InputState.PhysicalShiftHeld);
            }
            catch (Exception error)
            {
                runtime.Cancel();
                runtime.Error("PING_INPUT " + error);
            }
        }

        private static void AfterEditor()
        {
            if (Ownership.Active)
                Ownership.EndFrame(Input.GetMouseButtonUp(0), Input.GetMouseButtonUp(1));
        }

        private static bool MouseDown(int button) => !Ownership.Owns(button) && Input.GetMouseButtonDown(button);
        private static bool MouseHeld(int button) => !Ownership.Owns(button) && Input.GetMouseButton(button);
        private static bool PrimaryUp(int button) => !Ownership.Owns(button) && Input.GetMouseButtonUp(button);
        private static bool OwnsRight() => Ownership.Owns(1);

        private static void BeforeKeyboard(KeyManager __instance)
        {
            if (!Available) return;
            if (!Input.GetKey(KeyCode.Escape)) escapeOwned = false;
            if (Input.GetKeyDown(KeyCode.Escape) && runtime.CloseWithEscape()) escapeOwned = true;
            if (escapeOwned) __instance.ignoreEscape();
        }

        private static void AfterKeyboard(KeyManager __instance)
        {
            if (Available && runtime.Enabled && runtime.Ready && !runtime.Multiplayer && !FatControler.instance.NoesisHasKeyboard &&
                __instance.IsActionPressed(Enums.KeyFunctions.OpenChat))
                runtime.ToggleLocalPanel();
        }
    }

}
