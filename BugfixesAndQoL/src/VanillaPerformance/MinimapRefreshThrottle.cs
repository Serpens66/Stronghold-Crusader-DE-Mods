using APIShared.Presentation;
using BepInEx.Logging;

namespace BugfixesAndQoL.VanillaPerformance
{
    // V13 contributes its host setting to the shared minimap owner.
    internal static class MinimapRefreshThrottle
    {
        private static RadarRefreshRegistration refresh;

        internal static void Install(ManualLogSource log)
        {
            if (!RadarPresentation.TryRegister(BugfixesAndQoLPlugin.PluginGuid, "minimap-throttle", out refresh, out string reason))
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/MinimapRefreshThrottle",
                    "VANILLA_PERF_MINIMAP_THROTTLE_UNAVAILABLE: " + reason);
        }

        internal static void SetEnabled(bool value) => refresh?.SetInterval(value ? 100 : 0);
    }
}
