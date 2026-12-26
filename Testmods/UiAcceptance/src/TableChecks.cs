using System.Collections;
using System.Linq;
using CrusaderDE;

namespace InGameTestFramework
{
    internal static class TableChecks
    {
        // Use the live registered models, including their access checks and change callbacks.
        internal static void CheckTableReplacement()
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd,
                "table replacement requires the front end");
            object Read(object target, string name) => target.GetType().GetProperty(name).GetValue(target);
            void Check(string mod, string property, string collection, string member, string a, string b,
                string initial, string standard, int before, int after)
            {
                var plugin = BepInEx.Bootstrap.Chainloader.PluginInfos[mod + "_Serp"].Instance;
                object model = Read(plugin, "Settings");
                var table = model.GetType().GetProperty(property);
                string original = (string)table.GetValue(model);
                object Cell(string key)
                {
                    object row = ((IEnumerable)Read(model, collection)).Cast<object>()
                        .Single(item => (string)Read(item, "Key") == key);
                    return member == "Amount" ? ((IEnumerable)Read(row, "CostCells")).Cast<object>().First() : row;
                }
                int Value(string key) => (int)Read(Cell(key), member);
                try
                {
                    table.SetValue(model, a + "=" + initial);
                    Runner.Require(Value(a) == before, property + " initial value was rejected");
                    table.SetValue(model, b + "=" + initial);
                    Runner.Require(Value(a) == after && Value(b) == before, property + " stale or missing row");
                    object edit = Cell(b);
                    edit.GetType().GetProperty(member).SetValue(edit, 13);
                    string[] lines = ((string)table.GetValue(model)).Split(new[] { '\r', '\n' },
                        System.StringSplitOptions.RemoveEmptyEntries);
                    Runner.Require(Value(b) == 13 && lines.Contains(a + "=" + standard) &&
                        lines.Any(line => line.StartsWith(b + "=") && line.Split('=')[1].Split(',').Contains("13")),
                        property + " edit failed or restored old values");
                    AcceptLog.Info($"TABLE_REPLACED {property} {a}={standard} {b}.{member}=13");
                }
                finally { table.SetValue(model, original); }
                Runner.Require((string)table.GetValue(model) == original, property + " restore failed");
            }

            const string unit = "CHIMP_TYPE_ARCHER", otherUnit = "CHIMP_TYPE_SPEARMAN";
            const string building = "MAPPER_WOODSMAN", otherBuilding = "MAPPER_HOVEL";
            Check("BuildingLimit", "BuildingLimits", "LimitEntries", "Limit", building, otherBuilding, "0", "-1", 0, -1);
            Check("UnitLimit", "UnitLimits", "LimitEntries", "Limit", unit, otherUnit, "0", "-1", 0, -1);
            Check("BuildingCosts", "BuildingCosts", "CostEntries", "Gold", building, otherBuilding,
                "2,3,4,5,7", "-1,-1,-1,-1,-1", 7, -1);
            Check("UnitCosts", "UnitCosts", "CostEntries", "Gold", unit, otherUnit, "7,1", "-1,0", 7, -1);
            var costs = Read(BepInEx.Bootstrap.Chainloader.PluginInfos["UnitCosts_Serp"].Instance, "Settings");
            var first = ((IEnumerable)Read(costs, "ExtraCostEntries")).Cast<object>().First();
            string tail = string.Concat(Enumerable.Repeat(",0", ((ICollection)Read(first, "CostCells")).Count));
            var changes = costs.GetType().GetProperty("HumanExtraUnitCosts");
            var fixedPrices = costs.GetType().GetProperty("PlayerCosts");
            var prior = changes.GetValue(costs);
            var priorFixed = fixedPrices.GetValue(costs);
            try
            {
                changes.SetValue(costs, unit + "=3" + tail);
                Runner.Require(((string)changes.GetValue(costs)).Contains("H," + unit + ",STORED_GOLD,3"),
                    "Legacy adjustment not converted");
                string target = (string)Read(first, "Key");
                costs.GetType().GetProperty("ProfileIndex").SetValue(costs, 0);
                object gold = ((IEnumerable)Read(costs, "ProfileCells")).Cast<object>().First();
                gold.GetType().GetProperty("Human").SetValue(gold, "12");
                gold.GetType().GetProperty("AIChange").SetValue(gold, "-4");
                Runner.Require(((string)fixedPrices.GetValue(costs)).Contains("H," + target + ",STORED_GOLD,12") &&
                    ((string)changes.GetValue(costs)).Contains("A," + target + ",STORED_GOLD,-4"), "Price cell lost its role");
                changes.SetValue(costs, otherUnit + "=0" + tail);
                Runner.Require((string)Read(gold, "AIChange") == "" && (string)Read(gold, "Human") == "12",
                    "Replacing adjustments retained stale data or reset a fixed price");
            }
            finally
            {
                changes.SetValue(costs, prior);
                fixedPrices.SetValue(costs, priorFixed);
            }
        }
    }
}
