using System;
using BugfixesAndQoL.AI.Market;
using static BugfixesAndQoL.AI.Market.WorkshopTradePolicy;

internal static class WorkshopTradeTests
{
    private static int checks;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        checks++;
    }

    internal static void Run()
    {
        Check(Reserve(50, 40, 500, false) == 50, "preserve a higher floor");
        Check(Reserve(0, 40, 200, false) == 40, "protect at budget floor");
        Check(Reserve(4, 40, 199, false) == 4 && Reserve(4, 40, 999, true) == 4, "emergency");
        Check(Reserve(0, 0, 999, false) == 0, "completed tower");
        Check(Shortfall(40, -1) == 0 && Shortfall(40, 42) == 0, "invalid and surplus stock");
        for (int stock = 0; stock <= 60; stock++)
        for (int gold = 0; gold <= 800; gold++)
        {
            int amount = Affordable(Shortfall(40, stock), Budget(gold, 250), 7);
            int after = gold - 7 * amount;
            Check(amount == 0 || after >= 250 && Reserve(2, 40, after, false) >= stock + amount,
                "no resale of a budgeted package");
        }
        var c = new WorkshopCounts { Bakers = 10, Woodshops = 15, Smiths = 10, Inns = 4 };
        Check(Demand(c.Flour,3,100,false) == 5, "ten bakeries");
        Check(Demand(c.Flour,4,100,false) == 4, "partial delivery");
        Check(Demand(c.Flour,5,100,false) == 0, "strict trigger");
        Check(Demand(c.Flour,7,100,false) == 0, "late delivery ends need");
        Check(Demand(c.Flour,3,4,false) == 1, "sale cap");
        Check(Demand(c.Flour,3,100,true) == 0, "liquidation");
        Check(Demand(c.Wood,2,100,false) == 10, "wood");
        Check(Demand(c.Iron,5,100,false) == 0, "iron");
        Check(Demand(c.Ale,0,100,false) == 3, "inn");
        c.Mills = 3;
        c.Brewers = 8;
        Check(Demand(c.Flour,3,100,false) == 0, "mill added");
        Check(Demand(c.Wheat,2,100,false) == 9, "wheat");
        Check(Demand(c.Hops,3,100,false) == 7 && c.Ale == 0, "brewery");
        c.Bakers = 1;
        Check(Demand(c.Flour,0,100,false) == 0, "small bakery with mill");
        c.Bakers = 0;
        Check(Demand(c.Flour,0,100,false) == 0, "lost consumer");
        Check(Budget(199,0) == 0 && Budget(200,0) == 0 && Budget(230,0) == 30, "gold floor");
        Check(Budget(400,370) == 30 && Budget(500,600) == 0, "lord reserve");
        Check(Affordable(5,30,10) == 3 && Affordable(5,30,0) == 0, "partial and invalid price");
        Check(Prefer(1,20,7,1,10,3) && !Prefer(2,20,6,0,2,1), "coverage");
        Check(!Prefer(0,20,8,0,20,8), "stable tie");
        var t = default(MarketDemandTarget);
        Check(t.ObserveFixedStore(0,0,2,1,3,MarketDemandSourceFamily.Scarcity,out _), "producer");
        Check(IsReplaceable(t,2,1,true) && !IsReplaceable(t,2,1,false) &&
              !IsReplaceable(t,2,2,true) && !IsReplaceable(t,1,1,true), "ownership");
        foreach (var family in Enum.GetValues<MarketDemandSourceFamily>())
        {
            if (family == MarketDemandSourceFamily.Scarcity) continue;
            t.Family = family;
            Check(!IsReplaceable(t,2,1,true), "protect " + family);
        }
        for (int weight = 0; weight <= 600; weight++)
        for (int stock = 0; stock <= 160; stock++)
        {
            int amount = Demand(weight,stock,1000,false);
            var expected = stock < weight * .25m ?
                Math.Max(0, (int)Math.Round(weight * .4m, MidpointRounding.AwayFromZero) - stock) : 0;
            Check(amount == expected, "reference rounding");
            Check(Demand(weight,stock,1000,true) == 0, "no sell-all loop");
            Check(Demand(weight,stock,40,false) <= Math.Max(0,40-stock), "bounded");
        }
        Console.WriteLine("PASS workshop trade checks=" + checks);
    }
}
