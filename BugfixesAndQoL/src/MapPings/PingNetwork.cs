using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using APIShared;
using APIShared.Networking;
using CrusaderDE;
using MessagePack;
using MessagePack.Formatters;

namespace BugfixesAndQoL.MapPings
{
    internal sealed class PingNetwork
    {
        private readonly PingRuntime runtime;
        private readonly PingSession session = new PingSession();
        private readonly List<PendingPing> pending = new List<PendingPing>();
        private StableMessageChannel<PingPacket> channel;
        private FieldInfo chatRecipients;
        private long nextHello;

        internal PingNetwork(PingRuntime runtime) => this.runtime = runtime;

        internal void Initialize(ModApiClient client)
        {
            channel = client.Network.RegisterStableMessage("map-ping", 1, Receive,
                new MessageChannelOptions<PingPacket> { RequiresPeerAgreement = false, MaximumBodyBytes = 64 });
            chatRecipients = HarmonyLib.AccessTools.DeclaredField(typeof(HUD_MPChatPanel), "multiplayerChatSelectedPlayers");
            if (chatRecipients?.FieldType != typeof(bool[]))
            {
                chatRecipients = null;
                runtime.Error("PING_CHAT_TARGETS Vanilla chat selection unavailable; pings stay local.");
            }
        }

        internal void Begin()
        {
            if (!runtime.Multiplayer) return;
            ulong token;
            do { token = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0); } while (token == 0);
            session.Begin(token);
        }

        internal void Clear()
        {
            session.Begin(0);
            pending.Clear();
            nextHello = 0;
        }

        internal ulong[] CaptureChatRecipients(HUD_MPChatPanel panel)
        {
            if (panel == null || chatRecipients?.GetValue(panel) is not bool[] selection)
                return Array.Empty<ulong>();
            // Vanilla refreshes its recipient list only while opening or editing the chat.
            // Use the same selection flags with the current register even before opening it.
            var register = GameData.Instance?.lastGameState?.player_register;
            if (register == null || register.Length != selection.Length) return Array.Empty<ulong>();
            return Humans().Where(member => IsSelected(member.playerID))
                .Select(member => member.steamID).Distinct().ToArray();

            bool IsSelected(int playerId)
            {
                for (int slot = 1; slot < register.Length; slot++)
                    if (selection[slot] && register[slot] == playerId) return true;
                return false;
            }
        }

        internal void Refresh()
        {
            if (session.Token == 0) return;
            long now = Stopwatch.GetTimestamp();
            if (now < nextHello) return;
            nextHello = now + Stopwatch.Frequency;
            pending.RemoveAll(ping => ping.Expires <= now);
            foreach (var member in Humans())
                if (!session.HasPeer(member.steamID))
                    channel.SendToSteamPeer(PingPacket.Hello(session.Token), member.steamID);
        }

        internal void SendPing(ulong[] recipients, int x, int y)
        {
            if (!runtime.Enabled || session.Token == 0 || Platform_Multiplayer.MPChatMuted) return;
            long sequence = session.NextSequence();
            foreach (var member in Humans())
            {
                if (Array.IndexOf(recipients, member.steamID) < 0) continue;
                var ping = new PendingPing(member.steamID, sequence, x, y);
                if (session.TryPeer(member.steamID, out ulong target)) Send(ping, target);
                else
                {
                    if (pending.Count == 64) pending.RemoveAt(0);
                    pending.Add(ping);
                }
            }
        }

        private void Send(PendingPing ping, ulong target)
        {
            var result = channel.SendToSteamPeer(
                new PingPacket(PingPacket.Mark, session.Token, target, ping.Sequence, ping.X, ping.Y), ping.Peer);
            if (result.Status != NetworkSendStatus.Submitted)
                runtime.Error($"PING_SEND status={result.Status}");
        }

        private void Receive(NetworkMessage<PingPacket> message)
        {
            if (session.Token == 0 || !runtime.Ready || !runtime.Multiplayer) return;
            var member = Humans().FirstOrDefault(candidate => candidate.steamID == message.SenderSteamId);
            if (member == null) return;
            var packet = message.Packet;
            if (packet.Kind == PingPacket.Probe)
            {
                bool changed = session.RecordProbe(member.steamID, packet.Source);
                channel.SendToSteamPeer(new PingPacket(PingPacket.Ack, session.Token, packet.Source), member.steamID);
                if (changed) channel.SendToSteamPeer(PingPacket.Hello(session.Token), member.steamID);
                return;
            }
            if (packet.Destination != session.Token) return;
            if (packet.Kind == PingPacket.Ack)
            {
                if (!session.Confirm(member.steamID, packet.Source)) return;
                long now = Stopwatch.GetTimestamp();
                for (int i = 0; i < pending.Count;)
                {
                    PendingPing ping = pending[i];
                    if (ping.Peer != member.steamID) { i++; continue; }
                    pending.RemoveAt(i);
                    if (runtime.Enabled && ping.Expires > now && !Platform_Multiplayer.MPChatMuted) Send(ping, packet.Source);
                }
                return;
            }
            if (!runtime.Enabled || member.muted || Platform_Multiplayer.MPChatMuted ||
                !PingRuntime.TryTile(packet.X, packet.Y, out _, out _, out _) ||
                !session.Accept(member.steamID, packet.Source, packet.Destination, packet.Sequence)) return;
            runtime.Show(packet.X, packet.Y, member.playerID);
        }

        private static IEnumerable<Platform_Multiplayer.MPGameMember> Humans()
        {
            var members = Platform_Multiplayer.Instance?.gameMembers;
            if (members == null) yield break;
            // Vanilla's list may be replaced during transitions. This caller always runs on Unity.
            foreach (var member in members.ToArray())
                if (member != null && !member.isSelf && !member.kicked && !member.skirmishAI &&
                    member.stillWithSteamConnection && member.steamID != 0 && member.playerID > 0)
                    yield return member;
        }

        private readonly struct PendingPing
        {
            internal readonly ulong Peer;
            internal readonly long Sequence, Expires;
            internal readonly int X, Y;

            internal PendingPing(ulong peer, long sequence, int x, int y)
            {
                Peer = peer;
                Sequence = sequence;
                X = x;
                Y = y;
                Expires = Stopwatch.GetTimestamp() + 10 * Stopwatch.Frequency;
            }
        }
    }

    [MessagePackFormatter(typeof(PingPacketFormatter))]
    internal sealed class PingPacket
    {
        internal const byte Probe = 1, Ack = 2, Mark = 3;
        internal readonly byte Kind;
        internal readonly ulong Source, Destination;
        internal readonly long Sequence;
        internal readonly int X, Y;

        internal PingPacket(byte kind, ulong source, ulong destination = 0, long sequence = 0, int x = 0, int y = 0)
        {
            Kind = kind;
            Source = source;
            Destination = destination;
            Sequence = sequence;
            X = x;
            Y = y;
        }

        internal static PingPacket Hello(ulong token) => new PingPacket(Probe, token);

        internal bool IsValid => Source != 0 &&
            (Kind == Probe && Destination == 0 || (Kind == Ack || Kind == Mark) && Destination != 0) &&
            (Kind == Mark ? Sequence > 0 && (uint)X < 800 && (uint)Y < 800 : Sequence == 0 && X == 0 && Y == 0);
    }

    internal sealed class PingPacketFormatter : IMessagePackFormatter<PingPacket>
    {
        public PingPacketFormatter() { }

        public void Serialize(ref MessagePackWriter writer, PingPacket value, MessagePackSerializerOptions options)
        {
            if (value?.IsValid != true) throw new MessagePackSerializationException("Invalid ping.");
            writer.WriteArrayHeader(6);
            writer.Write(value.Kind);
            writer.Write(value.Source);
            writer.Write(value.Destination);
            writer.Write(value.Sequence);
            writer.Write(value.X);
            writer.Write(value.Y);
        }

        public PingPacket Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
        {
            if (reader.ReadArrayHeader() != 6) throw new MessagePackSerializationException("Invalid ping length.");
            var packet = new PingPacket(reader.ReadByte(), reader.ReadUInt64(), reader.ReadUInt64(),
                reader.ReadInt64(), reader.ReadInt32(), reader.ReadInt32());
            if (!reader.End || !packet.IsValid) throw new MessagePackSerializationException("Invalid ping data.");
            return packet;
        }
    }
}
