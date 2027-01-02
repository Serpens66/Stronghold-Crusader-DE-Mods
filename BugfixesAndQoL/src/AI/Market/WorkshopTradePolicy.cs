using System;

namespace BugfixesAndQoL.AI.Market
{
    // Half units avoid floating point and make the strict trigger independent of rounding.
    internal struct WorkshopCounts
    {
        internal int Woodshops, Smiths, Bakers, Mills, Brewers, Inns;
        internal int Wood => 2 * Woodshops;
        internal int Iron => 2 * Smiths;
        internal int Flour => Bakers * (Mills == 0 ? 2 : 1);
        internal int Wheat => 9 * Mills;
        internal int Hops => 3 * Brewers;
        internal int Ale => Brewers == 0 ? 2 * Inns : 0;
    }

    internal static class WorkshopTradePolicy
    {
        internal const int GoldFloor = 200;

        internal static int Demand(int weight, int stock, int saleLimit, bool liquidate)
        {
            if (liquidate || weight <= 0 || stock < 0 || saleLimit <= stock || 4L * stock >= weight)
                return 0;
            long target = (2L * weight + 2) / 5;
            return (int)Math.Max(0, Math.Min(target, saleLimit) - stock);
        }

        // Protect a quantity, not a particular delivery. Recompute it on every
        // sale so abandoned jobs and lost workshops release their stock.
        internal static int Reserve(int original, int target, int gold, bool emergency)
            => emergency || gold < GoldFloor || target <= 0 ? original : Math.Max(original, target);

        internal static int Shortfall(int target, int stock)
            => stock < 0 || target <= stock ? 0 : target - stock;

        internal static int Budget(int gold, int lordReserve)
            => Math.Max(0, gold) - Math.Min(Math.Max(0, gold), Math.Max(GoldFloor, lordReserve));

        internal static int Affordable(int demand, int budget, int unitPrice)
            => demand <= 0 || budget <= 0 || unitPrice <= 0 ? 0 : Math.Min(demand, budget / unitPrice);

        // A protected request (including an unknown origin) always gets the native turn.
        internal static bool IsReplaceable(MarketDemandTarget target, int pending, int aicId, bool sameSession)
            => sameSession && target.Active && target.Policy == MarketDemandPolicy.FixedBatch &&
               target.Family == MarketDemandSourceFamily.Scarcity && target.ExpectedPending == pending &&
               pending > 0 && target.AicId == aicId;

        // Prefer the lowest relative coverage, then the larger uncovered quantity.
        internal static bool Prefer(int stock, int weight, int amount, int bestStock, int bestWeight, int bestAmount)
        {
            if (amount <= 0) return false;
            if (bestAmount <= 0) return true;
            long difference = (long)stock * bestWeight - (long)bestStock * weight;
            return difference < 0 || (difference == 0 && amount > bestAmount);
        }
    }
}
