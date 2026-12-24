using System.Reflection;

internal static partial class Program
{
    static void Origin(Type api, string record)
    {
        var row = New(api.GetNestedType(record, All));
        Set(row, "Version", 1);
        Set(row, "Origin", 1);
        Set(row, "TrailId", 90);
        Set(row, "MissionId", 1);
        Require((bool)Call(api, "IsValid", row), "legacy custom trail rejected");
        Set(row, "Origin", 2);
        Require(!(bool)Call(api, "IsValid", row), "coop accepted stale custom trail");
        Set(row, "TrailId", 3);
        Set(row, "MissionId", 10);
        Require((bool)Call(api, "IsValid", row), "last coop mission rejected");
        Set(row, "MissionId", 11);
        Require(!(bool)Call(api, "IsValid", row), "invalid coop mission");
    }

    static void MapSettings()
    {
        var type = Modules["APIShared"].GetType("ExtendedData.MapModSettingsCoordinator", true);
        object owner = Blank(type);
        var activation = type.GetField("activation", All).FieldType;
        Set(owner, "activation", New(activation, true, true, true, true, true, true, false));
        Set(owner, "pendingMapSaveDecision", true);
        Set(owner, "pendingMapSaveIncludesSettings", true);
        Set(owner, "pendingMapSavePayload", new byte[] { 1, 2, 3 });
        object context = Blank(type.GetMethod("SaveMapSettings", All).GetParameters()[0].ParameterType);
        Set(context, "IsMapEditorSave", true);
        Set(context, "FilePath", "test.map");
        byte[] Capture() => (byte[])Call(owner, "SaveMapSettings", context);
        Capture()[0] = 9;
        Require(Capture()[0] == 1, "caller overwrote saved settings");
        Set(context, "IsSaveFile", true);
        Require(Capture() == null, "map payload leaked into savegame");
        Set(context, "IsSaveFile", false);
        Set(owner, "pendingMapSaveIncludesSettings", false);
        Require(Capture() == null, "excluded settings were saved");
    }

    static void Hunter()
    {
        // Only the private table allocated in this test process is touched.
        Type sites = T("APIShared", "Wildlife.HunterNativeSites");
        Type runtime = T("APIShared", "Wildlife.HuntablePreyRuntime");
        Call(sites, "ClearTable");
        Call(sites, "SetButchered", 2, 41u, 57u, 1);
        Call(sites, "SetButchered", 3, 42u, 58u, 2);
        byte[] Capture() => (byte[])Call(runtime, "EncodeButcheredHistory",
            (Func<int, uint, uint, bool>)((id, hunter, corpse) => id == 2 && hunter == 41 && corpse == 57));
        byte[] data = Capture();
        Require(BitConverter.ToInt32(data) == 1, "stale hunter retained");
        Call(runtime, "OnButcheredLoaded", Load(new() { ["butchered"] = data }));
        Require(Capture().SequenceEqual(data), "lost hunter history");
        Call(runtime, "OnButcheredLoaded", Load(new()));
        Require(BitConverter.ToInt32(Capture()) == 0, "missing record left previous yield");
    }

    static void BuildingState()
    {
        var memory = New(T("APIShared", "Buildings.BuildingStateMemory"), new byte[] { 3, 1 });
        var empty = (byte[])Call(memory, "Encode");
        Call(memory, "Set", 5, 200u, 0, (byte)2);
        var before = (byte[])Call(memory, "Encode");
        Require(!before.SequenceEqual(empty), "building change was omitted");
        Require((bool)Call(memory, "TryRestore", empty) && ((byte[])Call(memory, "Encode")).SequenceEqual(empty),
            "old building state survived replacement");
    }

    static void Tanner()
    {
        var memory = New(T("APIShared", "Buildings.BuildingStateMemory"), new byte[] { 3, 1 });
        var table = Blank(T("APIShared", "Buildings.BuildingStateTable"));
        Set(table, "<Memory>k__BackingField", memory);
        var tanner = New(T("ImprovedHunters", "TannerMeatState"), table, true);
        Call(memory, "Set", 5, 200u, 0, (byte)2);
        Call(memory, "Set", 5, 200u, 1, (byte)1);
        var before = (byte[])Call(memory, "Encode");
        Call(memory, "Set", 5, 201u, 0, (byte)3);
        Require((bool)Call(memory, "TryRestore", before), "valid building record rejected");
        Require((int)Call(tanner, "GetMeatRuns", 5, 200u) == 2 &&
            (int)Call(tanner, "GetMeatRuns", 5, 201u) == 0, "tanner slot reuse");
        Require(((byte[])Call(memory, "Encode")).SequenceEqual(before), "lost trip marker");
    }
}
