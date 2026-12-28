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
        private const int ManualBuildingAttackDeferredMoveRva = 0x11FCC9;
        private const int NativeBuildingDamageabilityRva = 0x2E6710;
        private const int NativeBuildingAttackPairFrameOffset = 0x70;
        private const int CommandChoiceFrameSize = 0xD0;
        // Unit manager row: deferred move words (typed GameUnit +0xEC/+0xEE) and the row stride.
        private const int AttackDeferredMoveRowOffset = 0x748, AttackDeferredMoveRowStride = 0x490;
        private readonly HookHandle<X64InlineHook> manualBuildingAttackChoice = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualBuildingAttackMode = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualBuildingAttackNextMember = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualBuildingAttackDeferredMove = new HookHandle<X64InlineHook>();
        // One dword per unit ID; the permanent adapters embed this address, so it lives until process exit.
        private int* attackDeferredMoveSaves;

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
                ulong saved = EnsureAttackDeferredMoveSaves();
                transaction = CreateOwnedHookTransaction();
                // 11FCC9 mov [rdi+rbx+748h],esi / 11FCD0 movsx eax,[rdi+rbx+6E6h]: loop 1 clears the
                // deferred move of every admitted member (R8 = unit ID, RDI = row) before loop 2 decides.
                AddManualBuildingAttackAdapter(memory, transaction, manualBuildingAttackDeferredMove, libraryBase,
                    ManualBuildingAttackDeferredMoveRva, new byte[] { 0x89, 0xB4, 0x1F, 0x48, 7, 0, 0, 0x0F, 0xBF, 0x84, 0x1F, 0xE6, 6, 0, 0 },
                    (asm, original) => EmitAttackDeferredMoveSave(asm, original, saved, rdi, r8));
                AddManualBuildingAttackAdapter(memory, transaction, manualBuildingAttackChoice, libraryBase,
                    ManualBuildingAttackChoiceRva, new byte[] { 0x49, 0x63, 0x6F, 0xFC, 0x85, 0xED, 0x0F, 0x84, 0x44, 1, 0, 0, 0x49, 0x0F, 0xBF, 0x94, 0x68, 0xA4, 0xE2, 0xAA, 3 },
                    (asm, original) => EmitManualBuildingAttackChoice(asm, original, callback, libraryBase + ManualBuildingAttackNextMemberRva, saved));
                AddManualBuildingAttackAdapter(memory, transaction, manualBuildingAttackMode, libraryBase,
                    ManualBuildingAttackModeRva, new byte[] { 0xE8, 0x9D, 0x75, 0xFF, 0xFF, 0x85, 0xC0, 0xB8, 1, 0, 0, 0, 0x74, 8 },
                    EmitManualBuildingAttackMode);
                AddManualBuildingAttackAdapter(memory, transaction, manualBuildingAttackNextMember, libraryBase,
                    ManualBuildingAttackNextMemberRva, new byte[] { 0x48, 0x8B, 0xAC, 0x24, 0xD0, 0, 0, 0, 0x48, 0x8B, 0x44, 0x24, 0x40, 0x44, 0x8B, 0x64, 0x24, 0x48 },
                    EmitManualBuildingAttackNextMember);
                CommitResult result = CommitPermanentHooks(transaction, "Manual building attack dispatch");
                manualBuildingAttackReady = result.IsCompleteSuccess && manualBuildingAttackChoice.IsInstalled &&
                    manualBuildingAttackMode.IsInstalled && manualBuildingAttackNextMember.IsInstalled &&
                    manualBuildingAttackDeferredMove.IsInstalled;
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

        private ulong EnsureAttackDeferredMoveSaves()
        {
            if (attackDeferredMoveSaves == null)
            {
                // Never freed: published adapters keep writing and reading it (permanent hooks).
                var saves = (int*)Marshal.AllocHGlobal((MaximumUnitCount + 1) * sizeof(int));
                new Span<int>(saves, MaximumUnitCount + 1).Clear();
                attackDeferredMoveSaves = saves;
            }
            return unchecked((ulong)attackDeferredMoveSaves);
        }

        // GRP-01: an excluded member keeps its deferred move (typed +0xEC/+0xEE). 11E960 clears it in loop 1
        // for every admitted member, before loop 2 decides; the per-member decision cannot move before
        // loop 1 exactly (it depends on the DA020/DC3C0 pairs built from loop 1's counts), and skipping
        // members in loop 1 would change those counts. So loop 1 keeps the clear and saves the old value;
        // only a member skip of the mod in loop 2 writes it back. EAX and the flags are dead at both
        // sites (the next displaced instruction loads EAX, the type dispatch recomputes the flags).
        private static void EmitAttackDeferredMoveSave(Assembler asm, ReadOnlySpan<Instruction> original, ulong saved,
            AssemblerRegister64 row, AssemblerRegister64 unit)
        {
            var replay = asm.CreateLabel();
            asm.cmp(unit, MaximumUnitCount);
            asm.ja(replay);
            asm.push(rdx);
            asm.mov(eax, __dword_ptr[row + rbx + AttackDeferredMoveRowOffset]);
            asm.mov(rdx, saved);
            asm.mov(__dword_ptr[rdx + unit * 4], eax);
            asm.pop(rdx);
            asm.Label(ref replay);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        // Only before a jump to the next-member continuation, which reloads RAX and the scratch register
        // and recomputes the flags. Loop 2 admits a member with loop 1's four gates on unchanged fields,
        // so its slot was saved in this same 11E960 call. RBX is the unit manager in both loops.
        private static void EmitAttackDeferredMoveRestore(Assembler asm, ulong saved,
            AssemblerRegister64 unit, AssemblerRegister64 scratch)
        {
            var done = asm.CreateLabel();
            asm.cmp(unit, MaximumUnitCount);
            asm.ja(done);
            asm.mov(rax, saved);
            asm.mov(eax, __dword_ptr[rax + unit * 4]);
            asm.imul(scratch, unit, AttackDeferredMoveRowStride);
            asm.mov(__dword_ptr[scratch + rbx + AttackDeferredMoveRowOffset], eax);
            asm.Label(ref done);
        }

        private static void EmitManualBuildingAttackChoice(Assembler asm, ReadOnlySpan<Instruction> original,
            ulong callback, ulong nextMember, ulong saved)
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
            // R12 = member ID; 120344 reloads RBP and RAX.
            EmitAttackDeferredMoveRestore(asm, saved, r12, rbp);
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
                ManualCommandOwner.Is(tribe->r_PlayerIdOwner) &&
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
                bool outpost = command.OutpostBuildingLadder && CurrentOutpost.Tribe == command.TribeId;
                bool useManualApproach = outpost || IsManualBuildingAttackDispatchEnabled(command.TribeId);
                if (!useManualApproach && pendingQueueTarget == null && reconcileAttackPace == null) return 0;
                if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                    unit == null || !IsManualBuildingMelee(unit)) return 0;

                int nativeApproach = command.BuildingPairsConsumed ? 0 : nativePair[-1];
                int nativeFootprint = nativeApproach == 0 ? 0 : *nativePair;
                if (!useManualApproach || (!outpost && !ManualCommandsEnabled && !CanDigMoat(unit)))
                {
                    // Vanilla consumes this pair. Post checks the footprint actually published for this member.
                    if (nativeFootprint > 0) RecordQueueBuildingAssignment(command, unitId, unit->r_GlobalId, nativeFootprint);
                    return 0;
                }

                int approach, footprint;
                bool resolved, assassinMode;
                SlotlessLadderApproach slotlessRoute;
                command.SlotlessBuildingAttackMember = 0;
                command.SlotlessBuildingAttackRoute = null;
                // The resolver restores probe scratch after each query. End the batch
                // before Vanilla dispatches this member and registers it at a portal.
                BeginNativeProbeBatch();
                try
                {
                    if (outpost)
                    {
                        if (!CanClimbSlotlessLadders(unit) || CanUseAssassinClimb(unit)) return -1;
                        assassinMode = false;
                        command.Placement.OrderByLoad(command.ManualBuildingAttackApproaches.AsSpan(), pair => pair.ApproachTileId);
                        resolved = TryResolveSlotlessBuildingAttack(command, unit, unitId, out approach, out footprint, out slotlessRoute);
                    }
                    else
                        resolved = TryResolveManualBuildingAttackApproach(unitId, nativeApproach, nativeFootprint,
                            out approach, out footprint, out assassinMode, out slotlessRoute);
                }
                finally { EndNativeProbeBatch(); }
                if (!resolved)
                {
                    RecordQueueBuildingAssignment(command, unitId, unit->r_GlobalId, 0);
                    return -1;
                }

                AssignBuildingPlace(command, unitId, unit, nativeApproach, nativeFootprint,
                    ref approach, ref footprint, ref slotlessRoute);
                if (slotlessRoute != null)
                {
                    command.SlotlessBuildingAttackMember = unitId;
                    command.SlotlessBuildingAttackRoute = slotlessRoute;
                }
                frame[0] = approach;
                frame[1] = footprint;
                frame[3] = assassinMode ? 1 : 0;
                *(IntPtr*)(frame + 4) = (IntPtr)AdvanceBuildingPair(command, nativePair, nativeApproach);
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
