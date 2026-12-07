using System;
using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using APIShared.Multiplayer;
using APIShared.Simulation;
using APIShared.WorldMutations;
using SHCDESE.API.LowLevel;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private static string repairRegistrationFailure;

        internal static void RegisterMoatResyncAtNativeStartup(CrusaderLibraryLoadContext context)
        {
            if (!MultiplayerResyncEvents.TryRegister(UiAcceptancePlugin.Guid, "test-moat-escape-before",
                    () => { moatRescue?.BeforeRepair(); PendingRescueRepair.BeforeRepair(); }, () => { },
                    out repairRegistrationFailure, order: -200)) return;
            if (!MultiplayerResyncEvents.TryRegister(UiAcceptancePlugin.Guid, "test-pending-rescue-frozen",
                    PendingRescueRepair.ObserveFrozenRepair, () => { }, out repairRegistrationFailure, order: -50)) return;
            MultiplayerResyncEvents.TryRegister(UiAcceptancePlugin.Guid, "test-moat-escape-after",
                () => { }, () => { moatRescue?.AfterRepair(); PendingRescueRepair.AfterRepair(); },
                out repairRegistrationFailure, order: 200);
        }

        private sealed unsafe partial class MoatRescueProbe
        {
            // In the existing native repair runs, the checksum at N*200 opens repair at N*200+8.
            private const int RepairInjectionTick = 1970;
            private MethodInfo triggerRepair;
            private object repairFeature, ownerBefore;
            private string repairDigest;
            private long generationBefore;
            private int repairTick;
            private bool repaired;
            private readonly bool forceTransfer;

            internal string EscapeProofForRepair(int tick) => repairTick == tick ? repairDigest : null;

            private void PrepareRepair()
            {
                Runner.Require(string.IsNullOrEmpty(repairRegistrationFailure) && MultiplayerResyncEvents.IsAvailable,
                    "the native repair observers were not registered: " + repairRegistrationFailure);
                triggerRepair = GameSteps.FindType("MakeDesync.Plugin")?.GetMethod("TryQueueAcceptance",
                    BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string), typeof(int) }, null);
                Runner.Require(triggerRepair?.ReturnType == typeof(bool), "MakeDesync's existing repair trigger is unavailable");
                repairFeature = GameSteps.ResolveStatic("BugfixesAndQoL.TrappedUnitRescue.TrappedUnitRescueFeature::processOwner");
                Runner.Require(repairFeature != null, "the admitted rescue owner is unavailable");
            }

            private void QueueRepair()
            {
                var mission = UiAcceptancePlugin.Missions.Current;
                Runner.Require(mission?.Mode.IsRealMultiplayer == true && mission.Mode.RealNetworkGameMembers == 2,
                    "the test checksum difference requires the two-peer mission");
                if (mission.IsHost == false)
                    Runner.Require((bool)triggerRepair.Invoke(null, new object[] { "units", -1 }),
                        "the client repair trigger refused the controlled lord-health difference");
            }

            private void RequireOutsideRepair()
            {
                if (testRepair) Runner.Require(!MultiplayerResyncEvents.IsInProgress, "an owned move ran during native repair");
            }

            internal void BeforeRepair()
            {
                if (!Active || !testRepair) return;
                try
                {
                    Runner.Require(repairTick == 0 && calls == 1 && nativeResult == 1 && completedBrush &&
                        SimulationTickEvents.TryGetCurrentTick(out repairTick) && repairTick > moveTick &&
                        WorldMutationEvents.TryGetCurrentWorld(out long sid, out generationBefore) && sid == session,
                        $"repair missed the ongoing native escape: tick={repairTick} move={moveTick} calls={calls} nativeResult={nativeResult}");
                    ownerBefore = Read(repairFeature, "idleEscapes");
                    repairDigest = CaptureTicket(ownerBefore, generationBefore);
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={repairTick} label=moat-escape-before-repair " +
                        $"unit={id}/{global} bank={target} moveTick={moveTick} ownedMoves={calls} digest={repairDigest}");
                    if (forceTransfer && UiAcceptancePlugin.Missions.Current?.IsHost == false)
                    {
                        // Withdraw only this client test receipt before production takes its frozen snapshot.
                        // The already issued native route and the host's rescue state remain intact.
                        var release = ownerBefore.GetType().GetMethod("Release", BindingFlags.Instance | BindingFlags.NonPublic);
                        Runner.Require(release != null, "the test cannot withdraw the client copy of the active receipt");
                        release.Invoke(ownerBefore, new object[] { id });
                        Runner.Require(!((IDictionary)Read(ownerBefore, "receipts")).Contains(id), "the client receipt was not withdrawn");
                        AcceptLog.Info($"MOAT_REPAIR_CLIENT_RECEIPT_WITHDRAWN tick={repairTick} unit={id}/{global}");
                    }
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            internal void AfterRepair()
            {
                if (!Active || !testRepair) return;
                try
                {
                    Runner.Require(repairTick != 0 && !repaired && !MultiplayerResyncEvents.IsInProgress && calls == 1 && relocated == 0 &&
                        SimulationTickEvents.TryGetCurrentTick(out int tick) && tick == repairTick,
                        "repair did not finish in its original tick with no new escape action");
                    Runner.Require(WorldMutationEvents.TryGetCurrentWorld(out long sid, out long generation) &&
                        sid == session && generation > generationBefore, "the repaired local native world was not published");
                    object owner = Read(repairFeature, "idleEscapes");
                    Runner.Require(!ReferenceEquals(ownerBefore, owner) && CaptureTicket(owner, generation) == repairDigest,
                        "the published rescue owner did not retain the same escape receipt and retry state");
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={repairTick} label=moat-escape-after-repair " +
                        $"unit={id}/{global} bank={target} moveTick={moveTick} ownedMoves={calls} digest={repairDigest} rebound=True");
                    repaired = true;
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            private string CaptureTicket(object owner, long generation)
            {
                var receipts = (IDictionary)Read(owner, "receipts");
                Runner.Require(receipts?.Count == 1 && receipts.Contains(id), "the repair did not have the exact active idle escape");
                object ticket = Read(receipts[id], "Ticket");
                object request = Read(ticket, "Request");
                var before = Read(request, "Before");
                var bank = Read(request, "Candidate");
                Runner.Require((long)Read(request, "Session") == session && (long)Read(request, "Generation") == generation &&
                    (uint)Read(before, "GlobalId") == global && (int)Read(bank, "Tile") == target,
                    "the escape receipt is not bound to the exact soldier, bank and local world");
                var capture = owner.GetType().GetMethod("TryCaptureResync", BindingFlags.Instance | BindingFlags.NonPublic);
                object[] args = { null };
                Runner.Require(capture != null && (bool)capture.Invoke(owner, args) && args[0] is byte[],
                    "could not capture the complete production escape receipt");
                using var sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash((byte[])args[0])).Replace("-", "");
            }

            private static object Read(object owner, string member) =>
                GameSteps.Read(owner.GetType(), owner, member, BindingFlags.Instance);

            private void VerifyRepair()
            {
                Runner.Require(repaired && repairTick != 0 && calls == 1 && relocated == 0,
                    "the native repair did not preserve the active escape through its arrival");
                var receipts = (IDictionary)Read(Read(repairFeature, "idleEscapes"), "receipts");
                Runner.Require(!receipts.Contains(id), "the completed escape retained its arrival receipt");
                if (forceTransfer)
                    Runner.Require(AcceptLog.Count(Runner.StepLog,
                        new Regex(@"RESYNC_DATA_COMPLETED repair=1 records=[0-9]+ requestedRecords=1 transferredBytes=[1-9][0-9]*$")) == 1,
                        "the repair did not transfer exactly one changed mod record from the host");
            }
        }
    }
}
