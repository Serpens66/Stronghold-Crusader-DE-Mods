using System;

namespace Pathfinding.UnitCommands
{
    // Slot selector bound for native group moves, including the slotless-ladder admission path.
    // 0xE1D30 (FBCB9319, MANUAL_GROUP_ADMISSION.md "Slot selector 0xE1D30") walks the flood queue from the cursor
    // tribeManager+0x14 and accepts the first entry with distance > 0, < 4000 and Manhattan distance divisible by
    // the spacing; it never compares the cursor with the queue tail pathManager+0x155F44. Only a rejected entry
    // with an old stamp ends the walk (0xE1E06), with cursor 0: output = queue entry 0, the flood start, which
    // 0x11B520 sets to the order target. A ladder-admitted flood stamps only the target component, so a group
    // with more members than passing tiles read entries left over from earlier searches (run 039: a Maceman got
    // a tile beside his start). An entry at or beyond the tail is never part of the current flood: both floods
    // 11B520 uses (0xDA590, 0xDAFD0) stamp a tile before enqueueing it, so one generation enqueues every tile at
    // most once and the tail wraps (to 0) only after all 320,800 tiles. Such an index is mapped to E1D30's own
    // end-of-list output (0xE1E30..0xE1E5F with index 0); 11B520 then increments the cursor and the next member's
    // walk restarts at 1, as after Vanilla's own end of list. FBCB9319 only: the bodies below are hash-bound.
    internal static unsafe class LadderFloodSlotBound
    {
        internal const int SelectorRva = 0xE1D30, SelectorLength = 0x13F,
            GroundFloodRva = 0xDA590, GroundFloodLength = 0x4BC,
            MoatFloodRva = 0xDAFD0, MoatFloodLength = 0x678,
            GroupMoveRva = 0x11B520, GroupMoveLength = 0xCF5;
        internal const string SelectorSha256 = "A68568DFD586FF2DDD7476CA66BA4B98167584E1D9D48780CF37CC9D084596A2",
            GroundFloodSha256 = "1F1DFB439C437557B2626E2634AEC8936E583EE1C951A43BB3BAE281C28F043E",
            MoatFloodSha256 = "0944E419B4E389FF355B419BD9E7F75621219A9F0AEE382B4302CE9D6E658F3E",
            GroupMoveSha256 = "D101952A3003865D0A84B63412C6F2142AC8B0509A9CD65C22869F72FABCACDB";
        // Path manager (0x60AD660): queue of tile ids, queue of rows, tail. Tribe manager (0x7CC6720): selector
        // output X, Y and cursor. Row table 0x402FF2C: row start tile id at int index row * 3.
        internal const int QueueOffset = 0x155F6C, RowOffset = 0x28F3EC, TailOffset = 0x155F44,
            OutputXOffset = 0x0C, OutputYOffset = 0x10, CursorOffset = 0x14;

        // Unmodified load image (RVA-indexed): every body whose offsets and semantics this bound relies on.
        internal static bool ContractMatches(ReadOnlySpan<byte> memory) =>
            TribeFloodMembership.BodyMatches(memory, SelectorRva, SelectorLength, SelectorSha256) &&
            TribeFloodMembership.BodyMatches(memory, GroundFloodRva, GroundFloodLength, GroundFloodSha256) &&
            TribeFloodMembership.BodyMatches(memory, MoatFloodRva, MoatFloodLength, MoatFloodSha256) &&
            TribeFloodMembership.BodyMatches(memory, GroupMoveRva, GroupMoveLength, GroupMoveSha256);

        internal static bool MatchesAnchor(byte* pathManager, int* rowLookup, int rows, int x, int y)
        {
            int row = *(short*)(pathManager + RowOffset);
            return (uint)row < (uint)rows && row == y &&
                *(int*)(pathManager + QueueOffset) - rowLookup[row * 3] == x;
        }

        // A zero tail denotes a full, wrapped queue after the active search seeded entry zero.
        internal static bool ContainsAssassinIndex(int tail, int index) => index >= 0 && (tail == 0 || index < tail);

        internal static bool IsCurrentAssassinSlot(byte* pathManager, short* stamps, int tileCount,
            int tail, int index, int tile, int stamp) =>
            (uint)tile < (uint)tileCount && ContainsAssassinIndex(tail, index) && stamps[tile] == stamp &&
            ((int*)(pathManager + QueueOffset))[index] == tile;

        // Offsets are relative to the unit manager plus the 1-based ID times the unit stride.
        // The native success and cap writers select the same units and differ only in the source of +0x93A.
        internal static void WriteMemberDistance(byte* unit, short* stamps, short* distances, int tileCount, int stamp)
        {
            if (*(short*)(unit + 0x6E4) != 2 || *(short*)(unit + 0x8F8) != 0) return;
            int tile = *(int*)(unit + 0x72C);
            *(short*)(unit + 0x93A) = (uint)tile < (uint)tileCount && stamps[tile] == stamp
                ? distances[tile] : *(short*)(unit + 0x932);
        }

        // After the original E1D30: rewrites a result beyond the flood tail to E1D30's end-of-list output.
        // Returns true when it rewrote; false leaves the original output unchanged (invalid: entry 0 has no
        // row on the map, which a flood start cannot have; the caller reports it).
        internal static bool Apply(byte* pathManager, byte* tribeManager, int* rowLookup, int rows, out bool invalid)
        {
            invalid = false;
            int cursor = *(int*)(tribeManager + CursorOffset), tail = *(int*)(pathManager + TailOffset);
            if (tail <= 0 || cursor < tail) return false;
            int row = *(short*)(pathManager + RowOffset);
            if ((uint)row >= (uint)rows) { invalid = true; return false; }
            *(int*)(tribeManager + OutputYOffset) = row;
            *(int*)(tribeManager + CursorOffset) = 0;
            *(int*)(tribeManager + OutputXOffset) = *(int*)(pathManager + QueueOffset) - rowLookup[row * 3];
            return true;
        }
    }
}
