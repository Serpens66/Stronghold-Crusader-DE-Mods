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
        internal const int FortificationChoiceRva = 0x8E207;
        private const int GroundInteractionRva = 0x8EF81;
        private const int GroundTargetVetoRva = 0x198C40;
        private const int GroundSelectionPermissionRva = 0x1811A0;
        private static readonly byte[] FortificationChoiceBytes = {
            0x80, 0xBC, 0x24, 0xE8, 0, 0, 0, 0, 0x4C, 0x63, 0xF0, 0x0F, 0x85, 0x9D, 0, 0, 0
        };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int FortificationChoiceDelegate(int buildingId, int representative);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int GroundTargetVetoDelegate(IntPtr manager, int tile);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int GroundSelectionPermissionDelegate(IntPtr manager);

        private readonly HookHandle<X64InlineHook> fortificationChoice = new HookHandle<X64InlineHook>();
        private FortificationChoiceDelegate rootedFortificationChoice;
        private GroundTargetVetoDelegate fortificationGroundVeto;
        private GroundSelectionPermissionDelegate fortificationGroundSelection;
        private int* fortificationFootprintScratch;
        private AttackCursorPairScope priorityFortificationWitness;
        private bool fortificationPriorityReady;

        private void TryInstallFortificationMovePriority(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            HookTransaction transaction = null;
            try
            {
                ValidateExactBytes(memory, FortificationChoiceRva, FortificationChoiceBytes, "fortification cursor choice before object or wall attack");
                ValidateExactBytes(memory, GroundInteractionRva,
                    new byte[] { 0x48,0x8D,0x3D,0x28,0xFE,0xFC,0x03,0x4C,0x8D,0x25,0x71,0x94,0x75,0x06 },
                    "native cursor ground interaction entry");
                ValidateExactBytes(memory, GroundTargetVetoRva, new byte[] { 0x48,0x89,0x4C,0x24,0x08,0x53 },
                    "fortification native target permission");
                ValidateExactBytes(memory, GroundSelectionPermissionRva, new byte[] { 0x44,0x8B,0x15,0xC9,0x2B,0x76,0x08 },
                    "fortification native selection permission");
                fortificationGroundVeto = Marshal.GetDelegateForFunctionPointer<GroundTargetVetoDelegate>((IntPtr)(libraryBase + GroundTargetVetoRva));
                fortificationGroundSelection = Marshal.GetDelegateForFunctionPointer<GroundSelectionPermissionDelegate>((IntPtr)(libraryBase + GroundSelectionPermissionRva));
                fortificationFootprintScratch = (int*)(libraryBase + 0x60AD508);
                rootedFortificationChoice = (building, representative) => TryChooseFortificationMove(building, representative);
                ulong callback = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(rootedFortificationChoice).ToInt64());
                transaction = CreateOwnedHookTransaction();
                transaction.AddInline(fortificationChoice, HookTarget.FromAddress(libraryBase + FortificationChoiceRva),
                    (asm, original, returnAddress) =>
                    {
                        if (original.Length != 3 || original[2].NearBranch64 != libraryBase + 0x8E2B5 ||
                            returnAddress != libraryBase + FortificationChoiceRva + (uint)FortificationChoiceBytes.Length)
                            throw new InvalidOperationException("Fortification choice displacement changed.");
                        EmitFortificationChoice(asm, original, callback, libraryBase + GroundInteractionRva);
                    }, hookSize: 14);
                CommitResult result = CommitPermanentHooks(transaction, "Fortification move priority");
                fortificationPriorityReady = result.IsCompleteSuccess && fortificationChoice.IsInstalled &&
                    fortificationChoice.ResolvedAddress == libraryBase + FortificationChoiceRva &&
                    fortificationChoice.Require().DisplacedByteCount == FortificationChoiceBytes.Length;
                if (!fortificationPriorityReady) throw new InvalidOperationException("Fortification move priority did not publish its validated span.");
            }
            catch (Exception exception)
            {
                fortificationPriorityReady = false;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_FORTIFICATION_PRIORITY_UNAVAILABLE at 0x{FortificationChoiceRva:X}: {exception.Message}");
            }
        }

        internal static void EmitFortificationChoice(Assembler asm, ReadOnlySpan<Instruction> original, ulong callback, ulong movement)
        {
            // 8E207 runs in the ordinary object's aligned frame after 18D460.
            // EAX still holds the representative. The forced attack branch bypasses this call.
            // Retain every volatile register and the incoming flags on both continuations.
            EmitSaveCommandChoiceRegisters(asm);
            asm.mov(ecx, edi);
            asm.mov(edx, eax);
            asm.mov(rax, callback);
            asm.call(rax);
            EmitRestoreCommandChoiceRegisters(asm);
            var originalAction = asm.CreateLabel();
            asm.cmp(__dword_ptr[rsp + 0x58], 0);
            asm.je(originalAction);
            EmitLeaveCommandChoiceFrame(asm);
            asm.jmp(movement);
            asm.Label(ref originalAction);
            EmitLeaveCommandChoiceFrame(asm);
            foreach (Instruction instruction in original) asm.AddInstruction(instruction);
        }

        private static void EmitSaveCommandChoiceRegisters(Assembler asm)
        {
            asm.pushfq();
            asm.sub(rsp, 0xC8);
            asm.mov(__qword_ptr[rsp + 0x20], rax);
            asm.mov(__qword_ptr[rsp + 0x28], rcx);
            asm.mov(__qword_ptr[rsp + 0x30], rdx);
            asm.mov(__qword_ptr[rsp + 0x38], r8);
            asm.mov(__qword_ptr[rsp + 0x40], r9);
            asm.mov(__qword_ptr[rsp + 0x48], r10);
            asm.mov(__qword_ptr[rsp + 0x50], r11);
            asm.movdqu(__xmmword_ptr[rsp + 0x60], xmm0);
            asm.movdqu(__xmmword_ptr[rsp + 0x70], xmm1);
            asm.movdqu(__xmmword_ptr[rsp + 0x80], xmm2);
            asm.movdqu(__xmmword_ptr[rsp + 0x90], xmm3);
            asm.movdqu(__xmmword_ptr[rsp + 0xA0], xmm4);
            asm.movdqu(__xmmword_ptr[rsp + 0xB0], xmm5);
        }

        private static void EmitRestoreCommandChoiceRegisters(Assembler asm)
        {
            asm.mov(__dword_ptr[rsp + 0x58], eax);
            asm.movdqu(xmm0, __xmmword_ptr[rsp + 0x60]);
            asm.movdqu(xmm1, __xmmword_ptr[rsp + 0x70]);
            asm.movdqu(xmm2, __xmmword_ptr[rsp + 0x80]);
            asm.movdqu(xmm3, __xmmword_ptr[rsp + 0x90]);
            asm.movdqu(xmm4, __xmmword_ptr[rsp + 0xA0]);
            asm.movdqu(xmm5, __xmmword_ptr[rsp + 0xB0]);
            asm.mov(rax, __qword_ptr[rsp + 0x20]);
            asm.mov(rcx, __qword_ptr[rsp + 0x28]);
            asm.mov(rdx, __qword_ptr[rsp + 0x30]);
            asm.mov(r8, __qword_ptr[rsp + 0x38]);
            asm.mov(r9, __qword_ptr[rsp + 0x40]);
            asm.mov(r10, __qword_ptr[rsp + 0x48]);
            asm.mov(r11, __qword_ptr[rsp + 0x50]);
        }

        private static void EmitLeaveCommandChoiceFrame(Assembler asm)
        {
            asm.lea(rsp, __qword_ptr[rsp + 0xC8]);
            asm.popfq();
        }

        // member: optional per-member precondition (WallMovePriority: Vanilla's wall type gate as a single unit);
        // the move witness then comes only from members that pass it.
        private int TryChooseFortificationMove(int buildingId, int representative, Func<int, bool> member = null)
        {
            priorityFortificationWitness = null;
            if (!fortificationPriorityReady || !ManualCommandsEnabled || representative <= 0 || nativeManualProbe ||
                manualGroundCommandMode?.Read() != APIShared.Internal.GroundMovePreviewEligibility.OrdinaryMoveCommandMode)
                return 0;
            try
            {
                GameCursorManager* cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
                if (cursor == null || cursor->r_HoverOverUnitId != 0 || cursor->r_HoverOverBuildingId != buildingId) return 0;
                int tile = unchecked((int)cursor->r_MouseTileId2);
                if (!TryReadFortificationRoof(tile, buildingId, out GameBuilding* building) ||
                    !APIShared.UnitAccess.TryGetById(representative, out GameUnit* unit, out _) ||
                    !APIShared.UnitAccess.IsReallyAlive(unit)) return 0;
                int player = unit->r_ControllableForPlayerId;
                var target = GameTileManagerAPI.Instance.GetTileVectorFromId(tile);
                if (!GamePlayerManagerAPI.Instance.IsPlayerIdValid(player) || IsForbiddenMoveDestination(player, target.X, target.Y) ||
                    !AllowsNativeFortificationMove(tile) || !TryCaptureSelectedGroup(player, out int[] ids, out string token)) return 0;
                if (member != null && (ids = Array.FindAll(ids, id => member(id))).Length == 0) return 0;

                var template = new AttackCursorPairScope(mapEpoch, representative, player,
                    unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY,
                    unchecked((int)unit->r_CurrentPositionTileId), target.X, target.Y, tile,
                    CursorPairFallbackKind.DirectTile, buildingId, building == null ? 0u : building->r_GlobalId,
                    building == null ? player : building->r_PlayerIdOwner, building == null ? default : building->r_BuildingType);
                if (!TryQualifyCapturedGroupCursorRoute(template, ids, token, out var witness, out var group) || !group.AllowFallback)
                    return 0;
                witness.QualifiedTick = CaptureCurrentGameTick();
                witness.QualifiedPlacementRevision = placementRevision;
                witness.HasCompletedGroupWitness = true;
                priorityFortificationWitness = witness;
                return 1;
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("fortification-cursor-choice", exception);
                return 0;
            }
        }

        private bool AllowsNativeFortificationMove(int tile)
        {
            var manager = (IntPtr)nativeUnitManager;
            // 198C40 uses the three 069850 footprint counters. 1811A0 uses the unit iterator.
            int count = fortificationFootprintScratch[0];
            int dx = fortificationFootprintScratch[2];
            int dy = fortificationFootprintScratch[3];
            int executing = *nativeExecutingUnitId;
            try { return fortificationGroundVeto(manager, tile) == 0 && fortificationGroundSelection(manager) != 0; }
            finally
            {
                fortificationFootprintScratch[0] = count;
                fortificationFootprintScratch[2] = dx;
                fortificationFootprintScratch[3] = dy;
                *nativeExecutingUnitId = executing;
            }
        }

        private bool TryReadFortificationRoof(int tile, int buildingId, out GameBuilding* building)
        {
            building = null;
            if (!IsValidTileId(tile) || (tileFlags[tile] & CursorSpecialStructureTileFlagMask) == 0 ||
                (tileFlags[tile] & 0x30u) != 0) return false;
            var tiles = GameTileManagerAPI.Instance;
            var point = tiles.GetTileVectorFromId(tile);
            if ((uint)point.X >= MapWidth || (uint)point.Y >= MapWidth || movementTargetAvailability[point.Y * MapWidth + point.X] == 0 ||
                tiles.GetTileBuildingId(tile) != buildingId) return false;
            if (buildingId == 0) return (tileFlags[tile] & (uint)TilePropertyFlag.IsWall) != 0;
            return APIShared.BuildingAccess.TryGetById(buildingId, out building, out _) && building != null &&
                building->r_AliveState == AliveState.IsAlive && building->r_GlobalId != 0 &&
                (IsWallStairOrRampStructure(building->r_BuildingType) || IsFortificationBuilding(building->r_BuildingType));
        }

        private bool IsFortificationRoofDestination(int tile) => IsValidTileId(tile) &&
            (tileFlags[tile] & CursorSpecialStructureTileFlagMask) != 0 &&
            TryReadFortificationRoof(tile, nativeBuildingLayer[tile], out _);

        private static bool IsFortificationBuilding(eStructs type) =>
            type == eStructs.STRUCT_TOWER || type == eStructs.STRUCT_GATEHOUSE ||
            (type >= eStructs.STRUCT_TOWER1 && type <= eStructs.STRUCT_TOWER5) ||
            (type >= eStructs.STRUCT_GATE_MAIN && type <= eStructs.STRUCT_GATE_POSTERN) ||
            (type >= eStructs.STRUCT_GATE_WOOD1A && type <= eStructs.STRUCT_GATE_STONE2B);

        private bool TryConsumeFortificationMove(out AttackCursorPairScope witness)
        {
            witness = priorityFortificationWitness;
            priorityFortificationWitness = null;
            if (witness == null || witness.MapEpoch != mapEpoch || witness.QualifiedTick != CaptureCurrentGameTick() ||
                witness.QualifiedPlacementRevision != placementRevision ||
                manualGroundCommandMode?.Read() != APIShared.Internal.GroundMovePreviewEligibility.OrdinaryMoveCommandMode)
                return false;
            GameCursorManager* cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
            if (cursor == null || cursor->r_MouseTileId2 != (uint)witness.TargetTileId || cursor->r_HoverOverUnitId != 0 ||
                cursor->r_HoverOverBuildingId != witness.BuildingId ||
                !TryReadFortificationRoof(witness.TargetTileId, witness.BuildingId, out GameBuilding* building) ||
                (building != null && (building->r_GlobalId != witness.BuildingGlobalId || building->r_PlayerIdOwner != witness.BuildingOwnerId)))
                return false;
            cursor->r_HoveringOverWall = 1;
            return true;
        }
    }
}
