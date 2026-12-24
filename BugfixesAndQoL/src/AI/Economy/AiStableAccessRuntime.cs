using System;
using APIShared.Buildings;
using BepInEx.Logging;
using SHCDESE.Interop;

namespace BugfixesAndQoL
{
    internal static class AiStableAccessRuntime
    {
        private const string RegistrationId = "ai-stable-access";
        private static readonly eStructs[] StableTypes = { eStructs.STRUCT_STABLES };

        internal static void Initialize(BugfixesAndQoLViewModel settings, ManualLogSource log)
        {
            if (!AiBuildingAccessExemptions.TryRegister(BugfixesAndQoLPlugin.PluginGuid, RegistrationId,
                    out AiBuildingAccessExemptionHandle handle, out string reason))
            {
                Shared.DebugLogHelper.LogErrorLimited(log, RegistrationId, "Could not register the AI stable access exemption.", reason);
                return;
            }

            // The preset publisher survives plugin startup cleanup. APIShared owns the
            // active mission snapshot and receives settings changes before native load.
            settings.SettingChanged += propertyName =>
            {
                if (propertyName == nameof(BugfixesAndQoLViewModel.EnableMod) ||
                    propertyName == nameof(BugfixesAndQoLViewModel.AllowAiStablesWithoutAccess) ||
                    string.IsNullOrEmpty(propertyName))
                    Publish();
            };
            Publish();

            void Publish()
            {
                if (!handle.TrySetTypes(settings.EnableMod && settings.AllowAiStablesWithoutAccess
                        ? StableTypes : Array.Empty<eStructs>(), out string error))
                    Shared.DebugLogHelper.LogErrorLimited(log, RegistrationId, "Could not publish the AI stable access exemption.", error);
            }
        }
    }
}
