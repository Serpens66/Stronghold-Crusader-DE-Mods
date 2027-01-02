using System;
using CrusaderDE;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared.Automation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace AIMarketAcceptance
{
    internal static partial class Acceptance
    {
        private static bool workshopRun;

        private static IEnumerable<AutomationWait> RunWorkshops(AutomationRun run)
        {
            var mission = run.CurrentMission;
            Require(mission != null && !mission.Mode.IsRealMultiplayer && !mission.IsEditor, "single-player fixture required");
            yield return run.WaitForPlayState(mission);
            foreach (var wait in run.SetPause(mission,true)) yield return wait;
            Require(ReadSetting(MainSettings(), "EnableWorkshopTrade"), "workshop trade setting not applied");
            run.InSimulation(mission, CheckWorkshopTrade);
            foreach (var wait in WriteOwnedSave()) yield return wait;
        }

        private static IEnumerable<AutomationWait> ReloadWorkshop(AutomationRun run)
        {
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.FrontEnd);
            PrepareCurrentSettingsLoad(save);
            foreach (var wait in run.LoadSave(save)) yield return wait;
        }

        private static IEnumerable<AutomationWait> VerifyWorkshopReload(AutomationRun run)
        {
            var mission = run.CurrentMission;
            Require(mission != null && SamePath(mission.FilePath, save), "wrong workshop save");
            yield return run.WaitForPlayState(mission);
            foreach (var wait in run.SetPause(mission,true)) yield return wait;
            run.InSimulation(mission, CheckLoadedWorkshop);
        }

        private static unsafe bool CheckLoadedWorkshop()
        {
            RequireFixOn("workshop restored");
            Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* r) && r != null,
                "restored AI");
            Require(((int*)&r->r_AIPendingMarketPurchaseAmountNull)[(int)eGoods.STORED_FLOUR] == 0, "ghost order");
            Info("WORKSHOP_RELOAD no stale flour order");
            return CheckWorkshopTrade();
        }

        // Test only. The paused disposable world is never written to the source save.
        private static unsafe bool CheckWorkshopTrade()
        {
            RequireFixOn("workshop");
            Require((bool)owner.GetField("workshopTrade", Static).GetValue(null), "workshop gate");
            var players = GamePlayerManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            int buyer = 0, most = 0;
            for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
            {
                if (!players.IsAIPlayer(p) || !players.TryGetPlayerResourcesById(p, out GamePlayerResources* candidate) ||
                    candidate == null || candidate->r_AILordMinusOne == 0) continue;
                int bakers = 0;
                for (int spanIndex = 0; spanIndex < buildings.Length; spanIndex++)
                {
                    ref GameBuilding b = ref buildings[spanIndex];
                    if (b.r_PlayerIdOwner == p && b.r_AliveState == AliveState.IsAlive && b.r_IsSleeping == 0 &&
                        b.r_BuildingType == eStructs.STRUCT_BAKERS_WORKSHOP) bakers++;
                }
                Info("WORKSHOP_FIXTURE player=" + p + " bakers=" + bakers);
                if (bakers > most) { buyer = p; most = bakers; }
            }
            Require(most >= 10, "fixture needs a lord with at least ten active bakeries");
            Require(players.TryGetPlayerResourcesById(buyer, out GamePlayerResources* r) && r != null, "AI resources");
            var aics = GameAIManagerAPI.Instance.GetAICArray();
            var profile = (InternalAIC*)(module + 0x404C950 + ((long)r->r_AILordMinusOne - 1) * sizeof(InternalAIC));
            long offset = (long)profile - aics.GetArrayAddress().ToInt64();
            Require(offset >= 0 && offset % sizeof(InternalAIC) == 0 && offset / sizeof(InternalAIC) < aics.Length, "profile bounds");
            player = buyer;
            var original = *profile;
            var decision = Marshal.GetDelegateForFunctionPointer<RecruitCall>(new IntPtr(module + 0x3EC90));
            int* pending = (int*)&r->r_AIPendingMarketPurchaseAmountNull;
            int flour = (int)eGoods.STORED_FLOUR;
            try
            {
                int held = players.GetGoodAmount(buyer, eGoods.STORED_FLOUR);
                if (held > 0) players.RemoveGood(buyer, eGoods.STORED_FLOUR, held);
                Require(r->r_TotalGoodsFlour == 0, "could not empty flour");
                for (int g = 1; g < (int)eGoods.Count; g++) pending[g] = 0;
                r->r_AILastStandPhase = r->r_AIEmergencyWoodPurchaseAvailable = 0;
                r->N0000535B = 1;
                profile->trade_wood_at = profile->trade_resources_at = profile->trade_ale_at = 0;
                profile->trade_minimum = profile->vlow_popularity = 0;
                profile->trade_flour_at = 1;
                profile->base_gold_reserves = 200;
                for (int* g = &profile->sell_all1; g <= &profile->sell_all15; g++) *g = 0;
                profile->sell_all15 = flour;
                Require(players.SetPlayerGold(buyer,2000), "initial gold");
                var root = new IntPtr(module + 0x404C950);
                decision(root, buyer);
                Require(r->r_TotalGoodsFlour == 0 && pending[flour] == 0 && r->r_TotalGoodsGold == 2000, "sell_all");
                Call(owner, "ObserveExternalStore", buyer, flour, 2, 0x2ADF9);
                pending[flour] = 2;
                decision(root, buyer);
                Require(r->r_TotalGoodsFlour == 0 && pending[flour] == 0 && r->r_TotalGoodsGold == 2000, "known scarcity");
                pending[flour] = 2;
                decision(root, buyer);
                Require(r->r_TotalGoodsFlour == 2 && pending[flour] == 0 && r->r_TotalGoodsGold < 2000, "unknown order protected");
                players.RemoveGood(buyer, eGoods.STORED_FLOUR, 2);
                Require(r->r_TotalGoodsFlour == 0, "reset after unknown order");
                profile->sell_all15 = 0;
                Require(players.SetPlayerGold(buyer,200), "low budget");
                decision(root, buyer);
                Require(r->r_TotalGoodsFlour == 0 && pending[flour] == 0 && r->r_TotalGoodsGold == 200, "reserve");
                Require(players.SetPlayerGold(buyer,2000), "restore budget");
                decision(root, buyer);
                Info("WORKSHOP_BUY player=" + buyer + " flour=" + r->r_TotalGoodsFlour + " gold=" + r->r_TotalGoodsGold + " pending=" + pending[flour]);
                Require(r->r_TotalGoodsFlour == 1 && pending[flour] == 0 && r->r_TotalGoodsGold < 2000 && r->r_TotalGoodsGold >= 200, "one capped native purchase");
                int gold = r->r_TotalGoodsGold;
                decision(root, buyer);
                Require(r->r_TotalGoodsFlour == 1 && pending[flour] == 0 && r->r_TotalGoodsGold == gold, "no repeat");
                profile->trade_flour_at = 100;
                int unit = 2000 - gold;
                profile->base_gold_reserves = gold - unit;
                decision(root, buyer);
                Require(r->r_TotalGoodsFlour == 2 && r->r_TotalGoodsGold == gold - unit && pending[flour] == 0, "partial budget");
                profile->base_gold_reserves = 200;
                Require(players.TryAddGood(buyer,eGoods.STORED_FLOUR,most), "physical delivery");
                gold = r->r_TotalGoodsGold;
                decision(root, buyer);
                Require(r->r_TotalGoodsFlour == most + 2 && pending[flour] == 0 && r->r_TotalGoodsGold == gold, "delivery");
                Info("WORKSHOP_EXTRA scarcity unknownOrder partialBudget delivery=" + most);
                // Hold exactly ten bakeries awake. Only the sleep flags of real buildings
                // change in this paused simulation callback. Restore them before saving.
                var bakers = new List<int>();
                var mills = new List<int>();
                for (int i = 0; i < buildings.Length; i++)
                {
                    ref GameBuilding b = ref buildings[i];
                    if (b.r_PlayerIdOwner != buyer || b.r_AliveState != AliveState.IsAlive || b.r_IsSleeping != 0) continue;
                    if (b.r_BuildingType == eStructs.STRUCT_BAKERS_WORKSHOP) bakers.Add(i);
                    if (b.r_BuildingType == eStructs.STRUCT_MILL) mills.Add(i);
                }
                Require(bakers.Count == most, "unstable workshop population");
                try
                {
                    foreach (int i in bakers) buildings[i].r_IsSleeping = 1;
                    foreach (int i in mills) buildings[i].r_IsSleeping = 1;
                    players.RemoveGood(buyer, eGoods.STORED_FLOUR, most + 2);
                    Require(r->r_TotalGoodsFlour == 0 && players.SetPlayerGold(buyer,2000), "sleeping fixture");
                    decision(root, buyer);
                    Require(r->r_TotalGoodsFlour == 0 && r->r_TotalGoodsGold == 2000, "sleeping consumers");
                    for (int i = 0; i < 10; i++) buildings[bakers[i]].r_IsSleeping = 0;
                    for (int stock = 0; stock <= 8; stock++)
                    {
                        int prior = checked((int)r->r_TotalGoodsFlour);
                        if (prior > 0) players.RemoveGood(buyer, eGoods.STORED_FLOUR, prior);
                        Require(stock == 0 || players.TryAddGood(buyer,eGoods.STORED_FLOUR,stock), "stock setup");
                        Require(r->r_TotalGoodsFlour == stock && players.SetPlayerGold(buyer,2000), "starting values");
                        decision(root, buyer);
                        int expected = stock < 5 ? 8 - stock : 0;
                        Info("WORKSHOP_TEN stock=" + stock + " bought=" + (r->r_TotalGoodsFlour - stock) + " gold=" + r->r_TotalGoodsGold);
                        Require(r->r_TotalGoodsFlour == stock + expected && r->r_TotalGoodsGold == 2000 - unit * expected &&
                            pending[flour] == 0, "native threshold/target at " + stock);
                    }
                    Info("WORKSHOP_MILLS available=" + mills.Count);
                    if (mills.Count > 0)
                    {
                        buildings[mills[0]].r_IsSleeping = 0;
                        players.RemoveGood(buyer, eGoods.STORED_FLOUR, 5);
                        Require(r->r_TotalGoodsFlour == 3, "mill fixture");
                        decision(root, buyer);
                        Require(r->r_TotalGoodsFlour == 3 && r->r_TotalGoodsGold == 2000, "mill suppresses order");
                        players.RemoveGood(buyer, eGoods.STORED_FLOUR, 1);
                        decision(root, buyer);
                        Require(r->r_TotalGoodsFlour == 4 && r->r_TotalGoodsGold == 2000 - unit * 2, "mill halves target");
                    }
                }
                finally
                {
                    foreach (int i in bakers) buildings[i].r_IsSleeping = 0;
                    foreach (int i in mills) buildings[i].r_IsSleeping = 0;
                }
                RequireFixOn("after workshop");
                Info("WORKSHOP_PASS sellAllSlot15 reserve saleCap nativePayment noRepeat");
                return true;
            }
            finally { *profile = original; }
        }
    }
}
