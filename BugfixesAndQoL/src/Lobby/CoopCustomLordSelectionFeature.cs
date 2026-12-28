// Feature: Scrollable custom-lord partner selection for Vanilla's singleplayer Coop Trails.
using APIShared;
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using Noesis;
using SHCDESE.API;
using SHCDESE.API.Components.AI;
using SHCDESE.Interop;
using SHCDESE.NoesisUtil;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Reflection;

namespace BugfixesAndQoL
{
    internal sealed class CoopCustomLordSelectionFeature : INotifyPropertyChanged
    {
        private delegate void CoopMissionChangedDelegate(
            FRONT_Multiplayer self, int trailId, int missionId, bool resetOrderSwapped);
        private delegate void InitCoopGameDelegate(ulong steamId, string userName, string coaString);
        private delegate int[] GetCoopRowInfoDelegate(
            int row, int trailId, out ulong steamId, out string userName,
            out bool hidden, bool countHidden, out string coaString);
        private delegate bool GetCoopRowHiddenInfoDelegate(ulong steamId, out string userName);
        private delegate void CoopPopulateFriendsListDelegate(FRONT_Multiplayer self);
        private delegate void SetCoopRowDelegate(
            FRONT_Multiplayer self, int row, string name, ulong steamId,
            ImageSource avatar, bool hidden);
        private delegate void AiLordEnterDelegate(FRONT_Multiplayer self, string parameter);
        private delegate string GetComputerNameDelegate(int computerOpponent, int computerName);
        private delegate void RegisterSkirmishUserDelegate(
            int playerId, int lordType, int subType, int team);

        private static readonly BindingFlags AllStatic =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly BindingFlags AllInstance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const int PortraitColumns = 9;
        private const float PortraitLeft = 20f;
        private const float PortraitTop = 20f;
        private const float PortraitStep = 110f;
        private const float PortraitViewportHeight = 450f;
        private const float PortraitContentWidth = 1020f;
        private const string DeleteProgressButtonPrefix = "CoopDeleteProgress";
        private static int VanillaLordCount =>
            CoopCustomLordSelectionPolicy.CustomPartnerLordType - 1;
        private static readonly FieldInfo CoopInfoDictionaryField =
            RequireField(typeof(ConfigSettings), "coopInfoDict", AllStatic);
        private static readonly Type CoopRecordType =
            CoopInfoDictionaryField.FieldType.GetGenericArguments()[1];
        private static readonly FieldInfo CoopRecordUserNameField =
            RequireField(CoopRecordType, "userName", AllInstance);
        private static readonly FieldInfo CoopInfoListField =
            RequireField(typeof(ConfigSettings), "coopInfoList", AllStatic);
        private static readonly MethodInfo GetCoopFileNameMethod =
            RequireMethod(typeof(ConfigSettings), "GetCoopFileName", AllStatic);
        private static readonly FieldInfo CoopFriendSteamIdsField =
            RequireField(typeof(FRONT_Multiplayer), "coopFriendsSteamIDs", AllInstance);
        private static readonly FieldInfo CoopFriendHiddenField =
            RequireField(typeof(FRONT_Multiplayer), "coopFriendsRowHidden", AllInstance);
        private static readonly FieldInfo CoopFriendsPageField =
            RequireField(typeof(FRONT_Multiplayer), "coopFriendsPage", AllInstance);
        private static readonly FieldInfo CoopShowHiddenFriendsField =
            RequireField(typeof(FRONT_Multiplayer), "coopShowHiddenFriends", AllInstance);
        private static readonly FieldInfo SinglePlayerCoopAllyField =
            RequireField(typeof(FRONT_Multiplayer), "singlePlayerCoopAlly", AllInstance);
        private static readonly FieldInfo SelectedCoopMissionField =
            RequireField(typeof(FRONT_Multiplayer), "selectedCoopMissionID", AllInstance);
        private static readonly MethodInfo UpdateHostInfoMethod =
            RequireMethod(typeof(FRONT_Multiplayer), "UpdateHostInfo", AllInstance, typeof(bool));
        private static readonly MethodInfo SetCoopRowMethod =
            RequireMethod(
                typeof(FRONT_Multiplayer),
                "SetCoopRow",
                AllInstance,
                typeof(int), typeof(string), typeof(ulong), typeof(ImageSource), typeof(bool));

        private static CoopCustomLordSelectionFeature current;
        // Plans of the multiplayer Coop start currently inside Platform_Multiplayer.StartGame.
        private static Dictionary<int, CoopAiSlotPlan> activeCoopStartPlans;
        // Set by the installed AIV synchronization: true when the host's start transfers every candidate list.
        internal static Func<Platform_Multiplayer, bool> HostStartSynchronizesCandidates;

        private readonly ManualLogSource log;
        private readonly BugfixesAndQoLViewModel settings;
        private readonly ObservableCollection<CoopLordChoice> choices =
            new ObservableCollection<CoopLordChoice>();
        private readonly HashSet<Button> hookedCustomButtons = new HashSet<Button>();
        private readonly Dictionary<UserControl, Button[]> deleteButtonsByPage =
            new Dictionary<UserControl, Button[]>();
        private readonly Dictionary<Button, int> deleteButtonRows =
            new Dictionary<Button, int>();
        private readonly HashSet<Type> deleteButtonFailureTypes = new HashSet<Type>();

        // Published hooks are process-lifetime objects. These fields keep every delegate rooted.
        private Hook coopMissionChangedHook;
        private Hook initCoopGameHook;
        private Hook getCoopRowInfoHook;
        private Hook getCoopRowHiddenInfoHook;
        private Hook coopPopulateFriendsListHook;
        private Hook setCoopRowHook;
        private Hook aiLordEnterHook;
        private Hook getComputerNameHook;
        private Hook registerSkirmishUserHook;
        private CoopMissionChangedDelegate coopMissionChangedOriginal;
        private InitCoopGameDelegate initCoopGameOriginal;
        private GetCoopRowInfoDelegate getCoopRowInfoOriginal;
        private GetCoopRowHiddenInfoDelegate getCoopRowHiddenInfoOriginal;
        private CoopPopulateFriendsListDelegate coopPopulateFriendsListOriginal;
        private SetCoopRowDelegate setCoopRowOriginal;
        private AiLordEnterDelegate aiLordEnterOriginal;
        private GetComputerNameDelegate getComputerNameOriginal;
        private RegisterSkirmishUserDelegate registerSkirmishUserOriginal;

        private FRONT_Multiplayer owner;
        private string selectedLordName = string.Empty;
        private string selectedDisplayName = string.Empty;
        private TextureSource selectedPortrait;
        private bool customSelectionActive;
        private bool initialized;
        private ICoopAiStartPreviewCapability coopAiPreview;

        internal CoopCustomLordSelectionFeature(
            ManualLogSource log,
            BugfixesAndQoLViewModel settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public ObservableCollection<CoopLordChoice> Choices => choices;

        internal void Initialize()
        {
            if (initialized)
                return;

            Hook pendingMission = null;
            Hook pendingInit = null;
            Hook pendingRow = null;
            Hook pendingHidden = null;
            Hook pendingPopulate = null;
            Hook pendingSetCoopRow = null;
            Hook pendingEnter = null;
            Hook pendingComputerName = null;
            Hook pendingRegisterSkirmishUser = null;
            try
            {
                pendingMission = InstallHook(
                    RequireMethod(typeof(FRONT_Multiplayer), nameof(FRONT_Multiplayer.CoopMissionChanged),
                        AllInstance, typeof(int), typeof(int), typeof(bool)),
                    (CoopMissionChangedDelegate)CoopMissionChangedHook,
                    out coopMissionChangedOriginal);
                pendingInit = InstallHook(
                    RequireMethod(typeof(ConfigSettings), nameof(ConfigSettings.InitCoopGame), AllStatic,
                        typeof(ulong), typeof(string), typeof(string)),
                    (InitCoopGameDelegate)InitCoopGameHook,
                    out initCoopGameOriginal);
                pendingRow = InstallHook(
                    RequireMethod(typeof(ConfigSettings), nameof(ConfigSettings.getCoopRowInfo), AllStatic,
                        typeof(int), typeof(int), typeof(ulong).MakeByRefType(),
                        typeof(string).MakeByRefType(), typeof(bool).MakeByRefType(),
                        typeof(bool), typeof(string).MakeByRefType()),
                    (GetCoopRowInfoDelegate)GetCoopRowInfoHook,
                    out getCoopRowInfoOriginal);
                pendingHidden = InstallHook(
                    RequireMethod(typeof(ConfigSettings), nameof(ConfigSettings.getCoopRowHiddenInfo), AllStatic,
                        typeof(ulong), typeof(string).MakeByRefType()),
                    (GetCoopRowHiddenInfoDelegate)GetCoopRowHiddenInfoHook,
                    out getCoopRowHiddenInfoOriginal);
                pendingPopulate = InstallHook(
                    RequireMethod(typeof(FRONT_Multiplayer), "CoopPopulateFriendsList", AllInstance),
                    (CoopPopulateFriendsListDelegate)CoopPopulateFriendsListHook,
                    out coopPopulateFriendsListOriginal);
                pendingSetCoopRow = InstallHook(
                    SetCoopRowMethod,
                    (SetCoopRowDelegate)SetCoopRowHook,
                    out setCoopRowOriginal);
                pendingEnter = InstallHook(
                    RequireMethod(typeof(FRONT_Multiplayer), nameof(FRONT_Multiplayer.AILordEnter),
                        AllInstance, typeof(string)),
                    (AiLordEnterDelegate)AiLordEnterHook,
                    out aiLordEnterOriginal);
                pendingComputerName = InstallHook(
                    RequireMethod(typeof(OnScreenText), nameof(OnScreenText.getComputerName),
                        AllStatic, typeof(int), typeof(int)),
                    (GetComputerNameDelegate)GetComputerNameHook,
                    out getComputerNameOriginal);
                pendingRegisterSkirmishUser = InstallHook(
                    RequireMethod(typeof(EngineInterface), nameof(EngineInterface.RegisterSkirmishUser),
                        AllStatic, typeof(int), typeof(int), typeof(int), typeof(int)),
                    (RegisterSkirmishUserDelegate)RegisterSkirmishUserHook,
                    out registerSkirmishUserOriginal);

                // APIShared owns Vanilla's Coop default-castle upload; this feature supplies plans to it.
                // The registration is permanent, so it happens after every rollback-capable step.
                if (!ApiShared.ForMod(BugfixesAndQoLPlugin.PluginGuid).TryGetCoopAiStartImport(
                        out ICoopAiStartImportCapability coopImport, out NativeCapabilityDiagnostic diagnostic) ||
                    !coopImport.TryRegisterProvider("BugfixesAndQoL.CoopLordSelection", ProvideCoopAiStart, out diagnostic))
                    throw new InvalidOperationException("APIShared Coop AI start import unavailable: " + diagnostic?.Reason);
                coopAiPreview = coopImport as ICoopAiStartPreviewCapability;

                coopMissionChangedHook = pendingMission;
                initCoopGameHook = pendingInit;
                getCoopRowInfoHook = pendingRow;
                getCoopRowHiddenInfoHook = pendingHidden;
                coopPopulateFriendsListHook = pendingPopulate;
                setCoopRowHook = pendingSetCoopRow;
                aiLordEnterHook = pendingEnter;
                getComputerNameHook = pendingComputerName;
                registerSkirmishUserHook = pendingRegisterSkirmishUser;
                GameXAMLManagerAPI.Instance.RegisterBinding("CoopCustomLordSelectionHost", this);
                current = this;
                initialized = true;
            }
            catch
            {
                // Only a not-yet-published installation candidate may be rolled back.
                pendingRegisterSkirmishUser?.Dispose();
                pendingComputerName?.Dispose();
                pendingEnter?.Dispose();
                pendingSetCoopRow?.Dispose();
                pendingPopulate?.Dispose();
                pendingHidden?.Dispose();
                pendingRow?.Dispose();
                pendingInit?.Dispose();
                pendingMission?.Dispose();
                throw;
            }

            Shared.DebugLogHelper.LogDebug(log, "Bugfixes and QoL Coop custom-lord selection initialized.");
        }

        internal void ApplySetting()
        {
            if (owner == null || !MainViewModel.viewModelLoaded)
                return;

            if (MainViewModel.Instance.Show_CoopAIAllyPanel)
                RefreshChoices(owner);
            else if (FRONT_Multiplayer.coopGame)
                CoopPopulateFriendsListHook(owner);
            RefreshDeleteButtonVisibility(owner);
        }

        internal static void OnMultiplayerButtonStarting(FRONT_Multiplayer self, string command)
        {
            CoopCustomLordSelectionFeature feature = current;
            if (feature == null)
                return;

            if (feature.settings.EnableMod && self?.singlePlayerCoop == true && !self.closePanelDisplayed &&
                FRONT_Multiplayer.coopGame && !FRONT_Multiplayer.customCoopGame &&
                string.Equals(command, "COOP_START", StringComparison.Ordinal) && self.AIVs?.Length == 8 &&
                self.currentLobby?.members != null && self.currentLobby.this_player_to_SteamID_mapping?.Length == 8)
                Shared.CoopAiStartPlanFactory.PrepareDirectPartner(self.currentLobby, self.AIVs, FRONT_Multiplayer.coopGame);

            if (string.Equals(command, "CoopSinglePlayer", StringComparison.Ordinal))
                feature.ClearSelection("new Coop run");
            else if (string.Equals(command, "CoopKick", StringComparison.Ordinal) ||
                     string.Equals(command, "CoopLeave", StringComparison.Ordinal))
                feature.ClearSelection(command);
        }

        internal static void OnMultiplayerButtonCompleted(FRONT_Multiplayer self, string command)
        {
            if (string.Equals(command, "CoopSinglePlayer", StringComparison.Ordinal))
                current?.RefreshChoices(self);
        }

        internal static void OnMultiplayerUpdated(FRONT_Multiplayer self)
        {
            current?.UpdateCoopSelectionUi(self);
        }

        private void RequestProgressDeletion(FRONT_Multiplayer self, int rowIndex)
        {
            if (!EnhancementsEnabled || self == null || !FRONT_Multiplayer.coopGame ||
                FRONT_Multiplayer.customCoopGame)
            {
                return;
            }

            ulong[] steamIds = CoopFriendSteamIdsField.GetValue(self) as ulong[];
            if (steamIds == null || rowIndex < 0 || rowIndex >= steamIds.Length || steamIds[rowIndex] == 0UL)
                return;

            ulong partnerId = steamIds[rowIndex];
            string rawName;
            if (partnerId == CoopCustomLordSelectionPolicy.SharedProgressId)
                rawName = GetStoredCustomDisplayName();
            else
                getCoopRowHiddenInfoOriginal(partnerId, out rawName);
            string partnerName = CoopCustomLordSelectionPolicy.FormatHistoryName(
                rawName,
                partnerId,
                enhancementsEnabled: true);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/RequestProgressDeletion.delete-clicked-row-partner", $"Bugfixes and QoL Coop progress delete clicked: row={rowIndex + 1}, partnerId={partnerId}.");
            HUD_ConfirmationPopup.ShowConfirmationMessage(
                SerpLocalization.Get("BugfixesAndQoL.CoopDeleteProgressTitle"),
                () =>
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/RequestProgressDeletion.deletion-confirmed-row-partner", $"Bugfixes and QoL Coop progress deletion confirmed: row={rowIndex + 1}, partnerId={partnerId}.");
                    DeleteProgressConfirmed(self, rowIndex, partnerId);
                },
                () => Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/RequestProgressDeletion.deletion-cancelled-row-partner", $"Bugfixes and QoL Coop progress deletion cancelled: row={rowIndex + 1}, partnerId={partnerId}."),
                SerpLocalization.Get(
                    "BugfixesAndQoL.CoopDeleteProgressMessage",
                    "PartnerName",
                    partnerName),
                // Coop Trails are hosted inside FRONT_Multiplayer. The normal confirmation
                // layer is behind that page, so this dialog must use its MP overlay.
                MPConf: true);
        }

        private void DeleteProgressConfirmed(FRONT_Multiplayer self, int rowIndex, ulong partnerId)
        {
            IDictionary dictionary = null;
            IList orderedRecords = null;
            object record = null;
            int orderedIndex = -1;
            string coopFilePath = null;
            byte[] savedFile = null;
            bool fileExisted = false;
            try
            {
                ulong[] steamIds = CoopFriendSteamIdsField.GetValue(self) as ulong[];
                if (steamIds == null || rowIndex < 0 || rowIndex >= steamIds.Length)
                {
                    throw new InvalidOperationException("The selected Coop history row changed before confirmation.");
                }

                dictionary = CoopInfoDictionaryField.GetValue(null) as IDictionary;
                orderedRecords = CoopInfoListField.GetValue(null) as IList;
                record = dictionary?[partnerId];
                orderedIndex = orderedRecords?.IndexOf(record) ?? -1;
                if (!CoopCustomLordSelectionPolicy.CanConfirmProgressDeletion(
                    partnerId,
                    steamIds[rowIndex],
                    record != null,
                    orderedIndex >= 0))
                {
                    throw new InvalidOperationException(
                        "The selected Coop progress record changed before confirmation.");
                }

                coopFilePath = GetCoopFileNameMethod.Invoke(null, null) as string;
                if (string.IsNullOrWhiteSpace(coopFilePath))
                    throw new InvalidOperationException("Vanilla did not provide a Coop progress file path.");
                fileExisted = Shared.RuntimeFiles.Exists(coopFilePath);
                if (fileExisted)
                    savedFile = Shared.RuntimeFiles.ReadAllBytes(coopFilePath);

                dictionary.Remove(partnerId);
                orderedRecords.RemoveAt(orderedIndex);
                if (dictionary.Count == 0)
                {
                    if (Shared.RuntimeFiles.Exists(coopFilePath))
                        Shared.RuntimeFiles.Delete(coopFilePath);
                    if (Shared.RuntimeFiles.Exists(coopFilePath))
                        throw new IOException("The empty Coop progress file could not be removed.");
                }
                else
                {
                    ConfigSettings.SaveCoop();
                    if (!Shared.RuntimeFiles.Exists(coopFilePath) || CoopFileContainsPartner(coopFilePath, partnerId))
                        throw new IOException("Vanilla did not persist the Coop progress deletion.");
                }

                ResetHistoryNavigation(self);
                if (partnerId == CoopCustomLordSelectionPolicy.SharedProgressId)
                    ClearSelection("shared Coop progress deleted");
                CoopPopulateFriendsListHook(self);
                    Shared.DebugLogHelper.LogInfo(
                        log,
                        $"Bugfixes and QoL deleted Coop progress for partner ID {partnerId}.");
            }
            catch (Exception ex)
            {
                try
                {
                    if (dictionary != null && record != null && !dictionary.Contains(partnerId))
                        dictionary.Add(partnerId, record);
                    if (orderedRecords != null && record != null && !orderedRecords.Contains(record))
                    {
                        int restoreIndex = Math.Max(0, Math.Min(orderedIndex, orderedRecords.Count));
                        orderedRecords.Insert(restoreIndex, record);
                    }
                    if (!string.IsNullOrWhiteSpace(coopFilePath))
                    {
                        if (fileExisted && savedFile != null)
                            Shared.RuntimeFiles.WriteAllBytes(coopFilePath, savedFile);
                        else if (!fileExisted && Shared.RuntimeFiles.Exists(coopFilePath))
                            Shared.RuntimeFiles.Delete(coopFilePath);
                    }
                }
                catch (Exception rollbackException)
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/DeleteProgressConfirmed.roll-back-failed-coop", "Could not roll back the failed Coop progress deletion: " + rollbackException);
                }

                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/DeleteProgressConfirmed.delete-coop-progress", "Could not delete Coop progress: " + ex);
                ShowMultiplayerConfirmationOkMessage(
                    SerpLocalization.Get("BugfixesAndQoL.CoopDeleteProgressErrorTitle"),
                    SerpLocalization.Get("BugfixesAndQoL.CoopDeleteProgressErrorMessage"));
            }
        }

        private static void ShowMultiplayerConfirmationOkMessage(string title, string message)
        {
            // Vanilla has no MPConf overload for its message-bearing OK dialog. Configure all
            // popup instances first, then move visibility to FRONT_Multiplayer's overlay.
            HUD_ConfirmationPopup.ShowConfirmationOKMessage(title, () => { }, message);
            MainViewModel.Instance.Show_HUD_Confirmation = false;
            MainViewModel.Instance.Show_HUD_ConfirmationMP = true;
            MainViewModel.Instance.FrontEndMenu.UpdateFrontMenuPopupScale();
        }

        private static bool CoopFileContainsPartner(string path, ulong partnerId)
        {
            string prefix = partnerId + ":";
            foreach (string line in Shared.RuntimeFiles.ReadLines(path))
            {
                if (line.StartsWith(prefix, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private void ResetHistoryNavigation(FRONT_Multiplayer self)
        {
            CoopFriendsPageField.SetValue(self, 0);
            CoopShowHiddenFriendsField.SetValue(self, false);
            bool hasHidden = ConfigSettings.getCoopTrailCount(countHidden: true) !=
                ConfigSettings.getCoopTrailCount(countHidden: false);
            UpdateShowHiddenControl(FRONT_CoopTrail1.Instance, hasHidden);
            UpdateShowHiddenControl(FRONT_CoopTrail2.Instance, hasHidden);
            UpdateShowHiddenControl(FRONT_CoopTrail3.Instance, hasHidden);
            UpdateShowHiddenControl(FRONT_CoopTrail4.Instance, hasHidden);
        }

        private static void UpdateShowHiddenControl(FrameworkElement trailView, bool hasHidden)
        {
            if (!(trailView?.FindName("ShowHidden") is ToggleButton toggle))
                return;
            toggle.IsChecked = false;
            toggle.Visibility = hasHidden ? Visibility.Visible : Visibility.Hidden;
        }

        internal static bool TryHandleSkirmishAiAddClick(FRONT_Multiplayer self, string parameter)
        {
            CoopCustomLordSelectionFeature feature = current;
            if (feature == null || !int.TryParse(parameter, out int lordType))
                return false;

            if (lordType == CoopCustomLordSelectionPolicy.CustomPartnerLordType)
                return feature.TryRestoreFromContinuation(self);

            if (lordType >= 0 && lordType < CoopCustomLordSelectionPolicy.CustomPartnerLordType &&
                FRONT_Multiplayer.coopGame)
            {
                feature.ClearSelection("Vanilla Coop partner selected");
            }
            return false;
        }

        private void RefreshChoices(FRONT_Multiplayer self)
        {
            owner = self;
            if (CustomisationFileManager.Instance.filesChanged)
                CustomisationFileManager.Instance.BuildFileLists();

            UnhookCustomButtons();
            choices.Clear();
            if (settings.EnableMod && settings.EnableCustomLordListEnhancements)
            {
                foreach (CustomisationFileManager.CustomLord lord in CustomisationFileManager.Instance.GetCustomLords())
                {
                    if (!CustomLordLobbyUtility.IsValid(lord))
                        continue;
                    CustomisationFileManager.CustomLord captured = lord;
                    int portraitIndex = VanillaLordCount + choices.Count;
                    choices.Add(new CoopLordChoice(
                        captured,
                        lord.image,
                        lord.lordDisplayName ?? lord.lordName,
                        PortraitLeft + portraitIndex % PortraitColumns * PortraitStep,
                        PortraitTop + portraitIndex / PortraitColumns * PortraitStep,
                        () => SelectCustom(captured)));
                }
            }

            OnPropertyChanged(nameof(Choices));
            UpdateCoopSelectionUi(self);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/RefreshChoices", () => $"Bugfixes and QoL refreshed Coop partner choices: count={choices.Count}, customEnabled={settings.EnableMod && settings.EnableCustomLordListEnhancements}.");
        }

        private void SelectCustom(CustomisationFileManager.CustomLord lord) =>
            SelectCustom(lord, requireOpenPanel: true);

        private void SelectCustom(
            CustomisationFileManager.CustomLord lord,
            bool requireOpenPanel)
        {
            FRONT_Multiplayer self = owner;
            bool canSelect = requireOpenPanel
                ? CoopCustomLordSelectionPolicy.CanSelect(
                    settings.EnableMod && settings.EnableCustomLordListEnhancements,
                    FRONT_Multiplayer.coopGame,
                    FRONT_Multiplayer.customCoopGame,
                    MainViewModel.Instance.Show_CoopAIAllyPanel,
                    self?.currentLobby?.isHost == true,
                    self?.currentLobby?.CountHumanPlayers() ?? 0)
                : FRONT_Multiplayer.coopGame && !FRONT_Multiplayer.customCoopGame &&
                  self?.currentLobby?.isHost == true && self.currentLobby.CountHumanPlayers() == 1;
            if (!canSelect || !CustomLordLobbyUtility.IsValid(lord))
                return;

            try
            {
                // Vanilla team IDs are zero-based; its Coop ally is explicitly assigned team 1.
                Platform_Multiplayer.MPLobbyMember member = CustomLordLobbyUtility.AddAndInitialize(
                    self, lord, forcedTeam: 1, out int playerId);
                if (playerId != 2)
                {
                    Platform_Multiplayer.Instance.kickSkirmishPlayer(member.GetSteamID());
                    CustomLordLobbyUtility.UpdateSteamMappings(self);
                    throw new InvalidOperationException("The Coop custom lord did not occupy player slot 2.");
                }

                selectedLordName = lord.lordName;
                selectedDisplayName = string.IsNullOrWhiteSpace(lord.lordDisplayName)
                    ? lord.lordName
                    : lord.lordDisplayName;
                selectedPortrait = lord.image;
                customSelectionActive = true;
                self.singlePlayerCoop = true;
                SinglePlayerCoopAllyField.SetValue(
                    self,
                    (ulong)CoopCustomLordSelectionPolicy.CustomPartnerLordType);
                MainViewModel.Instance.Show_CoopAIAllyPanel = false;
                MainViewModel.Instance.Show_CoopMapIcons = true;
                MainViewModel.Instance.Show_CoopHostJoinedPane = true;
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/SelectCustom.selected-coop-custom-lord", $"Bugfixes and QoL selected Coop custom lord '{selectedLordName}' in player slot 2.");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/SelectCustom.could-not-select-coop", "Could not select the Coop custom lord: " + ex);
                ShowMissingLordMessage();
            }
        }

        private bool TryRestoreFromContinuation(FRONT_Multiplayer self)
        {
            if (!FRONT_Multiplayer.coopGame || FRONT_Multiplayer.customCoopGame || self?.currentLobby == null)
                return false;

            if (!TryResolveSelectedLord(out CustomisationFileManager.CustomLord lord))
            {
                ShowMissingLordMessage();
                return true;
            }

            RefreshChoices(self);
            SelectCustom(lord, requireOpenPanel: false);
            return true;
        }

        private void CoopMissionChangedHook(
            FRONT_Multiplayer self,
            int trailId,
            int missionId,
            bool resetOrderSwapped)
        {
            if (!IsActiveCustomContext(self))
            {
                coopMissionChangedOriginal(self, trailId, missionId, resetOrderSwapped);
                return;
            }

            if (!TryResolveSelectedLord(out CustomisationFileManager.CustomLord lord))
            {
                ShowMissingLordMessage();
                return;
            }

            coopMissionChangedOriginal(self, trailId, missionId, resetOrderSwapped);
            try
            {
                RestorePartnerAfterMissionChange(self, lord);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/CoopMissionChangedHook", "Could not restore the Coop custom lord after mission change: " + ex);
                ShowMissingLordMessage();
            }
        }

        private void RestorePartnerAfterMissionChange(
            FRONT_Multiplayer self,
            CustomisationFileManager.CustomLord lord)
        {
            CustomLordLobbyUtility.ConfigureExistingCoopPartner(self.currentLobby, self.AIVs, lord);
            UpdateHostInfoMethod.Invoke(self, new object[] { false });
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
            {
                // Keep captures inside the enabled scope; otherwise the compiler can allocate them before the guard.
                var diagnosticLord = @lord;
                Shared.DebugLogHelper.LogDebugLimited(log, "coop-custom-partner-restored", () => $"Bugfixes and QoL configured Coop custom lord '{diagnosticLord.lordName}' in Vanilla's existing player slot 2.");
            }
        }

        private string GetComputerNameHook(int computerOpponent, int computerName)
        {
            FRONT_Multiplayer self = MainViewModel.viewModelLoaded
                ? MainViewModel.Instance.FRONTMultiplayer
                : null;
            if (TryGetActiveCustomPartner(self, out Platform_Multiplayer.MPLobbyMember partner) &&
                CoopCustomLordSelectionPolicy.ShouldOverridePreviewName(
                    true,
                    computerOpponent,
                    computerName,
                    partner.GetLordType(),
                    partner.GetLordSubType()))
            {
                return !string.IsNullOrWhiteSpace(selectedDisplayName)
                    ? selectedDisplayName
                    : selectedLordName;
            }

            return getComputerNameOriginal(computerOpponent, computerName);
        }

        private void RegisterSkirmishUserHook(
            int playerId,
            int lordType,
            int subType,
            int team)
        {
            FRONT_Multiplayer self = MainViewModel.viewModelLoaded
                ? MainViewModel.Instance.FRONTMultiplayer
                : null;
            if (!IsActiveCustomContext(self) || playerId != 2)
            {
                registerSkirmishUserOriginal(playerId, lordType, subType, team);
                return;
            }

            if (!TryGetActiveCustomPartner(self, out Platform_Multiplayer.MPLobbyMember partner))
            {
                throw CreatePartnerRegistrationFailure(
                    "Cannot register the Coop custom lord because its player-slot identity is missing or inconsistent.",
                    playerId, lordType, subType, team);
            }
            if (!CoopCustomLordSelectionPolicy.ShouldSecurePartnerRegistration(
                    true,
                    playerId,
                    lordType,
                    subType,
                    partner.GetLordType(),
                    partner.GetLordSubType()))
            {
                throw CreatePartnerRegistrationFailure(
                    "Cannot register the Coop custom lord because Vanilla supplied a different slot-2 lord identity.",
                    playerId, lordType, subType, team);
            }

            Platform_Multiplayer.MPLobbyMember player =
                self.currentLobby.GetLobbyMemberFromThis_PlayerID(1);
            if (player == null)
            {
                throw CreatePartnerRegistrationFailure(
                    "Cannot register the Coop custom lord because Vanilla player slot 1 is missing.",
                    playerId, lordType, subType, team);
            }

            int playerTeam = self.currentLobby.getTeam(player);
            int playerTeamMemberCount = playerTeam < 0
                ? 0
                : self.currentLobby.CountTeamMembers(playerTeam);
            if (!CoopCustomLordSelectionPolicy.TryResolveEffectiveCoopTeam(
                    playerTeam,
                    playerTeamMemberCount,
                    out int effectiveTeam))
            {
                throw CreatePartnerRegistrationFailure(
                    "Cannot register the Coop custom lord because Vanilla's player team is invalid.",
                    playerId, lordType, subType, team);
            }

            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/RegisterSkirmishUserHook", $"Bugfixes and QoL registering Coop custom lord: playerId={playerId}, lordType={lordType}, subType={subType}, lobbyTeam={self.currentLobby.getTeam(partner)}, requestedTeam={team}, playerTeam={playerTeam}, playerTeamMembers={playerTeamMemberCount}, effectiveTeam={effectiveTeam}.");
            registerSkirmishUserOriginal(playerId, lordType, subType, effectiveTeam);
        }

        private InvalidOperationException CreatePartnerRegistrationFailure(
            string message,
            int playerId,
            int lordType,
            int subType,
            int requestedTeam)
        {
            Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/CreatePartnerRegistrationFailure", $"Bugfixes and QoL: {message} playerId={playerId}, lordType={lordType}, subType={subType}, requestedTeam={requestedTeam}.");
            return new InvalidOperationException(message);
        }

        private bool TryGetActiveCustomPartner(
            FRONT_Multiplayer self,
            out Platform_Multiplayer.MPLobbyMember partner)
        {
            partner = null;
            if (!IsActiveCustomContext(self) || self.currentLobby == null)
                return false;

            partner = self.currentLobby.GetLobbyMemberFromThis_PlayerID(2);
            if (partner == null ||
                partner.GetLordType() != CoopCustomLordSelectionPolicy.CustomPartnerLordType ||
                string.IsNullOrWhiteSpace(selectedLordName) ||
                !string.Equals(
                    partner.customLordName,
                    selectedLordName,
                    StringComparison.OrdinalIgnoreCase))
            {
                partner = null;
                return false;
            }
            return true;
        }

        // Supplies APIShared's Coop AI start import. Runs on the Unity thread inside the native multiplayer
        // initialization, before Vanilla's AI upload loop; only already prepared in-memory state is read.
        private CoopAiStartContribution ProvideCoopAiStart(CoopAiStartRequest request)
        {
            if (!initialized || !EnhancementsEnabled)
                return null;
            // Multiplayer: the snapshot every peer took at Platform_Multiplayer.StartGame.
            Dictionary<int, CoopAiSlotPlan> snapshot = activeCoopStartPlans;
            if (snapshot != null)
                return new CoopAiStartContribution(new List<CoopAiSlotPlan>(snapshot.Values));

            FRONT_Multiplayer self = MainViewModel.viewModelLoaded
                ? MainViewModel.Instance.FRONTMultiplayer
                : null;
            if (self?.currentLobby == null || self.AIVs == null)
                return null;
            if (request.IsPreview && !self.singlePlayerCoop && request.CoopTrail > 0)
                return PreviewMultiplayerCoopStart(self);
            int selectedAllyLordType = checked((int)(ulong)SinglePlayerCoopAllyField.GetValue(self));
            if (self.singlePlayerCoop)
                Shared.CoopAiStartPlanFactory.ValidateLobby(self.currentLobby, self.AIVs, FRONT_Multiplayer.coopGame);
            var plans = new List<CoopAiSlotPlan>();
            foreach (Platform_Multiplayer.MPLobbyMember member in self.currentLobby.members)
            {
                if (!Shared.CoopAiStartPlanFactory.IsAiMember(self.currentLobby, member, FRONT_Multiplayer.coopGame))
                    continue;
                int playerId = self.currentLobby.getThisPlayerFromSteamID(member.GetSteamID());
                int lordType = member.GetLordType();
                if (playerId < 2 || playerId > self.AIVs.Length)
                    continue;
                FRONT_Multiplayer.MPAIVInfo selectedInfo = self.AIVs[playerId - 1];
                CoopAiSlotPlan plan = null;
                if (CoopCustomLordSelectionPolicy.ShouldUseSelectedCoopAiv(
                        FRONT_Multiplayer.coopGame,
                        FRONT_Multiplayer.customCoopGame,
                        self.singlePlayerCoop,
                        selectedInfo?.lordType == lordType,
                        selectedInfo != null && (!selectedInfo.builtInLord ||
                            (!selectedInfo.builtIn && (selectedInfo.community || selectedInfo.historical || selectedInfo.aivs?.Count > 0))),
                        playerId))
                {
                    plan = self.singlePlayerCoop
                        ? Shared.CoopAiStartPlanFactory.Create(selectedInfo, playerId, lordType, -1, null, true)
                        : CreateTransmittedPlan(self.currentLobby, playerId, lordType, null, false);
                }
                else if (CoopCustomLordSelectionPolicy.ShouldReplaceDefaultAiv(
                        FRONT_Multiplayer.coopGame,
                        FRONT_Multiplayer.customCoopGame,
                        self.singlePlayerCoop,
                        customSelectionActive,
                        selectedAllyLordType,
                        lordType,
                        playerId) &&
                    selectedInfo != null &&
                    string.Equals(selectedInfo.lordName, selectedLordName, StringComparison.OrdinalIgnoreCase) &&
                    selectedInfo.aivs?.Count > 0)
                {
                    plan = Shared.CoopAiStartPlanFactory.Create(selectedInfo, playerId, lordType, -1, null, true);
                }
                if (plan != null)
                    plans.Add(plan);
            }
            return plans.Count == 0 ? null : new CoopAiStartContribution(plans);
        }

        // The existing final managed start hook also covers restart paths that bypass the Play button.
        internal static bool TryValidateLocalCoopStart(FRONT_Multiplayer self)
        {
            CoopCustomLordSelectionFeature feature = current;
            if (feature?.EnhancementsEnabled != true || self?.singlePlayerCoop != true ||
                !FRONT_Multiplayer.coopGame || FRONT_Multiplayer.customCoopGame) return true;
            try
            {
                if (feature.IsActiveCustomContext(self))
                    CustomLordLobbyUtility.ValidateSelectedCoopPartner(
                        self.currentLobby, self.AIVs, feature.selectedLordName);
                Shared.CoopAiStartPlanFactory.ValidateLobby(self.currentLobby, self.AIVs, FRONT_Multiplayer.coopGame);
                var expected = new List<CoopAiSlotPlan>();
                foreach (Platform_Multiplayer.MPLobbyMember member in self.currentLobby.members)
                {
                    if (!Shared.CoopAiStartPlanFactory.IsAiMember(self.currentLobby, member, FRONT_Multiplayer.coopGame)) continue;
                    int id = self.currentLobby.getThisPlayerFromSteamID(member.GetSteamID());
                    CoopAiSlotPlan plan = Shared.CoopAiStartPlanFactory.Create(self.AIVs[id - 1], id,
                        member.GetLordType(), -1, null, true);
                    if (plan != null) expected.Add(plan);
                }
                if (feature.coopAiPreview == null)
                {
                    if (expected.Count == 0) return true;
                    throw new Shared.CoopAiSelectionException("MissingImportPlan", expected[0].PlayerId, "preview unavailable");
                }
                // A restarted lobby leaves its Coop coordinates at CLR defaults.
                // Read the same selected frontend coordinates as Vanilla's start.
                int missionIndex = SelectedCoopMissionField.FieldType == typeof(int)
                    ? (int)SelectedCoopMissionField.GetValue(self) : -1;
                if (!CoopCustomLordSelectionPolicy.TryResolveCoopStartIdentity(
                    FrontendMenus.CurrentSelectedTrail, missionIndex, out int coopTrail, out int coopMission))
                    throw new Shared.CoopAiSelectionException("ImportPlanMismatch", 0,
                        "selected Coop start identity is unavailable");
                if (!feature.coopAiPreview.TryPreview(coopTrail,
                    coopMission, out CoopAiStartPreview preview, out NativeCapabilityDiagnostic diagnostic))
                    throw new Shared.CoopAiSelectionException("ImportPlanMismatch", 0, diagnostic?.Reason ?? "preview unavailable");
                if (!preview.Succeeded)
                    throw new Shared.CoopAiSelectionException("ImportPlanMismatch", 0, preview.Failure);
                foreach (CoopAiSlotPlan plan in expected)
                    Shared.CoopAiStartPlanFactory.RequirePlan(plan, preview.PlanFor(plan.PlayerId), true);
                return true;
            }
            catch (Shared.CoopAiSelectionException failure)
            {
                Shared.DebugLogHelper.LogErrorLimited(feature.log, "coop-ai-launch-validation",
                    "Blocked Coop start: trail=" + (self.currentLobby?.coopTrailID + 1) +
                    ", mission=" + self.currentLobby?.coopSelectedMission + ", route=" +
                    (MissionRestart.IsInProgress ? "restart" : FRONT_Multiplayer.skirmishGame ? "customize" : "direct") + "; " + failure +
                    "; selections=[" + Shared.CoopAiStartPlanFactory.DescribeLobby(self.currentLobby, self.AIVs, FRONT_Multiplayer.coopGame) + "]");
                HUD_ConfirmationPopup.ShowConfirmationOKMessage(SerpLocalization.Get("CoopAi.StartBlocked"), () => { },
                    SerpLocalization.Get("CoopAi.Error." + failure.Code).Replace("{Player}", failure.PlayerId.ToString()));
                MainViewModel.Instance.Show_HUD_Confirmation = false;
                MainViewModel.Instance.Show_HUD_ConfirmationMP = true;
                return false;
            }
        }

        // Host-side preview of BeginCoopStart: every AI slot from the host's selection, which its lobby data and
        // the AIV synchronization manifest transmit. A slot is complete only when the host start will transfer
        // its candidate list; otherwise every peer knows Vanilla's single candidate.
        private static CoopAiStartContribution PreviewMultiplayerCoopStart(FRONT_Multiplayer self)
        {
            Platform_Multiplayer platform = Platform_Multiplayer.Instance;
            if (current?.EnhancementsEnabled != true || self.currentLobby?.isHost != true)
                return null;
            bool synchronized = HostStartSynchronizesCandidates?.Invoke(platform) == true;
            var plans = new List<CoopAiSlotPlan>();
            foreach (Platform_Multiplayer.MPLobbyMember member in self.currentLobby.members)
            {
                if (!Shared.CoopAiStartPlanFactory.IsAiMember(self.currentLobby, member, FRONT_Multiplayer.coopGame))
                    continue;
                int playerId = self.currentLobby.getThisPlayerFromSteamID(member.GetSteamID());
                if (playerId < 2 || playerId > 8 || playerId > self.AIVs.Length)
                    throw new InvalidOperationException("Custom Coop Trail has an invalid AI player slot.");
                FRONT_Multiplayer.MPAIVInfo info = self.AIVs[playerId - 1];
                bool complete = synchronized && (info?.aivs?.Count ?? 0) > 1;
                CoopAiSlotPlan plan = Shared.CoopAiStartPlanFactory.Create(info, playerId, member.GetLordType(),
                    complete ? -1 : 1, null, complete);
                if (plan != null)
                    plans.Add(plan);
            }
            return plans.Count == 0 ? null : new CoopAiStartContribution(plans);
        }

        // Vanilla's lobby data carries candidate zero and the chosen Lord configuration. Additional candidates
        // come only from the confirmed synchronization manifest; without it the list may be incomplete.
        private static CoopAiSlotPlan CreateTransmittedPlan(Platform_Multiplayer.MPLobby lobby, int playerId,
            int lordType, MultiplayerAivSlot extras, bool candidateListComplete)
        {
            var info = new FRONT_Multiplayer.MPAIVInfo();
            info.decode(MultiplayerAivSyncRuntime.GetVanillaAivData(lobby, playerId) ?? string.Empty);
            List<short[]> extraCandidates = null;
            if (extras != null)
            {
                extraCandidates = new List<short[]>();
                for (int index = 1; index < extras.Candidates.Count; index++)
                    extraCandidates.Add(extras.Candidates[index].Data);
            }
            return Shared.CoopAiStartPlanFactory.Create(info, playerId, lordType, 1, extraCandidates, candidateListComplete);
        }

        // Builds the immutable plans for one multiplayer Coop start on every peer. The confirmed manifest
        // holds every slot that has more than one candidate; any other slot of that lobby has exactly one.
        internal static int BeginCoopStart(Platform_Multiplayer.MPLobby lobby, int coopTrailId,
            MultiplayerAivManifest confirmedManifest)
        {
            activeCoopStartPlans = null;
            if (current?.EnhancementsEnabled != true || coopTrailId <= 0 || lobby == null)
                return 0;
            var snapshot = new Dictionary<int, CoopAiSlotPlan>();
            foreach (Platform_Multiplayer.MPLobbyMember member in lobby.members)
            {
                if (!Shared.CoopAiStartPlanFactory.IsAiMember(lobby, member, FRONT_Multiplayer.coopGame))
                    continue;
                int playerId = lobby.getThisPlayerFromSteamID(member.GetSteamID());
                if (playerId < 2 || playerId > 8)
                    throw new InvalidOperationException("Custom Coop Trail has an invalid AI player slot.");
                MultiplayerAivSlot extras = null;
                if (confirmedManifest != null)
                    foreach (MultiplayerAivSlot slot in confirmedManifest.Slots)
                        if (slot.PlayerId == playerId)
                            extras = slot;
                CoopAiSlotPlan plan = CreateTransmittedPlan(lobby, playerId, member.GetLordType(), extras,
                    confirmedManifest != null);
                if (plan != null)
                    snapshot.Add(playerId, plan);
            }
            activeCoopStartPlans = snapshot;
            return snapshot.Count;
        }

        internal static void EndCoopStart() => activeCoopStartPlans = null;

        private void InitCoopGameHook(ulong steamId, string userName, string coaString)
        {
            if (steamId == CoopCustomLordSelectionPolicy.SharedProgressId &&
                customSelectionActive && !string.IsNullOrWhiteSpace(selectedDisplayName))
            {
                userName = selectedDisplayName;
            }
            initCoopGameOriginal(steamId, userName, coaString);
        }

        private int[] GetCoopRowInfoHook(
            int row,
            int trailId,
            out ulong steamId,
            out string userName,
            out bool hidden,
            bool countHidden,
            out string coaString)
        {
            int[] result = getCoopRowInfoOriginal(
                row, trailId, out steamId, out userName, out hidden, countHidden, out coaString);
            if (result != null && steamId == CoopCustomLordSelectionPolicy.SharedProgressId)
            {
                userName = CoopCustomLordSelectionPolicy.FormatHistoryName(
                    GetStoredCustomDisplayName(),
                    steamId,
                    EnhancementsEnabled);
            }
            return result;
        }

        private bool GetCoopRowHiddenInfoHook(ulong steamId, out string userName)
        {
            bool result = getCoopRowHiddenInfoOriginal(steamId, out userName);
            if (steamId == CoopCustomLordSelectionPolicy.SharedProgressId)
                userName = GetStoredCustomDisplayName();
            return result;
        }

        private void CoopPopulateFriendsListHook(FRONT_Multiplayer self)
        {
            owner = self;
            coopPopulateFriendsListOriginal(self);
            ulong[] steamIds = CoopFriendSteamIdsField.GetValue(self) as ulong[];
            bool[] hiddenRows = CoopFriendHiddenField.GetValue(self) as bool[];
            if (steamIds == null || hiddenRows == null)
            {
                RefreshDeleteButtonVisibility(self);
                return;
            }

            string storedDisplayName = GetStoredCustomDisplayName();
            string displayName = CoopCustomLordSelectionPolicy.FormatHistoryName(
                storedDisplayName,
                CoopCustomLordSelectionPolicy.SharedProgressId,
                EnhancementsEnabled);
            ImageSource portrait = ResolveHistoryPortrait(storedDisplayName);
            for (int row = 0; row < steamIds.Length && row < hiddenRows.Length; row++)
            {
                if (steamIds[row] != CoopCustomLordSelectionPolicy.SharedProgressId)
                    continue;
                SetCoopRowMethod.Invoke(
                    self,
                    new object[] { row, displayName, steamIds[row], portrait, hiddenRows[row] });
            }
            RefreshDeleteButtonVisibility(self);
        }

        private void SetCoopRowHook(
            FRONT_Multiplayer self,
            int row,
            string name,
            ulong steamId,
            ImageSource avatar,
            bool hidden)
        {
            setCoopRowOriginal(self, row, name, steamId, avatar, hidden);
            owner = self;
            try
            {
                EnsureDeleteButtons();
                UpdateDeleteButtonRow(row, steamId);
            }
            catch (Exception ex)
            {
                LogDeleteButtonFailure(self?.GetType(), "Could not update a Coop progress delete button", ex);
            }
        }

        private void AiLordEnterHook(FRONT_Multiplayer self, string parameter)
        {
            aiLordEnterOriginal(self, parameter);
            try
            {
                if (!EnhancementsEnabled || !ReferenceEquals(owner, self) ||
                    !FRONT_Multiplayer.coopGame || FRONT_Multiplayer.customCoopGame ||
                    !MainViewModel.viewModelLoaded || !MainViewModel.Instance.Show_CoopAIAllyPanel ||
                    !int.TryParse(parameter, out int zeroBasedLordType) ||
                    !TryGetVanillaLordPower(zeroBasedLordType, out int lordPower))
                {
                    return;
                }

                MainViewModel.Instance.SkirmishLordRolloverName =
                    CoopCustomLordSelectionPolicy.AppendLordPower(
                        MainViewModel.Instance.SkirmishLordRolloverName,
                        lordPower);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/AiLordEnterHook", "Could not append the Vanilla Coop lord power: " + ex.Message);
            }
        }

        private static bool TryGetVanillaLordPower(int zeroBasedLordType, out int lordPower)
        {
            lordPower = 0;
            int aicIndex = zeroBasedLordType + 1;
            int firstVanillaIndex = checked((int)AILords.SK_RAT);
            int lastVanillaIndex = checked((int)AILords.SK_DLC4B);
            if (aicIndex < firstVanillaIndex || aicIndex > lastVanillaIndex)
                return false;

            var aics = GameAIManagerAPI.Instance.GetAICArray();
            if (aicIndex < 0 || aicIndex >= aics.Length)
                return false;

            lordPower = aics[aicIndex].lord_power_display_level;
            return true;
        }

        private void EnsureDeleteButtons()
        {
            UserControl[] currentPages =
            {
                FRONT_CoopTrail1.Instance,
                FRONT_CoopTrail2.Instance,
                FRONT_CoopTrail3.Instance,
                FRONT_CoopTrail4.Instance,
            };

            var stalePages = new List<UserControl>();
            foreach (UserControl registeredPage in deleteButtonsByPage.Keys)
            {
                bool stillCurrent = false;
                foreach (UserControl currentPage in currentPages)
                    stillCurrent |= ReferenceEquals(registeredPage, currentPage);
                if (!stillCurrent)
                    stalePages.Add(registeredPage);
            }
            foreach (UserControl stalePage in stalePages)
                DetachDeleteButtons(stalePage);

            foreach (UserControl page in currentPages)
            {
                if (page != null && !deleteButtonsByPage.ContainsKey(page))
                    InjectDeleteButtons(page);
            }
        }

        private void InjectDeleteButtons(UserControl page)
        {
            Style style = page.TryFindResource("BTN_Building") as Style;
            ImageSource normalSprite = page.TryFindResource("UI-Buttons L009") as ImageSource;
            ImageSource hoverSprite = page.TryFindResource("UI-Buttons L010") as ImageSource;
            if (style == null || normalSprite == null || hoverSprite == null)
            {
                LogDeleteButtonFailure(
                    page.GetType(),
                    "Could not resolve the Coop progress delete button resources",
                    null);
                return;
            }

            var rowGrids = new Grid[8];
            for (int row = 0; row < rowGrids.Length; row++)
            {
                rowGrids[row] = page.FindName("Row" + (row + 1)) as Grid;
                if (rowGrids[row] != null)
                    continue;
                LogDeleteButtonFailure(
                    page.GetType(),
                    "Could not find Vanilla Coop progress row " + (row + 1),
                    null);
                return;
            }

            var buttons = new Button[rowGrids.Length];
            int addedCount = 0;
            try
            {
                for (int row = 0; row < buttons.Length; row++)
                {
                    var button = new Button
                    {
                        Name = DeleteProgressButtonPrefix + (row + 1),
                        Width = 29,
                        Height = 29,
                        Margin = new Thickness(0, 0, 130, 0),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center,
                        Visibility = Visibility.Collapsed,
                        Style = style,
                    };
                    PropEx.SetSprite1(button, normalSprite);
                    PropEx.SetSprite2(button, hoverSprite);
                    // BTN_Building renders through this attached property instead of the
                    // control's normal Visibility property.
                    PropEx.SetButtonVisibility(button, Visibility.Collapsed);
                    button.Click += DeleteProgressButtonClicked;
                    rowGrids[row].Children.Add(button);
                    buttons[row] = button;
                    deleteButtonRows.Add(button, row);
                    addedCount++;
                }
                deleteButtonsByPage.Add(page, buttons);
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/InjectDeleteButtons", $"Bugfixes and QoL created {buttons.Length} Coop progress delete buttons for {page.GetType().Name}.");
            }
            catch (Exception ex)
            {
                for (int row = 0; row < addedCount; row++)
                {
                    Button button = buttons[row];
                    if (button == null)
                        continue;
                    button.Click -= DeleteProgressButtonClicked;
                    deleteButtonRows.Remove(button);
                    rowGrids[row].Children.Remove(button);
                }
                LogDeleteButtonFailure(page.GetType(), "Could not create Coop progress delete buttons", ex);
            }
        }

        private void DetachDeleteButtons(UserControl page)
        {
            if (!deleteButtonsByPage.TryGetValue(page, out Button[] buttons))
                return;
            foreach (Button button in buttons)
            {
                if (button == null)
                    continue;
                button.Click -= DeleteProgressButtonClicked;
                deleteButtonRows.Remove(button);
            }
            deleteButtonsByPage.Remove(page);
        }

        private void RefreshDeleteButtonVisibility(FRONT_Multiplayer self)
        {
            EnsureDeleteButtons();
            ulong[] steamIds = self == null
                ? null
                : CoopFriendSteamIdsField.GetValue(self) as ulong[];
            for (int row = 0; row < 8; row++)
            {
                ulong steamId = steamIds != null && row < steamIds.Length ? steamIds[row] : 0UL;
                UpdateDeleteButtonRow(row, steamId);
            }
        }

        private void UpdateDeleteButtonRow(int row, ulong steamId)
        {
            if (row < 0 || row >= 8)
                return;
            Visibility visibility = CoopCustomLordSelectionPolicy.ShouldShowDeleteButton(
                EnhancementsEnabled,
                steamId)
                ? Visibility.Visible
                : Visibility.Collapsed;
            foreach (Button[] buttons in deleteButtonsByPage.Values)
            {
                Button button = buttons[row];
                button.Visibility = visibility;
                PropEx.SetButtonVisibility(button, visibility);
            }
        }

        private void LogDeleteButtonFailure(Type pageType, string message, Exception exception)
        {
            Type key = pageType ?? typeof(FRONT_Multiplayer);
            if (!deleteButtonFailureTypes.Add(key))
                return;
            string suffix = exception == null ? string.Empty : ": " + exception;
            Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/LogDeleteButtonFailure", message + suffix);
        }

        private void DeleteProgressButtonClicked(object sender, RoutedEventArgs args)
        {
            if (!(sender is Button button) || !deleteButtonRows.TryGetValue(button, out int row))
                return;
            args.Handled = true;
            FRONT_Multiplayer self = MainViewModel.viewModelLoaded
                ? MainViewModel.Instance.FRONTMultiplayer
                : null;
            RequestProgressDeletion(self, row);
        }

        private ImageSource ResolveHistoryPortrait(string displayName)
        {
            if (customSelectionActive && selectedPortrait != null)
                return selectedPortrait;

            CustomisationFileManager.CustomLord match = null;
            foreach (CustomisationFileManager.CustomLord lord in CustomisationFileManager.Instance.GetCustomLords())
            {
                if (!string.Equals(lord?.lordDisplayName, displayName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (match != null)
                    return null; // Ambiguous display names must not select an unrelated portrait.
                match = lord;
            }
            return match?.image;
        }

        private bool TryResolveSelectedLord(out CustomisationFileManager.CustomLord resolved)
        {
            resolved = null;
            if (CustomisationFileManager.Instance.filesChanged)
                CustomisationFileManager.Instance.BuildFileLists();

            string storedDisplayName = GetStoredCustomDisplayName();
            foreach (CustomisationFileManager.CustomLord lord in CustomisationFileManager.Instance.GetCustomLords())
            {
                if (!CustomLordLobbyUtility.IsValid(lord))
                    continue;
                if (!string.IsNullOrWhiteSpace(selectedLordName) &&
                    string.Equals(lord.lordName, selectedLordName, StringComparison.OrdinalIgnoreCase))
                {
                    resolved = lord;
                    return true;
                }
                if (string.IsNullOrWhiteSpace(selectedLordName) &&
                    string.Equals(lord.lordDisplayName, storedDisplayName, StringComparison.OrdinalIgnoreCase))
                {
                    if (resolved != null)
                        return false;
                    resolved = lord;
                }
            }

            if (resolved == null)
                return false;
            selectedLordName = resolved.lordName;
            selectedDisplayName = resolved.lordDisplayName;
            selectedPortrait = resolved.image;
            customSelectionActive = true;
            return true;
        }

        private string GetStoredCustomDisplayName()
        {
            try
            {
                IDictionary dictionary = CoopInfoDictionaryField.GetValue(null) as IDictionary;
                object record = dictionary?[CoopCustomLordSelectionPolicy.SharedProgressId];
                string stored = record == null ? null : CoopRecordUserNameField.GetValue(record) as string;
                if (!string.IsNullOrWhiteSpace(stored))
                    return stored;
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/GetStoredCustomDisplayName", "Could not read the shared custom-lord Coop name: " + ex.Message);
            }
            return !string.IsNullOrWhiteSpace(selectedDisplayName)
                ? selectedDisplayName
                : SerpLocalization.Get("BugfixesAndQoL.CoopCustomLordGenericName");
        }

        private bool IsActiveCustomContext(FRONT_Multiplayer self) =>
            customSelectionActive && self != null && self.singlePlayerCoop &&
            FRONT_Multiplayer.coopGame && !FRONT_Multiplayer.customCoopGame &&
            (ulong)SinglePlayerCoopAllyField.GetValue(self) ==
                (ulong)CoopCustomLordSelectionPolicy.CustomPartnerLordType;

        private bool EnhancementsEnabled =>
            settings.EnableMod && settings.EnableCustomLordListEnhancements;

        private void UpdateCoopSelectionUi(FRONT_Multiplayer self)
        {
            if (!ReferenceEquals(owner, self) || !MainViewModel.viewModelLoaded)
                return;

            if (!MainViewModel.Instance.Show_CoopAIAllyPanel)
                return;

            EnsureScrollablePortraitGrid(FRONT_CoopTrail1.Instance);
            EnsureScrollablePortraitGrid(FRONT_CoopTrail2.Instance);
            EnsureScrollablePortraitGrid(FRONT_CoopTrail3.Instance);
            EnsureScrollablePortraitGrid(FRONT_CoopTrail4.Instance);
            RefreshCustomButtonHandlers();
        }

        private void EnsureScrollablePortraitGrid(FrameworkElement trailView)
        {
            Grid portraitGrid = trailView?.FindName("CoopLordPortraitGrid") as Grid;
            if (portraitGrid == null)
                return;

            portraitGrid.Width = PortraitContentWidth;
            portraitGrid.Height = CalculatePortraitContentHeight();
            if (VisualTreeHelper.GetParent(portraitGrid) is ScrollViewer existingScroller)
            {
                existingScroller.Height = PortraitViewportHeight;
                return;
            }

            Panel parent = VisualTreeHelper.GetParent(portraitGrid) as Panel;
            if (parent == null)
                return;

            // Keep every original Vanilla child and binding intact; only reparent its Grid.
            parent.Children.Remove(portraitGrid);
            portraitGrid.Margin = new Thickness(0f);
            var scroller = new ScrollViewer
            {
                Width = 1055f,
                Height = PortraitViewportHeight,
                Margin = new Thickness(25f, 0f, 0f, 0f),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = portraitGrid
            };
            parent.Children.Add(scroller);
        }

        private float CalculatePortraitContentHeight()
        {
            return CoopCustomLordSelectionPolicy.CalculatePortraitContentHeight(choices.Count);
        }

        private void RefreshCustomButtonHandlers()
        {
            var currentButtons = new HashSet<Button>();
            CollectCustomButtons(FRONT_CoopTrail1.Instance, currentButtons);
            CollectCustomButtons(FRONT_CoopTrail2.Instance, currentButtons);
            CollectCustomButtons(FRONT_CoopTrail3.Instance, currentButtons);
            CollectCustomButtons(FRONT_CoopTrail4.Instance, currentButtons);

            var staleButtons = new List<Button>();
            foreach (Button button in hookedCustomButtons)
            {
                if (!currentButtons.Contains(button))
                    staleButtons.Add(button);
            }
            foreach (Button button in staleButtons)
            {
                button.MouseEnter -= CustomButtonMouseEnter;
                button.MouseLeave -= CustomButtonMouseLeave;
                hookedCustomButtons.Remove(button);
            }

            foreach (Button button in currentButtons)
            {
                if (!hookedCustomButtons.Add(button))
                    continue;
                button.MouseEnter += CustomButtonMouseEnter;
                button.MouseLeave += CustomButtonMouseLeave;
            }
        }

        private static void CollectCustomButtons(
            FrameworkElement trailView,
            HashSet<Button> result)
        {
            DependencyObject host = trailView?.FindName("CoopCustomLordSelectionHost") as DependencyObject;
            if (host != null)
                CollectCustomButtonsRecursive(host, result);
        }

        private static void CollectCustomButtonsRecursive(
            DependencyObject element,
            HashSet<Button> result)
        {
            if (element is Button button && button.DataContext is CoopLordChoice)
                result.Add(button);

            int childCount = VisualTreeHelper.GetChildrenCount(element);
            for (int index = 0; index < childCount; index++)
                CollectCustomButtonsRecursive(VisualTreeHelper.GetChild(element, index), result);
        }

        private void UnhookCustomButtons()
        {
            foreach (Button button in hookedCustomButtons)
            {
                button.MouseEnter -= CustomButtonMouseEnter;
                button.MouseLeave -= CustomButtonMouseLeave;
            }
            hookedCustomButtons.Clear();
        }

        private void CustomButtonMouseEnter(object sender, MouseEventArgs args)
        {
            if (sender is Button button && button.DataContext is CoopLordChoice choice)
                EnterCustom(choice.Lord);
        }

        private void CustomButtonMouseLeave(object sender, MouseEventArgs args)
        {
            LeaveRollover();
        }

        private void EnterCustom(CustomisationFileManager.CustomLord lord)
        {
            if (owner == null)
                return;

            owner.AILordEnter("98");
            MainViewModel viewModel = MainViewModel.Instance;
            GameAIManagerAPI api = GameAIManagerAPI.Instance;
            api.TryGetLordDetails(lord.lordName, out LordDetails details);
            string name = lord.lordDisplayName ?? lord.lordName;
            int lordPower = lord.configs != null && lord.configs.Count > 0
                ? lord.configs[0].lordData.lord_power_display_level
                : 0;
            viewModel.SkirmishLordRolloverName =
                CoopCustomLordSelectionPolicy.AppendLordPower(name, lordPower);
            viewModel.SkirmishLordRolloverName2 = string.Empty;
            viewModel.SkirmishLordRolloverDesc = details?.Description ?? string.Empty;
            viewModel.SkirmishLordRolloverRating = details?.DifficultyRating ?? string.Empty;
            viewModel.SkirmishLordRolloverTroops = details?.FavouriteTroops ?? string.Empty;
            viewModel.SkirmishLordRolloverCastle = details?.Castles ?? string.Empty;
            viewModel.SkirmishLordRolloverStyle = details?.PlayStyle ?? string.Empty;
            viewModel.SkirmishLordRolloverSaying = details?.FavouriteSaying ?? string.Empty;
            viewModel.SkirmishLordRolloverSayingOpacity =
                string.IsNullOrWhiteSpace(details?.FavouriteSaying) ? 0f : 1f;
            if (lord.image != null)
                viewModel.SkirmishLordRolloverFace = lord.image;
            viewModel.Show_AddAIPanel_Rollover = true;
        }

        private void LeaveRollover()
        {
            owner?.AILordLeave("-1");
        }

        private void ClearSelection(string reason)
        {
            if (customSelectionActive)
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                {
                    // Keep captures inside the enabled scope; otherwise the compiler can allocate them before the guard.
                    var diagnosticReason = @reason;
                    Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/CoopCustomLordSelectionFeature/ClearSelection", () => "Bugfixes and QoL cleared Coop custom-lord state: " + diagnosticReason + ".");
                }
            }
        selectedLordName = string.Empty;
            selectedDisplayName = string.Empty;
            selectedPortrait = null;
            customSelectionActive = false;
        }

        private void ShowMissingLordMessage()
        {
            HUD_ConfirmationPopup.ShowConfirmationOKMessage(
                SerpLocalization.Get("BugfixesAndQoL.CoopCustomLordMissingTitle"),
                () => { },
                SerpLocalization.Get("BugfixesAndQoL.CoopCustomLordMissingMessage"));
        }

        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private static Hook InstallHook<TDelegate>(MethodInfo method, TDelegate detour, out TDelegate trampoline)
            where TDelegate : Delegate
        {
            Hook hook = new Hook(method, detour);
            trampoline = hook.GenerateTrampoline<TDelegate>();
            return hook;
        }

        private static FieldInfo RequireField(Type type, string name, BindingFlags flags) =>
            type.GetField(name, flags) ?? throw new MissingFieldException(type.FullName, name);

        private static MethodInfo RequireMethod(
            Type type, string name, BindingFlags flags, params Type[] parameters) =>
            type.GetMethod(name, flags, null, parameters, null) ??
            throw new MissingMethodException(type.FullName, name);

        public sealed class CoopLordChoice
        {
            internal CoopLordChoice(
                CustomisationFileManager.CustomLord lord,
                ImageSource portrait,
                string displayName,
                float left,
                float top,
                Action select)
            {
                Lord = lord ?? throw new ArgumentNullException(nameof(lord));
                Portrait = portrait;
                DisplayName = displayName ?? string.Empty;
                Left = left;
                Top = top;
                SelectCommand = new RelayCommand(select);
            }

            public CustomisationFileManager.CustomLord Lord { get; }
            public ImageSource Portrait { get; }
            public string DisplayName { get; }
            public float Left { get; }
            public float Top { get; }
            public RelayCommand SelectCommand { get; }
        }
    }
}
