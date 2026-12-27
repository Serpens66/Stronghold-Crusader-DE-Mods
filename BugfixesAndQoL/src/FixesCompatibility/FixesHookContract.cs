using System;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BugfixesAndQoL.TrappedUnitRescue;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Utils;

namespace BugfixesAndQoL.FixesCompatibility
{
    // Follow the delegate passed to the named AddInline registration. Lambda ordinals,
    // cache field numbers, metadata tokens and unrelated constructors are not identities.
    internal static class FixesHookContract
    {
        private const string Ai = "Fixes.Detours.FixesAIDetours";
        private const string Pathing = "Fixes.Detours.FixesPathingDetours";
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        internal static MethodInfo Harassment(Assembly assembly)
        {
            var generator = Generator(assembly, Ai, "c_game_ai_deploy_harassing_siege_engine_tents_hook",
                "42 89 BC 29 ? ? ? ? 48 8D 0D", 23, "CDD17BD95E2C27E59B03A9A0EB4614CC2B3DFF0D4213771CCA9FF456A5DC83A0");
            var callback = Callback(generator, "330F838D5C58B33E36D5F0D05E949D6AD80C6D91D18E76F2F874490B61D50B06");
            Callback(callback, "A24E01FF87CE2D5C1031B7E2217FCFD55B934179ED989113E43C9A712BFA26D8");
            return generator;
        }

        internal static MethodInfo Tent(Assembly assembly) =>
            Callback(Generator(assembly, Ai, "c_game_ai_find_valid_siege_tent_site_hook",
                "41 F6 84 B9", 14, "9B23369F7424A9D5C40036F7E1C311D50C6CAFBC4BF8F069C8228A400572A401"),
                "DF23EDD5C2FF2D719DE651CD8A60F3493454C573E9777333CC4A97F5CDFE52AB");

        internal static void Entrances(Assembly assembly, bool workers, bool oxen)
        {
            if (workers) Generator(assembly, Pathing, "c_game_building_select_worker_approach_tile_hook1",
                "41 0F BF AC 43", 14, "88E6C1E4A82C3C5EB7F36917E8BBFD5B0BA18604108FD09E687610F020C99DDC");
            if (oxen) Generator(assembly, Pathing, "c_game_building_select_worker_approach_tile_hook2",
                "66 43 83 BC 60 ? ? ? ? 00", 14, "91F7142B06774F44F0BABCBDB203F4F826F5200ABECA95A506502BA23B3147ED");
        }

        internal static void Capture(Assembly assembly)
        {
            Generator(assembly, Ai, "c_game_pathfinding_find_nearest_enemy_gatehouse_hook",
                "43 0F B7 84 38 ? ? ? ? 66 83 E8", 30, "8092C068F4A461E8F1222445DB8EFB89A7CC63F720AC439167B7906C97B743C0");
            Generator(assembly, Ai, "c_game_gatehouse_search_departure_hook",
                "43 0F B6 84 3B ? ? ? ? 42 84 84 3A", 23, "C1D26D1A38BB77DC90A891D43F62496510592DC9B10D5984461108766D69460C");
        }

        private static MethodInfo Generator(Assembly assembly, string owner, string field, string pattern, int size, string expected)
        {
            MethodInfo result = null;
            foreach (var ctor in assembly.GetType(owner, true).GetConstructors(Members).Where(c => !c.IsStatic))
            using (var dmd = new DynamicMethodDefinition(ctor))
            {
                foreach (var read in dmd.Definition.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldsfld &&
                    i.Operand is FieldReference f && f.Name == field && f.DeclaringType.FullName == owner))
                {
                    if (result != null || read.Next?.Operand as string != pattern)
                        throw new InvalidOperationException("Ambiguous or changed Fixes registration " + field);
                    MethodReference pointer = null;
                    var call = read.Next;
                    for (int n = 0; n < 16 && call != null; n++, call = call.Next)
                    {
                        if (call.OpCode == OpCodes.Ldftn)
                        {
                            if (pointer != null) throw new InvalidOperationException("Ambiguous generator " + field);
                            pointer = (MethodReference)call.Operand;
                        }
                        if (call.OpCode == OpCodes.Callvirt) break;
                    }
                    if (!(call?.Operand is MethodReference add) || add.Name != "AddInline" ||
                        call.Previous?.Previous?.OpCode != OpCodes.Ldc_I4_S ||
                        Convert.ToInt32(call.Previous.Previous.Operand) != size)
                        throw new InvalidOperationException("Changed Fixes hook size or registration " + field);
                    result = Verify(assembly, pointer, expected);
                }
            }
            return result ?? throw new InvalidOperationException("Missing Fixes registration " + field);
        }

        private static MethodInfo Callback(MethodInfo generator, string expected)
        {
            using (var dmd = new DynamicMethodDefinition(generator))
            {
                var pointer = dmd.Definition.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldftn);
                return Verify(generator.Module.Assembly, (MethodReference)pointer.Operand, expected);
            }
        }

        private static MethodInfo Verify(Assembly assembly, MethodReference pointer, string expected)
        {
            if (pointer == null) throw new InvalidOperationException("Missing Fixes delegate.");
            var type = assembly.GetType(pointer.DeclaringType.FullName.Replace('/', '+'), true);
            var method = type.GetMethods(Members).Single(m => m.Name == pointer.Name);
            string actual = Fingerprint(method);
            if (actual != expected)
                throw new InvalidOperationException("Changed Fixes delegate " + pointer.FullName + " (" + actual + ").");
            return method;
        }

        internal static string Fingerprint(MethodInfo method)
        {
            using (var dmd = new DynamicMethodDefinition(method))
            {
                var definition = dmd.Definition;
                var body = method.GetMethodBody();
                definition.Body.InitLocals = body.InitLocals;
                definition.Body.MaxStackSize = body.MaxStackSize;
                if (!method.IsStatic && !definition.HasThis)
                {
                    if (definition.Parameters.Count != method.GetParameters().Length + 1 ||
                        definition.Parameters[0].ParameterType.FullName.Replace('/', '+') != method.DeclaringType.FullName)
                        throw new InvalidOperationException("Unexpected delegate receiver.");
                    definition.Parameters.RemoveAt(0);
                    definition.HasThis = true;
                }
                return Fingerprint(definition);
            }
        }

        internal static string Fingerprint(MethodDefinition definition)
        {
            // Reflection (DMD) drops the readonly return modifier on the span indexer.
            string body = FixesManagedContract.Body(definition).Replace(
                "!0& modreq(System.Runtime.InteropServices.InAttribute) System.ReadOnlySpan`1<Iced.Intel.Instruction>::get_Item",
                "!0& System.ReadOnlySpan`1<Iced.Intel.Instruction>::get_Item");
            body = Regex.Replace(body, @"<\.ctor>b__(compiler_)?\d+", "<.ctor>b__lambda");
            body = Regex.Replace(body, @"<>9__\d+_\d+", "<>9__lambda");
            body = Regex.Replace(body, @"<>wallClosure_\d+", "<>closure");
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(body))).Replace("-", "");
        }
    }
}
