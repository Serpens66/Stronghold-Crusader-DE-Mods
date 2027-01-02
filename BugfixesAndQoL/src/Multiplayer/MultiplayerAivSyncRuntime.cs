using APIShared.GameModes;
using APIShared.Lobby;
using APIShared.Networking;
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using Noesis;
using R3;
using SHCDESE.API;
using Steamworks;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace BugfixesAndQoL
{
    internal sealed class MultiplayerAivSyncRuntime : INotifyPropertyChanged
    {
        private delegate void HostStartGameDelegate(Platform_Multiplayer self);
        private delegate void StartGameDelegate(
            Platform_Multiplayer self,
            EngineInterface.MultiplayerSetupData setup,
            FileHeader map,
            int coopTrailId,
            int coopMissionId);
        private delegate EngineInterface.LoadMapReturnData LoadMultiplayerMapDelegate(
            string mapName,
            bool multiplayerSave);

        private const int TimeoutSeconds = 60;
        private const string ChannelId = "multiplayer-aiv-sync";
        private readonly ManualLogSource log;
        private readonly BugfixesAndQoLViewModel settings;
        private readonly Dictionary<ulong, byte[]> incomingChunks = new Dictionary<ulong, byte[]>();
        private readonly HashSet<ulong> expectedAcks = new HashSet<ulong>();
        private readonly HashSet<ulong> receivedAcks = new HashSet<ulong>();
        private readonly List<Platform_Multiplayer.MPLobbyMember> transferPeers =
            new List<Platform_Multiplayer.MPLobbyMember>();
        private StableMessageChannel<MultiplayerAivSyncPacket> channel;
        private Hook hostStartHook;
        private Hook startGameHook;
        private Hook loadMapHook;
        private HostStartGameDelegate hostStartTrampoline;
        private StartGameDelegate startGameTrampoline;
        private LoadMultiplayerMapDelegate loadMapTrampoline;
        private MultiplayerAivManifest confirmedManifest;
        private MultiplayerAivManifest activeStartManifest;
        private readonly MultiplayerAivMissionManifest missionManifest = new MultiplayerAivMissionManifest();
        private ulong loadingManifestLobby;
        private byte[] loadingManifestPayload;
        private MultiplayerAivManifest pendingClientManifest;
        private MultiplayerAivSyncPacket incomingBegin;
        private MultiplayerAivSyncPacket pendingClientBegin;
        private CSteamID pendingClientOwner;
        private int generation;
        private long transferStartedTimestamp;
        private long clientTransferStartedTimestamp;
        private string sourceFingerprint = string.Empty;
        private string rosterFingerprint = string.Empty;
        private string activeManifestHash = string.Empty;
        private ulong extendedTransferLobbyId;
        private string syncStatusText = string.Empty;
        private bool transferInProgress;
        private bool continuingHostStart;
        private Platform_Multiplayer.MPLobby confirmedHostLobby;
        private MultiplayerAivManifest pendingHostManifest;
        private bool initialized;
        private Platform_Multiplayer.MPLobby statusLobby;
        private string statusFailure;
        private int failureTrail;
        private int failureMission;
        private readonly HashSet<ulong> failurePeers = new HashSet<ulong>();

        public MultiplayerAivSyncRuntime(ManualLogSource log, BugfixesAndQoLViewModel settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public string SyncStatusText
        {
            get => syncStatusText;
            private set
            {
                if (string.Equals(syncStatusText, value, StringComparison.Ordinal))
                    return;
                syncStatusText = value ?? string.Empty;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SyncStatusText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SyncStatusVisibility)));
            }
        }

        public Visibility SyncStatusVisibility =>
            string.IsNullOrEmpty(SyncStatusText) ? Visibility.Collapsed : Visibility.Visible;

        internal bool IsLaunchPending(Platform_Multiplayer.MPLobby lobby) =>
            transferInProgress && ReferenceEquals(lobby, statusLobby);

        internal void RetireLaunchFailure(Platform_Multiplayer.MPLobby lobby)
        {
            if (statusFailure != null && ReferenceEquals(lobby, statusLobby) && ClearLaunchStatus())
                LobbyLaunchStatus.RequestRefresh();
        }

        public void Initialize()
        {
            if (initialized)
                return;

            if (!LobbyLaunchStatus.TryRegisterProvider(BugfixesAndQoLPlugin.PluginGuid, ChannelId,
                ProvideLaunchStatus, out string diagnostic))
                Shared.DebugLogHelper.LogError(log, "Could not register AIV launch status: " + diagnostic);

            Shared.MissionEvents.Loading.Subscribe(OnMissionLoading);
            Shared.MissionEvents.Started.Subscribe(notification => missionManifest.RecordStart(notification.Context.SessionId));
            Shared.MissionEvents.Ended.Subscribe(OnMissionEnded);
            channel = APIShared.ApiShared.ForMod(BugfixesAndQoLPlugin.PluginGuid).Network
                .RegisterStableMessage<MultiplayerAivSyncPacket>(ChannelId, MultiplayerAivSyncProtocol.ProtocolVersion,
                    message =>
                    {
                        if (initialized) ProcessPacket(message.Packet, message.SenderSteamId);
                    },
                    new MessageChannelOptions<MultiplayerAivSyncPacket>
                    { MaximumBodyBytes = MultiplayerAivSyncProtocol.MaximumPacketBodyBytes });

            Hook installedHostStart = null;
            Hook installedStartGame = null;
            Hook installedLoadMap = null;
            try
            {
                MethodInfo hostStart = FindMethod(
                    typeof(Platform_Multiplayer),
                    "HostStartGame",
                    Type.EmptyTypes);
                MethodInfo startGame = FindMethod(
                    typeof(Platform_Multiplayer),
                    "StartGame",
                    typeof(EngineInterface.MultiplayerSetupData),
                    typeof(FileHeader),
                    typeof(int),
                    typeof(int));
                MethodInfo loadMap = FindMethod(
                    typeof(EngineInterface),
                    "loadMultiplayerMap",
                    typeof(string),
                    typeof(bool));

                installedHostStart = new Hook(hostStart, (HostStartGameDelegate)HostStartGameHook);
                hostStartTrampoline = installedHostStart.GenerateTrampoline<HostStartGameDelegate>();
                installedStartGame = new Hook(startGame, (StartGameDelegate)StartGameHook);
                startGameTrampoline = installedStartGame.GenerateTrampoline<StartGameDelegate>();
                installedLoadMap = new Hook(loadMap, (LoadMultiplayerMapDelegate)LoadMultiplayerMapHook);
                loadMapTrampoline = installedLoadMap.GenerateTrampoline<LoadMultiplayerMapDelegate>();
                APIShared.Events.LobbyHooks.RegisterUpdate(BugfixesAndQoLPlugin.PluginGuid,
                    "aiv-sync", FrontendUpdateHook, 100);
                hostStartHook = installedHostStart;
                startGameHook = installedStartGame;
                loadMapHook = installedLoadMap;
                initialized = true;
                // Coop start previews ask whether the host start transfers the complete candidate lists.
                CoopCustomLordSelectionFeature.HostStartSynchronizesCandidates =
                    platform => IsFeatureActive() && IsEligibleLobby(platform);
            }
            catch
            {
                installedLoadMap?.Dispose();
                installedStartGame?.Dispose();
                installedHostStart?.Dispose();
                throw;
            }

            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebug(
                    log,
                    $"Bugfixes and QoL multiplayer AIV sync initialized: channel={ChannelId}, " +
                    $"protocol={MultiplayerAivSyncProtocol.ProtocolVersion}.");
        }

        private void HostStartGameHook(Platform_Multiplayer self)
        {
            if (continuingHostStart || transferInProgress) return;
            // HostStartGame only publishes GO. The frontend calls StartGame asynchronously.
            // Never replace an approved manifest during that handoff.
            if (confirmedHostLobby != null && ReferenceEquals(confirmedHostLobby, self?.activeLobby) &&
                confirmedManifest != null && self.activeLobby.isHost &&
                self.activeLobby.startGame?.StartsWith("GO!", StringComparison.Ordinal) == true) return;
            if (ClearLaunchStatus()) LobbyLaunchStatus.RequestRefresh();
            FRONT_Multiplayer selectionFrontend = MainViewModel.viewModelLoaded
                ? MainViewModel.Instance?.FRONTMultiplayer : null;
            if (self?.activeLobby?.isHost == true &&
                !AiSelectionSafety.TryPrepareLobby(selectionFrontend, log, settings, "host start")) return;
            if (IsFeatureActive() && FRONT_Multiplayer.coopGame && FRONT_Multiplayer.customCoopGame &&
                self?.activeLobby?.isHost == true)
            {
                try
                {
                    FRONT_Multiplayer frontend = MainViewModel.viewModelLoaded
                        ? MainViewModel.Instance?.FRONTMultiplayer : null;
                    ValidateCustomCoopLobby(self.activeLobby, frontend, true);
                }
                catch (Exception ex)
                {
                    FailTransfer("BugfixesAndQoL.AivSyncFailed", ex.GetBaseException().Message);
                    return;
                }
            }
            if (!IsFeatureActive() || !IsEligibleLobby(self))
            {
                hostStartTrampoline(self);
                return;
            }
            try
            {
                FRONT_Multiplayer frontend = MainViewModel.viewModelLoaded
                    ? MainViewModel.Instance?.FRONTMultiplayer
                    : null;
                MultiplayerAivManifest manifest = BuildHostManifest(self, frontend);
                if (!MultiplayerAivSyncPolicy.RequiresTransfer(
                        manifest.Slots.Count > 0,
                        manifest.LobbyId,
                        extendedTransferLobbyId))
                {
                    // A fresh Vanilla-sized selection needs no custom traffic or import context.
                    ClearHostTransfer();
                    confirmedManifest = null;
                    extendedTransferLobbyId = 0UL;
                    SyncStatusText = string.Empty;
                    hostStartTrampoline(self);
                    return;
                }

                if (manifest.Slots.Count > 0)
                    extendedTransferLobbyId = manifest.LobbyId;
                BeginHostTransfer(self, frontend, manifest);
            }
            catch (Exception ex)
            {
                FailTransfer("BugfixesAndQoL.AivSyncFailed", ex.GetBaseException().Message);
            }
        }

        private void BeginHostTransfer(
            Platform_Multiplayer platform,
            FRONT_Multiplayer frontend,
            MultiplayerAivManifest manifest)
        {
            byte[] encoded = MultiplayerAivSyncProtocol.Encode(manifest);
            string hash = MultiplayerAivSyncProtocol.ToHex(MultiplayerAivSyncProtocol.HashBytes(encoded));
            string roster = BuildRosterFingerprint(platform.activeLobby);
            string selection = BuildSelectionFingerprint(frontend, platform.activeLobby);
            // APIShared can still be preparing the map, or have rejected it. Let its own
            // coordinator handle an identical retry without sending a second AIV Begin.
            if (MultiplayerAivSyncPolicy.CanReuseHostApproval(
                ReferenceEquals(confirmedHostLobby, platform.activeLobby) && confirmedManifest != null &&
                    StillJoined(platform.activeLobby),
                activeManifestHash, hash, rosterFingerprint, roster, sourceFingerprint, selection))
            {
                continuingHostStart = true;
                try { hostStartTrampoline(platform); }
                finally { continuingHostStart = false; }
                return;
            }
            confirmedHostLobby = null;
            confirmedManifest = null;
            byte[] compressed = MultiplayerAivSyncProtocol.Compress(encoded);
            List<byte[]> chunks = MultiplayerAivSyncProtocol.Split(compressed);
            activeManifestHash = hash;

            generation = generation == int.MaxValue ? 1 : generation + 1;
            pendingHostManifest = MultiplayerAivSyncProtocol.Decode(encoded);
            expectedAcks.Clear();
            receivedAcks.Clear();
            transferPeers.Clear();
            foreach (var member in GetHumanPeers(platform.activeLobby))
            {
                transferPeers.Add(member);
                expectedAcks.Add(member.id.m_SteamID);
            }
            transferStartedTimestamp = Stopwatch.GetTimestamp();
            rosterFingerprint = roster;
            sourceFingerprint = selection;
            transferInProgress = expectedAcks.Count > 0;
            if (transferInProgress)
            {
                statusLobby = platform.activeLobby;
                statusFailure = null;
                Shared.DebugLogHelper.LogInfo(log, "AIV_LAUNCH_WAITING " + DescribeLaunchStatus());
                LobbyLaunchStatus.RequestRefresh();
            }

            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/MultiplayerAivSyncRuntime/BeginHostTransfer", $"Bugfixes and QoL AIV sync generation prepared: generation={generation}, lobby={manifest.LobbyId}, " +
                    $"slots={manifest.Slots.Count}, rawBytes={encoded.Length}, compressedBytes={compressed.Length}, " +
                    $"chunks={chunks.Count}, peers={expectedAcks.Count}, hash={hash}, candidates={DescribeManifest(manifest)}.");

            if (!transferInProgress)
            {
                ContinueVanillaStart(platform);
                return;
            }

            SyncStatusText = SerpLocalization.Get(
                "BugfixesAndQoL.AivSyncProgress",
                "Received", 0,
                "Total", expectedAcks.Count);
            var begin = new MultiplayerAivSyncPacket
            {
                ProtocolVersion = MultiplayerAivSyncProtocol.ProtocolVersion,
                Kind = (int)MultiplayerAivSyncPacketKind.Begin,
                LobbyId = manifest.LobbyId,
                Generation = generation,
                VanillaChecksum = manifest.VanillaChecksum,
                ManifestHash = hash,
                UncompressedLength = encoded.Length,
                CompressedLength = compressed.Length,
                ChunkCount = chunks.Count
            };

            foreach (ulong peer in expectedAcks.ToArray())
            {
                SendReliable(new CSteamID(peer), begin);
                for (int index = 0; index < chunks.Count; index++)
                {
                    SendReliable(new CSteamID(peer), new MultiplayerAivSyncPacket
                    {
                        ProtocolVersion = begin.ProtocolVersion,
                        Kind = (int)MultiplayerAivSyncPacketKind.Chunk,
                        LobbyId = begin.LobbyId,
                        Generation = begin.Generation,
                        ManifestHash = hash,
                        ChunkIndex = index,
                        ChunkCount = chunks.Count,
                        DataBase64 = Convert.ToBase64String(chunks[index])
                    });
                }
            }
        }

        private void ProcessPacket(MultiplayerAivSyncPacket packet, ulong sender)
        {
            if (packet == null || packet.ProtocolVersion != MultiplayerAivSyncProtocol.ProtocolVersion)
                return;
            Platform_Multiplayer platform = Platform_Multiplayer.Instance;
            Platform_Multiplayer.MPLobby lobby = platform?.activeLobby;
            if (lobby == null || packet.LobbyId != lobby.id.m_SteamID)
                return;

            MultiplayerAivSyncPacketKind kind = (MultiplayerAivSyncPacketKind)packet.Kind;
            if (kind == MultiplayerAivSyncPacketKind.Ack || kind == MultiplayerAivSyncPacketKind.Reject)
            {
                try
                {
                    HandleHostResponse(platform, packet, sender, kind);
                }
                catch (Exception ex)
                {
                    FailTransfer("BugfixesAndQoL.AivSyncFailed", ex.GetBaseException().Message);
                }
                return;
            }

            CSteamID owner = SteamMatchmaking.GetLobbyOwner(lobby.id);
            if (!MultiplayerAivSyncPolicy.CanAcceptHostPacket(
                    lobby.isHost,
                    sender,
                    owner.m_SteamID))
                return;

            try
            {
                if (kind == MultiplayerAivSyncPacketKind.Begin)
                    AcceptBegin(packet);
                else if (kind == MultiplayerAivSyncPacketKind.Chunk)
                    AcceptChunk(platform, packet, owner);
            }
            catch (Exception ex)
            {
                Reject(owner, packet, ex.GetBaseException().Message);
                incomingBegin = null;
                incomingChunks.Clear();
                ClearPendingClientManifest(clearConfirmed: true);
                SyncStatusText = SerpLocalization.Get(
                    "BugfixesAndQoL.AivSyncFailed",
                    "Reason", ex.GetBaseException().Message);
            }
        }

        private void AcceptBegin(MultiplayerAivSyncPacket packet)
        {
            if (packet.Generation <= 0 || packet.UncompressedLength <= 0 ||
                packet.UncompressedLength > MultiplayerAivSyncProtocol.MaximumUncompressedBytes ||
                packet.CompressedLength <= 0 ||
                packet.CompressedLength > MultiplayerAivSyncProtocol.MaximumCompressedBytes ||
                packet.ChunkCount <= 0 ||
                packet.ChunkCount > (MultiplayerAivSyncProtocol.MaximumCompressedBytes +
                    MultiplayerAivSyncProtocol.MaximumChunkBytes - 1) /
                    MultiplayerAivSyncProtocol.MaximumChunkBytes ||
                packet.ChunkCount != (packet.CompressedLength +
                    MultiplayerAivSyncProtocol.MaximumChunkBytes - 1) /
                    MultiplayerAivSyncProtocol.MaximumChunkBytes ||
                string.IsNullOrEmpty(packet.ManifestHash) || packet.ManifestHash.Length != 64 ||
                MultiplayerAivSyncProtocol.FromHex(packet.ManifestHash).Length != 32 ||
                string.IsNullOrEmpty(packet.VanillaChecksum) || packet.VanillaChecksum.Length > 256)
            {
                throw new InvalidOperationException("Invalid AIV transfer header.");
            }
            incomingBegin = packet;
            incomingChunks.Clear();
            confirmedManifest = null;
            ClearPendingClientManifest(clearConfirmed: false);
            clientTransferStartedTimestamp = Stopwatch.GetTimestamp();
            SyncStatusText = SerpLocalization.Get("BugfixesAndQoL.AivSyncReceiving");
        }

        private void AcceptChunk(
            Platform_Multiplayer platform,
            MultiplayerAivSyncPacket packet,
            CSteamID owner)
        {
            if (incomingBegin == null || packet.Generation != incomingBegin.Generation ||
                !string.Equals(packet.ManifestHash, incomingBegin.ManifestHash, StringComparison.Ordinal) ||
                packet.ChunkCount != incomingBegin.ChunkCount ||
                packet.ChunkIndex < 0 || packet.ChunkIndex >= packet.ChunkCount)
                throw new InvalidOperationException("AIV chunk does not match the active transfer.");

            int maximumBase64Length = ((MultiplayerAivSyncProtocol.MaximumChunkBytes + 2) / 3) * 4;
            if (string.IsNullOrEmpty(packet.DataBase64) || packet.DataBase64.Length > maximumBase64Length)
                throw new InvalidOperationException("AIV chunk encoding exceeds the size limit.");
            byte[] data = Convert.FromBase64String(packet.DataBase64);
            if (data.Length > MultiplayerAivSyncProtocol.MaximumChunkBytes)
                throw new InvalidOperationException("AIV chunk exceeds the size limit.");
            ulong key = ((ulong)(uint)packet.Generation << 32) | (uint)packet.ChunkIndex;
            incomingChunks[key] = data;
            if (incomingChunks.Count != incomingBegin.ChunkCount)
                return;

            var compressed = new byte[incomingBegin.CompressedLength];
            int offset = 0;
            for (int index = 0; index < incomingBegin.ChunkCount; index++)
            {
                ulong chunkKey = ((ulong)(uint)incomingBegin.Generation << 32) | (uint)index;
                if (!incomingChunks.TryGetValue(chunkKey, out byte[] chunk) || offset + chunk.Length > compressed.Length)
                    throw new InvalidOperationException("AIV transfer is incomplete or oversized.");
                Buffer.BlockCopy(chunk, 0, compressed, offset, chunk.Length);
                offset += chunk.Length;
            }
            if (offset != compressed.Length)
                throw new InvalidOperationException("Compressed AIV transfer length mismatch.");

            byte[] encoded = MultiplayerAivSyncProtocol.Decompress(compressed, incomingBegin.UncompressedLength);
            string actualHash = MultiplayerAivSyncProtocol.ToHex(MultiplayerAivSyncProtocol.HashBytes(encoded));
            if (!string.Equals(actualHash, incomingBegin.ManifestHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("AIV manifest hash mismatch.");
            MultiplayerAivManifest manifest = MultiplayerAivSyncProtocol.Decode(encoded);
            if (!string.Equals(
                    manifest.VanillaChecksum,
                    incomingBegin.VanillaChecksum,
                    StringComparison.Ordinal))
                throw new InvalidOperationException("AIV manifest and transfer checksum differ.");
            pendingClientManifest = manifest;
            pendingClientBegin = incomingBegin;
            pendingClientOwner = owner;
            incomingBegin = null;
            incomingChunks.Clear();
            TryConfirmPendingClientManifest(platform);
        }

        private void TryConfirmPendingClientManifest(Platform_Multiplayer platform)
        {
            if (pendingClientManifest == null || pendingClientBegin == null)
                return;
            Platform_Multiplayer.MPLobby lobby = platform?.activeLobby;
            CSteamID currentOwner = lobby == null ? new CSteamID(0UL) : SteamMatchmaking.GetLobbyOwner(lobby.id);
            if (lobby == null || lobby.isHost ||
                pendingClientManifest.LobbyId != lobby.id.m_SteamID || currentOwner != pendingClientOwner)
            {
                ClearPendingClientManifest(clearConfirmed: true);
                return;
            }

            if (!IsFeatureActive())
            {
                if (Stopwatch.GetTimestamp() - clientTransferStartedTimestamp >
                    TimeoutSeconds * Stopwatch.Frequency)
                    throw new TimeoutException("Host AIV synchronization settings did not converge before timeout.");
                return;
            }

            if (!MultiplayerAivSyncPolicy.IsVanillaChecksumReady(
                    pendingClientManifest.VanillaChecksum,
                    lobby.AIVDataChecksum()))
            {
                if (Stopwatch.GetTimestamp() - clientTransferStartedTimestamp >
                    TimeoutSeconds * Stopwatch.Frequency)
                    throw new TimeoutException("Vanilla AIV lobby data did not converge before timeout.");
                return;
            }

            ValidateManifestAgainstLobby(platform, pendingClientManifest);
            confirmedManifest = pendingClientManifest;
            SendReliable(
                pendingClientOwner,
                CreateResponse(MultiplayerAivSyncPacketKind.Ack, pendingClientBegin, string.Empty));
            SyncStatusText = SerpLocalization.Get("BugfixesAndQoL.AivSyncReady");
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/MultiplayerAivSyncRuntime/TryConfirmPendingClientManifest", $"Bugfixes and QoL AIV sync accepted: generation={pendingClientBegin.Generation}, " +
                    $"lobby={pendingClientBegin.LobbyId}, slots={confirmedManifest.Slots.Count}, " +
                    $"hash={pendingClientBegin.ManifestHash}, candidates={DescribeManifest(confirmedManifest)}.");
            ClearPendingClientManifest(clearConfirmed: false);
        }

        private void HandleHostResponse(
            Platform_Multiplayer platform,
            MultiplayerAivSyncPacket packet,
            ulong sender,
            MultiplayerAivSyncPacketKind kind)
        {
            if (!MultiplayerAivSyncPolicy.IsCurrentResponse(
                    platform.activeLobby.isHost,
                    transferInProgress,
                    expectedAcks.Contains(sender),
                    packet.Generation,
                    generation,
                    packet.ManifestHash,
                    activeManifestHash,
                    rosterFingerprint,
                    BuildRosterFingerprint(platform.activeLobby)))
                return;
            if (kind == MultiplayerAivSyncPacketKind.Reject)
            {
                string reason = string.IsNullOrEmpty(packet.Message) || packet.Message.Length > 512
                    ? "Client rejected AIV data."
                    : packet.Message;
                FailTransfer("BugfixesAndQoL.AivSyncFailed", reason);
                return;
            }
            if (!receivedAcks.Add(sender)) return;
            Shared.DebugLogHelper.LogInfo(log, $"AIV_LAUNCH_ACK peer={sender} {DescribeLaunchStatus()}");
            SyncStatusText = SerpLocalization.Get(
                "BugfixesAndQoL.AivSyncProgress",
                "Received", receivedAcks.Count,
                "Total", expectedAcks.Count);
            if (receivedAcks.SetEquals(expectedAcks))
                ContinueVanillaStart(platform);
        }

        private void ContinueVanillaStart(Platform_Multiplayer platform)
        {
            ValidateManifestAgainstLobby(platform, pendingHostManifest);
            FRONT_Multiplayer frontend = MainViewModel.viewModelLoaded
                ? MainViewModel.Instance?.FRONTMultiplayer
                : null;
            if (!StillJoined(platform.activeLobby) ||
                !string.Equals(rosterFingerprint, BuildRosterFingerprint(platform.activeLobby), StringComparison.Ordinal) ||
                !string.Equals(sourceFingerprint, BuildSelectionFingerprint(frontend, platform.activeLobby), StringComparison.Ordinal))
                throw new InvalidOperationException("AIV selection or lobby roster changed during synchronization.");
            MultiplayerAivManifest currentManifest = BuildHostManifest(platform, frontend);
            string currentManifestHash = MultiplayerAivSyncProtocol.ToHex(
                MultiplayerAivSyncProtocol.HashBytes(MultiplayerAivSyncProtocol.Encode(currentManifest)));
            if (!string.Equals(activeManifestHash, currentManifestHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("AIV binary data changed during synchronization.");

            continuingHostStart = true;
            transferInProgress = false;
            confirmedManifest = pendingHostManifest;
            pendingHostManifest = null;
            confirmedHostLobby = platform.activeLobby;
            try
            {
                SyncStatusText = SerpLocalization.Get("BugfixesAndQoL.AivSyncReady");
                FRONT_Multiplayer selectionFrontend = MainViewModel.viewModelLoaded
                    ? MainViewModel.Instance?.FRONTMultiplayer : null;
                if (!AiSelectionSafety.TryPrepareLobby(selectionFrontend, log, settings,
                    "synchronized host start", allowRepair: false))
                {
                    FailTransfer("BugfixesAndQoL.AivSyncFailed", "The AI lobby selection no longer passed the start check.");
                    return;
                }
                hostStartTrampoline(platform);
                if (statusLobby != null)
                    Shared.DebugLogHelper.LogInfo(log, "AIV_LAUNCH_CONTINUED " + DescribeLaunchStatus());
            }
            finally
            {
                continuingHostStart = false;
                if (statusFailure == null && ClearLaunchStatus()) LobbyLaunchStatus.RequestRefresh();
            }
        }

        private void StartGameHook(
            Platform_Multiplayer self,
            EngineInterface.MultiplayerSetupData setup,
            FileHeader map,
            int coopTrailId,
            int coopMissionId)
        {
            // False until our own preparation is done: a later failure comes from the rest of the start chain.
            bool prepared = false;
            try
            {
                if (IsFeatureActive() && coopTrailId > 0 && self?.activeLobby?.gameTypeCoop == "1")
                    ValidateCustomCoopLobby(self?.activeLobby, null, false);
                MultiplayerAivManifest manifest = ResolveManifestForStart(coopTrailId, out byte[] restartPayload);
                if (manifest?.Slots.Count > 0)
                {
                    // Imports use decoded buffers. Keep the approved bytes independent of native consumers.
                    loadingManifestLobby = manifest.LobbyId;
                    loadingManifestPayload = restartPayload ?? MultiplayerAivSyncProtocol.Encode(manifest);
                }
                int preparedSlots = CoopCustomLordSelectionFeature.BeginCoopStart(
                    self?.activeLobby, coopTrailId, manifest);
                // Coop extra candidates belong to the APIShared import plans, which import every candidate
                // once at the AI upload. Only other starts import them right before the map load.
                activeStartManifest = coopTrailId > 0 ? null : manifest;
                if (coopTrailId > 0)
                    {
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                            Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/MultiplayerAivSyncRuntime/StartGameHook.coop-trail-aiv-start", $"Coop Trail AIV start plans prepared: trail={coopTrailId}, mission={coopMissionId}, " +
                        $"plannedSlots={preparedSlots}, extraCandidateSlots={manifest?.Slots.Count ?? 0}.");
                    }
                prepared = true;
                startGameTrampoline(self, setup, map, coopTrailId, coopMissionId);
            }
            catch (Exception ex)
            {
                // The start chain may refuse a start on purpose (e.g. APIShared's start validation) and
                // reports that itself; only a failure of our own preparation is an AIV error.
                if (!prepared)
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/MultiplayerAivSyncRuntime/StartGameHook.could-not-prepare-multiplayer", "Bugfixes and QoL could not prepare multiplayer AIVs: " + ex);
                throw;
            }
            finally
            {
                ClearHostTransfer();
                CoopCustomLordSelectionFeature.EndCoopStart();
                activeStartManifest = null;
                loadingManifestPayload = null;
                loadingManifestLobby = 0;
                confirmedManifest = null;
                incomingBegin = null;
                incomingChunks.Clear();
                ClearPendingClientManifest(clearConfirmed: false);
                extendedTransferLobbyId = 0UL;
                SyncStatusText = string.Empty;
                if (ClearLaunchStatus()) LobbyLaunchStatus.RequestRefresh();
            }
        }

        private void OnMissionLoading(APIShared.MissionLifecycleNotification notification)
        {
            var context = notification.Context;
            if (notification.Phase == APIShared.MissionInitializationPhase.BeforeLoad &&
                context.Mode.IsRealMultiplayer && !context.IsSave && !context.IsEditor)
                missionManifest.RecordLoad(context.SessionId, loadingManifestLobby, loadingManifestPayload);
        }

        private void OnMissionEnded(APIShared.MissionLifecycleNotification notification)
        {
            var replacement = notification.ReplacementContext;
            long session = notification.Context.SessionId;
            missionManifest.RecordEnd(session, replacement?.RestartedFromSessionId == session &&
                replacement.Mode.IsRealMultiplayer && !replacement.IsSave ? replacement.SessionId : (long?)null);
        }

        private MultiplayerAivManifest ResolveManifestForStart(int coopTrailId, out byte[] restartPayload)
        {
            Platform_Multiplayer.MPLobby lobby = Platform_Multiplayer.Instance?.activeLobby;
            ulong lobbyId = lobby?.id.m_SteamID ?? 0UL;
            bool hasFreshManifest = MultiplayerAivSyncPolicy.CanUseConfirmedManifest(
                IsFeatureActive(), coopTrailId, FRONT_Multiplayer.customCoopGame, confirmedManifest != null,
                lobbyId, confirmedManifest?.LobbyId ?? 0UL);
            byte[] retained = missionManifest.TakeReplacement(lobbyId, APIShared.MissionRestart.IsInProgress);
            restartPayload = hasFreshManifest ? null : retained;
            if (hasFreshManifest)
            {
                ValidateManifestAgainstLobby(Platform_Multiplayer.Instance, confirmedManifest);
                return confirmedManifest;
            }
            if (restartPayload != null)
            {
                if (!IsFeatureActive())
                    throw new InvalidOperationException("Synchronized AIV support changed before the multiplayer restart.");
                var manifest = MultiplayerAivSyncProtocol.Decode(restartPayload);
                ValidateManifestAgainstLobby(Platform_Multiplayer.Instance, manifest);
                return manifest;
            }
            // Never let a confirmation from an older lobby affect a later Vanilla start.
            confirmedManifest = null;
            return null;
        }

        private static void ValidateCustomCoopLobby(
            Platform_Multiplayer.MPLobby lobby,
            FRONT_Multiplayer frontend,
            bool compareHostCandidates)
        {
            if (lobby == null || (compareHostCandidates && frontend?.AIVs == null))
                throw new InvalidOperationException("Custom Coop Trail AIV lobby data is unavailable.");
            foreach (Platform_Multiplayer.MPLobbyMember member in lobby.members)
            {
                if (member == null || !member.SkirmishMember || member.SkirmishHumanMember)
                    continue;
                int playerId = lobby.getThisPlayerFromSteamID(member.GetSteamID());
                if (playerId < 2 || playerId > 8)
                    throw new InvalidOperationException("Custom Coop Trail has an invalid AI player slot.");
                string encoded = GetVanillaAivData(lobby, playerId);
                var transmitted = new FRONT_Multiplayer.MPAIVInfo();
                transmitted.decode(encoded ?? string.Empty);
                if (transmitted.lordType != member.GetLordType())
                    throw new InvalidOperationException($"Custom Coop Trail Lord data for player {playerId} is incomplete.");
                // The AIC and the castle source are independent: a standard Lord may combine a custom AIC
                // with standard, community or historical castles.
                string invalid = Shared.CoopAiSelectionRules.Classify(transmitted.lordType,
                    transmitted.builtInLord, transmitted.lordConfig != null, transmitted.lordName,
                    transmitted.builtIn, transmitted.community, transmitted.historical,
                    transmitted.aivs?.Count ?? 0, out Shared.CoopAiCastleKind castle, out _);
                if (invalid != null)
                    throw new InvalidOperationException($"Custom Coop Trail Lord data for player {playerId} {invalid}.");
                if (castle == Shared.CoopAiCastleKind.Explicit &&
                    (transmitted.aivs.Count != 1 || transmitted.aivs[0]?.data == null ||
                     transmitted.aivs[0].data.Length == 0))
                    throw new InvalidOperationException($"Custom Coop Trail AIV for player {playerId} is missing or invalid.");
                if (!compareHostCandidates)
                    continue;
                FRONT_Multiplayer.MPAIVInfo local = frontend.AIVs[playerId - 1];
                if (local == null || local.lordType != transmitted.lordType ||
                    local.builtInLord != transmitted.builtInLord)
                    throw new InvalidOperationException($"Custom Coop Trail Lord selection for player {playerId} changed.");
                if (castle == Shared.CoopAiCastleKind.Explicit &&
                    (local.aivs == null || local.aivs.Count == 0))
                    throw new InvalidOperationException($"Custom Coop Trail AIV selection for player {playerId} is missing.");
                if (castle == Shared.CoopAiCastleKind.Explicit && local.aivs.Count > 0 && !local.builtIn &&
                    !local.community && !local.historical)
                {
                    if (local.aivs.Count > MultiplayerAivSyncProtocol.MaximumCandidatesPerLord ||
                        local.aivs[0]?.data == null ||
                        transmitted.aivs.Count != 1 ||
                        local.aivs[0].checksum != transmitted.aivs[0].checksum ||
                        !MultiplayerAivSyncProtocol.FixedEquals(
                            MultiplayerAivSyncProtocol.HashData(local.aivs[0].data),
                            MultiplayerAivSyncProtocol.HashData(transmitted.aivs[0].data)))
                        throw new InvalidOperationException($"Custom Coop Trail AIV selection for player {playerId} changed.");
                    for (int index = 0; index < local.aivs.Count; index++)
                        if (local.aivs[index]?.data == null || local.aivs[index].data.Length == 0)
                            throw new InvalidOperationException($"Custom Coop Trail AIV candidate {index} for player {playerId} is invalid.");
                }
            }
        }

        private EngineInterface.LoadMapReturnData LoadMultiplayerMapHook(string mapName, bool multiplayerSave)
        {
            if (!multiplayerSave && activeStartManifest != null)
            {
                ValidateManifestAgainstLobby(Platform_Multiplayer.Instance, activeStartManifest);
                GameAIVManagerAPI aivManager = GameAIVManagerAPI.Instance;
                foreach (MultiplayerAivSlot slot in activeStartManifest.Slots)
                {
                    for (int candidateId = 1; candidateId < slot.Candidates.Count; candidateId++)
                    {
                        if (!aivManager.ImportAIV(
                                slot.PlayerId - 1,
                                candidateId,
                                slot.Candidates[candidateId].Data,
                                true))
                        {
                            throw new InvalidOperationException(
                                $"The Script Extender rejected a synchronized AIV import; " +
                                $"playerId={slot.PlayerId}, candidateId={candidateId}, " +
                                $"rawShorts={slot.Candidates[candidateId].Data?.Length ?? 0}.");
                        }
                    }
                }
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/MultiplayerAivSyncRuntime/LoadMultiplayerMapHook", $"Bugfixes and QoL imported synchronized extra AIV candidates immediately before map load: " +
                        $"lobby={activeStartManifest.LobbyId}, slots={activeStartManifest.Slots.Count}, " +
                        $"candidates={DescribeManifest(activeStartManifest)}.");
            }
            return loadMapTrampoline(mapName, multiplayerSave);
        }

        private void FrontendUpdateHook(Action<FRONT_Multiplayer> updateTrampoline, FRONT_Multiplayer self)
        {
            updateTrampoline(self);
            if (pendingClientManifest != null)
            {
                try
                {
                    TryConfirmPendingClientManifest(Platform_Multiplayer.Instance);
                }
                catch (Exception ex)
                {
                    Reject(pendingClientOwner, pendingClientBegin, ex.GetBaseException().Message);
                    ClearPendingClientManifest(clearConfirmed: true);
                    SyncStatusText = SerpLocalization.Get(
                        "BugfixesAndQoL.AivSyncFailed",
                        "Reason", ex.GetBaseException().Message);
                }
            }
            if (!transferInProgress)
            {
                if (statusFailure != null && !IsCurrentLaunchFailure(self?.currentLobby) && ClearLaunchStatus())
                    LobbyLaunchStatus.RequestRefresh();
                return;
            }
            try
            {
                Platform_Multiplayer platform = Platform_Multiplayer.Instance;
                bool timedOut = Stopwatch.GetTimestamp() - transferStartedTimestamp >
                    TimeoutSeconds * Stopwatch.Frequency;
                if (platform?.activeLobby == null || !StillJoined(platform.activeLobby) ||
                    MultiplayerAivSyncPolicy.HasContextChanged(
                        rosterFingerprint,
                        BuildRosterFingerprint(platform.activeLobby),
                        sourceFingerprint,
                        BuildSelectionFingerprint(self, platform.activeLobby)) ||
                    timedOut)
                {
                    FailTransfer(
                        "BugfixesAndQoL.AivSyncFailed",
                        timedOut
                            ? SerpLocalization.Get("BugfixesAndQoL.AivSyncTimeout")
                            : SerpLocalization.Get("BugfixesAndQoL.AivSyncChanged"));
                }
            }
            catch (Exception ex)
            {
                FailTransfer("BugfixesAndQoL.AivSyncFailed", ex.GetBaseException().Message);
            }
        }

        private MultiplayerAivManifest BuildHostManifest(
            Platform_Multiplayer platform,
            FRONT_Multiplayer frontend)
        {
            if (platform?.activeLobby == null || frontend?.AIVs == null)
                throw new InvalidOperationException("The multiplayer lobby AIV state is unavailable.");
            var manifest = new MultiplayerAivManifest
            {
                LobbyId = platform.activeLobby.id.m_SteamID,
                VanillaChecksum = platform.activeLobby.AIVDataChecksum()
            };
            foreach (Platform_Multiplayer.MPLobbyMember member in platform.activeLobby.members)
            {
                if (member == null || !member.SkirmishMember || member.SkirmishHumanMember)
                    continue;
                int playerId = platform.activeLobby.getThisPlayerFromSteamID(member.GetSteamID());
                if (playerId < 1 || playerId > frontend.AIVs.Length)
                    throw new InvalidOperationException($"Invalid AI player ID {playerId}.");
                FRONT_Multiplayer.MPAIVInfo info = frontend.AIVs[playerId - 1];
                if (info == null || info.builtIn || info.community || info.historical ||
                    info.aivs == null || info.aivs.Count <= 1)
                    continue;
                if (info.aivs.Count > MultiplayerAivSyncProtocol.MaximumCandidatesPerLord)
                    throw new InvalidOperationException($"Player {playerId} has more than 50 AIV candidates.");
                var slot = new MultiplayerAivSlot { PlayerId = playerId };
                foreach (CustomisationFileManager.CustomAIV aiv in info.aivs)
                {
                    if (aiv?.data == null)
                        throw new InvalidOperationException($"Player {playerId} has an invalid AIV candidate.");
                    slot.Candidates.Add(new MultiplayerAivCandidate
                    {
                        Checksum = aiv.checksum,
                        Data = (short[])aiv.data.Clone()
                    });
                }
                manifest.Slots.Add(slot);
            }
            manifest.Slots.Sort((left, right) => left.PlayerId.CompareTo(right.PlayerId));
            return manifest;
        }

        private static void ValidateManifestAgainstLobby(
            Platform_Multiplayer platform,
            MultiplayerAivManifest manifest)
        {
            Platform_Multiplayer.MPLobby lobby = platform?.activeLobby;
            if (manifest == null || lobby == null || manifest.LobbyId != lobby.id.m_SteamID ||
                !string.Equals(manifest.VanillaChecksum, lobby.AIVDataChecksum(), StringComparison.Ordinal))
                throw new InvalidOperationException("AIV manifest no longer matches the Vanilla lobby checksum.");
            foreach (MultiplayerAivSlot slot in manifest.Slots)
            {
                string encoded = GetVanillaAivData(lobby, slot.PlayerId);
                var vanilla = new FRONT_Multiplayer.MPAIVInfo();
                vanilla.decode(encoded ?? string.Empty);
                if (vanilla.aivs == null || vanilla.aivs.Count != 1 || slot.Candidates.Count < 1 ||
                    vanilla.aivs[0].checksum != slot.Candidates[0].Checksum ||
                    !MultiplayerAivSyncProtocol.FixedEquals(
                        MultiplayerAivSyncProtocol.HashData(vanilla.aivs[0].data),
                        MultiplayerAivSyncProtocol.HashData(slot.Candidates[0].Data)))
                    throw new InvalidOperationException($"Vanilla candidate 0 mismatch for player {slot.PlayerId}.");
            }
        }

        private void SendReliable(CSteamID target, MultiplayerAivSyncPacket packet)
        {
            NetworkSendResult result = channel.SendToSteamPeer(packet, target.m_SteamID);
            if (!result.Submitted)
                throw new InvalidOperationException($"Steam AIV transfer to {target.m_SteamID} failed: {result.Reason}");
        }

        private void Reject(CSteamID owner, MultiplayerAivSyncPacket source, string reason)
        {
            try
            {
                string safeReason = reason ?? string.Empty;
                if (safeReason.Length > 512)
                    safeReason = safeReason.Substring(0, 512);
                SendReliable(owner, CreateResponse(MultiplayerAivSyncPacketKind.Reject, source, safeReason));
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/MultiplayerAivSyncRuntime/Reject", $"Bugfixes and QoL could not reject invalid AIV data: {ex}");
            }
        }

        private static MultiplayerAivSyncPacket CreateResponse(
            MultiplayerAivSyncPacketKind kind,
            MultiplayerAivSyncPacket source,
            string message) =>
            new MultiplayerAivSyncPacket
            {
                ProtocolVersion = MultiplayerAivSyncProtocol.ProtocolVersion,
                Kind = (int)kind,
                LobbyId = source.LobbyId,
                Generation = source.Generation,
                ManifestHash = source.ManifestHash,
                Message = message ?? string.Empty
            };

        private bool IsFeatureActive() =>
            settings.EnableMod && settings.EnableCustomLordListEnhancements;

        private static bool IsEligibleLobby(Platform_Multiplayer platform) =>
            platform?.activeLobby != null &&
            platform.activeLobby.isHost &&
            !FRONT_Multiplayer.skirmishGame &&
            (APIShared.GameModes.GameModeHelper.IsRealMultiplayer() ||
             (FRONT_Multiplayer.coopGame &&
              platform.activeLobby.id.m_SteamID != 0 &&
              GetHumanPeers(platform.activeLobby).Any()));

        // The regular roster fingerprint detects added or removed IDs. Vanilla keeps
        // each member object across refreshes but replaces it on a same-ID rejoin.
        private bool StillJoined(Platform_Multiplayer.MPLobby lobby)
        {
            foreach (var peer in transferPeers)
                if (!lobby.members.Contains(peer)) return false;
            return true;
        }

        private static IEnumerable<Platform_Multiplayer.MPLobbyMember> GetHumanPeers(Platform_Multiplayer.MPLobby lobby)
        {
            CSteamID local = SteamUser.GetSteamID();
            foreach (Platform_Multiplayer.MPLobbyMember member in lobby.members)
            {
                if (member == null || member.dummyToBeKicked ||
                    (member.SkirmishMember && !member.SkirmishHumanMember) || member.id == local)
                    continue;
                yield return member;
            }
        }

        private static string BuildRosterFingerprint(Platform_Multiplayer.MPLobby lobby) =>
            lobby == null
                ? string.Empty
                : string.Join(",", GetHumanPeers(lobby).Select(member => member.id.m_SteamID).OrderBy(id => id));

        private static string BuildSelectionFingerprint(
            FRONT_Multiplayer frontend,
            Platform_Multiplayer.MPLobby lobby)
        {
            if (frontend?.AIVs == null || lobby == null)
                return string.Empty;
            var parts = new List<string> { lobby.id.m_SteamID.ToString(), lobby.AIVDataChecksum() };
            foreach (Platform_Multiplayer.MPLobbyMember member in lobby.members)
            {
                if (member == null || !member.SkirmishMember || member.SkirmishHumanMember)
                    continue;
                int playerId = lobby.getThisPlayerFromSteamID(member.GetSteamID());
                if (playerId < 1 || playerId > frontend.AIVs.Length)
                    continue;
                FRONT_Multiplayer.MPAIVInfo info = frontend.AIVs[playerId - 1];
                parts.Add(playerId + ":" + string.Join(",", info?.aivs?.Select(aiv => aiv?.checksum ?? 0UL) ?? Enumerable.Empty<ulong>()));
            }
            return string.Join("|", parts);
        }

        internal static string GetVanillaAivData(Platform_Multiplayer.MPLobby lobby, int playerId)
        {
            switch (playerId)
            {
                case 2: return lobby.AIVDataPlayer2;
                case 3: return lobby.AIVDataPlayer3;
                case 4: return lobby.AIVDataPlayer4;
                case 5: return lobby.AIVDataPlayer5;
                case 6: return lobby.AIVDataPlayer6;
                case 7: return lobby.AIVDataPlayer7;
                case 8: return lobby.AIVDataPlayer8;
                default: throw new InvalidOperationException($"Player {playerId} has no Vanilla AIV data slot.");
            }
        }

        private static string DescribeManifest(MultiplayerAivManifest manifest) =>
            string.Join(";", manifest.Slots.Select(slot =>
                "p" + slot.PlayerId + "=[" + string.Join(",", slot.Candidates.Select((candidate, id) =>
                    id + ":" + candidate.Checksum + ":" +
                    MultiplayerAivSyncProtocol.ToHex(
                        candidate.DataHash ?? MultiplayerAivSyncProtocol.HashData(candidate.Data)))) + "]"));

        private void FailTransfer(string localeKey, string reason)
        {
            if (statusLobby == null)
            {
                var lobby = Platform_Multiplayer.Instance?.activeLobby;
                if (lobby?.isHost == true) statusLobby = lobby;
            }
            string detail = DescribeLaunchStatus() + " reason=" + (reason ?? string.Empty);
            if (ReferenceEquals(statusLobby, Platform_Multiplayer.Instance?.activeLobby) && statusLobby?.isHost == true)
            {
                failureTrail = statusLobby.coopTrailID;
                failureMission = statusLobby.coopSelectedMission;
                failurePeers.Clear();
                if (statusLobby.members != null)
                    foreach (var member in statusLobby.members)
                        if (IsStatusHuman(member)) failurePeers.Add(member.id.m_SteamID);
                statusFailure = detail;
                LobbyLaunchStatus.RequestRefresh();
            }
            else if (ClearLaunchStatus()) LobbyLaunchStatus.RequestRefresh();
            ClearHostTransfer();
            confirmedManifest = null;
            SyncStatusText = SerpLocalization.Get(localeKey, "Reason", reason ?? string.Empty);
            Shared.DebugLogHelper.LogError(log, "AIV_LAUNCH_FAILED " + detail);
        }

        private void ClearHostTransfer()
        {
            transferInProgress = false;
            pendingHostManifest = null;
            confirmedHostLobby = null;
            transferPeers.Clear();
            expectedAcks.Clear();
            receivedAcks.Clear();
            activeManifestHash = string.Empty;
        }

        private IEnumerable<LobbyLaunchStatusItem> ProvideLaunchStatus(LobbyLaunchStatusQuery query)
        {
            if (statusLobby == null || !query.IsHost || query.LobbyId != statusLobby.id.m_SteamID ||
                !ReferenceEquals(query.Lobby?.currentLobby, statusLobby)) yield break;
            if (transferInProgress)
                yield return new LobbyLaunchStatusItem(SerpLocalization.Get("BugfixesAndQoL.AivSyncLobbyWaiting"),
                    LobbyLaunchStatusKind.Loading, DescribeLaunchStatus());
            else if (statusFailure != null && IsCurrentLaunchFailure(query.Lobby.currentLobby))
                yield return new LobbyLaunchStatusItem(SerpLocalization.Get("BugfixesAndQoL.AivSyncLobbyBlocked"),
                    LobbyLaunchStatusKind.Blocking, statusFailure);
        }

        private bool IsCurrentLaunchFailure(Platform_Multiplayer.MPLobby lobby)
        {
            if (lobby == null || !ReferenceEquals(lobby, statusLobby) || !lobby.isHost ||
                lobby.coopTrailID != failureTrail || lobby.coopSelectedMission != failureMission || lobby.members == null)
                return false;
            int peerCount = 0;
            foreach (var member in lobby.members)
            {
                if (!IsStatusHuman(member)) continue;
                if (!failurePeers.Contains(member.id.m_SteamID)) return false;
                peerCount++;
            }
            return peerCount == failurePeers.Count;
        }

        private static bool IsStatusHuman(Platform_Multiplayer.MPLobbyMember member) =>
            member != null && !member.dummyToBeKicked && (!member.SkirmishMember || member.SkirmishHumanMember);

        private string DescribeLaunchStatus() => $"lobby={statusLobby?.id.m_SteamID ?? 0} generation={generation} " +
            $"expected={string.Join(",", expectedAcks.OrderBy(id => id))} received={string.Join(",", receivedAcks.OrderBy(id => id))}";

        private bool ClearLaunchStatus()
        {
            if (statusLobby == null) return false;
            statusLobby = null;
            statusFailure = null;
            failurePeers.Clear();
            return true;
        }

        private void ClearPendingClientManifest(bool clearConfirmed)
        {
            pendingClientManifest = null;
            pendingClientBegin = null;
            pendingClientOwner = new CSteamID(0UL);
            if (clearConfirmed)
                confirmedManifest = null;
        }

        private static MethodInfo FindMethod(Type type, string name, params Type[] parameters) =>
            type.GetMethod(
                name,
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                parameters,
                null) ?? throw new MissingMethodException(type.FullName, name);
    }
}
