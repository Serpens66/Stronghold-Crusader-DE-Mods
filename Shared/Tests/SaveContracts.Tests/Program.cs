using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

// Exercise the shipped codecs in isolation. No game startup, native calls or plugin initialization.
internal static partial class Program
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly Dictionary<string, Assembly> Modules = new();
    static int failures;

    static int Main(string[] args)
    {
        if (args.Length != 2) throw new ArgumentException("Expected workspace and game directory.");
        string root = Path.GetFullPath(args[0]), game = Path.GetFullPath(args[1]);
        var folders = new[] { "BepInEx/plugins/000shcdese", "BepInEx/core",
            "Stronghold Crusader Definitive Edition_Data/Managed" };
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            foreach (string folder in folders)
            {
                string file = Path.Combine(game, folder, name.Name + ".dll");
                if (File.Exists(file) && name.Name != "mscorlib") return context.LoadFromAssemblyPath(file);
            }
            return null;
        };
        foreach (string name in new[] { "APIShared", "BugfixesAndQoL", "Pathfinding", "Spectator", "ExtraFeatures", "ImprovedHunters", "StartConditions", "RandomEvents", "BuildingCosts" })
        {
            string dir = Path.Combine(root, name, "BepInEx", "plugins", name + "_Serp");
            if (name == "APIShared") Assembly.LoadFrom(Path.Combine(dir, "APIShared.Content.dll"));
            Modules[name] = Assembly.LoadFrom(Path.Combine(dir, name + ".dll"));
        }
        Test("Pathfinding climbing orders", Climb);
        Test("Custom and coop trail origins", () => Origin(T("BugfixesAndQoL", "TrailCustomizationLaunchOriginApi"), "TrailCustomizationOriginSaveData"));
        Test("ExtendedData legacy trail origin", () => Origin(Modules["APIShared"].GetType("ExtendedData.ExtendedDataLaunchOriginApi", true), "LaunchOriginSaveData"));
        Test("Map editor scope and immutable payload", MapSettings);
        Test("Hunter prey identity and empty load", Hunter);
        Test("Building state replacement", BuildingState);
        Test("Tannery slot identity", Tanner);
        Test("Construction payment ledger", Payments);
        Test("BuildingCosts reuses registered payment history", PaymentOwner);
        Test("Health empty replacement", Health);
        Test("Wildlife herd generation", Herd);
        Test("Fast movement paused load", FastMovement);
        Test("Lord record version", LordVersion);
        Test("AI Engage", Engage);
        Test("AI defense destroyed target and delay", Defense);
        Test("Plague projectile identity", Plague);
        Test("Manual gate ownership", Gates);
        Test("Legacy lord health basis", LegacyHealth);
        Test("Random event schedule and generator", Events);
        Test("Empty start troops replace old protection", Troops);
        Test("Wall deposits", Deposits);
        Test("Crenel map identity", Crenels);
        Test("Spectator view", Spectator);
        foreach (var name in new[] { "BugfixesAndQoL", "Pathfinding" })
            Test(name + " session isolation", () => Session(name));
        return failures == 0 ? 0 : 1;
    }

    static void Test(string name, Action run)
    {
        try { run(); Console.WriteLine("PASS " + name); }
        catch (Exception error) { failures++; Console.Error.WriteLine("FAIL " + name + " " + error.GetBaseException()); }
    }
    static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidDataException(detail);
    }
    static void Reject(Action run)
    {
        try { run(); }
        catch (Exception e) when (e.GetBaseException() is InvalidDataException) { return; }
        throw new Exception("Corrupt input accepted.");
    }
    static Type T(string module, string path) => Modules[module].GetType(module + "." + path, true);
    static object Blank(Type type) => RuntimeHelpers.GetUninitializedObject(type);
    static object New(Type type, params object[] args) =>
        Activator.CreateInstance(type, All, null, args, null);
    static object Call(object obj, string method, params object[] args) =>
        (obj as Type ?? obj.GetType()).GetMethods(All)
            .Single(m => m.Name == method && m.GetParameters().Length == args.Length)
            .Invoke(obj is Type ? null : obj, args);
    static object Get(object obj, string name) =>
        obj.GetType().GetField(name, All)?.GetValue(obj) ?? obj.GetType().GetProperty(name, All)?.GetValue(obj);
    static void Set(object obj, string name, object value)
    {
        if (obj.GetType().GetField(name, All) is FieldInfo f) f.SetValue(obj, value);
        else obj.GetType().GetProperty(name, All).SetValue(obj, value);
    }

    delegate object TargetReader(ReadOnlySpan<byte> bytes, int tick);
    delegate bool RecordValidator(ReadOnlySpan<byte> bytes);
    static void Engage()
    {
        var read = T("BugfixesAndQoL", "AiEngagePhaseSixFixRuntime").GetMethod("ReadTargets", All).CreateDelegate<TargetReader>();
        Require(((Array)read([], 10)).Cast<object>().All(x => x == null), "empty ledger restored a target");
        Reject(() => read(new byte[31], 10));
        Reject(() => read(new byte[32], 10));
        // Expired entries must be discarded before any native lookup.
        byte[] expired = new[] { 1, 2, 3, 4, 1, 7, 9, 1 }.SelectMany(BitConverter.GetBytes).ToArray();
        Require(((Array)read(expired, 1000000)).Cast<object>().All(x => x == null), "expired target revived");
    }
    static void Deposits()
    {
        var runtime = T("BugfixesAndQoL", "WallDeposits.DepositRestorationRuntime");
        var valid = runtime.GetMethod("ValidRecord", All).CreateDelegate<RecordValidator>();
        byte[] record = (byte[])Call(runtime, "NewRecord", 400);
        Require(BitConverter.ToInt32(record) == 400 && valid(record) && !valid(record.AsSpan(1)), "deposit map size");
        record[^1] = 255;
        Require(!valid(record), "invalid deposit bits");
    }
    static void Crenels()
    {
        var type = T("BugfixesAndQoL", "Crenels.CrenelSaveRecord");
        var cells = Array.CreateInstance(T("BugfixesAndQoL", "Crenels.CrenelCell"), 0);
        object rows = Call(type, "Capture", 400, cells);
        Require(((IList)Call(type, "Validate", rows, 400, null)).Count == 0, "empty wall");
        Reject(() => Call(type, "Validate", rows, 200, null));
        Reject(() => Call(type, "Validate", new[] { new[] { 1, 400 }, new[] { -1 } }, 400, null));
    }
    static void Spectator()
    {
        var marker = T("Spectator", "SpectatorSaveMarker");
        foreach (int view in new[] { 0, 1, 8 })
        {
            byte[] data = (byte[])Call(marker, "Encode", view);
            object[] args = { data, 0 };
            Require((bool)Call(marker, "TryDecode", args) && (int)args[1] == view, "round trip");
            data[^1] = 9;
            Require(!(bool)Call(marker, "TryDecode", args), "invalid view");
        }
    }
    static void Session(string name)
    {
        var type = T(name, "SessionSaveRecordSlot`1").MakeGenericType(typeof(string));
        var ctor = type.GetConstructors(All).Single(c => !c.IsStatic);
        string current = "first";
        object slot = New(type, Blank(ctor.GetParameters()[0].ParameterType), "fixture",
            (Func<string>)(() => current), (Func<string, byte[]>)System.Text.Encoding.UTF8.GetBytes,
            (Func<byte[], string>)System.Text.Encoding.UTF8.GetString);
        var context = Blank(type.GetMethod("Save", All).GetParameters()[0].ParameterType);
        Set(context, "IsSaveFile", true);
        object bytes = Call(slot, "Save", context);
        Call(slot, "Load", bytes, null);
        Require((string)Get(slot, "pending") == current, "lost pending state");
        Call(slot, "Clear");
        Require(Get(slot, "pending") == null, "previous session leaked");
        current = null;
        Require(((byte[])Call(slot, "Save", context)).SequenceEqual(new byte[] { 0xc0 }), "empty record retained previous state");
    }
}
