using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using CrusaderDE;
using HarmonyLib;
using UnityEngine;

namespace VanillaQoL
{
    internal static class LocalControls
    {
        private static Action<HUD_AlliesPanel> refresh;
        private static bool timersFailed;
        private static string originalLabel, decoratedLabel, lastTime;

        internal static void Install(bool holdFrame)
        {
            Plugin.Install("Ally amounts", () => {
                refresh = AccessTools.MethodDelegate<Action<HUD_AlliesPanel>>(AccessTools.Method(typeof(HUD_AlliesPanel), "UpdateGoods"));
                Patch(typeof(HUD_AlliesPanel), "ButtonClicked", nameof(Amount));
            });
            Plugin.Install("Market", () => Patch(typeof(EngineInterface), "GameAction", null, nameof(ReturnToMarket),
                new[] {typeof(Enums.KeyFunctions), typeof(int), typeof(int), typeof(int)}));
            Plugin.Install("Countdown", () => Patch(typeof(OnScreenText), "updateOST", null, nameof(Countdown)));
            if (holdFrame) Plugin.Install("Video", () => Patch(typeof(MainHUD), "RadarME_Ended", null,
                nameof(Hold), new[] { typeof(object), typeof(Noesis.RoutedEventArgs) }));
            Plugin.Install("Speed", () => {
                Patch(typeof(Director), "StartMultiplayerGame", nameof(ResetSpeed));
                Plugin.Patches.Patch(AccessTools.Method(typeof(Director), "SetEngineFrameRate"),
                    postfix: new HarmonyMethod(typeof(LocalControls), nameof(TrackSpeed)),
                    transpiler: new HarmonyMethod(typeof(LocalControls), nameof(SpeedLimits)));
                Patch(typeof(Director), "IncreaseFrameRate", nameof(ChangeSpeed));
                Patch(typeof(Director), "DecreaseFrameRate", nameof(ChangeSpeed));
                Patch(typeof(KeyManager), "IsActionPressed", null, nameof(ShiftSpeed));
            });
        }

        private static void Patch(Type type, string method, string prefix, string postfix = null, Type[] args = null)
        {
            Plugin.Patches.Patch(AccessTools.Method(type, method, args) ?? throw new MissingMethodException(type.Name, method),
                prefix: prefix == null ? null : new HarmonyMethod(typeof(LocalControls), prefix),
                postfix: postfix == null ? null : new HarmonyMethod(typeof(LocalControls), postfix));
        }

        internal static int Adjust(int current, int amount, bool subtract, bool shift, bool ctrl)
        {
            long delta = amount * (shift ? 5L : 1L) / (ctrl ? 5 : 1);
            return (int)Math.Min(int.MaxValue, Math.Max(0L, Math.Max(0, current) + (subtract ? -delta : delta)));
        }

        // Only change the pending quantity. Confirmation and submission stay entirely in ButtonClicked.
        private static bool Amount(HUD_AlliesPanel __instance, string __0, ref int ___selectedGoodsAmount)
        {
            if (string.IsNullOrEmpty(__0) || __0[0] != 'X') return true;
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (shift == ctrl) return true;
            bool subtract = __0.EndsWith("-", StringComparison.Ordinal);
            if (!int.TryParse(__0.Substring(1, __0.Length - (subtract ? 2 : 1)), out int n) ||
                (n != 5 && n != 10 && n != 25 && n != 100 && n != 500)) return true;
            int previous = ___selectedGoodsAmount;
            ___selectedGoodsAmount = Adjust(previous, n, subtract, shift, ctrl);
            try { refresh(__instance); return false; }
            catch (Exception ex) { ___selectedGoodsAmount = previous; Plugin.Log.LogError(ex); return true; }
        }

        // Subpanel IDs follow the KeyManager.Market branch in the installed game.
        private const int BuildingMode = 16, MarketMain = 25, Tradepost = 26;
        private static void ReturnToMarket(Enums.KeyFunctions __0)
        {
            if (__0 != Enums.KeyFunctions.Market || !MainViewModel.viewModelLoaded ||
                GameData.Instance?.lastGameState == null || GameData.Instance.app_mode != BuildingMode ||
                EditorDirector.instance == null) return;
            var state = GameData.Instance.lastGameState;
            if (state.in_structure <= 0 || state.in_structure_type != Tradepost || state.spectatorMode != 0 ||
                MainViewModel.Instance?.HUDBuildingPanel == null) return;
            int page = GameData.Instance.app_sub_mode;
            if (page < 53 || page > 57) return;
            EditorDirector.instance.directSetAppSubMode(MarketMain);
            MainViewModel.Instance.setUpInbuilding(MarketMain, Tradepost);
        }

        private static void Hold(MainHUD __instance, object __0)
        {
            if (ReferenceEquals(__instance.RefRadarME, __0) && SFXManager.instance != null &&
                SFXManager.instance.requestBinkPlayState == 3 && SFXManager.instance.binkWaitForSpeech)
                __instance.RefRadarME.Opacity = 1f;
        }

        private static void Countdown(OnScreenText __instance)
        {
            if (timersFailed || !MainViewModel.viewModelLoaded) return;
            try
            {
                var vm = MainViewModel.Instance;
                if (vm == null || !vm.OST_Time_Until_Vis) return;
                bool off = false, changed = false;
                var entry = __instance.getOST(Enums.eOnScreenText.OST_TIMETODEFEAT, ref off, ref changed, false)
                    ?? __instance.getOST(Enums.eOnScreenText.OST_WIN_TIMER, ref off, ref changed, false)
                    ?? __instance.getOST(Enums.eOnScreenText.OST_PEACETIMER, ref off, ref changed, false);
                if (entry == null) return;
                string time = TimerCountdownPolicy.FormatTicks(entry.curValue);
                if (vm.OST_Time_Until_Text != decoratedLabel) originalLabel = vm.OST_Time_Until_Text;
                else if (time == lastTime) return;
                lastTime = time;
                vm.OST_Time_Until_Text = decoratedLabel = originalLabel + "  " + time;
            }
            catch (Exception ex) { timersFailed = true; Plugin.Log.LogError(ex); }
        }

        private static void ShiftSpeed(KeyManager __instance, Enums.KeyFunctions __0, int[,] ___functionMap, ref bool __result)
        {
            if (__result || (__0 != Enums.KeyFunctions.IncreaseEngineSpeed && __0 != Enums.KeyFunctions.DecreaseEngineSpeed)
                || !__instance.isShiftDown() || Director.instance == null || Director.instance.MultiplayerGame) return;
            const int shiftBit = 1 << 16;
            for (int i = 0; i < 2; i++)
            {
                int key = ___functionMap[(int)__0, i];
                if (key >= 0 && __instance.IsKeyPressed((KeyCode)(key | shiftBit))) { __result = true; return; }
            }
        }

        [ThreadStatic] private static bool changing;
        private static double Minimum(double old) => changing ? 5 : old;
        private static int Maximum(int old) => changing ? 1500 : old;
        private static IEnumerable<CodeInstruction> SpeedLimits(IEnumerable<CodeInstruction> input)
        {
            var code = input.ToList();
            int lower = code.FindIndex(i => i.opcode == OpCodes.Ldc_R8 && Equals(i.operand, 10d));
            int upper = code.FindIndex(i => i.LoadsConstant(90));
            int spectator = code.FindIndex(i => i.LoadsConstant(300));
            if (upper < 0 || spectator <= upper || lower <= spectator) throw new InvalidOperationException("Speed limits changed");
            code.Insert(lower + 1, CodeInstruction.Call(typeof(LocalControls), nameof(Minimum)));
            foreach (int index in new[] { spectator, upper })
                code.Insert(index + 1, CodeInstruction.Call(typeof(LocalControls), nameof(Maximum)));
            return code;
        }

        private static bool ChangeSpeed(Director __instance, MethodBase __originalMethod)
        {
            if (__instance.MultiplayerGame || GameData.Instance?.lastGameState == null) return true;
            int step = KeyManager.instance != null && KeyManager.instance.isShiftDown() ? 25 : 5;
            int current = (int)Math.Round(1 / __instance.EngineFrameTime);
            int next = Math.Max(5, Math.Min(1500, current + (__originalMethod.Name == "IncreaseFrameRate" ? step : -step)));
            if (current == next) return false;
            changing = true;
            try { __instance.SetEngineFrameRate(next); }
            finally { changing = false; }
            OnScreenText.Instance.addOSTEntry(Enums.eOnScreenText.OST_GAME_SPEED, next);
            if (next >= 10 && next <= 90)
            {
                ConfigSettings.Settings_GameSpeed = next;
                ConfigSettings.SaveSettings();
            }
            return false;
        }

        private static Director extendedSpeedOwner;
        private static void TrackSpeed(Director __instance)
        {
            double fps = Math.Round(1 / __instance.EngineFrameTime);
            extendedSpeedOwner = changing && !__instance.MultiplayerGame && (fps > 90 || fps < 10)
                ? __instance : null;
        }

        private static void ResetSpeed(Director __instance)
        {
            if (!__instance.MultiplayerGame && ReferenceEquals(extendedSpeedOwner, __instance))
                __instance.SetEngineFrameRate(40);
        }
    }
}
