using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

// Workspace integration coverage. Test actual settings panels without loading the game.
internal static class Program
{
    static int Main(string[] args)
    {
        string root = Path.GetFullPath(args[0]);
        XNamespace api = "clr-namespace:APIShared.ModSettings;assembly=APIShared";
        foreach (var mod in new[] { "BugfixesAndQoL", "BuildingCosts", "BuildingLimit", "CastlePlanner",
            "CheatMod", "ExtraFeatures", "ExtremePowers", "ImprovedHunters", "Pathfinding", "RandomEvents",
            "StartConditions", "UnitCosts", "UnitLimit" })
        {
            string path = Directory.GetFiles(Path.Combine(root, mod), mod + "Settings.xaml", SearchOption.AllDirectories)
                .Where(p => p.Contains("ScriptExtenderUI")).OrderBy(p => p.Length).First();
            var panel = XDocument.Load(path);
            var inputs = panel.Descendants().Where(x => x.Attribute(api + "TrailRule.Input") != null).ToList();
            foreach (var input in inputs)
                if (input.Attribute("IsEnabled") != null || input.Attribute("Opacity") != null ||
                    input.DescendantsAndSelf().Any(x => x.Attribute(api + "TrailRule.Key") != null))
                    throw new Exception("Lock would overwrite a binding or disable a selector in " + mod);
            var selectors = panel.Descendants().Where(x => x.Attribute(api + "TrailRule.Key") != null).ToList();
            var properties = new HashSet<string>();
            int headers = 0;
            foreach (var selector in selectors)
            {
                string key = selector.Attribute(api + "TrailRule.Key").Value;
                if (selector.Name.LocalName != "ComboBox" || (string)selector.Attribute("Visibility") != "Collapsed" ||
                    !key.StartsWith(mod + "_Serp|", StringComparison.Ordinal) || selector.Attribute("SelectedItem") != null ||
                    selector.Attribute("SelectedIndex") != null || !selector.Descendants().Any(x => x.Name.LocalName == "ToolTip"))
                    throw new Exception("Invalid selector for " + key);
                if (key.EndsWith("|*")) { headers++; continue; }
                if (!inputs.Any(x => (string)x.Attribute(api + "TrailRule.Input") == key))
                    throw new Exception("No matching input for " + key);
                foreach (string name in key.Split('|')[1].Split(','))
                    if (!properties.Add(name) || name.StartsWith("NoKillReward") || name.StartsWith("HumanEnemyProximity") ||
                        name.StartsWith("AIEnemyProximity")) throw new Exception("Duplicate or retired setting " + key);
            }
            if (headers != 1 || properties.Count == 0) throw new Exception("Missing rules in " + mod);
            Console.WriteLine(mod + " " + properties.Count + " host properties, " + (selectors.Count-1) + " selectors");
        }
        return 0;
    }
}
