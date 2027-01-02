using APIShared.ModSettings;
using BepInEx;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using System;
using System.Threading;

[assembly: System.Reflection.AssemblyVersion(BuildingLimit.BuildingLimitPlugin.PluginVersion + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(BuildingLimit.BuildingLimitPlugin.PluginVersion + ".0")]

namespace BuildingLimit
{
    [BepInDependency(ScriptExtenderGuid, "2.14.0")]
    [BepInDependency("SerpsMods_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("APIShared_Serp", "0.127.0")]
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class BuildingLimitPlugin : BaseUnityPlugin
    {
        private const string ScriptExtenderGuid = "000shcdese";
        internal const string CrusaderDeTweakerGuid = "CrusaderDETweaker";

        public const string PluginGuid = "BuildingLimit_Serp";
        public const string PluginName = "Building Limit";
        public const string PluginVersion = "1.0.42";

        private static BuildingLimitRuntime runtime;
        private int libraryInitializationStarted;

        public BuildingLimitLobbyViewModel Settings { get; private set; }

        private void Awake()
        {
            Shared.DebugLogHelper.InitializeDiagnostics(Config, Logger);

            Settings = new BuildingLimitLobbyViewModel();
            runtime = new BuildingLimitRuntime(Logger, Settings);
            CrusaderLibrary.Instance.LibraryLoaded += OnCrusaderLibraryLoaded;
        }

        private void OnCrusaderLibraryLoaded(CrusaderLibraryLoadContext context)
        {
            // A late subscription can race with the regular event raise; initialize only once.
            if (Interlocked.Exchange(ref libraryInitializationStarted, 1) != 0)
                return;

            CrusaderLibrary.Instance.LibraryLoaded -= OnCrusaderLibraryLoaded;

            TryInitializeStage("native version diagnostics", () => Shared.DebugLogHelper.ReportNativeLibraryVersion(Logger, PluginName));
            TryInitializeStage("localized names", Settings.RefreshLocalizedNames);
            try
            {
                Shared.DirectLaunchSettingsNotice.Configure(Settings, PluginGuid);
                APIShared.ModSettings.LobbyModSettingsPresetRegistration.Register(
                    this,
                    Shared.DebugLogHelper.ForExternalCode(Logger),
                    "BuildingLimit_Serp",
                    Settings,
                    "ScriptExtenderUI/BuildingLimitSettings.xaml",
                    logRoutineActivity: Shared.DebugLogHelper.DiagnosticsEnabled);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BuildingLimit/BuildingLimitPlugin/OnCrusaderLibraryLoaded.settings-registration-failed-gameplay", $"BuildingLimit settings registration failed; gameplay runtime stopped fail-closed: {ex}");
                return;
            }

            TryInitializeStage("notification binding", () => GameXAMLManagerAPI.Instance.RegisterBinding(
                    "BuildingLimitNotificationOverlay",
                    runtime.BuildingLimitNotification));
            try
            {
                runtime.InitializeAfterLibraryLoaded();
                Shared.DebugLogHelper.LogDebug(Logger, "Crusader library loaded; BuildingLimit runtime initialized.");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BuildingLimit/BuildingLimitPlugin/OnCrusaderLibraryLoaded.error-while-initializing-after", $"Error while initializing BuildingLimit after library load: {ex}");
            }
        }

        private void TryInitializeStage(string stageName, Action initialize)
        {
            try { initialize(); }
            catch (Exception ex)
            {
                Shared.RuntimeHealth.Failure(Logger, stageName, true, $"BuildingLimit {stageName} failed; independent stages continue: {ex}");
            }
        }
    }
}
