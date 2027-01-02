using APIShared.ModSettings;
using BepInEx;
using BepInEx.Configuration;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using System;
using System.Threading;

[assembly: System.Reflection.AssemblyVersion(UnitLimit.UnitLimitPlugin.PluginVersion + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(UnitLimit.UnitLimitPlugin.PluginVersion + ".0")]

namespace UnitLimit
{
    [BepInDependency(ScriptExtenderGuid, "2.14.0")]
    [BepInDependency("SerpsMods_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("APIShared_Serp", "0.100.0")]
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class UnitLimitPlugin : BaseUnityPlugin
    {
        private const string ScriptExtenderGuid = "000shcdese";
        internal const string CrusaderDeTweakerGuid = "CrusaderDETweaker";

        public const string PluginGuid = "UnitLimit_Serp";
        public const string PluginName = "Unit Limit";
        public const string PluginVersion = "1.0.117";

        private UnitLimitRuntime runtime;
        private int libraryInitializationStarted;
        private ConfigEntry<bool> verboseUnitEventLogging;

        public UnitLimitLobbyViewModel Settings { get; private set; }

        private void Awake()
        {
            Shared.DebugLogHelper.InitializeDiagnostics(Config, Logger);
            Shared.CrashBreadcrumbDiagnostics.Initialize(
                Logger,
                PluginGuid,
                PluginName,
                PluginVersion);

            verboseUnitEventLogging = Config.Bind(
                "Diagnostics",
                "VerboseUnitEventLogging",
                false,
                "Log every UnitLimit unit-cache event and count change. Keep disabled during normal play to avoid large logs.");
            Settings = new UnitLimitLobbyViewModel();
            runtime = new UnitLimitRuntime(Logger, Settings,
                Shared.DebugLogHelper.DiagnosticsEnabled && verboseUnitEventLogging.Value);
            // Unity thread, before any lobby manifest: the agreement requires both.
            runtime.RegisterExternalLimitAgreement();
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
                    "UnitLimit_Serp",
                    Settings,
                    "ScriptExtenderUI/UnitLimitSettings.xaml",
                    logRoutineActivity: Shared.DebugLogHelper.DiagnosticsEnabled);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "UnitLimit/UnitLimitPlugin/OnCrusaderLibraryLoaded.settings-registration-failed-gameplay", $"UnitLimit settings registration failed; gameplay runtime stopped fail-closed: {ex}");
                return;
            }

            RegisterBinding("UnitLimitNotificationOverlay", runtime.LimitNotification);
            try
            {
                runtime.InitializeAfterLibraryLoaded();
                Shared.DebugLogHelper.LogDebug(Logger, "Crusader library loaded; UnitLimit runtime initialized.");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "UnitLimit/UnitLimitPlugin/OnCrusaderLibraryLoaded.error-while-initializing-after", $"Error while initializing UnitLimit after library load: {ex}");
            }
        }

        private void TryInitializeStage(string stageName, Action initialize)
        {
            try { initialize(); }
            catch (Exception ex)
            {
                Shared.RuntimeHealth.Failure(Logger, stageName, true, $"UnitLimit {stageName} failed; independent stages continue: {ex}");
            }
        }

        private void RegisterBinding(string target, object value)
        {
            TryInitializeStage($"binding '{target}'", () => GameXAMLManagerAPI.Instance.RegisterBinding(target, value));
        }
    }
}
