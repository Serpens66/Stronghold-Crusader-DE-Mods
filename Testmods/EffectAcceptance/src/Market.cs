using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared.Automation;
using APIShared.Economy;
using APIShared.Modifiers;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private const eGoods Ware = eGoods.STORED_WOOD_PLANKS;
        private static bool EnableMarket()
        {
            if (!GameplayEffects.TryEnable(EffectCatalog.MarketPrice, out failure)) return false;
            if (!MarketPriceModifiers.TryRegister(Guid, "timber", context =>
                context.Good != Ware ? ValueModifierContribution.None :
                ValueModifierContribution.FixedValue(context.Direction == MarketPriceDirection.Buy ?
                    (context.IsAIPlayer ? 80 : 76) : 31), out var prices, out failure)) return false;
            prices.SetEnabled(true);
            return true;
        }

        private static void SeedMarket(EffectHandle handle, int player)
        {
            var wood = new EffectContext(EffectAxis.Good, GameEffects.Good(Ware));
            var actor = new EffectTarget(EffectSubject.Player(player));
            Require(handle.TryBatch(batch => batch.TryApply("buy", EffectCatalog.MarketPrice,
                actor.WithContext(wood.And(EffectAxis.Trade, EffectContext.Buy)), .5m) &&
                batch.TryApply("sell", EffectCatalog.MarketPrice,
                actor.WithContext(wood.And(EffectAxis.Trade, EffectContext.Sell)), 1.5m)), "Market seed failed.");
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LotQuote(IntPtr manager, int player, int good);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int AmountQuote(IntPtr manager, int player, int good, int amount);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ManualTrade(int player, int selling, int good, int large);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void RunAuto(IntPtr manager, int player);

        private static IEnumerable<AutomationWait> TestMarket(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            yield return run.WaitForTicks(mission, 10);
            VerifyReport(38, "7/9", log);
            Require(run.InSimulation(mission, () => GameEffects.Current.For(A).TryUpdate("sell", 1m)), "Sell reset.");
            VerifyReport(38, "7/6", log);
            Require(run.InSimulation(mission, () => GameEffects.Current.For(A).TryUpdate("sell", 1.5m)), "Sell reset.");
            VerifyReport(38, "7/9", log);
            Require(run.InSimulation(mission, () => CheckMarket(log)), "Market failure.");
            VerifyReport(76, "15/6", log);
        }

        // Supply a sell-independent stock report with zero goods and the normal
        // lot cost. The UI must refresh even if Vanilla's old OR key collides.
        private static void VerifyReport(short buyPrice, string expected, ManualLogSource log)
        {
            var state = GameData.Instance.lastGameState;
            var view = MainViewModel.Instance;
            int slot = (int)Ware;
            var buy = state.trade_buy_costs[slot];
            var amount = state.trade_buy_amounts[slot];
            var sale = state.trade_sell_costs[slot];
            var unit = state.trade_sell_costs_fixed[slot];
            try
            {
                state.trade_buy_amounts[slot] = 5;
                state.trade_buy_costs[slot] = buyPrice;
                state.trade_sell_costs[slot] = 0;
                state.trade_sell_costs_fixed[slot] = 6;
                view.UpdateSHGoodsData();
                log.LogInfo("Goods report " + view.GoodsPrices[slot]);
                Require(view.GoodsPrices[slot] == expected, "Unexpected market goods report.");
            }
            finally
            {
                state.trade_buy_costs[slot] = buy;
                state.trade_buy_amounts[slot] = amount;
                state.trade_sell_costs[slot] = sale;
                state.trade_sell_costs_fixed[slot] = unit;
                view.UpdateSHGoodsData();
            }
        }

        private static unsafe bool CheckMarket(ManualLogSource log)
        {
            int p = saved.Owner;
            var api = GamePlayerManagerAPI.Instance;
            var manager = api.GetPlayerManager();
            Require(manager == image + 0x366C210 && api.TryGetPlayerResourcesById(p, out var wallet) && wallet != null,
                "Invalid manager.");
            var session = GameEffects.Current;
            var handle = session.For(A);
            var pair = api.GetTradeBasePrice(Ware);
            Require(pair.BuyPrice == 76 && pair.SellPrice == 31, "Permanent table changed.");
            foreach (int site in new[] { 0xCEB00, 0xCEB50, 0xCEBB0, 0xD0380, 0xCEB10, 0xCEB90 })
                Require(Marshal.ReadInt16(image + site) == 0x25FF, "Missing market hook " + site.ToString("X"));
            var buy = Marshal.GetDelegateForFunctionPointer<LotQuote>(image + 0xCEB00);
            var sell = Marshal.GetDelegateForFunctionPointer<LotQuote>(image + 0xCEB50);
            var large = Marshal.GetDelegateForFunctionPointer<LotQuote>(image + 0xCEBB0);
            var ai = Marshal.GetDelegateForFunctionPointer<AmountQuote>(image + 0xCEB10);
            var ally = Marshal.GetDelegateForFunctionPointer<AmountQuote>(image + 0xCEB90);
            int balance = api.GetPlayerGold(p);
            int Stock() => api.GetGoodAmount(p, Ware);
            int good = (int)Ware;
            int initial = Stock();
            log.LogInfo($"Market ready player={p} stock={initial} buy={buy(manager,p,good)} sell={sell(manager,p,good)}");
            Require(buy(manager,p,good) == 38 && ai(manager,p,good,5) == 35 && ally(manager,p,good,5) == 30,
                "Wrong lot, division-first or ally valuation.");
            int opponent = 0;
            for (int i = 1; i <= GamePlayerManagerAPI.MAX_PLAYERS; i++)
                if (api.IsPlayerIdValid(i) && api.IsAIPlayer(i)) { opponent = i; break; }
            Require(opponent > 0 && buy(manager,opponent,good) == 76 && ai(manager,opponent,good,5) == 80, "Other payer.");
            SeedMarket(session.For(B), opponent);
            Require(ai(manager,opponent,good,5) == 40 && ally(manager,opponent,good,5) == 30, "AI projection.");
            // Enter through the installed Extender detour, like the chore dispatcher.
            var order = Marshal.GetDelegateForFunctionPointer<ManualTrade>(image + 0xD5A00);
            void Order(int side, int shift) => order(p, side, good, shift);
            Require(api.SetPlayerGold(p,37), "Wallet.");
            Order(0,0);
            Require(Stock() == initial && api.GetPlayerGold(p) == 37, "Short buy accepted.");
            Require(api.SetPlayerGold(p,38), "Wallet.");
            Order(0,0);
            log.LogInfo($"Purchase after stock={Stock()} gold={api.GetPlayerGold(p)}");
            Require(Stock() == initial + 5 && api.GetPlayerGold(p) == 0, "Manual buy.");
            int before = Stock();
            int amount = before >= 200 ? 50 : before >= 100 ? 20 : before >= 50 ? 10 : 5;
            Require(sell(manager,p,good) == 9 * amount, "Normal preview.");
            Order(1,0);
            Require(Stock() == before - amount && api.GetPlayerGold(p) == amount * 9, "Manual sale.");
            Require(api.SetPlayerGold(p,190), "Wallet.");
            int prior = Stock();
            Order(0,1);
            Require(Stock() == prior + 25 && api.GetPlayerGold(p) == 0, "Large buy.");
            before = Stock();
            amount = before >= 200 ? 200 : before >= 100 ? 100 : before >= 50 ? 50 : 25;
            Require(large(manager,p,good) == 9 * amount, "Large preview.");
            Order(1,1);
            Require(Stock() == before - amount && api.GetPlayerGold(p) == amount * 9, "Large sale.");
            CheckAuto(p, manager, log);
            Require(handle.TryBatch(b => b.TryRemove("buy") && b.TryRemove("sell")) &&
                buy(manager,p,good) == 76 && api.GetTradeBasePrice(Ware).SellPrice == 31, "Expiry.");
            Require(session.For(B).TryBatch(b => b.TryRemove("buy") && b.TryRemove("sell")) &&
                ai(manager,opponent,good,5) == 80, "AI expiry.");
            Require(api.SetPlayerGold(p,balance), "Final wallet.");
            log.LogInfo("Market manual 5/25, tiered sales, ally, AI, ownership and expiry passed.");
            return true;
        }

        private static unsafe void CheckAuto(int p, IntPtr manager, ManualLogSource log)
        {
            var api = GamePlayerManagerAPI.Instance;
            var trade = Marshal.GetDelegateForFunctionPointer<RunAuto>(image + 0xD0380);
            Require(api.TryGetPlayerResourcesById(p, out var r) && r != null, "Auto owner.");
            var post = r->r_TradePostId;
            int before = api.GetGoodAmount(p, Ware);
            try
            {
                // In this isolated fixture only, satisfy the positive-ID gate for one
                // synchronous scheduler call. D0380 never dereferences this ID.
                r->r_TradePostId = r->r_KeepId;
                Require(api.SetPlayerGold(p,21) && api.SetAutoTrade(p, Ware, true, before + 3, before + 3), "Auto setup.");
                trade(manager,p);
                log.LogInfo($"Auto purchase before={before} after={api.GetGoodAmount(p,Ware)} gold={api.GetPlayerGold(p)}");
                Require(api.GetGoodAmount(p,Ware) == before + 3 && api.GetPlayerGold(p) == 0, "Auto buy.");
                Require(api.SetAutoTrade(p, Ware, true, before, before), "Auto setup.");
                trade(manager,p);
                Require(api.GetGoodAmount(p,Ware) == before && api.GetPlayerGold(p) == 28, "Auto sale.");
            }
            finally
            {
                api.SetAutoTrade(p, Ware, false, 0, 0);
                r->r_TradePostId = post;
            }
        }
    }
}
