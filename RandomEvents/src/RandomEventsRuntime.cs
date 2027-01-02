using APIShared.GameModes;
using BepInEx.Logging;
using CrusaderDE;
using MessagePack;
using R3;
using SHCDESE.API;
using SHCDESE.API.Components.Network;
using SHCDESE.API.Components.SaveData;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.MapLoader;
using SHCDESE.EventAPI.Network;
using SHCDESE.GameGlobals;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Shared;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace RandomEvents
{
    internal sealed partial class RandomEventsRuntime : IDisposable
    {
        private const string SaveDataIdentifier = "serp-randomevents-state";
        private const int RabbitSpawnRadius = 12;
        private const int LionSpawnRadius = 12;
        private const int BanditVisualPlayerId = 0;
        private const int MaximumBanditGroups = 5;
        private const int UnitBoundRva = 0x3668E34;
        private const int AiQuotaRva = 0x37EF950;
        private const int HumanQuotaRva = 0x37EF954;
        private IntPtr capacityModule;
        private const int ScaledStrengthTenthsPerUnit = 10;
        private const int ScaledStrengthMonthsPerPeriod = 3;
        private static int EventKindCount => RandomEventDefinitions.All.Length;
        private const int BanditGroupActivationDelayTicks = 20;
        private const int ChoreProtocolVersion = 4;
        private const int MultiplayerStartupDelayMilliseconds = 5000;
        private const int MultiplayerStartupMinimumTicks = 30;
        private const int PeaceTimeActiveFlagRva = 0x38722DC;

        private readonly ManualLogSource log;
        private readonly Shared.LogRateGate banditActivationLogGate = new Shared.LogRateGate();
        private readonly RandomEventsSettingsViewModel settings;
        private readonly RandomEventsChatAnnouncements chatAnnouncements = new RandomEventsChatAnnouncements();
        private readonly Action drainChatAnnouncements;
        private readonly Func<long> getChatSession;
        private readonly Func<bool> isChatEnabled;
        private readonly Func<RandomEventChatAnnouncement, bool> displayChatAnnouncement;
        private readonly Action<Exception> reportChatFailure;
        private APIShared.Presentation.IUiFrameWorkRegistration chatWork;
        private readonly ScenarioSignpostRegistry signpostRegistry;
        private readonly SignpostPlacementService signpostPlacement;
        private readonly NativeVanillaEventDispatcher nativeEventDispatcher;
        private readonly NativeWildlifeEventDispatcher nativeWildlifeDispatcher;
        private readonly NativeBanditEventSupport nativeBanditSupport;
        private readonly List<IDisposable> subscriptions = new List<IDisposable>();
        private List<PendingBanditGroup> pendingBanditGroups = new List<PendingBanditGroup>();
        private readonly HashSet<int> initializationAcknowledgedPlayerIds = new HashSet<int>();
        private readonly ConcurrentQueue<QueuedInitializationAck> initializationAckQueue =
            new ConcurrentQueue<QueuedInitializationAck>();
        private bool initialized;
        private bool disposed;
        private bool tickSubscribed;
        private bool saveHandlerRegistered;
        private readonly RandomEventsStartState startState = new RandomEventsStartState();
        private bool mapActive;
        private long currentSessionId;
        private bool mapStartedFromMultiplayerSave;
        private int lastSignpostAttemptTick = int.MinValue;
        private bool banditEventsEnabled = true;
        private bool networkInitialized;
        private bool isRealMultiplayer;
        private bool isLocalHost;
        private bool initializationChoreQueued;
        private bool multiplayerInitializationReceived;
        private bool batchChoreQueued;
        private bool signpostChoreQueued;
        private bool multiplayerInitializationConfirmed;
        private bool startupDelayLogged;
        private int initializationAttemptCount;
        private int nextOperationId;
        private int initializationOperationId;
        private int lastRandomEventsChoreQueuedTick = int.MinValue;
        private long mapStartTimestamp;
        private long lastInitializationSendTimestamp;
        private byte[] initializationStateDigest = Array.Empty<byte>();
        private byte[] cachedInitializationBody = Array.Empty<byte>();
        private RandomEventsInitializationChorePacket cachedInitializationPacket;
        private string cachedInitializationBodyHash = string.Empty;
        private RandomEventsCooldownEncoding cachedInitializationCooldownEncoding;
        private int acceptedInitializationOperationId;
        private string acceptedInitializationBodyHash = string.Empty;
        private R3PacketEventHook<RandomEventsInitializationChorePacket> initializationChorePacketHook;
        private IDisposable initializationChorePacketSubscription;
        private R3PacketEventHook<RandomEventsBatchChorePacket> batchChorePacketHook;
        private IDisposable batchChorePacketSubscription;
        private R3PacketEventHook<RandomEventsSignpostChorePacket> signpostChorePacketHook;
        private IDisposable signpostChorePacketSubscription;
        private R3PacketEventHook<RandomEventsInitializationAckPacket> initializationAckPacketHook;
        private IDisposable initializationAckPacketSubscription;
        private RandomEventsRuntimeState state;
        private RandomEventsRuntimeState deferredPreparedState;
        private IntPtr peaceTimeActiveFlagAddress;
        private bool peaceTimeReadFailureLogged;

        public RandomEventsRuntime(ManualLogSource log, RandomEventsSettingsViewModel settings)
        {
            this.log = log;
            this.settings = settings;
            drainChatAnnouncements = DrainChatAnnouncements;
            getChatSession = () => System.Threading.Interlocked.Read(ref currentSessionId);
            isChatEnabled = () => settings.ShowEventChatMessages && Shared.GameplayModActivationGate.IsAllowed;
            displayChatAnnouncement = TryDisplayChatAnnouncement;
            reportChatFailure = ex => LogWarning($"Random Events chat announcement failed: {ex}");
            Shared.GameplayModActivationGate.Initialize(log, RandomEventsPlugin.PluginGuid, RandomEventsPlugin.PluginName, () => settings.EnableMod);
            Shared.GameplayModActivationGate.StateChanged += OnModeAllowedChanged;
            signpostRegistry = new ScenarioSignpostRegistry(log);
            signpostPlacement = new SignpostPlacementService(log, signpostRegistry);
            nativeEventDispatcher = new NativeVanillaEventDispatcher(log);
            nativeWildlifeDispatcher = new NativeWildlifeEventDispatcher(log, nativeEventDispatcher);
            nativeBanditSupport = new NativeBanditEventSupport(log);
        }

        public void InitializeNative(IntPtr libraryHandle, ReadOnlySpan<byte> memory, bool referenceHashMatches)
        {
            capacityModule = referenceHashMatches && memory.Length >= HumanQuotaRva + sizeof(int)
                ? libraryHandle : IntPtr.Zero;
            if (capacityModule == IntPtr.Zero)
                LogError("Random Events spawn limits unavailable (DLL identity or image bounds). Direct unit spawns disabled.");
            else
                LogSupportInfo($"Random Events spawn limits resolved by reference RVA: bound=0x{UnitBoundRva:X}, AI=0x{AiQuotaRva:X}, human=0x{HumanQuotaRva:X}.");

            // This byte is Vanilla's active state, not the configured number of minutes.
            if (referenceHashMatches && libraryHandle != IntPtr.Zero &&
                memory.Length > PeaceTimeActiveFlagRva)
            {
                peaceTimeActiveFlagAddress = IntPtr.Add(libraryHandle, PeaceTimeActiveFlagRva);
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebug(log,
                        $"Random Events Vanilla Peace Time flag resolved by reference-rva: rva=0x{PeaceTimeActiveFlagRva:X}.");
            }
            else
            {
                peaceTimeActiveFlagAddress = IntPtr.Zero;
                LogError("Random Events Vanilla Peace Time flag unavailable: native hash, module handle, or image bounds did not match; combat and archer events remain suppressed.");
                peaceTimeReadFailureLogged = true;
            }
            try { signpostRegistry.InitializeNative(libraryHandle, memory, referenceHashMatches); }
            catch (Exception ex) { LogFeatureFailure("signpost integration", ex); }
            try { nativeEventDispatcher.InitializeNative(libraryHandle, memory, referenceHashMatches); }
            catch (Exception ex) { LogFeatureFailure("Vanilla event dispatcher", ex); }
            try { nativeWildlifeDispatcher.InitializeNative(libraryHandle, memory, referenceHashMatches); }
            catch (Exception ex) { LogFeatureFailure("wildlife dispatcher", ex); }
            try { nativeBanditSupport.InitializeNative(memory, referenceHashMatches); }
            catch (Exception ex) { LogFeatureFailure("bandit support", ex); }
        }

        public void InitializeNetwork()
        {
            if (networkInitialized)
                return;

            initializationChorePacketHook = GameNetworkAPI.Instance.GetPacketEventFor<RandomEventsInitializationChorePacket>();
            initializationChorePacketSubscription = initializationChorePacketHook.GetBaseHook().Observable.Subscribe(OnInitializationChorePacketReceived);
            batchChorePacketHook = GameNetworkAPI.Instance.GetPacketEventFor<RandomEventsBatchChorePacket>();
            batchChorePacketSubscription = batchChorePacketHook.GetBaseHook().Observable.Subscribe(OnBatchChorePacketReceived);
            signpostChorePacketHook = GameNetworkAPI.Instance.GetPacketEventFor<RandomEventsSignpostChorePacket>();
            signpostChorePacketSubscription = signpostChorePacketHook.GetBaseHook().Observable.Subscribe(OnSignpostChorePacketReceived);
            initializationAckPacketHook = GameNetworkAPI.Instance.GetPacketEventFor<RandomEventsInitializationAckPacket>();
            initializationAckPacketSubscription = initializationAckPacketHook.GetBaseHook().Observable
                .Subscribe(OnInitializationAckPacketReceived);
            networkInitialized = true;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug($"Random Events Chore packets registered eagerly: initialization={initializationChorePacketHook.GetPacketId()}, batch={batchChorePacketHook.GetPacketId()}, signpost={signpostChorePacketHook.GetPacketId()}, protocolVersion={ChoreProtocolVersion}.");
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug($"Random Events initialization-ACK packet registered eagerly: packetId={initializationAckPacketHook.GetPacketId()}, protocolVersion={ChoreProtocolVersion}.");
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug($"Random Events Script Extender binary: {RandomEventsDiagnostics.DescribeScriptExtenderBinary()}.");
            string serializerTests = RandomEventsDiagnostics.RunSerializerSelfTests(ChoreProtocolVersion);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug($"Random Events Chore serializer self-tests passed: {serializerTests}.");
        }

        public void Initialize()
        {
            if (initialized)
                return;
            if (!APIShared.ApiShared.ForMod(RandomEventsPlugin.PluginGuid).Ui.TryRegisterBeforeRender(
                "chat-announcements", DrainChatAnnouncements, out chatWork, out string schedulingReason, 100))
                throw new InvalidOperationException("Chat announcement scheduling unavailable: " + schedulingReason);

            // Persistent state is shared infrastructure for every scheduled event. Starting
            // map/tick processing without it could repeat already executed batches after load.
            saveHandlerRegistered = ModSaveDataAPI.Instance.RegisterModDataHandler(
                SaveDataIdentifier, SaveState, LoadState, ResetMapState);
            if (!saveHandlerRegistered)
                throw new InvalidOperationException("Random Events save-data handler registration failed.");

            TrySubscribeFeature("gameplay session start", () =>
                Shared.GameplaySessionLifecycle.SubscribeStarted(log, OnSessionStarted));
            TrySubscribeFeature("map unload", () => Shared.MissionEvents.Ended
                .Subscribe(OnUnloadMap));
            try
            {
                GameTimeManagerAPI.Instance.OnTick += OnGameTick;
                tickSubscribed = true;
            }
            catch (Exception ex) { LogFeatureFailure("simulation tick", ex); }

            RegisterResync();

            initialized = true;
        }

        private void TrySubscribeFeature(string featureName, Func<IDisposable> subscribe)
        {
            try
            {
                IDisposable subscription = subscribe();
                if (subscription != null)
                    subscriptions.Add(subscription);
            }
            catch (Exception ex) { LogFeatureFailure(featureName, ex); }
        }

        private void LogFeatureFailure(string featureName, Exception ex)
        {
            Shared.DebugLogHelper.LogErrorLimited(log, "RandomEvents/RandomEventsRuntime/LogFeatureFailure", $"Random Events feature '{featureName}' failed and remains inactive; independent event types continue: {ex}");
        }

        public void Dispose()
        {
            if (disposed) return;
            chatWork?.CancelPending();
            Shared.GameplayModActivationGate.StateChanged -= OnModeAllowedChanged;
            if (tickSubscribed)
            {
                GameTimeManagerAPI.Instance.OnTick -= OnGameTick;
                tickSubscribed = false;
            }
            foreach (IDisposable subscription in subscriptions)
            {
                try { subscription.Dispose(); }
                catch (Exception ex) { LogFeatureFailure("subscription cleanup", ex); }
            }
            subscriptions.Clear();
            try { signpostPlacement.Dispose(); }
            catch (Exception ex) { LogFeatureFailure("signpost cleanup", ex); }
            if (saveHandlerRegistered)
            {
                try { ModSaveDataAPI.Instance.UnregisterModDataHandler(SaveDataIdentifier); }
                catch (Exception ex) { LogFeatureFailure("save-data cleanup", ex); }
                saveHandlerRegistered = false;
            }
            disposed = true;
        }

        private void OnSessionStarted(Shared.GameplaySessionStartedContext context)
        {
            if (context.IsEditor) { ResetMapState(); return; }
            if (!Shared.GameplayModActivationGate.IsAllowed)
            {
                ResetMapState();
                return;
            }
            currentSessionId = context.SessionId;
            startState.BeginSession(context.IsLoadedSave);
            mapActive = false;
            mapStartedFromMultiplayerSave = context.Notification != null &&
                context.Notification.Context.IsSave && context.Mode.IsRealMultiplayer;
            lastSignpostAttemptTick = int.MinValue;
            mapStartTimestamp = Stopwatch.GetTimestamp();
            startupDelayLogged = false;
        }

        private void OnUnloadMap(APIShared.MissionLifecycleNotification args)
        {
            ResetMapState();
        }

        private void OnModeAllowedChanged(bool allowed)
        {
            if (!allowed)
                ResetMapState();
        }

        private void ResetMapState()
        {
            repairedTimelineBeforeMonth = 0;
            startState.Reset();
            mapActive = false;
            currentSessionId = 0;
            mapStartedFromMultiplayerSave = false;
            banditEventsEnabled = true;
            isRealMultiplayer = false;
            isLocalHost = false;
            initializationChoreQueued = false;
            multiplayerInitializationReceived = false;
            multiplayerInitializationConfirmed = false;
            batchChoreQueued = false;
            signpostChoreQueued = false;
            startupDelayLogged = false;
            initializationOperationId = 0;
            initializationAttemptCount = 0;
            acceptedInitializationOperationId = 0;
            lastRandomEventsChoreQueuedTick = int.MinValue;
            mapStartTimestamp = 0;
            lastInitializationSendTimestamp = 0;
            initializationStateDigest = Array.Empty<byte>();
            cachedInitializationBody = Array.Empty<byte>();
            cachedInitializationPacket = null;
            cachedInitializationBodyHash = string.Empty;
            cachedInitializationCooldownEncoding = RandomEventsCooldownEncoding.None;
            acceptedInitializationBodyHash = string.Empty;
            initializationAcknowledgedPlayerIds.Clear();
            pendingBanditGroups.Clear();
            signpostPlacement.ResetMapState();
            state = null;
            deferredPreparedState = null;
        }

        private void OnGameTick(int tick)
        {
            try
            {
                DrainInitializationAcks();
                if (!Shared.GameplayModActivationGate.IsAllowed)
                    return;

                if (startState.MapStartPending)
                {
                    // OnStartMap(Post) can precede the running simulation. The first positive map tick is late
                    // enough for native map/GameData setup, while still preceding all Random Events work.
                    if (GameTimeManagerAPI.Instance.GetElapsedMapTicks() <= 0)
                        return;
                    startState.BeginFirstTick();
                    InitializeCurrentMap();
                }

                if (!mapActive || state == null)
                    return;

                ProcessPendingBanditGroups();

                int currentAbsoluteMonth = GetCurrentAbsoluteMonth();
                if (isRealMultiplayer)
                {
                    if (!multiplayerInitializationConfirmed)
                    {
                        if (isLocalHost)
                            ProcessInitializationHandshake(tick);
                        return;
                    }

                    if (isLocalHost && state.BatchPrepared && !batchChoreQueued)
                    {
                        TryQueueBatchChore();
                        return;
                    }

                    RetrySignpostInitialization(tick);
                    if (!isLocalHost || initializationChoreQueued || batchChoreQueued)
                        return;

                    if (currentAbsoluteMonth >= state.NextDueAbsoluteMonth)
                    {
                        if (!state.BatchPrepared) PrepareBatch();
                        TryQueueBatchChore();
                    }
                    return;
                }

                RetrySignpostInitialization(tick);
                if (currentAbsoluteMonth < state.NextDueAbsoluteMonth)
                    return;
                if (!state.BatchPrepared) PrepareBatch();
                ExecuteDueBatch();
            }
            catch (Exception ex)
            {
                LogError($"Persistent game-tick processing failed: {ex}");
            }
        }

        private void InitializeCurrentMap()
        {
            APIShared.GameModes.GameModeSnapshot gameMode = Shared.GameplayModActivationGate.Snapshot;
            string gameModeDetails = gameMode.ToDiagnosticString();
            if (!Shared.GameplayModActivationGate.IsAllowed)
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("Random Events disabled by the gameplay-mode gate: " + gameModeDetails);
                ResetMapState();
                return;
            }
            if (gameMode.IsRealMultiplayer)
            {
                InitializeMultiplayerMap(gameModeDetails);
                return;
            }

            if (!Shared.GameplayFeatureModePolicy.IsAllowed(
                RandomEventsPlugin.PluginGuid,
                Shared.GameplayFeatureId.RandomEventsRuntime,
                gameMode))
            {
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("Random Events disabled for map editor session.");
                }
                state = null;
                return;
            }

            RandomEventsConfigurationSnapshot configuration = CaptureConfiguration();
            if (startState.LoadedStateAvailable && TryCreateLoadedRuntimeState(configuration, out state))
            {
                // Native path components can change with the restored map, so signposts must be revalidated.
                state.SignpostsInitialized = !RandomEventDefinitions.RequiresSignposts(state.Chances);
                state.SignpostBuildingIds = new[] { -1, -1, -1, -1 };
                mapActive = configuration.Enabled;
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogInfo($"Random Events save state restored: session={currentSessionId}, mode=singleplayer.");
                return;
            }

            startState.DiscardLoadedState();
            if (!Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod))
            {
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("Random Events disabled by the effective map setting.");
                }
                state = null;
                return;
            }

            state = CreateFreshState(configuration);
            mapActive = true;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogInfo($"Random Events state initialized fresh: session={currentSessionId}, mode=singleplayer.");
        }

        private void InitializeMultiplayerMap(string gameModeDetails)
        {
            isRealMultiplayer = true;
            isLocalHost = GameNetworkAPI.IsLocalHost();
            if (!resyncRegistered)
            {
                DisableForNetwork("Random Events repair state is unavailable", gameModeDetails);
                return;
            }
            if (!networkInitialized || initializationChorePacketHook == null || batchChorePacketHook == null ||
                signpostChorePacketHook == null || initializationAckPacketHook == null ||
                GameGlobalsManager.Instance.ChoreManagerVA == 0)
            {
                DisableForNetwork("tick-aligned Chore transport is unavailable", gameModeDetails);
                return;
            }

            if (!Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod))
            {
                DisableForNetwork("disabled by the effective host setting", gameModeDetails);
                return;
            }

            if (!isLocalHost)
            {
                if (multiplayerInitializationReceived && state != null)
                {
                    mapActive = state.EffectiveEnabled;
                    return;
                }

                state = null;
                startState.DiscardLoadedState();
                mapActive = false;
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug($"Random Events multiplayer client waiting for host initialization Chore. Network details: {gameModeDetails}.");
                return;
            }

            RandomEventsConfigurationSnapshot configuration = CaptureConfiguration();
            if (!(startState.LoadedStateAvailable && TryCreateLoadedRuntimeState(configuration, out state)))
            {
                startState.DiscardLoadedState();
                state = CreateFreshState(configuration);
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogInfo($"Random Events state initialized fresh: session={currentSessionId}, mode=multiplayer-host.");
            }
            else
            {
                CaptureDeferredPreparedBatch();
                // Revalidate restored native signposts on every peer after the host snapshot arrives.
                state.SignpostsInitialized = !RandomEventDefinitions.RequiresSignposts(state.Chances);
                state.SignpostBuildingIds = new[] { -1, -1, -1, -1 };
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogInfo($"Random Events save state restored: session={currentSessionId}, mode=multiplayer-host.");
            }

            mapActive = state.EffectiveEnabled;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug(
                    $"Random Events multiplayer host prepared initialization and will wait for startup stability: " +
                    $"minimumElapsedMilliseconds={MultiplayerStartupDelayMilliseconds}, minimumElapsedTicks={MultiplayerStartupMinimumTicks}, " +
                    $"networkDetails={gameModeDetails}.");
        }

        private void RetrySignpostInitialization(int tick)
        {
            if (state == null || state.SignpostsInitialized || !RandomEventDefinitions.RequiresSignposts(state.Chances) ||
                (lastSignpostAttemptTick != int.MinValue && tick - lastSignpostAttemptTick < 30))
            {
                return;
            }

            lastSignpostAttemptTick = tick;
            if (isRealMultiplayer)
            {
                if (isLocalHost && multiplayerInitializationConfirmed && !signpostChoreQueued &&
                    (!signpostRegistry.IsAvailable ||
                     signpostPlacement.IsReadyForInitialization(state.IncludeAIPlayers)))
                    TryQueueSignpostInitializationChore();
                return;
            }

            signpostPlacement.TryInitialize(state);
        }

        private RandomEventsRuntimeState CreateFreshState(RandomEventsConfigurationSnapshot configuration)
        {
            byte[] seed = new byte[16];
            using (RandomNumberGenerator generator = RandomNumberGenerator.Create())
                generator.GetBytes(seed);

            // The native calendar has no elapsed-month counter, so persist this absolute baseline with the map.
            int startAbsoluteMonth = GetCurrentAbsoluteMonth();
            RandomEventsSchedule schedule = configuration.ScheduleForStart(startState.IsLoadedSave);
            var result = new RandomEventsRuntimeState
            {
                PrngState0 = BitConverter.ToUInt64(seed, 0),
                PrngState1 = BitConverter.ToUInt64(seed, 8),
                NextDueAbsoluteMonth = schedule.FirstDue(startAbsoluteMonth),
                StartAbsoluteMonth = startAbsoluteMonth,
                SharedCooldownUntilAbsoluteMonths = new int[EventKindCount],
                IndividualCooldownUntilAbsoluteMonths = new int[(GamePlayerManagerAPI.MAX_PLAYERS + 1) * EventKindCount],
                SignpostsInitialized = !RandomEventDefinitions.RequiresSignposts(configuration.Chances)
            };
            configuration.ApplyTo(result, schedule);
            return result;
        }

        private RandomEventsConfigurationSnapshot CaptureConfiguration()
        {
            int strengthKindCount = Enum.GetValues(typeof(RandomEventStrengthKind)).Length - 1;
            int[] minimums = new int[strengthKindCount];
            int[] maximums = new int[strengthKindCount];
            for (int index = 0; index < strengthKindCount; index++)
                settings.GetStrengthRange((RandomEventStrengthKind)(index + 1), out minimums[index], out maximums[index]);
            int[] chances = settings.SnapshotChances();
            for (int index = 0; index < chances.Length; index++)
                chances[index] = Math.Max(0, Math.Min(100, chances[index]));
            return new RandomEventsConfigurationSnapshot
            {
                Enabled = Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod),
                Schedule = new RandomEventsSchedule(settings.IntervalMonths, settings.SeparateIntervals,
                    settings.PositiveIntervalMonths, settings.NegativeIntervalMonths),
                StartDelayMonths = settings.StartDelayMonths,
                PositiveStartDelayMonths = settings.PositiveStartDelayMonths,
                NegativeStartDelayMonths = settings.NegativeStartDelayMonths,
                LimitMode = (RandomEventLimitMode)settings.EventLimitModeIndex,
                CooldownMonths = Math.Max(0, Math.Min(90, settings.CooldownMonths)),
                MultiplayerMode = Math.Max(0, Math.Min(1, settings.MultiplayerEventModeIndex)),
                IncludeAIPlayers = settings.IncludeAIPlayers,
                Chances = chances,
                StrengthMinimums = minimums,
                StrengthMaximums = maximums
            };
        }

        private void PrepareBatch()
        {
            int[] targetPlayerIds = GetLivingEventTargetPlayerIds();
            string prngBefore = RandomEventsDiagnostics.FormatPrng(state.PrngState0, state.PrngState1);
            RandomEventsBatchRoll.Prepare(state, targetPlayerIds, IsPeaceTimeActiveOrUnknown(), signpostRegistry.CanSelectSignposts);
            string actionDigest = RandomEventsDiagnostics.GetActionDigest(
                state.PreparedDirectKinds,
                state.PreparedDirectStrengths,
                state.PreparedDirectTargetPlayerIds);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug(
                    $"Random Events batch prepared: mode={(MultiplayerEventMode)state.MultiplayerMode}, " +
                    $"includeAIPlayers={state.IncludeAIPlayers}, dueAbsoluteMonth={state.NextDueAbsoluteMonth}, " +
                    $"actions={state.PreparedDirectKinds.Length}, targetPlayers=[{string.Join(",", targetPlayerIds)}], " +
                    $"prngBefore={prngBefore}, prngAfter={RandomEventsDiagnostics.FormatPrng(state.PrngState0, state.PrngState1)}, " +
                    $"actionDigest={actionDigest}, actionOrder={RandomEventsDiagnostics.DescribeActions(state.PreparedDirectKinds, state.PreparedDirectStrengths, state.PreparedDirectTargetPlayerIds)}, " +
                    $"stateDigest={RandomEventsDiagnostics.GetStateDigest(state)}.");
        }

        private bool IsPeaceTimeActiveOrUnknown()
        {
            if (peaceTimeActiveFlagAddress == IntPtr.Zero)
                return true;
            try
            {
                byte active = Marshal.ReadByte(peaceTimeActiveFlagAddress);
                if (active <= 1)
                    return active != 0;
                throw new InvalidOperationException($"unexpected Vanilla Peace Time flag value {active}");
            }
            catch (Exception ex)
            {
                peaceTimeActiveFlagAddress = IntPtr.Zero;
                if (!peaceTimeReadFailureLogged)
                {
                    peaceTimeReadFailureLogged = true;
                    LogError($"Random Events Vanilla Peace Time flag read failed; combat and archer events remain suppressed: {ex}");
                }
                return true;
            }
        }

        private void ProcessInitializationHandshake(int tick)
        {
            if (multiplayerInitializationConfirmed || state == null)
                return;

            int elapsedTicks = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
            if (elapsedTicks < MultiplayerStartupMinimumTicks ||
                !HasElapsedMilliseconds(mapStartTimestamp, MultiplayerStartupDelayMilliseconds))
            {
                if (!startupDelayLogged)
                {
                    startupDelayLogged = true;
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug(
                            $"Random Events multiplayer initialization delayed until the map startup is stable: " +
                            $"requiredMilliseconds={MultiplayerStartupDelayMilliseconds}, requiredTicks={MultiplayerStartupMinimumTicks}, " +
                            $"currentTicks={elapsedTicks}.");
                }
                return;
            }

            int retryMilliseconds = GetInitializationRetryMilliseconds(initializationAttemptCount);
            if (lastInitializationSendTimestamp != 0 && !HasElapsedMilliseconds(lastInitializationSendTimestamp, retryMilliseconds))
                return;

            if (!TryQueueInitializationChore())
            {
                lastInitializationSendTimestamp = Stopwatch.GetTimestamp();
                LogWarning(
                    $"Random Events initialization handshake could not queue its Chore and will retry: tick={tick}, " +
                    $"retryMilliseconds={retryMilliseconds}.");
            }
        }

        private bool TryQueueInitializationChore()
        {
            if (state == null)
                return false;
            if (cachedInitializationBody.Length == 0 && !CreateInitializationAttempt())
                return false;
            if (!TrySendChore(initializationChorePacketHook, cachedInitializationPacket, initializationOperationId, "initialization", out byte[] body))
            {
                initializationChoreQueued = false;
                return false;
            }
            cachedInitializationBody = body;
            cachedInitializationBodyHash = RandomEventsDiagnostics.HashBytes(body);
            initializationAttemptCount++;
            initializationChoreQueued = true;
            lastInitializationSendTimestamp = Stopwatch.GetTimestamp();
            int[] expected = GetLivingHumanPlayerIds();
            var missing = new List<int>();
            foreach (int playerId in expected) if (!initializationAcknowledgedPlayerIds.Contains(playerId)) missing.Add(playerId);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug(
                    $"Random Events initialization Chore queued: attempt={initializationAttemptCount}, operationId={initializationOperationId}, " +
                    $"bodyBytes={cachedInitializationBody.Length}, bodySha256={cachedInitializationBodyHash}, cooldownEncoding={cachedInitializationCooldownEncoding}, " +
                    $"includeAIPlayers={state.IncludeAIPlayers}, configurationDigest={RandomEventsDiagnostics.ToHex(state.ConfigurationDigest)}, " +
                    $"stateDigest={RandomEventsDiagnostics.ToHex(initializationStateDigest)}, " +
                    $"expectedPlayers=[{string.Join(",", expected)}], missingPlayers=[{string.Join(",", missing)}].");
            return true;
        }

        private bool CreateInitializationAttempt()
        {
            initializationOperationId = NextOperationId();
            initializationStateDigest = RandomEventsDiagnostics.GetStateDigestBytes(state);
            RandomEventsCooldownPayload[] candidates = RandomEventsCooldownCodec.CreateCandidates(state);
            byte[] smallestBody = null;
            RandomEventsInitializationChorePacket smallestPacket = null;
            foreach (RandomEventsCooldownPayload cooldown in candidates)
            {
                var packet = new RandomEventsInitializationChorePacket
                {
                    ProtocolVersion = ChoreProtocolVersion, OperationId = initializationOperationId,
                    ConfigurationDigest = (byte[])state.ConfigurationDigest.Clone(),
                    PrngState0 = state.PrngState0, PrngState1 = state.PrngState1,
                    NextDueAbsoluteMonth = state.NextDueAbsoluteMonth, StartAbsoluteMonth = state.StartAbsoluteMonth,
                    PositiveStartDelayMonths = state.Schedule.PositiveStartDelay,
                    NegativeStartDelayMonths = state.Schedule.NegativeStartDelay,
                    CooldownEncoding = (int)cooldown.Encoding, CooldownData = (int[])cooldown.Data.Clone()
                };
                byte[] body = RandomEventsDiagnostics.SerializeAndVerify(packet);
                if (smallestBody == null || body.Length < smallestBody.Length)
                {
                    smallestBody = body;
                    smallestPacket = packet;
                    cachedInitializationCooldownEncoding = cooldown.Encoding;
                }
            }
            cachedInitializationBody = smallestBody ?? Array.Empty<byte>();
            cachedInitializationPacket = smallestPacket;
            cachedInitializationBodyHash = RandomEventsDiagnostics.HashBytes(cachedInitializationBody);
            initializationAcknowledgedPlayerIds.Clear();
            return cachedInitializationBody.Length > 0;
        }

        private static int GetInitializationRetryMilliseconds(int attempts)
        {
            if (attempts <= 0) return 0;
            if (attempts == 1) return 5000;
            if (attempts == 2) return 10000;
            if (attempts == 3) return 20000;
            return 30000;
        }

        private bool TryQueueBatchChore()
        {
            if (state == null || !state.BatchPrepared)
                return false;

            var packet = new RandomEventsBatchChorePacket
            {
                ProtocolVersion = ChoreProtocolVersion,
                OperationId = NextOperationId(),
                PrngState0 = state.PrngState0,
                PrngState1 = state.PrngState1,
                DueAbsoluteMonth = state.NextDueAbsoluteMonth,
                EventKinds = (int[])(state.PreparedDirectKinds ?? Array.Empty<int>()).Clone(),
                EventStrengths = (int[])(state.PreparedDirectStrengths ?? Array.Empty<int>()).Clone(),
                TargetPlayerIds = (int[])(state.PreparedDirectTargetPlayerIds ?? Array.Empty<int>()).Clone()
            };

            if (!ValidateActionArrays(packet, out string validationFailure))
            {
                LogError(
                    $"Random Events event batch failed local validation and was not queued: " +
                    $"operationId={packet.OperationId}, reason={validationFailure}.");
                return false;
            }

            if (!TrySendChore(batchChorePacketHook, packet, packet.OperationId, "event batch", out _))
                return false;

            batchChoreQueued = true;
            return true;
        }

        private bool TryQueueSignpostInitializationChore()
        {
            var packet = new RandomEventsSignpostChorePacket
            {
                ProtocolVersion = ChoreProtocolVersion,
                OperationId = NextOperationId()
            };
            if (!TrySendChore(signpostChorePacketHook, packet, packet.OperationId, "signpost initialization", out _))
                return false;

            signpostChoreQueued = true;
            return true;
        }

        private bool TrySendChore<T>(R3PacketEventHook<T> packetHook, T packet, int operationId, string label, out byte[] body)
            where T : class
        {
            body = Array.Empty<byte>();
            if (!networkInitialized)
            {
                LogError($"Random Events {label} refused because the Chore transport is unavailable.");
                return false;
            }

            int queueTick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
            if (isRealMultiplayer && queueTick == lastRandomEventsChoreQueuedTick)
            {
                LogWarning(
                    $"Random Events {label} Chore deferred because another Random Events Chore was already queued this tick: " +
                    $"tick={queueTick}, operationId={operationId}.");
                return false;
            }

            short packetId = packetHook?.GetPacketId() ?? (short)0;
            if (!APIShared.Networking.ChoreTransport.TrySend(
                packet,
                packetId,
                packetHook != null,
                out body,
                out string rejectionReason))
            {
                LogError($"Random Events {label} Chore was not queued; no local simulation action was applied: operationId={operationId}, reason={rejectionReason}.");
                return false;
            }

            lastRandomEventsChoreQueuedTick = queueTick;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug($"Random Events {label} Chore queued: packetId={packetId}, operationId={operationId}, bodyBytes={body.Length}, payloadBytes={sizeof(short) + body.Length}, bodySha256={RandomEventsDiagnostics.HashBytes(body)}.");
            return true;
        }

        private void OnInitializationChorePacketReceived(ReceiveCustomPacketEventArgs<RandomEventsInitializationChorePacket> args)
        {
            if (!APIShared.Networking.ChoreTransport.IsChoreDelivery(args))
                return;

            if (!Shared.GameplayModActivationGate.IsAllowed)
                return;
            RandomEventsInitializationChorePacket packet = args?.Packet;
            if (packet == null || packet.ProtocolVersion != ChoreProtocolVersion)
            {
                LogError("Random Events rejected an initialization Chore with an unsupported payload.");
                return;
            }
            try
            {
                byte[] receivedBody = RandomEventsDiagnostics.SerializeAndVerify(packet);
                ApplyInitializationChore(packet, RandomEventsDiagnostics.HashBytes(receivedBody));
            }
            catch (Exception ex)
            {
                mapActive = false;
                LogError($"Random Events initialization Chore execution failed: operationId={packet.OperationId}, exception={ex}");
            }
        }

        private void OnBatchChorePacketReceived(ReceiveCustomPacketEventArgs<RandomEventsBatchChorePacket> args)
        {
            if (!APIShared.Networking.ChoreTransport.IsChoreDelivery(args))
                return;

            if (!Shared.GameplayModActivationGate.IsAllowed)
                return;
            try { ApplyBatchChore(args?.Packet); }
            catch (Exception ex) { mapActive = false; LogError($"Random Events batch Chore execution failed: {ex}"); }
        }

        private void OnSignpostChorePacketReceived(ReceiveCustomPacketEventArgs<RandomEventsSignpostChorePacket> args)
        {
            if (!APIShared.Networking.ChoreTransport.IsChoreDelivery(args))
                return;

            if (!Shared.GameplayModActivationGate.IsAllowed)
                return;
            try { ApplySignpostInitializationChore(args?.Packet); }
            catch (Exception ex) { mapActive = false; LogError($"Random Events signpost Chore execution failed: {ex}"); }
        }

        private void OnInitializationAckPacketReceived(
            ReceiveCustomPacketEventArgs<RandomEventsInitializationAckPacket> args)
        {
            RandomEventsInitializationAckPacket packet = args?.Packet;
            if (packet == null)
                return;
            ulong? senderSteamId = args.SenderSteamId.HasValue
                ? args.SenderSteamId.Value.m_SteamID
                : (ulong?)null;
            initializationAckQueue.Enqueue(new QueuedInitializationAck(
                new RandomEventsInitializationAckPacket
                {
                    ProtocolVersion = packet.ProtocolVersion,
                    OperationId = packet.OperationId,
                    PlayerId = packet.PlayerId,
                    StateDigest = packet.StateDigest == null
                        ? Array.Empty<byte>()
                        : (byte[])packet.StateDigest.Clone()
                },
                senderSteamId));
        }

        private void DrainInitializationAcks()
        {
            while (initializationAckQueue.TryDequeue(out QueuedInitializationAck queued))
                ProcessInitializationAckPacket(queued.Packet, queued.SenderSteamId);
        }

        private void ProcessInitializationAckPacket(
            RandomEventsInitializationAckPacket packet,
            ulong? senderSteamId)
        {
            if (!Shared.GameplayModActivationGate.IsAllowed)
                return;
            if (!isRealMultiplayer || !isLocalHost || multiplayerInitializationConfirmed)
                return;

            try
            {
                if (packet == null || packet.ProtocolVersion != ChoreProtocolVersion ||
                    packet.OperationId != initializationOperationId ||
                    packet.PlayerId < 1 || packet.PlayerId > GamePlayerManagerAPI.MAX_PLAYERS ||
                    !RandomEventsDiagnostics.BytesEqual(packet.StateDigest, initializationStateDigest))
                {
                    LogWarning(
                        $"Random Events rejected an invalid initialization ACK: " +
                        $"protocolVersion={packet?.ProtocolVersion}, operationId={packet?.OperationId}, " +
                        $"expectedOperationId={initializationOperationId}, playerId={packet?.PlayerId}, " +
                        $"stateDigest={RandomEventsDiagnostics.ToHex(packet?.StateDigest)}, expectedStateDigest={RandomEventsDiagnostics.ToHex(initializationStateDigest)}.");
                    return;
                }

                int[] expectedPlayers = GetLivingHumanPlayerIds();
                if (Array.IndexOf(expectedPlayers, packet.PlayerId) < 0)
                {
                    LogWarning(
                        $"Random Events rejected an initialization ACK from a non-participating player: " +
                        $"playerId={packet.PlayerId}, expectedPlayers=[{string.Join(",", expectedPlayers)}].");
                    return;
                }

                // SCRIPT EXTENDER BUG WORKAROUND: the transport sender may be unavailable
                // in-game. PlayerId is used only as a readiness receipt and never authorizes
                // a simulation action. Remove this exception only after sender propagation is
                // verified fixed; revalidate packet sender semantics after every Extender update.
                initializationAcknowledgedPlayerIds.Add(packet.PlayerId);
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Random Events initialization ACK accepted: operationId={packet.OperationId}, " +
                        $"playerId={packet.PlayerId}, stateDigest={RandomEventsDiagnostics.ToHex(packet.StateDigest)}.");
                TryCompleteInitializationHandshake();
            }
            catch (Exception ex)
            {
                mapActive = false;
                LogError($"Random Events initialization ACK processing failed; the handshake remains locked: {ex}");
            }
        }

        private void ApplyInitializationChore(RandomEventsInitializationChorePacket packet, string bodyHash)
        {
            if (!resyncRegistered) return;
            RandomEventsConfigurationSnapshot configuration = CaptureConfiguration();
            byte[] localConfigurationDigest = configuration.GetDigest();
            if (packet == null || packet.OperationId <= 0 || (packet.PrngState0 | packet.PrngState1) == 0 ||
                !RandomEventsSchedule.IsValidStartDelay(packet.PositiveStartDelayMonths) ||
                !RandomEventsSchedule.IsValidStartDelay(packet.NegativeStartDelayMonths) ||
                !RandomEventsDiagnostics.BytesEqual(packet.ConfigurationDigest, localConfigurationDigest))
            {
                mapActive = false;
                LogError($"Random Events rejected initialization: operationId={packet?.OperationId}, hostConfigurationDigest={RandomEventsDiagnostics.ToHex(packet?.ConfigurationDigest)}, localConfigurationDigest={RandomEventsDiagnostics.ToHex(localConfigurationDigest)}.");
                return;
            }

            RandomEventsSchedule schedule = configuration.Schedule.WithStartDelays(
                packet.PositiveStartDelayMonths, packet.NegativeStartDelayMonths);
            if (!schedule.IsScheduledMonth(packet.StartAbsoluteMonth, packet.NextDueAbsoluteMonth))
            {
                mapActive = false;
                LogError($"Random Events rejected an initialization date outside the event schedule: operationId={packet.OperationId}.");
                return;
            }

            if (acceptedInitializationOperationId != 0)
            {
                if (packet.OperationId == acceptedInitializationOperationId && string.Equals(bodyHash, acceptedInitializationBodyHash, StringComparison.Ordinal))
                {
                    initializationChoreQueued = false;
                    SendInitializationAck();
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug($"Random Events duplicate initialization acknowledged without state replay: operationId={packet.OperationId}, bodySha256={bodyHash}.");
                    return;
                }
                if (packet.OperationId < acceptedInitializationOperationId)
                {
                    LogWarning($"Random Events ignored stale initialization: operationId={packet.OperationId}, acceptedOperationId={acceptedInitializationOperationId}.");
                    return;
                }
                mapActive = false;
                LogError($"Random Events initialization protocol conflict: operationId={packet.OperationId}, acceptedOperationId={acceptedInitializationOperationId}, bodySha256={bodyHash}, acceptedBodySha256={acceptedInitializationBodyHash}.");
                return;
            }

            RandomEventsCooldownCodec.Decode(configuration.MultiplayerMode, packet.CooldownEncoding, packet.CooldownData, out int[] shared, out int[] individual);
            if (!isLocalHost)
            {
                state = new RandomEventsRuntimeState
                {
                    PrngState0 = packet.PrngState0, PrngState1 = packet.PrngState1,
                    NextDueAbsoluteMonth = packet.NextDueAbsoluteMonth, StartAbsoluteMonth = packet.StartAbsoluteMonth,
                    SharedCooldownUntilAbsoluteMonths = shared, IndividualCooldownUntilAbsoluteMonths = individual,
                    SignpostsInitialized = !RandomEventDefinitions.RequiresSignposts(configuration.Chances),
                    SignpostBuildingIds = new[] { -1, -1, -1, -1 }
                };
                configuration.ApplyTo(state, schedule);
            }
            mapActive = state.EffectiveEnabled;
            isRealMultiplayer = true;
            multiplayerInitializationReceived = true;
            startState.DiscardLoadedState();
            initializationChoreQueued = false;
            batchChoreQueued = false;
            signpostChoreQueued = false;
            lastSignpostAttemptTick = int.MinValue;
            acceptedInitializationOperationId = packet.OperationId;
            acceptedInitializationBodyHash = bodyHash;

            byte[] stateDigest = RandomEventsDiagnostics.GetStateDigestBytes(state);
            if (isLocalHost)
            {
                if (packet.OperationId != initializationOperationId ||
                    !string.Equals(bodyHash, cachedInitializationBodyHash, StringComparison.Ordinal) ||
                    !RandomEventsDiagnostics.BytesEqual(stateDigest, initializationStateDigest))
                {
                    mapActive = false;
                    LogError(
                        $"Random Events host initialization state did not match its queued handshake and was disabled: " +
                        $"packetOperationId={packet.OperationId}, expectedOperationId={initializationOperationId}, " +
                        $"stateDigest={RandomEventsDiagnostics.ToHex(stateDigest)}, expectedStateDigest={RandomEventsDiagnostics.ToHex(initializationStateDigest)}.");
                    return;
                }

                int controlledPlayerId = APIShared.PlayerPerspectiveAPI.GetControlledPlayerId();
                if (controlledPlayerId > 0)
                    initializationAcknowledgedPlayerIds.Add(controlledPlayerId);
                TryCompleteInitializationHandshake();
            }
            else
            {
                multiplayerInitializationConfirmed = true;
                initializationOperationId = packet.OperationId;
                initializationStateDigest = stateDigest;
                SendInitializationAck();
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogInfo($"Random Events host state applied: session={currentSessionId}, mode=multiplayer-client.");
            }

            // Every peer starts from the host's private PRNG state. Signpost placement derives a
            // separate deterministic stream and therefore never perturbs Vanilla's synchronized RNG.
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug(
                    $"Random Events initialization Chore executed: operationId={packet.OperationId}, mode={(MultiplayerEventMode)state.MultiplayerMode}, " +
                    $"nextDueAbsoluteMonth={state.NextDueAbsoluteMonth}, prng={RandomEventsDiagnostics.FormatPrng(state.PrngState0, state.PrngState1)}, " +
                    $"actionDigest={RandomEventsDiagnostics.GetActionDigest(state.PreparedDirectKinds, state.PreparedDirectStrengths, state.PreparedDirectTargetPlayerIds)}, " +
                    $"stateDigest={RandomEventsDiagnostics.ToHex(stateDigest)}, bodySha256={bodyHash}, localHandshakeReady={multiplayerInitializationConfirmed}.");
        }

        private void SendInitializationAck()
        {
            // Original spectators have no participant slot in the host's ACK quorum.
            int controlledPlayerId = APIShared.PlayerPerspectiveAPI.GetControlledPlayerId();
            if (controlledPlayerId <= 0) return;
            if (initializationAckPacketHook == null || state == null)
            {
                mapActive = false;
                LogError("Random Events client could not acknowledge initialization because its ACK packet hook or state is unavailable.");
                return;
            }

            var packet = new RandomEventsInitializationAckPacket
            {
                ProtocolVersion = ChoreProtocolVersion,
                OperationId = initializationOperationId,
                PlayerId = controlledPlayerId,
                StateDigest = initializationStateDigest
            };

            try
            {
                if (packet.PlayerId < 1 || packet.PlayerId > GamePlayerManagerAPI.MAX_PLAYERS)
                    throw new InvalidOperationException($"local player ID {packet.PlayerId} is invalid");

                byte[] body = RandomEventsDiagnostics.SerializeAndVerify(packet);
                // ACKs are control-plane receipts. They deliberately use the ordinary packet path so
                // they cannot consume another synchronized simulation Chore in the same game tick.
                GameNetworkAPI.SendPacketToAll(packet, initializationAckPacketHook.GetPacketId());
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Random Events initialization ACK sent: packetId={initializationAckPacketHook.GetPacketId()}, " +
                        $"operationId={packet.OperationId}, playerId={packet.PlayerId}, bodyBytes={body.Length}, " +
                        $"bodySha256={RandomEventsDiagnostics.HashBytes(body)}, stateDigest={RandomEventsDiagnostics.ToHex(packet.StateDigest)}.");
            }
            catch (Exception ex)
            {
                mapActive = false;
                multiplayerInitializationConfirmed = false;
                LogError(
                    $"Random Events client initialization ACK failed; local event processing was disabled: " +
                    $"operationId={packet.OperationId}, playerId={packet.PlayerId}, error={ex}");
            }
        }

        private void TryCompleteInitializationHandshake()
        {
            if (!isLocalHost || multiplayerInitializationConfirmed || initializationOperationId <= 0)
                return;

            int[] expectedPlayers = GetLivingHumanPlayerIds();
            Array.Sort(expectedPlayers);
            var missingPlayers = new List<int>();
            foreach (int playerId in expectedPlayers)
            {
                if (!initializationAcknowledgedPlayerIds.Contains(playerId))
                    missingPlayers.Add(playerId);
            }

            if (missingPlayers.Count != 0)
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Random Events initialization handshake waiting: operationId={initializationOperationId}, " +
                        $"acknowledgedPlayers=[{string.Join(",", initializationAcknowledgedPlayerIds)}], " +
                        $"missingPlayers=[{string.Join(",", missingPlayers)}], stateDigest={RandomEventsDiagnostics.ToHex(initializationStateDigest)}.");
                return;
            }

            multiplayerInitializationConfirmed = true;
            initializationChoreQueued = false;
            lastSignpostAttemptTick = int.MinValue;
            RestoreDeferredPreparedBatch();
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug(
                    $"Random Events initialization handshake completed: operationId={initializationOperationId}, " +
                    $"players=[{string.Join(",", expectedPlayers)}], stateDigest={RandomEventsDiagnostics.ToHex(initializationStateDigest)}. " +
                    "Signpost and event Chores are now enabled.");
        }

        private void CaptureDeferredPreparedBatch()
        {
            if (state == null || !state.BatchPrepared) return;
            deferredPreparedState = new RandomEventsRuntimeState
            {
                PreparedDirectKinds = (int[])state.PreparedDirectKinds.Clone(),
                PreparedDirectStrengths = (int[])state.PreparedDirectStrengths.Clone(),
                PreparedDirectTargetPlayerIds = (int[])state.PreparedDirectTargetPlayerIds.Clone()
            };
            state.ClearPreparedBatch();
        }

        private void RestoreDeferredPreparedBatch()
        {
            if (state == null || deferredPreparedState == null) return;
            state.BatchPrepared = true;
            state.PreparedDirectKinds = (int[])deferredPreparedState.PreparedDirectKinds.Clone();
            state.PreparedDirectStrengths = (int[])deferredPreparedState.PreparedDirectStrengths.Clone();
            state.PreparedDirectTargetPlayerIds = (int[])deferredPreparedState.PreparedDirectTargetPlayerIds.Clone();
            deferredPreparedState = null;
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("Random Events restored one prepared save-game batch after initialization handshake completion.");
            }
        }

        private void ApplySignpostInitializationChore(RandomEventsSignpostChorePacket packet)
        {
            if (packet == null || packet.ProtocolVersion != ChoreProtocolVersion || packet.OperationId <= 0)
            {
                mapActive = false;
                LogError("Random Events rejected an invalid signpost Chore.");
                return;
            }
            signpostChoreQueued = false;
            if (isRealMultiplayer && (!multiplayerInitializationReceived || !multiplayerInitializationConfirmed))
            {
                mapActive = false;
                LogError(
                    $"Random Events rejected signpost initialization before the local initialization handshake completed: " +
                    $"operationId={packet.OperationId}, received={multiplayerInitializationReceived}, confirmed={multiplayerInitializationConfirmed}.");
                return;
            }

            if (state == null || state.SignpostsInitialized || !RandomEventDefinitions.RequiresSignposts(state.Chances))
                return;

            bool completed = signpostPlacement.TryInitialize(state);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug($"Random Events signpost initialization Chore executed: operationId={packet.OperationId}, completed={completed}, initialized={state.SignpostsInitialized}.");
        }

        private void ApplyBatchChore(RandomEventsBatchChorePacket packet)
        {
            if (!ValidateActionArrays(packet, out string validationFailure))
            {
                mapActive = false;
                LogError($"Random Events rejected an invalid batch Chore: reason={validationFailure}.");
                return;
            }
            if (isRealMultiplayer && (!multiplayerInitializationReceived || !multiplayerInitializationConfirmed))
            {
                mapActive = false;
                LogError(
                    $"Random Events rejected an event batch before the local initialization handshake completed: " +
                    $"operationId={packet.OperationId}, received={multiplayerInitializationReceived}, confirmed={multiplayerInitializationConfirmed}.");
                return;
            }

            // The host already applied these months. A held duplicate can arrive after repair.
            if (isRealMultiplayer && packet.DueAbsoluteMonth < repairedTimelineBeforeMonth) return;

            if (state == null ||
                packet.DueAbsoluteMonth != state.NextDueAbsoluteMonth ||
                (packet.PrngState0 | packet.PrngState1) == 0)
            {
                mapActive = false;
                LogError($"Random Events rejected an invalid or out-of-sequence batch Chore: operationId={packet?.OperationId}, packetDue={packet?.DueAbsoluteMonth}, localDue={state?.NextDueAbsoluteMonth.ToString() ?? "null"}.");
                return;
            }

            string stateDigestBefore = RandomEventsDiagnostics.GetStateDigest(state);
            string prngBefore = RandomEventsDiagnostics.FormatPrng(state.PrngState0, state.PrngState1);
            state.PrngState0 = packet.PrngState0;
            state.PrngState1 = packet.PrngState1;
            state.PreparedDirectKinds = (int[])packet.EventKinds.Clone();
            state.PreparedDirectStrengths = (int[])packet.EventStrengths.Clone();
            state.PreparedDirectTargetPlayerIds = (int[])packet.TargetPlayerIds.Clone();
            state.BatchPrepared = true;
            batchChoreQueued = false;

            // All direct native mutations run in one Chore callback and in the host-recorded order.
            // FreeBuild_Event executes immediately in this callback, so every peer must invoke it.
            ExecuteDueBatch();
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug(
                    $"Random Events batch Chore executed: operationId={packet.OperationId}, actions={packet.EventKinds.Length}, " +
                    $"executedDueAbsoluteMonth={packet.DueAbsoluteMonth}, nextDueAbsoluteMonth={state.NextDueAbsoluteMonth}, " +
                    $"prngBeforePacket={prngBefore}, prngFromPacket={RandomEventsDiagnostics.FormatPrng(packet.PrngState0, packet.PrngState1)}, " +
                    $"prngAfter={RandomEventsDiagnostics.FormatPrng(state.PrngState0, state.PrngState1)}, actionDigest={RandomEventsDiagnostics.GetActionDigest(packet.EventKinds, packet.EventStrengths, packet.TargetPlayerIds)}, " +
                    $"stateDigestBefore={stateDigestBefore}, stateDigestAfter={RandomEventsDiagnostics.GetStateDigest(state)}.");
        }

        private bool ValidateActionArrays(RandomEventsBatchChorePacket packet, out string failure)
        {
            return RandomEventsBatchValidator.Validate(packet, ChoreProtocolVersion, state, out failure);
        }

        private int NextOperationId()
        {
            if (nextOperationId == int.MaxValue)
                nextOperationId = 0;
            return ++nextOperationId;
        }

        private void ExecuteDueBatch()
        {
            int due = state.NextDueAbsoluteMonth;
            int[] directKinds = state.PreparedDirectKinds ?? Array.Empty<int>();
            int[] strengths = state.PreparedDirectStrengths ?? Array.Empty<int>();
            int[] targetPlayerIds = state.PreparedDirectTargetPlayerIds ?? Array.Empty<int>();
            bool suppressPeaceTimeEvents = IsPeaceTimeActiveOrUnknown();

            // Clear first so a save callback during a Vanilla action cannot persist an executable duplicate.
            state.ClearPreparedBatch();
            // Advance before dispatch so a failing action cannot execute the whole batch again.
            state.NextDueAbsoluteMonth = state.Schedule.NextAfter(state.StartAbsoluteMonth, due);

            for (int index = 0; index < directKinds.Length; index++)
            {
                try
                {
                    RandomEventDefinition definition = RandomEventDefinitions.Get((RandomEventKind)directKinds[index]);
                    int strength = index < strengths.Length ? strengths[index] : 0;
                    int targetPlayerId = index < targetPlayerIds.Length ? targetPlayerIds[index] : -1;
                    if (suppressPeaceTimeEvents && RandomEventDefinitions.IsPeaceTimeRestricted(definition.Kind))
                    {
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                            LogDebug($"Random Events action skipped: dueAbsoluteMonth={due}, actionIndex={index}, event={definition.Name}, targetPlayerId={targetPlayerId}, reason=Vanilla Peace Time active or unavailable; no cooldown started.");
                        continue;
                    }
                    string prngBefore = RandomEventsDiagnostics.FormatPrng(state.PrngState0, state.PrngState1);
                    string stateDigestBefore = RandomEventsDiagnostics.GetStateDigest(state);
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug($"Random Events action begin: dueAbsoluteMonth={due}, actionIndex={index}, event={definition.Name}, dispatchKind={definition.DispatchKind}, targetPlayerId={targetPlayerId}, strength={strength}, prng={prngBefore}, stateDigest={stateDigestBefore}.");
                    if (RandomEventsSignpostPolicy.ShouldSkipEvent(definition, state.SignpostsInitialized))
                    {
                        LogWarning($"Random Events action skipped: dueAbsoluteMonth={due}, actionIndex={index}, event={definition.Name}, targetPlayerId={targetPlayerId}, reason=signposts-unavailable; no cooldown started.");
                        continue;
                    }

                    bool cooldownStartedFromRoll = RandomEventsSignpostPolicy.StartsCooldownOnRoll(definition);
                    if (cooldownStartedFromRoll)
                        StartEventCooldown(definition.Kind, targetPlayerId, due);

                    bool effectApplied = DispatchDirectEvent(definition, strength, targetPlayerId);
                    if (!cooldownStartedFromRoll && effectApplied)
                        StartEventCooldown(definition.Kind, targetPlayerId, due);
                    QueueChatAnnouncement(definition.Kind, targetPlayerId, effectApplied);
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug($"Random Events action end: dueAbsoluteMonth={due}, actionIndex={index}, event={definition.Name}, dispatchKind={definition.DispatchKind}, targetPlayerId={targetPlayerId}, strength={strength}, effectApplied={effectApplied}, cooldownStartedFromRoll={cooldownStartedFromRoll}, prngBefore={prngBefore}, prngAfter={RandomEventsDiagnostics.FormatPrng(state.PrngState0, state.PrngState1)}, stateDigestBefore={stateDigestBefore}, stateDigestAfter={RandomEventsDiagnostics.GetStateDigest(state)}.");
                }
                catch (Exception ex)
                {
                    LogFeatureFailure($"due batch action {index}", ex);
                }
            }
        }

        private void QueueChatAnnouncement(RandomEventKind kind, int targetPlayerId, bool applied)
        {
            // Presentation failure must never prevent cooldowns or later simulation actions.
            try
            {
                if (chatAnnouncements.RecordResult(
                        System.Threading.Interlocked.Read(ref currentSessionId), kind, targetPlayerId, applied) &&
                    !APIShared.ApiShared.ForMod(RandomEventsPlugin.PluginGuid).Ui.TryPost(drainChatAnnouncements))
                {
                    chatWork.Request();
                    LogWarning("Random Events chat dispatch unavailable; announcement remains queued for shared presentation.");
                }
            }
            catch (Exception ex) { reportChatFailure(ex); }
        }

        private void DrainChatAnnouncements()
        {
            if (disposed) return;
            chatAnnouncements.Drain(getChatSession, isChatEnabled, displayChatAnnouncement, reportChatFailure);
            // There is no HUD-ready event. Retry only while an announcement awaits the HUD,
            // including when simulation ticks are paused, without a plugin MonoBehaviour.
            if (chatAnnouncements.HasPending) chatWork.RequestAfter(TimeSpan.FromMilliseconds(100));
        }

        private static bool TryDisplayChatAnnouncement(RandomEventChatAnnouncement announcement)
        {
            if (!MainViewModel.viewModelLoaded)
                return false;
            MainViewModel viewModel = MainViewModel.Instance;
            if (viewModel.HUDmain == null || viewModel.HUDMPChatMessages == null)
                return false;

            string playerName = Platform_Multiplayer.Instance.getSkirmishName(announcement.TargetPlayerId);
            if (string.IsNullOrWhiteSpace(playerName))
                playerName = string.Format(System.Globalization.CultureInfo.CurrentCulture,
                    SerpLocalization.Get("RandomEvents.ChatPlayerFormat"), announcement.TargetPlayerId);
            string eventName = SerpLocalization.Get("RandomEvents.Event." + announcement.Kind);
            viewModel.HUDMPChatMessages.recieveIngameChat(
                playerName + ": ", announcement.TargetPlayerId, "Event: " + eventName);
            return true;
        }

        private void StartEventCooldown(
            RandomEventKind kind,
            int targetPlayerId,
            int triggeredAbsoluteMonth)
        {
            if (state.CooldownMonths == 0)
                return;

            int cooldownUntil = checked(triggeredAbsoluteMonth + state.CooldownMonths);
            int kindIndex = (int)kind;
            if (state.MultiplayerMode == (int)MultiplayerEventMode.SharedEvents)
            {
                state.SharedCooldownUntilAbsoluteMonths[kindIndex] = cooldownUntil;
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Shared event cooldown started: event={kind}, triggeredAbsoluteMonth={triggeredAbsoluteMonth}, " +
                        $"cooldownMonths={state.CooldownMonths}, eligibleAbsoluteMonth={cooldownUntil}.");
                return;
            }

            if (targetPlayerId < 1 || targetPlayerId > GamePlayerManagerAPI.MAX_PLAYERS)
            {
                LogError(
                    $"Individual event cooldown could not start: event={kind}, targetPlayerId={targetPlayerId}, " +
                    "reason=invalid target player.");
                return;
            }

            int playerEventIndex = targetPlayerId * EventKindCount + kindIndex;
            state.IndividualCooldownUntilAbsoluteMonths[playerEventIndex] = cooldownUntil;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug(
                    $"Individual event cooldown started: event={kind}, targetPlayerId={targetPlayerId}, " +
                    $"triggeredAbsoluteMonth={triggeredAbsoluteMonth}, cooldownMonths={state.CooldownMonths}, " +
                    $"eligibleAbsoluteMonth={cooldownUntil}.");
        }

        // Known, accepted gap: pendingBanditGroups is not saved (only the MP resync carries it).
        // A save in the BanditGroupActivationDelayTicks window (~0.5 s game time at normal speed)
        // loads idle bandits without their march order. No autosave is tied to event timing, and
        // the result is no crash or desync, so a save schema extension is not worth it.
        private byte[] SaveState(SaveContext context)
        {
            if (!context.IsSaveFile || !Shared.GameplayModActivationGate.IsAllowed || !mapActive || state == null)
                return null;
            RandomEventsSaveState saved = CreateSaveState(state);
            if (deferredPreparedState != null)
            {
                saved.BatchPrepared = true;
                saved.PreparedDirectKinds = (int[])deferredPreparedState.PreparedDirectKinds.Clone();
                saved.PreparedDirectStrengths = (int[])deferredPreparedState.PreparedDirectStrengths.Clone();
                saved.PreparedDirectTargetPlayerIds = (int[])deferredPreparedState.PreparedDirectTargetPlayerIds.Clone();
            }
            return MessagePackSerializer.Serialize(saved);
        }

        private void LoadState(byte[] bytes, LoadContext context)
        {
            // Save data may be delivered before the map event resolves the mode.
            // Keep it pending; InitializeCurrentMap validates the fail-closed gate.
            if (!context.IsSaveFile)
                return;
            try
            {
                startState.ReceiveSaveState(MessagePackSerializer.Deserialize<RandomEventsSaveState>(bytes));
            }
            catch (Exception ex)
            {
                startState.DiscardLoadedState();
                LogError($"Random Events state could not be deserialized and will be initialized fresh: {ex}");
            }
        }

        private bool TryCreateLoadedRuntimeState(RandomEventsConfigurationSnapshot configuration, out RandomEventsRuntimeState restored)
        {
            restored = null;
            RandomEventsSaveState loaded = startState.LoadedState;
            string invalid = RandomEventsSaveStateValidation.CheckStructure(
                loaded, EventKindCount, GamePlayerManagerAPI.MAX_PLAYERS);
            int currentAbsoluteMonth = -1;
            if (invalid == null)
            {
                currentAbsoluteMonth = GetCurrentAbsoluteMonth();
                invalid = RandomEventsSaveStateValidation.CheckDate(loaded, currentAbsoluteMonth);
            }
            if (invalid != null)
            {
                LogWarning($"Loaded Random Events state failed validation and will not be used: " +
                    $"reason={invalid}, session={currentSessionId}, currentAbsoluteMonth={currentAbsoluteMonth}, " +
                    $"startAbsoluteMonth={loaded?.StartAbsoluteMonth}, nextDueAbsoluteMonth={loaded?.NextDueAbsoluteMonth}.");
                return false;
            }

            RandomEventsSchedule schedule = configuration.Schedule.WithStartDelays(
                loaded.PositiveStartDelayMonths, loaded.NegativeStartDelayMonths);
            int nextDue = schedule.ResumeAt(loaded.StartAbsoluteMonth, loaded.NextDueAbsoluteMonth, currentAbsoluteMonth);
            if (loaded.NextDueAbsoluteMonth < currentAbsoluteMonth)
                LogWarning($"Random Events recovered overdue schedule: saved={loaded.NextDueAbsoluteMonth}, current={currentAbsoluteMonth}, next={nextDue}.");
            restored = new RandomEventsRuntimeState
            {
                PrngState0 = loaded.PrngState0, PrngState1 = loaded.PrngState1,
                NextDueAbsoluteMonth = nextDue, StartAbsoluteMonth = loaded.StartAbsoluteMonth,
                SharedCooldownUntilAbsoluteMonths = (int[])loaded.SharedCooldownUntilAbsoluteMonths.Clone(),
                IndividualCooldownUntilAbsoluteMonths = (int[])loaded.IndividualCooldownUntilAbsoluteMonths.Clone(),
                BatchPrepared = loaded.BatchPrepared,
                PreparedDirectKinds = (int[])loaded.PreparedDirectKinds.Clone(),
                PreparedDirectStrengths = (int[])loaded.PreparedDirectStrengths.Clone(),
                PreparedDirectTargetPlayerIds = (int[])loaded.PreparedDirectTargetPlayerIds.Clone(),
                SignpostsInitialized = loaded.SignpostsInitialized,
                SignpostBuildingIds = (int[])loaded.SignpostBuildingIds.Clone()
            };
            configuration.ApplyTo(restored, schedule);
            // Current settings can be selected when loading. A prepared batch belongs to its
            // original month and can only be replayed if it fits the effective settings.
            if (restored.BatchPrepared && !RandomEventsBatchValidator.CanRestorePreparedBatch(restored, loaded.NextDueAbsoluteMonth))
                restored.ClearPreparedBatch();
            if (configuration.MultiplayerMode == (int)MultiplayerEventMode.SharedEvents)
                restored.IndividualCooldownUntilAbsoluteMonths = new int[(GamePlayerManagerAPI.MAX_PLAYERS + 1) * EventKindCount];
            else
                restored.SharedCooldownUntilAbsoluteMonths = new int[EventKindCount];
            startState.DiscardLoadedState();
            return true;
        }

        private static RandomEventsSaveState CreateSaveState(RandomEventsRuntimeState source) => new RandomEventsSaveState
        {
            PrngState0 = source.PrngState0, PrngState1 = source.PrngState1,
            NextDueAbsoluteMonth = source.NextDueAbsoluteMonth, StartAbsoluteMonth = source.StartAbsoluteMonth,
            PositiveStartDelayMonths = source.Schedule.PositiveStartDelay,
            NegativeStartDelayMonths = source.Schedule.NegativeStartDelay,
            SharedCooldownUntilAbsoluteMonths = (int[])source.SharedCooldownUntilAbsoluteMonths.Clone(),
            IndividualCooldownUntilAbsoluteMonths = (int[])source.IndividualCooldownUntilAbsoluteMonths.Clone(),
            BatchPrepared = source.BatchPrepared,
            PreparedDirectKinds = (int[])source.PreparedDirectKinds.Clone(),
            PreparedDirectStrengths = (int[])source.PreparedDirectStrengths.Clone(),
            PreparedDirectTargetPlayerIds = (int[])source.PreparedDirectTargetPlayerIds.Clone(),
            SignpostsInitialized = source.SignpostsInitialized,
            SignpostBuildingIds = (int[])source.SignpostBuildingIds.Clone()
        };

        private bool DispatchDirectEvent(
            RandomEventDefinition definition,
            int strength,
            int targetPlayerId)
        {
            int presentationPlayerId = APIShared.PlayerPerspectiveAPI.GetViewedPlayerId();
            bool suppressLocalPresentation = RandomEventsPresentationScope.ShouldSuppress(
                targetPlayerId,
                presentationPlayerId);
            if (suppressLocalPresentation)
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Local event presentation suppressed: event={definition.Name}, " +
                        $"targetPlayerId={targetPlayerId}, localPlayerId={presentationPlayerId}, " +
                        $"multiplayerMode={(MultiplayerEventMode)state.MultiplayerMode}.");
            }

            RandomEventsPresentationScope.GetSuppressedCallCounts(
                out int presentationCallsBefore,
                out int actionPointCallsBefore,
                out int soundEffectCallsBefore);
            bool applied;
            using (RandomEventsPresentationScope.Begin(targetPlayerId, presentationPlayerId))
                applied = DispatchDirectEventCore(definition, strength, targetPlayerId);

            if (suppressLocalPresentation)
            {
                RandomEventsPresentationScope.GetSuppressedCallCounts(
                    out int presentationCallsAfter,
                    out int actionPointCallsAfter,
                    out int soundEffectCallsAfter);
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Local event presentation filter completed: event={definition.Name}, " +
                        $"targetPlayerId={targetPlayerId}, localPlayerId={presentationPlayerId}, applied={applied}, " +
                        $"presentationCallsSuppressed={presentationCallsAfter - presentationCallsBefore}, " +
                        $"actionPointCallsSuppressed={actionPointCallsAfter - actionPointCallsBefore}, " +
                        $"soundEffectCallsSuppressed={soundEffectCallsAfter - soundEffectCallsBefore}.");
            }
            return applied;
        }

        private unsafe bool TryFitSpawn(RandomEventKind kind, int targetPlayerId, ref int strength, out int groups)
        {
            groups = 0;
            if (capacityModule == IntPtr.Zero)
                return false;
            int quota = 0;
            uint soldiers = 0, transitioning = 0;
            if (kind == RandomEventKind.Archers)
            {
                var players = GamePlayerManagerAPI.Instance;
                if (!players.TryGetPlayerResourcesById(targetPlayerId, out GamePlayerResources* resources) ||
                    resources == null)
                    return false;
                quota = Marshal.ReadInt32(capacityModule, players.IsAIPlayer(targetPlayerId) ? AiQuotaRva : HumanQuotaRva);
                soldiers = resources->r_SoldiersAmount;
                transitioning = resources->r_UnitsTransitioningIntoSoldiers;
            }
            return EventSpawnCapacity.TryFit(kind, ref strength, Marshal.ReadInt32(capacityModule, UnitBoundRva),
                GameUnitManagerAPI.Instance.GetUnitsAsSpan(),
                kind == RandomEventKind.Fair ? Span<GameTribe>.Empty : GameTribeManagerAPI.Instance.GetTribeAsSpan(),
                pendingBanditGroups.Count, targetPlayerId, quota, soldiers, transitioning,
                unchecked((uint)GameTimeManagerAPI.Instance.GetElapsedMapTicks()), out groups);
        }

        private bool DispatchDirectEventCore(
            RandomEventDefinition definition,
            int strength,
            int targetPlayerId)
        {
            if (!GamePlayerManagerAPI.Instance.IsPlayerIdValid(targetPlayerId))
            {
                LogError(
                    $"Vanilla direct event skipped: event={definition.Name}, targetPlayerId={targetPlayerId}, " +
                    "reason=invalid target player.");
                return false;
            }

            if (!state.IncludeAIPlayers && GamePlayerManagerAPI.Instance.IsAIPlayer(targetPlayerId))
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Random event skipped: event={definition.Name}, targetPlayerId={targetPlayerId}, " +
                        "reason=AI targets are disabled by the effective host setting.");
                return false;
            }

            if (!RandomEventsParticipantResolver.TryGetLivingLord(targetPlayerId, out string lordFailure))
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Random event skipped: event={definition.Name}, targetPlayerId={targetPlayerId}, " +
                        $"reason=target player has no living Lord ({lordFailure}).");
                return false;
            }

            if (definition.Kind == RandomEventKind.Bandits || definition.Kind == RandomEventKind.Archers)
            {
                int factorTenths = strength;
                int elapsedMonths = GetElapsedMonthsSinceStart();
                strength = CalculateElapsedScaledUnitCount(elapsedMonths, factorTenths);
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Elapsed-time strength calculated: event={definition.Name}, elapsedMonths={elapsedMonths}, " +
                        $"rolledUnitsPerThreeMonths={factorTenths / 10.0:0.0}, totalUnits={strength}.");
                if (strength == 0)
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug(
                            $"Random event had no effect: event={definition.Name}, targetPlayerId={targetPlayerId}, " +
                            "reason=elapsed-time strength rounded down to zero units.");
                    return false;
                }
            }

            int availableGroups = 0;
            if (EventSpawnCapacity.RequiresUnits(definition.Kind) &&
                !TryFitSpawn(definition.Kind, targetPlayerId, ref strength, out availableGroups))
                return false;

            if (definition.DispatchKind == RandomEventDispatchKind.NativeWildlife)
            {
                if (definition.Kind == RandomEventKind.Rabbits)
                    return SpawnRabbitInfestation(targetPlayerId);
                if (definition.Kind == RandomEventKind.LionAttack)
                    return SpawnLionAttack(targetPlayerId, strength);

                LogError($"Native wildlife event skipped: unsupported event kind {definition.Kind}.");
                return false;
            }

            if (definition.DispatchKind == RandomEventDispatchKind.NativeVanilla)
            {
                try
                {
                    NativeEventDispatchStatus status = nativeEventDispatcher.Dispatch(
                        definition.Kind,
                        strength,
                        targetPlayerId,
                        out string detail);
                    if (status == NativeEventDispatchStatus.Applied)
                    {
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                            LogDebug(
                                $"Native Vanilla event dispatched: event={definition.Name}, actionId={definition.VanillaActionId}, " +
                                $"strength={strength}, targetPlayerId={targetPlayerId}, detail={detail}");
                    }
                    else if (status == NativeEventDispatchStatus.PrerequisiteNotMet)
                    {
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                            LogDebug(
                                $"Native Vanilla event had no effect: event={definition.Name}, actionId={definition.VanillaActionId}, " +
                                $"targetPlayerId={targetPlayerId}, detail={detail}");
                    }
                    else
                    {
                        LogError(
                            $"Native Vanilla event skipped: event={definition.Name}, actionId={definition.VanillaActionId}, " +
                            $"targetPlayerId={targetPlayerId}, reason={detail}");
                    }
                    return status == NativeEventDispatchStatus.Applied;
                }
                catch (Exception ex)
                {
                    LogError(
                        $"Native Vanilla event failed: event={definition.Name}, actionId={definition.VanillaActionId}, " +
                        $"targetPlayerId={targetPlayerId}, error={ex}");
                    return false;
                }
            }

            if (definition.DispatchKind == RandomEventDispatchKind.ManualBandits)
                return SpawnBanditAttack(targetPlayerId, strength, availableGroups);

            if (definition.Kind == RandomEventKind.Marriage &&
                !nativeEventDispatcher.IsEventSoundFilterAvailable)
            {
                LogError(
                    $"Vanilla direct event skipped: event={definition.Name}, targetPlayerId={targetPlayerId}, " +
                    "reason=validated native event-sound filter unavailable.");
                return false;
            }

            IDisposable signpostScope = null;
            SignpostTarget signpostTarget = default;
            int archerSourceTileX = 0;
            int archerSourceTileY = 0;

            if (definition.RequiresSignpost &&
                !signpostRegistry.TryBeginTargetedEvent(
                    targetPlayerId,
                    out signpostScope,
                    out signpostTarget,
                    out archerSourceTileX,
                    out archerSourceTileY,
                    out string signpostFailure))
            {
                LogError(
                    $"Vanilla direct event skipped: event={definition.Name}, targetPlayerId={targetPlayerId}, " +
                    $"reason=required signpost unavailable or could not be prioritized ({signpostFailure}).");
                return false;
            }

            int originalLocalPlayerId = APIShared.PlayerPerspectiveAPI.GetRawNativeViewPlayerId();
            if (originalLocalPlayerId < 1 || originalLocalPlayerId > GamePlayerManagerAPI.MAX_PLAYERS)
            {
                signpostScope?.Dispose();
                LogError($"Vanilla direct event skipped: event={definition.Name}, targetPlayerId={targetPlayerId}, " +
                    $"reason=native view player ID {originalLocalPlayerId} is unavailable.");
                return false;
            }
            IntPtr localPlayerAddress = new IntPtr(unchecked((long)GameGlobalsManager.Instance.LocalPlayerIdVA));
            bool playerChanged = targetPlayerId != originalLocalPlayerId;
            HashSet<uint> unitGlobalIdsBefore = null;
            try
            {
                // The before/after unit scan only feeds the diagnostic dispatch line below.
                bool diagnostics = Shared.DebugLogHelper.DiagnosticsEnabled;
                if (diagnostics && definition.Kind == RandomEventKind.Archers)
                    unitGlobalIdsBefore = CaptureExistingUnitGlobalIds();

                if (playerChanged)
                {
                    if (localPlayerAddress == IntPtr.Zero)
                    {
                        LogError(
                            $"Vanilla direct event skipped: event={definition.Name}, targetPlayerId={targetPlayerId}, " +
                            "reason=native local-player address unavailable for explicit targeting.");
                        return false;
                    }

                    Marshal.WriteInt32(localPlayerAddress, targetPlayerId);
                    if (Marshal.ReadInt32(localPlayerAddress) != targetPlayerId)
                    {
                        LogError(
                            $"Vanilla direct event skipped: event={definition.Name}, targetPlayerId={targetPlayerId}, " +
                            "reason=native target-player switch verification failed.");
                        return false;
                    }
                }

                if (definition.Kind == RandomEventKind.Archers)
                {
                    var march = new ArcherEventMarch(targetPlayerId);
                    march.Observe(() => EngineInterface.GameAction(Enums.GameActionCommand.FreeBuild_Event, definition.TextId, strength));
                    march.RetryFailedOrders();
                }
                else
                {
                    EngineInterface.GameAction(Enums.GameActionCommand.FreeBuild_Event, definition.TextId, strength);
                }
                if (!diagnostics)
                    return true;

                string sourceDetail = definition.RequiresSignpost
                    ? $"signpostBuildingId={signpostTarget.BuildingId}, " +
                      $"signpostTile=({signpostTarget.TileX},{signpostTarget.TileY}), " +
                      $"distanceReference={signpostTarget.DistanceReference}, " +
                      $"signpostDistance={signpostTarget.Distance:0.00}, " +
                      $"selectedSourceTile=({archerSourceTileX},{archerSourceTileY})"
                    : "signpost=not-required";
                string unitDetail = definition.Kind == RandomEventKind.Archers
                    ? $"newUnits={DescribeNewUnits(unitGlobalIdsBefore)}"
                    : "unitCapture=not-requested";
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Vanilla direct event dispatched: event={definition.Name}, textId={definition.TextId}, " +
                        $"strength={strength}, targetPlayerId={targetPlayerId}, {sourceDetail}, result=dispatched, {unitDetail}.");
            }
            finally
            {
                if (playerChanged && localPlayerAddress != IntPtr.Zero)
                    Marshal.WriteInt32(localPlayerAddress, originalLocalPlayerId);
                signpostScope?.Dispose();
            }
            return true;
        }

        private static unsafe HashSet<uint> CaptureExistingUnitGlobalIds()
        {
            HashSet<uint> globalIds = new HashSet<uint>();
            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            for (int spanIndex = 0; spanIndex < units.Length; spanIndex++)
            {
                uint globalId = units[spanIndex].r_GlobalId;
                if (globalId != 0)
                    globalIds.Add(globalId);
            }
            return globalIds;
        }

        private static unsafe string DescribeNewUnits(HashSet<uint> existingGlobalIds)
        {
            if (existingGlobalIds == null)
                return "not-captured";

            List<string> descriptions = new List<string>();
            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            for (int spanIndex = 0; spanIndex < units.Length; spanIndex++)
            {
                ref GameUnit unit = ref units[spanIndex];
                if (unit.r_GlobalId == 0 || existingGlobalIds.Contains(unit.r_GlobalId))
                    continue;

                descriptions.Add(
                    $"id={spanIndex + 1}/global={unit.r_GlobalId}/owner={unit.r_ControllableForPlayerId}/" +
                    $"spawnedFor={unit.r_SpawnedForPlayerIndex}/chimp={(int)unit.r_UnitChimp}/" +
                    $"alive={(int)unit.r_AliveState}/tile=({unit.r_CurrentTilePositionX},{unit.r_CurrentTilePositionY})/" +
                    $"target=({unit.r_TargetTilePositionX},{unit.r_TargetTilePositionY})");
            }
            return descriptions.Count == 0 ? "[]" : "[" + string.Join(";", descriptions) + "]";
        }

        private unsafe bool SpawnBanditAttack(int targetPlayerId, int strength, int availableGroups)
        {
            if (!banditEventsEnabled)
            {
                LogError(
                    $"Bandit event skipped: targetPlayerId={targetPlayerId}, " +
                    "reason=manual bandit support was disabled after an earlier compatibility failure.");
                return false;
            }

            try
            {
                if (!TryReserveBanditPlayerSlot(
                        targetPlayerId,
                        out int banditOwnerPlayerId,
                        out int banditTeam,
                        out int[] participantPlayerIds,
                        out string slotFailure))
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug(
                            $"Bandit event ignored without spawning units: targetPlayerId={targetPlayerId}, " +
                            $"reason={slotFailure}.");
                    return false;
                }

                if (!signpostRegistry.TryGetClosestSignpostToPlayer(
                        targetPlayerId,
                        out SignpostTarget signpostTarget,
                        out string signpostFailure))
                {
                    LogError(
                        $"Bandit event skipped: targetPlayerId={targetPlayerId}, " +
                        $"reason=no usable targeted signpost ({signpostFailure}).");
                    return false;
                }

                if (!TryResolveBanditSpawnTile(
                        signpostTarget.BuildingId,
                        targetPlayerId,
                        signpostTarget.TileX,
                        signpostTarget.TileY,
                        out int spawnTileX,
                        out int spawnTileY,
                        out int spawnTileId,
                        out ushort sourcePathComponent,
                        out BanditMoveTarget? fortificationTarget,
                        out string spawnFailure))
                {
                    LogError(
                        $"Bandit event skipped: targetPlayerId={targetPlayerId}, " +
                        $"reason=no usable tile adjacent to signpost {signpostTarget.BuildingId} ({spawnFailure}).");
                    return false;
                }

                GameTileManagerAPI tiles = GameTileManagerAPI.Instance;

                GameUnitManagerAPI unitApi = GameUnitManagerAPI.Instance;
                int requestedUnits = strength;
                int spawnHeight = tiles.GetTileHeight(spawnTileId);
                List<BanditMoveTarget> moveTargets = fortificationTarget.HasValue
                    ? new List<BanditMoveTarget> { fortificationTarget.Value }
                    : FindBanditMoveTargets(targetPlayerId, sourcePathComponent);
                if (moveTargets.Count == 0)
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug(
                            $"Bandit event ignored without spawning units: targetPlayerId={targetPlayerId}, " +
                            $"reason=no living target building has a free approach tile in path component {sourcePathComponent}.");
                    return false;
                }

                List<BanditUnitReference> spawnedUnits = new List<BanditUnitReference>(requestedUnits);

                for (int index = 0; index < requestedUnits; index++)
                {
                    // Script Extender 1.41 exposes the native owner/color order; names keep that contract explicit.
                    int unitId = checked((int)unitApi.CreateUnitLocal(
                        playerOwnerId: banditOwnerPlayerId,
                        playerColorId: BanditVisualPlayerId,
                        localTileX: spawnTileX,
                        localTileY: spawnTileY,
                        heightElevation: spawnHeight,
                        chimp: eChimps.CHIMP_TYPE_MACEMAN));
                    if (unitId <= 0 ||
                        !APIShared.UnitAccess.TryGetById(unitApi, unitId, out GameUnit* unit, out _) ||
                        unit == null ||
                        unit->r_GlobalId == 0)
                    {
                        LogWarning(
                            $"Bandit maceman creation stopped without modifying the returned unit: " +
                            $"unitId={unitId}, createdUnits={spawnedUnits.Count}/{requestedUnits}.");
                        break;
                    }

                    if (unit->r_ControllableForPlayerId != banditOwnerPlayerId)
                    {
                        throw new InvalidOperationException(
                            $"Native bandit spawn returned owner {unit->r_ControllableForPlayerId} instead of reserved player {banditOwnerPlayerId}.");
                    }
                    if (unit->r_SpritePlayerColorId != BanditVisualPlayerId)
                    {
                        throw new InvalidOperationException(
                            $"Native bandit spawn returned sprite color {unit->r_SpritePlayerColorId} instead of {BanditVisualPlayerId}.");
                    }

                    spawnedUnits.Add(new BanditUnitReference(unitId, unit->r_GlobalId));
                }

                if (spawnedUnits.Count == 0)
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug(
                            $"Bandit event had no effect: targetPlayerId={targetPlayerId}, " +
                            "reason=no reserved-player-owned maceman could be created.");
                    return false;
                }

                SavedPrng movePrng = new SavedPrng(state.PrngState0, state.PrngState1);
                int executeAtMapTick = checked(
                    GameTimeManagerAPI.Instance.GetElapsedMapTicks() + BanditGroupActivationDelayTicks);
                int scheduledGroups = Math.Min(availableGroups, Math.Min(MaximumBanditGroups, spawnedUnits.Count));
                // Spread the total as evenly as possible while never creating more than five independent orders.
                int baseGroupSize = spawnedUnits.Count / scheduledGroups;
                int largerGroups = spawnedUnits.Count % scheduledGroups;
                int unitOffset = 0;
                for (int groupIndex = 0; groupIndex < scheduledGroups; groupIndex++)
                {
                    int groupCount = baseGroupSize + (groupIndex < largerGroups ? 1 : 0);
                    BanditUnitReference[] groupUnits = new BanditUnitReference[groupCount];
                    spawnedUnits.CopyTo(unitOffset, groupUnits, 0, groupCount);
                    unitOffset += groupCount;
                    BanditMoveTarget target = moveTargets[movePrng.Next(moveTargets.Count)];
                    pendingBanditGroups.Add(new PendingBanditGroup(
                        banditOwnerPlayerId,
                        banditTeam,
                        participantPlayerIds,
                        targetPlayerId,
                        groupUnits,
                        target,
                        executeAtMapTick));
                }
                state.PrngState0 = movePrng.State0;
                state.PrngState1 = movePrng.State1;

                if (!nativeWildlifeDispatcher.TryQueueActionPoint(
                        spawnTileX,
                        spawnTileY,
                        out string actionPointFailure))
                {
                    LogError(
                        "Bandit minimap action point is disabled while spawned bandits remain active: " +
                        actionPointFailure);
                }

                if (!nativeEventDispatcher.TryQueuePresentation(
                        201,
                        9,
                        "action_bandits.bik",
                        "Random_Events9.wav",
                        out string presentationFailure))
                {
                    LogError(
                        "Bandit presentation is disabled while spawned bandits remain active: " +
                        presentationFailure);
                }

                if (!nativeBanditSupport.TryApplyPopularityPenalty(targetPlayerId, out string penaltyDetail))
                {
                    LogError(
                        "Bandit popularity penalty could not be activated; spawned bandits remain active: " +
                        penaltyDetail);
                }

                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Manual bandit event spawned: requestedUnits={requestedUnits}, createdUnits={spawnedUnits.Count}, " +
                        $"ownerPlayerId={banditOwnerPlayerId}, targetPlayerId={targetPlayerId}, " +
                        $"groups={scheduledGroups}, signpostBuildingId={signpostTarget.BuildingId}, " +
                        $"signpostTile=({signpostTarget.TileX},{signpostTarget.TileY}), " +
                        $"distanceReference={signpostTarget.DistanceReference}, signpostDistance={signpostTarget.Distance:0.00}, " +
                        $"spawnTile=({spawnTileX},{spawnTileY}), result=applied.");
                return true;
            }
            catch (Exception ex)
            {
                banditEventsEnabled = false;
                LogError(
                    "Manual bandit spawning failed and further bandit events are disabled for this map; " +
                    $"unrelated events remain active: {ex}");
                return false;
            }
        }


        private unsafe bool TryReserveBanditPlayerSlot(
            int targetPlayerId,
            out int banditPlayerId,
            out int banditTeam,
            out int[] participantPlayerIds,
            out string failure)
        {
            banditPlayerId = -1;
            banditTeam = -1;
            failure = string.Empty;
            GamePlayerManagerAPI players = GamePlayerManagerAPI.Instance;
            int[] activePlayerIds = RandomEventsParticipantResolver.Participants(!isRealMultiplayer);
            if (activePlayerIds.Length == 0)
            {
                participantPlayerIds = Array.Empty<int>();
                failure = "the synchronized gameMembers roster is unavailable or contains no active players";
                return false;
            }

            HashSet<int> activePlayers = new HashSet<int>(activePlayerIds);
            participantPlayerIds = RandomEventsParticipantResolver.GetLivingEventParticipantIds(state.IncludeAIPlayers, !isRealMultiplayer);
            if (Array.IndexOf(participantPlayerIds, targetPlayerId) < 0)
            {
                failure = $"target player {targetPlayerId} is not an active event participant in gameMembers=[{string.Join(",", activePlayerIds)}]";
                return false;
            }

            for (int playerId = 1; playerId <= GamePlayerManagerAPI.MAX_PLAYERS; playerId++)
            {
                if (activePlayers.Contains(playerId) ||
                    !players.TryGetPlayerResourcesById(playerId, out GamePlayerResources* resources) ||
                    resources == null ||
                    resources->r_LordUnitId != 0)
                {
                    continue;
                }

                banditPlayerId = playerId;
                break;
            }

            if (banditPlayerId < 1)
            {
                failure =
                    $"no unused regular player slot has r_LordUnitId=0; activePlayers=[{string.Join(",", activePlayerIds)}]";
                return false;
            }

            // The reserved owner must be hostile to every player that can receive this batch's events.
            bool[] participantTeams = new bool[GamePlayerManagerAPI.MAX_PLAYERS + 1];
            foreach (int participantPlayerId in participantPlayerIds)
            {
                int team = players.GetPlayerTeam(participantPlayerId);
                if (team >= 0 && team < participantTeams.Length)
                    participantTeams[team] = true;
            }
            for (int team = 0; team <= GamePlayerManagerAPI.MAX_PLAYERS; team++)
            {
                if (!participantTeams[team])
                {
                    banditTeam = team;
                    break;
                }
            }
            if (banditTeam < 0)
            {
                failure = $"no team number remains distinct from event participants [{string.Join(",", participantPlayerIds)}]";
                return false;
            }

            players.SetPlayerTeam(banditPlayerId, banditTeam);
            if (players.GetPlayerTeam(banditPlayerId) != banditTeam)
            {
                failure = $"team assignment for reserved player {banditPlayerId} did not persist";
                return false;
            }
            foreach (int participantPlayerId in participantPlayerIds)
            {
                if (players.IsPlayerAlliedTo(banditPlayerId, participantPlayerId))
                {
                    failure =
                        $"reserved player {banditPlayerId} remains allied to event participant {participantPlayerId} on team {banditTeam}";
                    return false;
                }
            }

            return true;
        }

        private unsafe void ProcessPendingBanditGroups()
        {
            if (pendingBanditGroups.Count == 0)
                return;

            int currentMapTick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
            for (int index = pendingBanditGroups.Count - 1; index >= 0; index--)
            {
                PendingBanditGroup pending = pendingBanditGroups[index];
                if (currentMapTick < pending.ExecuteAtMapTick)
                    continue;

                // Remove first so a rejected native order cannot be repeated on every persistent tick.
                pendingBanditGroups.RemoveAt(index);
                try
                {
                    ActivatePendingBanditGroup(pending);
                }
                catch (Exception ex)
                {
                    banditEventsEnabled = false;
                    pendingBanditGroups.Clear();
                    LogError(
                        "Bandit group activation failed; remaining queued groups and future bandit events " +
                        $"are disabled for this map while unrelated events remain active: {ex}");
                    return;
                }
            }
        }

        private unsafe void ActivatePendingBanditGroup(PendingBanditGroup pending)
        {
            GamePlayerManagerAPI players = GamePlayerManagerAPI.Instance;
            if (!players.TryGetPlayerResourcesById(pending.OwnerPlayerId, out GamePlayerResources* resources) ||
                resources == null ||
                resources->r_LordUnitId != 0)
            {
                throw new InvalidOperationException(
                    $"Reserved bandit player {pending.OwnerPlayerId} is no longer unused.");
            }
            if (players.GetPlayerTeam(pending.OwnerPlayerId) != pending.Team)
            {
                throw new InvalidOperationException(
                    $"Reserved bandit player {pending.OwnerPlayerId} changed from team {pending.Team}.");
            }
            foreach (int participantPlayerId in pending.ParticipantPlayerIds)
            {
                if (players.IsPlayerAlliedTo(pending.OwnerPlayerId, participantPlayerId))
                {
                    throw new InvalidOperationException(
                        $"Reserved bandit player {pending.OwnerPlayerId} became allied to event participant {participantPlayerId}.");
                }
            }

            BanditMoveTarget target = pending.Target;
            GameBuildingManagerAPI buildings = GameBuildingManagerAPI.Instance;
            GameBuilding* building = null;
            bool targetFound = !target.IsFortification &&
                global::APIShared.BuildingAccess.TryGetById(buildings, target.BuildingId, out building, out _) && building != null;
            uint actualTargetGlobal = targetFound ? building->r_GlobalId : 0;
            bool targetIdentityMatches = targetFound && actualTargetGlobal == target.BuildingGlobalId;
            AliveState? targetLife = targetIdentityMatches ? building->r_AliveState : (AliveState?)null;
            int? targetOwner = targetLife == AliveState.IsAlive ? building->r_PlayerIdOwner : (int?)null;
            eStructs? targetType = targetOwner == pending.TargetPlayerId ? building->r_BuildingType : (eStructs?)null;
            if (!target.IsFortification && (!targetType.HasValue || !BanditTargetEligibility.IsEligibleStructureType(targetType.Value)))
            {
                string reason = !targetFound ? "target-lookup-failed" : !targetIdentityMatches ? "target-identity-changed" :
                    targetLife != AliveState.IsAlive ? "target-not-alive" : targetOwner != pending.TargetPlayerId ? "target-owner-changed" : "target-type-excluded";
                if (banditActivationLogGate.TryReserve(reason, 30, out long suppressed))
                    LogSupportInfo($"BANDIT_ACTIVATION_SKIPPED: session={currentSessionId}, reason={reason}, " +
                        $"owner={pending.OwnerPlayerId}, target={target.BuildingId}, expectedGlobal={target.BuildingGlobalId}, " +
                        $"actualGlobal={actualTargetGlobal}, expectedTargetPlayer={pending.TargetPlayerId}, " +
                        $"life={targetLife}, actualOwner={targetOwner}, type={targetType}, scheduledTick={pending.ExecuteAtMapTick}, " +
                        $"suppressedGroups={suppressed}; unread dependent fields are empty; action=skip-group.");
                return;
            }

            GameUnitManagerAPI units = GameUnitManagerAPI.Instance;
            List<int> livingUnitIds = new List<int>(pending.Units.Length);
            ushort sourceComponent = 0;
            System.Text.StringBuilder omittedDetails = null;
            int omittedCount = 0, lookupFailures = 0;
            bool reportOmissions = false;
            long suppressedGroups = 0;
            foreach (BanditUnitReference unitReference in pending.Units)
            {
                bool found = APIShared.UnitAccess.TryGetById(units, unitReference.UnitId,
                    out GameUnit* unit, out APIShared.UnitLookupFailure lookup);
                uint actualGlobalId = found ? unit->r_GlobalId : 0;
                bool identityMatches = found && actualGlobalId == unitReference.GlobalId;
                bool living = identityMatches && APIShared.UnitAccess.IsReallyAlive(unit);
                if (!living)
                {
                    omittedCount++;
                    if (omittedCount == 1)
                        reportOmissions = banditActivationLogGate.TryReserve("bandit-activation-omitted", 30, out suppressedGroups);
                    if (!found) lookupFailures++;
                    // Capture only decision inputs; never resolve another unit or inspect a
                    // replaced slot's unrelated life/owner fields for diagnostics.
                    if (reportOmissions && omittedCount <= 4)
                    {
                        if (omittedDetails == null) omittedDetails = new System.Text.StringBuilder();
                        omittedDetails.Append($"unit={unitReference.UnitId}, expectedGlobal={unitReference.GlobalId}, " +
                            $"actualGlobal={actualGlobalId}, lookup={lookup}, identityMatches={identityMatches}, " +
                            $"liveness={(identityMatches ? "not-living" : "not-evaluated-after-identity-rejection")}; ");
                    }
                    continue;
                }
                if (unit->r_ControllableForPlayerId != pending.OwnerPlayerId ||
                    unit->r_TribeId != 0 ||
                    unit->r_TribeLeaderUnitId != 0)
                {
                    throw new InvalidOperationException(
                        $"Bandit unit {unitReference.UnitId} changed owner or acquired a tribe before activation: " +
                        $"owner={unit->r_ControllableForPlayerId}, tribeId={unit->r_TribeId}, " +
                        $"tribeLeaderUnitId={unit->r_TribeLeaderUnitId}.");
                }
                if (target.IsFortification && livingUnitIds.Count == 0)
                    sourceComponent = FortificationApproach.ComponentAt(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
                livingUnitIds.Add(unitReference.UnitId);
            }
            if (reportOmissions)
            {
                string report = $"BANDIT_ACTIVATION: session={currentSessionId}, owner={pending.OwnerPlayerId}, " +
                    $"targetPlayer={pending.TargetPlayerId}, target={target.BuildingId}/{target.BuildingGlobalId}, " +
                    $"scheduledTick={pending.ExecuteAtMapTick}, scheduled={pending.Units.Length}, living={livingUnitIds.Count}, " +
                    $"omitted={omittedCount}, lookupFailures={lookupFailures}, details=[{omittedDetails}], " +
                    $"additionalOmitted={Math.Max(0, omittedCount - 4)}, suppressedGroups={suppressedGroups}; action=activate-survivors-only.";
                if (lookupFailures != 0) LogWarning(report);
                else LogSupportInfo(report);
            }
            if (livingUnitIds.Count == 0)
            {
                return;
            }

            int moveX = target.TileX;
            int moveY = target.TileY;
            // A wall has no stable building identity. Check the planned approach against the
            // current topology, and find another one if the player changed the perimeter.
            if (target.IsFortification && !FortificationApproach.IsUsable(pending.TargetPlayerId, sourceComponent, moveX, moveY) &&
                !FortificationApproach.TryFind(pending.TargetPlayerId, sourceComponent, out moveX, out moveY))
                return;

            GameTribeManagerAPI tribes = GameTribeManagerAPI.Instance;
            int tribeId = checked((int)tribes.Create(pending.OwnerPlayerId));
            if (tribeId <= 0 ||
                !tribes.TryGetTribeById(tribeId, out GameTribe* tribe) ||
                tribe == null ||
                tribe->r_GlobalId == 0 ||
                tribe->r_PlayerIdOwner != pending.OwnerPlayerId)
            {
                throw new InvalidOperationException(
                    $"Vanilla could not create a tribe for reserved bandit player {pending.OwnerPlayerId}.");
            }

            foreach (int unitId in livingUnitIds)
            {
                if (!tribes.AssignUnit(tribeId, unitId) ||
                    !APIShared.UnitAccess.TryGetById(units, unitId, out GameUnit* assignedUnit, out _) ||
                    assignedUnit == null ||
                    assignedUnit->r_TribeId != tribeId)
                {
                    throw new InvalidOperationException(
                        $"Vanilla could not assign bandit unit {unitId} to tribe {tribeId}.");
                }
            }

            if (!tribes.SetStance(tribeId, TribeStance.Aggressive) ||
                tribe->r_TribeStance != TribeStance.Aggressive)
            {
                throw new InvalidOperationException(
                    $"Vanilla could not set bandit tribe {tribeId} to Aggressive.");
            }
            if (!tribes.IssueMoveHereCommand(
                    tribeId,
                    moveX,
                    moveY,
                    isPatrolPath: false,
                    bIsNewOrder: 1,
                    tribeMoveType: TribeMoveType.DefaultInSync))
            {
                if (target.IsFortification)
                {
                    LogWarning($"Bandit tribe {tribeId} could not march to the fortification at ({moveX},{moveY}).");
                    return;
                }
                throw new InvalidOperationException(
                    $"Vanilla rejected MoveHere for bandit tribe {tribeId}.");
            }

            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug(
                    $"Bandit group activated: ownerPlayerId={pending.OwnerPlayerId}, targetPlayerId={pending.TargetPlayerId}, " +
                    $"tribeId={tribeId}, targetBuildingId={target.BuildingId}, targetBuildingType={targetType}, " +
                    $"targetTile=({moveX},{moveY}), command=MoveHerePosition.");
        }

        private static unsafe List<BanditMoveTarget> FindBanditMoveTargets(
            int targetPlayerId,
            ushort sourcePathComponent)
        {
            List<BanditMoveTarget> targets = new List<BanditMoveTarget>();
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int spanIndex = 0; spanIndex < buildings.Length; spanIndex++)
            {
                ref GameBuilding building = ref buildings[spanIndex];
                if (building.r_PlayerIdOwner != targetPlayerId ||
                    building.r_AliveState != AliveState.IsAlive ||
                    building.r_GlobalId == 0 ||
                    !BanditTargetEligibility.IsEligibleStructureType(building.r_BuildingType) ||
                    !TryFindBanditApproachTile(in building, sourcePathComponent, out int tileX, out int tileY))
                {
                    continue;
                }

                // Script Extender entity IDs are one-based while spans are indexed from zero.
                targets.Add(new BanditMoveTarget(
                    spanIndex + 1,
                    building.r_GlobalId,
                    tileX,
                    tileY));
            }
            return targets;
        }

        private static bool TryFindBanditApproachTile(
            in GameBuilding building,
            ushort sourcePathComponent,
            out int targetTileX,
            out int targetTileY)
        {
            targetTileX = 0;
            targetTileY = 0;
            GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
            Span<ushort> pathConnections = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            long bestDistanceSquared = long.MaxValue;
            if (!GameBuildingFootprint.TryGetBounds(building, out GameBuildingFootprintBounds footprint))
                return false;
            int centerX = footprint.CenterXTimesTwo / 2;
            int centerY = footprint.CenterYTimesTwo / 2;

            for (int y = footprint.MinY - 1; y <= footprint.MaxY + 1; y++)
            {
                for (int x = footprint.MinX - 1; x <= footprint.MaxX + 1; x++)
                {
                    if (!tiles.IsTileInsideMapBounds(x, y))
                    {
                        continue;
                    }

                    int tileId = tiles.GetTileId(x, y);
                    if (GameBuildingFootprint.ContainsTileId(building, tileId) ||
                        !global::APIShared.IndexBounds.IsValidIndex(tileId, pathConnections.Length) ||
                        !tiles.IsTileWalkableAndUnoccupied(tileId) ||
                        pathConnections[tileId] != sourcePathComponent)
                    {
                        continue;
                    }

                    long deltaX = x - centerX;
                    long deltaY = y - centerY;
                    long distanceSquared = deltaX * deltaX + deltaY * deltaY;
                    if (distanceSquared >= bestDistanceSquared)
                        continue;

                    bestDistanceSquared = distanceSquared;
                    targetTileX = x;
                    targetTileY = y;
                }
            }

            return bestDistanceSquared != long.MaxValue;
        }

        private static bool HasReachableBanditApproach(
            in GameBuilding building,
            ushort sourcePathComponent)
        {
            GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
            Span<ushort> pathConnections = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            if (!GameBuildingFootprint.TryGetBounds(building, out GameBuildingFootprintBounds footprint))
                return false;
            for (int y = footprint.MinY - 1; y <= footprint.MaxY + 1; y++)
            {
                for (int x = footprint.MinX - 1; x <= footprint.MaxX + 1; x++)
                {
                    if (!tiles.IsTileInsideMapBounds(x, y))
                    {
                        continue;
                    }

                    int tileId = tiles.GetTileId(x, y);
                    if (!GameBuildingFootprint.ContainsTileId(building, tileId) &&
                        global::APIShared.IndexBounds.IsValidIndex(tileId, pathConnections.Length) &&
                        tiles.IsTileWalkableAndUnoccupied(tileId) &&
                        pathConnections[tileId] == sourcePathComponent)
                    {
                        return true;
                    }
                }
            }
            return false;
        }


        private unsafe bool TryResolveBanditSpawnTile(
            int signpostBuildingId,
            int targetPlayerId,
            int preferredTileX,
            int preferredTileY,
            out int spawnTileX,
            out int spawnTileY,
            out int spawnTileId,
            out ushort sourcePathComponent,
            out BanditMoveTarget? fortificationTarget,
            out string failure)
        {
            spawnTileX = 0;
            spawnTileY = 0;
            spawnTileId = -1;
            sourcePathComponent = 0;
            fortificationTarget = null;
            failure = string.Empty;

            if (signpostBuildingId <= 0 ||
                !global::APIShared.BuildingAccess.TryGetById(signpostBuildingId, out GameBuilding* signpost, out _) ||
                signpost == null ||
                signpost->r_GlobalId == 0 ||
                signpost->r_AliveState != AliveState.IsAlive ||
                signpost->r_BuildingType != eStructs.STRUCT_SIGNPOST)
            {
                failure = "registered signpost is no longer a living STRUCT_SIGNPOST.";
                return false;
            }

            GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
            Span<ushort> pathConnections = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            Dictionary<ushort, bool> reachableComponents = new Dictionary<ushort, bool>();
            var wallApproaches = new Dictionary<ushort, BanditMoveTarget?>();
            bool selectedRegular = false;
            long bestDistanceSquared = long.MaxValue;
            if (!GameBuildingFootprint.TryGetBounds(signpost, out GameBuildingFootprintBounds footprint))
            {
                failure = "registered signpost has an invalid occupied-tile footprint.";
                return false;
            }

            // The registry returns the building center, whose path component may be zero.
            // Spawn on the nearest free perimeter tile so Vanilla can initialize movement normally.
            for (int y = footprint.MinY - 1; y <= footprint.MaxY + 1; y++)
            {
                for (int x = footprint.MinX - 1; x <= footprint.MaxX + 1; x++)
                {
                    if (!tiles.IsTileInsideMapBounds(x, y))
                        continue;

                    int candidateTileId = tiles.GetTileId(x, y);
                    if (GameBuildingFootprint.ContainsTileId(signpost, candidateTileId) ||
                        !tiles.IsValidTileId(candidateTileId) ||
                        !global::APIShared.IndexBounds.IsValidIndex(candidateTileId, pathConnections.Length) ||
                        !tiles.IsTileWalkableAndUnoccupied(candidateTileId))
                    {
                        continue;
                    }

                    ushort candidateComponent = pathConnections[candidateTileId];
                    if (candidateComponent == 0)
                        continue;

                    if (!reachableComponents.TryGetValue(candidateComponent, out bool reachesTarget))
                    {
                        reachesTarget = HasAnyBanditTargetInComponent(targetPlayerId, candidateComponent);
                        reachableComponents.Add(candidateComponent, reachesTarget);
                    }
                    if (selectedRegular && !reachesTarget)
                        continue;

                    long deltaX = x - preferredTileX;
                    long deltaY = y - preferredTileY;
                    long distanceSquared = deltaX * deltaX + deltaY * deltaY;
                    if (reachesTarget == selectedRegular &&
                        (distanceSquared > bestDistanceSquared ||
                         distanceSquared == bestDistanceSquared && candidateTileId >= spawnTileId))
                    {
                        continue;
                    }
                    BanditMoveTarget? wallTarget = null;
                    if (!reachesTarget)
                    {
                        if (!wallApproaches.TryGetValue(candidateComponent, out wallTarget))
                        {
                            wallTarget = FortificationApproach.TryFind(targetPlayerId, candidateComponent, out int wallX, out int wallY)
                                ? new BanditMoveTarget(0, 0, wallX, wallY)
                                : (BanditMoveTarget?)null;
                            wallApproaches.Add(candidateComponent, wallTarget);
                        }
                        if (!wallTarget.HasValue)
                            continue;
                    }

                    bestDistanceSquared = distanceSquared;
                    selectedRegular = reachesTarget;
                    fortificationTarget = wallTarget;
                    spawnTileX = x;
                    spawnTileY = y;
                    spawnTileId = candidateTileId;
                    sourcePathComponent = candidateComponent;
                }
            }

            if (spawnTileId < 0)
            {
                failure =
                    $"footprint=({footprint.MinX},{footprint.MinY})-" +
                    $"({footprint.MaxX},{footprint.MaxY}) has no free, " +
                    $"walkable perimeter tile connected to a living building or owned wall of player {targetPlayerId}";
                return false;
            }

            return true;
        }

        private unsafe bool HasAnyBanditTargetInComponent(int targetPlayerId, ushort sourcePathComponent)
        {
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int spanIndex = 0; spanIndex < buildings.Length; spanIndex++)
            {
                ref GameBuilding building = ref buildings[spanIndex];
                if (building.r_PlayerIdOwner == targetPlayerId &&
                    building.r_AliveState == AliveState.IsAlive &&
                    building.r_GlobalId != 0 &&
                    BanditTargetEligibility.IsEligibleStructureType(building.r_BuildingType) &&
                    HasReachableBanditApproach(in building, sourcePathComponent))
                {
                    return true;
                }
            }
            return false;
        }

        private int[] GetLivingHumanPlayerIds()
        {
            // Only real network members can acknowledge initialization; AI targets never enter the ACK quorum.
            return RandomEventsParticipantResolver.GetLivingEventParticipantIds(includeAIPlayers: false);
        }

        private int[] GetLivingEventTargetPlayerIds()
        {
            return RandomEventsParticipantResolver.GetLivingEventParticipantIds(state != null && state.IncludeAIPlayers, !isRealMultiplayer);
        }

        private bool SpawnRabbitInfestation(int targetPlayerId)
        {
            if (!nativeWildlifeDispatcher.TryGetRabbitTileMask(out uint rabbitTileMask, out string compatibilityFailure))
            {
                LogError(
                    $"Native rabbit event skipped: targetPlayerId={targetPlayerId}, " +
                    $"reason={compatibilityFailure}");
                return false;
            }

            List<RabbitFarm> farms = new List<RabbitFarm>();
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int spanIndex = 0; spanIndex < buildings.Length; spanIndex++)
            {
                ref GameBuilding building = ref buildings[spanIndex];
                if (building.r_PlayerIdOwner != targetPlayerId ||
                    building.r_AliveState != AliveState.IsAlive ||
                    (building.r_BuildingType != eStructs.STRUCT_WHEATFARM &&
                     building.r_BuildingType != eStructs.STRUCT_HOPSFARM))
                {
                    continue;
                }

                if (!GameBuildingFootprint.TryGetBounds(ref building, out GameBuildingFootprintBounds footprint))
                    continue;

                farms.Add(new RabbitFarm(
                    spanIndex + 1,
                    building.r_BuildingType,
                    footprint.CenterXTimesTwo / 2,
                    footprint.CenterYTimesTwo / 2));
            }

            if (farms.Count == 0)
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug(
                        $"Rabbit infestation skipped: targetPlayerId={targetPlayerId}, " +
                        "reason=no alive wheat or hops farm owned by the target player.");
                return false;
            }

            SavedPrng prng = new SavedPrng(state.PrngState0, state.PrngState1);
            RabbitFarm farm = farms[prng.Next(farms.Count)];
            List<RabbitSpawnTile> spawnTiles = FindWildlifeSpawnTiles(
                farm.TileX,
                farm.TileY,
                RabbitSpawnRadius,
                rabbitTileMask);
            if (spawnTiles.Count == 0)
            {
                state.PrngState0 = prng.State0;
                state.PrngState1 = prng.State1;
                LogWarning(
                    $"Rabbit infestation skipped: targetPlayerId={targetPlayerId}, farmBuildingId={farm.BuildingId}, " +
                    $"farmType={farm.BuildingType}, farmTile=({farm.TileX},{farm.TileY}), " +
                    $"reason=no Vanilla-compatible tile exists within radius {RabbitSpawnRadius}.");
                return false;
            }

            RabbitSpawnTile spawnTile = spawnTiles[prng.Next(spawnTiles.Count)];
            state.PrngState0 = prng.State0;
            state.PrngState1 = prng.State1;
            NativeEventDispatchStatus status = nativeWildlifeDispatcher.DispatchRabbits(
                spawnTile.X, spawnTile.Y, spawnTile.Height, out string detail);
            LogWildlifeDispatchResult(
                "Rabbit infestation",
                status,
                targetPlayerId,
                $"farmBuildingId={farm.BuildingId}, farmType={farm.BuildingType}, " +
                $"farmTile=({farm.TileX},{farm.TileY}), radius={RabbitSpawnRadius}, " +
                $"spawnTile=({spawnTile.X},{spawnTile.Y}), candidateTiles={spawnTiles.Count}, detail={detail}");
            return status == NativeEventDispatchStatus.Applied;
        }

        private bool SpawnLionAttack(int targetPlayerId, int strength)
        {
            if (!nativeWildlifeDispatcher.TryGetLionTileMask(out uint lionTileMask, out string compatibilityFailure))
            {
                LogError(
                    $"Native lion event skipped: targetPlayerId={targetPlayerId}, " +
                    $"reason={compatibilityFailure}");
                return false;
            }

            if (!signpostRegistry.TryGetClosestSignpostToPlayer(
                    targetPlayerId,
                    out SignpostTarget signpostTarget,
                    out string signpostFailure))
            {
                LogError(
                    $"Native lion event skipped: targetPlayerId={targetPlayerId}, " +
                    $"reason=closest registered signpost unavailable ({signpostFailure}).");
                return false;
            }

            List<RabbitSpawnTile> spawnTiles = FindWildlifeSpawnTiles(
                signpostTarget.TileX,
                signpostTarget.TileY,
                LionSpawnRadius,
                lionTileMask);
            if (spawnTiles.Count == 0)
            {
                LogError(
                    $"Native lion event skipped: targetPlayerId={targetPlayerId}, signpostBuildingId={signpostTarget.BuildingId}, " +
                    $"signpostTile=({signpostTarget.TileX},{signpostTarget.TileY}), " +
                    $"distanceReference={signpostTarget.DistanceReference}, signpostDistance={signpostTarget.Distance:0.00}, " +
                    $"reason=no Vanilla-compatible tile exists within radius {LionSpawnRadius}.");
                return false;
            }

            // The first candidate is the nearest valid tile to the selected signpost.
            RabbitSpawnTile spawnTile = spawnTiles[0];
            NativeEventDispatchStatus status = nativeWildlifeDispatcher.DispatchLions(
                spawnTile.X, spawnTile.Y, spawnTile.Height, strength, out string detail);
            LogWildlifeDispatchResult(
                "Lion attack",
                status,
                targetPlayerId,
                $"strength={strength}, signpostBuildingId={signpostTarget.BuildingId}, " +
                $"signpostTile=({signpostTarget.TileX},{signpostTarget.TileY}), " +
                $"distanceReference={signpostTarget.DistanceReference}, signpostDistance={signpostTarget.Distance:0.00}, " +
                $"spawnTile=({spawnTile.X},{spawnTile.Y}), spawnRadius={LionSpawnRadius}, " +
                $"result={status}, detail={detail}");
            return status == NativeEventDispatchStatus.Applied;
        }

        private static List<RabbitSpawnTile> FindWildlifeSpawnTiles(
            int centerX,
            int centerY,
            int radius,
            uint rejectedTileMask)
        {
            List<RabbitSpawnTile> result = new List<RabbitSpawnTile>();
            GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
            if (rejectedTileMask == 0)
                return result;

            int radiusSquared = radius * radius;
            for (int y = centerY - radius; y <= centerY + radius; y++)
            {
                for (int x = centerX - radius; x <= centerX + radius; x++)
                {
                    int deltaX = x - centerX;
                    int deltaY = y - centerY;
                    if (deltaX * deltaX + deltaY * deltaY > radiusSquared ||
                        !tiles.IsTileInsideMapBounds(x, y))
                    {
                        continue;
                    }

                    int tileId = tiles.GetTileId(x, y);
                    uint flags = unchecked((uint)tiles.GetTilePropertyFlag(tileId));
                    if ((flags & rejectedTileMask) == 0)
                        result.Add(new RabbitSpawnTile(x, y, tiles.GetTileHeight(tileId), deltaX * deltaX + deltaY * deltaY));
                }
            }
            result.Sort((left, right) => left.DistanceSquared.CompareTo(right.DistanceSquared));
            return result;
        }

        private void LogWildlifeDispatchResult(
            string eventName,
            NativeEventDispatchStatus status,
            int targetPlayerId,
            string details)
        {
            if (status == NativeEventDispatchStatus.Applied)
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug($"Native Vanilla wildlife event dispatched: event={eventName}, targetPlayerId={targetPlayerId}, {details}.");
                return;
            }
            if (status == NativeEventDispatchStatus.PrerequisiteNotMet)
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug($"Native Vanilla wildlife event had no effect: event={eventName}, targetPlayerId={targetPlayerId}, {details}.");
                return;
            }
            LogError($"Native Vanilla wildlife event disabled or failed: event={eventName}, targetPlayerId={targetPlayerId}, {details}.");
        }

        private int GetCurrentAbsoluteMonth()
        {
            uint currentYear = GameTimeManagerAPI.Instance.GetCurrentYear();
            uint currentMonth = GameTimeManagerAPI.Instance.GetCurrentMonth();
            try { return RandomEventsCalendar.ToAbsoluteMonth(currentYear, currentMonth); }
            catch
            {
                mapActive = false;
                state = null;
                throw;
            }
        }

        private int GetElapsedMonthsSinceStart() =>
            Math.Max(0, checked(GetCurrentAbsoluteMonth() - state.StartAbsoluteMonth));

        private static int CalculateElapsedScaledUnitCount(int elapsedMonths, int factorTenths)
        {
            // Fixed-point tenths keep rolls and save data deterministic; integer division intentionally floors.
            long numerator = checked((long)elapsedMonths * factorTenths);
            return checked((int)(numerator / (ScaledStrengthMonthsPerPeriod * ScaledStrengthTenthsPerUnit)));
        }

        private static bool HasElapsedMilliseconds(long startTimestamp, int milliseconds)
        {
            if (startTimestamp <= 0)
                return false;
            long elapsedTimestamp = Stopwatch.GetTimestamp() - startTimestamp;
            return elapsedTimestamp >= (long)Math.Ceiling(milliseconds * (double)Stopwatch.Frequency / 1000.0);
        }

        private void DisableForNetwork(string reason, string details)
        {
            startState.StopMapStart();
            mapActive = false;
            pendingBanditGroups.Clear();
            state = null;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                LogDebug(
                    $"Random Events fully disabled: {reason}; no rolls, events, save data, or signposts will be created. " +
                    $"Network details: {details}.");
        }

        // Diagnostics are a startup snapshot; skip the closure and dispatch when they are off.
        private void LogDebug(string message, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0)
        {
            if (!Shared.DebugLogHelper.DiagnosticsEnabled) return;
            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(
                () => Shared.DebugLogHelper.LogDebugLimited(log, callerFile + ":" + callerLine, message));
        }
        private void LogInfo(string message, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0)
        {
            if (!Shared.DebugLogHelper.DiagnosticsEnabled) return;
            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(
                () => Shared.DebugLogHelper.LogDebugLimited(log, callerFile + ":" + callerLine, message));
        }
        private void LogWarning(string message, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0) =>
            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(
                () => Shared.DebugLogHelper.LogWarningLimited(log, callerFile + ":" + callerLine, message));
        private void LogSupportInfo(string message) => Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(
            () => Shared.DebugLogHelper.LogInfo(log, message));
        private void LogError(string message, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0) =>
            Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(
                () => Shared.DebugLogHelper.LogErrorLimited(log, callerFile + ":" + callerLine, message));

        private readonly struct QueuedInitializationAck
        {
            public QueuedInitializationAck(
                RandomEventsInitializationAckPacket packet,
                ulong? senderSteamId)
            {
                Packet = packet;
                SenderSteamId = senderSteamId;
            }

            public RandomEventsInitializationAckPacket Packet { get; }
            public ulong? SenderSteamId { get; }
        }


        private readonly struct BanditUnitReference
        {
            public BanditUnitReference(int unitId, uint globalId)
            {
                UnitId = unitId;
                GlobalId = globalId;
            }

            public int UnitId { get; }
            public uint GlobalId { get; }
        }

        private readonly struct PendingBanditGroup
        {
            public PendingBanditGroup(
                int ownerPlayerId,
                int team,
                int[] participantPlayerIds,
                int targetPlayerId,
                BanditUnitReference[] units,
                BanditMoveTarget target,
                int executeAtMapTick)
            {
                OwnerPlayerId = ownerPlayerId;
                Team = team;
                ParticipantPlayerIds = participantPlayerIds;
                TargetPlayerId = targetPlayerId;
                Units = units;
                Target = target;
                ExecuteAtMapTick = executeAtMapTick;
            }

            public int OwnerPlayerId { get; }
            public int Team { get; }
            public int[] ParticipantPlayerIds { get; }
            public int TargetPlayerId { get; }
            public BanditUnitReference[] Units { get; }
            public BanditMoveTarget Target { get; }
            public int ExecuteAtMapTick { get; }
        }

        private readonly struct BanditMoveTarget
        {
            public BanditMoveTarget(
                int buildingId,
                uint buildingGlobalId,
                int tileX,
                int tileY)
            {
                BuildingId = buildingId;
                BuildingGlobalId = buildingGlobalId;
                TileX = tileX;
                TileY = tileY;
            }

            public int BuildingId { get; }
            public uint BuildingGlobalId { get; }
            public bool IsFortification => BuildingId == 0 && BuildingGlobalId == 0;
            public int TileX { get; }
            public int TileY { get; }
        }

        private readonly struct RabbitFarm
        {
            public RabbitFarm(int buildingId, eStructs buildingType, int tileX, int tileY)
            {
                BuildingId = buildingId;
                BuildingType = buildingType;
                TileX = tileX;
                TileY = tileY;
            }

            public int BuildingId { get; }
            public eStructs BuildingType { get; }
            public int TileX { get; }
            public int TileY { get; }
        }

        private readonly struct RabbitSpawnTile
        {
            public RabbitSpawnTile(int x, int y, int height, int distanceSquared)
            {
                X = x;
                Y = y;
                Height = height;
                DistanceSquared = distanceSquared;
            }

            public int X { get; }
            public int Y { get; }
            public int Height { get; }
            public int DistanceSquared { get; }
        }
    }
}
