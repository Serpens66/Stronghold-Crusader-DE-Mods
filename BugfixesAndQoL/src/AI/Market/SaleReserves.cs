using System;
using APIShared.Buildings;
using APIShared.Economy;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace BugfixesAndQoL.AI.Market
{
    internal static unsafe partial class MarketPendingDemandFix
    {
        private static volatile bool reserves;
        private static AiMarketSellRegistration sales;

        private static void RegisterSales(BepInEx.Logging.ManualLogSource log)
        {
            if (AiMarketSellPolicies.TryRegister(Owner, "ai-sale-reserves", AiMarketSellSafety.None,
                out sales, out string error, ProtectSale)) sales.SetEnabled(reserves);
            else log.LogError("AI sale reserves unavailable: " + error);
        }

        // One building at a time. A destroyed tower can retain Built until the
        // reconstruction pass. The live footprint, not just the frame, matters.
        private static int TowerStone(int player)
        {
            var aiv = GameAIVManagerAPI.Instance;
            if (!aiv.TryGetVillageSlotByPlayerId(player, out int slot)) return 0;
            var villages = aiv.GetLiveVillageSlots();
            if ((uint)(slot - 1) >= villages.Length) return 0;
            var steps = aiv.GetBuildSteps(slot);
            int last = villages[slot - 1].MaximumBuildStep;
            if ((uint)last >= steps.Length) return 0;
            var map = GameTileManagerAPI.Instance;
            int reserve = 0;
            for (int i = 0; i <= last; i++)
            {
                ref var step = ref steps[i];
                var mapper = step.BuildingType;
                if (mapper < eMappers.MAPPER_TOWER1 || mapper > eMappers.MAPPER_TOWER5 ||
                    (step.State != AivBuildStepState.Built && step.State != AivBuildStepState.Pending &&
                     step.State != AivBuildStepState.RetryPending)) continue;
                int tile = step.MapTileIdOrBufferIndex;
                if (tile <= 0 || !map.IsValidTileId(tile)) continue;
                int id = map.GetTileBuildingId(tile);
                if (id != 0 && APIShared.BuildingAccess.TryGetById(id, out GameBuilding* b, out _) &&
                    b->r_AliveState == AliveState.IsAlive && b->r_CurrentHealth > 0 &&
                    b->r_BuildingType >= eStructs.STRUCT_TOWER1 && b->r_BuildingType <= eStructs.STRUCT_TOWER5) continue;
                if (ConstructionCosts.TryGetCurrent(ConstructionCostTarget.FromMapper(mapper), out var costs, out _))
                    reserve = Math.Max(reserve, costs.Stone);
            }
            return reserve;
        }

        private static void ProtectSale(AiMarketSellReserveContext c)
        {
            int p = c.PlayerId;
            if (!reserves || sessionActive == 0 || corrective == 0 || p < 1 || p > Players ||
                c.Stock <= c.Reserve || c.Good <= 0 || c.Good >= Goods ||
                !GamePlayerManagerAPI.Instance.IsAIPlayer(p) ||
                !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(p, out GamePlayerResources* r) ||
                r->r_AILastStandPhase != 0 || WoodEmergency(r)) return;
            int id = (int)r->r_AILordMinusOne;
            long offset = AicRootRva + ((long)id - 1) * sizeof(InternalAIC);
            if (id <= 0 || offset > moduleLength - sizeof(InternalAIC)) return;
            var profile = (InternalAIC*)(module + offset);
            bool emergency = Liquidates(profile, c.Good) || (int)r->r_CurrentPopularity < profile->vlow_popularity;

            var good = (eGoods)c.Good;
            int target;
            if (good == eGoods.STORED_STONE_BLOCKS) target = TowerStone(p);
            else
            {
                if (good != eGoods.STORED_WOOD_PLANKS && good != eGoods.STORED_IRON_INGOTS &&
                    good != eGoods.STORED_RAW_WHEAT && good != eGoods.STORED_FLOUR &&
                    good != eGoods.STORED_RAW_HOPS && good != eGoods.STORED_FOOD_ALE) return;
                var w = CountWorkshops(p);
                int weight = good == eGoods.STORED_WOOD_PLANKS ? w.Wood : good == eGoods.STORED_IRON_INGOTS ? w.Iron :
                    good == eGoods.STORED_RAW_WHEAT ? w.Wheat : good == eGoods.STORED_FLOUR ? w.Flour :
                    good == eGoods.STORED_RAW_HOPS ? w.Hops : w.Ale;
                target = WorkshopTradePolicy.Demand(weight, 0, int.MaxValue, false);
            }
            int floor = WorkshopTradePolicy.Reserve(c.Reserve, target, r->r_TotalGoodsGold, emergency);
            if (floor != c.Reserve) c.Reserve = floor;
        }
    }
}
