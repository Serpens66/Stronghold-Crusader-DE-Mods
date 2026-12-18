using System.Collections;
using System.Collections.Generic;
using System.Linq;
using APIShared.Buildings.Variants;
using APIShared.Units;

namespace UiAcceptance
{
    internal static partial class GameSteps
    {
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
