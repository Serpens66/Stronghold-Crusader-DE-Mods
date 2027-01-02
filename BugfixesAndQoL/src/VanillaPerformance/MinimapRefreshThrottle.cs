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
            else
            {
                // Older APIShared installations still support the ordinary 100 ms request.
                var pan = typeof(RadarRefreshRegistration).GetMethod("SetPanInterval", new[] { typeof(int) });
                if (pan == null) log.LogWarning("Minimap pan grouping unavailable. Camera moves redraw immediately.");
                else pan.Invoke(refresh, new object[] { 33 });
            }
        }

        internal static void SetEnabled(bool value) => refresh?.SetInterval(value ? 100 : 0);
    }
}
