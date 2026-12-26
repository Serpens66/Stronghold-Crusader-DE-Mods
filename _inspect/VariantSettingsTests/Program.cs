using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using APIShared.Wildlife;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

// Isolated CLR, no Unity, live game, native hooks or writes to installed plugins.
// Pass the workspace, game directory and relative build output below each mod.
internal static class Program
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static object Read(object o, string name) => o.GetType().GetProperty(name).GetValue(o);
    static void Check(bool value, string what) { if (!value) throw new Exception(what); }
    static object New(Type type, params object[] args) => Activator.CreateInstance(type, Instance, null, args, null);

    static void BuildingCounts(Assembly api, Assembly mod, Array items)
    {
        const string ns = "APIShared.Buildings.Variants.";
        var mark = api.GetType(ns + "BuildingVariantMark");
        var marks = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(mark));
        marks.Add(New(mark, items.GetValue(0), 2, 102u, 0u));
        marks.Add(New(mark, items.GetValue(1), 3, 103u, 0u));
        marks.Add(New(mark, items.GetValue(0), 4, 104u, 0u));
        var view = New(api.GetType(ns + "BuildingVariantView"), marks);
        api.GetType(ns + "BuildingVariants").GetField("view", Static).SetValue(null, view);
        var type = mod.GetType("BuildingLimit.ActiveBuildingCache");
        var cache = FormatterServices.GetUninitializedObject(type);
        foreach (var name in new[] { "syncRoot", "snapshotsById", "countsByOwnerAndType" })
        {
            var field = type.GetField(name, Instance);
            field.SetValue(cache, Activator.CreateInstance(field.FieldType));
        }
        var snapshots = (IDictionary)type.GetField("snapshotsById", Instance).GetValue(cache);
        var item = snapshots.GetType().GetGenericArguments()[1];
        var alive = Enum.Parse(item.GetField("AliveState").FieldType, "IsAlive");
        var carrier = Read(items.GetValue(0), "BuildingType");
        for (int id = 1; id <= 4; id++)
            snapshots[id] = New(item, alive, carrier, 1, id == 4 ? 999u : (uint)(100 + id));
        var counts = (IDictionary)type.GetField("countsByOwnerAndType", Instance).GetValue(cache);
        counts[New(counts.GetType().GetGenericArguments()[0], 1, carrier)] = 4;
        Check((int)type.GetMethod("GetActiveBuildingCount", Instance).Invoke(cache, new[] { (object)1, carrier }) == 2,
            "two originals including a reused slot, two separate variants");
        foreach (var variant in items)
            Check((int)type.GetMethod("CountVariants", Instance).Invoke(cache, new[] { (object)1, carrier, Read(variant, "Order") }) == 1,
                "count only exact variant and GlobalId");
    }

    static void Probes(Assembly api)
    {
        var runtime = api.GetType("APIShared.Wildlife.HuntablePreyRuntime");
        int probes = 0;
        HunterTargetPolicy refuse = (in HunterTargetCandidate candidate) =>
        {
            if (!candidate.IsSimulationQuery && candidate.HunterUnitId == 1 && candidate.CandidateUnitId == 2) probes++;
            return HunterTargetDecision.Refuse;
        };
        foreach (bool corpse in new[] { false, true })
        {
            var field = runtime.GetField(corpse ? "corpsePolicies" : "policies", Static);
            Type entry = field.FieldType.GetElementType();
            Array entries = Array.CreateInstance(entry, 1);
            entries.SetValue(New(entry, "other", "veto", 0, refuse), 0);
            field.SetValue(null, entries);
            Check(!HunterTargetPolicies.AllowsChoice("self", 1, 2, 1, corpse), "foreign veto");
            Check(HunterTargetPolicies.AllowsChoice("other", 1, 2, 1, corpse), "skip own ranking");
            Check(HunterTargetPolicies.AllowsChoice("self", 1, 2, 1, !corpse), "separate policy lists");
            field.SetValue(null, Array.CreateInstance(entry, 0));
        }
        Check(probes == 2, "read-only probes");
        Console.WriteLine("PASS foreign hunter vetoes");
    }

    // Exercise the real table loaders and writers without starting Noesis or a lobby.
    static void CheckReplacement(Type type, string table, string key, string first, string expected)
    {
        var vm = FormatterServices.GetUninitializedObject(type);
        bool limit = table == "Limits", extra = table == "ExtraCosts";
        string field = limit ? "limitEntries" : extra ? "extraCostEntries" : "<CostEntries>k__BackingField";
        string create = limit ? "CreateLimitEntries" : "CreateCostEntriesWithCallback";
        string defaults = limit ? (string)type.GetField("Default" + type.Namespace + "s", Static).GetValue(null) : "";
        var rows = extra ? ExtraRows(type) : (IList)type.GetMethod(create, limit ? Static : Instance)
            .Invoke(vm, new object[] { defaults });
        type.GetField(field, Instance).SetValue(vm, rows);
        // No preset controller in this fixture. Simulate an authorized settings application.
        if (!limit && !extra)
            foreach (object row in rows)
                row.GetType().GetField("canEdit", Instance).SetValue(row, new Func<bool>(() => true));
        var apply = type.GetMethod("ApplySerialized" + table + "ToEntries", Instance);
        string other = (string)Read(rows.Cast<object>().First(row => (string)Read(row, "Key") != key), "Key");
        if (extra)
        {
            string ConvertRow(string raw) => type.GetMethod("ConvertChanges", Static).Invoke(null, new object[] { raw }).ToString();
            string legacy = key + "=" + first;
            string migrated = ConvertRow(legacy);
            Check(migrated == "v2|H," + key + ",STORED_GOLD,3" && ConvertRow(migrated) == migrated, "unit migration");
            Check(ConvertRow(key + "=-4" + first.Substring(1)).EndsWith("STORED_GOLD,-4"), "signed discount");
            Check(ConvertRow(key + "=" + expected) == "v2|", "zero adjustment");
            apply.Invoke(vm, new object[] { migrated });
            apply.Invoke(vm, new object[] { ConvertRow(other + "=" + first) });
            var prior = rows.Cast<object>().Single(row => (string)Read(row, "Key") == key);
            Check(Value(prior) == 0, "replaced profile retained an omitted value");
        }
        else
        {
            var write = type.GetMethod("BuildSerialized" + table, Instance);
            string Saved() => ((string)write.Invoke(vm, null)).Split('\n').Single(line => line.StartsWith(key + "=")).Trim();
            apply.Invoke(vm, new object[] { key + "=" + first });
            Check(Saved() == key + "=" + first, type.Name + " initial " + Saved());
            apply.Invoke(vm, new object[] { other + "=" + first });
            string actual = Saved();
            Console.WriteLine(type.Name + " " + table + " after replacement: " + actual);
            Check(actual == key + "=" + expected, type.Name + " retained an omitted value");
        }

        // Check the bound values independently of the writer, including explicit zero.
        int Value(object row) => extra ? (int)Read(((IList)Read(row, "CostCells"))[0], "Amount")
            : (int)Read(row, limit ? "Limit" : "Gold");
        int standard = extra ? 0 : -1;
        string zero = limit ? "0" : extra ? "0" + first.Substring(first.IndexOf(','))
            : first.Split(',').Length == 2 ? "0,0" : "0,0,0,0,0";
        apply.Invoke(vm, new object[] { key + "=" + zero + ";" + other + "=" + first });
        object selected = rows.Cast<object>().Single(row => (string)Read(row, "Key") == key);
        Check(Value(selected) == 0, table + " explicit zero");
        apply.Invoke(vm, new object[] { "" });
        Check(rows.Cast<object>().All(row => Value(row) == standard), table + " empty replacement");
        apply.Invoke(vm, new object[] { key + "=" + (limit ? "9" : first) });
        Check(Value(selected) == (limit ? 9 : extra ? 3 : 7), table + " reapply after reset");
    }

    // The extra cost constructor requests translated goods from Noesis. Populate its
    // data fields only, leaving the production loader, cells and writer intact.
    static IList ExtraRows(Type type)
    {
        var rowType = type.GetNestedType("ExtraCostEntryViewModel");
        var cellType = type.GetNestedType("ExtraCostCellViewModel");
        var rows = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(rowType));
        foreach (string key in new[] { "CHIMP_TYPE_ARCHER", "CHIMP_TYPE_SPEARMAN" })
        {
            object row = FormatterServices.GetUninitializedObject(rowType);
            rowType.GetField("<Key>k__BackingField", Instance).SetValue(row, key);
            var cells = (IList)Activator.CreateInstance(rowType.GetProperty("CostCells").PropertyType);
            foreach (object good in (Array)type.GetField("HumanExtraCostGoods", Static).GetValue(null))
            {
                object cell = FormatterServices.GetUninitializedObject(cellType);
                cellType.GetField("<Good>k__BackingField", Instance).SetValue(cell, good);
                cells.Add(cell);
            }
            rowType.GetField("<CostCells>k__BackingField", Instance).SetValue(row, cells);
            rows.Add(row);
        }
        return rows;
    }

    static void Main(string[] args)
    {
        string[] roots = { Path.Combine(args[0], "APIShared/BepInEx/plugins/APIShared_Serp"),
            Path.Combine(args[1], "BepInEx/plugins/000shcdese"), Path.Combine(args[1], "BepInEx/core"),
            Path.Combine(args[1], "Stronghold Crusader Definitive Edition_Data/Managed") };
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            foreach (var root in roots)
            {
                string file = Path.Combine(root, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        var api = Assembly.LoadFrom(Path.Combine(roots[0], "APIShared.dll"));
        Type Model(string mod) => Assembly.LoadFrom(Path.Combine(args[0], mod, args[2], mod + ".dll"))
            .GetType(mod + "." + mod + "LobbyViewModel", true);
        foreach (bool building in new[] { false, true })
        {
            string kind = building ? "Building" : "Unit";
            string key = building ? "MAPPER_WOODSMAN" : "CHIMP_TYPE_ARCHER";
            CheckReplacement(Model(kind + "Limit"), "Limits", key, "0", "-1");
            var costs = Model(kind + "Costs");
            CheckReplacement(costs, "Costs", key, building ? "3,4,5,6,7" : "7,1", building ? "-1,-1,-1,-1,-1" : "-1,0");
            if (!building)
            {
                string rest = string.Concat(Enumerable.Repeat(",0", ((Array)costs.GetField("HumanExtraCostGoods", Static).GetValue(null)).Length));
                CheckReplacement(costs, "ExtraCosts", key, "3" + rest, "0" + rest);
            }
        }
        foreach (bool building in new[] { false, true })
        {
            string kind = building ? "Building" : "Unit";
            var type = Model(kind + "Limit");
            var vm = FormatterServices.GetUninitializedObject(type);
            var field = type.GetField("limitEntries", Instance);
            field.SetValue(vm, Activator.CreateInstance(typeof(List<>).MakeGenericType(field.FieldType.GetGenericArguments())));
            var property = type.GetProperty("LimitEntries");
            Check(((IList)property.GetValue(vm)).Count == 0, "empty catalog");
            const string ns = "APIShared.Buildings.Variants.";
            var itemType = api.GetType(building ? ns + "BuildingVariant" : "APIShared.Units.UnitCatalogEntry", true);
            var items = Array.CreateInstance(itemType, 2);
            for (int i = 0; i < items.Length; i++)
            {
                string id = i == 0 ? "Test" : "test";
                if (building)
                {
                    var registration = api.GetType(ns + "BuildingVariantRegistration", true);
                    var carrier = Enum.Parse(registration.GetProperty("BuildingType").PropertyType, "STRUCT_HUNTERS_HUT");
                    items.SetValue(New(itemType, New(registration, "test.owner", id, carrier)), i);
                }
                else items.SetValue(New(itemType, "test.owner", id, Convert.ToInt32(Enum.Parse(
                    api.GetType("APIShared.Units.UnitVariantGoodsCost").GetProperty("Good").PropertyType.Assembly
                        .GetType("SHCDESE.Interop.eChimps"), "CHIMP_TYPE_KNIGHT"))), i);
            }
            if (building) api.GetType(ns + "BuildingVariants").GetField("registered", Static).SetValue(null, items);
            else
            {
                Type rt = api.GetType("APIShared.Units.UnitIdentityRuntime");
                rt.GetField("publishedCatalog", Instance).SetValue(rt.GetField("Instance", Static).GetValue(null), items);
            }
            if (building) BuildingCounts(api, type.Assembly, items);
            string Key(int i) => (string)Read(Read(items.GetValue(i), "Order"), "Key");
            string key = Key(0);
            string absent = key + "41";
            string text = key + "=4\n" + absent + "=7";
            type.GetField(building ? "buildingLimits" : "unitLimits", Instance).SetValue(vm, text);
            var rows = (IList)property.GetValue(vm);
            Check(rows.Count == 2 && ((IList)property.GetValue(vm)).Count == 2, "late registrations appear once");
            Check((int)Read(rows[0], "Limit") == 4 && (int)Read(rows[1], "Limit") == -1, "no inheritance");
            string saved = (string)type.GetMethod("BuildSerializedLimits", Instance).Invoke(vm, null);
            Check(saved.Contains(absent + "=7") && saved.Contains(Key(1) + "=-1"), "preserve absent rows");
            type.GetMethod("ApplySerializedLimitsToEntries", Instance).Invoke(vm, new object[] { "" });
            Check((int)Read(rows[0], "Limit") == -1, "reset removes stale limits");
            var costs = Model(kind + "Costs");
            var parse = costs.GetMethod(building ? "ParseHumanCosts" : "ParseSerializedExtraCosts", Static);
            string amounts = building ? "STORED_GOLD:12" : "12" + string.Concat(Enumerable.Repeat(",0",
                ((Array)costs.GetField("HumanExtraCostGoods", Static).GetValue(null)).Length - 1));
            var parsed = (IDictionary)parse.Invoke(null, new object[] { key + "=" + amounts });
            Check(parsed.Contains(key) && !parsed.Contains(Key(1)), "independent cost keys");
            var goods = (IDictionary)(building ? parsed[key] : Read(parsed[key], "Costs"));
            Check(goods.Values.Cast<int>().Sum() == 12, "amount preserved");
            Console.WriteLine("PASS " + kind + " variant settings");
        }
        Probes(api);
    }
}
