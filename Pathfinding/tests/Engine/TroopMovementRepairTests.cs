using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class TroopMovementRepairTests
{
    internal static void Run(string root)
    {
        string source = File.ReadAllText(Path.Combine(root, "Pathfinding/src/TroopMovement/TroopMovementFixRuntime.cs"));
        var declarations = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes();
        string[] methods = { "CaptureRepair", "PrepareRepair", "CommitRepair", "MatchesLiveTribe", "PublishSynchronization", "CaptureLivePaceMembers" };
        var production = declarations.OfType<MethodDeclarationSyntax>()
            .Where(method => methods.Contains(method.Identifier.Text)).Select(method => method.ToFullString())
            .Concat(declarations.OfType<FieldDeclarationSyntax>().Where(field =>
                field.Declaration.Variables.Any(variable => variable.Identifier.Text is "RepairEntryBytes" or "RepairRecordBytes" or "RepairMemberBytes"))
                .Select(field => field.ToFullString()))
            .Append(declarations.OfType<StructDeclarationSyntax>().Single(type => type.Identifier.Text == "TribeSynchronization").ToFullString());

        var saveTypes = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Pathfinding/src/Core/Common/FeatureSaveStates.cs")))
            .GetRoot().DescendantNodes();
        string fixture = """
using System;
using System.Collections.Generic;
using System.IO;

SAVE_TYPES

public static unsafe class TroopRepairFixture
{
    private enum SynchronizedMovementCadence : byte { Walking, Running, Native }
    private enum AliveState { None, IsAlive }
    private struct GameTribe { internal uint r_GlobalId; internal ushort r_PlayerIdOwner; internal AliveState r_AliveState; }
    private static class GamePlayerManagerAPI { internal const int MAX_PLAYERS = 8; }
    private sealed class SynchronizedMovementCadencePatch
    {
        internal const int MaximumTrackedTribeId = 4500;
        internal bool HasFlatMarchPace => true;
        internal readonly Dictionary<int, ushort> Entries = new();
        internal readonly Dictionary<int, TroopMarchPaceMember> Members = new();
        internal void ClearAllSynchronization() { Entries.Clear(); Members.Clear(); }
        internal void SetSynchronization(int slot, SynchronizedMovementCadence mode, ushort bonus) => Entries.Add(slot, bonus);
        internal void SetUnitPace(uint tribeGlobal, TroopMarchPaceMember member) => Members.Add(member.UnitId, member);
    }

    private sealed class Runtime
    {
        private readonly GameTribe* live;
        private Dictionary<int, TribeSynchronization> synchronizationByTribeId = new();
        private readonly SynchronizedMovementCadencePatch cadencePatch = new();
        private bool IsFeatureEnabled => true;
        private Runtime(GameTribe* live) { this.live = live; }
        private static GameTribe* current;
        private static bool TryGetTribe(int slot, out GameTribe* tribe)
        {
            tribe = slot is 1 or 2 ? current + slot : null;
            return tribe != null;
        }
        private bool MatchesLivePaceMember(int tribeId, TroopMarchPaceMember member) =>
            tribeId == 2 && member.GlobalId == (member.UnitId == 18 ? member18Identity : 42);
        private uint member18Identity = 42;
        PRODUCTION_MEMBERS

        internal static void Run(GameTribe* nativeTribes)
        {
            current = nativeTribes;
            var host = new Runtime(nativeTribes);
            var client = new Runtime(nativeTribes);
            host.live[1] = new GameTribe { r_GlobalId = 71, r_PlayerIdOwner = 2, r_AliveState = AliveState.IsAlive };
            host.live[2] = new GameTribe { r_GlobalId = 72, r_PlayerIdOwner = 2, r_AliveState = AliveState.IsAlive };
            host.synchronizationByTribeId.Add(2, new TribeSynchronization(72, 2, SynchronizedMovementCadence.Native, 0, 10, 11, new[] { new TroopMarchPaceMember(18, 42, 3, 2, 0), new TroopMarchPaceMember(19, 42, 4, 1, 1, 12) }));
            host.synchronizationByTribeId.Add(1, new TribeSynchronization(71, 2, SynchronizedMovementCadence.Running, 5, 6, 7, null));
            byte[] hostBytes = host.CaptureRepair();
            Check(hostBytes.Length == sizeof(ushort) + 2 * RepairEntryBytes + 2 * RepairMemberBytes, "canonical record size");
            var fullCandidate = client.PrepareRepair(hostBytes);
            Check(fullCandidate[2].Cadence == SynchronizedMovementCadence.Native && fullCandidate[2].Members.Length == 2,
                "speed-only synchronization retains its native cadence");
            client.CommitRepair(fullCandidate);
            Check(client.cadencePatch.Members[18].Delay == 3 && client.cadencePatch.Members[19].Delay == 4 && client.cadencePatch.Members[19].OrderGroup == 12 &&
                client.cadencePatch.Entries[1] == 5, "repaired partial march publishes only the recorded member limits");
            client.member18Identity++;
            client.CommitRepair(fullCandidate);
            Check(!client.cadencePatch.Members.ContainsKey(18) && client.cadencePatch.Members[19].Delay == 4,
                "a reused unit slot in the same tribe cannot inherit the prior order");
            // Slot 2 was repaired to a different object before validating the host data.
            client.live[2].r_GlobalId = 82;
            client.synchronizationByTribeId.Clear();
            client.cadencePatch.Entries[2] = 99;
            var candidate = client.PrepareRepair(hostBytes);
            Check(client.cadencePatch.Entries[2] == 99 && client.synchronizationByTribeId.Count == 0, "prepare is read-only");
            client.CommitRepair(candidate);
            Check(client.cadencePatch.Entries.Count == 1 && client.cadencePatch.Entries[1] == 5, "replace native cadence cache");
            Check(client.synchronizationByTribeId[1].PreviousMovementSpeed == 6 &&
                client.synchronizationByTribeId[1].AppliedMovementSpeed == 7, "live tribe recovers both speed values");
            Check(!client.synchronizationByTribeId.ContainsKey(2), "reused slot did not receive cadence");
            client.live[1].r_PlayerIdOwner = 3;
            Check(client.PrepareRepair(hostBytes).Count == 0, "owner mismatch must discard even when global ID matches");
            hostBytes[0]++;
            try { client.PrepareRepair(hostBytes); throw new Exception("partial record accepted"); }
            catch (InvalidDataException) { }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        GameTribe* tribes = stackalloc GameTribe[3];
        Runtime.Run(tribes);
    }
}
""".Replace("PRODUCTION_MEMBERS", string.Join("\n", production))
    .Replace("SAVE_TYPES", string.Join("\n", saveTypes.Where(type =>
        type is StructDeclarationSyntax { Identifier.Text: "TroopMarchPaceMember" } ||
        type is ClassDeclarationSyntax { Identifier.Text: "FeatureSaveLimits" })));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))!.Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("TroopRepairFixture", new[] { CSharpSyntaxTree.ParseText(fixture) },
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        if (!result.Success) throw new Exception(string.Join(Environment.NewLine, result.Diagnostics));
        Assembly.Load(output.ToArray()).GetType("TroopRepairFixture")!.GetMethod("Run")!.Invoke(null, null);
        Console.WriteLine("PASS: actual troop repair preserves live cadence and speed metadata and rejects replaced identities.");
    }
}
