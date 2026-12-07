using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using APIShared.Multiplayer;
using APIShared.Savegames;
using CrusaderDE;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string StablePostConfirmationId = "cyclades-stable-post-confirmation";
        private const string StableLateLocalReason = "Local simulation capability readiness changed after the multiplayer agreement.";
        private const string StableLatePeerReason = "A multiplayer peer could not admit the agreed AI building access rules.";
        private static PostConfirmationTrial stablePostConfirmation;

        internal static void RegisterStableAccessPostConfirmationChecks()
        {
            Runner.Register("StableSaveFault.Arm", ArmStableSaveFault);
            Runner.Register("StableSaveFault.Load", RequestStableSaveFault);
            Runner.Register("StableSaveFault.ExpectRejected", ExpectStableSaveFaultRejected);
            Runner.Register("StableSaveFault.Clear", _ => GameSteps.Do(ClearStableSaveFault));
            Runner.Register("StableSaveFault.ExpectRetryToken", _ => GameSteps.Do(() => stablePostConfirmation.CheckRetry()));
            RegisterStableAccessLateConfirmationChecks();
        }

        private static IEnumerable<Wait> ArmStableSaveFault(Step step) => ArmStableSaveFault(lateHost: false);

        private static IEnumerable<Wait> ArmStableSaveFault(bool lateHost)
        {
            Runner.Require(LobbyReady() && stablePostConfirmation == null && MultiplayerSavePreparation.Current == null,
                "the post-confirmation probe requires a new lobby without an active save preparation");
            var trial = new PostConfirmationTrial(Lobby, Interlocked.Read(ref UiAcceptancePlugin.StartedSession), lateHost);
            if (lateHost) trial.ArmRetiredSaveCancellation();
            Runner.Require(MultiplayerSavePreparation.TryRegisterObserver(UiAcceptancePlugin.Guid, StablePostConfirmationId,
                trial.OnPreparation, out string error, replayCurrent: false), error);
            Runner.Require(UiAcceptancePlugin.Missions.TryRegisterObserver(StablePostConfirmationId, null,
                lateHost ? trial.OnLateMissionEnd : null,
                trial.OnInitialization, out var diagnostic), diagnostic?.Reason);
            stablePostConfirmation = trial;
            yield break;
        }

        private static IEnumerable<Wait> RequestStableSaveFault(Step step)
        {
            Runner.Require(stablePostConfirmation?.IsHost == true, "only the prepared host can request this save load");
            foreach (Wait wait in LoadWithSavedModSettings(RunSaveName())) yield return wait;
        }

        private static IEnumerable<Wait> ExpectStableSaveFaultRejected(Step step)
        {
            var trial = stablePostConfirmation ?? throw new StepFailure("the post-confirmation probe was not armed");
            yield return new Until("the production coordinator rejected the exact save preparation", () => trial.Rejected);
            trial.Check();
            string lastPresentation = null;
            yield return new Until("the front end is visible and the multiplayer loading panel is hidden", () =>
            {
                if (!MainViewModel.viewModelLoaded) return false;
                var view = MainViewModel.Instance;
                var scene = FatControler.currentScene;
                // MasterController collapses the entire IngameUIScreens tree in the front end.
                // Its child MPLoadingBlackout can retain the old binding value after leaving.
                bool loading = view.Show_InGame && view.Show_MP_LoadingBlack;
                string presentation = $"scene={scene} frontend={view.Show_Frontend} inGame={view.Show_InGame} " +
                    $"loadingFlag={view.Show_MP_LoadingBlack} loadingVisible={loading} mainMenu={view.Show_Frontend_MainMenu} " +
                    $"activeLobby={Platform_Multiplayer.Instance?.activeLobby != null}";
                if (presentation != lastPresentation)
                {
                    AcceptLog.Info("AI_STABLE_SAVE_FAULT_PRESENTATION " + presentation);
                    lastPresentation = presentation;
                }
                return scene == Enums.SceneIDS.FrontEnd && view.Show_Frontend && !view.Show_InGame;
            });
            trial.Check();
        }

        private static void ClearStableSaveFault()
        {
            var trial = stablePostConfirmation ?? throw new StepFailure("the post-confirmation probe was not armed");
            trial.ClearAfterLeaving();
        }

        private sealed partial class PostConfirmationTrial
        {
            private readonly FRONT_Multiplayer owner;
            private readonly Platform_Multiplayer.MPLobby lobby;
            private readonly long originalSession;
            private readonly bool lateHost;
            private readonly string unavailableSentinel = new string("UiAcceptance save-native stable readiness fault".ToCharArray());
            private readonly FieldInfo startTime;
            private readonly FieldInfo unavailable;
            private readonly MethodInfo recheck;
            private DateTime originalStart;
            private string token, retryToken, issue;
            private bool hostHeld, clientConfirmed, clientInjected, clientRestored, nativeLoadEntered, nativeLoaded, finished, cleared;

            internal PostConfirmationTrial(FRONT_Multiplayer owner, long originalSession, bool lateHost)
            {
                this.owner = owner;
                lobby = owner.currentLobby;
                this.originalSession = originalSession;
                this.lateHost = lateHost;
                IsHost = lobby.isHost;
                const BindingFlags privateStatic = BindingFlags.Static | BindingFlags.NonPublic;
                if (IsHost && !lateHost)
                {
                    startTime = typeof(FRONT_Multiplayer).GetField("startGameTime", BindingFlags.Instance | BindingFlags.NonPublic);
                    Runner.Require(startTime?.FieldType == typeof(DateTime), "the Vanilla host-only load timer is unavailable");
                }
                else if (!IsHost)
                {
                    var runtime = typeof(AiBuildingAccessExemptions).Assembly.GetType("APIShared.Buildings.AiBuildingAccessNativeRuntime", true);
                    unavailable = runtime.GetField("unavailable", privateStatic);
                    recheck = runtime.GetMethod("Recheck", privateStatic, null, Type.EmptyTypes, null);
                    Runner.Require(unavailable?.FieldType == typeof(string) && recheck?.ReturnType == typeof(bool),
                        "the managed native-readiness diagnostic contract differs");
                }
            }

            internal bool IsHost { get; }
            internal bool Rejected => finished || issue != null;

            internal void OnPreparation(MultiplayerSavePreparationSnapshot snapshot)
            {
                if (snapshot.IsHost != IsHost ||
                    !string.Equals(Path.GetFileNameWithoutExtension(snapshot.SaveName), RunSaveName(), StringComparison.OrdinalIgnoreCase)) return;
                if (cleared && snapshot.Phase == MultiplayerSavePreparationPhase.NativeLoading)
                {
                    retryToken = snapshot.OperationId;
                    return;
                }
                if (finished || issue != null || snapshot.LobbyId != lobby.id.m_SteamID) return;
                try
                {
                    if (snapshot.Phase == MultiplayerSavePreparationPhase.Preparing && token == null)
                    {
                        Runner.Require(snapshot.HumanPeers.Count == 2, "the fault preparation must contain the two test peers");
                        token = snapshot.OperationId;
                    }
                    if (token == null || snapshot.OperationId != token) return;
                    if (IsHost && snapshot.Phase == MultiplayerSavePreparationPhase.Released)
                    {
                        Runner.Require(ReferenceEquals(owner.currentLobby, lobby), "the original host lobby was replaced before release");
                        string decision = RequireAgreedStableRule();
                        if (lateHost)
                        {
                            AcceptLog.Info($"AI_STABLE_SAVE_FAULT_RELEASED token={token} decision={decision} hostNativeHeld=False");
                            return;
                        }
                        // Keep the live lobby and Steam traffic active. Only the ordinary Vanilla
                        // host-side StartSave timer is postponed until this old lobby is left.
                        originalStart = (DateTime)startTime.GetValue(owner);
                        startTime.SetValue(owner, DateTime.MaxValue);
                        hostHeld = true;
                        AcceptLog.Info($"AI_STABLE_SAVE_FAULT_RELEASED token={token} decision={decision} hostNativeHeld=True");
                    }
                    else if (!IsHost && snapshot.Phase == MultiplayerSavePreparationPhase.NativeLoading)
                    {
                        clientConfirmed = true;
                        AcceptLog.Info($"AI_STABLE_SAVE_FAULT_CONFIRMED token={token}");
                        if (lateHost) WaitForNativeHost();
                    }
                    else if (snapshot.Phase == MultiplayerSavePreparationPhase.Ended)
                    {
                        // The late host completes managed loading before its simulation starts.
                        // Its preparation scope closes normally; the mission end proves recovery.
                        if (IsHost && lateHost && snapshot.EndReason == MultiplayerSavePreparationEndReason.ScopeFinished) return;
                        if (!IsHost && clientInjected) RestoreClientReadiness();
                        Runner.Require(snapshot.EndReason == MultiplayerSavePreparationEndReason.Rejected &&
                            (snapshot.Detail == StableLateLocalReason || snapshot.Detail == StableLatePeerReason ||
                            IsHost && snapshot.Detail?.EndsWith(": " + StableLateLocalReason, StringComparison.Ordinal) == true),
                            $"unexpected terminal preparation state {snapshot.EndReason}: {snapshot.Detail}");
                        AcceptLog.Info($"AI_STABLE_SAVE_FAULT_ENDED token={token} reason={snapshot.Detail}");
                        finished = true;
                    }
                }
                catch (Exception error) { issue = error.Message; }
            }

            internal void OnInitialization(MissionLifecycleNotification notification)
            {
                if (finished || issue != null || token == null || notification.Context?.IsSave != true ||
                    MultiplayerSavePreparation.Current?.OperationId != token) return;
                try
                {
                    if (notification.Phase == MissionInitializationPhase.NativeLoaded)
                    {
                        nativeLoaded = true;
                        if (IsHost && lateHost) RecordLateHostNativeLoad(notification.Context);
                    }
                    if (notification.Phase != MissionInitializationPhase.BeforeLoad) return;
                    nativeLoadEntered = true;
                    if (IsHost && lateHost) return;
                    Runner.Require(!IsHost && clientConfirmed, "the host reached native admission or the client lacked confirmed preparation");
                    string decision = RequireAgreedStableRule();
                    Runner.Require(unavailable.GetValue(null) == null && AiBuildingAccessExemptions.IsAvailable,
                        "the client hook was already unavailable before the one-shot fault");
                    // This checkpoint follows the coordinator's last prepared-guard evaluation
                    // and precedes SimulationAgreement.Admit. Leave the actual hooks installed.
                    unavailable.SetValue(null, unavailableSentinel);
                    clientInjected = true;
                    AcceptLog.Info($"AI_STABLE_SAVE_FAULT_INJECTED token={token} decision={decision} phase=BeforeLoad");
                }
                catch (Exception error) { issue = error.Message; }
            }

            internal void Check()
            {
                Runner.Require(issue == null, issue);
                if (IsHost && lateHost)
                {
                    CheckLateHostRecovery();
                    return;
                }
                Runner.Require(finished && MultiplayerSavePreparation.Current == null && !nativeLoaded &&
                    Interlocked.Read(ref UiAcceptancePlugin.StartedSession) == originalSession &&
                    (IsHost ? hostHeld && !nativeLoadEntered : clientConfirmed && clientInjected && clientRestored && nativeLoadEntered),
                    "the failed preparation was not retired cleanly before native initialization");
            }

            internal void ClearAfterLeaving()
            {
                Check();
                Runner.Require(GameSteps.MenuReady() && !ReferenceEquals(Platform_Multiplayer.Instance.activeLobby, lobby),
                    "the retired source lobby is still active");
                if (hostHeld && (DateTime)startTime.GetValue(owner) == DateTime.MaxValue)
                    startTime.SetValue(owner, originalStart);
                cleared = true;
                AcceptLog.Info($"AI_STABLE_SAVE_FAULT_RETIRED token={token}");
            }

            internal void CheckRetry()
            {
                Runner.Require(cleared && retryToken != null && retryToken != token,
                    "the successful retry did not confirm a distinct save preparation");
                if (lateHost) CheckRetiredSaveCancellation();
                AcceptLog.Info($"AI_STABLE_SAVE_FAULT_RETRY retired={token} retry={retryToken}");
            }

            private void RestoreClientReadiness()
            {
                Runner.Require(ReferenceEquals(unavailable.GetValue(null), unavailableSentinel),
                    "the test sentinel was replaced by a different native diagnostic");
                unavailable.SetValue(null, null);
                clientRestored = (bool)recheck.Invoke(null, null) && AiBuildingAccessExemptions.IsAvailable;
                Runner.Require(clientRestored, "native readiness did not recover after removing the test sentinel");
            }

            private static string RequireAgreedStableRule()
            {
                var accepted = GameSteps.Read(typeof(SimulationAgreement), null, "accepted", BindingFlags.Static);
                Runner.Require(accepted != null, "no acknowledged simulation agreement exists for this save preparation");
                string decisions = (string)GameSteps.Read(accepted.GetType(), accepted, "Enabled", BindingFlags.Instance);
                string rule = decisions?.Split(';').SingleOrDefault(item => item.StartsWith("APIShared_Serp/ai-building-access-v1.", StringComparison.Ordinal));
                Runner.Require(rule != null && !rule.EndsWith(".vanilla", StringComparison.Ordinal),
                    "the confirmed save did not require the native stall access rules before fault injection");
                return rule;
            }
        }
    }
}
