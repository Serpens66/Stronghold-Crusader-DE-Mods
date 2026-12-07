using System;
using System.Runtime.InteropServices;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.Interop;
using static Iced.Intel.AssemblerRegisters;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private const int ManualUnitAttackFilterRva = 0x11EBE6, ManualUnitAttackChoiceRva = 0x11EF87,
            ManualUnitAttackModeRva = 0x11F052;
        private readonly HookHandle<X64InlineHook> manualUnitAttackFilter = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualUnitAttackChoice = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualUnitAttackMode = new HookHandle<X64InlineHook>();
        private bool manualUnitAttackReady;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int ManualUnitAttackMemberDelegate(int unitId, int operation);
        private ManualUnitAttackMemberDelegate rootedManualUnitAttackMember;

        private void TryInstallManualUnitAttackDispatch(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            HookTransaction transaction = null;
            try
            {
                rootedManualUnitAttackMember = ResolveManualUnitAttackMember;
                ulong callback = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(rootedManualUnitAttackMember).ToInt64());
                transaction = CreateOwnedHookTransaction();
                AddManualUnitAttackAdapter(memory, transaction, manualUnitAttackFilter, libraryBase, ManualUnitAttackFilterRva,
                    new byte[] { 0x66,0x83,0xBC,0x1F,0xF6,8,0,0,1, 0x0F,0x84,0x8D,1,0,0 },
                    (asm, original) => EmitManualUnitAttackFilter(asm, original, callback, libraryBase + 0x11ED82));
                AddManualUnitAttackAdapter(memory, transaction, manualUnitAttackChoice, libraryBase, ManualUnitAttackChoiceRva,
                    new byte[] { 0x49,0x63,0x6F,0xFC, 0x85,0xED, 0x0F,0x84,0x8A,1,0,0,
                        0x49,0x0F,0xBF,0x94,0x6B,0xA4,0xE2,0xAA,3, 0x49,0x69,0xFA,0x90,4,0,0,
                        0x48,0x8D,0x0C,0x52, 0x89,0x94,0x24,0xD0,0,0,0,
                        0x41,0x2B,0xAC,0x8B,0x2C,0xFF,2,4, 0x41,0x39,0x37, 0x74,0x26 },
                    (asm, original) => EmitManualUnitAttackChoice(asm, original, callback, libraryBase + 0x11F11D));
                AddManualUnitAttackAdapter(memory, transaction, manualUnitAttackMode, libraryBase, ManualUnitAttackModeRva,
                    new byte[] { 0xE8,0xC9,0x87,0xFF,0xFF, 0x85,0xC0, 0xB8,1,0,0,0, 0x74,8 },
                    (asm, original) => EmitManualUnitAttackMode(asm, original, callback));

                CommitResult result = CommitPermanentHooks(transaction, "Manual unit attack dispatch");
                manualUnitAttackReady = result.IsCompleteSuccess && manualUnitAttackFilter.IsInstalled &&
                    manualUnitAttackChoice.IsInstalled && manualUnitAttackMode.IsInstalled;
                if (!manualUnitAttackReady) throw new InvalidOperationException("Manual unit attack dispatch did not publish all adapters.");
            }
            catch (Exception exception)
            {
                manualUnitAttackReady = false;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_MANUAL_UNIT_ATTACK_UNAVAILABLE: {exception.Message}");
            }
        }

        private void AddManualUnitAttackAdapter(ReadOnlySpan<byte> memory, HookTransaction transaction,
            HookHandle<X64InlineHook> handle, ulong libraryBase, int rva, byte[] span, ManualBuildingAttackEmitter emit)
        {
            ValidateExactBytes(memory, rva, span, $"manual unit attack at 0x{rva:X}");
            ulong address = libraryBase + (uint)rva;
            transaction.AddInline(handle, HookTarget.FromAddress(address), (asm, original, returnAddress) =>
            {
                if (returnAddress != address + (uint)span.Length)
                    throw new InvalidOperationException($"Unit attack adapter displacement changed at 0x{rva:X}.");
                emit(asm, original);
            }, hookSize: span.Length);
        }

        private static void EmitManualUnitAttackFilter(Assembler asm, ReadOnlySpan<Instruction> original,
            ulong callback, ulong skipped)
        {
            EmitSaveCommandChoiceRegisters(asm);
            asm.mov(ecx, edx);
            asm.xor(edx, edx);
            asm.mov(rax, callback);
            asm.call(rax);
            EmitRestoreCommandChoiceRegisters(asm);
            var replay = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.jge(replay);
            EmitLeaveCommandChoiceFrame(asm);
            asm.jmp(skipped);
            asm.Label(ref replay);
            EmitLeaveCommandChoiceFrame(asm);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        private static void EmitManualUnitAttackChoice(Assembler asm, ReadOnlySpan<Instruction> original,
            ulong callback, ulong skipped)
        {
            EmitSaveCommandChoiceRegisters(asm);
            asm.mov(ecx, r10d);
            asm.mov(edx, 1);
            asm.mov(rax, callback);
            asm.call(rax);
            EmitRestoreCommandChoiceRegisters(asm);
            var replay = asm.CreateLabel();
            var rejected = asm.CreateLabel();
            var accepted = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.je(replay);
            asm.jl(rejected);
            asm.mov(ebp, __dword_ptr[rsp + 0x58]);
            EmitLeaveCommandChoiceFrame(asm);
            // Native tile to XY conversion and per-member setup. A proved alternative takes the score-1 fallthrough.
            for (int i = 3; i < original.Length - 2; i++)
            {
                Instruction reused = original[i];
                reused.IP = 0;
                asm.AddInstruction(reused);
            }
            asm.jmp(accepted);
            asm.Label(ref rejected);
            EmitLeaveCommandChoiceFrame(asm);
            asm.jmp(skipped);
            asm.Label(ref replay);
            EmitLeaveCommandChoiceFrame(asm);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
            asm.Label(ref accepted);
            asm.nop();
        }

        private static void EmitManualUnitAttackMode(Assembler asm, ReadOnlySpan<Instruction> original, ulong callback)
        {
            EmitSaveCommandChoiceRegisters(asm);
            asm.mov(ecx, __dword_ptr[rsp + CommandChoiceFrameSize + 0x48]);
            asm.mov(edx, 2);
            asm.mov(rax, callback);
            asm.call(rax);
            EmitRestoreCommandChoiceRegisters(asm);
            var native = asm.CreateLabel();
            var decided = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.je(native);
            EmitLeaveCommandChoiceFrame(asm);
            asm.mov(eax, 1);
            asm.jmp(decided);
            asm.Label(ref native);
            EmitLeaveCommandChoiceFrame(asm);
            asm.AddInstruction(original[0]);
            asm.Label(ref decided);
            for (int i = 1; i < original.Length; i++) asm.AddInstruction(original[i]);
        }

        private int ResolveManualUnitAttackMember(int unitId, int operation)
        {
            AttackCommandScope command = activeAttackCommand;
            if (!manualUnitAttackReady || nativeManualProbe || command?.ManualUnitAttackRoutes == null) return 0;
            try
            {
                if (command.MapEpoch != mapEpoch || !command.ManualUnitAttackRoutes.TryGetValue(unitId, out ManualUnitAttackRoute route) ||
                    !TryReadManualAttackMember(unitId, command.TribeId, out GameUnit* unit) || route.GlobalId != unit->r_GlobalId) return 0;
                if (operation == 2) return route.Climb ? 1 : 0;
                if (operation == 1 && route.MoatPlan != null) command.PublishedUnitAttackApproaches.Add(route.Tile);
                return route.Tile == 0 ? -1 : route.Tile;
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("manual-unit-attack-member", exception);
                return 0;
            }
        }
    }
}
