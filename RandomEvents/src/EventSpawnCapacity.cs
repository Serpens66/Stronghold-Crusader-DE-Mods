using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;

namespace RandomEvents
{
    internal static class EventSpawnCapacity
    {
        // Native allocation bounds and event sizes for the audited DLL (UpdateToNewDLL.md).
        private const int StandardBound = 3000;
        private const int ExtremeBound = 10000;
        private const int TribeBound = 4500;
        private const int FairVisitors = 5;
        private const int MaxRabbits = 21;
        private const int MaxLionsPerGroup = 4;

        internal static bool RequiresUnits(RandomEventKind kind) =>
            kind == RandomEventKind.Archers || kind == RandomEventKind.Bandits ||
            kind == RandomEventKind.Fair || kind == RandomEventKind.Rabbits ||
            kind == RandomEventKind.LionAttack;

        internal static bool TryFit(RandomEventKind kind, ref int strength, int bound,
            ReadOnlySpan<GameUnit> units, ReadOnlySpan<GameTribe> tribes, int pendingGroups,
            int recipient, int quota, uint soldiers, uint transitioning, uint mapTick, out int availableGroups)
        {
            availableGroups = 0;
            if ((bound != StandardBound && bound != ExtremeBound) || units.Length < bound - 1)
                return false;

            // The unit span starts at ID 1. Deletion and initialization still occupy a slot.
            int free = 0;
            long remaining = (long)quota - soldiers - transitioning;
            for (int spanIndex = 0; spanIndex < bound - 1; spanIndex++)
            {
                ref readonly GameUnit unit = ref units[spanIndex];
                if (unit.r_AliveState == AliveState.None)
                    free++;
                else if (kind == RandomEventKind.Archers && unit.r_ControllableForPlayerId == recipient &&
                         (unit.r_AliveState == AliveState.NeedsInit ||
                          (unit.r_AliveState == AliveState.IsAlive && unit.r_CreationTickStamp == mapTick &&
                           (unit.r_UnitChimp == eChimps.CHIMP_TYPE_ARCHER || unit.r_UnitChimp == eChimps.CHIMP_TYPE_MONK))))
                    // Case 148 immediately promotes both tribes to IsAlive, before
                    // the next soldier recount. Reserve them for later calls this tick.
                    remaining--;
            }
            if (kind == RandomEventKind.Fair)
                return free >= FairVisitors;
            if (free == 0 || tribes.Length < TribeBound)
                return false;

            // Unlike units, GetTribeAsSpan includes native slot zero. Pending bandits
            // need one tribe each when their delayed orders execute.
            int groups = 0;
            for (int tribeId = 1; tribeId < TribeBound; tribeId++)
                if (tribes[tribeId].r_AliveState == AliveState.None)
                    groups++;
            if (groups <= pendingGroups)
                return false;
            availableGroups = groups - pendingGroups;

            switch (kind)
            {
                case RandomEventKind.Archers:
                    // Case 148 creates a separate monk tribe even at minimum strength.
                    if (availableGroups < 2 || remaining < 2 || free < 2)
                        return false;
                    strength = Math.Min(strength, (int)Math.Min(free, remaining) - 1);
                    return strength > 0;
                case RandomEventKind.Bandits:
                    strength = Math.Min(strength, free);
                    return strength > 0;
                case RandomEventKind.Rabbits:
                    return free >= MaxRabbits;
                case RandomEventKind.LionAttack:
                    strength = Math.Min(Math.Max(1, strength), Math.Min(availableGroups, free / MaxLionsPerGroup));
                    return strength > 0;
                default:
                    return false;
            }
        }
    }
}
