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

        // Prefer one authenticated Chore. Sorted IDs and globals frequently advance together.
        // Bit 0/1 signal a non-default ID/global delta. Higher bits carry the signed tile delta.
        internal const int MaximumEncodedBytes = 1120;
        private static uint Zig(int value) => unchecked((uint)((value << 1) ^ (value >> 31)));
        private static int Unzig(uint value) => (int)(value >> 1) ^ -(int)(value & 1);

        // 80 00 is a non-canonical varint, so it cannot start a delta stream.
        // Store each 32-tile page once. Keep the low five bits and the page index
        // per row, regardless of how units are permuted among the destinations.
        private static int Width(uint n)
        {
            int bits = 0;
            while (n != 0) { n >>= 1; bits++; }
            return bits;
        }

        // Widths above 32 signal a lossless prediction from the row or unit ID.
        private const int SequentialGlobals = 33, ParallelGlobals = 34;

        private byte[] PackSparse()
        {
            if (UnitCount > MaximumEncodedBytes) return null;
            var pages = new int[UnitCount];
            uint min = uint.MaxValue, max = 0;
            int count = 0;
            var widths = new int[15];
            bool sequential = true, parallel = true;
            uint first = Global(0);
            int firstId = Id(0);
            for (int i = 0; i < UnitCount; i++)
            {
                sequential &= Global(i) == (ulong)first + (uint)i;
                parallel &= Global(i) == (ulong)first + (uint)(Id(i) - firstId);
                min = Math.Min(min, Global(i));
                max = Math.Max(max, Global(i));
                if (Tile(i) != Excluded) pages[count++] = Tile(i) >> 5;
                if (i > 0) widths[Width((uint)(Id(i) - Id(i - 1)))]++;
            }
            Array.Sort(pages, 0, count);
            int distinct = 0;
            for (int i = 0; i < count; i++)
                if (i == 0 || pages[i] != pages[i - 1]) pages[distinct++] = pages[i];

            // Zero denotes a full 14-bit gap. Pick the narrowest total representation,
            // so one large gap need not widen the other rows.
            int gapBits = 14, gapCost = 14 * (UnitCount - 1), overflow = 0;
            for (int w = 13; w >= 1; w--)
            {
                overflow += widths[w + 1];
                int cost = w * (UnitCount - 1) + 14 * overflow;
                if (cost < gapCost) { gapBits = w; gapCost = cost; }
            }
            int globalBits = sequential || parallel ? 0 : Width(max - min);
            int tileBits = Width((uint)distinct * 32);
            int bits = 16 + 32 + 6 + 4 + 11 + 15 * distinct + 14 + gapCost + UnitCount * (globalBits + tileBits);
            if (bits > MaximumEncodedBytes * 8) return null;
            var bytes = new byte[(bits + 7) / 8];
            int pos = 0;
            void Put(uint value, int width)
            {
                while (width > 0)
                {
                    int take = Math.Min(width, 8 - (pos & 7));
                    bytes[pos >> 3] |= (byte)((value & ((1u << take) - 1)) << (pos & 7));
                    value >>= take;
                    pos += take;
                    width -= take;
                }
            }
            Put(128, 16);
            Put(min, 32);
            Put((uint)(sequential ? SequentialGlobals : parallel ? ParallelGlobals : globalBits), 6);
            Put((uint)gapBits, 4);
            Put((uint)distinct, 11);
            for (int i = 0; i < distinct; i++) Put((uint)pages[i], 15);
            for (int i = 0; i < UnitCount; i++)
            {
                int gap = i == 0 ? Id(i) : Id(i) - Id(i - 1);
                bool wide = i == 0 || gap >= 1 << gapBits;
                if (i > 0) Put(wide ? 0u : (uint)gap, gapBits);
                if (wide) Put((uint)gap, 14);
                Put(Global(i) - min, globalBits);
                int tile = Tile(i);
                int index = tile == Excluded ? 0 :
                    1 + 32 * Array.BinarySearch(pages, 0, distinct, tile >> 5) + (tile & 31);
                Put((uint)index, tileBits);
            }
            return bytes;
        }

        private void UnpackSparse(byte[] bytes)
        {
            int pos = 16;
            uint ReadBits(int width)
            {
                if (pos + width > bytes.Length * 8) throw new FormatException("Truncated sparse formation.");
                uint result = 0;
                for (int shift = 0; shift < width;)
                {
                    int take = Math.Min(width - shift, 8 - (pos & 7));
                    result |= ((uint)(bytes[pos >> 3] >> (pos & 7)) & ((1u << take) - 1)) << shift;
                    pos += take;
                    shift += take;
                }
                return result;
            }
            uint min = ReadBits(32);
            int globalBits = (int)ReadBits(6), gapBits = (int)ReadBits(4), count = (int)ReadBits(11);
            if (min == 0 || globalBits > ParallelGlobals || gapBits < 1 || gapBits > 14 || count > UnitCount)
                throw new FormatException("Invalid sparse header.");
            var pages = new int[count];
            for (int i = 0; i < count; i++)
            {
                pages[i] = (int)ReadBits(15);
                if (pages[i] >= 640000 / 32 || i > 0 && pages[i] <= pages[i - 1])
                    throw new FormatException("Invalid formation page.");
            }
            int tileBits = Width((uint)count * 32);
            Slots = new byte[UnitCount * 9];
            int id = 0, firstId = 0;
            for (int i = 0; i < UnitCount; i++)
            {
                int gap = i == 0 ? 0 : (int)ReadBits(gapBits);
                if (gap == 0) gap = (int)ReadBits(14);
                id += gap;
                if (i == 0) firstId = id;
                uint offset = globalBits == SequentialGlobals ? (uint)i :
                    globalBits == ParallelGlobals ? (uint)(id - firstId) : ReadBits(globalBits);
                int tile = (int)ReadBits(tileBits) - 1;
                if (gap == 0 || id > 10000 || offset > uint.MaxValue - min || tile >= count * 32)
                    throw new FormatException("Invalid sparse formation row.");
                WriteRow(i, id, min + offset, tile < 0 ? Excluded : (pages[tile >> 5] << 5) + (tile & 31));
            }
            if ((pos + 7) / 8 != bytes.Length || ReadBits(bytes.Length * 8 - pos) != 0)
                throw new FormatException("Trailing sparse formation bits.");
        }

        internal byte[] EncodeRows()
        {
            if (BlockIndex != 0 || Slots == null || UnitCount <= RowsPerBlock) return Slots;
            if (UnitCount > MaximumEncodedBytes) return null;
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
                    return PackSparse();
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
            if (BlockIndex != 0 || bytes == null || UnitCount <= RowsPerBlock) { Slots = bytes; return; }
            if (UnitCount > MaximumEncodedBytes || bytes.Length > MaximumEncodedBytes)
                throw new FormatException("Oversized formation.");
            if (bytes.Length >= 2 && bytes[0] == 128 && bytes[1] == 0) { UnpackSparse(bytes); return; }
            if (UnitCount > bytes.Length)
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

        // Index zero is always a whole command. Positive indices carry fixed-size
        // raw slices. UnitCount and SelectionHash describe the complete roster throughout.
        internal FormationOrderPacket[] TransportPackets()
        {
            if (BlockIndex != 0 || !ValidSlotEncoding()) throw new FormatException("Invalid formation order.");
            if (Slots == null || EncodeRows() != null) return new[] { this };
            var parts = new FormationOrderPacket[BlockCount];
            for (int i = 0; i < parts.Length; i++)
            {
                var part = (FormationOrderPacket)MemberwiseClone();
                part.BlockIndex = (byte)(i + 1);
                int start = i * RowsPerBlock * 9;
                part.Slots = new byte[Math.Min(RowsPerBlock * 9, Slots.Length - start)];
                Buffer.BlockCopy(Slots, start, part.Slots, 0, part.Slots.Length);
                parts[i] = part;
            }
            return parts;
        }

        internal bool ValidBlock()
        {
            if (BlockIndex == 0 || BlockIndex > BlockCount || UnitCount <= RowsPerBlock ||
                UnitCount > 10000 || BlockCount != (UnitCount + RowsPerBlock - 1) / RowsPerBlock) return false;
            int rows = Math.Min(RowsPerBlock, UnitCount - (BlockIndex - 1) * RowsPerBlock);
            if (Slots == null || Slots.Length != rows * 9) return false;
            return ValidRows(rows, out _);
        }

        private bool SameOrder(FormationOrderPacket p) =>
            ProtocolVersion == p.ProtocolVersion && OperationId == p.OperationId &&
            TribeId == p.TribeId && GroupGlobalId == p.GroupGlobalId && SelectionHash == p.SelectionHash &&
            UnitCount == p.UnitCount && BlockCount == p.BlockCount && TargetX == p.TargetX && TargetY == p.TargetY &&
            IsNewOrder == p.IsNewOrder && MoveType == p.MoveType && Formation == p.Formation && Density == p.Density &&
            PlacementMode == p.PlacementMode && DirectionSector == p.DirectionSector &&
            AspectWidth == p.AspectWidth && AspectDepth == p.AspectDepth;

        // A sender owns at most one incomplete order. No native state or pointers
        // are retained, and partial orders can never reach the movement handler.
        internal sealed class AssemblyBuffer
        {
            private readonly FormationOrderPacket order;
            private readonly bool[] seen;
            private int remaining;
            internal int OperationId => order.OperationId;

            internal AssemblyBuffer(FormationOrderPacket first)
            {
                if (!first.ValidBlock()) throw new FormatException("Invalid first formation block.");
                order = (FormationOrderPacket)first.MemberwiseClone();
                order.BlockIndex = 0;
                order.Slots = new byte[first.UnitCount * 9];
                remaining = first.BlockCount;
                seen = new bool[remaining];
            }

            internal FormationOrderPacket Add(FormationOrderPacket part)
            {
                if (remaining <= 0) return null;
                if (!order.SameOrder(part) || !part.ValidBlock()) { remaining = -1; return null; }
                int index = part.BlockIndex - 1, start = index * RowsPerBlock * 9;
                if (seen[index])
                {
                    for (int i = 0; i < part.Slots.Length; i++)
                        if (order.Slots[start + i] != part.Slots[i]) { remaining = -1; break; }
                    return null;
                }
                Buffer.BlockCopy(part.Slots, 0, order.Slots, start, part.Slots.Length);
                seen[index] = true;
                return --remaining == 0 && order.ValidSlotEncoding() ? order : null;
            }
        }

        internal bool ValidSlotEncoding()
        {
            if (Slots == null) return BlockIndex == 0 && BlockCount == 0;
            if (BlockIndex != 0 || BlockCount != (UnitCount + RowsPerBlock - 1) / RowsPerBlock ||
                Slots.Length != UnitCount * 9) return false;
            return ValidRows(UnitCount, out ulong hash) && SelectionHash == (hash == 0 ? 1UL : hash);
        }

        private bool ValidRows(int count, out ulong hash)
        {
            hash = 14695981039346656037UL;
            int previous = 0;
            for (int i = 0; i < count; i++)
            {
                if (Id(i) <= previous || Id(i) > 10000 || Global(i) == 0 ||
                    Tile(i) != Excluded && Tile(i) >= 640000) return false;
                previous = Id(i);
                hash = unchecked((hash ^ (uint)previous) * 1099511628211UL);
                hash = unchecked((hash ^ Global(i)) * 1099511628211UL);
            }
            return true;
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
