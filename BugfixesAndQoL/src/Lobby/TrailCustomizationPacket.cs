using MessagePack;
using MessagePack.Formatters;

namespace BugfixesAndQoL
{
    [MessagePackObject]
    [MessagePackFormatter(typeof(TrailCustomizationPacketFormatter))]
    public sealed class TrailCustomizationPacket
    {
        public const int CurrentProtocolVersion = 2;

        [Key(0)] public int ProtocolVersion { get; set; }
        [Key(1)] public int TrailId { get; set; }
        [Key(2)] public int MissionId { get; set; }
        [Key(3)] public bool Launch { get; set; }
        [Key(4)] public ulong LobbyId { get; set; }
        [Key(5)] public uint LaunchAttempt { get; set; }
        [Key(6)] public bool LaunchAck { get; set; }

        internal bool IsValidForLobby(ulong lobbyId) =>
            lobbyId != 0 && LobbyId == lobbyId && ProtocolVersion == CurrentProtocolVersion &&
            TrailId >= 0 && TrailId <= 3 && MissionId >= 1 && MissionId <= 10 &&
            (Launch ? LaunchAttempt != 0 : LaunchAttempt == 0 && !LaunchAck);

        internal bool Acknowledges(TrailCustomizationPacket request) =>
            Launch && LaunchAck && request != null && request.Launch && !request.LaunchAck &&
            IsValidForLobby(request.LobbyId) && LaunchAttempt == request.LaunchAttempt &&
            TrailId == request.TrailId && MissionId == request.MissionId;
    }

    // Unity owns the attempt. The caller supplies the monotonic clock and revalidates the live lobby
    // before accepting the packet. Test the same matching and one-shot continuation rules off-game.
    internal sealed class CoopTrailLaunchAttempt
    {
        internal CoopTrailLaunchAttempt(TrailCustomizationPacket request, ulong peer, int lobbyTrail,
            int lobbyMission, string command, long deadline)
        {
            Request = request;
            Peer = peer;
            LobbyTrail = lobbyTrail;
            LobbyMission = lobbyMission;
            Command = command;
            Deadline = deadline;
        }

        internal TrailCustomizationPacket Request { get; }
        internal ulong Peer { get; }
        internal int LobbyTrail { get; }
        internal int LobbyMission { get; }
        internal string Command { get; }
        internal long Deadline { get; }
        private bool consumed;

        internal bool HasExpired(long now) => now >= Deadline;

        internal bool MatchesSelection(ulong lobbyId, ulong peer, int lobbyTrail, int lobbyMission,
            int originTrail, int originMission) =>
            Request.LobbyId == lobbyId && Peer == peer && LobbyTrail == lobbyTrail && LobbyMission == lobbyMission &&
            Request.TrailId == originTrail && Request.MissionId == originMission;

        internal bool TryConfirm(TrailCustomizationPacket acknowledgement, ulong sender, long now)
        {
            if (consumed || HasExpired(now) || sender != Peer || acknowledgement == null ||
                !acknowledgement.Acknowledges(Request)) return false;

            consumed = true;
            return true;
        }
    }

    public sealed class TrailCustomizationPacketFormatter : IMessagePackFormatter<TrailCustomizationPacket>
    {
        public void Serialize(ref MessagePackWriter writer, TrailCustomizationPacket value, MessagePackSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNil();
                return;
            }
            writer.WriteArrayHeader(7);
            writer.Write(value.ProtocolVersion);
            writer.Write(value.TrailId);
            writer.Write(value.MissionId);
            writer.Write(value.Launch);
            writer.Write(value.LobbyId);
            writer.Write(value.LaunchAttempt);
            writer.Write(value.LaunchAck);
        }

        public TrailCustomizationPacket Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
        {
            if (reader.TryReadNil())
                return null;
            int count = reader.ReadArrayHeader();
            var value = new TrailCustomizationPacket();
            for (int index = 0; index < count; index++)
            {
                switch (index)
                {
                    case 0: value.ProtocolVersion = reader.ReadInt32(); break;
                    case 1: value.TrailId = reader.ReadInt32(); break;
                    case 2: value.MissionId = reader.ReadInt32(); break;
                    case 3: value.Launch = reader.ReadBoolean(); break;
                    case 4: value.LobbyId = reader.ReadUInt64(); break;
                    case 5: value.LaunchAttempt = reader.ReadUInt32(); break;
                    case 6: value.LaunchAck = reader.ReadBoolean(); break;
                    default: reader.Skip(); break;
                }
            }
            return value;
        }
    }
}
