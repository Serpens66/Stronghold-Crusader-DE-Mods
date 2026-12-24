using System;
using System.Runtime.InteropServices;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        // Reuse the real roof/dispatch trial without conflating readiness and settings.
        private static bool IsMountedSettingPhase(string phase) =>
            phase == "setting-on" || phase == "setting-off" || phase == "setting-restored";

        private static void CheckMountedGateBetweenMissions()
        {
            var capture = GameSteps.ResolveStatic("BugfixesAndQoL.TrappedUnitRescue.MountedScannerEarlyProvider::capture");
            var cell = (IntPtr)ReadMounted(capture, "activation");
            Runner.Require(cell != IntPtr.Zero && Marshal.ReadByte(cell) == 0,
                "the published mounted correction must be inactive before a fresh mission");
        }

        private static void CheckMountedHostSetting(string phase, object feature)
        {
            bool enabled = phase != "setting-off";
            var settings = GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLPlugin::skirmishGameOptionsAccess.settings");
            Runner.Require((bool)ReadMounted(settings, "EnableMod") &&
                (bool)ReadMounted(settings, "EnableTrappedUnitRescue") &&
                (bool)ReadMounted(settings, "EnableFixesModCorrections") == enabled &&
                (bool)ReadMounted(feature, "multiplayerConfigured") &&
                (bool)ReadMounted(feature, "multiplayerFixesCorrections") == enabled,
                "effective host settings and the captured mission settings disagree");
            AcceptLog.Info($"MOUNTED_KEEP_SETTING phase={phase} role={Runner.Active.Role} corrections={enabled} " +
                "groundReady=True mountedReady=True groundActive=True");
        }
    }
}
