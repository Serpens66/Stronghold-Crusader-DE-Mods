using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using BepInEx.Logging;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Utils;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;

namespace BugfixesAndQoL.FixesCompatibility
{
    // Fixes' SmarterSiegeAssassins handler runs from the Extender's capture Post event, which the Extender
    // delays by 100 ms game time (4 ticks) and then reads the captured unit slot without an identity check.
    // A capturer without a tribe (removed in the meantime, or never grouped) reads tribe 0; for a player
    // without a siege-assassin tribe Fixes then calls TryGetTribeById(0), the Extender logs an Error and
    // Fixes returns without any effect. The prefix skips exactly that no-op case; everything else runs as before.
    internal static unsafe class FixesCaptureTribeCorrection
    {
        private const string TypeName = "Fixes.Events.FixesBuildingEvents";
        private const string MethodName = "OnBuildingCapture";
        private static readonly Harmony harmony = new Harmony("BugfixesAndQoL_Serp.FixesCaptureTribe");
        private static ManualLogSource log;
        private static int attempted;
        private static int enabled;
        private static MethodInfo installedTarget;
        internal static Func<bool> SuppressSiegeCapture;
        internal static bool IsInstalled => installedTarget != null &&
            Harmony.GetPatchInfo(installedTarget)?.Prefixes.Any(patch => patch.owner == harmony.Id) == true;

        internal static void SetEnabled(bool value) => Volatile.Write(ref enabled, value ? 1 : 0);

        internal static void Initialize(Assembly fixesAssembly, ManualLogSource logger)
        {
            if (Interlocked.Exchange(ref attempted, 1) != 0) return;
            log = logger;
            try
            {
                MethodInfo target = fixesAssembly?.GetType(TypeName, false)?.GetMethod(MethodName,
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null,
                    new[] { typeof(BuildingCaptureEventArgs) }, null);
                if (target == null || target.ReturnType != typeof(void))
                    throw new MissingMethodException(TypeName, MethodName);
                string mismatch;
                using (var definition = new DynamicMethodDefinition(target))
                    mismatch = FindContractMismatch(definition.Definition.Body);
                if (mismatch != null)
                    throw new InvalidOperationException("The Fixes capture handler changed: " + mismatch);
                // Permanent prefix (never unpatched); the setting only changes its logical activation.
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(FixesCaptureTribeCorrection), nameof(BeforeCapture)));
                installedTarget = target;
                Shared.DebugLogHelper.LogInfo(log, "FIXES_CAPTURE_TRIBE_INSTALLED: tribe-less capture events skip Fixes' no-op tribe lookup.");
            }
            catch (Exception error)
            {
                Shared.DebugLogHelper.LogError(log, "FIXES_CAPTURE_TRIBE_UNAVAILABLE: " + error.Message);
            }
        }

        // Contract that makes skipping behavior-neutral: before the tribe lookup the handler only reads and logs,
        // no branch leaves that part except to a return, the lookup uses the unit's tribe ID, and a failed lookup
        // returns at once. TryGetTribeById fails for ID 0, so with tribe 0 the original never reaches its effects.
        internal static string FindContractMismatch(Mono.Cecil.Cil.MethodBody body)
        {
            if (body.HasExceptionHandlers) return "exception handlers";
            IList<Instruction> code = body.Instructions;
            int read = -1, lookup = -1;
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].OpCode == OpCodes.Ldfld && code[i].Operand is FieldReference field &&
                    field.Name == nameof(GameUnit.r_TribeId) && field.DeclaringType.FullName == typeof(GameUnit).FullName)
                {
                    if (read >= 0) return "several tribe reads";
                    read = i;
                }
                if (IsCall(code[i]) && code[i].Operand is MethodReference method &&
                    method.Name == nameof(GameTribeManagerAPI.TryGetTribeById) &&
                    method.DeclaringType.FullName == typeof(GameTribeManagerAPI).FullName)
                {
                    if (lookup >= 0) return "several tribe lookups";
                    lookup = i;
                }
            }
            if (read < 0 || lookup < 0 || read > lookup) return "tribe read or lookup missing";
            int tribeLocal = LocalIndex(code[read + 1], store: true);
            if (tribeLocal < 0 || lookup < 2 || LocalIndex(code[lookup - 2], store: false) != tribeLocal)
                return "the lookup does not use the unit's tribe ID";
            if (lookup + 2 >= code.Count || (code[lookup + 1].OpCode != OpCodes.Brtrue && code[lookup + 1].OpCode != OpCodes.Brtrue_S) ||
                code[lookup + 2].OpCode != OpCodes.Ret)
                return "a failed lookup no longer returns at once";
            for (int i = 0; i < lookup; i++)
            {
                Instruction instruction = code[i];
                if (IsStore(instruction)) return $"store before the lookup at IL_{instruction.Offset:X4}";
                if (instruction.OpCode.OperandType == OperandType.InlineSwitch || instruction.OpCode == OpCodes.Calli)
                    return $"unexpected control flow at IL_{instruction.Offset:X4}";
                if (instruction.Operand is Instruction branchTarget && code.IndexOf(branchTarget) > lookup && branchTarget.OpCode != OpCodes.Ret)
                    return $"branch past the lookup at IL_{instruction.Offset:X4}";
                if ((IsCall(instruction) || instruction.OpCode == OpCodes.Newobj) && instruction.Operand is MethodReference called &&
                    !IsReadOrLog(called))
                    return "unexpected call before the lookup: " + called.FullName;
            }
            return null;
        }

        private static bool BeforeCapture(BuildingCaptureEventArgs e)
        {
            if (e == null || e.Phase != EventHookPhase.Post) return true;
            if (SuppressSiegeCapture?.Invoke() == true) return false;
            if (Volatile.Read(ref enabled) == 0) return true;
            try
            {
                var players = GamePlayerManagerAPI.Instance;
                // ID checks first: the Extender's Try* lookups log out-of-range IDs as Errors. Any failure keeps the
                // original, so its own warnings for missing units or players stay unchanged.
                if (!APIShared.UnitAccess.TryGetById(e.CapturingUnitId, out GameUnit* unit, out _) ||
                    !players.IsPlayerIdValid(e.CapturingPlayerId) ||
                    !players.TryGetPlayerResourcesById(e.CapturingPlayerId, out GamePlayerResources* resources) || resources == null)
                    return true;
                return unit->r_TribeId != 0;
            }
            catch (Exception error)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/FixesCaptureTribeCorrection/BeforeCapture",
                    "FIXES_CAPTURE_TRIBE_PREFIX_FAILED: original Fixes handler runs. " + error);
                return true;
            }
        }

        private static bool IsCall(Instruction instruction) =>
            instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt;

        private static bool IsReadOrLog(MethodReference method) =>
            method.Name.StartsWith("get_", StringComparison.Ordinal) || method.Name.StartsWith("TryGet", StringComparison.Ordinal) ||
            method.Name == "GetValueOrDefault" || method.Name == ".ctor" ||
            method.DeclaringType.FullName == "SHCDESE.API.Logging.ModLogHelper";

        private static bool IsStore(Instruction instruction)
        {
            OpCode op = instruction.OpCode;
            return op == OpCodes.Stfld || op == OpCodes.Stsfld || op == OpCodes.Stobj || op == OpCodes.Initobj ||
                op == OpCodes.Cpobj || op == OpCodes.Cpblk || op == OpCodes.Initblk ||
                op.Name.StartsWith("stind.", StringComparison.Ordinal) || op.Name.StartsWith("stelem", StringComparison.Ordinal);
        }

        private static int LocalIndex(Instruction instruction, bool store)
        {
            OpCode op = instruction.OpCode;
            if (store)
            {
                if (op == OpCodes.Stloc_0) return 0;
                if (op == OpCodes.Stloc_1) return 1;
                if (op == OpCodes.Stloc_2) return 2;
                if (op == OpCodes.Stloc_3) return 3;
                if (op != OpCodes.Stloc_S && op != OpCodes.Stloc) return -1;
            }
            else
            {
                if (op == OpCodes.Ldloc_0) return 0;
                if (op == OpCodes.Ldloc_1) return 1;
                if (op == OpCodes.Ldloc_2) return 2;
                if (op == OpCodes.Ldloc_3) return 3;
                if (op != OpCodes.Ldloc_S && op != OpCodes.Ldloc) return -1;
            }
            return instruction.Operand is VariableDefinition variable ? variable.Index : -1;
        }
    }
}
