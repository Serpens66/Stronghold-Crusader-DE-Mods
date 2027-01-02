using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Collections.Generic;
using MessagePack;

internal static class Program
{
    private static int checks;
    private static void Check(bool value, string name) { checks++; if (!value) throw new Exception(name); }
    private static int Main(string[] args)
    {
        try
        {
            string workspace = Path.GetFullPath(args.Length == 0 ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..") : args[0]);
            string game = args.Length > 1 ? args[1] : @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition";
            string api = args.Length > 3 ? args[3] :
                Path.Combine(workspace, "APIShared", "BepInEx", "plugins", "APIShared_Serp");
            string extender = args.Length > 4 ? args[4] : Path.Combine(game, "BepInEx", "plugins", "000shcdese");
            string[] paths = { api,
                extender, Path.Combine(game, "BepInEx", "core"),
                Path.Combine(game, "Stronghold Crusader Definitive Edition_Data", "Managed") };
            AppDomain.CurrentDomain.AssemblyResolve += (_, e) => {
                string file = new AssemblyName(e.Name).Name + ".dll";
                foreach (var path in paths) if (File.Exists(Path.Combine(path, file))) return Assembly.LoadFrom(Path.Combine(path, file));
                return null;
            };
            var assembly = Assembly.LoadFrom(args.Length > 2 ? args[2] :
                Path.Combine(workspace, "BuildingCosts", "BepInEx", "plugins", "BuildingCosts_Serp", "BuildingCosts.dll"));
            var type = assembly.GetType("BuildingCosts.BuildingCostsLobbyViewModel", true);
            var cellType = type.GetNestedType("HumanCostCellViewModel");
            var good = Enum.Parse(cellType.GetProperty("Good").PropertyType, "STORED_GOLD");
            int changes = 0;
            bool editable = true;
            object cell = Activator.CreateInstance(cellType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { "MAPPER_HOVEL", good, new Func<bool>(() => editable), new Action<int>(_ => changes++) }, null);
            var text = cellType.GetProperty("AmountText");
            var slider = cellType.GetProperty("SliderAmount");
            text.SetValue(cell, "-15");
            Check(changes == 1 && (int)slider.GetValue(cell) == 0 && (string)text.GetValue(cell) == "-15",
                "negative gold survives slider saturation and updates the owner once");
            slider.SetValue(cell, 17);
            Check(changes == 2 && (string)text.GetValue(cell) == "17", "slider edits update the same cost");
            editable = false;
            slider.SetValue(cell, 19);
            text.SetValue(cell, "20");
            Check(changes == 2 && (int)slider.GetValue(cell) == 17, "both editors respect read-only access");
            var parse = type.GetMethod("ParseHumanCosts", BindingFlags.Static | BindingFlags.NonPublic);
            var serialize = type.GetMethod("SerializeHumanCosts", BindingFlags.Static | BindingFlags.NonPublic);
            string input = "MAPPER_HOVEL=STORED_GOLD:-12345,STORED_WOOD_PLANKS:1000,STORED_STONE_BLOCKS:-10,STORED_NULL:1\nMAPPER_UNKNOWN=STORED_GOLD:100\nMAPPER_BRAZIER=STORED_GOLD:57";
            object parsed = parse.Invoke(null, new object[] { input });
            string normalized = (string)serialize.Invoke(null, new[] { parsed });
            Check(normalized.Contains("MAPPER_HOVEL=STORED_GOLD:-10000,STORED_WOOD_PLANKS:100"), "production codec clamps gold and material domains");
            Check(!normalized.Contains("STORED_NULL") && !normalized.Contains("MAPPER_UNKNOWN") && !normalized.Contains("STORED_STONE_BLOCKS:-"), "unknown targets, goods and negative material costs rejected");
            Check(normalized.Contains("MAPPER_BRAZIER=STORED_GOLD:57"), "Human-only target survives serialization");
            Check((string)serialize.Invoke(null, new[] { parse.Invoke(null, new object[] { normalized }) }) == normalized, "Human settings round trip preserves normalized values");
            const string variant = "bv.746573743A696E6E";
            string extra = variant + "=STORED_GOLD:99,STORED_WOOD_PLANKS:8";
            string withVariant = (string)serialize.Invoke(null, new[] { parse.Invoke(null, new object[] { input + "\n" + extra }) });
            Check(withVariant.Contains(extra) && withVariant.Contains("MAPPER_BRAZIER=STORED_GOLD:57"),
                "an absent variant keeps its independent costs when editing an ordinary row");
            Check(!normalized.Contains(variant), "no variant costs inferred from original settings");
            Check((string)serialize.Invoke(null, new[] { parse.Invoke(null, new object[] { withVariant }) }) == withVariant,
                "variant settings round trip");
            // Run the actual pure pre-default converter without constructing Unity/Noesis UI.
            object model = FormatterServices.GetUninitializedObject(type);
            type.GetField("buildingCosts", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(model,
                "MAPPER_BRAZIER=-1,12,7,4,123\nMAPPER_HOVEL=7,-1,-1,-1,-1");
            var property = type.GetProperty("HumanExtraBuildingCosts");
            var migrate = type.GetMethod("System_MigrateStoredSnapshot");
            var raw = new Dictionary<string, byte[]> { { "BuildingCosts", MessagePackSerializer.Serialize("MAPPER_BRAZIER=-1,12,7,4,123\nMAPPER_HOVEL=7,-1,-1,-1,-1") } };
            var converted = (Dictionary<string, byte[]>)migrate.Invoke(model, new object[] { raw });
            string migrated = MessagePackSerializer.Deserialize<string>(converted["HumanExtraBuildingCosts"]);
            Check(migrated.StartsWith("v2|") && migrated.Contains("H,MAPPER_BRAZIER,STORED_GOLD,123") &&
                migrated.Contains("H,MAPPER_BRAZIER,STORED_STONE_BLOCKS,12") && migrated.Contains("H,MAPPER_BRAZIER,STORED_IRON_INGOTS,7") &&
                migrated.Contains("H,MAPPER_BRAZIER,STORED_PITCH_RAW,4"), "old Brazier costs migrate with -1 becoming zero");
            Check(!migrated.Contains("MAPPER_HOVEL"), "ordinary base costs do not migrate to extras");
            Check(!raw.ContainsKey("HumanExtraBuildingCosts"), "conversion preserves caller snapshot");
            var again = (Dictionary<string, byte[]>)migrate.Invoke(model, new object[] { converted });
            Check(MessagePackSerializer.Deserialize<string>(again["HumanExtraBuildingCosts"]) == migrated, "conversion is idempotent");
            string explicitValues = (string)serialize.Invoke(null, new[] { parse.Invoke(null, new object[] { "MAPPER_BRAZIER=STORED_GOLD:9" }) });
            foreach (byte[] value in new[] { MessagePackSerializer.Serialize(explicitValues), MessagePackSerializer.Serialize(""), MessagePackSerializer.Serialize<string>(null), null })
            {
                raw["HumanExtraBuildingCosts"] = value;
                converted = (Dictionary<string, byte[]>)migrate.Invoke(model, new object[] { raw });
                string actual = MessagePackSerializer.Deserialize<string>(converted["HumanExtraBuildingCosts"]);
                string selected = value == null ? null : MessagePackSerializer.Deserialize<string>(value);
                Check(string.IsNullOrEmpty(selected) ? actual == "v2|" : actual == "v2|H,MAPPER_BRAZIER,STORED_GOLD,9",
                    "explicit new value wins; empty and null normalize to zero instead of legacy costs");
            }
            var modern = new Dictionary<string, byte[]> { { "BuildingCosts", MessagePackSerializer.Serialize("MAPPER_HOVEL=7,-1,-1,-1,-1") } };
            converted = (Dictionary<string, byte[]>)migrate.Invoke(model, new object[] { modern });
            Check(!converted.ContainsKey("HumanExtraBuildingCosts"), "unrelated partial sources do not replace current Human costs");
            modern["BuildingCosts"] = MessagePackSerializer.Serialize("MAPPER_BRAZIER=-1,-1,-1,-1,-1");
            converted = (Dictionary<string, byte[]>)migrate.Invoke(model, new object[] { modern });
            Check(MessagePackSerializer.Deserialize<string>(converted["HumanExtraBuildingCosts"]) == "v2|", "legacy unchanged -1 becomes zero extra cost");
            var prior = new Dictionary<string, byte[]> {
                { "HumanExtraBuildingCosts", MessagePackSerializer.Serialize("MAPPER_WELL=STORED_GOLD:-8;" + extra) },
                { "PlayerCosts", MessagePackSerializer.Serialize("A,MAPPER_WELL,STORED_GOLD,21") }
            };
            var updated = (Dictionary<string, byte[]>)migrate.Invoke(model, new object[] { prior });
            string convertedDeltas = MessagePackSerializer.Deserialize<string>(updated["HumanExtraBuildingCosts"]);
            Check(convertedDeltas.Contains("H,MAPPER_WELL,GOLD_CREDIT,8") &&
                convertedDeltas.Contains("H," + variant + ",STORED_WOOD_PLANKS,8") &&
                MessagePackSerializer.Deserialize<string>(updated["PlayerCosts"]) == "A,MAPPER_WELL,STORED_GOLD,21",
                "legacy credits, unavailable variants and fixed AI rows remain independent");
            var baseCosts = (IDictionary)type.GetMethod("ParseBuildingCosts").Invoke(model, null);
            Check(baseCosts.Count == 1, "old Brazier row is never applied to native costs");

            const string legacyBaseCosts = "MAPPER_GATE_WOOD=20,-1,-1,-1,-1\nMAPPER_GATE_WOOD1A=30,-1,-1,-1,-1\nMAPPER_HOVEL=7,-1,-1,-1,-1";
            type.GetField("buildingCosts", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(model, legacyBaseCosts);
            var legacyBase = (IDictionary)type.GetMethod("ParseBuildingCosts").Invoke(model, null);
            foreach (DictionaryEntry entry in baseCosts)
            {
                object loaded = legacyBase[entry.Key];
                Check(legacyBase.Count == 1 && loaded != null && (int)loaded.GetType().GetProperty("Wood").GetValue(loaded) == 7,
                    "old wooden gatehouse base costs are ignored and hovel costs are preserved");
            }
            var baseRows = (IEnumerable)type.GetMethod("CreateCostEntriesWithCallback", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(model, new object[] { legacyBaseCosts });
            var keys = new HashSet<string>();
            foreach (object row in baseRows)
                keys.Add((string)row.GetType().GetProperty("Key").GetValue(row));
            Check(!keys.Contains("MAPPER_GATE_WOOD") && keys.Contains("MAPPER_HOVEL"), "base cost rows omit the wooden gatehouse");

            var legacyHuman = parse.Invoke(null, new object[] { "MAPPER_GATE_WOOD=STORED_GOLD:20\nMAPPER_HOVEL=STORED_GOLD:7" });
            string normalizedLegacyHuman = (string)serialize.Invoke(null, new[] { legacyHuman });
            Check(!normalizedLegacyHuman.Contains("MAPPER_GATE_WOOD") && normalizedLegacyHuman.Contains("MAPPER_HOVEL=STORED_GOLD:7"),
                "Human cost rows omit the wooden gatehouse and preserve hovel costs");
            Check(type.GetProperty("CostEntries") != null && type.GetProperty("BuildingCosts") != null, "existing published settings surface retained");
            Console.WriteLine("Human cost settings: " + checks + " checks passed.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
