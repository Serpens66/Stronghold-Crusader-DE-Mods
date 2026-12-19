using System;
using System.IO;

namespace ExtraFeatures
{
    // One fixed-width v1 row per unit, ordered exactly like pending completion.
    internal struct KnightOrder
    {
        private const int Size = 9 * sizeof(int) + sizeof(long);
        // Decode verifies strict global ID ordering. Selection must not consume
        // a staged batch on the sending peer before synchronized Stop delivery.
        internal static bool OwnedBy(KnightOrder[] rows, int globalId, int playerId)
        {
            int low = 0, high = rows.Length - 1;
            while (low <= high)
            {
                int mid = low + (high - low) / 2;
                if (rows[mid].GlobalId == globalId) return rows[mid].PlayerId == playerId;
                if (rows[mid].GlobalId < globalId) low = mid + 1;
                else high = mid - 1;
            }
            return false;
        }

        internal int GlobalId, UnitId, PlayerId, DelayMs, Gold, StableId, Stall;
        internal uint StableGlobalId;
        internal bool Mount;
        internal long Elapsed;

        private void Validate(int previous, int maxPlayer)
        {
            if (GlobalId <= previous || UnitId <= 0 || PlayerId <= 0 || PlayerId > maxPlayer ||
                DelayMs <= 0 || DelayMs > KnightTransformationTooltipPolicy.MaximumDelaySeconds * 1000 ||
                Gold < 0 || Gold > KnightTransformationTooltipPolicy.MaximumGoldCost ||
                Elapsed < 0 || Elapsed > DelayMs * 1000L ||
                (Mount ? StableId <= 0 || StableGlobalId == 0 || Stall < 0 || Stall >= 4
                       : StableId != 0 || StableGlobalId != 0 || Stall != 0))
                throw new InvalidDataException("Invalid KnightPending order for unit " + GlobalId);
        }

        internal static byte[] Encode(KnightOrder[] orders, int maxPlayer)
        {
            using (var stream = new MemoryStream(checked(orders.Length * Size)))
            using (var w = new BinaryWriter(stream))
            {
                int previous = 0;
                foreach (var row in orders)
                {
                    row.Validate(previous, maxPlayer);
                    previous = row.GlobalId;
                    w.Write(row.GlobalId); w.Write(row.UnitId); w.Write(row.PlayerId);
                    w.Write(row.Mount ? 1 : 0); w.Write(row.DelayMs); w.Write(row.Gold);
                    w.Write(row.Elapsed); w.Write(row.StableId); w.Write(row.StableGlobalId); w.Write(row.Stall);
                }
                return stream.ToArray();
            }
        }

        internal static KnightOrder[] Decode(byte[] data, int maxPlayer)
        {
            if (data.Length % Size != 0) throw new InvalidDataException("Truncated KnightPending order.");
            var rows = new KnightOrder[data.Length / Size];
            using (var r = new BinaryReader(new MemoryStream(data, false)))
            {
                int previous = 0;
                for (int i = 0; i < rows.Length; i++)
                {
                    ref KnightOrder row = ref rows[i];
                    row.GlobalId = r.ReadInt32(); row.UnitId = r.ReadInt32(); row.PlayerId = r.ReadInt32();
                    int action = r.ReadInt32();
                    if (action != 0 && action != 1) throw new InvalidDataException("Invalid KnightPending action.");
                    row.Mount = action == 1;
                    row.DelayMs = r.ReadInt32(); row.Gold = r.ReadInt32(); row.Elapsed = r.ReadInt64();
                    row.StableId = r.ReadInt32(); row.StableGlobalId = r.ReadUInt32(); row.Stall = r.ReadInt32();
                    row.Validate(previous, maxPlayer);
                    previous = row.GlobalId;
                }
            }
            return rows;
        }
    }
}
