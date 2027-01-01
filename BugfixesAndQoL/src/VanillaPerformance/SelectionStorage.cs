using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using APIShared.Patching;
using BepInEx.Logging;
using HarmonyLib;

namespace BugfixesAndQoL.VanillaPerformance
{
    // Keep the original copy path including Extender and APIShared message/voice hooks.
    // Only the two int arrays of this specific new PlayState need the selection length.
    internal static class SelectionStorage
    {
        private const int Capacity = 10000; // Managed PlayState constructor ABI, verified below.
        private static readonly Type State = typeof(EngineInterface.PlayState);
        private static ManualLogSource logger;
        internal static volatile bool Enabled;
        internal static bool Installed { get; private set; }
        [ThreadStatic] private static int scopedLength;

        internal static void Install(ManualLogSource log)
        {
            if (Installed) return;
            logger = log;
            var constructor = State.GetConstructor(Type.EmptyTypes);
            var copy = typeof(EngineInterface).GetMethod(nameof(EngineInterface.CopyPlayStateStruct),
                new[] { typeof(EngineInterface.PlayStateReturnData), typeof(int[]) });
            if (constructor == null || copy == null || !copy.IsStatic || copy.ReturnType != State)
                throw new MissingMethodException("PlayState copy or constructor");
            EditArrays(PatchProcessor.GetOriginalInstructions(constructor));
            EditCopy(PatchProcessor.GetOriginalInstructions(copy));
            var harmony = new Harmony(BugfixesAndQoLPlugin.PluginGuid + ".selection-storage");
            harmony.Patch(constructor, transpiler: new HarmonyMethod(typeof(SelectionStorage), nameof(Arrays)));
            harmony.Patch(copy, transpiler: new HarmonyMethod(typeof(SelectionStorage), nameof(Copy)));
            Installed = true;
        }

        private static IEnumerable<CodeInstruction> Arrays(IEnumerable<CodeInstruction> instructions) =>
            SafeTranspiler.Run(BugfixesAndQoLPlugin.PluginGuid, "selection-arrays", instructions, EditArrays, logger);

        private static IEnumerable<CodeInstruction> Copy(IEnumerable<CodeInstruction> instructions) =>
            SafeTranspiler.Run(BugfixesAndQoLPlugin.PluginGuid, "selection-copy", instructions, EditCopy, logger);

        private static IEnumerable<CodeInstruction> EditArrays(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            foreach (string name in new[] { nameof(EngineInterface.PlayState.selectedChimps), nameof(EngineInterface.PlayState.selectedChimpTypes) })
            {
                var field = State.GetField(name);
                int i = code.FindIndex(c => c.StoresField(field));
                if (field == null || field.FieldType != typeof(int[]) || i < 2 ||
                    code.Count(c => c.StoresField(field)) != 1 || code[i-1].opcode != OpCodes.Newarr ||
                    !Equals(code[i-1].operand, typeof(int)) || !code[i-2].LoadsConstant(Capacity))
                    throw new InvalidOperationException("Unexpected selection allocation for " + name);
                code[i-2].opcode = OpCodes.Call;
                code[i-2].operand = AccessTools.Method(typeof(SelectionStorage), nameof(Length));
            }
            return code;
        }

        private static IEnumerable<CodeInstruction> EditCopy(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var ctor = State.GetConstructor(Type.EmptyTypes);
            int i = code.FindIndex(c => c.opcode == OpCodes.Newobj && Equals(c.operand, ctor));
            if (i < 0 || code.Count(c => Equals(c.operand, ctor)) != 1 ||
                !code.Any(c => c.StoresField(State.GetField(nameof(EngineInterface.PlayState.numSelectedChimps)))))
                throw new InvalidOperationException("Unexpected PlayState construction");
            // Keep incoming labels on the first instruction of the replacement.
            code[i].opcode = OpCodes.Ldarga_S;
            code[i].operand = (byte)0;
            code.Insert(i + 1, new CodeInstruction(OpCodes.Ldfld,
                typeof(EngineInterface.PlayStateReturnData).GetField(nameof(EngineInterface.PlayStateReturnData.numSelectedChimps))));
            code.Insert(i + 2, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(SelectionStorage), nameof(Create))));
            return code;
        }

        // Zero denotes a normal constructor call. No earlier/later copy, including an
        // exceptional or nested call, may change another state's arrays.
        private static int Length() => scopedLength == 0 ? Capacity : scopedLength - 1;

        private static EngineInterface.PlayState Create(int count)
        {
            int previous = scopedLength;
            scopedLength = Enabled && (uint)count <= Capacity ? count + 1 : 0;
            try { return new EngineInterface.PlayState(); }
            finally { scopedLength = previous; }
        }
    }
}
