using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using APIShared.Multiplayer;
using APIShared.Simulation;
using CrusaderDE;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string GateAdmissionFeature = "BugfixesAndQoL_Serp/gatehouse-living-capture-v1";
        private const string GateAdmissionLocal = GateAdmissionFeature + ": The agreed gatehouse capture hook is unavailable.";
        private const string NativeAdmissionPeerReason = "A multiplayer peer could not safely admit the agreed simulation rules. See that peer's log for the failed feature.";
        private static long gateAdmissionLog, gateAdmissionSession;
        private static int gateAdmissionRejected, gateAdmissionPending, gateAdmissionTicks;
        private static object gateAdmissionEntry;
        private static FieldInfo gateAdmissionValidator;
        private static Func<bool, string> normalGateAdmission;

        internal static void RegisterGateAdmissionTest()
        {
            Runner.Register("GateAdmission.Arm", ArmGateAdmission);
            Runner.Register("GateAdmission.Play", PlayGateAdmission);
            Runner.Register("GateAdmission.ExpectRejection", ExpectGateAdmissionRejection);
        }

        private static IEnumerable<Wait> ArmGateAdmission(Step step)
        {
            Runner.Require(LobbyReady() && UiAcceptancePlugin.Missions.Current == null, "arm before the agreed map start");
            gateAdmissionLog = AcceptLog.Position;
            gateAdmissionSession = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            Volatile.Write(ref gateAdmissionPending, 1);
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "gate-admission-progress", tick =>
            {
                if (tick > 0 && Volatile.Read(ref gateAdmissionPending) != 0)
                    Interlocked.Increment(ref gateAdmissionTicks);
            }, out string failure), failure);
            if (!Lobby.currentLobby.isHost)
            {
                var entries = (IEnumerable)GameSteps.Read(typeof(SimulationAgreement), null, "Features", BindingFlags.Static);
                gateAdmissionEntry = entries.Cast<object>().Single(e =>
                    (string)GameSteps.Read(e.GetType(), e, "Key", BindingFlags.Instance) == GateAdmissionFeature);
                const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
                gateAdmissionValidator = gateAdmissionEntry.GetType().GetField("ValidateAdmission", Fields);
                normalGateAdmission = gateAdmissionValidator?.GetValue(gateAdmissionEntry) as Func<bool, string>;
                var runtime = GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLRuntime::processGatehouseLivingCaptureRuntime");
                var reference = runtime?.GetType().GetField("referenceAddress", Fields);
                Runner.Require(normalGateAdmission != null && reference?.FieldType == typeof(ulong) &&
                    (ulong)reference.GetValue(runtime) != 0, "the native capture fixture must start with an intact inspected hook");

                gateAdmissionValidator.SetValue(gateAdmissionEntry, new Func<bool, string>(selected =>
                {
                    if (Interlocked.Increment(ref gateAdmissionRejected) != 1) return normalGateAdmission(selected);
                    if (!selected) return "Test expected both peers to select the intact capture hook.";
                    object address = reference.GetValue(runtime);
                    // Exercise the real validator with an unavailable inspection reference, without
                    // patching executable memory or changing pre-launch readiness.
                    reference.SetValue(runtime, 0UL);
                    try { return normalGateAdmission(selected); }
                    finally { reference.SetValue(runtime, address); }
                }));
            }
            yield break;
        }

        private static IEnumerable<Wait> PlayGateAdmission(Step step)
        {
            Runner.Require(LobbyReady() && Lobby.currentLobby.isHost, "host must attempt the actual lobby Play command");
            Lobby.ButtonClicked("Play");
            yield break;
        }

        private static IEnumerable<Wait> ExpectGateAdmissionRejection(Step step)
        {
            bool host = Runner.Active.Role == "host";
            var reason = new Regex(Regex.Escape(host ? NativeAdmissionPeerReason : GateAdmissionLocal),
                RegexOptions.CultureInvariant);
            try
            {
                yield return new Until("specific admission denial and usable frontend", () =>
                {
                    var view = MainViewModel.Instance;
                    return AcceptLog.Count(gateAdmissionLog, reason) != 0 &&
                        FatControler.currentScene == Enums.SceneIDS.FrontEnd && view.Show_Frontend &&
                        !view.Show_InGame && Director.instance?.SimRunning != true && !Platform_Multiplayer.MPGameActive;
                });
                // The host can load its native map before receiving the late client refusal.
                // Neither peer may advance simulation, and the rejecting client may not
                // publish a started mission.
                Runner.Require(Volatile.Read(ref gateAdmissionTicks) == 0 &&
                    (host || Interlocked.Read(ref UiAcceptancePlugin.StartedSession) == gateAdmissionSession &&
                        Volatile.Read(ref gateAdmissionRejected) == 1),
                    $"the rejected map advanced {Volatile.Read(ref gateAdmissionTicks)} simulation ticks or the client admitted it");
                if (GameSteps.ConfirmationVisible()) MainViewModel.Instance.ButtonConfirmationCommand.Execute("1");
                AcceptLog.Info($"GATE_ADMISSION_RECOVERED role={Runner.Active.Role} starts={gateAdmissionSession}");
            }
            finally
            {
                Volatile.Write(ref gateAdmissionPending, 0);
                if (gateAdmissionEntry != null)
                    gateAdmissionValidator.SetValue(gateAdmissionEntry, normalGateAdmission);
            }
        }
    }
}
