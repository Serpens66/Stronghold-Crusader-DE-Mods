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

namespace InGameTestFramework
{
    internal static class KeyRelease
    {
        internal static IEnumerable<Wait> VerifyKeyReleaseVeto(Step step)
        {
            const KeyCode key = KeyCode.F13;
            // KeyManager's legacy input state uses idle=0, held=2, released=3.
            const int idle = 0, held = 2, released = 3;
            var keyboard = KeyManager.instance;
            Runner.Require(Runner.Active.Role == "sp" && FrameworkPlugin.Missions.Current?.IsEditor == false,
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

    }
}
