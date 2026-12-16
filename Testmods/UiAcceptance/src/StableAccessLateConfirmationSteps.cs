using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using APIShared;
using APIShared.Savegames;
using APIShared.Simulation;
using BepInEx;
using CrusaderDE;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string StableHostNativeCheckpoint = "host-native-stable-wait";

        private static void RegisterStableAccessLateConfirmationChecks()
        {
            Runner.Register("StableSaveFault.ArmLate", _ => ArmStableSaveFault(lateHost: true));
            Runner.Register("StableSaveFault.ExpectHostNativeWaiting", ExpectStableSaveFaultHostNative);
            Runner.Register("StableSaveFault.RetryReady", ObserveStableSaveRetryReady);
        }

        private static IEnumerable<Wait> ObserveStableSaveRetryReady(Step step)
        {
            var agreement = typeof(MultiplayerSavePreparation).Assembly.GetType("APIShared.Economy.WorkerProductionAgreement", true);
            object round = GameSteps.Read(agreement, null, "round", BindingFlags.Static);
            var clock = Stopwatch.StartNew();
            long nextSample = 0;
            string previous = null;

            void Observe()
            {
                object ReadStatic(string name) => GameSteps.Read(agreement, null, name, BindingFlags.Static);
                object ReadInstance(object owner, string name) => GameSteps.Read(owner.GetType(), owner, name, BindingFlags.Instance);
                var current = ReadStatic("Current");
                var expected = ReadInstance(round, "expected");
                var reports = ReadInstance(round, "reports");
                var roster = (LobbyStateSnapshot)ReadStatic("roster");
                string token = (string)ReadStatic("token");
                string code = (string)ReadInstance(current, "Code");
                string state = $"lobby={Lobby.currentLobby.id.m_SteamID} rosterLobby={roster?.LobbyId} peers={roster?.Players.Count} " +
                    $"localIsAgreementHost={Equals(ReadStatic("host"), ReadStatic("localId"))} mapSelected={ReadStatic("PreparedDataPath") != null} " +
                    $"code={(code.Length == 0 ? "Ready" : code)} round={token} committed={ReadStatic("committed")} " +
                    $"reports={ReadInstance(reports, "Count")}/{ReadInstance(expected, "Count")} sendFailure={ReadStatic("LastSendFailure")}";
                if (state == previous) return;
                previous = state;
                AcceptLog.Info("AI_STABLE_SAVE_RETRY_AGREEMENT " + state);
            }

            foreach (var wait in Ready(step))
            {
                if (!(wait is Until pending)) { yield return wait; continue; }
                yield return new Until(pending.What, () =>
                {
                    bool done = pending.Condition();
                    if (LobbyReady() && (done || clock.ElapsedMilliseconds >= nextSample))
                    {
                        nextSample = clock.ElapsedMilliseconds + 1000;
                        Observe();
                    }
                    return done;
                });
            }
        }

        private static IEnumerable<Wait> ExpectStableSaveFaultHostNative(Step step)
        {
            var trial = stablePostConfirmation ?? throw new StepFailure("the late-host probe was not armed");
            yield return new Until("the admitted host loaded the save and is waiting for its peer", () => trial.LateHostReady);
            trial.PublishLateHostEvidence();
        }

        private sealed partial class PostConfirmationTrial
        {
            private static readonly Regex LateHostFault = new Regex(
                "WORKER_PRODUCTION_WORLD_BLOCKED: " + Regex.Escape(NativeAdmissionPeerReason), RegexOptions.CultureInvariant);
            private MissionContext nativeHostContext;
            private int nativeHostTick, nativeHostSimulationTicks;
            private long nativeHostEvidenceStart;
            private bool hostWaitingProved;

            internal bool LateHostReady => issue != null || nativeHostContext != null;

            private void RecordLateHostNativeLoad(MissionContext context)
            {
                Runner.Require(context.Mode.IsRealMultiplayer && SimulationClock.TryGetCurrentTick(context, out nativeHostTick),
                    "the host did not publish the saved native clock");
                nativeHostSimulationTicks = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                nativeHostContext = context;
            }

            internal void PublishLateHostEvidence()
            {
                Runner.Require(issue == null, issue);
                Runner.Require(IsHost && lateHost && nativeLoadEntered && nativeLoaded && nativeHostContext != null && !finished,
                    "the host has no active native save to observe");
                var platform = Platform_Multiplayer.Instance;
                bool monitoring = (bool)GameSteps.Read(typeof(Platform_Multiplayer), platform, "monitoringForGameStart", BindingFlags.Instance);
                var view = MainViewModel.Instance;
                Runner.Require(monitoring && Director.instance != null && !Director.instance.SimRunning &&
                    !Platform_Multiplayer.MPGameActive && view.Show_InGame && view.Show_MP_LoadingBlack &&
                    FatControler.currentScene == Enums.SceneIDS.ActualMainGame && ReferenceEquals(platform.activeLobby, lobby),
                    "the natively loaded host is not waiting on the original multiplayer start");
                Runner.Require(Interlocked.Read(ref UiAcceptancePlugin.StartedSession) == nativeHostContext.SessionId,
                    "the host did not reach managed-ready state before the client was released");
                lock (HuntSteps.Engine())
                    Runner.Require(SimulationClock.TryGetCurrentTick(nativeHostContext, out int tick) && tick == nativeHostTick &&
                        Volatile.Read(ref UiAcceptancePlugin.Ticks) == nativeHostSimulationTicks,
                        "the host's native clock advanced before the client was released");
                nativeHostEvidenceStart = AcceptLog.Position;
                hostWaitingProved = true;
                AcceptLog.Info($"AI_STABLE_SAVE_FAULT_NATIVE_WAIT token={token} session={nativeHostContext.SessionId} archiveTick={nativeHostTick}");
            }

            private void WaitForNativeHost()
            {
                // NativeLoading is delivered on Unity before taking the native engine monitor.
                // This bounded test-only hold is after the client acknowledgement, so host
                // native loading and the separate runner can continue without this callback.
                string path = Path.Combine(Paths.ConfigPath, "UiAcceptance", AcceptLog.RunId + "-" + StableHostNativeCheckpoint + ".ok");
                string expected = AcceptLog.RunId + "\r\n";
                var watch = Stopwatch.StartNew();
                IOException lastReadError = null;
                while (watch.ElapsedMilliseconds < 12000)
                {
                    try
                    {
                        if (File.Exists(path))
                        {
                            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                            using var reader = new StreamReader(stream);
                            Runner.Require(string.Equals(reader.ReadToEnd(), expected, StringComparison.Ordinal),
                                "the host native checkpoint does not identify this paired run");
                            var preparation = MultiplayerSavePreparation.Current;
                            Runner.Require(preparation?.OperationId == token && preparation.Phase == MultiplayerSavePreparationPhase.NativeLoading,
                                "the confirmed client save preparation changed while waiting for the host");
                            AcceptLog.Info($"AI_STABLE_SAVE_FAULT_NATIVE_WAIT_RECEIVED token={token}");
                            return;
                        }
                    }
                    catch (IOException error) { lastReadError = error; }
                    Thread.Sleep(20);
                }
                throw new StepFailure("the host did not prove its native waiting state within the bounded client hold" +
                    (lastReadError == null ? "" : "; last checkpoint read: " + lastReadError.Message));
            }

            internal void OnLateMissionEnd(MissionLifecycleNotification notification)
            {
                if (!IsHost || !lateHost || nativeHostContext == null || notification.Context?.SessionId != nativeHostContext.SessionId) return;
                try
                {
                    int simulationTicks = Volatile.Read(ref UiAcceptancePlugin.Ticks) - nativeHostSimulationTicks;
                    Runner.Require(hostWaitingProved && notification.HasStarted && simulationTicks == 0 &&
                        AcceptLog.Count(nativeHostEvidenceStart, LateHostFault) > 0,
                        "the waiting host did not retire this native session without advancing its simulation after the peer fault");
                    AcceptLog.Info($"AI_STABLE_SAVE_FAULT_BOUND_RETIRED token={token} session={nativeHostContext.SessionId} " +
                        $"archiveTick={nativeHostTick} simulationTicks={simulationTicks}");
                    finished = true;
                }
                catch (Exception error) { issue = error.Message; }
            }

            private void CheckLateHostRecovery()
            {
                Runner.Require(finished && hostWaitingProved && MultiplayerSavePreparation.Current == null &&
                    UiAcceptancePlugin.Missions.Current?.SessionId != nativeHostContext.SessionId &&
                    Interlocked.Read(ref UiAcceptancePlugin.StartedSession) == nativeHostContext.SessionId &&
                    Volatile.Read(ref UiAcceptancePlugin.Ticks) == nativeHostSimulationTicks,
                    "the late host did not retire its native session before simulation or started another session unexpectedly");
            }
        }
    }
}
