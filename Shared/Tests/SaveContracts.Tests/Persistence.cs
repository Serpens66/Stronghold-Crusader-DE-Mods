using System.Collections;

internal static partial class Program
{
    static Type Building(string name) => T("APIShared", "Buildings." + name);
    static object BuildingId(uint serial)
    {
        var kind = Enum.Parse(Building("ConstructionObjectKind"), "Building");
        return New(Building("ConstructionObjectIdentity"), kind, 5, serial);
    }

    static void AddPayment(object ledger)
    {
        var parameter = ledger.GetType().GetMethod("Add", All).GetParameters()[2].ParameterType;
        var goods = parameter.GetGenericArguments()[0];
        var paid = (IDictionary)New(typeof(Dictionary<,>).MakeGenericType(goods, typeof(int)));
        paid[Enum.Parse(goods, "STORED_WOOD_PLANKS")] = 7;
        Call(ledger, "Add", BuildingId(10), 1, paid);
        paid.Clear();
    }

    static void Payments()
    {
        var type = Building("HumanConstructionLedger");
        var ledger = New(type);
        AddPayment(ledger);
        var chunks = (IReadOnlyList<byte[]>)Call(ledger, "Encode", (object)null);
        var restored = New(type);
        Call(restored, "Restore", chunks);
        Require((bool)Call(restored, "Contains", BuildingId(10)) &&
            !(bool)Call(restored, "Contains", BuildingId(11)), "payment followed reused building slot");
        var saved = (IReadOnlyList<byte[]>)Call(restored, "Encode", (object)null);
        Require(saved.Single().SequenceEqual(chunks.Single()), "repeated save changed payment");
        Call(restored, "Retire", BuildingId(10));
        Require((int)Get(restored, "Count") == 0, "retired payment survived");
    }

    static void PaymentOwner()
    {
        var owner = Blank(T("BuildingCosts", "BuildingCostsRuntime"));
        var registration = New(Building("HumanConstructionCostRegistration"), "BuildingCosts_Serp", "HumanBuildCosts", 0);
        Set(owner, "humanCosts", registration);
        AddPayment(Get(registration, "InitialLedger"));
        Call(owner, "EnsureHumanRegistration");
        Require(ReferenceEquals(registration, Get(owner, "humanCosts")) &&
            (int)Get(Get(registration, "InitialLedger"), "Count") == 1, "configuration refresh replaced payment history");
    }

    static void Health()
    {
        var state = T("APIShared", "Health.HealthSaveState");
        var empty = (byte[])Call(New(state), "Encode");
        var restored = Call(state, "Decode", empty);
        Require(empty.Length > 0 && ((byte[])Call(restored, "Encode")).SequenceEqual(empty), "empty health archive");
        try { Call(state, "Decode", empty.Concat(new byte[] { 1 }).ToArray()); }
        catch (System.Reflection.TargetInvocationException e) when (e.InnerException is InvalidOperationException) { return; }
        throw new Exception("Health archive with trailing bytes accepted.");
    }

    static void Herd()
    {
        var type = T("ImprovedHunters", "WildlifeOriginTable");
        var origin = New(T("ImprovedHunters", "WildlifeOrigin"));
        Set(origin, "Herd", 3); Set(origin, "HerdSerial", 10); Set(origin, "Respawns", true);
        Set(origin, "X", (short)55); Set(origin, "Y", (short)66); Set(origin, "ExtinctSinceTick", 12);
        var table = New(type);
        Require((bool)Call(table, "TryAdd", origin), "cannot create herd");
        var bytes = (byte[])Call(table, "Encode");
        var restored = New(type);
        Require((bool)Call(restored, "TryRestore", bytes, true), "cannot load herd");
        Require(!(bool)Call(restored, "TryFind", 3, 11, null), "deadline applied to another generation");
        Require(((byte[])Call(restored, "Encode")).SequenceEqual(bytes), "origin changed");
    }

    static void FastMovement()
    {
        object host = Blank(T("Pathfinding", "Engine.FriendlyMoatTraversalProvider"));
        byte[] bytes = (byte[])Call(New(T("Pathfinding", "Engine.FastCommandQueue")), "Save");
        Set(host, "fastLoadReady", true);
        Set(host, "fastLoadedCommands", bytes);
        byte[] again = (byte[])Call(host, "CaptureFastSave");
        Require(again.SequenceEqual(bytes) && !ReferenceEquals(again, bytes), "paused queue reused a mutable archive");
    }

    static void LordVersion()
    {
        var type = Modules["APIShared"].GetType("ExtendedData.LordDataSyncCoordinator", true);
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes("""{"version":99,"snapshot":null,"lordPackageManifest":null}""");
        Reject(() => Call(type, "ParseSavedLordData", bytes, null, null));
    }
}
