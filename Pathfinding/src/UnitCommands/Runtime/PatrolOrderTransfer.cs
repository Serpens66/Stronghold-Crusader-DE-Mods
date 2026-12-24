using System;
using System.Buffers.Binary;

namespace Pathfinding.UnitCommands
{
    // Patrol split (GRP-01): excluded members keep their previous order in an own tribe exactly as
    // Vanilla keeps it when the player selects a subset of one tribe (opcode 16 -> 191250): 11B150 copies
    // the old record, 11D510 assigns the members and writes the group statistics, 11DB40 copies the order
    // fields below. Raw offsets of a tribe record (tribe manager 7CC6720 + id * 0x688; the Extender's
    // GameTribe starts at raw +0x2A), native SHA-256 FBCB9319...2831E2 (UpdateToNewDLL.md). Not copied,
    // as in Vanilla: the 51-update counter +0x56 and the fast-move flag +0x56C start at zero.
    internal static class PatrolOrderTransfer
    {
        internal const int RecordSize = 0x688;

        // 11DB40 with a single source tribe (mgr+0x736B14 != 0), in its own order: attack follow-up
        // +0x63A/+0x63C/+0x640/+0x644/+0x630, waypoint index +0x5DC and count +0x5DE, patrol mode +0x582,
        // stance +0x634, +0x42 role, +0x50, and the ten waypoints +0x5B4..+0x5DB (x/y words).
        private static readonly (int Offset, int Length)[] OrderFields =
        {
            (0x63A, 2), (0x63C, 2), (0x640, 4), (0x644, 4), (0x630, 4), (0x5DC, 2), (0x5DE, 2),
            (0x582, 2), (0x634, 2), (0x42, 2), (0x50, 2), (0x5B4, 40)
        };

        internal static void CopyOrder(ReadOnlySpan<byte> source, Span<byte> target)
        {
            if (source.Length < RecordSize || target.Length < RecordSize)
                throw new ArgumentException("A tribe record has 0x688 bytes.");
            foreach ((int offset, int length) in OrderFields)
                source.Slice(offset, length).CopyTo(target.Slice(offset, length));
        }

        // 11D510 accumulation over the members it assigns: minimum speed starting at 100, maximum speed
        // starting at 0, health sum; all native values are signed 16-bit words.
        internal struct Statistics
        {
            internal int MinimumSpeed, MaximumSpeed, HealthSum;
            internal static Statistics Start() => new Statistics { MinimumSpeed = 100 };
            internal void Add(short speed, short health)
            {
                if (speed < MinimumSpeed) MinimumSpeed = speed;
                if (speed > MaximumSpeed) MaximumSpeed = speed;
                HealthSum += health;
            }
        }

        // 11D510 tail: +0x5E = member count +0x5C; with members, the leader's unit words +0x90C/+0x914
        // go to +0x48..+0x4E, minimum speed to +0x576/+0x578, average health to +0x586, maximum speed
        // to +0x57A, and +0x57C (dword), +0x580, +0x584, +0x588 are cleared.
        internal static void WriteStatistics(Span<byte> target, in Statistics statistics, short leaderWord90C, short leaderWord914)
        {
            if (target.Length < RecordSize) throw new ArgumentException("A tribe record has 0x688 bytes.");
            short count = BinaryPrimitives.ReadInt16LittleEndian(target.Slice(0x5C));
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x5E), count);
            if (count <= 0) return;
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x48), leaderWord90C);
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x4A), leaderWord90C);
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x4C), leaderWord90C);
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x4E), leaderWord914);
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x576), unchecked((short)statistics.MinimumSpeed));
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x578), unchecked((short)statistics.MinimumSpeed));
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x586), unchecked((short)(statistics.HealthSum / count)));
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x57A), unchecked((short)statistics.MaximumSpeed));
            BinaryPrimitives.WriteInt32LittleEndian(target.Slice(0x57C), 0);
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x580), 0);
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x584), 0);
            BinaryPrimitives.WriteInt16LittleEndian(target.Slice(0x588), 0);
        }
    }
}
