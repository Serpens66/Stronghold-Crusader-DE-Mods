using System;
using System.Buffers;
using MessagePack;
using MessagePack.Formatters;

namespace Pathfinding.UnitCommands
{
    [MessagePackObject]
    [MessagePackFormatter(typeof(FormationOrderPacketFormatter))]
    internal sealed class FormationOrderPacket
    {
        [Key(0)] public int ProtocolVersion;
        [Key(1)] public int OperationId;
        [Key(2)] public int TribeId;
        [Key(3)] public int TargetX;
        [Key(4)] public int TargetY;
        [Key(5)] public int IsNewOrder;
        [Key(6)] public int MoveType;
        [Key(7)] public byte Formation;
        [Key(8)] public byte Density;
        [Key(9)] public byte PlacementMode;
        [Key(10)] public byte DirectionSector;
        [Key(12)] public ushort UnitCount;
        // Keys 11/13/14 are reserved; rounded dimensions are not command intent.
        [Key(15)] public ulong SelectionHash;
        [Key(16)] public ushort AspectWidth;
        [Key(17)] public ushort AspectDepth;
        [Key(18)] public uint GroupGlobalId;
        [Key(19)] public byte BlockIndex;
        [Key(20)] public byte BlockCount;
        [Key(21)] public byte[] Slots;

        internal const int RowsPerBlock = 120, Excluded = 0xffffff;
        internal void WriteRow(int index, int id, uint global, int tile)
        {
            int offset = index * 9;
            Slots[offset] = (byte)id;
            Slots[offset + 1] = (byte)(id >> 8);
            for (int i = 0; i < 4; i++) Slots[offset + 2 + i] = (byte)(global >> (8 * i));
            for (int i = 0; i < 3; i++) Slots[offset + 6 + i] = (byte)(tile >> (8 * i));
        }

        internal int Id(int i) => Slots[i * 9] | Slots[i * 9 + 1] << 8;
        internal uint Global(int i) => (uint)(Slots[i * 9 + 2] | Slots[i * 9 + 3] << 8 |
            Slots[i * 9 + 4] << 16 | Slots[i * 9 + 5] << 24);
        internal int Tile(int i) => Slots[i * 9 + 6] | Slots[i * 9 + 7] << 8 | Slots[i * 9 + 8] << 16;

        // One authenticated chore only. Sorted IDs and globals frequently advance together.
        // Bit 0/1 signal a non-default ID/global delta. Higher bits carry the signed tile delta.
        internal const int MaximumEncodedBytes = 1120;
        private static uint Zig(int value) => unchecked((uint)((value << 1) ^ (value >> 31)));
        private static int Unzig(uint value) => (int)(value >> 1) ^ -(int)(value & 1);

        internal byte[] EncodeRows()
        {
            if (Slots == null || UnitCount <= RowsPerBlock) return Slots;
            var buffer = new byte[MaximumEncodedBytes];
            int pos = 0;
            bool Put(uint n)
            {
                do
                {
                    if (pos == buffer.Length) return false;
                    buffer[pos++] = (byte)((n & 127) | (n >= 128 ? 128u : 0u));
                    n >>= 7;
                } while (n != 0);
                return true;
            }
            int id = 0, tile = 0;
            uint global = 0;
            for (int i = 0; i < UnitCount; i++)
            {
                int gap = Id(i) - id - 1;
                uint delta = unchecked(Global(i) - global - 1);
                uint tag = Zig(Tile(i) - tile) << 2 | (gap == 0 ? 0u : 1u) | (delta == 0 ? 0u : 2u);
                if (!Put(tag) || gap != 0 && !Put((uint)gap) || delta != 0 && !Put(Zig(unchecked((int)delta))))
                    return null;
                id = Id(i);
                global = Global(i);
                tile = Tile(i);
            }
            var result = new byte[pos];
            Buffer.BlockCopy(buffer, 0, result, 0, pos);
            return result;
        }

        internal void DecodeRows(byte[] bytes)
        {
            if (bytes == null || UnitCount <= RowsPerBlock) { Slots = bytes; return; }
            if (UnitCount > bytes.Length || bytes.Length > MaximumEncodedBytes)
                throw new FormatException("Invalid formation row count.");
            int pos = 0;
            uint Read()
            {
                uint result = 0;
                for (int shift = 0; shift <= 28; shift += 7)
                {
                    if (pos == bytes.Length) throw new FormatException("Truncated formation delta.");
                    byte b = bytes[pos++];
                    if (shift == 28 && b > 15 || shift > 0 && b == 0)
                        throw new FormatException("Invalid formation delta.");
                    result |= (uint)(b & 127) << shift;
                    if (b < 128) return result;
                }
                throw new FormatException("Invalid formation delta.");
            }
            Slots = new byte[UnitCount * 9];
            int id = 0, tile = 0;
            uint global = 0;
            for (int i = 0; i < UnitCount; i++)
            {
                uint tag = Read();
                uint gap = (tag & 1) == 0 ? 0 : Read();
                uint delta = (tag & 2) == 0 ? 0 : Read();
                if (gap >= 10000 || (tag & 1) != 0 && gap == 0 || (tag & 2) != 0 && delta == 0)
                    throw new FormatException("Invalid formation identity delta.");
                id += (int)gap + 1;
                global = unchecked(global + 1 + (uint)Unzig(delta));
                tile += Unzig(tag >> 2);
                if (id > 10000 || global == 0 || (uint)tile > Excluded)
                    throw new FormatException("Invalid formation row.");
                WriteRow(i, id, global, tile);
            }
            if (pos != bytes.Length) throw new FormatException("Trailing formation bytes.");
        }

        internal bool ValidSlotEncoding()
        {
            if (Slots == null) return BlockIndex == 0 && BlockCount == 0;
            if (BlockIndex != 0 || BlockCount != (UnitCount + RowsPerBlock - 1) / RowsPerBlock ||
                Slots.Length != UnitCount * 9) return false;
            ulong hash = 14695981039346656037UL;
            int previous = 0;
            for (int i = 0; i < UnitCount; i++)
            {
                if (Id(i) <= previous || Id(i) > 10000 || Global(i) == 0 ||
                    Tile(i) != Excluded && Tile(i) >= 640000) return false;
                previous = Id(i);
                hash = unchecked((hash ^ (uint)previous) * 1099511628211UL);
                hash = unchecked((hash ^ Global(i)) * 1099511628211UL);
            }
            return SelectionHash == (hash == 0 ? 1UL : hash);
        }

        internal bool ContainsSurvivors(FormationUnit[] units, bool requireAdmitted)
        {
            int index = 0, last = 0;
            foreach (var unit in units)
            {
                while (index < UnitCount && Id(index) < unit.UnitId) index++;
                if (index >= UnitCount || last >= unit.UnitId || Id(index) != unit.UnitId ||
                    Global(index) != unit.GlobalId || requireAdmitted && Tile(index) == Excluded) return false;
                last = unit.UnitId;
                index++;
            }
            return units.Length > 0;
        }
    }

    internal sealed class FormationOrderPacketFormatter : IMessagePackFormatter<FormationOrderPacket>
    {
        private const int FieldCount = 22;

        // MessagePack's attribute resolver instantiates this formatter by reflection.
        public FormationOrderPacketFormatter() { }

        public void Serialize(
            ref MessagePackWriter writer,
            FormationOrderPacket value,
            MessagePackSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNil();
                return;
            }

            writer.WriteArrayHeader(FieldCount);
            writer.Write(value.ProtocolVersion);
            writer.Write(value.OperationId);
            writer.Write(value.TribeId);
            writer.Write(value.TargetX);
            writer.Write(value.TargetY);
            writer.Write(value.IsNewOrder);
            writer.Write(value.MoveType);
            writer.Write(value.Formation);
            writer.Write(value.Density);
            writer.Write(value.PlacementMode);
            writer.Write(value.DirectionSector);
            writer.WriteNil();
            writer.Write(value.UnitCount);
            writer.WriteNil();
            writer.WriteNil();
            writer.Write(value.SelectionHash);
            writer.Write(value.AspectWidth);
            writer.Write(value.AspectDepth);
            writer.Write(value.GroupGlobalId);
            writer.Write(value.BlockIndex);
            writer.Write(value.BlockCount);
            var encoded = value.EncodeRows();
            if (value.Slots != null && encoded == null) throw new FormatException("Formation exceeds single chore.");
            writer.Write(encoded);
        }

        public FormationOrderPacket Deserialize(
            ref MessagePackReader reader,
            MessagePackSerializerOptions options)
        {
            if (reader.TryReadNil())
                return null;

            int fieldCount = reader.ReadArrayHeader();
            if (fieldCount != FieldCount) throw new FormatException("Unexpected formation protocol header.");
            var packet = new FormationOrderPacket();
            for (int index = 0; index < fieldCount; index++)
            {
                switch (index)
                {
                    case 0: packet.ProtocolVersion = reader.ReadInt32(); break;
                    case 1: packet.OperationId = reader.ReadInt32(); break;
                    case 2: packet.TribeId = reader.ReadInt32(); break;
                    case 3: packet.TargetX = reader.ReadInt32(); break;
                    case 4: packet.TargetY = reader.ReadInt32(); break;
                    case 5: packet.IsNewOrder = reader.ReadInt32(); break;
                    case 6: packet.MoveType = reader.ReadInt32(); break;
                    case 7: packet.Formation = reader.ReadByte(); break;
                    case 8: packet.Density = reader.ReadByte(); break;
                    case 9: packet.PlacementMode = reader.ReadByte(); break;
                    case 10: packet.DirectionSector = reader.ReadByte(); break;
                    case 11: reader.Skip(); break;
                    case 12: packet.UnitCount = reader.ReadUInt16(); break;
                    case 13: reader.Skip(); break;
                    case 14: reader.Skip(); break;
                    case 15: packet.SelectionHash = reader.ReadUInt64(); break;
                    case 16: packet.AspectWidth = reader.ReadUInt16(); break;
                    case 17: packet.AspectDepth = reader.ReadUInt16(); break;
                    case 18: packet.GroupGlobalId = reader.ReadUInt32(); break;
                    case 19: packet.BlockIndex = reader.ReadByte(); break;
                    case 20: packet.BlockCount = reader.ReadByte(); break;
                    case 21:
                        var bytes = reader.ReadBytes();
                        if (bytes.HasValue && bytes.Value.Length > FormationOrderPacket.MaximumEncodedBytes)
                            throw new FormatException("Oversized formation block.");
                        packet.DecodeRows(bytes?.ToArray());
                        break;
                    default: reader.Skip(); break;
                }
            }
            return packet;
        }
    }
}
