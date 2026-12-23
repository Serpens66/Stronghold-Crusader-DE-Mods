using System;
using System.Linq;
using System.Reflection;
using APIShared.Networking;
using APIShared.Savegames;
using HarmonyLib;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private sealed partial class PostConfirmationTrial
        {
            private const BindingFlags CoordinatorPrivate = BindingFlags.Static | BindingFlags.NonPublic;
            private object retiredCancellation, saveChannel;
            private MethodInfo sendSaveMessage;
            private string replayedDuring;

            internal void ArmRetiredSaveCancellation()
            {
                var coordinator = typeof(MultiplayerSavePreparation).Assembly.GetType("APIShared.SavegameLoadCoordinator", true);
                var packet = coordinator.Assembly.GetType("APIShared.SavegameLoadPacket", true);
                if (IsHost)
                {
                    var message = typeof(NetworkMessage<>).MakeGenericType(packet);
                    var receive = coordinator.GetMethod("Receive", CoordinatorPrivate, null, new[] { message }, null);
                    Runner.Require(receive?.ReturnType == typeof(void) && receive.GetMethodBody() != null,
                        "the managed save readiness receiver differs");
                    FrameworkPlugin.Harmony.Patch(receive,
                        prefix: new HarmonyMethod(typeof(PostConfirmationTrial), nameof(BeforeSaveReadinessReceive)),
                        postfix: new HarmonyMethod(typeof(PostConfirmationTrial), nameof(AfterSaveReadinessReceive)));
                }
                else
                {
                    var reply = coordinator.GetMethod("Reply", CoordinatorPrivate, null, new[] { typeof(int), typeof(string) }, null);
                    saveChannel = GameSteps.Read(coordinator, null, "channel", BindingFlags.Static);
                    sendSaveMessage = saveChannel?.GetType().GetMethod("SendToSteamPeer", new[] { packet, typeof(ulong) });
                    Runner.Require(reply?.ReturnType == packet && reply.GetMethodBody() != null &&
                        sendSaveMessage?.ReturnType == typeof(NetworkSendResult), "the managed save readiness sender differs");
                    FrameworkPlugin.Harmony.Patch(reply,
                        postfix: new HarmonyMethod(typeof(PostConfirmationTrial), nameof(ObserveSaveReadinessReply)));
                }
            }

            private static void ObserveSaveReadinessReply(int __0, object __result)
            {
                var trial = stablePostConfirmation;
                if (trial == null || trial.IsHost || trial.token == null || __result == null) return;
                string packetToken = (string)ReadPacket(__result, "Token");
                if (__0 == 3 && !trial.cleared && packetToken == trial.token)
                {
                    trial.retiredCancellation = __result;
                    return;
                }

                if (__0 != 1 || !trial.cleared || trial.replayedDuring != null || trial.retiredCancellation == null) return;
                var current = MultiplayerSavePreparation.Current;
                if (current?.Phase != MultiplayerSavePreparationPhase.Preparing || current.HumanPeers.Count != 2 ||
                    current.OperationId != packetToken || packetToken == trial.token || current.LobbyId == trial.lobby.id.m_SteamID ||
                    !string.Equals(current.SaveName, (string)ReadPacket(trial.retiredCancellation, "SaveName"), StringComparison.Ordinal)) return;

                // Submit the original cancellation before the regular acknowledgement on the same reliable channel.
                var result = (NetworkSendResult)trial.sendSaveMessage.Invoke(trial.saveChannel,
                    new[] { trial.retiredCancellation, (object)current.HostId });
                Runner.Require(result.Submitted, "the retired cancellation was not submitted: " + result.Reason);
                trial.replayedDuring = current.OperationId;
                AcceptLog.Info($"AI_STABLE_SAVE_STALE_SENT retired={trial.token} retry={trial.replayedDuring}");
            }

            private static void BeforeSaveReadinessReceive(object __0, out MultiplayerSavePreparationSnapshot __state)
            {
                __state = null;
                var trial = stablePostConfirmation;
                var current = MultiplayerSavePreparation.Current;
                if (trial == null || !trial.IsHost || !trial.cleared || trial.replayedDuring != null ||
                    current?.Phase != MultiplayerSavePreparationPhase.Preparing || current.HumanPeers.Count != 2 ||
                    current.OperationId == trial.token || current.LobbyId == trial.lobby.id.m_SteamID) return;
                var packet = ReadPacket(__0, "Packet");
                if (packet == null || (int)ReadPacket(packet, "Operation") != 3 || (string)ReadPacket(packet, "Token") != trial.token ||
                    (ulong)ReadPacket(packet, "Lobby") != trial.lobby.id.m_SteamID ||
                    !string.Equals((string)ReadPacket(packet, "SaveName"), current.SaveName, StringComparison.Ordinal)) return;
                ulong sender = (ulong)ReadPacket(__0, "SenderSteamId");
                if (sender != current.HostId && current.HumanPeers.Contains(sender)) __state = current;
            }

            private static void AfterSaveReadinessReceive(MultiplayerSavePreparationSnapshot __state)
            {
                if (__state == null) return;
                var trial = stablePostConfirmation;
                Runner.Require(ReferenceEquals(MultiplayerSavePreparation.Current, __state),
                    "the retired cancellation changed the active retry preparation");
                trial.replayedDuring = __state.OperationId;
                AcceptLog.Info($"AI_STABLE_SAVE_STALE_IGNORED retired={trial.token} retry={trial.replayedDuring} phase={__state.Phase}");
            }

            private void CheckRetiredSaveCancellation()
            {
                Runner.Require(replayedDuring == retryToken,
                    IsHost ? "the host did not observe the original cancellation during the retry" :
                    "the client did not replay the original cancellation during the retry");
            }

            private static object ReadPacket(object owner, string member) =>
                GameSteps.Read(owner.GetType(), owner, member, BindingFlags.Instance);
        }
    }
}
