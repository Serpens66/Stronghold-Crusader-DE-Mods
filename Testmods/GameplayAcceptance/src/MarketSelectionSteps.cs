using System;
using System.Collections.Generic;
using System.Globalization;
using APIShared;
using APIShared.Economy;
using APIShared.Presentation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;

namespace InGameTestFramework
{
    internal static class MarketSelectionSteps
    {
        private static MarketSelectionRegistration first, second;
        private static int firstCalls, secondCalls;
        private static MarketSelectionTrade trade;

        private const int Anchor = (int)eGoods.STORED_WOOD_PLANKS;
        private const int Neighbour = (int)eGoods.STORED_FOOD_CHEESE;

        internal static void Register()
        {
            Runner.Register("Market.Prepare", Prepare);
            Runner.Register("Market.RegisterBeforeHd", RegisterBeforeHd);
            Runner.Register("Market.Selection", Verify);
        }

        private static IEnumerable<Wait> Prepare(Step step)
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd, "market settings require the main menu");
            object settings = GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLPlugin::skirmishGameOptionsAccess.settings");
            var property = settings.GetType().GetProperty("MarketGoodsOrder");
            var order = new List<int>((int[])property.GetValue(settings, null));
            Runner.Require(order.Remove(Neighbour) && order.Contains(Anchor), "HD order must offer both fixture goods");
            order.Insert(order.IndexOf(Anchor) + 1, Neighbour);
            property.SetValue(settings, order.ToArray(), null);
            var configured = (int[])property.GetValue(settings, null);
            Runner.Require(configured[Array.IndexOf(configured, Anchor) + 1] == Neighbour, "HD neighbor setting did not persist");
            yield break;
        }

        private static IEnumerable<Wait> Verify(Step step)
        {
            int player = WorldActions.Local();
            var market = PlaceMarket(player);
            foreach (var wait in InputSteps.ClickTile(market.X, market.Y)) yield return wait;
            yield return new Until("selected fixture market", () => MarketSelected(market.Id));

            var view = MainViewModel.Instance;
            int anchor = Anchor;
            view.ButtonNewTradeGoodsTypeCommand.Execute(anchor.ToString(CultureInfo.InvariantCulture));
            yield return new Until("native wood trade panel", () => MarketSelected(market.Id) &&
                GameData.Instance.lastGameState.trading_current_goods == anchor &&
                view.Show_HUD_Building && GameData.Instance.app_sub_mode == 57 &&
                GameData.Instance.lastGameState.app_sub_mode == 57);

            if (first == null) RegisterOwners();
            MarketSelectionLease old = null, active = null;
            try
            {
                Runner.Require(first.TryBegin(view, anchor, out old), "first lease refused");
                Runner.Require(old.GetStatus(out _) == MarketSelectionStatus.Active, "first lease did not activate");
                Runner.Require(second.TryBegin(view, anchor, out active), "second lease refused");
                Runner.Require(active.GetStatus(out var context) == MarketSelectionStatus.Active &&
                    context.BuildingId == market.Id && context.BuildingGlobalId == market.GlobalId && context.PlayerId == player,
                    "second lease did not identify the exact market, player and building generation");
                Runner.Require(!old.TrySubmit(MarketPriceDirection.Buy, 1) && firstCalls == 0, "replaced lease delivered a trade");
                Runner.Require(active.TrySubmit(MarketPriceDirection.Buy, 3) && secondCalls == 1 && trade.Quantity == 3 &&
                    trade.Direction == MarketPriceDirection.Buy && trade.Context.BuildingGlobalId == market.GlobalId,
                    "active trade was not delivered to its tagged owner exactly once");

                Runner.Require(GameData.Instance.lastGameState.trading_next_goods != Neighbour,
                    "fixture HD neighbor must differ from the stock game order");
                view.ButtonCycleTradeGoodsTypeCommand.Execute("1");
                int immediateGood = GameData.Instance.lastGameState.trading_current_goods;
                bool staleAccepted = active.TrySubmit(MarketPriceDirection.Sell, 4);
                AcceptLog.Info("MARKET_HD_IMMEDIATE anchor=" + anchor + " observed=" + immediateGood +
                    " staleAccepted=" + staleAccepted + " callbackCount=" + secondCalls);
                yield return new Until("native market acknowledged the next stock good", () =>
                    GameData.Instance.lastGameState.trading_current_goods != anchor);
                int next = GameData.Instance.lastGameState.trading_current_goods;
                Runner.Require(MarketSelected(market.Id), "navigation left the fixture market");
                Runner.Require(next == Neighbour, "stock navigation did not follow the configured HD order");
                Runner.Require(!active.TrySubmit(MarketPriceDirection.Sell, 4) &&
                    active.GetStatus(out _) == MarketSelectionStatus.Closed, "the former trade lease survived the new stock selection");
                AcceptLog.Info("MARKET_HD_SETTLED building=" + market.Id + " next=" + next);
                GameSteps.CaptureScreenshot("market-hd-stock-navigation");
                Runner.Require(!staleAccepted && secondCalls == 1,
                    "HD stock navigation accepted a stale tagged trade before the next PlayState");
            }
            finally
            {
                old?.Close();
                active?.Close();
            }
        }

        private static IEnumerable<Wait> RegisterBeforeHd(Step step)
        {
            object plugin = BepInEx.Bootstrap.Chainloader.PluginInfos["BugfixesAndQoL_Serp"].Instance;
            object runtime = HarmonyLib.AccessTools.Field(plugin.GetType(), "runtime").GetValue(plugin);
            object hook = HarmonyLib.AccessTools.Field(runtime.GetType(), "hdMarketViewHook").GetValue(runtime);
            Runner.Require(hook == null, "HD market hook was already active before the APIShared owner registration");
            RegisterOwners();
            AcceptLog.Info("MARKET_ORDER APIShared registered with the HD hook still uninstalled");
            yield break;
        }

        private static void RegisterOwners()
        {
            Runner.Require(MarketSelections.TryRegister(FrameworkPlugin.Guid + ".market.first", "fixture", OnFirst,
                out first, out string reason), reason);
            Runner.Require(MarketSelections.TryRegister(FrameworkPlugin.Guid + ".market.second", "fixture", OnSecond,
                out second, out reason), reason);
        }

        private static bool OnFirst(MarketSelectionTrade request) { firstCalls++; return true; }
        private static bool OnSecond(MarketSelectionTrade request) { secondCalls++; trade = request; return true; }

        private static bool MarketSelected(int id) => GameData.Instance.lastGameState?.in_structure == id &&
            (GameData.Instance.lastGameState.gotMarket & 1) != 0;

        private static unsafe (int Id, uint GlobalId, int X, int Y) PlaceMarket(int player)
        {
            lock (WorldActions.Engine())
            {
                var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(player);
                Runner.Require(WorldActions.Place(player, door.X, door.Y, SHCDESE.Interop.eMappers.MAPPER_TRADEPOST,
                    eStructs.STRUCT_TRADEPOST, 12, out int x, out int y), "could not place a tradepost near the fixed keep");
                var tiles = GameTileManagerAPI.Instance;
                int id = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
                Runner.Require(BuildingAccess.TryGetById(id, out var building, out _) &&
                    building->r_PlayerIdOwner == player && building->r_BuildingType == eStructs.STRUCT_TRADEPOST &&
                    building->r_GlobalId != 0, "placed tile did not identify the intended living tradepost");
                return (id, building->r_GlobalId, x, y);
            }
        }
    }
}
