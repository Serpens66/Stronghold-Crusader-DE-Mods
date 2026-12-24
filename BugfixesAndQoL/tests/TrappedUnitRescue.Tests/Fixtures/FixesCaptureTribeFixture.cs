using System;
using System.IO;
using System.Linq;
using BugfixesAndQoL.FixesCompatibility;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace TrappedUnitRescueTest.Tests
{
    // The prefix is only behavior-neutral while Fixes' capture handler keeps the checked contract. The installed
    // handler must pass; handlers that use another tribe ID, continue after a failed lookup or bypass it must not.
    internal static class FixesCaptureTribeFixture
    {
        private static readonly string PathToFixes = Path.Combine(
            Environment.GetEnvironmentVariable("SHCDE_GAME_DIR") ?? @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition",
            "BepInEx", "plugins", "fixes", "fixes.dll");

        internal static void Run()
        {
            Check(Mismatch(_ => { }) == null, "The installed Fixes capture handler must pass the contract: " + Mismatch(_ => { }));
            Check(Mismatch(code => Lookup(code).Previous.Previous.OpCode = OpCodes.Ldc_I4_1) != null,
                "A lookup that does not use the unit's tribe ID was accepted.");
            Check(Mismatch(code => Lookup(code).Next.Next.OpCode = OpCodes.Nop) != null,
                "A handler that continues after a failed lookup was accepted.");
            Check(Mismatch(code => code.First(i => i.Operand is Instruction).Operand = Lookup(code).Next.Next.Next) != null,
                "A branch past the lookup was accepted.");
            Console.WriteLine("PASS: Fixes capture tribe-0 prefix contract on the installed handler and three rejected variants.");
        }

        private static string Mismatch(Action<Mono.Collections.Generic.Collection<Instruction>> change)
        {
            using (var module = ModuleDefinition.ReadModule(PathToFixes))
            {
                var body = module.GetType("Fixes.Events.FixesBuildingEvents").Methods.Single(m => m.Name == "OnBuildingCapture").Body;
                change(body.Instructions);
                return FixesCaptureTribeCorrection.FindContractMismatch(body);
            }
        }

        private static Instruction Lookup(Mono.Collections.Generic.Collection<Instruction> code) =>
            code.Single(i => i.Operand is MethodReference m && m.Name == "TryGetTribeById");

        private static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }
    }
}
