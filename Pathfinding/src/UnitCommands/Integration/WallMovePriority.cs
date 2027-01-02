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
    // BEF-07/GRP-01 on a wall crest (building 0). FBCB9319, MOVE_COMMAND_RELEASE.md "2026-12-12: wall-hover
    // branch": the ordinary wall hover (0x8E1E6 -> 0x8E62F) never reaches FortificationMovePriority (0x8E207).
    // After the representative 0x18D460 (siege engines before melee), unless all selected units are
    // ladder-capable (0x182750) and not (Ctrl && !overTopHalf), 0x8E8A8 tests the representative type
    // against 0x0C00018010000000 (Knight 0x1C, Catapult 0x27, Trebuchet 0x28, siege tower 0x3A, ram 0x3B);
    // a type in the mask skips the only move query (0xE2610 mode 0 at 0x8E8EA). A Trebuchet representative
    // thus turns the click into a wall attack although selected Macemen could climb (series 25 g9).
    // The hook at 0x8E8A8 lets the member rule decide like a single selection: the move proceeds (0x8EF78,
    // the continuation of Vanilla's successful mode-0 query) when one member would pass Vanilla's type gate
    // as a single unit and has a move witness of the member rule; otherwise the original instructions run.
    //
    // A selection with any ladderman (0x18DBB0 at 0x8E72B) never gets that far: 0x8E734 offers only the placing of a
    // ladder at a foreign wall. Laddermen that a mod lets climb (LadderClimbers) choose like melee troops: over the
    // upper half of the wall without Ctrl they walk up when one of them has a move witness, otherwise they place.
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        internal const int LaddermanWallRva = 0x8E734;
        private const int LaddermanWallResumeRva = 0x8E742, OverTopHalfRva = 0x2D4D78;
        // TEST EAX,EAX; JZ 8E77E; then the hooked MOVSXD RAX,[tile]; LEA RDI,[tile manager]. Entered only by the
        // fall-through from 0x8E732; a byte-wise rel8/rel32 scan found no edge into the span (25.12.2026).
        private static readonly byte[] LaddermanWallBytes =
            { 0x48, 0x63, 0x05, 0xFD, 0x36, 0x98, 0x03, 0x48, 0x8D, 0x3D, 0x6E, 0x06, 0xFD, 0x03 };
        private static readonly byte[] LaddermanWallGateBytes = { 0x85, 0xC0, 0x74, 0x4A };
        private readonly HookHandle<X64InlineHook> laddermanWallChoice = new HookHandle<X64InlineHook>();
        private WallMoveChoiceDelegate rootedLaddermanWallChoice;
        private bool laddermanWallReady;

        internal const int WallTypeGateRva = 0x8E8A8;
        internal const int WallTypeGateResumeRva = 0x8E8B7;
        internal const int WallTypeGateNotMaskedRva = 0x8E8C7;
        internal const int WallMoveQueryAcceptedRva = 0x8EF78;
        private const ulong WallTypeGateMask = 0x0C00018010000000UL;
        private const int WallTypeGateHighestMaskType = 0x3B;
        // MOVSX RAX,[RSI+R12+6E6]; CMP AX,3B; JA 8E8C7. Only incoming edge 0x8E843 (and the fall-through
        // from 0x8E8A0); a byte-wise rel8/rel32 scan found no edge into the interior (12.12.2026).
        private static readonly byte[] WallTypeGateBytes =
            { 0x4A, 0x0F, 0xBF, 0x84, 0x26, 0xE6, 0x06, 0x00, 0x00, 0x66, 0x83, 0xF8, 0x3B, 0x77, 0x10 };
        private static readonly byte[] WallTypeGateMaskBytes =
            { 0x49, 0xB8, 0x00, 0x00, 0x00, 0x10, 0x80, 0x01, 0x00, 0x0C, 0x49, 0x0F, 0xA3, 0xC0, 0x72, 0x30 };
        private static readonly byte[] WallMoveQueryAcceptedBytes = { 0x48, 0x8D, 0x3D, 0x31, 0xFE, 0xFC, 0x03, 0xEB, 0x0E };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int WallMoveChoiceDelegate(int overTopHalf, int ctrl, int representative);

        private readonly HookHandle<X64InlineHook> wallMoveChoice = new HookHandle<X64InlineHook>();
        private WallMoveChoiceDelegate rootedWallMoveChoice;
        private bool wallMovePriorityReady;

        private void TryInstallWallMovePriority(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            HookTransaction transaction = null;
            try
            {
                // Uses FortificationMovePriority's witness, ground veto and consumer at 0x8F325.
                if (!fortificationPriorityReady)
                    throw new InvalidOperationException("The fortification move priority is unavailable.");
                ValidateExactBytes(memory, WallTypeGateRva, WallTypeGateBytes, "wall hover representative type gate");
                ValidateExactBytes(memory, WallTypeGateResumeRva, WallTypeGateMaskBytes, "wall hover type mask");
                ValidateExactBytes(memory, WallMoveQueryAcceptedRva, WallMoveQueryAcceptedBytes, "wall hover accepted move query");
                rootedWallMoveChoice = TryChooseWallMove;
                ulong callback = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(rootedWallMoveChoice).ToInt64());
                transaction = CreateOwnedHookTransaction();
                transaction.AddInline(wallMoveChoice, HookTarget.FromAddress(libraryBase + WallTypeGateRva),
                    (asm, original, returnAddress) =>
                    {
                        if (original.Length != 3 || original[2].NearBranch64 != libraryBase + WallTypeGateNotMaskedRva ||
                            returnAddress != libraryBase + WallTypeGateResumeRva)
                            throw new InvalidOperationException("Wall type gate displacement changed.");
                        EmitWallMoveChoice(asm, original, callback, libraryBase + WallMoveQueryAcceptedRva);
                    }, hookSize: 14);
                CommitResult result = CommitPermanentHooks(transaction, "Wall move priority");
                wallMovePriorityReady = result.IsCompleteSuccess && wallMoveChoice.IsInstalled &&
                    wallMoveChoice.ResolvedAddress == libraryBase + WallTypeGateRva &&
                    wallMoveChoice.Require().DisplacedByteCount == WallTypeGateBytes.Length;
                if (!wallMovePriorityReady) throw new InvalidOperationException("Wall move priority did not publish its validated span.");
            }
            catch (Exception exception)
            {
                wallMovePriorityReady = false;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_WALL_MOVE_PRIORITY_UNAVAILABLE at 0x{WallTypeGateRva:X}: {exception.Message}");
            }
        }

        private void TryInstallLaddermanWallMove(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            HookTransaction transaction = null;
            try
            {
                if (!fortificationPriorityReady)
                    throw new InvalidOperationException("The fortification move priority is unavailable.");
                ValidateExactBytes(memory, LaddermanWallRva - LaddermanWallGateBytes.Length, LaddermanWallGateBytes, "wall hover ladderman gate");
                ValidateExactBytes(memory, LaddermanWallRva, LaddermanWallBytes, "wall hover ladder placing");
                ValidateExactBytes(memory, WallMoveQueryAcceptedRva, WallMoveQueryAcceptedBytes, "wall hover accepted move query");
                rootedLaddermanWallChoice = TryChooseLaddermanWallMove;
                ulong callback = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(rootedLaddermanWallChoice).ToInt64());
                transaction = CreateOwnedHookTransaction();
                transaction.AddInline(laddermanWallChoice, HookTarget.FromAddress(libraryBase + LaddermanWallRva),
                    (asm, original, returnAddress) =>
                    {
                        if (original.Length != 2 || !original[0].IsIPRelativeMemoryOperand || !original[1].IsIPRelativeMemoryOperand ||
                            returnAddress != libraryBase + LaddermanWallResumeRva)
                            throw new InvalidOperationException("Ladderman wall gate displacement changed.");
                        EmitLaddermanWallChoice(asm, original, callback, libraryBase + OverTopHalfRva, libraryBase + WallMoveQueryAcceptedRva);
                    }, hookSize: 14);
                CommitResult result = CommitPermanentHooks(transaction, "Ladderman wall move");
                laddermanWallReady = result.IsCompleteSuccess && laddermanWallChoice.IsInstalled &&
                    laddermanWallChoice.ResolvedAddress == libraryBase + LaddermanWallRva &&
                    laddermanWallChoice.Require().DisplacedByteCount == LaddermanWallBytes.Length;
                if (!laddermanWallReady) throw new InvalidOperationException("Ladderman wall move did not publish its validated span.");
            }
            catch (Exception exception)
            {
                laddermanWallReady = false;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_LADDERMAN_WALL_MOVE_UNAVAILABLE at 0x{LaddermanWallRva:X}: {exception.Message}");
            }
        }

        internal static void EmitLaddermanWallChoice(Assembler asm, ReadOnlySpan<Instruction> original, ulong callback,
            ulong overTopHalf, ulong movement)
        {
            // The frame of 0x8E8A8, before Vanilla loads the two inputs: Ctrl lies at [RSP+0xE8], here below the saved
            // flags and registers. R14 = representative, R12 = unit manager; RAX and RDI are written by the original.
            EmitSaveCommandChoiceRegisters(asm);
            asm.mov(rax, overTopHalf);
            asm.movzx(ecx, __byte_ptr[rax]);
            asm.movzx(edx, __byte_ptr[rsp + 0xE8 + 0xD0]);
            asm.mov(r8d, r14d);
            asm.mov(rax, callback);
            asm.call(rax);
            EmitRestoreCommandChoiceRegisters(asm);
            var placing = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.je(placing);
            EmitLeaveCommandChoiceFrame(asm);
            asm.jmp(movement);
            asm.Label(ref placing);
            EmitLeaveCommandChoiceFrame(asm);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        private int TryChooseLaddermanWallMove(int overTopHalf, int ctrl, int representative)
        {
            if (!laddermanWallReady || overTopHalf == 0 || ctrl != 0) return 0;
            try
            {
                return TryChooseFortificationMove(0, representative, id =>
                    APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit->r_UnitChimp == eChimps.CHIMP_TYPE_LADDERMAN &&
                    APIShared.Pathfinding.UnitPathTraits.CanUnitUseConnection(unit->r_GlobalId, unit->r_UnitChimp, PathConnectionClass.LadderClimb));
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("ladderman-wall-cursor-choice", exception);
                return 0;
            }
        }

        internal static void EmitWallMoveChoice(Assembler asm, ReadOnlySpan<Instruction> original, ulong callback, ulong movement)
        {
            // 0x8E8A8 lies in 0x8C5F0's aligned frame like 0x8E207. CL = overTopHalf (0x2D4D78), DL = Ctrl
            // ([RSP+0xE8]), R14 = representative from 0x18D460, RSI = R14 * 0x490, R12 = unit manager.
            // Every volatile register and the incoming flags are kept on both continuations.
            EmitSaveCommandChoiceRegisters(asm);
            asm.movzx(ecx, cl);
            asm.movzx(edx, dl);
            asm.mov(r8d, r14d);
            asm.mov(rax, callback);
            asm.call(rax);
            EmitRestoreCommandChoiceRegisters(asm);
            var originalGate = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.je(originalGate);
            EmitLeaveCommandChoiceFrame(asm);
            asm.jmp(movement);
            asm.Label(ref originalGate);
            EmitLeaveCommandChoiceFrame(asm);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        // Vanilla's wall gate for a selection of this single unit: ladder-capable types reach the mode-1 query
        // unless Ctrl is held off the upper half; other types need the mode-0 query (not in the mask, Ctrl up,
        // overTopHalf).
        internal static bool PassesWallTypeGateAlone(int type, bool ladderCapable, bool overTopHalf, bool ctrl) =>
            ladderCapable ? overTopHalf || !ctrl :
            overTopHalf && !ctrl && !(type <= WallTypeGateHighestMaskType && ((WallTypeGateMask >> type) & 1) != 0);

        private int TryChooseWallMove(int overTopHalf, int ctrl, int representative)
        {
            if (!wallMovePriorityReady) return 0;
            try
            {
                GameCursorManager* cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
                if (cursor == null || cursor->r_HoverOverBuildingId != 0) return 0;
                bool top = overTopHalf != 0, control = ctrl != 0;
                // The move witness only for members Vanilla's gate admits as a single selection.
                return TryChooseFortificationMove(0, representative, id =>
                {
                    if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _)) return false;
                    int type = (int)APIShared.Pathfinding.UnitPathTraits.GetEffectivePathfindingType(unit->r_GlobalId, unit->r_UnitChimp);
                    // Read live like 0x181E00 (via 0x182750): mods may permit further types or single variants.
                    bool ladderCapable = APIShared.Pathfinding.UnitPathTraits.CanUnitUseConnection(unit->r_GlobalId, unit->r_UnitChimp,
                        SHCDESE.Interop.Enums.PathConnectionClass.LadderClimb);
                    return PassesWallTypeGateAlone(type, ladderCapable, top, control);
                });
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("wall-cursor-choice", exception);
                return 0;
            }
        }
    }
}
