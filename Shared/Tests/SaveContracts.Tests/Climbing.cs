using System.Reflection;

internal static partial class Program
{
    static object Load(Dictionary<string, byte[]> entries)
    {
        Type S(string name) => T("APIShared", "Savegames.VersionedSave" + name);
        return New(S("Load"), Enum.Parse(S("LoadStatus"), "Restored"), Enum.Parse(S("LoadSource"), "SaveGame"),
            "fixture.sav", 2, 2, entries, 0, "", null, 17L);
    }

    static object Writer(params string[] keys)
    {
        object[] args = { keys, null, null };
        Require((bool)Call(T("APIShared", "Savegames.VersionedSaveKnownEntries"), "TryCreate", args), "writer keys");
        return New(T("APIShared", "Savegames.VersionedSaveWriter"), args[1], true, false, "fixture.sav");
    }

    static void Climb()
    {
        var type = T("Pathfinding", "UnitCommands.UnitCommandPathRuntime");
        object runtime = Blank(type);
        Set(runtime, "climbingMoveOrders", New(type.GetField("climbingMoveOrders", All).FieldType));
        using var buffer = new MemoryStream();
        using var output = new BinaryWriter(buffer);
        output.Write(1);
        foreach (var value in new[] { 22, 1, 30, 40, 35, 45, 28, 38, 1002, 331 }) output.Write(value);
        output.Write((ushort)4); output.Write((ushort)2); output.Write((byte)1);
        var bytes = buffer.ToArray();
        var anchors = new[] { 50, 51, 0, 0, 0, 0 }.SelectMany(BitConverter.GetBytes).ToArray();
        var records = new Dictionary<string, byte[]> { ["orders"] = bytes, ["assignment"] = anchors };
        Call(runtime, "PrepareClimbingMoveSave", Load(records));
        var staged = Get(runtime, "preparedClimbingMoveLoad");
        Require(staged != null, "valid incoming order rejected");
        Set(runtime, "restoredClimbingMoveLoad", staged);
        var writer = Writer("orders", "assignment");
        Call(runtime, "CaptureClimbingMoveSave", writer);
        var saved = (IDictionary<string, byte[]>)Get(writer, "Written");
        Require(saved["orders"].SequenceEqual(bytes) && saved["assignment"].SequenceEqual(anchors),
            "immediate second save before the first tick lost order or anchor");
        Require(ReferenceEquals(staged, Get(runtime, "restoredClimbingMoveLoad")), "save consumed pending order");
        records["assignment"] = anchors[..^1];
        Call(runtime, "PrepareClimbingMoveSave", Load(records));
        Require(Get(runtime, "preparedClimbingMoveLoad") == null, "partial anchor accepted");
    }
}
