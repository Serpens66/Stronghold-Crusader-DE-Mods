using APIShared.GameModes;
// Feature: Reachability-aware and per-building manual gatehouse automation.
using APIShared;
using APIShared.Buildings;
using APIShared.Networking;
using APIShared.Presentation;
using APIShared.Simulation;
using BepInEx.Logging;
using CrusaderDE;
using MessagePack;
using MonoMod.RuntimeDetour;
using Noesis;
using R3;
using SHCDESE.API;
using SHCDESE.API.Components.Network;
using SHCDESE.API.Components.SaveData;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using SHCDESE.NoesisUtil;
using SHCDESE.ViewModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace ExtraFeatures
{
    internal sealed unsafe partial class GatehouseAutomationRuntime
    {
        private delegate void BuildingHudActionDelegate(MainViewModel self);
        private delegate void EditorPlayerActionDelegate(EditorDirector self, int playerId);
        private const string SaveDataIdentifier = "serp-extrafeatures-gatehouse-automation-v1";
        private const string AutomationIconAssetPath = "Assets/GUI/Sprites/ExtraFeatures_GatehouseAutomation.png";
        private const int ChoreProtocolVersion = 1;
        // Public identities: other mods address the switch as BuildingActions (PluginGuid, GateAutomaticAction).
        private const string GateAutomationSection = "gate-automation";
        internal const string GateAutomaticAction = "gate-automatic";
        private static readonly eStructs[] GateTypes =
        {
            eStructs.STRUCT_GATE_MAIN, eStructs.STRUCT_GATE_INNER, eStructs.STRUCT_GATE_WOOD,
            eStructs.STRUCT_GATE_POSTERN, eStructs.STRUCT_GATEHOUSE, eStructs.STRUCT_DRAWBRIDGE
        };
        private const int MaximumFailureLogs = 20;

        private readonly ManualLogSource log;
        private readonly ExtraFeaturesViewModel settings;
        private readonly MultiplayerFeatureGate multiplayerFeatureGate;
        private readonly GatehouseAutomationButtonViewModel buttonViewModel;
        // Guards edits to manualOnlyGateGlobalIds and pendingMapLocators by Chore packets,
        // HUD clicks and lifecycle callbacks. The simulation reads a published snapshot. Methods that
        // also write native gate timers take EngineLock.Gate first; never in the reverse order.
        private readonly object stateLock = new object();
        private HashSet<int> manualOnlyGateGlobalIds = new HashSet<int>();
        private readonly List<GatehouseMapLocator> pendingMapLocators = new List<GatehouseMapLocator>();
        private IDisposable gatehouseQuerySubscription;
        private StableChoreChannel<GatehouseAutomationPacket> packetChannel;
        private IGatehouseTimingCapability timingCapability;
        private bool automationReady;
        private bool timingReadinessRegistered, ownsTiming;
        private string lastTimingFailure;
        private bool initialized;
        private bool networkInitialized;
        private bool mapActive;
        private bool editorSessionActive;
        private bool loadedMapStatePending;
        private bool firstQueryLogged;
        private bool iconLoadAttempted;
        private int failureLogs;
        private int nextOperationId;
        private Hook buildingHudHook;
        private BuildingHudActionDelegate buildingHudTrampoline;
        private Hook editorPlayerHook;
        private EditorPlayerActionDelegate editorPlayerTrampoline;
        private IDisposable buildingDeleteSubscription;
        private IDisposable buildingSpawnSubscription;
        private BuildingPanelSectionRegistration panelSection;

        public GatehouseAutomationRuntime(
            ManualLogSource log,
            ExtraFeaturesViewModel settings,
            MultiplayerFeatureGate multiplayerFeatureGate)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this.multiplayerFeatureGate = multiplayerFeatureGate ?? throw new ArgumentNullException(nameof(multiplayerFeatureGate));
            buttonViewModel = new GatehouseAutomationButtonViewModel(ToggleShownGatehouse);
        }

        public void Initialize()
        {
            if (initialized)
                return;

            // Resolve before any registration: every gate-timer write depends on this monitor.
            _ = EngineLock.Gate;
            // Script Extender 2.4.0 supplies one-based game IDs here. Keep the
            // boundary validation because index/ID confusion usually resolves a neighbour.
            gatehouseQuerySubscription = BuildingR3EventHooks.OnGatehouseQuery.Observable.Subscribe(OnGatehouseQuery);
            if (!ModSaveDataAPI.Instance.RegisterModDataHandler(
                    SaveDataIdentifier,
                    SaveState,
                    LoadState,
                    ResetMapState))
            {
                gatehouseQuerySubscription.Dispose();
                gatehouseQuerySubscription = null;
                throw new InvalidOperationException("Gatehouse automation save-data registration failed.");
            }

            try
            {
                buildingDeleteSubscription = BuildingR3EventHooks.OnBuildingDelete.Observable.Subscribe(OnBuildingDeleted);
                buildingSpawnSubscription = BuildingR3EventHooks.OnBuildingSpawn.Observable.Subscribe(OnBuildingSpawned);
                InstallHudChangeHooks();
            }
            catch
            {
                buildingDeleteSubscription?.Dispose();
                buildingDeleteSubscription = null;
                buildingSpawnSubscription?.Dispose();
                buildingSpawnSubscription = null;
                ModSaveDataAPI.Instance.UnregisterModDataHandler(SaveDataIdentifier);
                gatehouseQuerySubscription?.Dispose();
                gatehouseQuerySubscription = null;
                throw;
            }
            initialized = true;
            RegisterGateResync();
            if (!EngineRunEvents.TryRegister(ExtraFeaturesPlugin.PluginGuid, "gatehouse-query-cache",
                    BeginGateQueryRun, EndGateQueryRun, out string cacheFailure))
                LogWarning($"Gatehouse candidate lookups will be read fresh: {cacheFailure}.");
            if (!timingReadinessRegistered)
            {
                timingReadinessRegistered = true;
                ApiShared.WhenReady(OnApiSharedReady);
            }
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogInfo("gatehouse automation initialized; savegames use global building IDs and editor maps use stable locators in save schema v2.");
            }
        }

        public void InitializeNetwork()
        {
            if (networkInitialized)
                return;

            packetChannel = ApiShared.ForMod(ExtraFeaturesPlugin.PluginGuid).Network
                .RegisterStableChore<GatehouseAutomationPacket>("gatehouse-automation", ChoreProtocolVersion, OnPacketReceived);
            networkInitialized = true;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"gatehouse stable Chore route registered: protocolVersion={ChoreProtocolVersion}.");
        }

        public void ApplySettings()
        {
            ApplyTimingSettings();

            // Save data can arrive before the native map has finished loading.
            // Only the completed session start may resolve saved building IDs.
            if (!loadedMapStatePending && ManualControlAvailable && Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod))
            {
                if (mapActive)
                    ReconcileManualGateTimers(removeMissing: false);
            }
            else if (!loadedMapStatePending)
                ReleaseManualGateTimers();

            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(RefreshHudStateSafely);
        }

        public void BeginMap()
        {
            InvalidateGateQueryCache();
            bool wasActive = mapActive;
            loadedMapStatePending = false;
            mapActive = true;
            editorSessionActive = false;
            ResolvePendingMapLocators(removeUnresolved: true);
            ReconcileManualGateTimers(removeMissing: true);
            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(RefreshHudStateSafely);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"gatehouse map state {(wasActive ? "resumed" : "started")}: manualOnly={ManualOnlyCount()}.");
        }

        private int ManualOnlyCount()
        {
            lock (stateLock)
                return manualOnlyGateGlobalIds.Count;
        }

        public void EndMap()
        {
            ResetMapState();
        }

        // HUD changes still resolve editor map locators; the button itself follows the APIShared section callbacks.
        public void RefreshHudState()
        {
            TryLoadButtonIcon();
            if (!loadedMapStatePending)
                RefreshEditorReadiness();
        }

        // Unity thread after Script Extender readiness. The switch is an APIShared building panel section at the position of
        // the former HUD_Buildings patch, and an APIShared building action that presenters (a spectator tool, foreign control)
        // run for the gate's owner instead of reflecting into this runtime.
        public void RegisterPanel()
        {
            if (panelSection != null)
                return;
            var options = new BuildingPanelSectionOptions(ExtraFeaturesPlugin.PluginGuid, GateAutomationSection, GateTypes, CreateButton)
            {
                ShowWhen = ShowButtonFor,
                Opened = ShowButtonState,
                Updated = ShowButtonState,
                Closed = _ => buttonViewModel.Hide()
            };
            if (!BuildingPanelSections.TryRegister(options, out panelSection, out string reason))
                LogError($"gatehouse automation button unavailable: {reason}.");
            if (!BuildingActions.TryRegister(new BuildingActionOptions(ExtraFeaturesPlugin.PluginGuid, GateAutomaticAction,
                    GateTypes, ExecuteGateAction), out reason))
                LogError($"gatehouse automation action unavailable: {reason}.");
        }

        private FrameworkElement CreateButton(BuildingPanelSectionFactoryContext context)
        {
            TryLoadButtonIcon();
            var button = (FrameworkElement)GUI.ParseXaml(GatehouseAutomationButtonLayout.Xaml);
            button.DataContext = buttonViewModel;
            return button;
        }

        private enum GateButtonState { Visible, SavedMapPending, AutomationUnavailable, ModDisabled, MapInactive, ChoreUnavailable, NotOwnedGate }

        // Unity thread. The gate check of the current showing: APIShared hands out a new context instance for any other
        // building, owner, presenter, viewpoint or HUD, and none for a destroyed building, so the lookup (a path-record
        // search for gatehouses) runs once per showing and acting player, not on every GUI check. Click and execution
        // validate again in full.
        private BuildingPanelContext checkedGateContext;
        private int checkedGatePlayer;
        private bool checkedGateOwned;
        private BuildingPanelContext loggedButtonContext;
        private GateButtonState loggedButtonState;

        // Every GUI check while a gate panel is open: plain field reads, no lookups or strings on the common paths.
        private bool ShowButtonFor(BuildingPanelContext context)
        {
            GateButtonState state = ButtonReadiness(context);
            if (state == GateButtonState.Visible)
            {
                int playerId = ActingPlayer(context);
                if (!ReferenceEquals(context, checkedGateContext) || playerId != checkedGatePlayer)
                {
                    checkedGateOwned = IsOwnedGatehouse(context.BuildingId, playerId, context.GlobalId);
                    checkedGateContext = context;
                    checkedGatePlayer = playerId;
                }
                if (!checkedGateOwned)
                    state = GateButtonState.NotOwnedGate;
            }
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogButtonVisibility(state, context);
            return state == GateButtonState.Visible;
        }

        private GateButtonState ButtonReadiness(BuildingPanelContext context)
        {
            if (loadedMapStatePending) return GateButtonState.SavedMapPending;
            if (!ManualControlAvailable) return GateButtonState.AutomationUnavailable;
            if (!Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod)) return GateButtonState.ModDisabled;
            if (!mapActive) return GateButtonState.MapInactive;
            // A presented gate runs through its presenter's transport; the local switch needs our own Chore.
            if (!context.IsPresented && multiplayerFeatureGate.BlocksLocalStateChanges && !IsChoreTransportReady())
                return GateButtonState.ChoreUnavailable;
            return GateButtonState.Visible;
        }

        // Diagnostics only, and only when the state or the showing changed.
        private void LogButtonVisibility(GateButtonState state, BuildingPanelContext context)
        {
            if (state == loggedButtonState && ReferenceEquals(context, loggedButtonContext))
                return;
            loggedButtonState = state;
            loggedButtonContext = context;
            {
                // Captures inside this block, so the compiler allocates the closure only after the early return.
                string text = $"{state}: editor={IsMapEditor()}, playerId={ActingPlayer(context)}, buildingId={context.BuildingId}, " +
                    $"globalId={context.GlobalId}, presented={context.IsPresented}" +
                    (state == GateButtonState.NotOwnedGate ? ", selection=" + DescribeBuilding(context.BuildingId) : string.Empty);
                Shared.DebugLogHelper.LogDebugLimited(log, "ExtraFeatures.GatehouseVisibility", () => $"Extra Features gatehouse button visibility: {text}.");
            }
        }

        // A live gatehouse or drawbridge of the player with this identity, without building a failure text.
        private static bool IsOwnedGatehouse(int buildingId, int playerId, uint globalId) =>
            TryGetLiveGatehouse(buildingId, out GameBuilding* building, out _) && building->r_PlayerIdOwner == playerId &&
            building->r_GlobalId == globalId && globalId != 0 && globalId <= int.MaxValue;

        // Every GUI check of a showing: the published, immutable set of manual gates, read without the state lock.
        private void ShowButtonState(BuildingPanelSectionEventArgs args)
        {
            bool automaticEnabled = !Volatile.Read(ref manualGateIdsSnapshot).Contains((int)args.Context.GlobalId);
            buttonViewModel.Show(automaticEnabled, args.Context.BuildingType == eStructs.STRUCT_DRAWBRIDGE);
        }

        // The local player for Vanilla's own selection, else the player the presenter acts for.
        private static int ActingPlayer(BuildingPanelContext context) =>
            context.IsPresented ? context.ActingPlayerId : ControlledPlayer.GetId();

        // BuildingActions executor (argument 1 = automatic, 0 = manual only): a presenter's authorized execution, an
        // authenticated Chore on every peer or a single-player engine action, with the engine monitor held.
        private bool ExecuteGateAction(BuildingActionRequest request, out string reason)
        {
            if (request.Argument != 0 && request.Argument != 1)
            {
                reason = "The gate switch argument must be 0 (manual only) or 1 (automatic).";
                return false;
            }
            bool applied = TryApplyManualState(request.ActingPlayerId, unchecked((int)request.BuildingGlobalId),
                request.Argument == 1, "building-action", synchronized: true);
            reason = applied ? (request.Argument == 1 ? "gate automatic" : "gate manual only") : "Extra Features did not apply the gate switch.";
            return applied;
        }


        private void OnApiSharedReady(IApiShared api)
        {
            try
            {
                NativeCapabilityDiagnostic diagnostic = null;
                if (api == null || !api.TryGetGatehouseTiming(
                        ExtraFeaturesPlugin.PluginGuid,
                        out IGatehouseTimingCapability capability,
                        out diagnostic))
                {
                    ReportTimingFailure(diagnostic, "APIShared did not publish gatehouse timing");
                    return;
                }

                timingCapability = capability;
                lastTimingFailure = null;
                ApplyTimingSettings();
                if (!(capability is IGatehouseAutomationCapability automation) ||
                    !automation.TrySetManualOnlyResolver(IsManualOnlyBuilding, out diagnostic))
                {
                    automationReady = false;
                    ReleaseManualGateTimers();
                    LogError($"gate/bridge manual control unavailable: {diagnostic?.Reason ?? "APIShared automation capability missing"}.");
                    return;
                }
                automationReady = true;
                ApplySettings();
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogInfo("gatehouse timing is owned by APIShared; no local native timing patch is installed.");
                }
            }
            catch (Exception ex)
            {
                ReportTimingFailure(null, $"APIShared readiness callback failed: {ex}");
            }
        }

        private void ApplyTimingSettings()
        {
            IGatehouseTimingCapability capability = timingCapability;
            if (capability == null)
                return;

            var desired = new GatehouseTimingSettings(
                Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod),
                settings.HumanGateReopenDelaySeconds,
                settings.AIGateReopenDelaySeconds,
                settings.HumanGateClosingDistanceTiles,
                settings.AIGateClosingDistanceTiles);
            bool custom = desired.Enabled &&
                (desired.HumanReopenDelaySeconds != GatehouseTimingValues.VanillaHumanDelaySeconds ||
                 desired.AiReopenDelaySeconds != GatehouseTimingValues.VanillaAiDelaySeconds ||
                 desired.HumanCloseDistanceTiles != GatehouseTimingValues.VanillaHumanDistanceTiles ||
                 desired.AiCloseDistanceTiles != GatehouseTimingValues.VanillaAiDistanceTiles);
            if (!custom && !ownsTiming) { lastTimingFailure = null; return; }
            NativeCapabilityDiagnostic diagnostic;
            bool applied = !custom && capability is IGatehouseTimingRelease release
                ? release.TryReleaseTiming(out diagnostic)
                : capability.TryApply(desired, out diagnostic);
            if (!applied)
                ReportTimingFailure(diagnostic, "APIShared rejected the requested gatehouse timing");
            else
            {
                ownsTiming = custom;
                lastTimingFailure = null;
            }
        }

        private void ReportTimingFailure(NativeCapabilityDiagnostic diagnostic, string fallback)
        {
            string failure = diagnostic == null
                ? fallback
                : $"{fallback}: state={diagnostic.State}, reason={diagnostic.Reason}, conflictOwner={diagnostic.ConflictOwnerGuid ?? "none"}";
            if (string.Equals(lastTimingFailure, failure, StringComparison.Ordinal))
                return;
            lastTimingFailure = failure;
            LogError(failure + ". Gatehouse timing customization remains disabled; other gatehouse automation stays active.");
        }

        private void InstallHudChangeHooks()
        {
            Hook pendingHud = null;
            Hook pendingEditor = null;
            try
            {
                MethodInfo hudMethod = typeof(MainViewModel).GetMethod(
                    nameof(MainViewModel.InBuildingGameAction), BindingFlags.Public | BindingFlags.Instance);
                MethodInfo editorMethod = typeof(EditorDirector).GetMethod(
                    nameof(EditorDirector.SetEditorPlayerID), BindingFlags.Public | BindingFlags.Instance,
                    null, new[] { typeof(int) }, null);
                if (hudMethod == null || editorMethod == null)
                    throw new MissingMethodException("Gatehouse HUD change publisher is unavailable.");
                pendingHud = new Hook(hudMethod, (BuildingHudActionDelegate)OnBuildingHudAction);
                buildingHudTrampoline = pendingHud.GenerateTrampoline<BuildingHudActionDelegate>();
                pendingEditor = new Hook(editorMethod, (EditorPlayerActionDelegate)OnEditorPlayerAction);
                editorPlayerTrampoline = pendingEditor.GenerateTrampoline<EditorPlayerActionDelegate>();
                buildingHudHook = pendingHud;
                editorPlayerHook = pendingEditor;
            }
            catch
            {
                try { pendingEditor?.Undo(); } catch { }
                try { pendingEditor?.Dispose(); } catch { }
                try { pendingHud?.Undo(); } catch { }
                try { pendingHud?.Dispose(); } catch { }
                throw;
            }
        }

        private void OnBuildingHudAction(MainViewModel viewModel)
        {
            buildingHudTrampoline(viewModel);
            RefreshHudStateSafely();
        }

        private void OnEditorPlayerAction(EditorDirector editor, int playerId)
        {
            editorPlayerTrampoline(editor, playerId);
            if (editorSessionActive)
                RefreshHudStateSafely();
        }

        private void OnBuildingDeleted(BuildingDeleteEventArgs args)
        {
            if (args == null || args.Phase != EventHookPhase.Post)
                return;
            int buildingId = args.BuildingId;
            // Raised for every building of every player for the whole process. Pre-filter on the
            // raising thread (plain reads) so only a deleted selected building costs a closure
            // and dispatch; the Unity-thread action re-checks the live state.
            if (!mapActive || GamePlayerManagerAPI.Instance.GetSelectedBuildingId() != buildingId)
                return;
            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(() =>
            {
                if (mapActive && GamePlayerManagerAPI.Instance.GetSelectedBuildingId() == buildingId)
                    RefreshHudStateSafely();
            });
        }

        private void OnBuildingSpawned(BuildingSpawnEventArgs args)
        {
            // Pending locators exist only in an editor session; skip the closure otherwise.
            if (args == null || args.Phase != EventHookPhase.Post ||
                !editorSessionActive || pendingMapLocators.Count == 0)
                return;
            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(() =>
            {
                if (editorSessionActive && pendingMapLocators.Count != 0)
                    RefreshHudStateSafely();
            });
        }

        private void RefreshHudStateSafely()
        {
            try { RefreshHudState(); }
            catch (Exception ex) { LogFailure($"gatehouse HUD refresh failed: {ex}"); }
        }

        private void TryLoadButtonIcon()
        {
            if (iconLoadAttempted || !MainViewModel.viewModelLoaded ||
                MainViewModel.Instance?.HUDBuildingPanel == null)
                return;

            // The plugin initializes before the game HUD; decode once its panel is available.
            iconLoadAttempted = true;
            if (!GameAssetManagerAPI.Instance.GetFileBinaryContent(AutomationIconAssetPath, out byte[] imageBytes) ||
                imageBytes == null || imageBytes.Length == 0)
            {
                LogError($"gatehouse automation icon could not be loaded from '{AutomationIconAssetPath}'.");
                return;
            }

            TextureSource icon = MainViewModel.Instance.LoadImageFile(imageBytes);
            if (icon == null)
            {
                LogError($"gatehouse automation icon decoding failed for '{AutomationIconAssetPath}'.");
                return;
            }

            buttonViewModel.SetIcon(icon);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"gatehouse automation icon loaded: asset='{AutomationIconAssetPath}', bytes={imageBytes.Length}.");
        }

        // The button's command: the gate of the section's current showing.
        private void ToggleShownGatehouse()
        {
            try
            {
                BuildingPanelContext context = panelSection?.Current?.Context;
                if (context == null || !ManualControlAvailable || loadedMapStatePending ||
                    !Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod) || !mapActive)
                    return;
                RefreshEditorReadiness();

                int playerId = ActingPlayer(context);
                int buildingId = context.BuildingId;
                if (!TryGetOwnedGatehouse(buildingId, playerId, out GameBuilding* building, out string failure) ||
                    building->r_GlobalId != context.GlobalId)
                {
                    LogError($"gatehouse automation toggle rejected: buildingId={buildingId}, playerId={playerId}, reason={failure}.");
                    return;
                }

                int globalId = (int)building->r_GlobalId;
                bool automaticEnabled;
                lock (stateLock)
                    automaticEnabled = manualOnlyGateGlobalIds.Contains(globalId);
                if (context.IsPresented)
                {
                    // The presenter runs its own authorized execution, which ends in ExecuteGateAction.
                    if (!BuildingPanelSections.TrySubmitAction(context, ExtraFeaturesPlugin.PluginGuid, GateAutomaticAction,
                            automaticEnabled ? 1 : 0, out string reason))
                        LogError($"gatehouse automation toggle for player {playerId} not submitted: buildingId={buildingId}, reason={reason}.");
                    return;
                }
                if (multiplayerFeatureGate.BlocksLocalStateChanges)
                {
                    if (!TrySendChore(playerId, globalId, automaticEnabled))
                        return;
                }
                else
                {
                    TryApplyManualState(playerId, globalId, automaticEnabled, "local", synchronized: false);
                }
            }
            catch (Exception ex)
            {
                LogError($"gatehouse automation toggle failed: {ex}");
            }
        }

        private bool TrySendChore(int playerId, int globalId, bool automaticEnabled)
        {
            if (!IsChoreTransportReady())
            {
                LogError("gatehouse automation toggle refused in multiplayer because the Chore transport is unavailable.");
                return false;
            }

            int operationId = NextOperationId();
            var packet = new GatehouseAutomationPacket
            {
                ProtocolVersion = ChoreProtocolVersion,
                PlayerId = playerId,
                OperationId = operationId,
                BuildingGlobalId = globalId,
                AutomaticEnabled = automaticEnabled
            };
            NetworkSendResult result = packetChannel.Send(packet);
            if (!result.Submitted)
            {
                LogError($"gatehouse Chore was not queued; no local change was applied: operationId={operationId}, globalId={globalId}, reason={result.Reason}.");
                return false;
            }

            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"gatehouse Chore queued: operationId={operationId}, globalId={globalId}, automaticEnabled={automaticEnabled}, bodyBytes={result.BodyBytes}.");
            return true;
        }

        private void OnPacketReceived(GatehouseAutomationPacket packet)
        {
            if (!Shared.GameplayModActivationGate.IsAllowed)
                return;

            if (packet == null || packet.ProtocolVersion != ChoreProtocolVersion ||
                packet.PlayerId <= 0 || packet.BuildingGlobalId <= 0)
            {
                LogError("rejected a gatehouse Chore with an invalid payload.");
                return;
            }

            try
            {
                TryApplyManualState(packet.PlayerId, packet.BuildingGlobalId, packet.AutomaticEnabled,
                    $"Chore operationId={packet.OperationId}", synchronized: true);
            }
            catch (Exception ex)
            {
                LogError($"gatehouse Chore execution failed: operationId={packet.OperationId}, exception={ex}");
            }
        }

        // synchronized: the call belongs to a synchronized simulation command of the current tick (Chore, building action).
        private bool TryApplyManualState(int playerId, int globalId, bool automaticEnabled, string source, bool synchronized)
        {
            if (!IsManualStateSupported || !Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod))
                return false;

            // Chore packets already hold the monitor on the engine thread (re-entrant); the
            // single-player click arrives on the main thread and must not race the simulation.
            int buildingId;
            byte gateState;
            lock (EngineLock.Gate)
            {
                // Chore54 can start repair halfway through the native due list. The gate
                // command still belongs to that tick and is included in late host capture.
                if (!IsManualStateSupported || (gateRepairing && !synchronized))
                    return false;
                if (!TryFindGatehouseByGlobalId(globalId, out GameBuilding* building, out buildingId) ||
                    building->r_PlayerIdOwner != playerId)
                {
                    LogError($"gatehouse state change rejected because the owned gatehouse could not be resolved: source={source}, globalId={globalId}, playerId={playerId}.");
                    return false;
                }

                lock (stateLock)
                {
                    bool changed = automaticEnabled
                        ? manualOnlyGateGlobalIds.Remove(globalId)
                        : manualOnlyGateGlobalIds.Add(globalId);
                    if (changed)
                        PublishManualGateIdsLocked();
                }

                SetManualGateTimer(building, !automaticEnabled);
                gateState = building->r_GateState;
            }

            // The section's next GUI check shows the new state.
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"gatehouse automatic state applied: source={source}, buildingId={buildingId}, globalId={globalId}, owner={playerId}, automaticEnabled={automaticEnabled}, gateState={gateState}.");
            return true;
        }

        private void OnGatehouseQuery(GatehouseQueryEventArgs args)
        {
            if (loadedMapStatePending || !Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod) || args == null)
                return;

            try
            {
                // Cheap building checks first; the path-record lookup scans every record.
                if (!TryGetLiveGatehouseBuilding(args.BuildingId, out GameBuilding* building))
                    return;

                // The Script Extender supplies the normal one-based game ID.
                // Validate that boundary directly; applying the old +1 correction
                // would silently select the adjacent unit for most valid values.
                int eventUnitId = args.UnitId;
                Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                if (!Shared.GatehouseQueryUnitIdPolicy.TryValidateGameId(
                        eventUnitId,
                        units.Length,
                        out int unitId) ||
                    !APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                    unit == null)
                {
                    return;
                }

                // Only candidates outside the active native rule are safe to skip.
                if (GatehouseClosingRules.IsDefinitelyOutsideRange(in *building, in *unit) ||
                    !HasLivePathConnectionForQuery(args.BuildingId, building))
                {
                    return;
                }

                // The Script Extender replaces these Vanilla comparisons at the
                // native hook. Re-evaluate them for the corrected candidate slot.
                bool vanillaCandidateCanClose =
                    APIShared.UnitAccess.IsReallyAlive(unit) &&
                    unit->r_UnitChimp != eChimps.CHIMP_TYPE_LION &&
                    unit->r_ControllableForPlayerId != 0;
                // Preserve an intentional decision made by an earlier event
                // subscriber; only repair the Script Extender's broken default.
                args.ShouldClose = Shared.GatehouseQueryUnitIdPolicy.ResolveCandidateDecision(
                    args.ShouldClose,
                    vanillaCandidateCanClose);
                if (args.ShouldClose != true)
                    return;

                int globalId = (int)building->r_GlobalId;
                if (!firstQueryLogged)
                {
                    firstQueryLogged = true;
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        Shared.DebugLogHelper.LogDebug(
                            log,
                            $"Extra Features gatehouse query hook confirmed: buildingId={args.BuildingId}, eventUnitId={eventUnitId}, validatedUnitId={unitId}, globalId={globalId}, owner={building->r_PlayerIdOwner}, tileX={building->r_TilePositionXBegin}, tileY={building->r_TilePositionYBegin}.");
                }

                // A manual gate still supplies Vanilla's enemy decision to automatic bridges.
                // APIShared prevents the local gate command and filters each linked recipient.

            }
            catch (Exception ex)
            {
                LogFailure($"gatehouse automation query failed: buildingId={args.BuildingId}, rawUnitSpanIndex={args.UnitId}, error={ex}");
            }
        }

        private byte[] SaveState(SaveContext context)
        {
            if (!Shared.GameplayModActivationGate.IsAllowed)
                return null;

            bool editorMapSave = context.IsMapEditorSave;
            if ((!context.IsSaveFile && !editorMapSave) || (!mapActive && !editorMapSave))
                return null;

            int[] ids;
            GatehouseMapLocator[] locators;
            lock (stateLock)
            {
                ids = new int[manualOnlyGateGlobalIds.Count];
                manualOnlyGateGlobalIds.CopyTo(ids);
                locators = editorMapSave
                    ? BuildMapLocators()
                    : Array.Empty<GatehouseMapLocator>();
            }
            Array.Sort(ids);
            byte[] bytes = MessagePackSerializer.Serialize(new GatehouseAutomationSaveState
            {
                Version = GatehouseAutomationSaveState.CurrentVersion,
                ManualOnlyGateGlobalIds = editorMapSave ? Array.Empty<int>() : ids,
                ManualOnlyGateLocators = locators
            });
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"gatehouse state saved: context={(editorMapSave ? "editor-map" : "save-file")}, globalIds={(editorMapSave ? 0 : ids.Length)}, locators={locators.Length}, payloadBytes={bytes.Length}.");
            return bytes;
        }

        private void LoadState(byte[] bytes, LoadContext context)
        {
            GatehouseAutomationSaveState state = MessagePackSerializer.Deserialize<GatehouseAutomationSaveState>(bytes);
            bool supportedVersion = state != null && (state.Version == 1 || state.Version == GatehouseAutomationSaveState.CurrentVersion);
            int[] savedIds = state?.ManualOnlyGateGlobalIds ?? Array.Empty<int>();
            GatehouseMapLocator[] savedLocators = state?.ManualOnlyGateLocators ?? Array.Empty<GatehouseMapLocator>();
            if (!supportedVersion)
            {
                throw new InvalidOperationException("The gatehouse save state has an unsupported version or invalid entry count.");
            }

            var loadedIds = new HashSet<int>();
            for (int index = 0; index < savedIds.Length; index++)
            {
                int globalId = savedIds[index];
                if (globalId <= 0 || !loadedIds.Add(globalId))
                    throw new InvalidOperationException($"The gatehouse save state contains an invalid or duplicate global ID: {globalId}.");
            }

            ValidateLocators(savedLocators);
            InvalidateGateQueryCache();

            int manualOnlyCount;
            int pendingLocatorCount;
            lock (stateLock)
            {
                manualOnlyGateGlobalIds.Clear();
                pendingMapLocators.Clear();
                loadedMapStatePending = true;
                if (context.IsSaveFile)
                {
                    manualOnlyGateGlobalIds.UnionWith(loadedIds);
                }
                else
                {
                    pendingMapLocators.AddRange(savedLocators);
                }

                PublishManualGateIdsLocked();
                manualOnlyCount = manualOnlyGateGlobalIds.Count;
                pendingLocatorCount = pendingMapLocators.Count;
            }

            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"gatehouse state loaded: context={(context.IsSaveFile ? "save-file" : "map")}, version={state.Version}, manualOnly={manualOnlyCount}, pendingLocators={pendingLocatorCount}, payloadBytes={bytes.Length}.");
        }

        // Caller holds stateLock.
        private GatehouseMapLocator[] BuildMapLocators()
        {
            var locators = new List<GatehouseMapLocator>(manualOnlyGateGlobalIds.Count + pendingMapLocators.Count);
            var identities = new HashSet<string>(StringComparer.Ordinal);
            foreach (int globalId in manualOnlyGateGlobalIds)
            {
                if (TryFindGatehouseByGlobalId(globalId, out GameBuilding* building, out _))
                    AddUniqueLocator(locators, identities, CreateLocator(building));
                else
                    LogFailure($"gatehouse editor-map save could not resolve manual-only globalId={globalId}");
            }
            for (int index = 0; index < pendingMapLocators.Count; index++)
                AddUniqueLocator(locators, identities, pendingMapLocators[index]);

            locators.Sort(CompareLocators);
            return locators.ToArray();
        }

        // Without the engine monitor Initialize failed closed, so no gate state was ever loaded.
        private void ResolvePendingMapLocators(bool removeUnresolved)
        {
            if (!EngineLock.TryGetGate(out object engineGate))
                return;
            lock (engineGate)
            lock (stateLock)
                ResolvePendingMapLocatorsLocked(removeUnresolved);
        }

        private void ResolvePendingMapLocatorsLocked(bool removeUnresolved)
        {
            if (pendingMapLocators.Count == 0)
                return;
            int resolved = 0;
            int ambiguous = 0;
            var remaining = new List<GatehouseMapLocator>();
            for (int index = 0; index < pendingMapLocators.Count; index++)
            {
                GatehouseMapLocator locator = pendingMapLocators[index];
                int matches = FindGatehouseByLocator(locator, out GameBuilding* building);
                if (matches == 1)
                {
                    manualOnlyGateGlobalIds.Add((int)building->r_GlobalId);
                    // Editor locators can resolve later than ApplySettings (HUD/spawn event).
                    // Release a saved sentinel when disabled; never reintroduce it from a late load.
                    SetManualGateTimer(building,
                        automationReady && Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod));
                    resolved++;
                }
                else
                {
                    if (matches > 1)
                        ambiguous++;
                    if (!removeUnresolved)
                        remaining.Add(locator);
                    else
                        LogFailure($"gatehouse map locator could not be resolved uniquely: {FormatLocator(locator)}, matches={matches}");
                }
            }

            pendingMapLocators.Clear();
            pendingMapLocators.AddRange(remaining);
            if (resolved > 0)
                PublishManualGateIdsLocked();
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"gatehouse map locators resolved: resolved={resolved}, pending={pendingMapLocators.Count}, ambiguous={ambiguous}, finalPass={removeUnresolved}.");
        }

        public void BeginEditorMap()
        {
            InvalidateGateQueryCache();
            loadedMapStatePending = false;
            mapActive = true;
            editorSessionActive = true;
            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(RefreshHudStateSafely);
        }

        private void RefreshEditorReadiness()
        {
            if (!editorSessionActive || !mapActive) return;
            // Runs on every HUD refresh; take the engine monitor below only when there is work.
            lock (stateLock)
            {
                if (pendingMapLocators.Count == 0 && manualOnlyGateGlobalIds.Count == 0)
                    return;
            }

            int activePlayerId = EditorDirector.instance?.ActivePlayerID ?? -1;
            if (activePlayerId < 1 || activePlayerId > GamePlayerManagerAPI.MAX_PLAYERS ||
                GameData.Instance?.lastGameState == null || !MainViewModel.viewModelLoaded ||
                MainViewModel.Instance?.HUDBuildingPanel == null)
            {
                return;
            }

            ResolvePendingMapLocators(removeUnresolved: false);
            ReconcileManualGateTimers(removeMissing: false);
        }

        private static GatehouseMapLocator CreateLocator(GameBuilding* building)
        {
            return new GatehouseMapLocator
            {
                OwnerPlayerId = building->r_PlayerIdOwner,
                BuildingType = (int)building->r_BuildingType,
                TileXBegin = building->r_TilePositionXBegin,
                TileYBegin = building->r_TilePositionYBegin,
                AccessTileX = building->r_TileAccessPositionX,
                AccessTileY = building->r_TileAccessPositionY
            };
        }

        private static int FindGatehouseByLocator(GatehouseMapLocator locator, out GameBuilding* building)
        {
            building = null;
            int matches = 0;
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int spanIndex = 0; spanIndex < buildings.Length; spanIndex++)
            {
                ref GameBuilding candidate = ref buildings[spanIndex];
                if (candidate.r_AliveState != AliveState.IsAlive ||
                    candidate.r_PlayerIdOwner != locator.OwnerPlayerId ||
                    (int)candidate.r_BuildingType != locator.BuildingType ||
                    candidate.r_TilePositionXBegin != locator.TileXBegin ||
                    candidate.r_TilePositionYBegin != locator.TileYBegin ||
                    candidate.r_TileAccessPositionX != locator.AccessTileX ||
                    candidate.r_TileAccessPositionY != locator.AccessTileY)
                {
                    continue;
                }

                int candidateId = spanIndex + 1;
                if (!TryGetLiveGatehouse(candidateId, out GameBuilding* candidateBuilding, out _))
                    continue;
                matches++;
                building = candidateBuilding;
            }
            return matches;
        }

        private static void ValidateLocators(GatehouseMapLocator[] locators)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < locators.Length; index++)
            {
                GatehouseMapLocator locator = locators[index];
                if (locator == null || !locator.HasValidShape ||
                    !seen.Add(FormatLocator(locator)))
                {
                    throw new InvalidOperationException($"The gatehouse save state contains an invalid or duplicate map locator at index {index}.");
                }
            }
        }

        private static void AddUniqueLocator(
            List<GatehouseMapLocator> locators,
            HashSet<string> identities,
            GatehouseMapLocator candidate)
        {
            if (candidate == null || !identities.Add(FormatLocator(candidate)))
                return;
            locators.Add(candidate);
        }

        private static int CompareLocators(GatehouseMapLocator left, GatehouseMapLocator right)
        {
            int result = left.OwnerPlayerId.CompareTo(right.OwnerPlayerId);
            if (result != 0) return result;
            result = left.BuildingType.CompareTo(right.BuildingType);
            if (result != 0) return result;
            result = left.TileXBegin.CompareTo(right.TileXBegin);
            if (result != 0) return result;
            result = left.TileYBegin.CompareTo(right.TileYBegin);
            if (result != 0) return result;
            result = left.AccessTileX.CompareTo(right.AccessTileX);
            return result != 0 ? result : left.AccessTileY.CompareTo(right.AccessTileY);
        }

        private static string FormatLocator(GatehouseMapLocator locator) =>
            locator.IdentityKey;

        private void ReconcileManualGateTimers(bool removeMissing)
        {
            if (!EngineLock.TryGetGate(out object engineGate))
                return;
            lock (engineGate)
            lock (stateLock)
                ReconcileManualGateTimersLocked(removeMissing);
        }

        private void ReconcileManualGateTimersLocked(bool removeMissing)
        {
            if (!ManualControlAvailable || !Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod) || manualOnlyGateGlobalIds.Count == 0)
                return;

            List<int> missing = removeMissing ? new List<int>() : null;
            foreach (int globalId in manualOnlyGateGlobalIds)
            {
                if (TryFindGatehouseByGlobalId(globalId, out GameBuilding* building, out _))
                    SetManualGateTimer(building, true);
                else
                    missing?.Add(globalId);
            }

            if (missing != null)
            {
                for (int index = 0; index < missing.Count; index++)
                    manualOnlyGateGlobalIds.Remove(missing[index]);
                if (missing.Count > 0)
                {
                    PublishManualGateIdsLocked();
                    LogWarning($"ignored {missing.Count} saved gatehouse IDs that do not resolve on the loaded map.");
                }
            }
        }

        private void ReleaseManualGateTimers()
        {
            if (!EngineLock.TryGetGate(out object engineGate))
                return;
            lock (engineGate)
            lock (stateLock)
                ReleaseManualGateTimersLocked();
        }

        private void ReleaseManualGateTimersLocked()
        {
            if (gateRepairing || Shared.GameplayModActivationGate.Snapshot.IsRealMultiplayer && !gateResyncReady)
                return;
            foreach (int globalId in manualOnlyGateGlobalIds)
            {
                if (TryFindGatehouseByGlobalId(globalId, out GameBuilding* building, out _))
                    SetManualGateTimer(building, false);
            }
        }

        private void ResetMapState()
        {
            int manualOnlyCount;
            if (EngineLock.TryGetGate(out object engineGate))
            {
                lock (engineGate)
                    manualOnlyCount = ClearMapGateState();
            }
            else
            {
                // Initialize failed closed: there are no native gate timers to release.
                manualOnlyCount = ClearMapGateState();
            }

            if (mapActive && Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"gatehouse map state cleared: manualOnly={manualOnlyCount}.");
            mapActive = false;
            editorSessionActive = false;
            loadedMapStatePending = false;
            loggedButtonContext = null;
            firstQueryLogged = false;
            failureLogs = 0;
        }

        // Caller holds the engine monitor whenever it is available.
        private int ClearMapGateState()
        {
            lock (stateLock)
            {
                // The mode gate can close while the current native map is still alive.
                // Release our permanent-manual sentinel before discarding its identities.
                if (!loadedMapStatePending)
                    ReleaseManualGateTimersLocked();
                int manualOnlyCount = manualOnlyGateGlobalIds.Count;
                manualOnlyGateGlobalIds.Clear();
                PublishManualGateIdsLocked();
                pendingMapLocators.Clear();
                gateRepairing = false;
                InvalidateGateQueryCache();
                return manualOnlyCount;
            }
        }

        private static bool TryGetOwnedGatehouse(int buildingId, int playerId, out GameBuilding* building, out string failure)
        {
            building = null;
            failure = string.Empty;
            if (!TryGetLiveGatehouse(buildingId, out building, out _))
            {
                failure = "not-a-live-gatehouse";
                return false;
            }
            if (building->r_PlayerIdOwner != playerId)
            {
                failure = $"owner-{building->r_PlayerIdOwner}-does-not-match-{playerId}";
                building = null;
                return false;
            }
            if (building->r_GlobalId == 0 || building->r_GlobalId > int.MaxValue)
            {
                failure = "invalid-global-id";
                building = null;
                return false;
            }
            return true;
        }

        private static bool TryFindGatehouseByGlobalId(int globalId, out GameBuilding* building, out int buildingId)
        {
            building = null;
            buildingId = 0;
            if (globalId <= 0)
                return false;

            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int spanIndex = 0; spanIndex < buildings.Length; spanIndex++)
            {
                ref GameBuilding candidate = ref buildings[spanIndex];
                if (candidate.r_AliveState != AliveState.IsAlive || candidate.r_GlobalId != (uint)globalId)
                    continue;

                int candidateId = spanIndex + 1;
                if (TryGetLiveGatehouse(candidateId, out building, out _))
                {
                    buildingId = candidateId;
                    return true;
                }
            }
            return false;
        }

        private static void SetManualGateTimer(GameBuilding* building, bool manual)
        {
            // The bridge command/state lives in different bytes; never write a gate timer there.
            if (building != null && IsGatehouseType(building->r_BuildingType))
                building->r_GateDoNotCloseForTicks = manual ? (short)-1 : (short)0;
        }

        private bool IsChoreTransportReady() =>
            networkInitialized && packetChannel?.IsAvailable == true;

        private int NextOperationId()
        {
            if (nextOperationId == int.MaxValue)
                nextOperationId = 0;
            return ++nextOperationId;
        }

        private static bool IsMapEditor() => APIShared.GameModes.GameModeHelper.IsMapEditor();

        private static string DescribeBuilding(int buildingId)
        {
            if (buildingId <= 0)
                return "none";
            if (!global::APIShared.BuildingAccess.TryGetById(buildingId, out GameBuilding* building, out _) || building == null)
                return "unresolvable";
            return $"type={building->r_BuildingType},alive={building->r_AliveState},owner={building->r_PlayerIdOwner},globalId={building->r_GlobalId}";
        }

        private void LogFailure(string message)
        {
            if (failureLogs >= MaximumFailureLogs)
                return;
            failureLogs++;
            LogWarning($"{message}. Vanilla remains authoritative ({failureLogs}/{MaximumFailureLogs}).");
        }

        // Diagnostics are a startup snapshot; skip the closure and dispatch when they are off.
        private void LogInfo(string message, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0)
        {
            if (!Shared.DebugLogHelper.DiagnosticsEnabled) return;
            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(
                () => Shared.DebugLogHelper.LogDebugLimited(log, callerFile + ":" + callerLine, message));
        }
        private void LogWarning(string message, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0) => Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(
            () => Shared.DebugLogHelper.LogWarningLimited(log, callerFile + ":" + callerLine, message));
        private void LogError(string message, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0) => Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(
            () => Shared.DebugLogHelper.LogErrorLimited(log, callerFile + ":" + callerLine, message));
    }
}
