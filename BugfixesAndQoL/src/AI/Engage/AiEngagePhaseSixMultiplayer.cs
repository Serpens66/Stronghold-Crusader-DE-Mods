using System;
using System.Threading;
using APIShared;
using APIShared.Multiplayer;
using APIShared.Networking;
using APIShared.Simulation;
using Shared;

namespace BugfixesAndQoL
{
    internal sealed unsafe partial class AiEngagePhaseSixFixRuntime
    {
        private static AiEngagePhaseSixFixRuntime participant;
        private static volatile bool agreement;
        private StableAuthenticatedChoreChannel<AiEngageFailedTargetPacket> failureChannel;
        private bool multiplayerWorld, localHost, resyncReady, publicationReady;
        private int admissionHost, discardThroughTick, generation, pendingPublications;
        private const int PublicationRetryTicks = 20;
        private const string AgreementFeature = "engage-buildings-v1";
        private readonly (AiEngageFailedTargetPacket Packet, int RetryAt)[] deferredReports =
            new (AiEngageFailedTargetPacket, int)[PlayerLimit + 1];

        internal static void RegisterAgreement() =>
            SimulationAgreement.Register(BugfixesAndQoLPlugin.PluginGuid, AgreementFeature, false,
                () => Volatile.Read(ref participant)?.ReadyForMultiplayer == true, enabled => agreement = enabled);

        private bool ReadyForMultiplayer =>
            failureChannel != null && publicationReady && resyncReady && saveReady && restoreReady &&
            native.Integrity?.Invoke() == true && MultiplayerResyncData.CheckIntegrity();

        private bool CanUseTargets => worldReady && requested &&
            (!multiplayerWorld || agreement && !MultiplayerResyncEvents.IsInProgress);

        private bool CanObserveLocalOrder => !earlyRestore && CanUseTargets && (!multiplayerWorld || localHost);

        private void InitializeMultiplayer()
        {
            const string owner = BugfixesAndQoLPlugin.PluginGuid;
            bool recordReady = MultiplayerResyncData.TryRegister(owner, TargetRecord, 1, MaximumRecord + sizeof(int),
                CaptureRepairTargets, PrepareRepairTargets, CommitRepairTargets, out string recordReason);
            if (!recordReady) DebugLogHelper.LogError(log, "AI Engage resync record: " + recordReason);
            bool eventsReady = MultiplayerResyncEvents.TryRegister(owner, "engage-buildings-v1",
                ResetForRepair, ResetAfterRepair, out string eventReason);
            if (!eventsReady) DebugLogHelper.LogError(log, "AI Engage repair lifecycle: " + eventReason);
            resyncReady = recordReady && eventsReady;

            try
            {
                failureChannel = ApiShared.ForMod(owner).Network.RegisterStableAuthenticatedChore<AiEngageFailedTargetPacket>(
                    "engage-building-failure", 1, ReceiveFailureSafely, new AuthenticatedChoreChannelOptions<AiEngageFailedTargetPacket>
                    {
                        MaximumPayloadBytes = 80,
                        ValidatePayload = ValidFailure,
                    });
                publicationReady = SimulationTickEvents.TryRegister(owner, "engage-building-failures", PublishFailures, out string reason);
                if (!publicationReady) throw new InvalidOperationException(reason);
                Volatile.Write(ref participant, this);
            }
            catch (Exception error)
            {
                DebugLogHelper.LogError(log, "AI Engage Units multiplayer setup: " + error);
            }
        }

        private bool BeginMultiplayerWorld(GameplaySessionStartedContext context)
        {
            if (!agreement) return true;
            // Bind after mission load so a saved roster's final player slots are available.
            if (!resyncReady || !publicationReady ||
                !MultiplayerTimeControlRosterPolicy.TryGetActiveHostPlayerId(MultiplayerRoster.Snapshot(), out admissionHost) ||
                !SimulationClock.TryGetCurrentTick(context.Notification.Context, out discardThroughTick)) return false;
            localHost = MultiplayerRoster.IsLocalHost();
            return localHost == context.Notification.Context.IsHost;
        }

        private void ResetTargets()
        {
            Array.Clear(groups, 0, groups.Length);
            Array.Clear(deferredReports, 0, deferredReports.Length);
            Volatile.Write(ref pendingPublications, 0);
            generation++;
        }

        private void ResetForRepair()
        {
            lock (gate)
            {
                repairedTargets = null;
                foreach (var state in groups)
                    if (state != null) state.Pending = null;
                Array.Clear(deferredReports, 0, deferredReports.Length);
                Volatile.Write(ref pendingPublications, 0);
                generation++;
            }
        }

        private void ResetAfterRepair()
        {
            lock (gate)
            {
                if (!worldReady || !multiplayerWorld || !agreement) return;
                if (repairedTargets == null)
                    throw new InvalidOperationException("The repaired AI Engage world has no admitted target snapshot.");
                discardThroughTick = repairedTargets.Cutoff;
                groups = repairedTargets.Groups;
                repairedTargets = null;
            }
        }

        private void MarkFailureForPublication(int owner) =>
            Volatile.Write(ref pendingPublications, pendingPublications | (1 << owner));

        private void PublishFailures(int tick)
        {
            if (Volatile.Read(ref pendingPublications) == 0) return;
            lock (gate)
            {
                if (!CanObserveLocalOrder || !multiplayerWorld) return;
                int remaining = pendingPublications;
                for (int owner = 1; owner <= PlayerLimit; owner++)
                {
                    int bit = 1 << owner;
                    if ((remaining & bit) == 0) continue;
                    var state = groups[owner];
                    var receipt = state?.Pending;
                    if (receipt?.FailureTick == tick) continue; // Let all originals under this Chore finish.

                    if (receipt != null && receipt.FailureTick.HasValue)
                    {
                        state.Pending = null;
                        if (receipt.ObservationCount == 1 && IsRecent(tick, receipt.FailureTick.Value, RejectionTicks))
                        {
                            var key = state.Key;
                            deferredReports[owner] = (new AiEngageFailedTargetPacket
                            {
                                Owner = key.Owner, Tribe = key.Tribe, TribeGlobal = key.Global, Victim = key.Victim,
                                SiegeAttempt = key.Attempt, Building = receipt.Target.Id, BuildingGlobal = receipt.Target.Global,
                                FailureTick = receipt.FailureTick.Value,
                            }, tick);
                        }
                    }

                    var item = deferredReports[owner];
                    if (item.Packet != null && IsRecent(tick, item.Packet.FailureTick, RejectionTicks) &&
                        MatchesCurrentTarget(item.Packet, out _, out _))
                    {
                        if (unchecked(tick - item.RetryAt) < 0) continue;
                        int epoch = generation;
                        if (!UnityMainThreadDispatch.TryEnqueue(() => SendFailure(epoch, tick, item.Packet)))
                        {
                            deferredReports[owner] = (item.Packet, unchecked(tick + PublicationRetryTicks));
                            continue;
                        }
                    }
                    deferredReports[owner] = default;
                    remaining &= ~bit;
                }
                Volatile.Write(ref pendingPublications, remaining);
            }
        }

        private void SendFailure(int epoch, int dispatchedAt, AiEngageFailedTargetPacket packet)
        {
            lock (gate)
            {
                if (generation != epoch || !multiplayerWorld || !CanObserveLocalOrder ||
                    !MultiplayerRoster.IsLocalHost()) return;
            }
            var result = failureChannel.Send(packet);
            if (result.Submitted) return;

            // Unavailable confirms that the native enqueue did not accept the packet.
            // TransportFailed is ambiguous and must never produce a duplicate submission.
            if (result.Status == NetworkSendStatus.Unavailable)
            {
                lock (gate)
                {
                    if (epoch == generation && CanObserveLocalOrder && multiplayerWorld &&
                        deferredReports[packet.Owner].Packet == null)
                    {
                        deferredReports[packet.Owner] = (packet, unchecked(dispatchedAt + PublicationRetryTicks));
                        MarkFailureForPublication(packet.Owner);
                    }
                }
            }
            DebugLogHelper.LogWarningLimited(log, "engage-building-failure-queue",
                "AI Engage target report was not queued: " + result.Reason);
        }

        private void ReceiveFailureSafely(AuthenticatedChoreMessage<AiEngageFailedTargetPacket> message)
        {
            try { ReceiveFailure(message); }
            catch (Exception error)
            {
                SimulationAgreement.ReportFault(BugfixesAndQoLPlugin.PluginGuid, AgreementFeature, "target-failure-report-rejected",
                    $"An agreed AI Engage failure report could not be applied (senderSlot={message?.SenderPlayerId}, " +
                    $"command={message?.CommandId}, scheduledTick={message?.ScheduledTick}): {error.Message}", error);
            }
        }

        private void ReceiveFailure(AuthenticatedChoreMessage<AiEngageFailedTargetPacket> message)
        {
            var packet = message.Packet;
            lock (gate)
            {
                if (earlyRestore || !multiplayerWorld || !CanUseTargets || admissionHost <= 0 || message.SenderPlayerId != admissionHost ||
                    unchecked(packet.FailureTick - discardThroughTick) <= 0 ||
                    !MissionEvents.TryGetCurrentMapTick(out int tick) || !IsRecent(tick, packet.FailureTick, RejectionTicks) ||
                    !MatchesCurrentTarget(packet, out var key, out var cached))
                    return;

                var state = groups[key.Owner];
                if (state == null || !state.Key.Equals(key))
                    groups[key.Owner] = state = new GroupState(key);
                RejectTarget(state.Rejected, cached, packet.FailureTick, tick);
            }
        }

        private static bool MatchesCurrentTarget(AiEngageFailedTargetPacket packet, out GroupKey key, out Target cached) =>
            TryReadGroup(packet.Tribe, out key, out cached) && key.Owner == packet.Owner &&
            key.Global == packet.TribeGlobal && key.Victim == packet.Victim && key.Attempt == packet.SiegeAttempt &&
            cached.Id == packet.Building && cached.Global == packet.BuildingGlobal && IsLiveTarget(cached, key.Victim);

        private static bool ValidFailure(AiEngageFailedTargetPacket packet) => packet != null &&
            packet.Owner >= 1 && packet.Owner <= PlayerLimit && packet.Tribe > 0 && packet.TribeGlobal != 0 &&
            packet.Victim >= 1 && packet.Victim <= PlayerLimit && packet.Victim != packet.Owner &&
            packet.Building > 0 && packet.Building < AiEngagePhaseSixNative.BuildingIdLimit && packet.BuildingGlobal != 0;
    }
}
