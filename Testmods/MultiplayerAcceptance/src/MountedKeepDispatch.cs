using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Iced.Intel;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks;
using SHCDESE.GameGlobals;
using IcedRegister = Iced.Intel.Register;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        // Fixes' published Knight hook is observed read-only. Hooking either CALL target would change the audited contract.
        private static unsafe ulong VerifyMountedKeepDispatch(bool enabled)
        {
            const ulong preparedNextRelocation = 0x187110, originalFixesTarget = 0xE2610;
            var fixes = RequireMountedFixes();
            var owner = GameSteps.ResolveStatic("BugfixesAndQoL.TrappedUnitRescue.MountedScannerEarlyProvider::capture");
            ulong image = (ulong)ReadMounted(owner, "capturedModuleBase");
            ulong corrected = (ulong)ReadMounted(owner, "capturedAddress");
            IntPtr activation = (IntPtr)ReadMounted(owner, "activation");
            Runner.Require(image != 0 && activation != IntPtr.Zero && corrected == image + preparedNextRelocation &&
                Marshal.ReadByte(activation) == (enabled ? 1 : 0), "the mounted scanner's published activation or validated target differs");

            var managerType = fixes.GetType("Fixes.Detours.DetourManager", true);
            object manager = GameSteps.Read(managerType, null, "Instance", BindingFlags.Static);
            var owners = (IEnumerable)ReadMounted(manager, "_detours");
            var unitHooks = owners.Cast<object>().Single(item => item.GetType().FullName == "Fixes.Detours.FixesUnitDetours");
            var hooks = (IEnumerable)ReadMounted(unitHooks, "_mountedKeepRecoveryHooks");
            var table = GameGlobalsManager.Instance.GameUnitFunctionsVTable.Pointer;
            Runner.Require(table != null, "the native Knight handler is unavailable");
            ulong knight = (ulong)table->KnightUpdate;
            var handle = hooks.Cast<HookHandle<X64InlineHook>>().Single(item => item.IsInstalled &&
                item.Hook?.IsInstalled == true && item.Hook.TargetAddress == knight && item.ResolvedAddress == knight);

            var hook = handle.Hook;
            ulong stub = (ulong)hook.StubAddress.ToInt64();
            byte[] bytes = Shared.CommittedMemory.ReadUpTo(hook.StubAddress, 4096);
            var decoder = Decoder.Create(64, new ByteArrayCodeReader(bytes));
            decoder.IP = stub;
            var code = new List<Instruction>();
            bool resumes = false;
            ulong resume = knight + (uint)hook.DisplacedByteCount;
            while (decoder.IP < stub + (ulong)bytes.Length)
            {
                var op = decoder.Decode();
                if (op.IsInvalid) break;
                code.Add(op);
                if (op.Mnemonic != Mnemonic.Jmp) continue;
                if (op.Op0Kind == OpKind.NearBranch64 && op.NearBranchTarget == resume) { resumes = true; break; }
                if (op.IsIPRelativeMemoryOperand && op.IPRelativeMemoryAddress >= stub &&
                    op.IPRelativeMemoryAddress <= stub + (ulong)bytes.Length - sizeof(ulong) &&
                    BitConverter.ToUInt64(bytes, (int)(op.IPRelativeMemoryAddress - stub)) == resume) { resumes = true; break; }
            }
            var calls = code.Select((op, index) => (op, index)).Where(item => item.op.Mnemonic == Mnemonic.Call).ToArray();
            Runner.Require(resumes && calls.Length == 2 && calls.All(item => item.op.Op0Kind == OpKind.NearBranch64) &&
                calls[0].op.NearBranchTarget == corrected && calls[1].op.NearBranchTarget == image + originalFixesTarget,
                "the audited Knight stub does not contain both expected original/corrected CALL targets and resume");

            int on = calls[0].index, off = calls[1].index, first = on - 7;
            Runner.Require(first >= 0 && off == on + 3 && off + 1 < code.Count,
                "the mounted CALL selector does not match the published gate layout");
            var load = code[first + 2];
            var test = code[first + 3];
            Runner.Require(code[first].Mnemonic == Mnemonic.Pushfq && code[first + 1].Mnemonic == Mnemonic.Push &&
                code[first + 1].Op0Register == IcedRegister.RAX && load.Code == Code.Mov_r64_imm64 &&
                load.Op0Register == IcedRegister.RAX && load.Immediate64 == (ulong)activation.ToInt64() &&
                test.Code == Code.Cmp_rm8_imm8 && test.MemoryBase == IcedRegister.RAX && test.MemoryIndex == IcedRegister.None &&
                test.MemoryDisplacement64 == 0 && test.Immediate8 == 0 && code[first + 4].Mnemonic == Mnemonic.Pop &&
                code[first + 4].Op0Register == IcedRegister.RAX && code[first + 5].Mnemonic == Mnemonic.Je &&
                code[first + 5].NearBranchTarget == code[off - 1].IP && code[on - 1].Mnemonic == Mnemonic.Popfq &&
                code[on + 1].Mnemonic == Mnemonic.Jmp && code[on + 1].NearBranchTarget == code[off + 1].IP &&
                code[off - 1].Mnemonic == Mnemonic.Popfq && code[off + 1].Mnemonic == Mnemonic.Nop,
                "the Knight handler does not select the original and corrected targets with the tested live gate");
            return enabled ? preparedNextRelocation : originalFixesTarget;
        }
    }
}
