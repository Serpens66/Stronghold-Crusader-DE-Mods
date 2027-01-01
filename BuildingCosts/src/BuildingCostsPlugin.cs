using APIShared.ModSettings;
using BepInEx;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using System;
using System.Threading;

[assembly: System.Reflection.AssemblyVersion(BuildingCosts.BuildingCostsPlugin.PluginVersion + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(BuildingCosts.BuildingCostsPlugin.PluginVersion + ".0")]

namespace BuildingCosts
{
    [BepInDependency(ScriptExtenderGuid, "2.3.0")]
    [BepInDependency(CrusaderDeTweakerGuid, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("SerpsMods_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("APIShared_Serp", "0.107.0")]
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class BuildingCostsPlugin : BaseUnityPlugin
    {
        private const string ScriptExtenderGuid = "000shcdese";
        private const string CrusaderDeTweakerGuid = "CrusaderDETweaker";

        public const string PluginGuid = "BuildingCosts_Serp";
        public const string PluginName = "Building Costs";
        public const string PluginVersion = "1.0.130";


        private static BuildingCostsRuntime runtime;
        private int libraryInitializationStarted;

        public BuildingCostsLobbyViewModel Settings { get; private set; }

        private void Awake()
        {
            Shared.DebugLogHelper.InitializeDiagnostics(Config, Logger);

            Settings = new BuildingCostsLobbyViewModel();
            runtime = new BuildingCostsRuntime(Logger, Settings);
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
                    "BuildingCosts_Serp",
                    Settings,
                    "ScriptExtenderUI/BuildingCostsSettings.xaml",
                    logRoutineActivity: Shared.DebugLogHelper.DiagnosticsEnabled);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BuildingCosts/BuildingCostsPlugin/OnCrusaderLibraryLoaded.settings-registration-failed-gameplay", $"BuildingCosts settings registration failed; gameplay runtime stopped fail-closed: {ex}");
                return;
            }

            try
            {
                runtime.InitializeAfterLibraryLoaded();
                Shared.DebugLogHelper.LogDebug(Logger, "Crusader library loaded; BuildingCosts runtime initialized.");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "BuildingCosts/BuildingCostsPlugin/OnCrusaderLibraryLoaded.error-while-initializing-after", $"Error while initializing BuildingCosts after library load: {ex}");
            }
        }

        private void TryInitializeStage(string stageName, Action initialize)
        {
            try { initialize(); }
            catch (Exception ex)
            {
                Shared.RuntimeHealth.Failure(Logger, stageName, true, $"BuildingCosts {stageName} failed; independent stages continue: {ex}");
            }
        }
    }
}
