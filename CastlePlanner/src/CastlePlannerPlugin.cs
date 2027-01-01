using APIShared.ModSettings;
using BepInEx;
using MonoMod.RuntimeDetour;
using R3;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using System;
using System.Collections.Generic;
using System.Reflection;

[assembly: System.Reflection.AssemblyVersion(CastlePlanner.CastlePlannerPlugin.PluginVersion + ".0")]
[assembly: System.Reflection.AssemblyFileVersion(CastlePlanner.CastlePlannerPlugin.PluginVersion + ".0")]

namespace CastlePlanner
{
    [BepInDependency(ScriptExtenderGuid, "2.10.4")]
    [BepInDependency("APIShared_Serp", "0.127.0")]
    [BepInDependency("SerpsMods_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("ExtraFeatures_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("BugfixesAndQoL_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("fixes", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class CastlePlannerPlugin : BaseUnityPlugin
    {
        private delegate void SteamAwakeDelegate(SteamManager manager);
        private const string ScriptExtenderGuid = "000shcdese";

        public const string PluginGuid = "CastlePlanner_Serp";
        public const string PluginName = "CastlePlanner";
        public const string PluginVersion = "0.8.63";

        // The BepInEx component is destroyed during startup, so runtime state remains static.
        private static CastlePlannerRuntime runtime;
        private static FreeCastlePreviewRuntime previewRuntime;
        private static BlueprintRuntimeController blueprintRuntime;
        private static CastlePlanner.AIVPlacement.AivPlacementRuntime aivPlacementRuntime;
        private static bool libraryLoadedHandled;
        private static Hook steamAwakeHook;
        private static SteamAwakeDelegate steamAwakeOriginal;
        private static CastlePlannerSettingsViewModel processSettings;
        // Process-lived late foreign-patch check of the published native hooks; never removed.
        private static IDisposable nativePatchRecheckSubscription;

        public CastlePlannerSettingsViewModel Settings { get; private set; }

        private void Awake()
        {
            Shared.DebugLogHelper.InitializeDiagnostics(Config, Logger);
            if (runtime != null)
                return;

            Shared.UnityMainThreadDispatch.InitializeForCurrentThread();
            Settings = new CastlePlannerSettingsViewModel(Logger, Info.Location);
            processSettings = Settings;
            InstallSteamReadyHook();
            Shared.GameplayModActivationGate.Initialize(Logger, PluginGuid, PluginName, () => Settings.EnableMod);
            previewRuntime = new FreeCastlePreviewRuntime(Logger, Settings);
            runtime = new CastlePlannerRuntime(Logger, Settings, previewRuntime);
            CrusaderLibrary.Instance.LibraryLoaded += OnCrusaderLibraryLoaded;
        }

        private static void InstallSteamReadyHook()
        {
            if (steamAwakeHook != null)
                return;
            MethodInfo awake = typeof(SteamManager).GetMethod(
                "Awake", BindingFlags.Instance | BindingFlags.NonPublic) ??
                throw new MissingMethodException(typeof(SteamManager).FullName, "Awake");
            Hook candidate = null;
            try
            {
                candidate = new Hook(awake, (SteamAwakeDelegate)OnSteamAwake);
                SteamAwakeDelegate original = candidate.GenerateTrampoline<SteamAwakeDelegate>();
                steamAwakeOriginal = original;
                steamAwakeHook = candidate;
            }
            catch
            {
                try { candidate?.Undo(); } catch { }
                try { candidate?.Dispose(); } catch { }
                throw;
            }
        }

        private static void OnSteamAwake(SteamManager manager)
        {
            steamAwakeOriginal(manager);
            try { processSettings?.PumpCastleCatalogLoad(); }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError("CastlePlanner catalog startup failed after Steam initialization: " + ex);
            }
        }

        private void OnDestroy()
        {
            Shared.DebugLogHelper.LogDebugLimited(Logger, "CastlePlanner/CastlePlannerPlugin/OnDestroy", "Plugin component destroyed during startup; keeping CastlePlanner lifecycle subscriptions rooted.");
        }

        private void OnCrusaderLibraryLoaded(CrusaderLibraryLoadContext context)
        {
            if (libraryLoadedHandled)
                return;
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            libraryLoadedHandled = true;

            var failedOptionalStages = new List<string>();
            // Load snapshot for the foreign-patch checks of every later hook commit.
            Shared.NativePatchGuard.Bind(context, Logger);
            TryInitializeStage("native foreign-patch recheck", SubscribeNativePatchRecheck, failedOptionalStages);

            bool currentNativeLayout = false;
            try
            {
                currentNativeLayout = Shared.DebugLogHelper.ReportNativeLibraryVersion(
                    Logger,
                    PluginName,
                    requireCurrentVersion: true);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(Logger, "CastlePlanner/CastlePlannerPlugin/OnCrusaderLibraryLoaded.native-version-check-failed", $"CastlePlanner native version check failed; native Spawn mode remains inactive: {ex}");
            }

            if (!KeepDirectionReader.Configure(currentNativeLayout))
                Shared.DebugLogHelper.LogErrorLimited(Logger, "CastlePlanner/KeepDirectionReader/layout",
                    "Keep direction reads are disabled: native hash or GameBuilding field layout is not verified (direction=0x92, sprite=0x102, stride=0x32C).");
            else
                Shared.DebugLogHelper.LogInfo(Logger,
                    "Keep direction layout verified: N00012042_2=0x92; independent sprite variation=0x102; stride=0x32C; reference native hash matched.");

            try
            {
                Shared.DirectLaunchSettingsNotice.Configure(Settings, PluginGuid, blueprintsRemainAvailable: true);
                APIShared.ModSettings.LobbyModSettingsPresetRegistration.Register(
                    this, Shared.DebugLogHelper.ForExternalCode(Logger), PluginGuid, Settings, "ScriptExtenderUI/CastlePlannerSettings.xaml",
                    logRoutineActivity: Shared.DebugLogHelper.DiagnosticsEnabled,
                    enableScrollDiagnostics: Shared.DebugLogHelper.DiagnosticsEnabled);
                Settings.PumpCastleCatalogLoad();
            }
            catch (Exception ex)
            {
                // Host settings cannot safely drive gameplay without the shared authority path.
                Shared.DebugLogHelper.LogErrorLimited(Logger, "CastlePlanner/CastlePlannerPlugin/OnCrusaderLibraryLoaded.settings-registration-failed-runtime", $"CastlePlanner settings registration failed; runtime initialization stopped fail-closed: {ex}");
                return;
            }

            TryInitializeStage("Blueprint runtime", () =>
            {
                blueprintRuntime =
                    BlueprintRuntimeController.Create(Logger, Settings, previewRuntime);
            }, failedOptionalStages);
            TryInitializeStage("free-castle preview runtime", () =>
            {
                previewRuntime.Initialize();
            }, failedOptionalStages);
            TryInitializeStage("Blueprint HUD binding", () =>
            {
                if (blueprintRuntime == null)
                    throw new InvalidOperationException("The Blueprint runtime is unavailable.");
                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "CastlePlannerBlueprintHud",
                    blueprintRuntime.Hud);
            }, failedOptionalStages);

            TryInitializeStage("AIV placement runtime", () =>
            {
                CastlePlanner.AIVPlacement.KeepRangeSettingsBridge.NativeCompatible = currentNativeLayout;
                aivPlacementRuntime = new CastlePlanner.AIVPlacement.AivPlacementRuntime(
                    Logger,
                    () => Settings.EnableMod && Settings.EnableAivPlacementLobby);
                Settings.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(CastlePlannerSettingsViewModel.EnableAivPlacementLobby) ||
                        args.PropertyName == nameof(CastlePlannerSettingsViewModel.EnableMod))
                    {
                        if (Settings.EnableMod && Settings.EnableAivPlacementLobby)
                            aivPlacementRuntime?.RequestRefresh();
                        else
                            aivPlacementRuntime?.Deactivate();
                    }
                };
            }, failedOptionalStages);
            TryInitializeStage("AIV selection-list binding", () =>
            {
                if (aivPlacementRuntime == null)
                    throw new InvalidOperationException("The AIV placement runtime is unavailable.");
                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "CastlePlannerAivSelectionListHost",
                    aivPlacementRuntime.SelectionList);
            }, failedOptionalStages);
            TryInitializeStage("AIV placement hooks", () =>
            {
                if (aivPlacementRuntime == null)
                    throw new InvalidOperationException("The AIV placement runtime is unavailable.");
                aivPlacementRuntime.Install();
            }, failedOptionalStages);

            if (currentNativeLayout)
            {
                try
                {
                    runtime.Install(context, currentNativeLayout);
                }
                catch (Exception ex)
                {
                    failedOptionalStages.Add("native Spawn mode");
                    Shared.DebugLogHelper.LogErrorLimited(Logger, "CastlePlanner/CastlePlannerPlugin/OnCrusaderLibraryLoaded.native-spawn-mode-initialization", $"CastlePlanner native Spawn mode initialization failed; independent features continue: {ex}");
                }
            }

            if (failedOptionalStages.Count == 0)
            {
                Shared.DebugLogHelper.LogDebug(
                    Logger,
                    "Crusader library initialization completed; all optional stages completed successfully.");
            }
            else
            {
                Shared.DebugLogHelper.LogWarningLimited(Logger, "CastlePlanner/CastlePlannerPlugin/OnCrusaderLibraryLoaded.crusader-library-initialization-completed", $"Crusader library initialization completed with {failedOptionalStages.Count} failed optional " +
                    $"stage(s) [{string.Join(", ", failedOptionalStages)}]; independent CastlePlanner features continue.");
            }
        }

        // Mods loaded after us may overwrite a published hook span; check once per mission or
        // editor start (AGENTS/native-hooks.md#fremde-patches-erkennen).
        private void SubscribeNativePatchRecheck()
        {
            if (nativePatchRecheckSubscription != null)
                return;
            var log = Logger;
            Shared.MissionEvents.SetOwner(PluginGuid);
            nativePatchRecheckSubscription = Shared.MissionEvents.Started.Subscribe(_ =>
            {
                try { Shared.NativePatchGuard.Recheck(); }
                catch (Exception ex)
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "CastlePlanner/NativePatchGuard/Recheck",
                        "CastlePlanner native foreign-patch recheck failed: " + ex);
                }
            });
        }

        private void TryInitializeStage(
            string stageName,
            Action initialize,
            ICollection<string> failedOptionalStages)
        {
            try
            {
                initialize();
            }
            catch (Exception ex)
            {
                failedOptionalStages.Add(stageName);
                Shared.DebugLogHelper.LogErrorLimited(Logger, "CastlePlanner/CastlePlannerPlugin/TryInitializeStage", $"CastlePlanner {stageName} initialization failed; independent features continue: {ex}");
            }
        }
    }
}
