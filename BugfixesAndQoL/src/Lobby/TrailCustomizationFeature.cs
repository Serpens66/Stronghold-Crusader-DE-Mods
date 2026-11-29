using APIShared;
using APIShared.Lobby;
using APIShared.Networking;
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using Noesis;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;

namespace BugfixesAndQoL
{
    internal sealed class TrailCustomizationFeature
    {
        private delegate void FrontendOpenCustomTrailDelegate(FrontendMenus self, string trailName, int level);
        private delegate void FrontendButtonDelegate(FrontendMenus self, string command);
        private delegate void MultiplayerButtonDelegate(FRONT_Multiplayer self, string command);
        private delegate void MultiplayerOpenDelegate(
            FRONT_Multiplayer self, bool skirmishSetup, bool fromNew,
            HUD_IngameMenu.RestartSkirmishMapInfo restartInfo, bool coopSetup, bool trailMaker,
            int customiseTrailType, int customiseTrailId);
        private delegate void DirectCustomTrailDelegate(
            FRONT_Multiplayer self, HUD_IngameMenu.RestartSkirmishMapInfo restartInfo, FileHeader header);
        private delegate void StartSkirmishGameDelegate(
            FRONT_Multiplayer self,
            HUD_IngameMenu.RestartSkirmishMapInfo customTrailRestartInfo);

        private static readonly FieldInfo MpLocalReadyField = typeof(FRONT_Multiplayer).GetField(
            "MPLocalReady", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo MpLocalReadyLockedField = typeof(FRONT_Multiplayer).GetField(
            "MPLocalReadyLocked", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo ShowSetupScreenMethod = typeof(FRONT_Multiplayer).GetMethod(
            "ShowSetupScreen", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MpSetupDataField = typeof(FRONT_Multiplayer).GetField(
            "MPsetupData", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MpTemporarySetupDataField = RequirePrivateField("MPTEMPsetupData");
        private static readonly FieldInfo ExtremeWarningShownField = RequirePrivateField("skirmishExtremeTroopsWarningShown");
        private static readonly FieldInfo ExtremeWarningSourceField = RequirePrivateField("ExtremeWarningSource");

        private static FieldInfo RequirePrivateField(string name) =>
            typeof(FRONT_Multiplayer).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(FRONT_Multiplayer).FullName, name);

        private readonly ManualLogSource log;
        private readonly BugfixesAndQoLViewModel settings;
        private readonly MultiplayerAivSyncRuntime aivSync;
        private readonly List<Button> injectedButtons = new List<Button>();
        private readonly HashSet<UserControl> injectedPages = new HashSet<UserControl>();
        private Hook frontendOpenCustomTrailHook;
        private Hook frontendButtonHook;
        private Hook multiplayerButtonHook;
        private Hook multiplayerOpenHook;
        private Hook directCustomTrailHook;
        private Hook startSkirmishGameHook;
        private FrontendOpenCustomTrailDelegate frontendOpenCustomTrailOriginal;
        private FrontendButtonDelegate frontendButtonOriginal;
        private MultiplayerButtonDelegate multiplayerButtonOriginal;
        private MultiplayerOpenDelegate multiplayerOpenOriginal;
        private DirectCustomTrailDelegate directCustomTrailOriginal;
        private StartSkirmishGameDelegate startSkirmishGameOriginal;
        private HUD_IngameMenu.RestartSkirmishMapInfo customTrailSetupRestartInfo;
        private FileHeader customTrailSetupHeader;
        private StableMessageChannel<TrailCustomizationPacket> channel;
        private uint launchAttempt;
        private const int LaunchAckTimeoutSeconds = 10;
        private Platform_Multiplayer.MPLobby launchLobby;
        private CoopTrailLaunchAttempt currentLaunch;
        private string launchFailureKey;
        private Timer launchTimeout;
        private bool resumingLaunch;
        private bool initialized;
        private bool providerStateFailureLogged;

        public TrailCustomizationFeature(ManualLogSource log, BugfixesAndQoLViewModel settings,
            MultiplayerAivSyncRuntime aivSync)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this.aivSync = aivSync ?? throw new ArgumentNullException(nameof(aivSync));
        }

        public void Initialize()
        {
            if (initialized)
                return;

            TrailCustomizationLaunchOriginApi.Initialize(log);
            var api = ApiShared.ForMod(BugfixesAndQoLPlugin.PluginGuid);
            channel = api.Network
                .RegisterStableMessage<TrailCustomizationPacket>("coop-trail-customization",
                    TrailCustomizationPacket.CurrentProtocolVersion, OnPacket,
                    new MessageChannelOptions<TrailCustomizationPacket> { MaximumBodyBytes = 64 });
            launchTimeout = new Timer(_ => Shared.UnityMainThreadDispatch.TryEnqueue(CheckCoopLaunchTimeout), null,
                Timeout.Infinite, Timeout.Infinite);
            if (!api.TryGetLobbyState(out var lobbies, out var lobbyDiagnostic) ||
                !lobbies.TryRegisterObserver("coop-trail-launch", OnLobbyStateChanged, out lobbyDiagnostic))
                Shared.DebugLogHelper.LogError(log, "Could not observe the Coop Trail launch lobby: " + lobbyDiagnostic);
            if (!LobbyLaunchStatus.TryRegisterProvider(BugfixesAndQoLPlugin.PluginGuid, "coop-trail-launch",
                ProvideCoopLaunchStatus, out string diagnostic))
                Shared.DebugLogHelper.LogError(log, "Could not register Coop Trail launch status: " + diagnostic);

            frontendOpenCustomTrailHook = InstallHook(
                typeof(FrontendMenus).GetMethod(
                    nameof(FrontendMenus.OpenCustomTrail),
                    new[] { typeof(string), typeof(int) }),
                (FrontendOpenCustomTrailDelegate)FrontendOpenCustomTrailHook,
                out frontendOpenCustomTrailOriginal);
            frontendButtonHook = InstallHook(
                typeof(FrontendMenus).GetMethod("ButtonClicked", new[] { typeof(string) }),
                (FrontendButtonDelegate)FrontendButtonHook,
                out frontendButtonOriginal);
            multiplayerButtonHook = InstallHook(
                typeof(FRONT_Multiplayer).GetMethod("ButtonClicked", new[] { typeof(string) }),
                (MultiplayerButtonDelegate)MultiplayerButtonHook,
                out multiplayerButtonOriginal);
            multiplayerOpenHook = InstallHook(
                typeof(FRONT_Multiplayer).GetMethod(nameof(FRONT_Multiplayer.doOpen),
                    new[] { typeof(bool), typeof(bool), typeof(HUD_IngameMenu.RestartSkirmishMapInfo),
                        typeof(bool), typeof(bool), typeof(int), typeof(int) }),
                (MultiplayerOpenDelegate)MultiplayerOpenHook,
                out multiplayerOpenOriginal);
            directCustomTrailHook = InstallHook(
                typeof(FRONT_Multiplayer).GetMethod(nameof(FRONT_Multiplayer.StartCustomTrailMission),
                    new[] { typeof(HUD_IngameMenu.RestartSkirmishMapInfo), typeof(FileHeader) }),
                (DirectCustomTrailDelegate)DirectCustomTrailHook,
                out directCustomTrailOriginal);
            startSkirmishGameHook = InstallHook(
                typeof(FRONT_Multiplayer).GetMethod(
                    "StartSkirmishGame",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(HUD_IngameMenu.RestartSkirmishMapInfo) },
                    null),
                (StartSkirmishGameDelegate)StartSkirmishGameHook,
                out startSkirmishGameOriginal);

            TrailCustomizationProviderHostApi.Attach(RefreshVisibility);
            EnsureCoopButtons();
            initialized = true;
            Shared.DebugLogHelper.LogDebug(log, "Trail Customize button feature initialized.");
        }

        public void RefreshVisibility()
        {
            bool providerEnabled = TryIsProviderEnabled();
            bool visible = (settings.EnableMod && settings.EnableTrailCustomizationButtons) || providerEnabled;
            if (providerEnabled)
            {
                // Only one origin provider may be active. An enabled external provider owns the
                // complete transition, while this component remains the physical button owner.
                ClearCustomTrailLaunch();
            }

            foreach (Button button in injectedButtons)
                button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (MainViewModel.viewModelLoaded && MainViewModel.Instance != null)
                MainViewModel.Instance.Show_TrailCustomisationButtons = visible;
        }

        private bool IsEffectiveEnabled() =>
            (settings.EnableMod && settings.EnableTrailCustomizationButtons) ||
            TryIsProviderEnabled();

        private bool TryIsProviderEnabled()
        {
            try
            {
                bool result = TrailCustomizationProviderHostApi.IsProviderEnabled();
                providerStateFailureLogged = false;
                return result;
            }
            catch (Exception exception)
            {
                if (!providerStateFailureLogged)
                {
                    providerStateFailureLogged = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/TryIsProviderEnabled", "Trail customization provider state failed; using the BugfixesAndQoL setting only: " + exception);
                }
                return false;
            }
        }

        // Leaving a customized Custom Trail setup must not leave its restart data behind:
        // StartSkirmishGameHook would apply it to the next plain skirmish start.
        private void ClearCustomTrailLaunch()
        {
            ClearLaunchAttempt("trail-context-cleared");
            TrailCustomizationLaunchOriginApi.Clear();
            customTrailSetupRestartInfo = null;
            customTrailSetupHeader = null;
        }

        private void FrontendOpenCustomTrailHook(FrontendMenus self, string trailName, int level)
        {
            frontendOpenCustomTrailOriginal(self, trailName, level);
            ClearCustomTrailLaunch();
            RefreshVisibility();
        }

        private void FrontendButtonHook(FrontendMenus self, string command)
        {
            if (string.Equals(command, "Customize", StringComparison.Ordinal) &&
                FrontendMenus.CurrentSelectedTrail >= 90 && FrontendMenus.CurrentSelectedTrail <= 92 &&
                IsEffectiveEnabled())
            {
                try
                {
                    if (TrailCustomizationProviderHostApi.TryCustomizeCustomTrail(out bool providerActive))
                        return;
                    if (providerActive)
                    {
                        Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/FrontendButtonHook.active-trail-customization-provider", "The active Trail customization provider rejected the Custom Trail transition.");
                        return;
                    }
                    OpenSelectedCustomTrailSetup(self);
                }
                catch (Exception exception)
                {
                    ClearCustomTrailLaunch();
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/FrontendButtonHook.could-not-open-custom", "Could not open Custom Trail setup: " + exception);
                }
                return;
            }

            frontendButtonOriginal(self, command);
            if (IsContextChangeCommand(command))
                ClearCustomTrailLaunch();
            if (IsCoopTrailOpenCommand(command) || string.Equals(command, "Coops", StringComparison.Ordinal))
                EnsureCoopButtons();
        }

        private void MultiplayerButtonHook(FRONT_Multiplayer self, string command)
        {
            if (TryEditOnlineCoopDraft(self, command))
                return;

            if (!resumingLaunch && IsStartCommand(command) && IsEffectiveEnabled() &&
                TrailCustomizationLaunchOriginApi.Origin == TrailCustomizationLaunchOriginKind.CustomizedCoopTrail &&
                !self.singlePlayerCoop && self.currentLobby?.isHost == true &&
                BeginCoopLaunch(self.currentLobby, command)) return;
            if (settings.EnableMod && FRONT_Multiplayer.coopGame && self?.currentLobby?.isHost == true)
            {
                if (string.Equals(command, "Settings_Autosave", StringComparison.Ordinal) &&
                    !(FRONT_Multiplayer.skirmishGame && MainViewModel.Instance.Show_MPSettings))
                {
                    var setup = (EngineInterface.MultiplayerSetupData)MpSetupDataField?.GetValue(self);
                    multiplayerButtonOriginal(self, command);
                    if (setup != null)
                    {
                        if (self.singlePlayerCoop)
                        {
                            setup.autosave = SkirmishGameOptionsRuntime.NextAutosaveMinutes(
                                SkirmishGameOptionsRuntime.GetConfirmedAutosave(setup));
                            SkirmishGameOptionsRuntime.ShowAutosaveChoice(setup.autosave);
                        }
                        SkirmishGameOptionsRuntime.ConfirmAutosave(setup);
                    }
                    return;
                }
                if (self.singlePlayerCoop && string.Equals(command, "CoopOptions", StringComparison.Ordinal))
                {
                    multiplayerButtonOriginal(self, command);
                    var setup = (EngineInterface.MultiplayerSetupData)MpSetupDataField?.GetValue(self);
                    SkirmishGameOptionsRuntime.ShowAutosaveChoice(
                        SkirmishGameOptionsRuntime.GetConfirmedAutosave(setup));
                    return;
                }
            }
            multiplayerButtonOriginal(self, command);
        }

        private bool TryEditOnlineCoopDraft(FRONT_Multiplayer self, string command)
        {
            if (!FRONT_Multiplayer.coopGame || FRONT_Multiplayer.skirmishGame ||
                self?.currentLobby?.isHost != true || self.singlePlayerCoop ||
                TrailCustomizationLaunchOriginApi.Origin != TrailCustomizationLaunchOriginKind.CustomizedCoopTrail)
                return false;

            var view = MainViewModel.Instance;
            if (command == "Setup")
            {
                multiplayerButtonOriginal(self, command);
                if (view.Show_MPSettings)
                    view.MPSettings_ExTroops_Opacity = 1f;
                return true;
            }

            if (!view.Show_MPSettings ||
                !(MpTemporarySetupDataField.GetValue(self) is EngineInterface.MultiplayerSetupData draft))
                return false;

            if (command == "Settings_ExtremeTroops")
            {
                draft.extreme_troops = draft.extreme_troops == 0 ? 1 : 0;
                view.MP_Settings_ExTroops = view.GameSprites[draft.extreme_troops != 0 ? 640 : 641];
                if (draft.extreme_troops != 0 && ConfigSettings.Settings_Show_Extreme_Warning &&
                    !(bool)ExtremeWarningShownField.GetValue(self))
                {
                    // Vanilla warning source 2 returns to the settings dialog.
                    ExtremeWarningSourceField.SetValue(self, 2);
                    ExtremeWarningShownField.SetValue(self, true);
                    view.Show_MP_ExtremeWarning = true;
                }
                return true;
            }

            if (!SkirmishGameOptionsPolicy.IsCoopLiveDraftCommand(command))
                return false;

            // These Vanilla commands explicitly use MPsetupData, even from the
            // transactional dialog. Keep their existing UI updates on the draft.
            object committed = MpSetupDataField.GetValue(self);
            MpSetupDataField.SetValue(self, draft);
            try { multiplayerButtonOriginal(self, command); }
            finally { MpSetupDataField.SetValue(self, committed); }
            if (SkirmishGameOptionsPolicy.IsPresetLoadCommand(command))
                view.MPSettings_ExTroops_Opacity = 1f;
            return true;
        }

        private void MultiplayerOpenHook(
            FRONT_Multiplayer self, bool skirmishSetup, bool fromNew,
            HUD_IngameMenu.RestartSkirmishMapInfo restartInfo, bool coopSetup, bool trailMaker,
            int customiseTrailType, int customiseTrailId)
        {
            bool newLocalSetup = settings.EnableMod && skirmishSetup && fromNew && !coopSetup && !trailMaker;
            if (newLocalSetup)
                UsePlayerTrailSettings(restartInfo);

            multiplayerOpenOriginal(self, skirmishSetup, fromNew, restartInfo, coopSetup, trailMaker,
                customiseTrailType, customiseTrailId);

            if (newLocalSetup && restartInfo == null &&
                MpSetupDataField?.GetValue(self) is EngineInterface.MultiplayerSetupData setup)
                SkirmishGameOptionsRuntime.ResetAutosave(setup);
        }

        private void DirectCustomTrailHook(
            FRONT_Multiplayer self, HUD_IngameMenu.RestartSkirmishMapInfo restartInfo, FileHeader header)
        {
            if (settings.EnableMod)
                UsePlayerTrailSettings(restartInfo);
            directCustomTrailOriginal(self, restartInfo, header);
        }

        private static void UsePlayerTrailSettings(HUD_IngameMenu.RestartSkirmishMapInfo restartInfo)
        {
            if (restartInfo?.customTrail != true || restartInfo.MPsetupData == null)
                return;

            SkirmishGameOptionsRuntime.ResetAutosave(restartInfo.MPsetupData);
            restartInfo.MPsetupData.starting_gamespeed = ConfigSettings.Settings_GameSpeed;
        }

        private void StartSkirmishGameHook(
            FRONT_Multiplayer self,
            HUD_IngameMenu.RestartSkirmishMapInfo customTrailRestartInfo)
        {
            if (!AiSelectionSafety.TryPrepareLobby(self, log, settings, "local start/restart")) return;
            if (!CoopCustomLordSelectionFeature.TryValidateLocalCoopStart(self)) return;
            if (customTrailRestartInfo == null && customTrailSetupRestartInfo != null)
            {
                customTrailRestartInfo = customTrailSetupRestartInfo;
                customTrailRestartInfo.MPsetupData = (EngineInterface.MultiplayerSetupData)
                    (MpSetupDataField ?? throw new MissingFieldException(
                        typeof(FRONT_Multiplayer).FullName,
                        "MPsetupData")).GetValue(self);
                customTrailRestartInfo.importMembers(self.currentLobby);
                customTrailRestartInfo.importAIVs(self.AIVs);
                customTrailRestartInfo.selectedHeader = customTrailSetupHeader;
            }
            if (customTrailRestartInfo != null &&
                TrailCustomizationLaunchOriginApi.Origin != TrailCustomizationLaunchOriginKind.None)
                TrailCustomizationLaunchOriginApi.MarkRestartPending();
            startSkirmishGameOriginal(self, customTrailRestartInfo);
            customTrailSetupRestartInfo = null;
            customTrailSetupHeader = null;
        }

        private void OpenSelectedCustomTrailSetup(FrontendMenus menus)
        {
            int missionId = FrontendMenus.CurrentSelectedCustomTrailMission;
            int trailId = FrontendMenus.CurrentSelectedTrail;
            if (missionId <= 0 || trailId < 90 || trailId > 92 || string.IsNullOrWhiteSpace(menus.CustomTrailName))
                throw new InvalidDataException("The selected Custom Trail mission is invalid.");

            FileHeader header = MapFileManager.Instance.GetHeaderFromCustomTrail(
                menus.CustomTrailName,
                FRONT_ManageTrail.GetMakerFileName(missionId - 1));
            if (header == null || !header.hasRestartSkirmishInfo)
                throw new InvalidDataException("The selected Custom Trail mission has no skirmish setup data.");

            FileHeader fullHeader = MapFileManager.Instance.GetFileInfoFromFileName(
                header.filePath,
                header.filePath,
                4,
                loadRestartInfo: true);
            HUD_IngameMenu.RestartSkirmishMapInfo restartInfo = fullHeader?.restartSkirmishInfo;
            if (restartInfo?.selectedHeader == null)
                throw new InvalidDataException("The selected Custom Trail mission setup could not be decoded.");

            int difficulty = (int)typeof(FrontendMenus)
                .GetField("currentDifficultySetting", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(menus);
            restartInfo.customTrail = true;
            restartInfo.customTrailName = menus.CustomTrailName;
            restartInfo.customTrailLevel = missionId;
            restartInfo.customTrailDifficulty = difficulty;
            customTrailSetupRestartInfo = restartInfo;
            customTrailSetupHeader = header;
            TrailCustomizationLaunchOriginApi.SetCustomizedCustomTrail(trailId, missionId);

            FrontendMenus.ClearUIPanels(frontEndState: true, logo: false);
            MainViewModel.Instance.Show_FrontMenus_Background_Main = false;
            FRONT_Multiplayer.Open(
                skirmishSetup: true,
                restartInfo: restartInfo,
                coopSetup: false,
                trailMaker: false,
                customiseTrailType: -1,
                customiseTrailID: -1);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/OpenSelectedCustomTrailSetup", $"Opened standalone Custom Trail setup [{menus.CustomTrailName}] mission {missionId}.");
        }

        private void EnsureCoopButtons()
        {
            UserControl[] pages =
            {
                FRONT_CoopTrail1.Instance,
                FRONT_CoopTrail2.Instance,
                FRONT_CoopTrail3.Instance,
                FRONT_CoopTrail4.Instance,
            };
            foreach (UserControl page in pages)
                InjectCoopButton(page);
            RefreshVisibility();
        }

        private void InjectCoopButton(UserControl page)
        {
            if (page == null || injectedPages.Contains(page))
                return;
            Button anchor = page.FindName("CoopKick") as Button;
            Grid host = anchor == null ? null : VisualTreeHelper.GetParent(anchor) as Grid;
            if (anchor == null || host == null)
                return;
            foreach (UIElement child in host.Children)
            {
                if (child is Button existing && string.Equals(existing.Name, "SharedTrailCustomize", StringComparison.Ordinal))
                {
                    injectedPages.Add(page);
                    return;
                }
            }

            var button = new Button
            {
                Name = "SharedTrailCustomize",
                Width = 200,
                Margin = new Thickness(0, 0, 0, -30),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Style = anchor.Style,
            };
            PropEx.SetTextCentre(
                button,
                Translate.Instance.GameTexts.TryGetValue("TEXT_CUSTOMISATION_071", out string text)
                    ? text
                    : "Customize");
            PropEx.SetTextLeft(button, string.Empty);
            PropEx.SetTextRight(button, string.Empty);
            PropEx.SetGlowButtonTextHeight(button, 28);
            button.Click += OnCoopCustomizeClicked;
            host.Children.Add(button);
            injectedButtons.Add(button);
            injectedPages.Add(page);
        }

        private void OnCoopCustomizeClicked(object sender, RoutedEventArgs args)
        {
            if (!IsEffectiveEnabled())
                return;
            try
            {
                if (TrailCustomizationProviderHostApi.TryCustomizeCoopTrail(out bool providerActive))
                    return;
                if (providerActive)
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/OnCoopCustomizeClicked.active-trail-customization-provider", "The active Trail customization provider rejected the Coop Trail transition.");
                    return;
                }
                CustomizeCurrentCoopTrail();
            }
            catch (Exception exception)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/OnCoopCustomizeClicked.could-not-open-coop", "Could not open Coop Trail setup: " + exception);
            }
        }

        private void CustomizeCurrentCoopTrail()
        {
            FRONT_Multiplayer self = MainViewModel.Instance.FRONTMultiplayer;
            int currentTrail = FrontendMenus.CurrentSelectedTrail;
            int mission = currentTrail == 21 ? FrontendMenus.CurrentSelectedTrailCoop1Mission :
                currentTrail == 22 ? FrontendMenus.CurrentSelectedTrailCoop2Mission :
                currentTrail == 23 ? FrontendMenus.CurrentSelectedTrailCoop3Mission :
                currentTrail == 24 ? FrontendMenus.CurrentSelectedTrailCoop4Mission : -1;
            int trailId = currentTrail - 21;
            if (mission <= 0 || trailId < 0 || trailId > 3 || self.currentLobby == null)
                return;
            if (!self.singlePlayerCoop && !self.currentLobby.isHost)
            {
                Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/CustomizeCurrentCoopTrail", "Ignored Coop Trail Customize click from a non-host client.");
                return;
            }
            OpenCoopTrailSetup(self, trailId, mission, !self.singlePlayerCoop, "local host");
        }

        private void OpenCoopTrailSetup(
            FRONT_Multiplayer self,
            int trailId,
            int missionId,
            bool notifyClients,
            string source)
        {
            if (self?.currentLobby == null || trailId < 0 || trailId > 3 || missionId < 1 || missionId > 10)
                throw new InvalidDataException("The Coop Trail setup transition is invalid.");

            ClearLaunchAttempt("trail-setup-changed");
            SetSelectedCoopMission(trailId, missionId);
            TrailCustomizationLaunchOriginApi.SetCustomizedCoopTrail(trailId, missionId);
            try
            {
                self.CoopMissionChanged(trailId, missionId);
                if (self.singlePlayerCoop)
                    Shared.CoopAiStartPlanFactory.PrepareDirectPartner(self.currentLobby, self.AIVs, FRONT_Multiplayer.coopGame);
                if (notifyClients)
                    BroadcastSetup(self.currentLobby, trailId, missionId);

                if (self.singlePlayerCoop)
                {
                    FRONT_Multiplayer.skirmishGame = true;
                    FRONT_Multiplayer.coopGame = true;
                    FRONT_Multiplayer.coopGame_IsHost = true;
                    FRONT_Multiplayer.customCoopGame = false;
                    (MpLocalReadyField ?? throw new MissingFieldException(typeof(FRONT_Multiplayer).FullName, "MPLocalReady"))
                        .SetValue(self, false);
                    (MpLocalReadyLockedField ?? throw new MissingFieldException(typeof(FRONT_Multiplayer).FullName, "MPLocalReadyLocked"))
                        .SetValue(self, false);
                    MainViewModel.Instance.SkirmishSetupMode = true;
                    MainViewModel.Instance.MultiplayerSetupMode = false;
                    MainViewModel.Instance.Show_SkirmishRandomAI = true;
                    MainViewModel.Instance.Show_SkirmishTeams = true;
                    MainViewModel.Instance.Show_MPIsHost = true;
                    MainViewModel.Instance.Show_MPSteamIdentity = false;
                    RequireMethod(ShowSetupScreenMethod, "ShowSetupScreen").Invoke(self, null);
                }
                else
                {
                    RequireMethod(ShowSetupScreenMethod, "ShowSetupScreen").Invoke(self, null);
                }
            }
            catch
            {
                TrailCustomizationLaunchOriginApi.Clear();
                throw;
            }

            MainViewModel.Instance.Show_CoopHostInvitePane = false;
            MainViewModel.Instance.Show_CoopHostJoinedPane = false;
            MainViewModel.Instance.Show_CoopClientPane = false;
            MainViewModel.Instance.Show_CoopMapIcons = false;
            MainViewModel.Instance.Show_CoopAIAllyPanel = false;
            MainViewModel.Instance.Show_CoopOptions = false;
            MainViewModel.Instance.Show_CoopWaiting = false;
            MainViewModel.Instance.Show_MPSharing = false;
            Shared.CoopTrailSetupPresentation.Refresh(self);
            MainViewModel.Instance.Show_MultiplayerSetup = true;
            if (trailId == 0) MainViewModel.Instance.Show_CoopTrail1 = false;
            if (trailId == 1) MainViewModel.Instance.Show_CoopTrail2 = false;
            if (trailId == 2) MainViewModel.Instance.Show_CoopTrail3 = false;
            if (trailId == 3) MainViewModel.Instance.Show_CoopTrail4 = false;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/OpenCoopTrailSetup", $"Opened standalone Coop Trail setup trail={trailId + 1}, mission={missionId}, source={source}.");
        }

        private bool BeginCoopLaunch(Platform_Multiplayer.MPLobby lobby, string command)
        {
            if (!TryGetCoopPeer(lobby, out ulong peer))
            {
                ClearLaunchAttempt("no-current-partner");
                return false;
            }
            if (!ReferenceEquals(lobby, Platform_Multiplayer.Instance?.activeLobby) || !IsLocalLobbyOwner(lobby))
            {
                ClearLaunchAttempt("lobby-owner-changed");
                return true;
            }
            if (aivSync.IsLaunchPending(lobby)) return true;

            CheckCoopLaunchTimeout();
            if (currentLaunch != null && launchFailureKey == null && IsCurrentLaunch(lobby)) return true;
            ClearLaunchAttempt("replaced-by-new-start");
            aivSync.RetireLaunchFailure(lobby);
            launchAttempt = launchAttempt == uint.MaxValue ? 1 : launchAttempt + 1;
            var request = CreatePacket(lobby, TrailCustomizationLaunchOriginApi.TrailId,
                TrailCustomizationLaunchOriginApi.MissionId);
            request.Launch = true;
            request.LaunchAttempt = launchAttempt;
            launchLobby = lobby;
            currentLaunch = new CoopTrailLaunchAttempt(request, peer, lobby.coopTrailID, lobby.coopSelectedMission,
                command, Stopwatch.GetTimestamp() + LaunchAckTimeoutSeconds * Stopwatch.Frequency);
            var result = channel.SendToSteamPeer(request, peer);
            if (!result.Submitted)
            {
                FailLaunchAttempt("BugfixesAndQoL.CoopLaunchSendFailed", result.Reason);
                return true;
            }
            // Vanilla can consume GO in the same Unity update that enqueues this message.
            // Continue the original button command only after the client applies the origin.
            ArmLaunchTimeout();
            Shared.DebugLogHelper.LogInfo(log, "COOP_TRAIL_LAUNCH_WAITING " + DescribeLaunchAttempt());
            LobbyLaunchStatus.RequestRefresh();
            return true;
        }

        private void OnLobbyStateChanged(LobbyStateSnapshot snapshot)
        {
            if (Shared.UnityMainThreadDispatch.IsMainThread) CheckCoopLaunchTimeout();
            else Shared.UnityMainThreadDispatch.TryEnqueue(CheckCoopLaunchTimeout);
        }

        private void CheckCoopLaunchTimeout()
        {
            if (currentLaunch == null) return;
            if (!IsCurrentLaunch(Platform_Multiplayer.Instance?.activeLobby))
            {
                ClearLaunchAttempt("lobby-selection-or-partner-changed");
                return;
            }
            if (launchFailureKey != null) return;
            if (currentLaunch.HasExpired(Stopwatch.GetTimestamp()))
                FailLaunchAttempt("BugfixesAndQoL.CoopLaunchTimeout", "Client confirmation was not received within 10 seconds.");
            else ArmLaunchTimeout();
        }

        private void ArmLaunchTimeout() => launchTimeout.Change(Math.Max(1,
            (int)Math.Ceiling((currentLaunch.Deadline - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency)), Timeout.Infinite);

        private bool IsCurrentLaunch(Platform_Multiplayer.MPLobby lobby) =>
            lobby != null && ReferenceEquals(lobby, launchLobby) && lobby.isHost && IsLocalLobbyOwner(lobby) &&
            string.IsNullOrEmpty(lobby.startGame) && TryGetCoopPeer(lobby, out ulong peer) && IsEffectiveEnabled() &&
            TrailCustomizationLaunchOriginApi.Origin == TrailCustomizationLaunchOriginKind.CustomizedCoopTrail &&
            currentLaunch.MatchesSelection(lobby.id.m_SteamID, peer, lobby.coopTrailID, lobby.coopSelectedMission,
                TrailCustomizationLaunchOriginApi.TrailId, TrailCustomizationLaunchOriginApi.MissionId);

        private IEnumerable<LobbyLaunchStatusItem> ProvideCoopLaunchStatus(LobbyLaunchStatusQuery query)
        {
            if (currentLaunch == null || !query.IsHost || !ReferenceEquals(query.Lobby?.currentLobby, launchLobby) ||
                query.LobbyId != currentLaunch.Request.LobbyId || launchLobby.coopTrailID != currentLaunch.LobbyTrail ||
                launchLobby.coopSelectedMission != currentLaunch.LobbyMission) yield break;

            yield return new LobbyLaunchStatusItem(SerpLocalization.Get(launchFailureKey ?? "BugfixesAndQoL.CoopLaunchWaiting"),
                launchFailureKey == null ? LobbyLaunchStatusKind.Loading : LobbyLaunchStatusKind.Blocking,
                DescribeLaunchAttempt());
        }

        private string DescribeLaunchAttempt() => $"lobby={currentLaunch.Request.LobbyId} " +
            $"attempt={currentLaunch.Request.LaunchAttempt} peer={currentLaunch.Peer} " +
            $"trail={currentLaunch.Request.TrailId} mission={currentLaunch.Request.MissionId}";

        private void ClearLaunchAttempt(string reason)
        {
            if (currentLaunch == null) return;
            Shared.DebugLogHelper.LogInfo(log, $"COOP_TRAIL_LAUNCH_RETIRED {DescribeLaunchAttempt()} reason={reason}");
            currentLaunch = null;
            launchLobby = null;
            launchFailureKey = null;
            launchTimeout.Change(Timeout.Infinite, Timeout.Infinite);
            LobbyLaunchStatus.RequestRefresh();
        }

        private void FailLaunchAttempt(string key, string detail)
        {
            launchFailureKey = key;
            launchTimeout.Change(Timeout.Infinite, Timeout.Infinite);
            Shared.DebugLogHelper.LogError(log, $"COOP_TRAIL_LAUNCH_FAILED {DescribeLaunchAttempt()} reason={detail}");
            LobbyLaunchStatus.RequestRefresh();
        }

        private static bool TryGetCoopPeer(Platform_Multiplayer.MPLobby lobby, out ulong peer)
        {
            peer = 0;
            if (lobby.id.m_SteamID == 0 || lobby.members == null) return false;
            foreach (var member in lobby.members)
            {
                if (member == null || member.IsSelf() || member.SkirmishMember || member.dummyToBeKicked) continue;
                if (peer != 0) return false;
                peer = member.id.m_SteamID;
            }
            return peer != 0;
        }

        private static bool IsLocalLobbyOwner(Platform_Multiplayer.MPLobby lobby)
        {
            CSteamID owner = SteamMatchmaking.GetLobbyOwner(lobby.id);
            return owner.m_SteamID != 0 && owner == SteamUser.GetSteamID();
        }

        private void BroadcastSetup(Platform_Multiplayer.MPLobby lobby, int trailId, int missionId)
        {
            if (lobby == null || !ReferenceEquals(lobby, Platform_Multiplayer.Instance?.activeLobby) ||
                lobby.id.m_SteamID == 0) return;
            var result = channel.SendToLobby(CreatePacket(lobby, trailId, missionId));
            if (!result.Submitted) ReportSendFailure(result);
        }

        private static TrailCustomizationPacket CreatePacket(Platform_Multiplayer.MPLobby lobby, int trailId, int missionId) =>
            new TrailCustomizationPacket
            {
                ProtocolVersion = TrailCustomizationPacket.CurrentProtocolVersion,
                TrailId = trailId,
                MissionId = missionId,
                LobbyId = lobby.id.m_SteamID,
            };

        private void ReportSendFailure(NetworkSendResult result) =>
            Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/Send",
                "Could not send Coop Trail customization: " + result.Reason);

        private void OnPacket(NetworkMessage<TrailCustomizationPacket> message) =>
            ProcessPacket(message.Packet, new CSteamID(message.SenderSteamId));

        private void ProcessPacket(TrailCustomizationPacket packet, CSteamID senderSteamId)
        {
            try
            {
                var activeLobby = Platform_Multiplayer.Instance?.activeLobby;
                if (packet == null || !packet.IsValidForLobby(activeLobby?.id.m_SteamID ?? 0))
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/ProcessPacket.rejected-invalid-trail-customization", "Rejected invalid Trail customization packet.");
                    return;
                }
                FRONT_Multiplayer self = MainViewModel.viewModelLoaded ? MainViewModel.Instance?.FRONTMultiplayer : null;
                if (!initialized || !IsEffectiveEnabled() || self?.currentLobby == null ||
                    !ReferenceEquals(self.currentLobby, activeLobby) ||
                    self.singlePlayerCoop || !self.currentLobby.coopTrailGame)
                {
                    Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/ProcessPacket.ignored-trail-customization-packet", "Ignored Trail customization packet outside the active Coop lobby.");
                    return;
                }
                if (packet.LaunchAck)
                {
                    ConfirmCoopLaunch(self, packet, senderSteamId.m_SteamID);
                    return;
                }
                CSteamID host = SteamMatchmaking.GetLobbyOwner(activeLobby.id);
                if (activeLobby.isHost || host.m_SteamID == 0 || senderSteamId != host)
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/ProcessPacket.rejected-trail-customization-packet", "Rejected Trail customization packet from a sender that is not the lobby host.");
                    return;
                }
                if (packet.Launch)
                {
                    TrailCustomizationLaunchOriginApi.SetCustomizedCoopTrail(packet.TrailId, packet.MissionId);
                    var acknowledgement = CreatePacket(activeLobby, packet.TrailId, packet.MissionId);
                    acknowledgement.Launch = acknowledgement.LaunchAck = true;
                    acknowledgement.LaunchAttempt = packet.LaunchAttempt;
                    var result = channel.SendToSteamPeer(acknowledgement, host.m_SteamID);
                    if (!result.Submitted) ReportSendFailure(result);
                    return;
                }
                OpenCoopTrailSetup(self, packet.TrailId, packet.MissionId, false, "authenticated host packet");
            }
            catch (Exception exception)
            {
                TrailCustomizationLaunchOriginApi.Clear();
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/TrailCustomizationFeature/ProcessPacket.could-not-apply-trail", "Could not apply Trail customization packet: " + exception);
            }
        }

        private void ConfirmCoopLaunch(FRONT_Multiplayer self, TrailCustomizationPacket packet, ulong sender)
        {
            var lobby = self.currentLobby;
            CheckCoopLaunchTimeout();
            if (currentLaunch == null || launchFailureKey != null || !IsCurrentLaunch(lobby) ||
                !currentLaunch.TryConfirm(packet, sender, Stopwatch.GetTimestamp())) return;

            string command = currentLaunch.Command;
            ClearLaunchAttempt("partner-confirmed");
            resumingLaunch = true;
            try { self.ButtonClicked(command); }
            finally { resumingLaunch = false; }
        }

        private static void SetSelectedCoopMission(int trailId, int missionId)
        {
            FrontendMenus.CurrentSelectedTrail = trailId + 21;
            if (trailId == 0) FrontendMenus.CurrentSelectedTrailCoop1Mission = missionId;
            if (trailId == 1) FrontendMenus.CurrentSelectedTrailCoop2Mission = missionId;
            if (trailId == 2) FrontendMenus.CurrentSelectedTrailCoop3Mission = missionId;
            if (trailId == 3) FrontendMenus.CurrentSelectedTrailCoop4Mission = missionId;
        }

        private static bool IsCoopTrailOpenCommand(string command) =>
            string.Equals(command, "Coop", StringComparison.Ordinal) ||
            string.Equals(command, "Coop2", StringComparison.Ordinal) ||
            string.Equals(command, "Coop3", StringComparison.Ordinal) ||
            string.Equals(command, "Coop4", StringComparison.Ordinal);

        private static bool IsStartCommand(string command) =>
            string.Equals(command, "Play", StringComparison.Ordinal) ||
            string.Equals(command, "COOP_START", StringComparison.Ordinal);

        // "Custom" opens the plain Skirmish setup. The menus normally reach it through "Skirmish", but
        // a customized origin must not depend on that order to end.
        private static bool IsContextChangeCommand(string command) =>
            string.Equals(command, "Skirmish", StringComparison.Ordinal) ||
            string.Equals(command, "Custom", StringComparison.Ordinal) ||
            string.Equals(command, "MapEditor", StringComparison.Ordinal) ||
            string.Equals(command, "BackMain", StringComparison.Ordinal) ||
            string.Equals(command, "Coops", StringComparison.Ordinal) ||
            IsCoopTrailOpenCommand(command) ||
            string.Equals(command, "Trail", StringComparison.Ordinal) ||
            string.Equals(command, "Trail2", StringComparison.Ordinal) ||
            string.Equals(command, "Trail3", StringComparison.Ordinal) ||
            (command != null && command.StartsWith("Sands", StringComparison.Ordinal));

        private static MethodInfo RequireMethod(MethodInfo method, string name) =>
            method ?? throw new MissingMethodException(typeof(FRONT_Multiplayer).FullName, name);

        private static Hook InstallHook<TDelegate>(MethodBase target, TDelegate detour, out TDelegate original)
            where TDelegate : Delegate
        {
            if (target == null)
                throw new MissingMethodException("A required Trail customization method is unavailable.");
            var hook = new Hook(target, detour);
            original = hook.GenerateTrampoline<TDelegate>();
            return hook;
        }
    }
}
