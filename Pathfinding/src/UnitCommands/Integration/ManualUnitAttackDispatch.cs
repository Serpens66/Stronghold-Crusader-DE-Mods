using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
        private const int RallyReplacement = 1 << 29;
        private const int MovingAttackReplacement = 1 << 30;
        private const int MovingAttackIteratorOffset = 0x78;
        private const int MovingAttackIteratorMarkerOffset = 0x44; // Zero high dword of the tribe byte offset.
        private const int ManualUnitAttackPredictionRva = 0x118310, ManualUnitAttackPredictionBytes = 0x28C;
        private const int ManualUnitAttackFilterRva = 0x11EBE6, ManualUnitAttackChoiceRva = 0x11EF87,
            ManualUnitAttackModeRva = 0x11F052, ManualUnitAttackNextMemberRva = 0x11F11D;
        private readonly HookHandle<X64InlineHook> manualUnitAttackFilter = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualUnitAttackChoice = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualUnitAttackMode = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualUnitAttackNextMember = new HookHandle<X64InlineHook>();
        private bool manualUnitAttackReady;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int ManualUnitAttackMemberDelegate(int unitId, int operation, int* nativeCandidate, ulong targetIdentity);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void ManualUnitAttackPredictionDelegate(IntPtr tribes, int leader, int target, int* x, int* y);
        private ManualUnitAttackPredictionDelegate predictManualUnitAttack;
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
                    (asm, original) => EmitManualUnitAttackChoice(asm, original, callback, libraryBase + ManualUnitAttackNextMemberRva));
                AddManualUnitAttackAdapter(memory, transaction, manualUnitAttackMode, libraryBase, ManualUnitAttackModeRva,
                    new byte[] { 0xE8,0xC9,0x87,0xFF,0xFF, 0x85,0xC0, 0xB8,1,0,0,0, 0x74,8 },
                    (asm, original) => EmitManualUnitAttackMode(asm, original, callback));
                AddManualUnitAttackAdapter(memory, transaction, manualUnitAttackNextMember, libraryBase, ManualUnitAttackNextMemberRva,
                    new byte[] { 0x48,0x8B,0x44,0x24,0x40, 0x42,0x0F,0xBF,0x44,0x20,0x5C, 0x44,0x3B,0xC8 },
                    EmitManualUnitAttackNextMember);

                CommitResult result = CommitPermanentHooks(transaction, "Manual unit attack dispatch");
                manualUnitAttackReady = result.IsCompleteSuccess && manualUnitAttackFilter.IsInstalled &&
                    manualUnitAttackChoice.IsInstalled && manualUnitAttackMode.IsInstalled && manualUnitAttackNextMember.IsInstalled;
                if (!manualUnitAttackReady) throw new InvalidOperationException("Manual unit attack dispatch did not publish all adapters.");
                BindManualUnitAttackPrediction(memory, libraryBase);
            }
            catch (Exception exception)
            {
                manualUnitAttackReady = false;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_MANUAL_UNIT_ATTACK_UNAVAILABLE: {exception.Message}");
            }
        }

        private void BindManualUnitAttackPrediction(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            // Validate the entire leaf, including its noncontiguous unwind ranges. It fills
            // two int outputs and otherwise only reads the target route and tribe pace.
            const string reference = "A97B053750F6C0823C1AF591EC43690A513CA54489C92E5536A877C75C6EF2D6";
            try
            {
                IntPtr entry = (IntPtr)(long)(libraryBase + ManualUnitAttackPredictionRva);
                var live = new ReadOnlySpan<byte>(entry.ToPointer(), ManualUnitAttackPredictionBytes);
                using var sha = SHA256.Create();
                if (!live.SequenceEqual(memory.Slice(ManualUnitAttackPredictionRva, ManualUnitAttackPredictionBytes)) ||
                    BitConverter.ToString(sha.ComputeHash(live.ToArray())).Replace("-", "") != reference)
                {
                    Shared.DebugLogHelper.LogError(log, "PATHFINDING_MOVING_UNIT_ATTACK_UNAVAILABLE: native prediction leaf changed.");
                    return;
                }
                predictManualUnitAttack = Marshal.GetDelegateForFunctionPointer<ManualUnitAttackPredictionDelegate>(entry);
            }
            catch (Exception exception)
            {
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_MOVING_UNIT_ATTACK_UNAVAILABLE: {exception.Message}");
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
            asm.xor(r8d, r8d);
            EmitCallBoundManualUnitAttackMember(asm, callback);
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
            asm.mov(r8, r15);
            EmitCallBoundManualUnitAttackMember(asm, callback);
            EmitRestoreCommandChoiceRegisters(asm);
            var replay = asm.CreateLabel();
            var rejected = asm.CreateLabel();
            var accepted = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.je(replay);
            asm.jl(rejected);
            asm.mov(ebp, __dword_ptr[rsp + 0x58]);
            var convert = asm.CreateLabel();
            asm.test(ebp, MovingAttackReplacement);
            asm.jz(convert);
            asm.and(ebp, ~MovingAttackReplacement);
            // Only a native choice consumes a native candidate. Restore this cursor
            // after the score-1 tail, where Fixes may suppress the stock +12.
            asm.mov(__qword_ptr[rsp + CommandChoiceFrameSize + MovingAttackIteratorOffset], r15);
            asm.mov(__dword_ptr[rsp + CommandChoiceFrameSize + MovingAttackIteratorMarkerOffset], 1);
            asm.Label(ref convert);
            var contact = asm.CreateLabel();
            asm.test(ebp, RallyReplacement);
            asm.jz(contact);
            asm.and(ebp, ~RallyReplacement);
            EmitLeaveCommandChoiceFrame(asm);
            // Reuse the audited native zero-action branch (11EFE1) with a synthetic tile.
            for (int i = 3; i < original.Length - 2; i++)
            {
                Instruction reused = original[i];
                reused.IP = 0;
                asm.AddInstruction(reused);
            }
            asm.jmp(original[original.Length - 1].NearBranchTarget);
            asm.Label(ref contact);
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
            asm.xor(r8d, r8d);
            EmitCallBoundManualUnitAttackMember(asm, callback);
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

        private static void EmitManualUnitAttackNextMember(Assembler asm, ReadOnlySpan<Instruction> original)
        {
            var replay = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + MovingAttackIteratorMarkerOffset], 0);
            asm.je(replay);
            asm.mov(r15, __qword_ptr[rsp + MovingAttackIteratorOffset]);
            asm.mov(__dword_ptr[rsp + MovingAttackIteratorMarkerOffset], 0);
            asm.Label(ref replay);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        private static void EmitCallBoundManualUnitAttackMember(Assembler asm, ulong callback)
        {
            // The Extender Pre event can change both target arguments before calling native.
            asm.mov(r9d, r14d);
            asm.mov(eax, __dword_ptr[rsp + CommandChoiceFrameSize + 0xF0]);
            asm.shl(rax, 32);
            asm.or(r9, rax);
            asm.mov(rax, callback);
            asm.call(rax);
        }

        private int ResolveManualUnitAttackMember(int unitId, int operation, int* nativeCandidate, ulong targetIdentity)
        {
            AttackCommandScope command = activeAttackCommand;
            if (!manualUnitAttackReady || nativeManualProbe || command == null ||
                (command.ManualUnitAttackRoutes == null && !command.SpreadAttack) ||
                command.TargetValue1 != unchecked((int)targetIdentity) ||
                command.TargetValue2 != unchecked((int)(targetIdentity >> 32))) return 0;
            try
            {
                if (command.MapEpoch != mapEpoch) return 0;
                if (command.ManualUnitAttackRoutes?.TryGetValue(unitId, out ManualUnitAttackRoute route) != true)
                {
                    if (operation != 1 || !command.SpreadAttack ||
                        !TryReadManualAttackMember(unitId, command.TribeId, out var nativeUnit)) return 0;
                    return ChooseNativeMeleePlace(command, unitId, nativeUnit, nativeCandidate);
                }
                if (!TryReadManualAttackMember(unitId, command.TribeId, out GameUnit* unit) || route.GlobalId != unit->r_GlobalId) return 0;
                if (operation == 1 && route.PreferNative && nativeCandidate[-1] != 0)
                    return ChooseNativeMeleePlace(command, unitId, unit, nativeCandidate);
                if (operation == 1 && route.Tile > 0 && command.SpreadAttack)
                {
                    var places = command.Placement ??= new MeleePlacement();
                    if (!settings.EnableAllMeleeAttack && places.Load(route.Tile) > 0)
                    {
                        int rally = NextRallyTile(places, unit, route.Tile);
                        var wet = route.MoatPlan;
                        if (rally > 0 && BindRallyPlan(unit, rally, ref wet))
                        {
                            if (wet != null)
                                command.ManualUnitAttackRoutes[unitId] = new ManualUnitAttackRoute(route.GlobalId, rally, false, wet);
                            if (route.SlotlessRoute != null)
                            {
                                if (!IsCurrentSlotlessUnitAttack(command)) return 0;
                                var point = SHCDESE.API.GameTileManagerAPI.Instance.GetTileVectorFromId(rally);
                                command.ManualUnitAttackRoutes[unitId] = new ManualUnitAttackRoute(route.GlobalId,
                                    rally, route.SlotlessRoute.WithTarget(point.X, point.Y));
                                (command.SlotlessUnitAttackChosen ??= new HashSet<int>()).Add(unitId);
                            }
                            places.Take(rally);
                            places.Rally[unitId] = rally;
                            return rally | MovingAttackReplacement | RallyReplacement;
                        }
                    }
                    places.Take(route.Tile);
                }
                // A slotless ladder contact: only this member's first move goes to the ladder entry
                // (TryApplySlotlessAttackDestination); the attack itself stays native.
                if (operation == 1 && route.SlotlessRoute != null)
                {
                    if (!IsCurrentSlotlessUnitAttack(command)) return 0;
                    (command.SlotlessUnitAttackChosen ??= new HashSet<int>()).Add(unitId);
                    return route.Tile | MovingAttackReplacement;
                }
                if (operation == 2) return route.Climb ? 1 : 0;
                if (operation == 1 && route.MoatPlan != null) command.PublishedUnitAttackApproaches.Add(route.Tile);
                if (route.Tile == 0) return -1;
                // A member's own contact never consumes one of the leader's native slots.
                if (command.UnitAttackByRule) return route.Tile | MovingAttackReplacement;
                if (!route.MovingSupplement) return route.Tile;
                // Vanilla owns an existing placement, including the score-0 move.
                // Ordinary supplements fill only an empty native candidate slot.
                if (operation == 1 && route.PreferNative && nativeCandidate[-1] != 0) return 0;
                return route.Tile | MovingAttackReplacement;
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("manual-unit-attack-member", exception);
                return 0;
            }
        }
    }
}
