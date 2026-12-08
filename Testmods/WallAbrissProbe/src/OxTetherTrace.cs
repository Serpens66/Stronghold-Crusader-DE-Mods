using APIShared;
using SHCDESE.Interop;

namespace WallAbrissProbe
{
    public sealed partial class WallAbrissProbePlugin
    {
        private const int TetherSlot = 545;
        private const uint TetherGlobalId = 14026;
        private static long tetherSession;
        private static bool matchingTether;
        private static (int Timer, int Cooldown, int Worker, int OxSlot, uint OxId, uint LiveOxId,
            int EntranceX, int EntranceY, int Quarry, int Alive) previousTether;

        private static unsafe void ObserveOxTether(long session, int tick)
        {
            bool newSession = session != tetherSession;
            if (newSession)
            {
                tetherSession = session;
                matchingTether = false;
            }

            if (!BuildingAccess.TryGetById(TetherSlot, out GameBuilding* tether, out _) ||
                tether->r_GlobalId != TetherGlobalId)
            {
                if (newSession || matchingTether)
                    Emit($"WALL_ABRISS_OX_TETHER session={session} tick={tick} building={TetherSlot}/{TetherGlobalId} present=False");
                matchingTether = false;
                return;
            }

            // The installed game's 0xAD180 reads these fields before its type-9 allocation.
            int ox = tether->N00001821;
            uint liveId = ox > 0 && UnitAccess.TryGetById(ox, out GameUnit* unit, out _) ? unit->r_GlobalId : 0;
            var sample = (Timer: unchecked((int)tether->N00012010), Cooldown: (int)tether->r_HorseRechargeTimer,
                Worker: (int)tether->r_WorkerId_1, OxSlot: ox, OxId: tether->Unknown27, LiveOxId: liveId,
                EntranceX: (int)tether->r_TileAccessPositionX, EntranceY: (int)tether->r_TileAccessPositionY,
                Quarry: (int)tether->r_OxTetherAssignedQuarryId, Alive: (int)tether->r_AliveState);
            if (matchingTether && sample.Equals(previousTether)) return;
            previousTether = sample;
            matchingTether = true;
            Emit($"WALL_ABRISS_OX_TETHER session={session} tick={tick} building={TetherSlot}/{TetherGlobalId} " +
                 $"player={tether->r_PlayerIdOwner} alive={sample.Alive} timer={sample.Timer} cooldown={sample.Cooldown} " +
                 $"worker={sample.Worker} ox={sample.OxSlot}/{sample.OxId} liveOx={sample.LiveOxId} " +
                 $"entrance={sample.EntranceX},{sample.EntranceY} quarry={sample.Quarry}");
        }
    }
}
