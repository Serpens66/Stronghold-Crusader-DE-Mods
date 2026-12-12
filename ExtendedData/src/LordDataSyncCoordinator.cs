using APIShared.GameModes;
using APIShared.ModSettings;
using APIShared;
using BepInEx.Logging;
using CrusaderDE;
using R3;
using Shared;
using SHCDESE.API;
using SHCDESE.API.Components.Archive;
using SHCDESE.API.Components.ModManager;
using SHCDESE.API.Components.SaveData;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ExtendedData
{
    internal sealed partial class LordDataSyncCoordinator : IDisposable
    {
        internal const string SaveIdentifier = "ExtendedData-LordData";
        internal const string SaveEntry = "_SE_ModData_" + SaveIdentifier + ".msgpack";
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private readonly ManualLogSource log;
        private readonly ExtendedDataSettingsViewModel settings;
        private ExtendedDataFeatureActivation activation;
        private bool sessionStarted;
        private readonly FixesLordPreferencesBridge fixes = new FixesLordPreferencesBridge();
        private readonly HashSet<string> reportedFixesMigrations = new HashSet<string>(StringComparer.Ordinal);

        private LordDataSnapshot CompleteFixesSources(LordDataSnapshot snapshot, Func<LordDataSlot, int> resolveBase = null)
        {
            LordDataSnapshot completed = fixes.CompleteSources(snapshot, resolveBase);
            if (!ReferenceEquals(completed, snapshot) && reportedFixesMigrations.Add(snapshot.Digest))
                Shared.DebugLogHelper.LogInfo(log, "Legacy Lord data had no complete Fixes inheritance history; " +
                    "missing sources were captured from current host values; saved preferences retained. oldDigest=" +
                    snapshot.Digest + ",newDigest=" + completed.Digest);
            return completed;
        }

        private LordDataSnapshot AcknowledgedTrailSources(LordDataSnapshot trail)
        {
            if (active == null || settings.LordDataStatus != "READY|" + active.Digest)
                throw new InvalidDataException("Trail Fixes sources have not been acknowledged from the host.");
            if (!HasVerifiedSnapshot(out string reason)) throw new InvalidDataException(reason);
            var slots = trail.Slots.Select(slot =>
            {
                LordDataSlot host = active.GetSlot(slot.PlayerId);
                if (host == null || host.LordType != slot.LordType || host.ConfigChecksum != slot.ConfigChecksum ||
                    !string.Equals(host.ConfigName, slot.ConfigName, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(FixesLordPreferencesBridge.Identity(host), FixesLordPreferencesBridge.Identity(slot),
                        StringComparison.OrdinalIgnoreCase) ||
                    fixes.Normalize(host.FixesJson) != fixes.Normalize(slot.FixesJson) ||
                    trail.FixesInstalled && host.FixesSources == null)
                    throw new InvalidDataException("Acknowledged Trail Lord sources do not match player " + slot.PlayerId + ".");
                return new LordDataSlot { PlayerId = slot.PlayerId, LordType = slot.LordType, LordName = slot.LordName,
                    ConfigName = slot.ConfigName, ConfigChecksum = slot.ConfigChecksum, ModLordJson = slot.ModLordJson, Presentation = slot.Presentation,
                    FixesJson = slot.FixesJson, FixesSources = host.FixesSources };
            });
            return LordDataSnapshot.CreateTrail(trail.SessionId, trail.FixesInstalled, slots);
        }
        private readonly List<IDisposable> subscriptions = new List<IDisposable>();
        private LordDataSnapshot active;
        private LordDataSnapshot pendingTrail;
        private bool trailApplied;
        private LordPackageManifest trailSaveManifest;
        private readonly Dictionary<int, TrailLordSlot> pendingTrailRequirements = new Dictionary<int, TrailLordSlot>();
        private Dictionary<int, string> pendingTrailMediaNames = new Dictionary<int, string>();
        private HashSet<int> embeddedTrailSlots = new HashSet<int>();
        private bool trailSelectionActive;
        private LordPackageManifest packageManifest;
        private readonly Dictionary<int, string> localLordPaths = new Dictionary<int, string>();
        private bool activeFromSave;
        private ulong? lobbyId;
        private string error = string.Empty;
        private bool hostPreferencesUnavailable;
        private bool saveRegistered;
        private string lastMapTransitionDiagnostic;
        private readonly Dictionary<int, string> lastPackageAvailabilityDiagnostics =
            new Dictionary<int, string>();
        private int[] lobbyHumanSlots = Array.Empty<int>();
        private int lobbyLocalPlayerId;

        internal LordDataSyncCoordinator(ManualLogSource log, ExtendedDataSettingsViewModel settings)
        {
            this.log = log;
            this.settings = settings;
            activation = settings.FeatureActivation;
        }

        internal void SetActivation(ExtendedDataFeatureActivation value)
        {
            bool changed = activation.LordDataIntegration != value.LordDataIntegration;
            activation = value;
            if (!changed) return;
            // A committed save/session still owns its values and serialization until it ends.
            if (sessionStarted || activeFromSave) return;
            ExtendedDataModDataApi.SetSelectedLordIntegrationEnabled(value.LordDataIntegration);
            if (!value.LordDataIntegration)
            {
                ClearIntegrationState();
                return;
            }
            OnLobbyOpened(ExtendedDataRuntime.GetExistingMainViewModel()?.FRONTMultiplayer);
        }

        // Also runs at mission end when the integration was disabled during that session.
        private void ClearIntegrationState()
        {
            RefreshPresentation(null);
            fixes.Restore();
            active = null;
            pendingTrail = null;
            trailSaveManifest = null;
            pendingTrailRequirements.Clear();
            packageManifest = null;
            pendingTrailMediaNames.Clear();
            localLordPaths.Clear();
            ExtendedDataModDataApi.SetNetworkSnapshot(null, false);
            settings.LordDataStatus = "NONE";
            settings.LordPackageStatus = string.Empty;
            if (GameNetworkAPI.IsLocalHost())
            {
                settings.LordDataSnapshot = string.Empty;
                settings.LordPackageManifest = string.Empty;
            }
        }

        internal void Initialize()
        {
            ExtendedDataModDataApi.SetSelectedLordIntegrationEnabled(activation.LordDataIntegration);
            InitializeSavePreparation();

            InitializePresentation();
            settings.LordDataSnapshotChanged += OnSnapshotChanged;
            settings.LordPackageManifestChanged += OnPackageManifestChanged;
            settings.LordDataLobbyChanged += OnLobbyChanged;
            settings.LordDataRemoteStatusChanged += OnRemoteStatusChanged;
            settings.LordDataSnapshotMutationRejected += OnSnapshotMutationRejected;
            settings.LordDataLocalStatusChanged += OnLocalStatusChanged;
            saveRegistered = ModSaveDataAPI.Instance.RegisterModDataHandler(
                SaveIdentifier, SaveSnapshot, LoadSnapshot);
            if (!saveRegistered)
                throw new InvalidOperationException("Lord-data save identifier is already registered.");
            subscriptions.Add(MissionEvents.Initialization.Subscribe(notification =>
            {
                if (notification.Context.IsSave) TransferSavePreparationToMission(notification.Context.SessionId);
                DiagSaveInitialization(notification);
                if (!activation.LordDataIntegration && !activeFromSave) return;
                ExtendedDataModDataApi.SetSelectedLordIntegrationEnabled(true);
                if (notification.Context.IsSave && localPresentationSave?.Ownership.InitializingSession == notification.Context.SessionId)
                {
                    if (notification.Phase == MissionInitializationPhase.BeforeLoad)
                    {
                        // Retire the lobby overlay even if the empty network snapshot has not
                        // arrived. The local archive supplies presentation only.
                        fixes.Restore();
                        active = LordDataSnapshot.Create(packageManifest.SessionId, fixes.Installed, Array.Empty<LordDataSlot>());
                        localLordPaths.Clear();
                        ExtendedDataModDataApi.SetNetworkSnapshot(active, true);
                        RefreshPresentation(localPresentationSave.KeepPresentation ? localPresentationSave.Author : null);
                    }
                    return;
                }
                if (notification.Context.IsSave && activeFromSave && packageManifest?.UseLocalValues == true)
                {
                    fixes.Restore();
                    SetLocalPackageStatus(packageManifest);
                    return;
                }
                if (notification.Context.IsSave && activeFromSave && active != null)
                {
                    RefreshPresentation(active);
                    fixes.Apply(active);
                    VerifyEffectiveFixes(active, "save-initialization", false);
                    ExtendedDataModDataApi.SetNetworkSnapshot(active, true);
                    DiagMapApplied(active);
                    return;
                }
                if (pendingTrail != null)
                {
                    if (!trailApplied && notification.Context.Mode.IsRealMultiplayer &&
                        pendingTrail.FixesInstalled && pendingTrail.Slots.Count > 0)
                        pendingTrail = AcknowledgedTrailSources(pendingTrail);
                    if (!trailApplied && packageManifest != null)
                        trailSaveManifest = LordPackageManifest.Create(pendingTrail.SessionId, false,
                            packageManifest.Slots.Where(slot => pendingTrail.GetSlot(slot.PlayerId) != null));
                    fixes.Restore();
                    active = null;
                    packageManifest = null;
                    localLordPaths.Clear();
                    fixes.Apply(pendingTrail);
                    VerifyEffectiveFixes(pendingTrail, "trail-initialization", true);
                    ExtendedDataModDataApi.SetNetworkSnapshot(pendingTrail, true);
                    DiagMapApplied(pendingTrail);
                    trailApplied = true;
                    Shared.DevDiag.Log(() => "Trail Lord values applied at mission initialization: " +
                        pendingTrail.Digest);
                    return;
                }
                if (notification.Context.Mode.IsRealMultiplayer || active != null || packageManifest != null)
                    LogMapTransition(notification.Context.Mode.IsRealMultiplayer);
                if (!notification.Context.Mode.IsRealMultiplayer)
                {
                    if (!legacyPresentationActive) RefreshPresentation(null);
                    fixes.Restore();
                    active = null;
                    packageManifest = null;
                    localLordPaths.Clear();
                    ExtendedDataModDataApi.SetNetworkSnapshot(null, false);
                    Shared.DevDiag.Log(() => "Lord-data session cleared for single-player map initialization.");
                    return;
                }
                if (packageManifest?.UseLocalValues == true)
                {
                    fixes.Restore();
                    if (packageManifest.Slots.All(slot => localLordPaths.ContainsKey(slot.PlayerId)))
                        ExtendedDataModDataApi.SetVerifiedLocalLords(localLordPaths);
                    else
                        ExtendedDataModDataApi.SetNetworkSnapshot(null, true);
                    return;
                }
                if (active == null)
                    return;
                if (notification.Context.Mode.IsRealMultiplayer)
                {
                    try
                    {
                        RefreshPresentation(active);
                        fixes.Apply(active);
                        VerifyEffectiveFixes(active, "map-initialization", true);
                    }
                    catch (Exception exception)
                    {
                        Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/Initialize", "Lord-data map initialization failed: stage=fixes-apply," +
                            "digest=" + active.Digest + ",error=" + exception);
                        throw;
                    }
                    ExtendedDataModDataApi.SetNetworkSnapshot(active, true);
                    DiagMapApplied(active);
                }
            }));
            subscriptions.Add(MissionEvents.Started.Subscribe(notification =>
            {
                if (notification.Context.IsSave) CommitSavePreparationToMission(notification.Context.SessionId);
                sessionStarted = true;
                if (notification.Context.IsSave && !notification.Context.Mode.IsRealMultiplayer) RestoreLegacySavedPresentation();
                if (!activation.LordDataIntegration || notification.Context.Mode.IsRealMultiplayer || trailApplied || activeFromSave)
                    return;
                bool customGame = notification.Context.Mode.Kind == GameModeKind.CustomGame ||
                    notification.Context.Mode.IsSingleplayerSkirmish;
                bool selectedTrail = notification.Context.Mode.Kind == GameModeKind.CustomTrail ||
                    notification.Context.Mode.Kind == GameModeKind.CoopTrail ||
                    (notification.Context.Mode.IsSingleplayerTrail &&
                     notification.Context.Mode.LaunchVariant != GameModeLaunchVariant.Standard);
                PublishSinglePlayerLordSelection(customGame, selectedTrail);
            }));
            subscriptions.Add(MissionEvents.Ended.Subscribe(notification =>
            {
                sessionStarted = false;
                RefreshPresentation(null);
                activeFromSave = false;
                localPresentationSave = null;
                ExtendedDataModDataApi.SetSelectedLordIntegrationEnabled(activation.LordDataIntegration);
                bool hadLordSession = active != null || lobbyId.HasValue;
                fixes.Restore();
                ExtendedDataModDataApi.SetNetworkSnapshot(null, false);
                if (trailApplied)
                {
                    pendingTrail = null;
                    trailSaveManifest = null;
                    pendingTrailRequirements.Clear();
                    pendingTrailMediaNames.Clear();
                    trailApplied = false;
                    SetEmbeddedTrailSlots(null);
                }
                lastMapTransitionDiagnostic = null;
                DiagMapEnded();
                if (hadLordSession)
                    Shared.DevDiag.Log(() => "Lord-data map ended; session Fixes preferences restored.");
                // SetActivation deferred the cleanup while this session owned its values.
                if (!activation.LordDataIntegration)
                    ClearIntegrationState();
                RetireFailedSaveMission(notification.Context.SessionId);
            }));
        }

        private void PublishSinglePlayerLordSelection(bool selectedRosterRequired,
            bool selectedTrail)
        {
            if (!activation.LordDataIntegration) return;

            var selected = ExtendedDataRuntime.GetExistingMainViewModel()?
                .HUDIngameMenu?.restartSkirmishMapInfo?.aivs;
            var paths = new Dictionary<int, string>();
            var unresolved = new HashSet<int>();
            if ((selectedRosterRequired && selected == null) ||
                ((selectedRosterRequired || selectedTrail) && selected != null && selected.Length != 8))
            {
                for (int playerId = 1; playerId <= 8; playerId++)
                    unresolved.Add(playerId);
            }
            else if ((selectedRosterRequired || selectedTrail) && selected != null)
            {
                for (int index = 0; index < 8; index++)
                {
                    FRONT_Multiplayer.MPAIVInfo info = selected[index];
                    if (info == null)
                    {
                        unresolved.Add(index + 1);
                        continue;
                    }
                    if (info.builtInLord)
                        continue;
                    int playerId = index + 1;
                    if (TryResolveSelectedLocalLord(info, out string path))
                        paths[playerId] = path;
                    else
                        unresolved.Add(playerId);
                }
            }
            ExtendedDataModDataApi.SetSinglePlayerLords(paths, unresolved);
            Shared.DevDiag.Log(() => "Single-player Lord selection published: " +
                "selected=" + (selected == null ? "unavailable" : selected.Length.ToString()) +
                ",required=" + selectedRosterRequired + ",trail=" + selectedTrail +
                ",custom=" + paths.Count +
                ",unresolved=" + unresolved.Count + ".");
        }

        private static bool TryResolveSelectedLocalLord(FRONT_Multiplayer.MPAIVInfo info,
            out string path)
        {
            path = null;
            CustomisationFileManager.CustomLordConfig selected = info.lordConfig;
            if (selected == null || string.IsNullOrWhiteSpace(selected.name))
                return false;
            try
            {
                var candidates = new List<CustomisationFileManager.CustomLordConfig>();
                foreach (int lordType in new[] { info.lordType, -1 }.Distinct())
                {
                    var list = CustomisationFileManager.Instance.getLordLordList(lordType,
                        info.lordName ?? string.Empty);
                    if (list != null)
                        candidates.AddRange(list);
                }
                string[] matches = candidates.Where(config => config != null &&
                    string.Equals(config.name, selected.name, StringComparison.OrdinalIgnoreCase) &&
                    config.checksum == selected.checksum &&
                    !string.IsNullOrWhiteSpace(config.path))
                    .Select(config => Path.GetFullPath(Path.Combine(config.path,
                        config.name + ".lordjson")))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(File.Exists).ToArray();
                if (matches.Length != 1)
                    return false;
                path = matches[0];
                return true;
            }
            catch
            {
                return false;
            }
        }

        internal void SetEmbeddedTrailSlots(IEnumerable<int> playerIds)
        {
            trailSelectionActive = playerIds != null;
            embeddedTrailSlots = new HashSet<int>(playerIds ?? Enumerable.Empty<int>());
        }

        internal bool IsManifestReplacementSlot(int playerId) =>
            packageManifest?.Slots.Any(slot => slot.PlayerId == playerId && !slot.EmbeddedTrail) == true;

        internal string PreparedTrailMediaAlias(TrailLordRequirements requirements, int playerId)
        {
            return requirements != null && pendingTrail?.SessionId == "trail:" + requirements.MissionDigest &&
                pendingTrailMediaNames.TryGetValue(playerId, out string name) ? name : null;
        }

        // selectionPending: the lobby's Lord selection does not match the mission yet (for example while a client
        // still holds the host's data for the previous mission); no local content problem.
        internal bool CanSatisfyTrail(TrailLordRequirements requirements,
            IReadOnlyDictionary<int, FRONT_Multiplayer.MPAIVInfo> infos, out string reason, out bool selectionPending)
            => TryInspectTrail(requirements, infos, out _, out reason, out selectionPending);

        internal bool PrepareTrail(TrailLordRequirements requirements,
            IReadOnlyDictionary<int, FRONT_Multiplayer.MPAIVInfo> infos,
            bool remapNow, out string reason, bool captureLocalReplacements = false)
        {
            RefreshPresentation(null);
            pendingTrail = null;
            trailSaveManifest = null;
            pendingTrailRequirements.Clear();
            pendingTrailMediaNames.Clear();
            trailApplied = false;
            if (requirements == null)
            {
                RefreshPresentation(null);
                reason = string.Empty;
                return true;
            }
            if (!activation.LordDataIntegration)
            {
                reason = SerpLocalization.Get("ExtendedData.LordIntegrationRequired");
                return false;
            }
            if (!TryInspectTrail(requirements, infos, out Dictionary<int, string> names, out reason, out _))
                return false;
            try
            {
                var slots = requirements.Slots.Where(slot => embeddedTrailSlots.Contains(slot.PlayerId))
                    .Select(slot => new LordDataSlot
                {
                    PlayerId = slot.PlayerId,
                    LordType = slot.LordType ?? infos[slot.PlayerId].lordConfig.lordType,
                    LordName = names.TryGetValue(slot.PlayerId, out string name) ? name : slot.LordName,
                    ConfigName = infos[slot.PlayerId].lordConfig.name,
                    ConfigChecksum = infos[slot.PlayerId].lordConfig.checksum.ToString(),
                    ModLordJson = slot.ModLordJson, Presentation = slot.Presentation,
                    FixesJson = slot.FixesJson,
                    FixesSources = fixes.RebindMapDefaultName(slot.FixesSources,
                        slot.LordType ?? infos[slot.PlayerId].lordConfig.lordType,
                        infos[slot.PlayerId].lordConfig.lordData.opponent_type, slot.LordName,
                        names.TryGetValue(slot.PlayerId, out string selectedName) ? selectedName : slot.LordName),
                }).ToList();
                // The ordinary multiplayer snapshot carries the host's values for replaced
                // Custom Lords. Trail values only belong to slots still using the embedded Lord.
                if (captureLocalReplacements)
                {
                    FRONT_Multiplayer lobby = ExtendedDataRuntime.GetExistingMainViewModel()?.FRONTMultiplayer;
                    foreach (KeyValuePair<int, FRONT_Multiplayer.MPAIVInfo> item in infos ??
                        new Dictionary<int, FRONT_Multiplayer.MPAIVInfo>())
                    {
                        if (embeddedTrailSlots.Contains(item.Key) ||
                            !IsActiveAiSlot(lobby, item.Key) || item.Value?.builtInLord != false)
                            continue;
                        slots.Add(CaptureSlot(item.Key, item.Value.lordName, item.Value.lordConfig));
                    }
                }
                else if (active != null && packageManifest != null &&
                    string.Equals(active.SessionId, packageManifest.SessionId, StringComparison.Ordinal))
                    slots.AddRange(active.Slots.Where(slot => !embeddedTrailSlots.Contains(slot.PlayerId) &&
                        infos != null && infos.TryGetValue(slot.PlayerId, out FRONT_Multiplayer.MPAIVInfo info) &&
                        info?.builtInLord == false &&
                        string.Equals(info.lordConfig?.checksum.ToString(), slot.ConfigChecksum,
                            StringComparison.Ordinal) &&
                        packageManifest.Slots.Any(item => item.PlayerId == slot.PlayerId &&
                            string.Equals(item.ConfigChecksum, slot.ConfigChecksum, StringComparison.Ordinal))));
                foreach (IGrouping<string, LordDataSlot> group in slots.GroupBy(
                    FixesLordPreferencesBridge.Identity, StringComparer.OrdinalIgnoreCase))
                    if (group.Select(slot => slot.FixesJson).Distinct(StringComparer.Ordinal).Skip(1).Any())
                        throw new InvalidDataException("The selected Lords share the name '" + group.Key +
                            "' but require different process-wide Fixes preferences.");
                pendingTrail = LordDataSnapshot.CreateTrail("trail:" + requirements.MissionDigest,
                    fixes.Installed, slots);
                // Only the local author or authenticated host prepares the authoritative Trail values.
                if (GameNetworkAPI.IsLocalHost())
                    pendingTrail = CompleteFixesSources(pendingTrail, slot => infos[slot.PlayerId].lordConfig.lordData.opponent_type);
                foreach (TrailLordSlot slot in requirements.Slots)
                    pendingTrailRequirements[slot.PlayerId] = slot;
                pendingTrailMediaNames = names;
                FRONT_Multiplayer currentLobby = ExtendedDataRuntime.GetExistingMainViewModel()?.FRONTMultiplayer;
                if (IsHostLobby(currentLobby) &&
                    (!RefreshPackageManifest(currentLobby, "trail-fixes") || !RefreshHost(currentLobby, "trail-fixes")))
                    throw new InvalidDataException("Could not publish authoritative Trail Fixes sources.");
                if (IsHostLobby(currentLobby) && !IsReadyToLaunch(currentLobby, out string readinessError))
                {
                    reason = readinessError;
                    return false; // Keep the published proposal while clients acknowledge it.
                }
                RefreshPresentation(pendingTrail);
                if (remapNow) RemapTrailMedia(infos);
                reason = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                pendingTrail = null;
                pendingTrailMediaNames.Clear();
                reason = exception.Message;
                return false;
            }
        }

        internal void RemapTrailMedia(IReadOnlyDictionary<int, FRONT_Multiplayer.MPAIVInfo> infos)
        {
            if (!activation.LordDataIntegration && !activeFromSave && !trailApplied) return;
            if (pendingTrail == null || infos == null) return;
            foreach (KeyValuePair<int, string> item in pendingTrailMediaNames)
                if (embeddedTrailSlots.Contains(item.Key) &&
                    pendingTrail.GetSlot(item.Key) != null &&
                    infos.TryGetValue(item.Key, out FRONT_Multiplayer.MPAIVInfo info) && info != null)
                    info.lordName = item.Value;
        }

        private bool TryInspectTrail(TrailLordRequirements requirements,
            IReadOnlyDictionary<int, FRONT_Multiplayer.MPAIVInfo> infos,
            out Dictionary<int, string> names, out string reason, out bool selectionPending)
        {
            names = new Dictionary<int, string>();
            reason = string.Empty;
            selectionPending = false;
            if (requirements == null) return true;
            try
            {
                foreach (TrailLordSlot slot in requirements.Slots.Where(item =>
                    embeddedTrailSlots.Contains(item.PlayerId)))
                {
                    if (infos == null || !infos.TryGetValue(slot.PlayerId, out FRONT_Multiplayer.MPAIVInfo info) ||
                        info?.lordConfig == null || info.builtInLord ||
                         string.IsNullOrWhiteSpace(info.lordConfig.name))
                        throw new TrailSelectionMismatchException("The selected Lord configuration is unavailable: " + slot.LordName);
                    // Recheck the full binding right before the snapshot is built: a later
                    // configuration change must not be relabelled with this slot's stored values.
                    if (!TrailLordSelectionPolicy.HasSameConfiguration(slot, info.lordConfig.lordType,
                            info.lordConfig.name, info.lordConfig.checksum.ToString()))
                        throw new TrailSelectionMismatchException("The selected configuration of " + slot.LordName +
                            " (player " + slot.PlayerId + ") changed; refresh the Lord selection before starting.");
                    fixes.ValidateSnapshotValue(slot.FixesJson);
                    fixes.NormalizeSources(slot.FixesSources);
                    if (!TrailLordPackageRuntime.TryResolve(slot, out string mediaName,
                        out _, out string error))
                        throw new InvalidDataException(error);
                    if (!string.IsNullOrWhiteSpace(mediaName))
                    {
                        names[slot.PlayerId] = mediaName;
                        Shared.DevDiag.Log(() => "Custom Trail Lord media provider for slot " +
                                slot.PlayerId + ": " + mediaName);
                    }
                    else if (!string.IsNullOrWhiteSpace(error))
                        // Embedded gameplay data remains usable; absent optional media is no mod failure.
                        Shared.DevDiag.Log(() => "Optional Custom Trail Lord media unavailable for slot " +
                            slot.PlayerId + ": " + error);
                }
                return true;
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                selectionPending = exception is TrailSelectionMismatchException;
                return false;
            }
        }

        // The lobby's Lord selection differs from the mission's embedded Lord (selection state, not local content).
        private sealed class TrailSelectionMismatchException : IOException
        {
            internal TrailSelectionMismatchException(string message) : base(message) { }
        }

        internal void OnLobbyOpened(FRONT_Multiplayer lobby)
            => OnLobbyOpened(lobby, "lobby-opened");

        private void OnLobbyOpened(FRONT_Multiplayer lobby, string source)
        {
            if (!activation.LordDataIntegration) return;
            if (IsHostLobby(lobby))
            {
                RefreshPackageManifest(lobby, source);
                if (!IsUsingLocalValues)
                    RefreshHost(lobby, source);
            }
            else if (lobby?.currentLobby != null && !lobby.currentLobby.isHost &&
                ActiveLobbyMatches(lobby) && ObservedLobbyMatches(lobby) &&
                !string.IsNullOrEmpty(settings.LordDataSnapshot))
            {
                Shared.DevDiag.Log(() => "Lord-data existing host setting observed on lobby open: source=" +
                        source + ",wire=" + LordDataSyncDiagnostics.DescribeJson(settings.LordDataSnapshot, false));
                OnSnapshotChanged(settings.LordDataSnapshot);
            }
            if (lobby?.currentLobby != null && !lobby.currentLobby.isHost &&
                ActiveLobbyMatches(lobby) && ObservedLobbyMatches(lobby) &&
                !string.IsNullOrEmpty(settings.LordPackageManifest))
                OnPackageManifestChanged(settings.LordPackageManifest);
            if (!IsHostLobby(lobby) &&
                (lobby?.currentLobby == null || lobby.currentLobby.isHost))
                LogHostGateSkip(lobby, source);
        }

        internal bool RefreshHost(FRONT_Multiplayer lobby, string source)
        {
            if (!activation.LordDataIntegration) return false;

            if (!IsHostLobby(lobby))
            {
                LogHostGateSkip(lobby, source);
                return false;
            }
            string stage = "capture";
            try
            {
                fixes.Restore();
                LordDataSnapshot next = CaptureLobby(lobby);
                DiagHostCapture(source, next, lobby);
                stage = "publish";
                Publish(next, source);
                hostPreferencesUnavailable = false;
                return true;
            }
            catch (Exception exception)
            {
                hostPreferencesUnavailable = exception.Message.StartsWith(
                    "Fixes did not load the available preferences", StringComparison.Ordinal);
                Invalidate(exception.Message);
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/RefreshHost", "Lord-data host capture failed: source=" + source +
                    ",lobby=" + lobbyId + ",stage=" + stage + ",error=" + exception);
                return false;
            }
        }

        internal bool RequiresLordSyncFromSelection(FRONT_Multiplayer lobby)
        {
            if (pendingTrail?.Slots.Any(slot => slot.FixesSources != null || slot.FixesJson != null || slot.ModLordJson != null) == true)
                return true;
            if (lobby?.AIVs == null)
                return false;
            for (int index = 0; index < Math.Min(8, lobby.AIVs.Length); index++)
            {
                if (embeddedTrailSlots.Contains(index + 1))
                    continue;
                if (!IsActiveAiSlot(lobby, index + 1))
                    continue;
                FRONT_Multiplayer.MPAIVInfo info = lobby.AIVs[index];
                if (info == null || info.builtInLord)
                    continue;
                var config = info.lordConfig;
                if (config == null || string.IsNullOrWhiteSpace(config.path) ||
                    string.IsNullOrWhiteSpace(config.name))
                    return true;
                try
                {
                    string lordName = TrailLordSourceSelector.ResolveLordName(info.lordName,
                        config.lordType, ConfigSettings.extendedLordPaths);
                    LordPackageFileState files = LordPackageFingerprint.Capture(config.path, config.name);
                    if (files.HasUnsupportedGameplayFiles ||
                        File.Exists(Path.Combine(config.path, config.name + ".modlord.json")) ||
                        fixes.Capture(lordName, config.lordType) != null ||
                        fixes.CaptureSources(lordName, config.lordType, config.lordData.opponent_type) != null ||
                        (fixes.Installed && File.Exists(Path.Combine(config.path,
                            "Override", "Fixes", "preferences.json"))))
                        return true;
                }
                catch (Exception exception)
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/RequiresLordSyncFromSelection", "Selected Lord data inspection failed: lord=" +
                        LordDataSyncDiagnostics.SafeLabel(info.lordName) + ",player=" + (index + 1) +
                        ",slotLordType=" + info.lordType + ",configType=" + config.lordType +
                        ",config=" + LordDataSyncDiagnostics.SafeLabel(config.name) + ",error=" + exception);
                    return true;
                }
            }
            return false;
        }

        internal bool NeedsLordStartGate => packageManifest?.Slots.Any(slot =>
            slot.NeedsSnapshot || slot.NeedsLocalFiles) == true;

        internal bool IsUsingLocalValues => packageManifest?.UseLocalValues == true;

        internal string CurrentBlockReason => string.IsNullOrWhiteSpace(error)
            ? "Selected Lord data has not been confirmed by every player." : error;

        internal bool RefreshPackageManifest(FRONT_Multiplayer lobby, string source)
        {
            if (!activation.LordDataIntegration) return false;

            if (!IsHostLobby(lobby))
                return false;
            try
            {
                if (!IsUsingLocalValues)
                    fixes.Restore();
                var slots = new List<LordPackageSlot>();
                if (lobby.AIVs == null)
                    throw new InvalidDataException("The selected Lord list is unavailable.");
                for (int index = 0; index < Math.Min(8, lobby.AIVs.Length); index++)
                {
                    if (embeddedTrailSlots.Contains(index + 1))
                        continue;
                    if (!IsActiveAiSlot(lobby, index + 1))
                        continue;
                    FRONT_Multiplayer.MPAIVInfo info = lobby.AIVs[index];
                    if (info == null || info.builtInLord)
                        continue;
                    var config = info.lordConfig;
                    if (config == null || string.IsNullOrWhiteSpace(config.path) ||
                        string.IsNullOrWhiteSpace(config.name))
                        throw new InvalidDataException("Selected Lord " + info.lordName + " has no host configuration.");
                    string lordName = TrailLordSourceSelector.ResolveLordName(info.lordName,
                        config.lordType, ConfigSettings.extendedLordPaths);
                    LordPackageFileState files = LordPackageFingerprint.Capture(config.path, config.name);
                    string fixesJson = null;
                    IReadOnlyList<FixesPreferenceSource> fixesSources = null;
                    bool fixesCaptureFailed = false;
                    try
                    {
                        // MPAIVInfo.lordType is the lobby slot's AI type; the Lord's own identity (Fixes key,
                        // snapshot slot, client lookup) is its configuration's type, as in CaptureSlot.
                        fixesJson = fixes.Capture(lordName, config.lordType);
                        fixesSources = fixes.CaptureSources(lordName, config.lordType, config.lordData.opponent_type);
                    }
                    catch (Exception exception)
                    {
                        fixesCaptureFailed = true;
                        Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/RefreshPackageManifest.effective-fixes-capture-failed", "Lord package effective Fixes capture failed: lord=" +
                            LordDataSyncDiagnostics.SafeLabel(info.lordName) + ",error=" + exception);
                    }
                    string sidecar = Path.Combine(config.path, config.name + ".modlord.json");
                    slots.Add(new LordPackageSlot
                    {
                        PlayerId = index + 1,
                        LordType = config.lordType,
                        LordName = lordName,
                        ConfigName = config.name,
                        ConfigChecksum = config.checksum.ToString(),
                        FileDigest = files.Digest,
                        NeedsLocalFiles = files.HasUnsupportedGameplayFiles,
                        NeedsSnapshot = File.Exists(sidecar) || fixesJson != null || fixesSources != null || fixesCaptureFailed ||
                            (fixes.Installed && File.Exists(Path.Combine(config.path,
                                "Override", "Fixes", "preferences.json"))),
                        FixesDigest = fixesJson == null ? null : LordDataSyncDiagnostics.Hash(fixesJson),
                        FixesSourcesDigest = FixesPreferenceSources.Digest(fixesSources),
                    });
                    Shared.DevDiag.Log(() => "Lord package inspected: source=" + source +
                            ",slot=" + (index + 1) + ",lord=" + LordDataSyncDiagnostics.SafeLabel(info.lordName) +
                            ",fingerprintedFiles=" + files.GameplayPaths.Count +
                            ",requiresLocalFiles=" + files.HasUnsupportedGameplayFiles +
                            ",digest=" + files.Digest +
                            ",unsupported=[" + string.Join(";", files.UnsupportedPaths.Select(
                                LordDataSyncDiagnostics.SafeLabel)) + "]");
                }
                // Embedded Trail AICs need no installed package, but their host values still require ACKs.
                foreach (LordDataSlot slot in pendingTrail?.Slots.Where(value => embeddedTrailSlots.Contains(value.PlayerId)) ??
                    Enumerable.Empty<LordDataSlot>())
                {
                    bool needsFiles = pendingTrailRequirements.TryGetValue(slot.PlayerId, out TrailLordSlot requirement) &&
                        requirement.RequiresInstalledPackage;
                    slots.Add(new LordPackageSlot { PlayerId = slot.PlayerId, LordType = FixesLordPreferencesBridge.ResolveLordType(slot),
                        LordName = slot.LordName, ConfigName = slot.ConfigName, ConfigChecksum = slot.ConfigChecksum,
                        FileDigest = needsFiles ? requirement.PackageDigest : LordDataSyncDiagnostics.Hash("embedded:" + slot.ConfigChecksum),
                        NeedsLocalFiles = needsFiles,
                        EmbeddedTrail = true,
                        NeedsSnapshot = slot.ModLordJson != null || slot.FixesJson != null || slot.FixesSources != null,
                        FixesDigest = slot.FixesJson == null ? null : LordDataSyncDiagnostics.Hash(fixes.Normalize(slot.FixesJson)),
                        FixesSourcesDigest = FixesPreferenceSources.Digest(fixes.NormalizeSources(slot.FixesSources)) });
                }
                bool keepLocal = !trailSelectionActive && packageManifest?.UseLocalValues == true &&
                    packageManifest.Slots.Count == slots.Count &&
                    packageManifest.Slots.Zip(slots, (left, right) => left.PlayerId == right.PlayerId &&
                        left.LordType == right.LordType &&
                        string.Equals(left.LordName, right.LordName, StringComparison.Ordinal) &&
                        string.Equals(left.ConfigName, right.ConfigName, StringComparison.Ordinal) &&
                        string.Equals(left.FileDigest, right.FileDigest, StringComparison.Ordinal) &&
                        left.NeedsLocalFiles == right.NeedsLocalFiles &&
                        left.NeedsSnapshot == right.NeedsSnapshot).All(match => match);
                PublishPackageManifest(LordPackageManifest.Create(CurrentSessionId(lobby), keepLocal, slots), source);
                return true;
            }
            catch (Exception exception)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/RefreshPackageManifest.inspection-failed-source", "Lord package inspection failed: source=" + source +
                    ",error=" + exception);
                error = exception.Message;
                return false;
            }
        }

        private void PublishPackageManifest(LordPackageManifest next, string source)
        {
            bool changed = packageManifest == null ||
                !string.Equals(packageManifest.Digest, next.Digest, StringComparison.Ordinal);
            if (!string.Equals(settings.LordPackageManifest, next.WireJson, StringComparison.Ordinal))
                settings.LordPackageManifest = next.WireJson;
            if (!string.Equals(settings.LordPackageManifest, next.WireJson, StringComparison.Ordinal))
                throw new InvalidOperationException("The host Lord package setting rejected the manifest.");
            packageManifest = next;
            SetLocalPackageStatus(next);
            if (changed)
                {
                    Shared.DevDiag.Log(() => "Lord package manifest published: source=" + source +
                    ",session=" + next.SessionId + "," +
                    LordDataSyncDiagnostics.DescribePackageMode(next) +
                    ",slots=" + next.Slots.Count);
                }
        }

        private void OnPackageManifestChanged(string wire)
        {
            if (!activation.LordDataIntegration || localPresentationSave != null || string.IsNullOrEmpty(wire)) return;

            if (GameNetworkAPI.IsLocalHost())
                return;
            UnityMainThreadDispatch.TryRunInlineOrEnqueue(() =>
            {
                if (!activation.LordDataIntegration || localPresentationSave != null) return;
                if (!string.Equals(settings.LordPackageManifest, wire, StringComparison.Ordinal))
                    return;
                try
                {
                    LordPackageManifest received = LordPackageManifest.Parse(wire);
                    FRONT_Multiplayer lobby = ExtendedDataRuntime.GetExistingMainViewModel()?.FRONTMultiplayer;
                    if (!ActiveLobbyMatches(lobby) || !ObservedLobbyMatches(lobby) ||
                        !string.Equals(received.SessionId, CurrentSessionId(lobby), StringComparison.Ordinal))
                        throw new InvalidDataException("The Lord package manifest belongs to another lobby.");
                    packageManifest = received;
                    SetLocalPackageStatus(received);
                    if (!QueueClientStatusPublication("package-manifest", received.SessionId,
                        received.Digest, wire, settings.LordPackageStatus))
                        throw new InvalidOperationException(
                            "The Lord package confirmation could not be queued for publication.");
                    Shared.DevDiag.Log(() => "Lord package manifest received: session=" +
                            received.SessionId + "," +
                            LordDataSyncDiagnostics.DescribePackageMode(received) +
                            ",localStatus=" + LordDataSyncDiagnostics.DescribePackageStatus(
                                settings.LordPackageStatus, received));
                }
                catch (Exception exception)
                {
                    packageManifest = null;
                    localLordPaths.Clear();
                    Invalidate(exception.Message);
                    settings.LordPackageStatus = "ERROR|MANIFEST";
                    Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/OnPackageManifestChanged", "Lord package manifest rejected: " + exception);
                }
            });
        }

        private void SetLocalPackageStatus(LordPackageManifest manifest)
        {
            if (manifest.UseLocalValues)
                fixes.Restore();
            localLordPaths.Clear();
            int matchedMask = 0;
            foreach (LordPackageSlot slot in manifest.Slots)
            {
                bool matched = TryResolveLocalLord(slot, manifest.UseLocalValues,
                    out string localPath, out string diagnostic);
                bool required = manifest.UseLocalValues || slot.NeedsLocalFiles;
                string availability = "session=" + manifest.SessionId +
                    ",fileDigest=" + slot.FileDigest + ",mode=" + manifest.UseLocalValues +
                    ",required=" + required + ",matched=" + matched +
                    ",reason=" + diagnostic;
                if (!lastPackageAvailabilityDiagnostics.TryGetValue(slot.PlayerId,
                    out string previous) || !string.Equals(previous, availability,
                        StringComparison.Ordinal))
                {
                    lastPackageAvailabilityDiagnostics[slot.PlayerId] = availability;
                    string AvailabilityMessage() => "Lord package local availability: slot=" + slot.PlayerId +
                        ",lord=" + LordDataSyncDiagnostics.SafeLabel(slot.LordName) +
                        ",requirement=" + (required ? "required" : "optional-fallback") +
                        ",available=" + matched +
                        (matched ? string.Empty : ",reason=" + diagnostic);
                    if (required && !matched)
                        Shared.DebugLogHelper.LogWarningLimited(log, "ExtendedData/LordDataSyncCoordinator/SetLocalPackageStatus", AvailabilityMessage());
                    else
                        Shared.DevDiag.Log(AvailabilityMessage);
                }
                if (!matched)
                    continue;
                matchedMask |= 1 << (slot.PlayerId - 1);
                localLordPaths[slot.PlayerId] = localPath;
            }
            int allMask = manifest.Slots.Aggregate(0, (mask, slot) => mask | (1 << (slot.PlayerId - 1)));
            if (manifest.UseLocalValues && matchedMask == allMask)
            {
                fixes.Restore();
                ExtendedDataModDataApi.SetVerifiedLocalLords(
                    new Dictionary<int, string>(localLordPaths));
            }
            else if (manifest.UseLocalValues)
                ExtendedDataModDataApi.SetNetworkSnapshot(null, true);
            settings.LordPackageStatus = "LOCAL|" + manifest.Digest + "|" + matchedMask;
        }

        private bool TryResolveLocalLord(LordPackageSlot slot, bool verifyEffectiveFixes,
            out string lordJsonPath, out string diagnostic)
        {
            lordJsonPath = null;
            diagnostic = "selected configuration is not installed";
            var candidates = new List<CustomisationFileManager.CustomLordConfig>();
            foreach (int lordType in new[] { slot.LordType, -1 }.Distinct())
            {
                List<CustomisationFileManager.CustomLordConfig> matches =
                    CustomisationFileManager.Instance.getLordLordList(lordType, slot.LordName);
                if (matches != null)
                    candidates.AddRange(matches);
            }
            foreach (var config in candidates.Where(item => item != null &&
                item.lordType == slot.LordType && item.checksum.ToString() == slot.ConfigChecksum &&
                string.Equals(item.name, slot.ConfigName, StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    LordPackageFileState local = LordPackageFingerprint.Capture(config.path, config.name);
                    if (!string.Equals(local.Digest, slot.FileDigest, StringComparison.Ordinal))
                    {
                        diagnostic = "local gameplay file fingerprint differs from host";
                        continue;
                    }
                    string localFixes = verifyEffectiveFixes ? fixes.Capture(slot.LordName, slot.LordType) : null;
                    if (verifyEffectiveFixes &&
                        !string.Equals(localFixes == null ? null : LordDataSyncDiagnostics.Hash(localFixes),
                            slot.FixesDigest, StringComparison.Ordinal))
                    {
                        diagnostic = "effective Fixes preferences differ";
                        continue;
                    }
                    if (verifyEffectiveFixes && slot.FixesSourcesDigest != null &&
                        !string.Equals(FixesPreferenceSources.Digest(fixes.CaptureSources(slot.LordName,
                            config.lordType, config.lordData.opponent_type)), slot.FixesSourcesDigest, StringComparison.Ordinal))
                    {
                        diagnostic = "inherited Fixes preference sources differ";
                        continue;
                    }
                    string selectedPath = Path.Combine(config.path, config.name + ".lordjson");
                    if (!File.Exists(selectedPath))
                    {
                        diagnostic = "selected .lordjson file is absent";
                        continue;
                    }
                    lordJsonPath = selectedPath;
                    diagnostic = string.Empty;
                    return true;
                }
                catch (Exception exception)
                {
                    diagnostic = exception.Message;
                }
            }
            return false;
        }

        internal string LastSaveBlockReason { get; private set; }
        // Slot comparison behind the latest LordSlotsNotConfirmed/LordSlotSelectionUnavailable reason.
        internal string LastSlotSelectionDiagnostic { get; private set; } = string.Empty;

        internal bool PrepareSave(FRONT_Multiplayer lobby, FileHeader header)
        {
            LastSaveBlockReason = string.Empty;
            if (!activation.LordDataIntegration || header == null || string.IsNullOrWhiteSpace(header.filePath)) return true;
            try { return LordSaveFileRead.Read(header.filePath, hash => PrepareSaveLocked(lobby, header, hash)); }
            catch (Exception failure)
            {
                DiscardUnboundSaveCandidate();
                LastSaveBlockReason = SerpLocalization.Get("ExtendedData.LordSavePreparationFailed");
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/PrepareSave", "Lord-data save provenance failed: " + failure);
                Invalidate(LastSaveBlockReason);
                return false;
            }
        }

        private bool PrepareSaveLocked(FRONT_Multiplayer lobby, FileHeader header, string originalHash)
        {
            LastSaveBlockReason = string.Empty;
            if (!activation.LordDataIntegration) return true;

            try
            {
                if (header == null || string.IsNullOrWhiteSpace(header.filePath))
                    return true;
                LordDataSnapshot saved = null;
                LordPackageManifest savedManifest = null;
                if (MapArchive.TryLoad(header.filePath, out MapArchive archive))
                {
                    using (archive)
                    {
                        byte[] bytes = archive.TryReadBinaryFile(SaveEntry, ignoreCase: true);
                        if (bytes != null)
                            ParseSavedLordData(bytes, out saved, out savedManifest);
                    }
                }
                if (saved == null && savedManifest == null &&
                    !SaveHasPotentialLordData(header))
                    return PrepareEmptyLordSave(lobby, header, originalHash);
                bool reconstructed = saved == null;
                if (saved == null && savedManifest?.UseLocalValues == true)
                    saved = LordDataSnapshot.Create(savedManifest.SessionId, fixes.Installed,
                        savedManifest.Slots.Select(slot => new LordDataSlot
                        {
                            PlayerId = slot.PlayerId,
                            LordType = slot.LordType,
                            LordName = slot.LordName,
                            ConfigName = slot.ConfigName,
                            ConfigChecksum = slot.ConfigChecksum,
                        }));
                if (saved == null)
                    saved = CaptureLegacySave(lobby, header);
                if (savedManifest == null)
                    savedManifest = CaptureSavedPackageManifest(saved);
                bool keepPresentation = !reconstructed && CanKeepSavedPresentation(header.filePath, saved);
                if (LordSaveAuthorProof.NeedsNoSync(saved, savedManifest))
                    return PrepareEmptyLordSave(lobby, header, originalHash, saved, savedManifest, keepPresentation);
                if (!IsHostLobby(lobby))
                {
                    LogHostGateSkip(lobby, "multiplayer-save");
                    LastSaveBlockReason = "Only the authenticated lobby host can prepare the saved Lord data.";
                    return false;
                }
                if (saved.FixesInstalled != fixes.Installed)
                    throw new InvalidDataException("The installed Fixes state differs from the saved Lord data.");
                ValidateSavedLords(header, saved, savedManifest);
                if (!saved.Slots.Select(slot => slot.PlayerId + ":" + slot.LordName + ":" + slot.ConfigName)
                    .SequenceEqual(savedManifest.Slots.Select(slot => slot.PlayerId + ":" +
                        slot.LordName + ":" + slot.ConfigName)))
                    throw new InvalidDataException("Saved Lord package identities do not match the saved values.");
                // Both original envelopes were checksum-validated before this migration.
                // Re-publish a current identity and canonical current-schema values; never rewrite
                // a received digest in place or require the historical JSON to match byte-for-byte.
                LordDataSlot[] currentSlots = CompleteSavedSources(saved, savedManifest).Slots.ToArray();
                LordPackageManifest currentManifest = UpdateSavedManifest(savedManifest,
                    CurrentSessionId(lobby), currentSlots);
                var currentManifestSlots = currentManifest.Slots;
                if (currentSlots.Any(slot => !currentManifestSlots.Any(item => item.PlayerId == slot.PlayerId && item.LordType == slot.LordType)))
                    throw new InvalidDataException("Saved Lord type identities disagree with the package manifest.");
                BeginSaveCandidate(header, saved, savedManifest, currentManifest,
                    savedManifest.UseLocalValues ? null : LordDataSnapshot.Create(CurrentSessionId(lobby), saved.FixesInstalled, currentSlots),
                    originalHash, keepPresentation);
                PublishPackageManifest(currentManifest, "multiplayer-save");
                if (!savedManifest.UseLocalValues)
                    Publish(LordDataSnapshot.Create(CurrentSessionId(lobby), saved.FixesInstalled, currentSlots),
                        reconstructed ? "legacy-save" : "multiplayer-save");
                // Publication is a local preparation, not a synchronous peer receipt.
                // The SDK's operation-bound typed guard waits for the asynchronous reports.
                DiagSavePreparation(header.filePath, saved, currentManifest, true);
                return true;
            }
            catch (Exception exception)
            {
                DiscardUnboundSaveCandidate();
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/PrepareSave", "Lord-data save preparation failed: " + exception);
                // Read errors may include a local path. The status and rejection can reach the lobby.
                LastSaveBlockReason = SerpLocalization.Get("ExtendedData.LordSavePreparationFailed");
                Invalidate(LastSaveBlockReason);
                return false;
            }
        }

        private bool SaveHasPotentialLordData(FileHeader header)
        {
            FileHeader detailed = MapFileManager.Instance.GetFileInfoFromFileName(
                header.filePath, header.filePath, 0, loadRestartInfo: true);
            string[] names = detailed?.restartMPInfo?.LordNames;
            if (names == null)
                return false;
            foreach (string name in names.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                foreach (int lordType in Enumerable.Range(-1, ConfigSettings.extendedLordPaths.Length + 1))
                {
                    var configs = CustomisationFileManager.Instance.getLordLordList(lordType, name);
                    foreach (var config in configs ?? new List<CustomisationFileManager.CustomLordConfig>())
                    {
                        if (config == null || string.IsNullOrWhiteSpace(config.path))
                            continue;
                        LordPackageFileState files = LordPackageFingerprint.Capture(config.path, config.name);
                        if (files.HasUnsupportedGameplayFiles ||
                            File.Exists(Path.Combine(config.path, config.name + ".modlord.json")) ||
                            fixes.Capture(name, lordType) != null ||
                            fixes.CaptureSources(name, lordType, config.lordData.opponent_type) != null)
                            return true;
                    }
                }
            }
            return false;
        }

        private LordPackageManifest CaptureSavedPackageManifest(LordDataSnapshot snapshot)
        {
            var slots = new List<LordPackageSlot>();
            foreach (LordDataSlot saved in snapshot.Slots)
            {
                int savedType = FixesLordPreferencesBridge.ResolveLordType(saved);
                var candidates = Enumerable.Range(-1, ConfigSettings.extendedLordPaths.Length + 1)
                    .SelectMany(lordType => CustomisationFileManager.Instance
                        .getLordLordList(lordType, saved.LordName) ??
                        new List<CustomisationFileManager.CustomLordConfig>())
                    .Where(config => config != null &&
                        config.lordType == savedType &&
                        string.Equals(config.checksum.ToString(), saved.ConfigChecksum, StringComparison.Ordinal) &&
                        string.Equals(config.name, saved.ConfigName, StringComparison.OrdinalIgnoreCase))
                    .GroupBy(config => config.path, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First()).ToArray();
                if (candidates.Length != 1)
                    throw new InvalidDataException("The saved Lord configuration is missing or ambiguous: " + saved.LordName);
                LordPackageFileState files = LordPackageFingerprint.Capture(candidates[0].path,
                    candidates[0].name);
                slots.Add(new LordPackageSlot
                {
                    PlayerId = saved.PlayerId,
                    LordType = candidates[0].lordType,
                    LordName = saved.LordName,
                    ConfigName = saved.ConfigName,
                    ConfigChecksum = saved.ConfigChecksum,
                    FileDigest = files.Digest,
                    NeedsLocalFiles = files.HasUnsupportedGameplayFiles,
                    NeedsSnapshot = saved.ModLordJson != null || saved.FixesJson != null || saved.FixesSources != null,
                    FixesDigest = saved.FixesJson == null ? null : LordDataSyncDiagnostics.Hash(fixes.Normalize(saved.FixesJson)),
                    FixesSourcesDigest = FixesPreferenceSources.Digest(fixes.NormalizeSources(saved.FixesSources)),
                });
            }
            return LordPackageManifest.Create(snapshot.SessionId, false, slots);
        }

        internal bool IsLocalSelectionReady(
            IReadOnlyDictionary<int, FRONT_Multiplayer.MPAIVInfo> infos, out string reason, bool verifyEffectiveData = true)
        {
            reason = string.Empty;
            if (!NeedsLordStartGate)
                return true;
            if (packageManifest == null || packageManifest.UseLocalValues && trailSelectionActive)
            {
                reason = "The selected Lord package manifest is not ready.";
                return false;
            }
            if (infos == null || packageManifest.Slots.Any(slot =>
                !infos.TryGetValue(slot.PlayerId, out FRONT_Multiplayer.MPAIVInfo info) ||
                info?.builtInLord != false ||
                !string.Equals(info.lordConfig?.checksum.ToString(),
                    slot.ConfigChecksum, StringComparison.Ordinal)))
            {
                reason = "The selected Lord no longer matches the synchronized package.";
                return false;
            }
            int requiredMask = packageManifest.Slots.Where(slot => slot.NeedsLocalFiles)
                .Aggregate(0, (mask, slot) => mask | (1 << (slot.PlayerId - 1)));
            string[] parts = (settings.LordPackageStatus ?? string.Empty).Split('|');
            if (requiredMask != 0 && (parts.Length != 3 || parts[0] != "LOCAL" ||
                !string.Equals(parts[1], packageManifest.Digest, StringComparison.Ordinal) ||
                !int.TryParse(parts[2], out int mask) || (mask & requiredMask) != requiredMask))
            {
                reason = "The selected Lord's required local files are not available.";
                return false;
            }
            if (packageManifest.Slots.Any(slot => slot.NeedsSnapshot) &&
                (active == null || !string.Equals(settings.LordDataStatus,
                    "READY|" + active.Digest, StringComparison.Ordinal) ||
                 !string.Equals(settings.LordDataSnapshot, active.WireJson, StringComparison.Ordinal)))
            {
                reason = "The selected Lord values are not synchronized yet.";
                return false;
            }
            if (!packageManifest.UseLocalValues && packageManifest.Slots.Any(slot => slot.NeedsSnapshot) &&
                verifyEffectiveData && !HasVerifiedSnapshot(out reason)) return false;
            return true;
        }

        private bool HasVerifiedSnapshot(out string reason)
        {
            reason = string.Empty;
            try
            {
                if (packageManifest == null || !packageManifest.MatchesSnapshot(active, fixes.Normalize))
                {
                    reason = "The acknowledged Lord values do not match the complete package sources.";
                    return false; // Settings can arrive in either order; retain the still valid snapshot.
                }
                VerifyEffectiveFixes(active, "launch-verification", false);
                return true;
            }
            catch (Exception exception)
            {
                reason = exception.Message;
                Invalidate(reason);
                return false;
            }
        }

        internal bool IsTrailSelectionManifestReady(FRONT_Multiplayer lobby, out string reason)
        {
            reason = string.Empty;
            if (!trailSelectionActive)
                return true;
            if (!IsHostLobby(lobby) || packageManifest == null || packageManifest.UseLocalValues ||
                !string.Equals(packageManifest.SessionId, CurrentSessionId(lobby), StringComparison.Ordinal) ||
                !string.Equals(settings.LordPackageManifest, packageManifest.WireJson,
                    StringComparison.Ordinal))
            {
                reason = "The customized Lord selection has not been published yet.";
                return false;
            }
            return AreLocalPackagesReady(lobby, false, out reason);
        }

        internal bool IsReadyToLaunch(FRONT_Multiplayer lobby, out string reason, bool verifyEffectiveData = true)
        {
            LastSlotSelectionDiagnostic = string.Empty;
            reason = error;
            if (!NeedsLordStartGate)
            {
                reason = string.Empty;
                return true;
            }
            if (!IsHostLobby(lobby))
            {
                reason = "Cannot verify the selected Lord data while the multiplayer lobby is not ready.";
                return false;
            }
            if (packageManifest == null ||
                !string.Equals(packageManifest.SessionId, CurrentSessionId(lobby), StringComparison.Ordinal) ||
                !string.Equals(settings.LordPackageManifest, packageManifest.WireJson, StringComparison.Ordinal))
            {
                reason = "The selected Lord package manifest is not published yet.";
                return false;
            }
            if (packageManifest.UseLocalValues)
                return AreLocalPackagesReady(lobby, true, out reason);
            if (packageManifest.Slots.Any(slot => slot.NeedsLocalFiles) &&
                !AreLocalPackagesReady(lobby, false, out reason))
                return false;
            if (active == null || !string.Equals(active.SessionId, CurrentSessionId(lobby), StringComparison.Ordinal))
            {
                reason = "The selected Lord values are not synchronized yet: " +
                    string.Join(", ", packageManifest.Slots.Where(slot => slot.NeedsSnapshot)
                        .Select(slot => slot.LordName).Distinct(StringComparer.Ordinal)) + ".";
                return false;
            }
            if (!string.IsNullOrEmpty(error))
                return false;
            if (!string.Equals(settings.LordDataSnapshot, active.WireJson, StringComparison.Ordinal))
            {
                reason = "The published Lord-data setting does not match the host snapshot.";
                return false;
            }
            if (verifyEffectiveData && !HasVerifiedSnapshot(out reason)) return false;
            if (!activeFromSave)
            {
                LordSnapshotSlotSelection selection = LordSnapshotSlotSelection.Inspect(active, lobby?.AIVs,
                    playerId => IsActiveAiSlot(lobby, playerId), embeddedTrailSlots, pendingTrail,
                    ConfigSettings.extendedLordPaths);
                if (!selection.Matches)
                {
                    int[] affected = selection.AffectedPlayers;
                    reason = affected.Length == 0 ? SerpLocalization.Get("ExtendedData.LordSlotSelectionUnavailable") :
                        SerpLocalization.Get("ExtendedData.LordSlotsNotConfirmed")
                            .Replace("{Players}", string.Join(", ", affected));
                    // Evaluated on every lobby status refresh; callers log it with the reported reason.
                    LastSlotSelectionDiagnostic = "lobby=" + CurrentSessionId(lobby) + ", snapshot=" + active.Digest +
                        "; " + selection.Diagnostic;
                    return false;
                }
            }
            if (!PlayerIdentityHelper.TryCaptureHumanRoster(false, true,
                out Dictionary<int, ulong> players, out string rosterError, out _))
            {
                reason = "The multiplayer roster is unresolved: " + rosterError;
                return false;
            }
            if (!settings.System_ArePerPlayerSettingsReady(players.Keys, out string reportError))
            {
                reason = "Player settings are incomplete: " + reportError;
                return false;
            }
            string expected = "READY|" + active.Digest;
            PlayerIdentityResolution localIdentity = PlayerIdentityHelper.CaptureLocalPlayerId(false);
            if (!localIdentity.IsResolved)
            {
                reason = localIdentity.Error;
                return false;
            }
            foreach (int playerId in players.Keys)
            {
                string status = playerId > 0 && playerId < settings.LordDataStatusData.Length
                    ? settings.LordDataStatusData[playerId] : null;
                if (playerId == localIdentity.PlayerId)
                    status = settings.LordDataStatus;
                if (!string.Equals(status, expected, StringComparison.Ordinal))
                {
                    reason = "Player " + playerId + " has not applied the selected Lord data.";
                    return false;
                }
            }
            reason = string.Empty;
            return true;
        }

        private bool AreLocalPackagesReady(FRONT_Multiplayer lobby, bool allSlots, out string reason)
        {
            reason = string.Empty;
            if (packageManifest == null || !PlayerIdentityHelper.TryCaptureHumanRoster(false, true,
                out Dictionary<int, ulong> players, out string rosterError, out _))
            {
                reason = "The multiplayer player list is not ready for Lord file verification.";
                return false;
            }
            int requiredMask = packageManifest.Slots.Where(slot => allSlots || slot.NeedsLocalFiles)
                .Aggregate(0, (mask, slot) => mask | (1 << (slot.PlayerId - 1)));
            PlayerIdentityResolution localIdentity = PlayerIdentityHelper.CaptureLocalPlayerId(false);
            if (!localIdentity.IsResolved)
            {
                reason = localIdentity.Error;
                return false;
            }
            foreach (int playerId in players.Keys)
            {
                string status = playerId == localIdentity.PlayerId
                    ? settings.LordPackageStatus
                    : playerId > 0 && playerId < settings.LordPackageStatusData.Length
                        ? settings.LordPackageStatusData[playerId] : null;
                string[] parts = (status ?? string.Empty).Split('|');
                if (parts.Length != 3 || parts[0] != "LOCAL" ||
                    !string.Equals(parts[1], packageManifest.Digest, StringComparison.Ordinal) ||
                    !int.TryParse(parts[2], out int matchedMask) ||
                    (matchedMask & requiredMask) != requiredMask)
                {
                    string lordNames = string.Join(", ", packageManifest.Slots
                        .Where(slot => (requiredMask & (1 << (slot.PlayerId - 1))) != 0)
                        .Select(slot => slot.LordName).Distinct(StringComparer.Ordinal));
                    reason = "Player " + playerId + " needs the same complete selected Lord files: " + lordNames + ".";
                    return false;
                }
            }
            return true;
        }

        internal bool TryUseLocalValues(FRONT_Multiplayer lobby)
        {
            if (!activation.LordDataIntegration) return false;

            if (!IsHostLobby(lobby) || packageManifest == null || packageManifest.UseLocalValues ||
                hostPreferencesUnavailable || !AreLocalPackagesReady(lobby, true, out _))
                return false;
            PublishPackageManifest(LordPackageManifest.Create(packageManifest.SessionId, true,
                packageManifest.Slots), "local-fallback");
            RefreshPresentation(null);
            fixes.Restore();
            active = null;
            activeFromSave = false;
            settings.LordDataSnapshot = string.Empty;
            error = string.Empty;
            hostPreferencesUnavailable = false;
            return true;
        }

        internal void LogStartAttempt(string command, bool runtimeEnabled, FRONT_Multiplayer lobby)
        {
            Shared.DevDiag.Log(() => "Lord-data start hook reached: command=" +
                    LordDataSyncDiagnostics.SafeLabel(command) +
                    ",runtimeEnabled=" + runtimeEnabled + "," + DescribeHostGate(lobby) +
                    "," + DescribeAcknowledgements(lobbyHumanSlots) +
                    "," + DescribePackageAcknowledgements(lobbyHumanSlots) +
                    ",selection=" + DescribeLobbySelection(lobby));
        }

        internal void LogStartDecision(bool captured, bool ready, string reason)
        {
            Shared.DevDiag.Log(() => "Lord-data start decision: captureSucceeded=" + captured +
                    ",ready=" + ready + ",reason=" + (string.IsNullOrEmpty(reason) ? "none" : reason) +
                    "," + DescribeAcknowledgements(lobbyHumanSlots) +
                    "," + DescribePackageAcknowledgements(lobbyHumanSlots));
        }


        private LordDataSnapshot CaptureLobby(FRONT_Multiplayer lobby)
        {
            var slots = new List<LordDataSlot>();
            slots.AddRange(pendingTrail?.Slots.Where(slot => embeddedTrailSlots.Contains(slot.PlayerId)) ??
                Enumerable.Empty<LordDataSlot>());
            if (lobby.AIVs == null)
                throw new InvalidDataException("Lobby Lord selection is unavailable.");
            for (int index = 0; index < Math.Min(8, lobby.AIVs.Length); index++)
            {
                if (embeddedTrailSlots.Contains(index + 1))
                    continue;
                if (!IsActiveAiSlot(lobby, index + 1))
                    continue;
                FRONT_Multiplayer.MPAIVInfo selected = lobby.AIVs[index];
                if (selected == null || selected.builtInLord)
                    continue;
                slots.Add(CaptureSlot(index + 1, selected.lordName, selected.lordConfig));
            }
            return LordDataSnapshot.Create(CurrentSessionId(lobby), fixes.Installed, slots);
        }

        private LordDataSlot CaptureSlot(int playerId, string lordName,
            CustomisationFileManager.CustomLordConfig config)
        {
            if (config == null || string.IsNullOrWhiteSpace(config.name) ||
                string.IsNullOrWhiteSpace(config.path))
                throw new InvalidDataException("Selected Lord has no local configuration on the host: player=" +
                    playerId + ",lord=" + LordDataSyncDiagnostics.SafeLabel(lordName) +
                    ",configType=" + config?.lordType + ",config=" + config?.name + ",path=" + config?.path);
            // Vanilla leaves lordName empty when a built-in Lord uses a custom AIC.
            // Configuration type is the Lord identity; the lobby's lordType can differ.
            try { lordName = TrailLordSourceSelector.ResolveLordName(lordName, config.lordType, ConfigSettings.extendedLordPaths); }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException("Selected Lord identity cannot be resolved: player=" + playerId +
                    ",lord=" + LordDataSyncDiagnostics.SafeLabel(lordName) + ",configType=" + config.lordType +
                    ",config=" + config.name + ",checksum=" + config.checksum + ",path=" + config.path +
                    "; " + exception.Message, exception);
            }
            LordPresentationData presentation = TrailLordMediaStore.CaptureOrFallback(lordName, config.path, out string presentationProblem);
            if (presentationProblem != null)
                Shared.DebugLogHelper.LogWarningLimited(log, "ExtendedData/LordData/presentation-capture",
                    "Lord presentation metadata ignored; gameplay values are still captured: player=" + playerId +
                    ",lord=" + LordDataSyncDiagnostics.SafeLabel(lordName) + ",problem=" + presentationProblem);
            string path = Path.Combine(config.path, config.name + ".modlord.json");
            string modLordJson = File.Exists(path) ? LordDataSnapshot.ReadModLordFile(path) : null;
            string fixesJson = fixes.Capture(lordName, config.lordType);
            LogFixesAssetSource(playerId, config.lordType, lordName, fixesJson);
            return new LordDataSlot
            {
                PlayerId = playerId,
                LordType = config.lordType,
                LordName = lordName,
                Presentation = presentation,
                ConfigName = config.name,
                ConfigChecksum = config.checksum.ToString(),
                ModLordJson = modLordJson,
                FixesJson = fixesJson,
                FixesSources = fixes.CaptureSources(lordName, config.lordType, config.lordData.opponent_type),
            };
        }

        private LordDataSnapshot CaptureLegacySave(FRONT_Multiplayer lobby, FileHeader header)
        {
            FileHeader detailed = MapFileManager.Instance.GetFileInfoFromFileName(
                header.filePath, header.filePath, 0, loadRestartInfo: true);
            string[] names = detailed?.restartMPInfo?.LordNames;
            if (names == null || names.Length != 8)
                throw new InvalidDataException("Legacy save has no usable Lord identities.");
            var slots = new List<LordDataSlot>();
            for (int index = 0; index < names.Length; index++)
            {
                if (string.IsNullOrWhiteSpace(names[index]))
                    continue;
                if (lobby.AIVs != null && index < lobby.AIVs.Length &&
                    lobby.AIVs[index]?.builtInLord == true &&
                    string.Equals(lobby.AIVs[index].lordName, names[index], StringComparison.OrdinalIgnoreCase))
                    continue;
                CustomisationFileManager.CustomLordConfig[] configs =
                    Enumerable.Range(-1, ConfigSettings.extendedLordPaths.Length + 1)
                        .SelectMany(lordType => CustomisationFileManager.Instance
                            .getLordLordList(lordType, names[index]) ??
                            new List<CustomisationFileManager.CustomLordConfig>())
                        .Where(config => config != null)
                        .GroupBy(config => config.path, StringComparer.OrdinalIgnoreCase)
                        .Select(group => group.First()).ToArray();
                if (configs.Length != 1)
                    throw new InvalidDataException("Legacy save Lord configuration is ambiguous or missing: " + names[index]);
                slots.Add(CaptureSlot(index + 1, names[index], configs[0]));
            }
            return LordDataSnapshot.Create(CurrentSessionId(lobby), fixes.Installed, slots);
        }

        private static void ValidateSavedLords(FileHeader header, LordDataSnapshot snapshot, LordPackageManifest manifest)
        {
            FileHeader detailed = MapFileManager.Instance.GetFileInfoFromFileName(
                header.filePath, header.filePath, 0, loadRestartInfo: true);
            string[] names = detailed?.restartMPInfo?.LordNames;
            if (names == null || names.Length != 8)
                throw new InvalidDataException("Saved Lord-data identities are unavailable: file=" + header.filePath +
                    ",nameCount=" + names?.Length);
            foreach (LordDataSlot slot in snapshot.Slots)
            {
                int index = slot.PlayerId - 1;
                // Vanilla's MP restart block leaves Extended AIC names empty and does not
                // populate LordType consistently. The validated snapshot/manifest carries
                // configuration identity; a portable embedded Lord may also have no media alias.
                LordPackageSlot package = manifest?.Slots.SingleOrDefault(item => item.PlayerId == slot.PlayerId);
                if (!LordSnapshotSlotSelection.MatchesSavedIdentity(names[index], slot, package, ConfigSettings.extendedLordPaths))
                    throw new InvalidDataException("Saved Lord-data identity mismatch: file=" + header.filePath +
                        ",player=" + slot.PlayerId + ",savedName=" + names[index] +
                        ",snapshotName=" + slot.LordName + ",snapshotType=" + slot.LordType +
                        ",config=" + slot.ConfigName + ",checksum=" + slot.ConfigChecksum + ",embedded=" + package?.EmbeddedTrail);
            }
        }

        private void Publish(LordDataSnapshot snapshot, string source)
        {
            bool changed = active == null || !string.Equals(active.Digest, snapshot.Digest, StringComparison.Ordinal);
            fixes.Apply(snapshot);
            VerifyEffectiveFixes(snapshot, "host-" + source,
                changed || string.Equals(source, "start-attempt", StringComparison.Ordinal));
            if (changed || string.Equals(source, "start-attempt", StringComparison.Ordinal))
            {
                Shared.DevDiag.Log(() => "Lord-data host Fixes values applied: source=" + source +
                        ",session=" + snapshot.SessionId + ",digest=" + snapshot.Digest +
                        ",selectedLords=" + snapshot.Slots.Count);
            }
            if (!string.Equals(settings.LordDataSnapshot, snapshot.WireJson, StringComparison.Ordinal))
                settings.LordDataSnapshot = snapshot.WireJson;
            if (!string.Equals(settings.LordDataSnapshot, snapshot.WireJson, StringComparison.Ordinal))
                throw new InvalidOperationException("The host Lord-data Modsetting rejected the snapshot.");
            error = string.Empty;
            active = snapshot;
            RefreshPresentation(active);
            activeFromSave = string.Equals(source, "legacy-save", StringComparison.Ordinal) ||
                string.Equals(source, "multiplayer-save", StringComparison.Ordinal);
            ExtendedDataModDataApi.SetNetworkSnapshot(snapshot, true);
            settings.LordDataStatus = "READY|" + snapshot.Digest;
            if (changed || string.Equals(source, "start-attempt", StringComparison.Ordinal))
                {
                    Shared.DevDiag.Log(() => "Lord-data host publication: source=" + source +
                    ",session=" + snapshot.SessionId + ",digest=" + snapshot.Digest +
                    ",snapshotSettingMatches=" + string.Equals(settings.LordDataSnapshot,
                        snapshot.WireJson, StringComparison.Ordinal) +
                    ",localStatus=" + LordDataSyncDiagnostics.DescribeStatus(settings.LordDataStatus, snapshot.Digest));
                }
        }

        private void OnSnapshotChanged(string wireJson)
        {
            if (!activation.LordDataIntegration || localPresentationSave != null || string.IsNullOrEmpty(wireJson)) return;

            if (packageManifest?.UseLocalValues == true)
                return;
            if (GameNetworkAPI.IsLocalHost())
            {
                DiagHostEcho(wireJson);
                return;
            }
            DiagClientReceived(wireJson);
            UnityMainThreadDispatch.TryRunInlineOrEnqueue(() =>
            {
                if (!activation.LordDataIntegration || localPresentationSave != null) return;
                if (packageManifest?.UseLocalValues == true ||
                    !string.Equals(settings.LordDataSnapshot, wireJson, StringComparison.Ordinal))
                    return;
                string stage = "parse";
                try
                {
                    LordDataSnapshot snapshot = LordDataSnapshot.Parse(wireJson);
                    // Only the development build distinguishes repeated deliveries for its logs.
                    bool newlyAccepted = false;
                    DiagClientAccepting(snapshot, ref newlyAccepted);
                    stage = "session-check";
                    FRONT_Multiplayer lobby = ExtendedDataRuntime.GetExistingMainViewModel()?.FRONTMultiplayer;
                    if (!ActiveLobbyMatches(lobby) || !ObservedLobbyMatches(lobby) ||
                        !string.Equals(snapshot.SessionId, CurrentSessionId(lobby), StringComparison.Ordinal))
                        throw new InvalidDataException("Lord-data snapshot belongs to another lobby.");
                    stage = "fixes-apply";
                    if (snapshot.FixesInstalled && snapshot.Slots.Any(slot => slot.FixesSources == null))
                        throw new InvalidDataException("Host snapshot lacks complete Fixes sources; only the host may migrate legacy preferences.");
                    fixes.Apply(snapshot);
                    VerifyEffectiveFixes(snapshot, "client-receive", newlyAccepted);
                    if (newlyAccepted)
                    {
                        Shared.DevDiag.Log(() => "Lord-data client Fixes values applied: session=" +
                                snapshot.SessionId + ",digest=" + snapshot.Digest +
                                ",selectedLords=" + snapshot.Slots.Count);
                    }
                    active = snapshot;
                    RefreshPresentation(active);
                    error = string.Empty;
                    ExtendedDataModDataApi.SetNetworkSnapshot(snapshot, true);
                    stage = "status-set";
                    settings.LordDataStatus = "READY|" + snapshot.Digest;
                    stage = "status-publication";
                    if (!QueueClientStatusPublication("lord-snapshot", snapshot.SessionId,
                        snapshot.Digest, wireJson, settings.LordDataStatus))
                        throw new InvalidOperationException(
                            "The Lord-data confirmation could not be queued for publication.");
                    if (newlyAccepted)
                        {
                            Shared.DevDiag.Log(() => "Lord-data client values applied; confirmation queued: session=" +
                            snapshot.SessionId + ",digest=" + snapshot.Digest + ",localStatus=" +
                            LordDataSyncDiagnostics.DescribeStatus(settings.LordDataStatus, snapshot.Digest));
                        }
                    DiagClientAccepted(snapshot);
                }
                catch (Exception exception)
                {
                    Invalidate(exception.Message);
                    Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/OnSnapshotChanged", "Rejected host Lord-data snapshot: stage=" + stage +
                        ",lobby=" + lobbyId + ",wireBytes=" + Encoding.UTF8.GetByteCount(wireJson ?? string.Empty) +
                        ",wireSha256=" + LordDataSyncDiagnostics.Hash(wireJson) + ",error=" + exception);
                }
            });
        }

        private byte[] SaveSnapshot(SaveContext context)
        {
            LordDataSnapshot snapshot = localPresentationSave != null ? localPresentationSave.Author :
                trailApplied ? pendingTrail : active;
            LordPackageManifest manifest = localPresentationSave != null ? localPresentationSave.AuthorManifest :
                trailApplied ? trailSaveManifest : packageManifest;
            if (!context.IsSaveFile || (snapshot == null && manifest == null))
                return null;
            string json = LordDataSaveRecord.Write(snapshot, manifest);
            return StrictUtf8.GetBytes(json);
        }

        private static void ParseSavedLordData(byte[] bytes, out LordDataSnapshot snapshot,
            out LordPackageManifest manifest)
            => LordDataSaveRecord.Read(StrictUtf8.GetString(bytes), out snapshot, out manifest);

        // Called only by the lobby host or local single-player loader, after old checksums were checked.
        private LordDataSnapshot CompleteSavedSources(LordDataSnapshot saved, LordPackageManifest manifest)
        {
            fixes.Restore();
            if (saved == null && manifest?.UseLocalValues == true)
                saved = LordDataSnapshot.Create(manifest.SessionId, fixes.Installed, manifest.Slots.Select(slot =>
                    new LordDataSlot { PlayerId = slot.PlayerId, LordType = slot.LordType, LordName = slot.LordName,
                        ConfigName = slot.ConfigName, ConfigChecksum = slot.ConfigChecksum }));
            if (saved == null) return null;
            if (saved.FixesInstalled != fixes.Installed)
                throw new InvalidDataException("The installed Fixes state differs from the saved Lord data.");
            LordDataSlot[] slots = saved.Slots.Select(slot => new LordDataSlot
            {
                PlayerId = slot.PlayerId, LordType = FixesLordPreferencesBridge.ResolveLordType(slot),
                LordName = slot.LordName, ConfigName = slot.ConfigName, ConfigChecksum = slot.ConfigChecksum,
                ModLordJson = slot.ModLordJson, Presentation = slot.Presentation, FixesJson = fixes.Normalize(slot.FixesJson),
                FixesSources = fixes.NormalizeSources(slot.FixesSources),
            }).ToArray();
            if (manifest?.UseLocalValues == true)
                foreach (LordDataSlot slot in slots)
                {
                    slot.FixesJson = fixes.Capture(slot.LordName, slot.LordType);
                    string ownDigest = slot.FixesJson == null ? null : LordDataSyncDiagnostics.Hash(slot.FixesJson);
                    if (ownDigest != manifest.Slots.Single(value => value.PlayerId == slot.PlayerId).FixesDigest)
                        throw new InvalidDataException("Local Fixes preferences no longer match the saved Lord: " + slot.LordName);
                }
            LordDataSnapshot completed = CompleteFixesSources(LordDataSnapshot.Create(saved.SessionId, saved.FixesInstalled, slots));
            if (manifest?.UseLocalValues == true && manifest.Slots.Any(slot => slot.FixesSourcesDigest != null &&
                (slot.FixesSourcesDigest != FixesPreferenceSources.Digest(completed.GetSlot(slot.PlayerId).FixesSources) ||
                 !fixes.MatchesRecordedSources(completed.GetSlot(slot.PlayerId).FixesSources))))
                throw new InvalidDataException("Local Fixes inheritance no longer matches the saved Lord sources.");
            return completed;
        }

        private LordPackageManifest UpdateSavedManifest(LordPackageManifest manifest, string sessionId,
            IReadOnlyList<LordDataSlot> slots)
            => manifest == null ? null : LordPackageManifest.Create(sessionId, manifest.UseLocalValues,
                manifest.Slots.Select(slot =>
                {
                    LordDataSlot saved = slots.Single(value => value.PlayerId == slot.PlayerId);
                    return new LordPackageSlot
                    {
                        PlayerId = slot.PlayerId, LordType = slot.LordType, LordName = slot.LordName,
                        ConfigName = slot.ConfigName, ConfigChecksum = slot.ConfigChecksum, FileDigest = slot.FileDigest,
                        NeedsLocalFiles = slot.NeedsLocalFiles, EmbeddedTrail = slot.EmbeddedTrail,
                        NeedsSnapshot = slot.NeedsSnapshot || saved.FixesSources != null,
                        FixesDigest = saved.FixesJson == null ? null : LordDataSyncDiagnostics.Hash(fixes.Normalize(saved.FixesJson)),
                        FixesSourcesDigest = FixesPreferenceSources.Digest(saved.FixesSources),
                    };
                }));

        private void LoadSnapshot(byte[] bytes, LoadContext context)
        {
            if (!context.IsSaveFile || bytes == null || localPresentationSave != null)
                return;
            try
            {
                ParseSavedLordData(bytes, out LordDataSnapshot saved, out LordPackageManifest savedManifest);
                DiagSaveArchive(context.FilePath, saved, savedManifest, "record-read");
                if (!GameModeHelper.IsRealMultiplayer() && GameNetworkAPI.IsLocalHost())
                {
                    LordDataSnapshot completed = CompleteSavedSources(saved, savedManifest);
                    if (completed == null) return;
                    packageManifest = UpdateSavedManifest(savedManifest, completed.SessionId, completed.Slots);
                    active = packageManifest?.UseLocalValues == true ? null : completed;
                    activeFromSave = true;
                    RefreshPresentation(completed);
                    if (packageManifest?.UseLocalValues == true) SetLocalPackageStatus(packageManifest);
                    else
                    {
                        fixes.Apply(completed);
                        VerifyEffectiveFixes(completed, "single-player-save", true);
                        ExtendedDataModDataApi.SetNetworkSnapshot(completed, true);
                    }
                    DiagSaveArchive(context.FilePath, saved, savedManifest, "local-record-restored");
                    return;
                }
                if (active == null && packageManifest?.UseLocalValues != true &&
                    (saved != null || savedManifest != null))
                {
                    // Save data is not an authenticated replacement for the lobby host.
                    ExtendedDataModDataApi.SetNetworkSnapshot(null, true);
                    DiagSaveArchive(context.FilePath, saved, savedManifest, "missing-host-snapshot");
                    Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/LoadSnapshot.lord-loaded-without-acknowledged", "Lord data was loaded without an acknowledged host snapshot.");
                }
            }
            catch (Exception exception)
            {
                Invalidate(exception.Message);
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/LoadSnapshot.invalid-lord-save", "Invalid Lord data in save: " + exception);
            }
        }

        private void OnLobbyChanged(PerPlayerLobbySnapshot snapshot)
        {
            int[] players = snapshot?.Players?.Keys.OrderBy(id => id).ToArray() ?? Array.Empty<int>();
            Shared.DevDiag.Log(() => "Lord-data lobby observation: previous=" + lobbyId +
                ",current=" + snapshot?.LobbyId + ",players=[" + string.Join(",", players) +
                "],unresolved=" + snapshot?.HasUnresolvedPlayers + ",localPlayer=" +
                snapshot?.LocalPlayerId + "," + DescribeAcknowledgements(players));
            lobbyHumanSlots = players;
            lobbyLocalPlayerId = snapshot?.LocalPlayerId ?? 0;
            if (snapshot?.LobbyId == lobbyId)
                return;
            lobbyId = snapshot?.LobbyId;
            // A loaded game leaves the Steam lobby while retaining its own Lord presentation.
            if (lobbyId == null && localPresentationSave != null) return;
            RefreshPresentation(null);
            fixes.Restore();
            active = null;
            packageManifest = null;
            localLordPaths.Clear();
            activeFromSave = false;
            error = string.Empty;
            hostPreferencesUnavailable = false;
            ExtendedDataModDataApi.SetNetworkSnapshot(null, snapshot?.LobbyId != null);
            settings.LordDataStatus = "NONE";
            settings.LordPackageStatus = string.Empty;
            lastMapTransitionDiagnostic = null;
            lastAssetDiagnostics.Clear();
            DiagResetSession();
            lastPackageAvailabilityDiagnostics.Clear();
            Shared.DevDiag.Log(() => "Lord-data session reset: lobby=" + lobbyId +
                    ",fixesRestored=true,activeSnapshot=absent.");
            if (snapshot?.LobbyId != null)
                OnLobbyOpened(ExtendedDataRuntime.GetExistingMainViewModel()?.FRONTMultiplayer, "lobby-change");
        }

        private void OnRemoteStatusChanged() => DiagRemoteStatusChanged();

        private void VerifyEffectiveFixes(LordDataSnapshot snapshot, string source, bool logSuccess)
        {
            if (!snapshot.FixesInstalled)
            {
                DiagFixesVerification(snapshot, source, "not-installed");
                if (logSuccess)
                    Shared.DevDiag.Log(() => "Lord-data Fixes verification: source=" + source +
                        ",digest=" + snapshot.Digest + ",state=not-installed.");
                return;
            }
            DiagFixesVerification(snapshot, source, "started");
            // Configurations sharing a Lord name may depend on different base AIs.
            foreach (LordDataSlot slot in snapshot.Slots)
            {
                try
                {
                    string actual = fixes.Capture(slot.LordName, FixesLordPreferencesBridge.ResolveLordType(slot));
                    bool matches = string.Equals(actual, fixes.Normalize(slot.FixesJson), StringComparison.Ordinal);
                    matches &= fixes.MatchesRecordedSources(slot.FixesSources);
                    string VerificationMessage() => "Lord-data Fixes verification: source=" + source +
                        ",digest=" + snapshot.Digest + ",lord=" + LordDataSyncDiagnostics.SafeLabel(slot.LordName) +
                        ",expected=" + LordDataSyncDiagnostics.DescribeJson(slot.FixesJson, true) +
                        ",actual=" + LordDataSyncDiagnostics.DescribeJson(actual, true) +
                        ",matches=" + matches + ",mapOverride=" + fixes.HasMapOverride(slot.PlayerId) + ",scope=lord-defaults";
                    if (matches && logSuccess)
                        Shared.DevDiag.Log(VerificationMessage);
                    else if (!matches)
                    {
                        Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/VerifyEffectiveFixes", VerificationMessage());
                        throw new InvalidDataException("Fixes preference values do not match for selected Lord " +
                            slot.LordName + ".");
                    }
                }
                catch (Exception exception)
                {
                    DiagFixesVerification(snapshot, source, "failed");
                    Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/VerifyEffectiveFixes.lord-fixes-verification-failed", "Lord-data Fixes verification failed: source=" + source +
                        ",digest=" + snapshot.Digest + ",lord=" + LordDataSyncDiagnostics.SafeLabel(slot.LordName) +
                        ",error=" + exception);
                    throw;
                }
            }
            DiagFixesVerification(snapshot, source, "matched");
        }

        private void OnLocalStatusChanged(string status) =>
            Shared.DevDiag.Log(() => "Lord-data local status changed: lobby=" + lobbyId +
                ",digest=" + (active?.Digest ?? "none") + ",status=" +
                LordDataSyncDiagnostics.DescribeStatus(status, active?.Digest));

        private bool QueueClientStatusPublication(string source, string sessionId,
            string digest, string wire, string status)
        {
            bool queued = UnityMainThreadDispatch.TryEnqueue(() =>
            {
                if (!activation.LordDataIntegration) return;
                try
                {
                    FRONT_Multiplayer lobby = ExtendedDataRuntime.GetExistingMainViewModel()?.FRONTMultiplayer;
                    bool isSnapshot = string.Equals(source, "lord-snapshot", StringComparison.Ordinal);
                    bool current = ActiveLobbyMatches(lobby) && ObservedLobbyMatches(lobby) &&
                        !GameNetworkAPI.IsLocalHost() &&
                        (isSnapshot
                            ? packageManifest?.UseLocalValues != true &&
                              LordDataSyncDiagnostics.MatchesDeferredPublication(
                                  sessionId, digest, wire, status, CurrentSessionId(lobby),
                                  active?.Digest, settings.LordDataSnapshot, settings.LordDataStatus)
                            : LordDataSyncDiagnostics.MatchesDeferredPublication(
                                  sessionId, digest, wire, status, CurrentSessionId(lobby),
                                  packageManifest?.Digest, settings.LordPackageManifest,
                                  settings.LordPackageStatus));
                    if (!current)
                    {
                        Shared.DevDiag.Log(() => "Lord-data deferred confirmation skipped: source=" +
                                source + ",session=" + sessionId + ",digest=" + digest +
                                ",reason=selection-or-lobby-changed.");
                        return;
                    }
                    LobbyModSettingsChangeOrigin origin =
                        GameXAMLManagerAPI.Instance.CurrentLobbyModSettingsChangeOrigin;
                    if (origin != LobbyModSettingsChangeOrigin.Local)
                        throw new InvalidOperationException(
                            "The Lord confirmation still has Modsettings change origin " + origin + ".");
                    // The Extender suppresses nested PropertyChanged broadcasts while it applies
                    // an incoming host setting. APIShared republishes the current personal values
                    // after that incoming update has returned.
                    settings.System_RequestPerPlayerSettingsPublish();
                    Shared.DevDiag.Log(() => "Lord-data deferred confirmation publication requested: source=" +
                            source + ",session=" + sessionId + ",digest=" + digest +
                            ",origin=" + origin +
                            ",status=" + (isSnapshot
                                ? LordDataSyncDiagnostics.DescribeStatus(status, digest)
                                : LordDataSyncDiagnostics.DescribePackageStatus(
                                    status, packageManifest)));
                }
                catch (Exception exception)
                {
                    Invalidate("Could not publish the selected Lord confirmation: " + exception.Message);
                    Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/QueueClientStatusPublication.deferred-confirmation-failed-source", "Lord-data deferred confirmation failed: source=" +
                        source + ",session=" + sessionId + ",digest=" + digest +
                        ",error=" + exception);
                }
            });
            if (!queued)
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/QueueClientStatusPublication.confirmation-scheduling-failed-source", "Lord-data confirmation scheduling failed: source=" +
                    source + ",session=" + sessionId + ",digest=" + digest +
                    ",dispatcherInitialized=" + UnityMainThreadDispatch.IsInitialized + ".");
            return queued;
        }

        private void OnSnapshotMutationRejected(int bytes) =>
            Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/OnSnapshotMutationRejected", "Lord-data snapshot setting write rejected by Modsettings ownership: " +
                "lobby=" + lobbyId + ",characters=" + bytes + ",localHost=" + GameNetworkAPI.IsLocalHost());

        private void LogMapTransition(bool realMultiplayer)
        {
            string signature = realMultiplayer + ":" + lobbyId + ":" + active?.Digest + ":" +
                settings.LordDataStatus;
            if (string.Equals(signature, lastMapTransitionDiagnostic, StringComparison.Ordinal))
                return;
            lastMapTransitionDiagnostic = signature;
            string TransitionMessage() => "Lord-data map transition: realMultiplayer=" + realMultiplayer +
                ",runtimeEnabled=" + activation.LordDataIntegration + "," +
                DescribeAcknowledgements(lobbyHumanSlots);
            if (realMultiplayer && activation.LordDataIntegration && NeedsLordStartGate &&
                active == null && packageManifest?.UseLocalValues != true)
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/LogMapTransition.no-acknowledged-host-snapshot", TransitionMessage() + ",problem=no acknowledged host snapshot at map initialization.");
            else if (realMultiplayer && activation.LordDataIntegration && NeedsLordStartGate &&
                packageManifest?.UseLocalValues != true && !AllKnownPlayersAcknowledged())
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/LogMapTransition.one-more-known-player", TransitionMessage() + ",problem=one or more known player acknowledgements are missing or stale.");
            else
                Shared.DevDiag.Log(TransitionMessage);
        }

        private bool AllKnownPlayersAcknowledged()
        {
            if (active == null)
                return false;
            string expected = "READY|" + active.Digest;
            if (!string.Equals(settings.LordDataStatus, expected, StringComparison.Ordinal))
                return false;
            return lobbyHumanSlots.All(id => string.Equals(
                id == lobbyLocalPlayerId ? settings.LordDataStatus :
                    id > 0 && id < settings.LordDataStatusData.Length
                        ? settings.LordDataStatusData[id] : null,
                expected, StringComparison.Ordinal));
        }

        private string DescribeAcknowledgements(IEnumerable<int> playerIds)
        {
            string expected = active?.Digest;
            return "lobby=" + lobbyId + ",expectedDigest=" + (expected ?? "none") +
                ",local=" + LordDataSyncDiagnostics.DescribeStatus(settings.LordDataStatus, expected) +
                ",players=[" + string.Join(";", (playerIds ?? Enumerable.Empty<int>()).Select(id =>
                    id + ":" + LordDataSyncDiagnostics.DescribeStatus(
                        id > 0 && id < settings.LordDataStatusData.Length
                            ? settings.LordDataStatusData[id] : null, expected))) + "]";
        }

        private string DescribePackageAcknowledgements(IEnumerable<int> playerIds)
        {
            if (packageManifest == null)
                return "packageManifest=absent";
            return "packageManifest=[" +
                LordDataSyncDiagnostics.DescribePackageMode(packageManifest) +
                "],packagePlayers=[" + string.Join(";", (playerIds ?? Enumerable.Empty<int>())
                    .Select(id => id + ":" + LordDataSyncDiagnostics.DescribePackageStatus(
                        id == lobbyLocalPlayerId ? settings.LordPackageStatus :
                            id > 0 && id < settings.LordPackageStatusData.Length
                                ? settings.LordPackageStatusData[id] : null,
                        packageManifest))) + "]";
        }

        private void LogHostGateSkip(FRONT_Multiplayer lobby, string source) => DiagHostGateSkip(lobby, source);

        // Development diagnostics (LordDataSyncCoordinator.DevDiag.cs, build.bat /devdiag only).
        partial void DiagMapApplied(LordDataSnapshot snapshot);
        partial void DiagMapEnded();
        partial void DiagSaveInitialization(MissionLifecycleNotification notification);
        partial void DiagSavePreparation(string path, LordDataSnapshot saved, LordPackageManifest manifest, bool ready);
        partial void DiagSaveArchive(string path, LordDataSnapshot saved, LordPackageManifest manifest, string result);
        partial void DiagFixesVerification(LordDataSnapshot snapshot, string source, string result);
        partial void DiagHostCapture(string source, LordDataSnapshot snapshot, FRONT_Multiplayer lobby);
        partial void DiagHostEcho(string wireJson);
        partial void DiagClientReceived(string wireJson);
        partial void DiagClientAccepting(LordDataSnapshot snapshot, ref bool newlyAccepted);
        partial void DiagClientAccepted(LordDataSnapshot snapshot);
        partial void DiagRemoteStatusChanged();
        partial void DiagHostGateSkip(FRONT_Multiplayer lobby, string source);
        partial void DiagResetSession();

        private string DescribeHostGate(FRONT_Multiplayer lobby) =>
            LordDataSyncDiagnostics.DescribeHostGate(
                lobby?.currentLobby != null,
                lobby?.currentLobby?.isHost == true,
                lobby?.singlePlayerCoop == true,
                ActiveLobbyMatches(lobby),
                ObservedLobbyMatches(lobby),
                HasRealLobbyMember(lobby),
                APIShared.GameModes.GameModeHelper.IsRealMultiplayer());

        private bool IsHostLobby(FRONT_Multiplayer lobby) =>
            LordDataSyncDiagnostics.IsHostLobby(
                lobby?.currentLobby != null,
                lobby?.currentLobby?.isHost == true,
                lobby?.singlePlayerCoop == true,
                ActiveLobbyMatches(lobby),
                ObservedLobbyMatches(lobby),
                HasRealLobbyMember(lobby));

        private static bool ActiveLobbyMatches(FRONT_Multiplayer lobby) =>
            lobby?.currentLobby != null &&
            Platform_Multiplayer.Instance?.activeLobby?.id.m_SteamID ==
                lobby.currentLobby.id.m_SteamID && lobby.currentLobby.id.m_SteamID != 0;

        private bool ObservedLobbyMatches(FRONT_Multiplayer lobby) =>
            lobbyId.HasValue && lobby?.currentLobby != null &&
            lobbyId.Value == lobby.currentLobby.id.m_SteamID;

        private static bool HasRealLobbyMember(FRONT_Multiplayer lobby) =>
            lobby?.currentLobby?.members?.Any(member => member != null &&
                !member.dummyToBeKicked && !member.SkirmishMember) == true;

        private static bool IsActiveAiSlot(FRONT_Multiplayer lobby, int playerId) =>
            lobby?.currentLobby?.members?.Any(member => member != null &&
                !member.dummyToBeKicked && member.SkirmishMember &&
                !member.SkirmishHumanMember &&
                lobby.currentLobby.getThisPlayerFromSteamID(member.id.m_SteamID) == playerId) == true;

        private static string DescribeLobbySelection(FRONT_Multiplayer lobby)
        {
            if (lobby?.AIVs == null)
                return "unavailable";
            return "[" + string.Join(";", lobby.AIVs.Take(8).Select((selected, index) =>
                selected == null ? (index + 1) + ":empty" :
                (index + 1) + ":builtIn=" + selected.builtInLord +
                ":lord=" + LordDataSyncDiagnostics.SafeLabel(selected.lordName) +
                ":config=" + LordDataSyncDiagnostics.SafeLabel(selected.lordConfig?.name))) + "]";
        }

        private void Invalidate(string message)
        {
            RecordPreparedSaveFailure(message);
            RefreshPresentation(null);
            try { fixes.Restore(); }
            catch (Exception exception)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "ExtendedData/LordDataSyncCoordinator/Invalidate", "Lord-data Fixes restore failed after sync error: " + exception);
            }
            active = null;
            activeFromSave = false;
            error = message ?? "Unknown Lord-data error.";
            ExtendedDataModDataApi.SetNetworkSnapshot(null, lobbyId.HasValue);
            settings.LordDataStatus = "ERROR|" + error;
        }

        private static string CurrentSessionId(FRONT_Multiplayer lobby) =>
            lobby.currentLobby.id.m_SteamID.ToString();

        public void Dispose()
        {
            RefreshPresentation(null);
            settings.LordDataSnapshotChanged -= OnSnapshotChanged;
            settings.LordPackageManifestChanged -= OnPackageManifestChanged;
            settings.LordDataLobbyChanged -= OnLobbyChanged;
            settings.LordDataRemoteStatusChanged -= OnRemoteStatusChanged;
            settings.LordDataSnapshotMutationRejected -= OnSnapshotMutationRejected;
            settings.LordDataLocalStatusChanged -= OnLocalStatusChanged;
            foreach (IDisposable subscription in subscriptions)
                subscription.Dispose();
            subscriptions.Clear();
            if (saveRegistered)
                ModSaveDataAPI.Instance.UnregisterModDataHandler(SaveIdentifier);
            fixes.Restore();
        }
    }
}
