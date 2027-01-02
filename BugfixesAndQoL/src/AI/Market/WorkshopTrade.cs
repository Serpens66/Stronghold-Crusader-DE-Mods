using System;
using System.Runtime.InteropServices;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace BugfixesAndQoL.AI.Market
{
    internal static unsafe partial class MarketPendingDemandFix
    {
        private static volatile bool workshopTrade;
        private const int BuyQuoteRva = 0xCEB10;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int BuyQuote(IntPtr manager, int player, int good, int amount);
        private static BuyQuote quote;

        private static void PrepareWorkshopQuote(ReadOnlySpan<byte> image)
        {
            // Call the price entry itself, including APIShared's per-player and temporary prices.
            // No second detour. The parent installer already requires the exact audited image.
            byte[] entry = { 0x49,0x63,0xC0,0x8B,0x8C,0xC1,0xB8,0x17,0x18,0,0xB8,0x67,0x66,0x66,0x66,
                0xF7,0xE9,0xD1,0xFA,0x8B,0xC2,0xC1,0xE8,0x1F,0x03,0xC2,0x41,0x0F,0xAF,0xC1,0xC3 };
            if (!image.Slice(BuyQuoteRva, entry.Length).SequenceEqual(entry) ||
                Marshal.OffsetOf(typeof(InternalAIC), nameof(InternalAIC.sell_all1)).ToInt32() != 0xD8 ||
                Marshal.OffsetOf(typeof(InternalAIC), nameof(InternalAIC.sell_all15)).ToInt32() != 0x110)
                throw new InvalidOperationException("Workshop trade price or AIC layout differs.");
            quote = Marshal.GetDelegateForFunctionPointer<BuyQuote>(new IntPtr(module + BuyQuoteRva));
        }

        private static WorkshopCounts CountWorkshops(int player)
        {
            var counts = default(WorkshopCounts);
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int spanIndex = 0; spanIndex < buildings.Length; spanIndex++)
            {
                ref GameBuilding b = ref buildings[spanIndex];
                if (b.r_AliveState != AliveState.IsAlive || b.r_PlayerIdOwner != player || b.r_IsSleeping != 0) continue;
                switch (b.r_BuildingType)
                {
                    case eStructs.STRUCT_FLETCHERS_WORKSHOP:
                    case eStructs.STRUCT_POLETURNERS_WORKSHOP: counts.Woodshops++; break;
                    case eStructs.STRUCT_BLACKSMITHS_WORKSHOP:
                    case eStructs.STRUCT_ARMOURERS_WORKSHOP: counts.Smiths++; break;
                    case eStructs.STRUCT_BAKERS_WORKSHOP: counts.Bakers++; break;
                    case eStructs.STRUCT_MILL: counts.Mills++; break;
                    case eStructs.STRUCT_BREWERS_WORKSHOP: counts.Brewers++; break;
                    case eStructs.STRUCT_INN: counts.Inns++; break;
                }
            }
            return counts;
        }

        // 0x3EC90 redirects the purchase loop to wood only if both conditions hold.
        private static bool WoodEmergency(GamePlayerResources* r)
            => r->r_AIEmergencyWoodPurchaseAvailable != 0 && r->r_TotalGoodsWoodPlanks < 20;

        private static bool Liquidates(InternalAIC* profile, int good)
        {
            for (int* p = &profile->sell_all1; p <= &profile->sell_all15; p++)
                if (*p == good) return true;
            return false;
        }

        private static int SaleLimit(InternalAIC* profile, eGoods good)
        {
            switch (good)
            {
                case eGoods.STORED_WOOD_PLANKS: return profile->trade_wood_at;
                case eGoods.STORED_IRON_INGOTS:
                case eGoods.STORED_RAW_HOPS: return profile->trade_resources_at;
                // Fixes can reclassify wheat for individual lords. Respect both possible limits.
                case eGoods.STORED_RAW_WHEAT: return Math.Min(profile->sell_food_at, profile->trade_resources_at);
                case eGoods.STORED_FLOUR: return profile->trade_flour_at;
                case eGoods.STORED_FOOD_ALE: return profile->trade_ale_at;
                default: return 0;
            }
        }

        // A supplemental request exists only inside this one synchronous purchase decision.
        // The paired observer's token carries the exact amount, never a saved pointer.
        private static long BeginWorkshopTrade(int player)
        {
            lock (gate)
            {
                if (sessionActive == 0 || corrective == 0 || player < 1 || player > Players ||
                    decisionDepth[player] != 0 || !GamePlayerManagerAPI.Instance.IsAIPlayer(player) ||
                    !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* r) || r == null)
                    return 1;
                int id = (int)r->r_AILordMinusOne;
                long offset = AicRootRva + ((long)id - 1) * sizeof(InternalAIC);
                if (id <= 0 || offset > moduleLength - sizeof(InternalAIC)) return 1;
                var profile = (InternalAIC*)(module + offset);
                int* pending = (int*)&r->r_AIPendingMarketPurchaseAmountNull;
                int* stock = (int*)&r->r_TotalGoodsNull;
                bool busy = false;
                for (int g = (int)eGoods.STORED_WOOD_LOGS; g < Goods; g++)
                {
                    if (pending[g] == 0 || g == (int)eGoods.STORED_GOLD) continue;
                    ref Request request = ref requests[player * Goods + g];
                    // Only cancel proven automatic shortage packages. Construction, emergency,
                    // AIC, Fixes and unowned orders retain their priority even for sell_all.
                    if (workshopTrade && WorkshopTradePolicy.IsReplaceable(request.Target, pending[g], id, request.GoalSession == session)
                        && Liquidates(profile, g) && r->r_AILastStandPhase == 0 && r->r_AIEmergencyWoodPurchaseAvailable == 0)
                    {
                        pending[g] = 0;
                        request = default;
                    }
                    else busy = true;
                }
                if (busy || r->r_AILastStandPhase != 0 || WoodEmergency(r) ||
                    (int)r->r_CurrentPopularity < profile->vlow_popularity || r->N0000535B == 0 ||
                    profile->trade_minimum < 0) return 1;
                int budget = WorkshopTradePolicy.Budget(r->r_TotalGoodsGold, profile->base_gold_reserves);
                if (budget <= 0) return 1;
                IntPtr manager = GamePlayerManagerAPI.Instance.GetPlayerManager();
                if (manager == IntPtr.Zero) return 1;
                const int stone = (int)eGoods.STORED_STONE_BLOCKS;
                if (reserves && sales != null && CorrectionCovered(stone) && stock[stone] >= 0 && !Liquidates(profile, stone))
                {
                    int missing = WorkshopTradePolicy.Shortfall(TowerStone(player), stock[stone]);
                    if (missing > 0)
                    {
                        int n = WorkshopTradePolicy.Affordable(missing, budget, quote(manager, player, stone, 1));
                        int cost = n > 0 ? quote(manager, player, stone, n) : 0;
                        if (cost > 0 && cost <= budget)
                        {
                            pending[stone] = n;
                            return ((long)n << 32) | (uint)stone;
                        }
                    }
                }
                if (!workshopTrade) return 1;
                WorkshopCounts counts = CountWorkshops(player);
                int best = 0, amount = 0, bestWeight = 0;
                void Consider(eGoods good, int weight)
                {
                    int g = (int)good;
                    if (weight <= 0 || !CorrectionCovered(g)) return;
                    int limit = SaleLimit(profile, good);
                    if ((long)limit + profile->trade_minimum > int.MaxValue) return;
                    int demand = WorkshopTradePolicy.Demand(weight, stock[g], limit, Liquidates(profile, g));
                    if (demand == 0) return;
                    int n = WorkshopTradePolicy.Affordable(demand, budget, quote(manager, player, g, 1));
                    if (!WorkshopTradePolicy.Prefer(stock[g], weight, n, stock[best], bestWeight, amount)) return;
                    int total = quote(manager, player, g, n);
                    if (total <= 0 || total > budget) return;
                    best = g;
                    bestWeight = weight;
                    amount = n;
                }
                Consider(eGoods.STORED_FLOUR, counts.Flour);
                Consider(eGoods.STORED_RAW_WHEAT, counts.Wheat);
                Consider(eGoods.STORED_WOOD_PLANKS, counts.Wood);
                Consider(eGoods.STORED_IRON_INGOTS, counts.Iron);
                Consider(eGoods.STORED_RAW_HOPS, counts.Hops);
                Consider(eGoods.STORED_FOOD_ALE, counts.Ale);
                if (amount <= 0 || pending[best] != 0) return 1;
                pending[best] = amount;
                return ((long)amount << 32) | (uint)best;
            }
        }

        private static void EndWorkshopTrade(int player, long token)
        {
            if (token == 1) return;
            lock (gate)
            {
                if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* r) || r == null)
                    throw new InvalidOperationException("Lost AI market player during purchase.");
                int good = unchecked((int)token);
                int* cell = (int*)&r->r_AIPendingMarketPurchaseAmountNull + good;
                if (*cell == (int)(token >> 32) && !requests[player * Goods + good].Target.Active) *cell = 0;
            }
        }
    }
}
