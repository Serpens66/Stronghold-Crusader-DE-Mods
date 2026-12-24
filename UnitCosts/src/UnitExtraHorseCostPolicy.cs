using System;

namespace UnitCosts
{
    internal static class UnitExtraHorseCostPolicy
    {
        public static bool NormalizeHorseRequirement(int serializedValue, bool supported) =>
            supported && serializedValue > 0;

        public static int ApplyHorseAffordabilityLimit(int currentLimit, int availableHorses) =>
            Math.Min(currentLimit, Math.Max(0, availableHorses));
    }
}
