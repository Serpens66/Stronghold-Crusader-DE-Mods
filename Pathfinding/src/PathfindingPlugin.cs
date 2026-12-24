// Feature: Plugin bootstrap of the Pathfinding mod.
using APIShared.Multiplayer;
using BepInEx;
using R3;
using SHCDESE.API.LowLevel;
using System;

[assembly: System.Reflection.AssemblyVersion(Pathfinding.PathfindingPlugin.PluginVersion + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(Pathfinding.PathfindingPlugin.PluginVersion + ".0")]

namespace Pathfinding
{
    [BepInDependency(ScriptExtenderGuid, "2.14.3")]
    [BepInDependency(ApiSharedGuid, "0.100.3")]
    [BepInDependency("ExtraFeatures_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("fixes", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("SerpsMods_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    // BugfixesAndQoL loads first, as its hooks did when these features still lived there.
    [BepInDependency("BugfixesAndQoL_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    // MoatMove is a retired provider of the old command runtime and cannot run against this mod.
    [BepInIncompatibility("MoatMove_Serp")]
    [BepInIncompatibility("TroopMovementFix_Serp")]
    [BepInIncompatibility("TroopMovementFix2_Serp")]
    [BepInIncompatibility("TroopMovementFix3_Serp")]
    [BepInIncompatibility("MoveMoatTest_Serp")]
    [BepInIncompatibility("QueueTest_Serp")]
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed partial class PathfindingPlugin : BaseUnityPlugin
    {
        private const string ScriptExtenderGuid = "000shcdese";
        private const string ApiSharedGuid = "APIShared_Serp";

        public const string PluginGuid = "Pathfinding_Serp";
        public const string PluginName = "Pathfinding";
        public const string PluginVersion = "0.1.38";

        // Static roots: the plugin component itself is destroyed by the SHCDE startup cleanup.
        private static PathfindingPlugin processRoot;
        private static PathfindingRuntime runtime;
        private static bool initialized;
        // Process-lived late check of published native spans (NativePatchGuard.Recheck).
        private static IDisposable foreignPatchRecheck;

        public PathfindingViewModel Settings { get; private set; }

        private void Awake()
        {
            if (initialized) return;
            initialized = true;
            processRoot = this;
            Shared.DebugLogHelper.InitializeDiagnostics(Config, Logger);
            Shared.DevDiag.Attach(Logger);
            Shared.UnityMainThreadDispatch.InitializeForCurrentThread();
            Shared.CrashBreadcrumbDiagnostics.Initialize(Logger, PluginGuid, PluginName, PluginVersion);
            Settings = new PathfindingViewModel();
            ImportLegacyFormationConfig();
            FormationFeature.Configure(Logger, Config, Settings);
            GateRouting.GateRoutingFeature.Configure(Logger, Config, Settings);
            runtime = new PathfindingRuntime(Logger, Settings, System.IO.Path.GetDirectoryName(Info.Location));
            SimulationAgreement.Register(PluginGuid, ExtendedShiftCommandQueueRuntime.AdmissionId, false,
                () => runtime.IsShiftQueueReady, ExtendedShiftCommandQueueRuntime.ApplyMultiplayerAdmission);
            UnitCommands.SlotlessLadderCandidate.RegisterMultiplayerAdmission();
            UnitCommands.UnitCommandPathRuntime.RegisterGroupFloodAgreement(() => runtime.CommandRuntime);
            UnitCommands.UnitCommandPathRuntime.RegisterDiagonalSiegeTowerAgreement(() => runtime.CommandRuntime);
            UnitCommands.DiagonalSiegeBridgeArt.Register(Logger);
            CrusaderLibrary.Instance.LibraryLoaded += OnCrusaderLibraryLoaded;
            Shared.DebugLogHelper.LogInfo(Logger, $"{PluginName} {PluginVersion} loaded; awaiting native library.");
            ReportOutdatedBugfixesAndQoL();
        }

        // BugfixesAndQoL up to 1.0.214 still contains every feature of this mod. Both copies would then
        // install the same hooks and HUD buttons; only an error is reported (SerpsModsHost shows it in game).
        private static readonly Version FirstBugfixesWithoutPathfinding = new Version(1, 0, 215);

        private void ReportOutdatedBugfixesAndQoL()
        {
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("BugfixesAndQoL_Serp", out PluginInfo bugfixes) ||
                bugfixes?.Metadata == null || bugfixes.Metadata.Version >= FirstBugfixesWithoutPathfinding)
                return;
            Shared.DebugLogHelper.LogError(Logger,
                $"PATHFINDING_OUTDATED_BUGFIXES: BugfixesAndQoL {bugfixes.Metadata.Version} is installed. " +
                $"Its unit commands, gate routing, Assassin climbing, formations, command queue and troop movement now " +
                $"belong to Pathfinding and run twice with this version. Update BugfixesAndQoL to " +
                $"{FirstBugfixesWithoutPathfinding} or newer.");
        }

        private void OnCrusaderLibraryLoaded(CrusaderLibraryLoadContext context)
        {
            using (Shared.CrashBreadcrumbScope diagnostic = Shared.CrashBreadcrumbDiagnostics.Enter("LibraryLoaded"))
            {
                // Before the first hook: every span is compared with this load snapshot. Unbound,
                // every guarded hook installation fails closed.
                try { Shared.NativePatchGuard.Bind(context, Logger); }
                catch (Exception ex) { Shared.DebugLogHelper.LogError(Logger, "PATHFINDING_PATCH_GUARD_UNAVAILABLE: native features stay Vanilla; " + ex); }
                SubscribeForeignPatchRecheck();
                // Initial native installation window (see PathfindingHookInfrastructure.DetourBackend).
                HookInstallPhase.InitialLibraryLoad = true;
                bool completed;
                // The shared window covers AuditedEntryDetour (slotless ladder hooks) the same way.
                try { using (Shared.StartupPatchWindow.Open(Logger)) completed = InitializeLibraryRuntime(context); }
                finally { HookInstallPhase.InitialLibraryLoad = false; }
                if (completed) diagnostic.Complete();
            }
        }

        // Mods loaded after Pathfinding can overwrite a published span; each mission or editor start
        // compares all watched spans again and logs a new deviation once as an Error.
        private void SubscribeForeignPatchRecheck()
        {
            if (foreignPatchRecheck != null) return;
            BepInEx.Logging.ManualLogSource log = Logger; // the plugin component itself does not outlive startup
            try
            {
                Shared.MissionEvents.SetOwner(PluginGuid);
                foreignPatchRecheck = Shared.MissionEvents.Started.Subscribe(_ =>
                {
                    try { Shared.NativePatchGuard.Recheck(); }
                    catch (Exception ex) { Shared.DebugLogHelper.LogError(log, "PATHFINDING_FOREIGN_PATCH_RECHECK_FAILED: " + ex); }
                });
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(Logger, "PATHFINDING_FOREIGN_PATCH_RECHECK_UNAVAILABLE: published hooks are not checked again; " + ex);
            }
        }

        // Runs inside the initial native installation window; false = stopped fail-closed.
        private bool InitializeLibraryRuntime(CrusaderLibraryLoadContext context)
        {
            // Packet types are registered before settings can vary.
            try { runtime.InitializeNetwork(); }
            catch (Exception ex) { Shared.DebugLogHelper.LogError(Logger, "PATHFINDING_NETWORK_INIT_FAILED: " + ex); }
            try { PrepareLegacySettings(); }
            catch (Exception ex) { LogMigrationError(ex); }
            try
            {
                // Registration can persist defaults. Preserve the pre-registration migration intent first.
                if (legacySettings == null || !legacySettings.RegistrationSafe)
                    throw new InvalidOperationException("Settings registration deferred: the initial settings/migration journal could not be read or saved safely. Retry after fixing the logged file error.");
                LegacyMissionSettingsMigration.Register();
                APIShared.ModSettings.LobbyModSettingsPresetRegistration.Register(
                    this,
                    Shared.DebugLogHelper.ForExternalCode(Logger),
                    PluginGuid,
                    Settings,
                    "ScriptExtenderUI/PathfindingSettings.xaml",
                    logRoutineActivity: Shared.DebugLogHelper.DiagnosticsEnabled);
                settingsRegistered = true;
                TryMigrateLegacySettings();
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(Logger, "PATHFINDING_SETTINGS_REGISTRATION_FAILED: gameplay runtime stopped fail-closed; " + ex);
                return false;
            }
            try { runtime.InitializeNative(context, Shared.DebugLogHelper.IsCurrentNativeLibraryVersion()); }
            catch (Exception ex) { Shared.DebugLogHelper.LogError(Logger, "PATHFINDING_NATIVE_INIT_FAILED: unaffected features may continue; " + ex); }
            FormationFeature.Initialize(context);
            try { runtime.InstallEngine(context); }
            catch (Exception ex) { Shared.DebugLogHelper.LogError(Logger, "PATHFINDING_ENGINE_INIT_FAILED: Vanilla routes stay active; " + ex); }
            try { runtime.ApplySettings(); }
            catch (Exception ex) { Shared.DebugLogHelper.LogError(Logger, "PATHFINDING_SETTINGS_APPLY_FAILED: " + ex); }
            // Results of a one-time native fallback (unknown game build) are reused on the next start.
            PathfindingNativeCache.Save();
            return true;
        }
    }
}
