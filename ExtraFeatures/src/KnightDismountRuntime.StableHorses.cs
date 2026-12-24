using APIShared;
using SHCDESE.Interop;
using System;

namespace ExtraFeatures
{
    internal sealed unsafe partial class KnightDismountRuntime
    {
        private static int CountAvailableHorseSlots(int playerId) => StableHorseAccess.Current.CountAvailable(playerId);

        private bool TryConsumeLinkedStableHorse(int unitId, GameUnit* unit, string reason,
            out StableHorseConsumption receipt)
        {
            receipt = default;
            var horses = StableHorseAccess.Current;
            uint globalId = unit->r_GlobalId;
            StableHorseLinkStatus status = horses.FindLink(unitId, globalId, requiredStableOwner: 0, out StableHorseSlot slot);
            if (status == StableHorseLinkStatus.NoLink)
                return true;

            try
            {
                if (status == StableHorseLinkStatus.Linked &&
                    horses.TryConsume(slot, unitId, globalId, reduceStock: !settings.InstantHorse,
                        validateAllLinks: true, out receipt))
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                LogError($"Knight dismount horse operation failed: reason={reason}, unitId={unitId}, error={ex.GetBaseException().Message}.");
                return false;
            }

            LogError($"Knight dismount could not consume the linked horse: reason={reason}, unitId={unitId}, unitGlobalId={globalId}, status={status}.");
            return false;
        }
    }
}
