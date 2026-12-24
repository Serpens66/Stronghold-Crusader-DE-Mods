using MessagePack;
using MessagePack.Formatters;

namespace BugfixesAndQoL
{
    [MessagePackObject]
    [MessagePackFormatter(typeof(AiEngageFailedTargetFormatter))]
    internal sealed class AiEngageFailedTargetPacket
    {
        [Key(0)] public int Owner;
        [Key(1)] public int Tribe;
        [Key(2)] public uint TribeGlobal;
        [Key(3)] public int Victim;
        [Key(4)] public uint SiegeAttempt;
        [Key(5)] public int Building;
        [Key(6)] public uint BuildingGlobal;
        [Key(7)] public int FailureTick;
    }

    internal sealed class AiEngageFailedTargetFormatter : IMessagePackFormatter<AiEngageFailedTargetPacket>
    {
        private const int Fields = 8;

        public void Serialize(ref MessagePackWriter writer, AiEngageFailedTargetPacket value, MessagePackSerializerOptions options)
        {
            if (value == null) { writer.WriteNil(); return; }
            writer.WriteArrayHeader(Fields);
            writer.Write(value.Owner);
            writer.Write(value.Tribe);
            writer.Write(value.TribeGlobal);
            writer.Write(value.Victim);
            writer.Write(value.SiegeAttempt);
            writer.Write(value.Building);
            writer.Write(value.BuildingGlobal);
            writer.Write(value.FailureTick);
        }

        public AiEngageFailedTargetPacket Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
        {
            if (reader.TryReadNil()) return null;
            if (reader.ReadArrayHeader() != Fields)
                throw new MessagePackSerializationException("Unexpected AI Engage target receipt schema.");
            return new AiEngageFailedTargetPacket
            {
                Owner = reader.ReadInt32(),
                Tribe = reader.ReadInt32(),
                TribeGlobal = reader.ReadUInt32(),
                Victim = reader.ReadInt32(),
                SiegeAttempt = reader.ReadUInt32(),
                Building = reader.ReadInt32(),
                BuildingGlobal = reader.ReadUInt32(),
                FailureTick = reader.ReadInt32()
            };
        }
    }
}
