using System;
using System.Threading;
using System.Collections.Generic;
using System.Reflection.Emit;
using CrusaderDE;
using HarmonyLib;

namespace VanillaQoL
{
    // Defer only periodic display reads. Opening the panel, orders and deliveries
    // must continue to read the current roster synchronously.
    internal static class AlliesPip
    {
        private static object gate;

        internal static void Install()
        {
            var field = AccessTools.Field(typeof(EngineInterface), "threadLock");
            if (field == null || !field.IsStatic || field.FieldType != typeof(object) ||
                (gate = field.GetValue(null)) == null)
                throw new MissingFieldException("EngineInterface.threadLock");
            var target = AccessTools.Method(typeof(HUD_AlliesPanel), nameof(HUD_AlliesPanel.ShowAlliesPip), Type.EmptyTypes);
            var merit = AccessTools.Method(typeof(EngineInterface), nameof(EngineInterface.GetMeritData), Type.EmptyTypes);
            if (target == null || target.ReturnType != typeof(bool) || merit == null ||
                !PatchProcessor.GetOriginalInstructions(target).Exists(i => i.Calls(merit)))
                throw new MissingMethodException("Unexpected ally indicator implementation");
            Plugin.Patches.Patch(target, prefix: new HarmonyMethod(typeof(AlliesPip), nameof(Before)),
                finalizer: new HarmonyMethod(typeof(AlliesPip), nameof(Finish)));
        }

        // populateList(false, false) already returns null between periodic updates.
        // On contention use that same exit before it advances lastPopulation.
        // Keep the lock only for the read. No old roster is ever supplied to a caller.
        internal static void InstallRanking()
        {
            if(gate==null)throw new InvalidOperationException("Engine lock unavailable");
            var target=AccessTools.Method(typeof(HUD_MeritPanel),"populateList",new[]{typeof(bool),typeof(bool)});
            if(target==null || target.IsStatic || target.ReturnType!=typeof(int[,]))
                throw new MissingMethodException("HUD_MeritPanel.populateList");
            Plugin.Patches.Patch(target,transpiler:new HarmonyMethod(typeof(AlliesPip),nameof(Ranking)));
        }
        static int[,] ReadRanking(bool forced)
        {
            if(forced)return EngineInterface.GetMeritData();
            if(!Monitor.TryEnter(gate))return null;
            try{return EngineInterface.GetMeritData();}
            finally{Monitor.Exit(gate);}
        }
        static IEnumerable<CodeInstruction> Ranking(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var code=new List<CodeInstruction>(instructions);
            var read=AccessTools.Method(typeof(EngineInterface),nameof(EngineInterface.GetMeritData),Type.EmptyTypes);
            int i=code.FindIndex(x=>x.Calls(read));
            if(i<5 || code.FindLastIndex(x=>x.Calls(read))!=i ||
                code[i-4].opcode!=OpCodes.Ret || code[i-5].opcode!=OpCodes.Ldnull ||
                code[i-3].opcode!=OpCodes.Ldarg_0 ||
                !code[i-2].Calls(AccessTools.PropertyGetter(typeof(DateTime),nameof(DateTime.Now))) ||
                !code[i-1].StoresField(AccessTools.Field(typeof(HUD_MeritPanel),"lastPopulation")) ||
                code.GetRange(i-3,4).Exists(x=>x.blocks.Count!=0) ||
                code.GetRange(i-2,3).Exists(x=>x.labels.Count!=0))throw new InvalidOperationException("Ranking IL changed");
            var data=generator.DeclareLocal(typeof(int[,]));
            var proceed=generator.DefineLabel();
            var first=new CodeInstruction(OpCodes.Ldarg_1);
            first.labels.AddRange(code[i-3].labels);
            code[i-3].labels.Clear();
            code[i-3].labels.Add(proceed);
            code[i]=new CodeInstruction(OpCodes.Ldloc,data);
            code.InsertRange(i-3,new[]{
                first, new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(AlliesPip),nameof(ReadRanking))),
                new CodeInstruction(OpCodes.Stloc,data),new CodeInstruction(OpCodes.Ldloc,data),
                new CodeInstruction(OpCodes.Brtrue,proceed),new CodeInstruction(OpCodes.Ldnull),new CodeInstruction(OpCodes.Ret)
            });
            return code;
        }

        private static bool Before(bool ___lastAlliesPip, DateTime ___lastAlliesPipTime,
            ref bool __result, out bool __state)
        {
            __state = false;
            var view = MainViewModel.Instance;
            if (!view.SkirmishModeVisAlly || view.AlliesPanelVisible) return true;
            // Do not advance Vanilla's one-second deadline on contention. Avoid a
            // second clock check racing past the deadline on the idle path.
            if (DateTime.UtcNow > ___lastAlliesPipTime && Monitor.TryEnter(gate))
            {
                __state = true;
                return true; // GetMeritData re-enters this monitor on the UI thread.
            }
            __result = ___lastAlliesPip;
            return false;
        }

        private static void Finish(ref bool __state)
        {
            if (!__state) return;
            __state = false;
            Monitor.Exit(gate);
        }
    }
}
