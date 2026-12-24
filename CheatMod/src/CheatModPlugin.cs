using APIShared.ModSettings;
using BepInEx;
using SHCDESE.API.LowLevel;
using System;
using System.Threading;

namespace CheatMod
{
    [BepInDependency(ScriptExtenderGuid, "2.3.0")]
    [BepInDependency("SerpsMods_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("APIShared_Serp", "0.100.0")]
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class CheatModPlugin : BaseUnityPlugin
    {
        private const string ScriptExtenderGuid = "000shcdese";

        public const string PluginGuid = "CheatMod_Serp";
        public const string PluginName = "Cheat Mod";
        public const string PluginVersion = "1.0.13";

        private CheatModRuntime runtime;
        private int libraryInitializationStarted;

        public CheatModSettingsViewModel Settings { get; private set; }

        private void Awake()
        {
            Shared.DebugLogHelper.InitializeDiagnostics(Config, Logger);
            Shared.DebugLogHelper.LogDebug(Logger, $"{PluginName} {PluginVersion} loaded.");

            Settings = new CheatModSettingsViewModel();
            runtime = new CheatModRuntime(Logger, Settings);
            CrusaderLibrary.Instance.LibraryLoaded += OnCrusaderLibraryLoaded;
        }

        private void OnCrusaderLibraryLoaded(CrusaderLibraryLoadContext context)
        {
            // A late subscription can race with the regular event raise; initialize only once.
            if (Interlocked.Exchange(ref libraryInitializationStarted, 1) != 0)
                return;

            CrusaderLibrary.Instance.LibraryLoaded -= OnCrusaderLibraryLoaded;

            try
            {
                Shared.DebugLogHelper.ReportNativeLibraryVersion(Logger, PluginName);
                Shared.DirectLaunchSettingsNotice.Configure(Settings, PluginGuid);
                APIShared.ModSettings.LobbyModSettingsPresetRegistration.Register(
                    this,
                    Logger,
                    PluginGuid,
                    Settings,
                    "ScriptExtenderUI/CheatModSettings.xaml");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(
                    Logger,
                    $"Cheat Mod settings registration failed; gameplay runtime stopped fail-closed: {ex}");
                return;
            }

            try
            {
                runtime.InitializeAfterLibraryLoaded();
                Shared.DebugLogHelper.LogDebug(Logger, "Crusader library loaded; Cheat Mod runtime initialized.");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(Logger, $"Cheat Mod runtime initialization failed: {ex}");
            }
        }
    }
}
