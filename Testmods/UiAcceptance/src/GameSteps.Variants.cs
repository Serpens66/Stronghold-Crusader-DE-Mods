using System.Collections;
using System.Collections.Generic;
using System.Linq;
using APIShared.Buildings.Variants;
using APIShared.Units;
using APIShared;
using SHCDESE.Interop;

namespace UiAcceptance
{
    internal static partial class GameSteps
    {
        internal static void ConfigureOrders()
        {
            foreach (var order in TestOrders())
            {
                string kind = order.IsBuilding ? "Building" : "Unit";
                object Row(string mod, string property)
                {
                    var plugin = BepInEx.Bootstrap.Chainloader.PluginInfos[kind + mod + "_Serp"].Instance;
                    var settings = plugin.GetType().GetProperty("Settings").GetValue(plugin);
                    return ((IEnumerable)settings.GetType().GetProperty(property).GetValue(settings)).Cast<object>()
                        .Single(r => (string)r.GetType().GetProperty("Key").GetValue(r) == order.Key);
                }
                var row = Row("Limit", "LimitEntries");
                row.GetType().GetProperty("Limit").SetValue(row, Capacity(order));
                row = Row("Costs", order.IsBuilding ? "HumanCostEntries" : "ExtraCostEntries");
                var cells = (IEnumerable)row.GetType().GetProperty("CostCells").GetValue(row);
                var cell = cells.Cast<object>().Single(c => (eGoods)c.GetType().GetProperty("Good").GetValue(c) == eGoods.STORED_GOLD);
                cell.GetType().GetProperty("AmountText").SetValue(cell, Price(order).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        private static int Capacity(VariantOrder order) =>
            order.VariantId == "shepherd" || order.VariantId == "grounded-archer" ? 1 : 2;

        private static int Price(VariantOrder order) => (order.IsBuilding ? 10 : 20) + Capacity(order);

        private static IEnumerable<VariantOrder> TestOrders()
        {
            Runner.Require(BuildingVariants.TryFind("xcara.sheepandcloth", "shepherd", out var sheep), "missing shepherd");
            Runner.Require(BuildingVariants.TryFind("xcara.ensrick.livestockandleather", "butcher", out var butcher), "missing butcher");
            return new[] { sheep.Order, butcher.Order }.Concat(new[] { "grounded-archer", "slow-archer" }.Select(id =>
                UnitCatalog.Entries.Single(entry => entry.OwnerGuid == UiAcceptancePlugin.Guid && entry.VariantId == id).Order));
        }

        internal static void CheckOrders(int player, string stage)
        {
            foreach (var order in TestOrders())
            {
                bool occupied = order.IsBuilding || (stage != "empty" && order.VariantId == "grounded-archer");
                int remaining = Capacity(order) - (occupied ? 1 : 0);
                Runner.Require(VariantOrders.TryQuote(order, player, out var quote), "no quote " + order);
                quote.ExtraCosts.TryGetValue(eGoods.STORED_GOLD, out int gold);
                AcceptLog.Info($"ORDER_CHECK stage={stage} key={order.Key} gold={gold} remaining={quote.Remaining}");
                Runner.Require(quote.Remaining == remaining && gold == Price(order) && quote.ExtraCosts.Count == 1,
                    $"unexpected quote {order.Key} wanted remaining={remaining} gold={Price(order)}");
                if (remaining != 0) continue;
                bool called = false;
                var players = SHCDESE.API.GamePlayerManagerAPI.Instance;
                int before = players.GetPlayerGold(player);
                bool allowed = VariantOrders.TryPurchase(order, player, _ => { called = true; return false; });
                Runner.Require(!allowed && !called && VariantOrders.Current(player) == null && players.GetPlayerGold(player) == before,
                    "capacity did not stop purchase before debit " + order);
            }
        }

        private static void CheckVariantDefaults()
        {
            CheckCatalog("Building", BuildingVariants.Entries.Select(v => v.Order.Key), "HumanCostEntries");
            CheckCatalog("Unit", UnitCatalog.Entries.Select(v => v.Order.Key), "ExtraCostEntries");
        }

        private static void CheckCatalog(string kind, IEnumerable<string> keys, string costProperty)
        {
            object Property(object target, string name) => target.GetType().GetProperty(name).GetValue(target);
            Dictionary<string, object> Rows(string mod, string property)
            {
                var plugin = BepInEx.Bootstrap.Chainloader.PluginInfos[kind + mod + "_Serp"].Instance;
                return ((IEnumerable)Property(Property(plugin, "Settings"), property))
                    .Cast<object>().ToDictionary(row => (string)Property(row, "Key"));
            }

            var limits = Rows("Limit", "LimitEntries");
            var costs = Rows("Costs", costProperty);
            int count = 0;
            foreach (string key in keys)
            {
                Runner.Require((int)Property(limits[key], "Limit") == -1, "unexpected limit for " + key);
                var cells = ((IEnumerable)Property(costs[key], "CostCells")).Cast<object>().ToArray();
                Runner.Require(cells.Length != 0 && cells.All(c => (int)Property(c, "Amount") == 0),
                    "unexpected extra cost for " + key);
                count++;
            }
            AcceptLog.Info($"VARIANT_DEFAULTS kind={kind} checked={count}");
            Runner.Require(count > 0, "missing " + kind + " variants");
        }
    }
}
