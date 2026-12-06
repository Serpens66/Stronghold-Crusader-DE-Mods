using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using APIShared;
using APIShared.Lobby;
using MessagePack;
using MessagePack.Formatters;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string ProbeRoute = "acceptance/packet-route-mismatch";
        private static readonly Regex RouteRejection = new Regex(
            @"LOBBY_LAUNCH_BLOCKED owner=APIShared_Serp, operation=Start: APIShared packet channels differ for ",
            RegexOptions.CultureInvariant);

        internal static void RegisterPacketRouteChecks()
        {
            Runner.Register("PacketRoutes.RegisterProbe", _ => GameSteps.Do(RegisterPacketRouteProbe));
            Runner.Register("PacketRoutes.ExpectRejectedStart", ExpectPacketRouteRejection);
        }

        private static void RegisterPacketRouteProbe()
        {
            Runner.Require(GameSteps.MenuReady(), "register the packet route before entering a lobby");
            // The route participates in the comparison without sending or handling gameplay data.
            ApiShared.ForMod(UiAcceptancePlugin.Guid).Network.RegisterStableMessage<PacketRouteProbe>(ProbeRoute, 1, _ => { });
            AcceptLog.Info("PACKET_ROUTE_PROBE registered " + UiAcceptancePlugin.Guid + "/" + ProbeRoute + " v1");
        }

        private static IEnumerable<Wait> ExpectPacketRouteRejection(Step step)
        {
            Runner.Require(LobbyReady() && Lobby.currentLobby.isHost && HumanMembers() == 2,
                "the rejection check requires a host with one joined client");
            LobbyActionNotification observed = null;
            var lobby = Lobby.currentLobby;
            long session = UiAcceptancePlugin.StartedSession;
            bool attempting = false;
            Runner.Require(LobbyActionEvents.TryRegisterObserver(UiAcceptancePlugin.Guid, "packet-route-start-attempt",
                action =>
                {
                    if (attempting && action.Command == "Play") observed = action;
                }, out string reason), "cannot observe the lobby Start command: " + reason);

            var pace = new Stopwatch();
            yield return new Until("packet mismatch rejects Play", () =>
            {
                Runner.Require(LobbyReady() && ReferenceEquals(lobby, Lobby.currentLobby) && HumanMembers() == 2 &&
                    UiAcceptancePlugin.StartedSession == session, "the lobby or its membership changed before the rejection");
                if (pace.IsRunning && pace.ElapsedMilliseconds < 3000) return false;
                pace.Restart();
                long before = AcceptLog.Position;
                attempting = true;
                try { Lobby.ButtonClicked("Play"); }
                finally { attempting = false; }
                Runner.Require(observed != null && !observed.OriginalInvoked,
                    "APIShared did not block the original mission start command");
                observed = null;
                return AcceptLog.Count(before, RouteRejection) > 0;
            });
            AcceptLog.Info("PACKET_ROUTE_PROBE start rejected before the original lobby command");
        }
    }

    [MessagePackFormatter(typeof(PacketRouteProbeFormatter))]
    internal sealed class PacketRouteProbe { }

    internal sealed class PacketRouteProbeFormatter : IMessagePackFormatter<PacketRouteProbe>
    {
        public PacketRouteProbeFormatter() { }

        public void Serialize(ref MessagePackWriter writer, PacketRouteProbe value, MessagePackSerializerOptions options) =>
            writer.WriteArrayHeader(0);

        public PacketRouteProbe Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
        {
            if (reader.ReadArrayHeader() != 0 || !reader.End)
                throw new MessagePackSerializationException("Invalid packet route probe payload.");
            return new PacketRouteProbe();
        }
    }
}
