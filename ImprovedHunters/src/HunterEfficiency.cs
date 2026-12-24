namespace ImprovedHunters
{
    internal static class HunterEfficiency
    {
        internal static int EstimateCycleCost(int hutWork, int deliveryRoundTrip, int approach, int huntCost) =>
            hutWork + deliveryRoundTrip + approach * 2 + huntCost;

        internal static int Compare(int meat, int cycleCost, int otherMeat, int otherCycleCost) =>
            ((long)meat * otherCycleCost).CompareTo((long)otherMeat * cycleCost);
    }
}
