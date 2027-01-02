using System;

namespace SerpsModsHost
{
    internal static class PackPluginDiagnosticMessages
    {
        internal const string ApiSharedGuid = "APIShared_Serp";

        public static string DamagedFiles(string detail) =>
            detail + " Close the game and let Steam finish updating Serps Mods and APIShared before restarting. " +
            "For a separate mod update, install all files from the same release.";

        public static string MissingInfrastructure(PackModRecord dependency)
        {
            if (IsApiShared(dependency))
            {
                return $"APIShared is missing or was not loaded: expected {dependency.Guid} v{dependency.Version}. " +
                    "Mods that require APIShared cannot start. Subscribe to APIShared separately in the Steam Workshop and " +
                    "check the earlier BepInEx dependency errors.";
            }

            return $"Required package infrastructure was not loaded: {DisplayName(dependency)} " +
                $"({dependency.Guid}) v{dependency.Version}.";
        }

        public static string InfrastructureVersionMismatch(
            PackModRecord dependency,
            string actualVersion)
        {
            if (IsApiShared(dependency))
            {
                return $"The loaded APIShared version is incompatible with this package: expected " +
                    $"{dependency.Version}, actual {actualVersion}. Subscribe to or update APIShared separately in the Steam Workshop.";
            }

            return $"Loaded infrastructure version mismatch: {dependency.Guid}, expected " +
                $"{dependency.Version}, actual {actualVersion}.";
        }

        public static string MissingChild(PackModRecord mod, bool apiSharedAvailable)
        {
            string identity = $"{DisplayName(mod)} ({mod.Guid}) v{mod.Version}";
            if (!apiSharedAvailable)
            {
                return $"Packed mod was not loaded by BepInEx: {identity}. APIShared is missing or " +
                    "incompatible and may have caused this mod to be skipped.";
            }

            return $"Packed mod was not loaded by BepInEx: {identity}. APIShared is loaded. " +
                "Check BepInEx/LogOutput.log for this mod's dependency or startup error. " +
                "After a Workshop update, close the game, let Steam finish both downloads and restart.";
        }

        public static string MissingChildForScriptExtender(
            PackModRecord mod,
            string installedVersion,
            string minimumVersion,
            string maximumVersion)
        {
            string identity = $"{DisplayName(mod)} ({mod.Guid}) v{mod.Version}";
            if (string.IsNullOrWhiteSpace(maximumVersion))
            {
                return $"Packed mod was not loaded by BepInEx: {identity}. The installed Script Extender " +
                    $"{installedVersion} is too old; this mod requires version {minimumVersion} or newer. " +
                    "Update the SHCDE Script Extender.";
            }

            return $"Packed mod was not loaded by BepInEx: {identity}. The installed Script Extender " +
                $"{installedVersion} is outside this mod's supported range {minimumVersion} to " +
                $"{maximumVersion}. Install a supported SHCDE Script Extender version.";
        }

        public static bool IsApiShared(PackModRecord record)
        {
            return record != null &&
                string.Equals(record.Guid, ApiSharedGuid, StringComparison.OrdinalIgnoreCase);
        }

        private static string DisplayName(PackModRecord record)
        {
            return string.IsNullOrWhiteSpace(record?.Name) ? "Unnamed plugin" : record.Name;
        }
    }
}
