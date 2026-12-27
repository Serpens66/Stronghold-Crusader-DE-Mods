using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using BepInEx.Logging;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;

namespace BugfixesAndQoL.FixesCompatibility
{
    // Fixes can observe a valid campfire before the keep has a building ID. A failed
    // lookup already leaves the campfire as the roof fallback. Preserve that branch.
    internal static unsafe class FixesKeepLookupCorrection
    {
        private static readonly Harmony harmony = new Harmony("BugfixesAndQoL_Serp.FixesKeepLookup");
        private static int attempted, enabled;
        private static ManualLogSource logger;
        private static volatile bool applied;
        internal static void SetEnabled(bool value) => Volatile.Write(ref enabled, value ? 1 : 0);

        internal static void Initialize(Assembly assembly, ManualLogSource log, bool active)
        {
            SetEnabled(active);
            if (Interlocked.Exchange(ref attempted, 1) != 0) return;
            logger = log;
            MethodInfo target;
            try
            {
                target = assembly.GetType("Fixes.Events.FixesAIEvents", true).GetMethod("BuildSafePositionMap",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new[] { typeof(GamePlayerManagerAPI), typeof(GameTileManagerAPI) }, null);
                if (target == null) throw new MissingMethodException("FixesAIEvents.BuildSafePositionMap");
                if (!RequiresCorrection(target))
                {
                    Shared.DebugLogHelper.LogInfo(log, $"Fixes {assembly.GetName().Version}: no unguarded keep lookup. No correction required.");
                    return;
                }
            }
            catch (Exception mismatch)
            {
                Shared.DebugLogHelper.LogWarning(log, $"Fixes {assembly.GetName().Version}: keep lookup correction skipped. {mismatch.Message}");
                return;
            }
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FixesKeepLookupCorrection), nameof(ReplaceLookup)));
                if (applied) Shared.DebugLogHelper.LogInfo(log, "FIXES_KEEP_LOOKUP_INSTALLED: guarded missing keep in BuildSafePositionMap.");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogError(log, "FIXES_KEEP_LOOKUP_UNAVAILABLE: " + ex);
            }
        }

        internal static bool RequiresCorrection(MethodInfo target)
        {
            var code = PatchProcessor.GetOriginalInstructions(target).ToList();
            bool keep = code.Any(i => i.operand is FieldInfo f && f.DeclaringType == typeof(GamePlayerResources) &&
                f.Name == nameof(GamePlayerResources.r_KeepId));
            if (!keep && !code.Any(i => i.operand is MethodInfo m && m.DeclaringType == typeof(GameBuildingManagerAPI) &&
                m.Name == nameof(GameBuildingManagerAPI.TryGetBuildingById)) &&
                code.Any(i => i.operand is MethodInfo tile && tile.DeclaringType == typeof(GameTileManagerAPI) &&
                    tile.Name == "GetNearestUnoccupiedTile")) return false;
            FindOutput(code);
            return true;
        }

        internal static IEnumerable<CodeInstruction> ReplaceLookup(IEnumerable<CodeInstruction> instructions, ILGenerator generator) =>
            APIShared.Patching.SafeTranspiler.Run("BugfixesAndQoL_Serp", "FixesKeepLookup", instructions,
                input => Transform(input.ToList(), generator), logger, success => applied = success);

        private static int FindOutput(List<CodeInstruction> code)
        {
            var lookup = typeof(GameBuildingManagerAPI).GetMethod(nameof(GameBuildingManagerAPI.TryGetBuildingById),
                new[] { typeof(int), typeof(GameBuilding*).MakeByRefType() });
            var call = code.Single(i => i.opcode == OpCodes.Callvirt && Equals(i.operand, lookup));
            int index = code.IndexOf(call) - 1;
            if (index < 1 || (code[index].opcode != OpCodes.Ldloca && code[index].opcode != OpCodes.Ldloca_S))
                throw new InvalidOperationException("Unexpected keep output.");
            index--;
            if (code[index].opcode == OpCodes.Conv_I4) index--;
            if (index < 0 || code[index].opcode != OpCodes.Ldfld ||
                !(code[index].operand is FieldInfo field) || field.DeclaringType != typeof(GamePlayerResources) ||
                field.Name != nameof(GamePlayerResources.r_KeepId))
                throw new InvalidOperationException("Unexpected keep input.");
            int output = code.IndexOf(call) - 1;
            if (code[output].labels.Count != 0 || call.labels.Count != 0 || output + 2 >= code.Count)
                throw new InvalidOperationException("Unexpected lookup branch.");
            if (code[output + 2].opcode != OpCodes.Brfalse && code[output + 2].opcode != OpCodes.Brfalse_S)
                throw new InvalidOperationException("Keep lookup no longer branches to the existing fallback.");
            return output;
        }

        private static IEnumerable<CodeInstruction> Transform(List<CodeInstruction> code, ILGenerator generator)
        {
            int output = FindOutput(code);
            Label original = generator.DefineLabel(), done = generator.DefineLabel();
            code[output].labels.Add(original);
            code[output + 2].labels.Add(done);
            // Stack is [manager, keepId]. Keep the existing lookup, including its out
            // argument, for every other case. Both paths leave exactly one Boolean.
            code.InsertRange(output, new[] {
                new CodeInstruction(OpCodes.Dup),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FixesKeepLookupCorrection), nameof(Skip))),
                new CodeInstruction(OpCodes.Brfalse, original),
                new CodeInstruction(OpCodes.Pop),
                new CodeInstruction(OpCodes.Pop),
                new CodeInstruction(code[output].opcode, code[output].operand),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FixesKeepLookupCorrection), nameof(Missing))),
                new CodeInstruction(OpCodes.Br, done)
            });
            return code;
        }

        private static bool Skip(int id) => id == 0 && Volatile.Read(ref enabled) != 0;

        private static bool Missing(out GameBuilding* keep)
        {
            keep = null;
            return false;
        }
    }
}
