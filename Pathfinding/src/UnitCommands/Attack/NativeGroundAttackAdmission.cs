using APIShared;
using SHCDESE.Interop;

namespace Pathfinding.UnitCommands
{
    internal static class NativeGroundAttackAdmission
    {
        internal static bool CanReceive(in GameUnit unit)
        {
            if (!UnitAccess.IsReallyAlive(in unit)) return false;

            // FBCB9319, 11E960 command AttackTilePosition: the ranged cases receive
            // the target directly; catapults and trebuchets require a crew.
            switch (unit.r_UnitChimp)
            {
                case eChimps.CHIMP_TYPE_ARCHER:
                case eChimps.CHIMP_TYPE_XBOWMAN:
                case eChimps.CHIMP_TYPE_ARCHER_debug:
                case eChimps.CHIMP_TYPE_MANGONEL:
                case eChimps.CHIMP_TYPE_BALLISTA:
                case eChimps.CHIMP_TYPE_ARAB_BOW:
                case eChimps.CHIMP_TYPE_ARAB_SLINGER:
                case eChimps.CHIMP_TYPE_ARAB_HORSEMAN:
                case eChimps.CHIMP_TYPE_ARAB_GRENADIER:
                case eChimps.CHIMP_TYPE_ARAB_BALLISTA:
                case eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER:
                case eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER:
                case eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL:
                    return true;
                case eChimps.CHIMP_TYPE_CATAPULT:
                case eChimps.CHIMP_TYPE_TREBUCHET:
                    return unit.r_IsMannedByEngineer != 0;
                default:
                    return false;
            }
        }
    }
}
