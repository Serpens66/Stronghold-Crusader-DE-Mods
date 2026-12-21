using System;
using System.Threading;
using CrusaderDE;
using HarmonyLib;

namespace VanillaQoL
{
    // Only the periodic closed-panel indicator. Open, orders, rankings and deliveries
    // must continue to read the current roster synchronously.
    internal static class AlliesPip
    {
        private static object gate;

        internal static void Install()
        {
            var field = AccessTools.Field(typeof(EngineInterface), "threadLock");
            if (field == null || !field.IsStatic || field.FieldType != typeof(object) ||
                (gate = field.GetValue(null)) == null)
                throw new MissingFieldException("EngineInterface.threadLock");
            var target = AccessTools.Method(typeof(HUD_AlliesPanel), nameof(HUD_AlliesPanel.ShowAlliesPip), Type.EmptyTypes);
            var merit = AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.GetMeritData), Type.EmptyTypes);
            if (target == null || target.ReturnType != typeof(bool) || merit == null ||
                !PatchProcessor.GetOriginalInstructions(target).Exists(i => i.Calls(merit)))
                throw new MissingMethodException("Unexpected ally indicator implementation");
            Plugin.Patches.Patch(target, prefix: new HarmonyMethod(typeof(AlliesPip), nameof(Before)),
                finalizer: new HarmonyMethod(typeof(AlliesPip), nameof(Finish)));
        }

        private static bool Before(bool ___lastAlliesPip, DateTime ___lastAlliesPipTime,
            ref bool __result, out bool __state)
        {
            __state = false;
            var view = MainViewModel.Instance;
            if (!view.SkirmishModeVisAlly || view.AlliesPanelVisible) return true;
            // Do not advance Vanilla's one-second deadline on contention. Avoid a
            // second clock check racing past the deadline on the idle path.
            if (DateTime.UtcNow > ___lastAlliesPipTime && Monitor.TryEnter(gate))
            {
                __state = true;
                return true; // GetMeritData re-enters this monitor on the UI thread.
            }
            __result = ___lastAlliesPip;
            return false;
        }

        private static void Finish(ref bool __state)
        {
            if (!__state) return;
            __state = false;
            Monitor.Exit(gate);
        }
    }
}
