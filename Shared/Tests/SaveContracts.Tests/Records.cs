using System.Reflection;

internal static partial class Program
{
    // Use the Extender's own MessagePack installation and each mod's registered formatter.
    static object RoundTrip(object input)
    {
        Type codec = Assembly.Load("MessagePack").GetType("MessagePack.MessagePackSerializer", true);
        MethodInfo Method(string name, Type first, Type result) => codec.GetMethods()
            .Single(m => m.Name == name && m.IsGenericMethodDefinition && m.GetParameters().Length == 3 &&
                m.GetParameters()[1].ParameterType.Name == "MessagePackSerializerOptions" &&
                m.GetParameters()[2].ParameterType == typeof(CancellationToken) &&
                (first == null ? m.GetParameters()[0].ParameterType.IsGenericParameter : m.GetParameters()[0].ParameterType == first) &&
                (result == null || m.ReturnType == result))
            .MakeGenericMethod(input.GetType());
        byte[] Write(object value) => (byte[])Method("Serialize", null, typeof(byte[]))
            .Invoke(null, new object[] { value, null, CancellationToken.None });
        byte[] bytes = Write(input);
        object copy = Method("Deserialize", typeof(ReadOnlyMemory<byte>), null)
            .Invoke(null, new object[] { new ReadOnlyMemory<byte>(bytes), null, CancellationToken.None });
        Require(Write(copy).SequenceEqual(bytes), "immediate second save changed bytes");
        return copy;
    }

    static object Single(string state, string field, Action<object> configure)
    {
        object value = New(T("ExtraFeatures", state));
        var rowType = value.GetType().GetField(field, All).FieldType.GetElementType();
        var rows = Array.CreateInstance(rowType, 1);
        var row = New(rowType);
        configure(row);
        rows.SetValue(row, 0);
        Set(value, field, rows);
        return ((Array)Get(RoundTrip(value), field)).GetValue(0);
    }
    static void Defense()
    {
        var row = Single("AIDefenseRebuildSaveState", "Targets", x =>
        {
            Set(x, "PlayerId", 2); Set(x, "TileX", 30); Set(x, "TileY", 40);
            Set(x, "Family", (byte)1); Set(x, "Flags", (byte)3);
            Set(x, "DestroyedTick", 100); Set(x, "DelayStartTick", 107);
        });
        Require((int)Get(row, "PlayerId") == 2 && (int)Get(row, "DestroyedTick") == 100 &&
            (int)Get(row, "DelayStartTick") == 107, "defense delay lost");
    }
    static void Plague()
    {
        var row = Single("PlagueFlagDiseaseSaveState", "Projectiles", x =>
        {
            Set(x, "SlotId", 15); Set(x, "GlobalId", 2001u);
        });
        Require((int)Get(row, "SlotId") == 15 && (uint)Get(row, "GlobalId") == 2001u, "projectile identity lost");
    }
    static void Gates()
    {
        var state = New(T("ExtraFeatures", "GatehouseAutomationSaveState"));
        Set(state, "Version", 2);
        Set(state, "ManualOnlyGateGlobalIds", new[] { 41, 52 });
        Set(state, "ManualOnlyGateLocators", Array.CreateInstance(T("ExtraFeatures", "GatehouseMapLocator"), 0));
        var copy = RoundTrip(state);
        Require(((int[])Get(copy, "ManualOnlyGateGlobalIds")).SequenceEqual(new[] { 41, 52 }) &&
            ((Array)Get(copy, "ManualOnlyGateLocators")).Length == 0, "gate IDs mixed with map locators");
    }
    static void LegacyHealth()
    {
        var state = T("ExtraFeatures", "LordHealthSaveState");
        // Legacy array of version, player, global identity and unmodified maximum.
        var record = Call(state, "Decode", new byte[] { 0x94, 1, 2, 55, 100 });
        var row = ((Array)Get(record, "Records")).GetValue(0);
        Require((int)Get(row, "PlayerId") == 2 && (uint)Get(row, "GlobalId") == 55 &&
            (uint)Get(row, "VanillaMaximum") == 100, "legacy health basis lost");
    }
    static void Events()
    {
        var state = New(T("RandomEvents", "RandomEventsSaveState"));
        Set(state, "PrngState0", 111UL); Set(state, "PrngState1", 222UL);
        Set(state, "NextDueAbsoluteMonth", 101);
        var next = RoundTrip(state);
        Require((ulong)Get(next, "PrngState0") == 111UL && (ulong)Get(next, "PrngState1") == 222UL &&
            (int)Get(next, "NextDueAbsoluteMonth") == 101, "event sequence changed");
    }
    static void Troops()
    {
        var state = T("StartConditions", "AIStartTroopIsolationSaveState");
        Require(Call(state, "EncodeForSave", false, null) == null, "start troops leaked to a map");
        var data = (byte[])Call(state, "EncodeForSave", true, null);
        Require(data.Length > 0 && ((Array)Get(Call(state, "Decode", data), "Records")).Length == 0,
            "empty state cannot replace old protection");
    }
}
