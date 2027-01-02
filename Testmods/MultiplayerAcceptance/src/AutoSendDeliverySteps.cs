using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared.Economy;
using APIShared.Simulation;
using CrusaderDE;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;

namespace InGameTestFramework
{
    internal static class AutoSendDeliverySteps
    {
        private const int DeliveryAmount = 3;
        private const int StableStockTicks = 80;
        private const eGoods TransferGood = eGoods.STORED_WOOD_PLANKS;
        private static int sender, recipient, sourceBefore, targetBefore;
        private static long revisionBefore;
        private static bool observersRegistered;
        private static BaselineCapture pendingBaseline;
        private static long deliverySession;
        private static AllyTransferResult deliveryReceipt;
        private static int deliveryCalls;

        internal static void Register()
        {
            Runner.Register("AutoSend.LobbyAllies", _ => LobbyAllies());
            Runner.Register("AutoSend.Baseline", Baseline);
            Runner.Register("AutoSend.Deliver", Deliver);
        }

        private static IEnumerable<Wait> LobbyAllies()
        {
            var lobby = MainViewModel.Instance.FRONTMultiplayer;
            var session = lobby?.currentLobby;
            Runner.Require(session?.isHost == true && session.CountHumanPlayers() == 2 && session.CountAIPlayers() == 0,
                "the AutoSend lobby needs exactly two humans before adding an opponent");
            lobby.ButtonClicked("ShowAI");
            // The Vanilla Add AI picker uses the zero-based index of the lord.
            lobby.SkirmishAIAddClick(((int)AILords.SK_RAT - 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Runner.Require(session.CountAIPlayers() == 1, "the fixed opposing AI did not join");
            AllyHumansAgainstAi();
            yield break;
        }

        internal static void AllyHumansAgainstAi() => AllyClient(false);

        internal static void AllyClient(bool withAi)
        {
            var lobby = MainViewModel.Instance.FRONTMultiplayer;
            var session = lobby?.currentLobby;
            Runner.Require(session?.isHost == true && session.CountHumanPlayers() == 2 && session.CountAIPlayers() == 1,
                "the lobby needs two humans and one opponent");
            var host = session.members.Single(member => member.IsSelf());
            var client = session.members.Single(member => member != host && LobbySteps.IsHuman(member) && !member.dummyToBeKicked);
            var opponent = session.members.Single(member => !LobbySteps.IsHuman(member) && !member.dummyToBeKicked);

            lobby.ButtonClicked("ShowTeams");
            try
            {
                var order = GameSteps.Read(lobby.GetType(), lobby, "orderTeamMembers", BindingFlags.Instance | BindingFlags.NonPublic)
                    as Platform_Multiplayer.MPLobbyMember[];
                Runner.Require(order != null, "the lobby team picker did not populate");
                int hostFace = Array.IndexOf(order, withAi ? opponent : host), clientFace = Array.IndexOf(order, client);
                Runner.Require(hostFace >= 0 && clientFace >= 0, "both allies must be in the team picker");
                if (session.getTeam(withAi ? opponent : host) != session.getTeam(client))
                {
                    lobby.ButtonClicked("TeamFace" + (clientFace + 1));
                    lobby.ButtonClicked("TeamFace" + (hostFace + 1));
                }
            }
            finally { MainViewModel.Instance.Show_SkirmishTeamsPanel = false; }
            int team = session.getTeam(client);
            Runner.Require(team > 0 && session.getTeam(withAi ? opponent : host) == team &&
                session.getTeam(withAi ? host : opponent) != team, "incorrect client alliance");
        }

        private static IEnumerable<Wait> Baseline(Step step)
        {
            sender = step.Int(0);
            recipient = step.Int(1);
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && mission.Mode.RealNetworkGameMembers == 2 &&
                sender != recipient && (mission.LocalPlayerId == sender || mission.LocalPlayerId == recipient),
                "the two configured AutoSend slots must be real peers in the mission");
            var runtime = new RuntimeAccess();
            yield return new Until("AutoSend received both ready epochs", () => runtime.Ready);
            if (!observersRegistered)
            {
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "autosend-baseline", CaptureBaseline,
                    out string reason), reason);
                Runner.Require(AllyTransferEvents.TryRegister(FrameworkPlugin.Guid, "autosend-delivery", null, ObserveDelivery,
                    out reason), reason);
                observersRegistered = true;
            }
            var capture = new BaselineCapture(mission.SessionId, sender, recipient);
            Volatile.Write(ref pendingBaseline, capture);
            yield return new Until("the shared simulation sampled the allied stockpiles", () => Volatile.Read(ref capture.Complete));
            Runner.Require(capture.Failure == null, capture.Failure);
            sourceBefore = capture.SenderStock;
            targetBefore = capture.RecipientStock;
            revisionBefore = runtime.Revision;
            Runner.Require(sourceBefore >= DeliveryAmount && targetBefore >= 0 && revisionBefore == 0,
                $"AutoSend requires starting stock and a clean rule state: good={TransferGood} " +
                $"sender={sender}:{sourceBefore} recipient={recipient}:{targetBefore} revision={revisionBefore}");
            Volatile.Write(ref deliveryCalls, 0);
            Volatile.Write(ref deliveryReceipt, null);
            Interlocked.Exchange(ref deliverySession, mission.SessionId);
            AcceptLog.Info($"PAIRED_AUTOSEND_BASELINE sender={sender}:{sourceBefore} recipient={recipient}:{targetBefore} good={TransferGood}");
        }

        private static void CaptureBaseline(int tick)
        {
            var capture = Volatile.Read(ref pendingBaseline);
            if (capture == null) return;
            try
            {
                if (FrameworkPlugin.LastContext?.SessionId != capture.Session)
                    capture.Failure = "AutoSend baseline mission changed";
                else
                {
                    int source = Stock(capture.Sender), target = Stock(capture.Recipient);
                    // Starting stock may arrive in batches after mission start.
                    if (source != capture.SenderStock || target != capture.RecipientStock)
                    {
                        capture.SenderStock = source;
                        capture.RecipientStock = target;
                        capture.UnchangedTicks = 0;
                    }
                    if (++capture.UnchangedTicks < StableStockTicks) return;
                    if (!GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(capture.Sender, capture.Recipient))
                        capture.Failure = "the two players are not allies";
                    else if (!AllyTransfers.TryGetCapacity(capture.Recipient, TransferGood, out var capacity, out string reason))
                        capture.Failure = "stockpile capacity query failed: " + reason;
                    else if (capacity.FreeAmount < DeliveryAmount || capacity.AmountStored != target)
                        capture.Failure = $"the receiving stockpile has {capacity.FreeAmount} free places and {capacity.AmountStored} stored, expected {target} stored";
                }
            }
            catch (Exception error) { capture.Failure = error.Message; }
            Interlocked.CompareExchange(ref pendingBaseline, null, capture);
            Volatile.Write(ref capture.Complete, true);
        }

        private static void ObserveDelivery(AllyTransferPostEventArgs args)
        {
            long session = Interlocked.Read(ref deliverySession);
            var receipt = args.Result;
            if (session == 0 || FrameworkPlugin.LastContext?.SessionId != session ||
                receipt.SenderPlayerId != sender || receipt.RecipientPlayerId != recipient || receipt.Good != TransferGood) return;
            Volatile.Write(ref deliveryReceipt, receipt);
            Interlocked.Increment(ref deliveryCalls);
        }

        private static IEnumerable<Wait> Deliver(Step step)
        {
            var mission = FrameworkPlugin.Missions.Current;
            var runtime = new RuntimeAccess();
            if (mission.LocalPlayerId == sender)
            {
                runtime.Edit("Maximum", targetBefore + DeliveryAmount, false);
                yield return new Until("the maximum rule edit was delivered", () => runtime.Revision == revisionBefore + 1);
                runtime.Edit("Interval", 1, false);
                yield return new Until("the interval rule edit was delivered", () => runtime.Revision == revisionBefore + 2);
                runtime.Edit("Enabled", 0, true);
            }

            yield return new Until($"the rule moved {DeliveryAmount} units of {TransferGood} on this peer", () =>
            {
                lock (runtime.Gate)
                    return runtime.Revision == revisionBefore + 3 && Stock(sender) == sourceBefore - DeliveryAmount &&
                        Stock(recipient) == targetBefore + DeliveryAmount && Volatile.Read(ref deliveryCalls) > 0;
            });
            int observationTick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("another rule interval without a second delivery", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) - observationTick >= 60);
            int calls = Volatile.Read(ref deliveryCalls);
            var receipt = Volatile.Read(ref deliveryReceipt);
            Interlocked.Exchange(ref deliverySession, 0);
            Runner.Require(calls == 1 && receipt.OriginalWasCalled && receipt.Status == AllyTransferStatus.Completed &&
                receipt.SenderDebit == DeliveryAmount && receipt.RecipientCredit == DeliveryAmount,
                $"expected one balanced native gift, saw {calls} calls and {receipt.Status}, debit={receipt.SenderDebit}, credit={receipt.RecipientCredit}");
            AcceptLog.Info($"PAIRED_AUTOSEND_DELIVERY local={mission.LocalPlayerId} sender={sender}:{sourceBefore - DeliveryAmount} " +
                $"recipient={recipient}:{targetBefore + DeliveryAmount} good={TransferGood} amount={DeliveryAmount} revision={revisionBefore + 3} nativeCalls={calls}");
        }

        private static int Stock(int player) => GamePlayerManagerAPI.Instance.GetGoodAmount(player, TransferGood);

        private sealed class BaselineCapture
        {
            internal readonly long Session;
            internal readonly int Sender, Recipient;
            internal bool Complete;
            internal string Failure;
            internal int SenderStock = -1, RecipientStock = -1, UnchangedTicks;

            internal BaselineCapture(long session, int sender, int recipient)
            {
                Session = session;
                Sender = sender;
                Recipient = recipient;
            }
        }

        private sealed class RuntimeAccess
        {
            private readonly object runtime, epochs;
            private readonly FieldInfo state, expectedMask;
            private readonly MethodInfo isReady, getRevision, edit;
            internal readonly object Gate;

            internal RuntimeAccess()
            {
                var feature = AccessTools.TypeByName("BugfixesAndQoL.AutoSend.AutoSendFeature");
                runtime = AccessTools.Field(feature, "runtime")?.GetValue(null);
                Runner.Require(runtime != null, "AutoSend runtime is unavailable");
                var type = runtime.GetType();
                Gate = AccessTools.Field(type, "sync").GetValue(runtime);
                state = AccessTools.Field(type, "state");
                expectedMask = AccessTools.Field(type, "expectedMask");
                epochs = AccessTools.Field(type, "epochs").GetValue(runtime);
                isReady = AccessTools.Method(epochs.GetType(), "IsReady");
                getRevision = AccessTools.Method(state.FieldType, "GetRevision");
                edit = AccessTools.Method(type, "Edit");
            }

            internal bool Ready
            {
                get { lock (Gate) return (bool)isReady.Invoke(epochs, new[] { expectedMask.GetValue(runtime) }); }
            }

            internal long Revision
            {
                get { lock (Gate) return (long)getRevision.Invoke(state.GetValue(runtime), new object[] { sender }); }
            }

            internal void Edit(string operation, int amount, bool enabled)
            {
                var command = Enum.Parse(edit.GetParameters()[0].ParameterType, operation);
                edit.Invoke(runtime, new[] { command, (object)recipient, (int)TransferGood, amount, enabled });
            }
        }
    }
}
