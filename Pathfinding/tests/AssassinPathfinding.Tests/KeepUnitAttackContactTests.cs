using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

// ANG-02/GRP-01 for a stationary unit on a Keep roof: the member rule's own contacts must be the attack slots
// DBC60 (FBCB9319, 0xDBC60) emits in its first pass for a single unit of the target's component: 8-neighbour
// flood from the target to depth ten, Keep rule for Keep types 0x29..0x2C (leave the Keep only into a Keepdoor,
// type 0x49), Chebyshev distance two and a height difference below 32 with C07C0's roof height on tiles with
// flag 0x10000000. The oracle below transcribes that native loop; the production method and the production
// C07C0 switch are compiled from source. Plausible regression: a flood that ignores the Keep rule, a missing
// roof height, or contacts outside the flood.
internal static partial class Program
{
    private static void TestKeepUnitAttackContacts(string[] args)
    {
        string root = Path.GetFullPath(args[0]);
        var attack = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
            "Pathfinding/src/UnitCommands/Attack/ManualUnitAttackApproach.cs")));
        string[] methodNames = { "CaptureKeepUnitAttackPositions", "GetUnitAttackFloodHeight" };
        string[] constantNames = { "UnitAttackContactRadius", "UnitAttackContactHeightLimit", "FirstFloodRestrictedKeepType", "UnitAttackFloodDepth" };
        var attackMembers = attack.GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>().Where(m =>
            m is MethodDeclarationSyntax method && methodNames.Contains(method.Identifier.Text) ||
            m is FieldDeclarationSyntax field && field.Declaration.Variables.Any(v => constantNames.Contains(v.Identifier.Text))).ToArray();
        Check(attackMembers.Length == methodNames.Length + constantNames.Length, "Keep contact members found in ManualUnitAttackApproach.cs");
        var planner = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
            "Pathfinding/src/UnitCommands/Movement/WeightedMoatRoutePlanner.cs")));
        string height = planner.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "GetNativeStructureHeight").ToFullString();
        string fixture = """
using System;
namespace Pathfinding.UnitCommands {
struct TileVector { public ushort X, Y; }
sealed class GameTileManagerAPI {
 internal static readonly GameTileManagerAPI Instance = new GameTileManagerAPI();
 internal int GetTileId(int x, int y) => (uint)x < 800 && (uint)y < 800 ? y * 800 + x + 1 : -1;
 internal TileVector GetTileVectorFromId(int tile) => new TileVector { X = (ushort)((tile - 1) % 800), Y = (ushort)((tile - 1) / 800) };
}
unsafe sealed class WeightedMoatRoutePlanner {
 internal const uint DynamicStructureHeightTileFlag = 0x10000000;
 internal ushort* BuildingLayer; internal ushort[] Types;
 internal ushort GetNativeBuildingType(int tileId) => BuildingLayer[tileId] == 0 ? (ushort)0 : Types[BuildingLayer[tileId]];
 HEIGHT
}
public unsafe sealed partial class UnitCommandPathRuntime {
 private const int MapWidth = 800;
 internal ushort* nativeBuildingLayer, pathRegionGrid; internal uint* tileFlags; internal byte* nativeHeightLayer;
 internal WeightedMoatRoutePlanner weightedMoatRoutePlanner;
 internal bool IsValidTileId(int tile) => tile > 0 && tile <= 640000;
 internal bool IsCompletedMoatTile(int tile) => false;
 internal bool IsWalkableBuildingApproachEndpoint(int tile) => true;
 public int[] Capture(int target, int region, out int adjacent) {
  Span<int> contacts = stackalloc int[24];
  int count = CaptureKeepUnitAttackPositions(target, region, contacts, false, out adjacent);
  return contacts.Slice(0, count).ToArray();
 }
 MEMBERS
} }
""".Replace("HEIGHT", height).Replace("MEMBERS", string.Join("\n", attackMembers.Select(m => m.ToFullString())));
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("KeepUnitAttackContacts", new[] { CSharpSyntaxTree.ParseText(fixture) }, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Check(emitted.Success, "Keep contact production methods compile against fixture: " +
            string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        Type runtimeType = Assembly.Load(stream.ToArray()).GetType("Pathfinding.UnitCommands.UnitCommandPathRuntime");
        RunKeepContactCases(runtimeType);
    }

    private const int KeepGridTiles = 640001;
    private const ushort KeepTwo = 0x29, KeepFour = 0x2B, KeepOne = 0x28, KeepDoor = 0x49;

    private static unsafe void RunKeepContactCases(Type runtimeType)
    {
        ushort* buildings = (ushort*)System.Runtime.InteropServices.NativeMemory.AllocZeroed(KeepGridTiles, sizeof(ushort));
        ushort* regions = (ushort*)System.Runtime.InteropServices.NativeMemory.AllocZeroed(KeepGridTiles, sizeof(ushort));
        uint* flags = (uint*)System.Runtime.InteropServices.NativeMemory.AllocZeroed(KeepGridTiles, sizeof(uint));
        byte* heights = (byte*)System.Runtime.InteropServices.NativeMemory.AllocZeroed(KeepGridTiles, 1);
        try
        {
            object runtime = Activator.CreateInstance(runtimeType, nonPublic: true);
            object planner = Activator.CreateInstance(runtimeType.Assembly.GetType("Pathfinding.UnitCommands.WeightedMoatRoutePlanner"), nonPublic: true);
            var types = new ushort[8];
            void SetPointer(object target, string name, void* value) => target.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(target, Pointer.Box(value, target.GetType()
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).FieldType));
            SetPointer(runtime, "nativeBuildingLayer", buildings);
            SetPointer(runtime, "pathRegionGrid", regions);
            SetPointer(runtime, "tileFlags", flags);
            SetPointer(runtime, "nativeHeightLayer", heights);
            SetPointer(planner, "BuildingLayer", buildings);
            planner.GetType().GetField("Types", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(planner, types);
            runtimeType.GetField("weightedMoatRoutePlanner", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(runtime, planner);
            MethodInfo capture = runtimeType.GetMethod("Capture");
            static int Tile(int x, int y) => y * 800 + x + 1;

            void Reset()
            {
                new Span<ushort>(buildings, KeepGridTiles).Clear();
                new Span<uint>(flags, KeepGridTiles).Clear();
                // One component of plain ground at height 8 around (100,100), another one beyond x >= 120.
                for (int y = 80; y <= 125; y++)
                for (int x = 80; x <= 125; x++) { regions[Tile(x, y)] = (ushort)(x >= 120 ? 2 : 1); heights[Tile(x, y)] = 8; }
            }
            // A 7x7 Keep at (100..106, 100..106) with building ID 1 and a Keepdoor (ID 2) below its middle.
            void PlaceKeep(ushort type)
            {
                types[1] = type; types[2] = KeepDoor;
                for (int y = 100; y <= 106; y++)
                for (int x = 100; x <= 106; x++) { buildings[Tile(x, y)] = 1; flags[Tile(x, y)] = 0x10000000; }
                for (int x = 102; x <= 104; x++) buildings[Tile(x, 107)] = 2;
            }
            int StructureHeight(int tile) => (int)planner.GetType().GetMethod("GetNativeStructureHeight",
                BindingFlags.Instance | BindingFlags.NonPublic).Invoke(planner, new object[] { tile });
            int Height(int tile) => heights[tile] + ((flags[tile] & 0x10000000) != 0 ? StructureHeight(tile) : 0);

            // Transcription of DBC60's flood and first pass (region level: the target's component admits a tile).
            HashSet<int> Oracle(int targetX, int targetY)
            {
                int target = Tile(targetX, targetY), keep = buildings[target];
                bool keepRule = keep != 0 && types[keep] >= 0x29 && types[keep] <= 0x2C;
                var distance = new Dictionary<int, int> { [target] = 1 };
                var queue = new List<(int Tile, int X, int Y)> { (target, targetX, targetY) };
                for (int head = 0; head < queue.Count; head++)
                {
                    var (current, cx, cy) = queue[head];
                    if (distance[current] > 10) break;
                    foreach (var (dx, dy) in Directions)
                    {
                        int next = Tile(cx + dx, cy + dy);
                        if (distance.ContainsKey(next)) continue;
                        if (keepRule && buildings[current] == keep && buildings[next] != keep &&
                            (buildings[next] == 0 || types[buildings[next]] != 0x49)) continue;
                        if (regions[next] != regions[target]) continue;
                        distance[next] = distance[current] + 1;
                        queue.Add((next, cx + dx, cy + dy));
                    }
                }
                return queue.Where(q => Math.Max(Math.Abs(q.X - targetX), Math.Abs(q.Y - targetY)) == 2 &&
                    Math.Abs(Height(q.Tile) - Height(target)) < 0x20).Select(q => q.Tile).ToHashSet();
            }

            HashSet<int> FirstPass(int x, int y, out int[] all, out int adjacent)
            {
                var parameters = new object[] { Tile(x, y), (int)regions[Tile(x, y)], 0 };
                all = (int[])capture.Invoke(runtime, parameters);
                adjacent = (int)parameters[2];
                return all.Take(all.Length - adjacent).ToHashSet();
            }

            void Agree(string name, int x, int y)
            {
                var production = FirstPass(x, y, out int[] all, out int adjacent);
                var expected = Oracle(x, y);
                Check(production.SetEquals(expected), name + ": first-pass contacts equal DBC60 (" + production.Count + "/" + expected.Count + ")");
                Check(all.Distinct().Count() == all.Length && all.All(t => t != Tile(x, y)), name + ": distinct contacts without the target");
            }

            // KEEP_TWO (roof +92): every roof tile two steps away, no ground tile (height), also at the edge.
            Reset(); PlaceKeep(KeepTwo);
            Agree("Keep 2 centre", 103, 103);
            Check(FirstPass(103, 103, out _, out _).Count == 16, "Keep 2 centre: 16 roof contacts");
            Agree("Keep 2 corner", 100, 100);
            Check(FirstPass(100, 100, out _, out _).All(t => buildings[t] == 1), "Keep 2 corner: only roof contacts");

            // KEEP_FOUR (no C07C0 roof height): ground at roof height is only reachable through the Keepdoor.
            Reset(); PlaceKeep(KeepFour);
            Agree("Keep 4 bottom edge", 103, 106);
            var bottom = FirstPass(103, 106, out _, out _);
            Check(bottom.Contains(Tile(103, 108)), "Keep 4: ground below the Keepdoor is a contact");
            // Seven steps to the Keepdoor plus the way round exceed DBC60's depth of ten.
            Agree("Keep 4 upper left edge", 100, 101);
            Check(!FirstPass(100, 101, out _, out _).Contains(Tile(98, 101)), "Keep 4: ground beside the Keep wall is not a contact (Keep rule)");

            // KEEP_ONE (0x28, roof +64): no Keep rule, but the roof height still excludes the ground.
            Reset(); PlaceKeep(KeepOne);
            Agree("Keep 1 left edge", 100, 103);
            Check(FirstPass(100, 103, out _, out _).All(t => buildings[t] == 1), "Keep 1: only roof contacts");

            // Another component never yields a contact, even at roof height (Keep 4 beside region 2).
            Reset(); PlaceKeep(KeepFour);
            for (int y = 80; y <= 125; y++) for (int x = 80; x <= 125; x++) if (x >= 108) regions[Tile(x, y)] = 2;
            Agree("Keep 4 beside another component", 106, 103);
        }
        finally
        {
            System.Runtime.InteropServices.NativeMemory.Free(buildings);
            System.Runtime.InteropServices.NativeMemory.Free(regions);
            System.Runtime.InteropServices.NativeMemory.Free(flags);
            System.Runtime.InteropServices.NativeMemory.Free(heights);
        }
    }
}
