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
        private const int ManualWallAttackCandidatesRva = 0x1206E4;
        private const int ManualWallAttackChoiceRva = 0x120AAE;
        private const int ManualWallAttackNextMemberRva = 0x120BC6;
        private const int ManualWallAttackDeferredMoveRva = 0x1203FF;
        private const int WallOrderExactFrameOffset = 0x5C;
        private const int WetWallPairFrameOffset = 0x80;
        private const int WallCursorReachabilityRva = 0xB72C0;
        private readonly HookHandle<X64InlineHook> manualWallAttackCandidates = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualWallAttackChoice = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualWallAttackNextMember = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> manualWallAttackDeferredMove = new HookHandle<X64InlineHook>();
        private RedBirdDetour<BuildingCursorReachabilityDelegate> wallCursorDetour;
        private bool manualWallAttackReady;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int PrepareWallAttackDelegate(int tribeId, int command, int targetTile);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int ChooseWetWallAttackDelegate(int unitId, int tile, int* nativePair);
        private PrepareWallAttackDelegate rootedPrepareWallAttack;
        private ChooseWetWallAttackDelegate rootedChooseWetWallAttack;
        private BuildingCursorReachabilityDelegate rootedWallCursorReachability;

        private void TryInstallManualWallAttackDispatch(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            HookTransaction transaction = null;
            try
            {
                rootedPrepareWallAttack = PrepareExactWallAttack;
                rootedChooseWetWallAttack = ChooseWetWallAttackContact;
                rootedWallCursorReachability = ObserveWallCursorReachability;
                ulong callback = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(rootedPrepareWallAttack).ToInt64());
                ulong contact = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(rootedChooseWetWallAttack).ToInt64());
                ulong saved = EnsureAttackDeferredMoveSaves();
                transaction = CreateOwnedHookTransaction();
                wallCursorDetour = AddDetour(transaction, libraryBase + WallCursorReachabilityRva, rootedWallCursorReachability);
                // 1203FF mov [rcx+rbx+748h],esi / 120406 lea r11,[image base]: the loop-1 clear of the wall
                // cases (RBP = unit ID, RCX = row); see EmitAttackDeferredMoveSave.
                AddManualUnitAttackAdapter(memory, transaction, manualWallAttackDeferredMove, libraryBase, ManualWallAttackDeferredMoveRva,
                    new byte[] { 0x89,0xB4,0x19,0x48,0x07,0x00,0x00, 0x4C,0x8D,0x1D,0xF3,0xFB,0xED,0xFF },
                    (asm, original) => EmitAttackDeferredMoveSave(asm, original, saved, rcx, rbp));
                AddManualUnitAttackAdapter(memory, transaction, manualWallAttackCandidates, libraryBase, ManualWallAttackCandidatesRva,
                    new byte[] { 0x39,0x35,0xBE,0x82,0xFA,0x05, 0x0F,0x84,0x30,0x14,0x00,0x00,
                        0x48,0x8B,0x44,0x24,0x40 },
                    (asm, original) => EmitManualWallAttackCandidates(asm, original, callback));
                AddManualUnitAttackAdapter(memory, transaction, manualWallAttackChoice, libraryBase, ManualWallAttackChoiceRva,
                    new byte[] { 0x4D,0x63,0x47,0xFC, 0x45,0x85,0xC0, 0x0F,0x84,0x0B,0x01,0x00,0x00,
                        0x4B,0x0F,0xBF,0x94,0x42,0xA4,0xE2,0xAA,0x03 },
                    (asm, original) => EmitManualWallAttackChoice(asm, original, contact, libraryBase + ManualWallAttackNextMemberRva, saved));
                AddManualUnitAttackAdapter(memory, transaction, manualWallAttackNextMember, libraryBase, ManualWallAttackNextMemberRva,
                    new byte[] { 0x48,0x8B,0xAC,0x24,0xD0,0x00,0x00,0x00, 0x48,0x8B,0x44,0x24,0x40,
                        0x44,0x8B,0xAC,0x24,0xE8,0x00,0x00,0x00 }, EmitWetWallAttackNextMember);
                CommitResult result = CommitPermanentHooks(transaction, "Manual wall attack dispatch");
                ValidatePublishedCommandHooks(transaction);
                manualWallAttackReady = result.IsCompleteSuccess && wallCursorDetour.Committed && manualWallAttackCandidates.IsInstalled &&
                    manualWallAttackChoice.IsInstalled && manualWallAttackNextMember.IsInstalled && manualWallAttackDeferredMove.IsInstalled;
                if (!manualWallAttackReady) throw new InvalidOperationException("Wall attack adapters were not published together.");
            }
            catch (Exception exception)
            {
                manualWallAttackReady = false;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_MANUAL_WALL_ATTACK_UNAVAILABLE: {exception.Message}");
            }
        }

        private static void EmitManualWallAttackCandidates(Assembler asm, ReadOnlySpan<Instruction> original, ulong callback)
        {
            EmitSaveCommandChoiceRegisters(asm);
            asm.mov(ecx, edi);
            asm.mov(edx, r12d);
            asm.mov(r8d, r14d);
            asm.mov(rax, callback);
            asm.call(rax);
            // Both native candidate consumers have finished using the source-region scratch.
            asm.mov(__dword_ptr[rsp + CommandChoiceFrameSize + WallOrderExactFrameOffset], eax);
            EmitRestoreCommandChoiceRegisters(asm);
            EmitLeaveCommandChoiceFrame(asm);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        private static void EmitManualWallAttackChoice(Assembler asm, ReadOnlySpan<Instruction> original, ulong callback, ulong nextMember,
            ulong saved)
        {
            var dry = asm.CreateLabel();
            var replay = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + WallOrderExactFrameOffset], 2);
            asm.jne(dry);
            EmitSaveCommandChoiceRegisters(asm);
            asm.mov(ecx, r13d);
            asm.mov(edx, r14d);
            asm.mov(r8, r15);
            asm.mov(rax, callback);
            asm.call(rax);
            EmitRestoreCommandChoiceRegisters(asm);
            var noWetContact = asm.CreateLabel();
            var rejected = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.je(noWetContact);
            asm.jl(rejected);
            // These wall-loop locals are unused after the consumer. Native publication
            // receives the full pair and the subsequent member sees its original iterator.
            int pair = CommandChoiceFrameSize + WetWallPairFrameOffset;
            asm.mov(r8d, __dword_ptr[rsp + 0x58]);
            asm.mov(__dword_ptr[rsp + pair], r8d);
            asm.mov(__dword_ptr[rsp + pair + 4], r14d);
            asm.mov(__qword_ptr[rsp + pair + 16], r15);
            asm.lea(r15, __qword_ptr[rsp + pair + 4]);
            EmitLeaveCommandChoiceFrame(asm);
            asm.jmp(replay);
            // The member keeps its order: no pair is consumed and its deferred move returns (GRP-01).
            // R13 = member ID; 120BC6 reloads RBP and RAX.
            asm.Label(ref rejected);
            EmitLeaveCommandChoiceFrame(asm);
            EmitAttackDeferredMoveRestore(asm, saved, r13, rbp);
            asm.jmp(nextMember);
            asm.Label(ref noWetContact);
            EmitLeaveCommandChoiceFrame(asm);
            asm.Label(ref dry);
            asm.cmp(__dword_ptr[rsp + WallOrderExactFrameOffset], 0);
            asm.je(replay);
            asm.cmp(__dword_ptr[r15], r14d);
            asm.je(replay);
            // A pair of another wall tile: the mod skips a member Vanilla would order, so it is excluded and
            // keeps its deferred move. An empty entry (tile 0) is Vanilla's own skip and keeps Vanilla's clear.
            asm.cmp(__dword_ptr[r15 - 4], 0);
            asm.je(nextMember);
            EmitAttackDeferredMoveRestore(asm, saved, r13, rbp);
            asm.jmp(nextMember);
            asm.Label(ref replay);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        private static void EmitWetWallAttackNextMember(Assembler asm, ReadOnlySpan<Instruction> original)
        {
            var native = asm.CreateLabel();
            asm.lea(rax, __qword_ptr[rsp + WetWallPairFrameOffset + 16]);
            asm.cmp(r15, rax);
            asm.jne(native);
            asm.mov(r15, __qword_ptr[rax]);
            asm.Label(ref native);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        private int PrepareExactWallAttack(int tribeId, int command, int targetTile)
        {
            if (!manualWallAttackReady || disposed || nativeManualProbe || (!ManualCommandsEnabled && !TraversalEnabled) ||
                !IsWallAttackCommand((TribeAICommand)command) ||
                !IsValidTileId(targetTile) || nativePathManager == IntPtr.Zero) return 0;
            try
            {
                var players = GamePlayerManagerAPI.Instance;
                if (!GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) || tribe == null ||
                    !players.IsPlayerIdValid(tribe->r_PlayerIdOwner) ||
                    (!APIShared.GameModes.GameModeHelper.IsMapEditor() && players.IsAIPlayer(tribe->r_PlayerIdOwner))) return 0;

                // Keep the command's exact tile even when DC3C0 found targets on nearby segments.
                // A zero first footprint would also stop native ranged and special parts of the order.
                byte* manager = (byte*)nativePathManager;
                bool wet = TryPrepareWetWallAttack(tribeId, command, targetTile, tribe->r_PlayerIdOwner, manager);
                if (!wet && !ManualCommandsEnabled) return 0;
                KeepExactWallAttackCandidates(manager, targetTile);
                WetWallAttackScope scope = wetWallAttack;
                // Mode 2 routes every member through ChooseWetWallAttackContact (GRP-01).
                if (!ManualCommandsEnabled || scope == null || scope.Tribe != tribeId || (int)scope.Command != command ||
                    scope.Epoch != mapEpoch || scope.Tile != targetTile)
                {
                    if (wet) OpenWallAttackLoop(manager, scope);
                    return wet ? 2 : 1;
                }
                PrepareDryWallAttackMembers(scope, tribe, targetTile);
                OpenWallAttackLoop(manager, scope);
                return 2;
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("manual-wall-attack-candidates", exception);
                return 0;
            }
        }

        private static void KeepExactWallAttackCandidates(byte* manager, int targetTile)
        {
            int write = 0;
            for (int i = 0; i < VanillaAttackFloodResultCapacity; i++)
            {
                byte* entry = manager + PathManagerFloodResultTileOffset + i * PathManagerFloodResultStride;
                int approach = *(int*)(entry + BuildingCandidateApproachTileOffset);
                if (approach == 0) break;
                if (*(int*)(entry + BuildingCandidateFootprintTileOffset) != targetTile) continue;
                if (write != i)
                    WriteBuildingApproachCandidate(manager, write,
                        new BuildingApproachCandidate(approach, targetTile, *(int*)(entry + BuildingCandidateScoreOffset)));
                write++;
            }
            if (write > 0 && write < VanillaAttackFloodResultCapacity)
                WriteBuildingApproachCandidate(manager, write, default);
        }
    }
}
