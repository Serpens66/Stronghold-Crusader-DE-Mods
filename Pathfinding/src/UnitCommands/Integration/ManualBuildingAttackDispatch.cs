using System;
using System.Runtime.InteropServices;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using static Iced.Intel.AssemblerRegisters;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private const int ManualBuildingAttackChoiceRva = 0x1201F4;
        private const int ManualBuildingAttackModeRva = 0x12027E;
        private const int ManualBuildingAttackNextMemberRva = 0x120344;
        private const int NativeBuildingDamageabilityRva = 0x2E6710;
        private const int NativeBuildingAttackPairFrameOffset = 0x70;
        private const int CommandChoiceFrameSize = 0xD0;
        private readonly HookHandle<X64InlineHook> manualBuildingAttackChoice = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualBuildingAttackMode = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualBuildingAttackNextMember = new HookHandle<X64InlineHook>();

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int ManualBuildingAttackChoiceDelegate(int unitId, int* nativePair, int* frame);
        private ManualBuildingAttackChoiceDelegate rootedManualBuildingAttackChoice;
        private bool manualBuildingAttackReady;

        private void TryInstallManualBuildingAttackDispatch(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            HookTransaction transaction = null;
            try
            {
                rootedManualBuildingAttackChoice = ChooseManualBuildingAttackApproach;
                ulong callback = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(rootedManualBuildingAttackChoice).ToInt64());
                transaction = CreateOwnedHookTransaction();
                AddManualBuildingAttackAdapter(memory, transaction, manualBuildingAttackChoice, libraryBase,
                    ManualBuildingAttackChoiceRva, new byte[] { 0x49, 0x63, 0x6F, 0xFC, 0x85, 0xED, 0x0F, 0x84, 0x44, 1, 0, 0, 0x49, 0x0F, 0xBF, 0x94, 0x68, 0xA4, 0xE2, 0xAA, 3 },
                    (asm, original) => EmitManualBuildingAttackChoice(asm, original, callback, libraryBase + ManualBuildingAttackNextMemberRva));
                AddManualBuildingAttackAdapter(memory, transaction, manualBuildingAttackMode, libraryBase,
                    ManualBuildingAttackModeRva, new byte[] { 0xE8, 0x9D, 0x75, 0xFF, 0xFF, 0x85, 0xC0, 0xB8, 1, 0, 0, 0, 0x74, 8 },
                    EmitManualBuildingAttackMode);
                AddManualBuildingAttackAdapter(memory, transaction, manualBuildingAttackNextMember, libraryBase,
                    ManualBuildingAttackNextMemberRva, new byte[] { 0x48, 0x8B, 0xAC, 0x24, 0xD0, 0, 0, 0, 0x48, 0x8B, 0x44, 0x24, 0x40, 0x44, 0x8B, 0x64, 0x24, 0x48 },
                    EmitManualBuildingAttackNextMember);
                CommitResult result = CommitPermanentHooks(transaction, "Manual building attack dispatch");
                manualBuildingAttackReady = result.IsCompleteSuccess && manualBuildingAttackChoice.IsInstalled &&
                    manualBuildingAttackMode.IsInstalled && manualBuildingAttackNextMember.IsInstalled;
                if (!manualBuildingAttackReady) throw new InvalidOperationException("The building attack adapters were not published together.");
            }
            catch (Exception exception)
            {
                manualBuildingAttackReady = false;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_MANUAL_BUILDING_ATTACK_UNAVAILABLE: {exception.Message}");
            }
        }

        private delegate void ManualBuildingAttackEmitter(Assembler assembler, ReadOnlySpan<Instruction> original);

        private void AddManualBuildingAttackAdapter(ReadOnlySpan<byte> memory, HookTransaction transaction,
            HookHandle<X64InlineHook> handle, ulong libraryBase, int rva, byte[] span, ManualBuildingAttackEmitter emit)
        {
            ValidateExactBytes(memory, rva, span, $"manual building attack at 0x{rva:X}");
            ulong address = libraryBase + (uint)rva;
            transaction.AddInline(handle, HookTarget.FromAddress(address), (asm, original, returnAddress) =>
            {
                if (returnAddress != address + (uint)span.Length)
                    throw new InvalidOperationException($"Building attack adapter displacement changed at 0x{rva:X}.");
                emit(asm, original);
            }, hookSize: 14);
        }

        private static void EmitManualBuildingAttackChoice(Assembler asm, ReadOnlySpan<Instruction> original,
            ulong callback, ulong nextMember)
        {
            // 11E960 has free locals at 70h–87h in this branch. The native assignment
            // receives a one-member pair there and still performs all of its own writes.
            EmitSaveCommandChoiceRegisters(asm);
            asm.mov(ecx, r12d);
            asm.mov(rdx, r15);
            asm.lea(r8, __qword_ptr[rsp + CommandChoiceFrameSize + NativeBuildingAttackPairFrameOffset]);
            asm.mov(rax, callback);
            asm.call(rax);
            EmitRestoreCommandChoiceRegisters(asm);
            var rejected = asm.CreateLabel();
            var originalPair = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.jl(rejected);
            asm.je(originalPair);
            asm.lea(r15, __qword_ptr[rsp + CommandChoiceFrameSize + NativeBuildingAttackPairFrameOffset + 4]);
            asm.Label(ref originalPair);
            EmitLeaveCommandChoiceFrame(asm);
            var finished = asm.CreateLabel();
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
            asm.jmp(finished);
            asm.Label(ref rejected);
            EmitLeaveCommandChoiceFrame(asm);
            asm.jmp(nextMember);
            asm.Label(ref finished);
            asm.nop();
        }

        private static void EmitManualBuildingAttackMode(Assembler asm, ReadOnlySpan<Instruction> original)
        {
            var nativeMode = asm.CreateLabel();
            var decided = asm.CreateLabel();
            asm.lea(rax, __qword_ptr[rsp + NativeBuildingAttackPairFrameOffset + 4]);
            asm.cmp(r15, rax);
            asm.jne(nativeMode);
            asm.mov(eax, __dword_ptr[rsp + NativeBuildingAttackPairFrameOffset + 12]);
            asm.jmp(decided);
            asm.Label(ref nativeMode);
            asm.AddInstruction(original[0]);
            asm.Label(ref decided);
            for (int i = 1; i < original.Length; i++) asm.AddInstruction(original[i]);
        }

        private static void EmitManualBuildingAttackNextMember(Assembler asm, ReadOnlySpan<Instruction> original)
        {
            var next = asm.CreateLabel();
            asm.pushfq();
            // 120340 already added the native 12-byte pair stride to R15.
            asm.lea(rax, __qword_ptr[rsp + NativeBuildingAttackPairFrameOffset + 24]);
            asm.cmp(r15, rax);
            asm.jne(next);
            asm.mov(r15, __qword_ptr[rax]);
            asm.Label(ref next);
            asm.popfq();
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        internal bool IsManualBuildingAttackDispatchEnabled(int tribeId)
        {
            AttackCommandScope command = activeAttackCommand;
            return manualBuildingAttackReady && !nativeManualProbe && (ManualCommandsEnabled || TraversalEnabled) &&
                command != null && command.MapEpoch == mapEpoch && command.TribeId == tribeId &&
                IsBuildingAttackCommand(command.Command) &&
                GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null &&
                GamePlayerManagerAPI.Instance.IsPlayerIdValid(tribe->r_PlayerIdOwner) &&
                (APIShared.GameModes.GameModeHelper.IsMapEditor() ||
                 !GamePlayerManagerAPI.Instance.IsAIPlayer(tribe->r_PlayerIdOwner)) &&
                (command.Command == TribeAICommand.AttackBuilding ||
                 (ManualCommandsEnabled && IsDamageableHostileForcedAttack(command, tribe->r_PlayerIdOwner)));
        }

        private bool IsDamageableHostileForcedAttack(AttackCommandScope command, int player)
        {
            // Mode 5 keeps its native behavior outside the hostile melee contract.
            // 8E0CD uses this table for the ordinary troop branch of the Attack Here cursor.
            if (!TryValidateHostileBuildingTarget(command.TargetValue1, unchecked((uint)command.TargetValue2),
                player, out GameBuilding* building)) return false;
            var damageability = (int*)(nativeHeightLayer - NativeHeightLayerRva + NativeBuildingDamageabilityRva);
            int type = (int)building->r_BuildingType;
            return (uint)type < 336 && damageability[type] != 0;
        }

        private int ChooseManualBuildingAttackApproach(int unitId, int* nativePair, int* frame)
        {
            AttackCommandScope command = activeAttackCommand;
            if (!manualBuildingAttackReady || command == null || !IsBuildingAttackCommand(command.Command) || nativeManualProbe)
                return 0;
            try
            {
                bool useManualApproach = IsManualBuildingAttackDispatchEnabled(command.TribeId);
                if (!useManualApproach && pendingQueueTarget == null) return 0;
                if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                    unit == null || !IsManualBuildingMelee(unit)) return 0;

                int nativeApproach = nativePair[-1];
                int nativeFootprint = nativeApproach == 0 ? 0 : *nativePair;
                if (!useManualApproach || (!ManualCommandsEnabled && !CanDigMoat(unit)))
                {
                    // Vanilla consumes this pair. Post checks the footprint actually published for this member.
                    if (nativeFootprint > 0) RecordQueueBuildingAssignment(command, unitId, unit->r_GlobalId, nativeFootprint);
                    return 0;
                }

                int approach, footprint;
                bool resolved, assassinMode;
                // The resolver restores probe scratch after each query. End the batch
                // before Vanilla dispatches this member and registers it at a portal.
                BeginNativeProbeBatch();
                try
                {
                    resolved = TryResolveManualBuildingAttackApproach(unitId, nativeApproach, nativeFootprint,
                        out approach, out footprint, out assassinMode);
                }
                finally { EndNativeProbeBatch(); }
                if (!resolved)
                {
                    RecordQueueBuildingAssignment(command, unitId, unit->r_GlobalId, 0);
                    return -1;
                }

                frame[0] = approach;
                frame[1] = footprint;
                frame[3] = assassinMode ? 1 : 0;
                *(IntPtr*)(frame + 4) = (IntPtr)(nativeApproach == 0 ? nativePair : nativePair + 3);
                RecordQueueBuildingAssignment(command, unitId, unit->r_GlobalId, footprint);
                return 1;
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("manual-building-attack-choice", exception);
                return 0;
            }
        }
    }
}
