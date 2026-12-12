using System;
using APIShared;
using APIShared.Internal;
using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private const int LadderUnitAttackQueryReturn = 0x8D71D;
        private const int LadderAttackPickerArgumentRva = 0x8D54E;
        private const int LadderAttackPickedCountRva = 0x8EC064;
        private const int LadderAttackPickedIdsRva = 0x8EEF90;
        private static readonly byte[] LadderAttackPickerArguments =
        {
            0x44, 0x8B, 0x05, 0x0F, 0xEB, 0x85, 0x00, // MOV R8D, [picked count]
            0x4C, 0x8D, 0x0D, 0x34, 0x1A, 0x86, 0x00, // LEA R9, [picked IDs]
            0x41, 0xBE, 0x01, 0x00, 0x00, 0x00, 0x48, 0x8B, 0xCE, 0x41, 0x8B, 0xD6,
            0xE8, 0xA3, 0x52, 0x0F, 0x00 // CALL 182810, hostile unit picker
        };

        // The candidate owns the disabled registration and activates it only when its
        // simulation-side attack path can revalidate each actual recipient and target.
        internal bool TryBindSlotlessLadderAttackCursor(CrusaderLibraryLoadContext context,
            Func<int, int, int, int, bool> canUseLadder, out PclReachabilityRegistration registration,
            out string reason)
        {
            if (canUseLadder == null)
                throw new ArgumentNullException(nameof(canUseLadder));

            registration = null;
            if (disposed || !manualUnitAttackReady || manualGroundCommandMode == null)
            {
                reason = "The native unit-attack dispatcher or movement command mode is unavailable.";
                return false;
            }

            if (context == null || context.ModuleHandle == IntPtr.Zero ||
                context.Memory.Length < LadderAttackPickerArgumentRva + LadderAttackPickerArguments.Length ||
                !context.Memory.Slice(LadderAttackPickerArgumentRva, LadderAttackPickerArguments.Length)
                    .SequenceEqual(LadderAttackPickerArguments) || !LiveLadderAttackPickerMatches(context.ModuleHandle))
            {
                reason = "The native hostile unit picker arguments changed.";
                return false;
            }

            IntPtr module = context.ModuleHandle;
            return PclReachabilityBroker.TryRegister(PathfindingPlugin.PluginGuid, "slotless-ladder-attack-cursor", 1,
                PclReachabilityScope.DispatcherBoolean,
                (in PclReachabilityResult query) => OfferSlotlessLadderAttack(in query, module, canUseLadder),
                out registration, out reason);
        }

        private int? OfferSlotlessLadderAttack(in PclReachabilityResult query, IntPtr module,
            Func<int, int, int, int, bool> canUseLadder)
        {
            if (disposed || !query.IsDispatcherBoolean || query.NativeReturnRva != LadderUnitAttackQueryReturn ||
                query.OriginalResult != 0 || query.CurrentResult != 0 || query.Manager != nativePathManager ||
                manualGroundCommandMode?.Read() != GroundMovePreviewEligibility.OrdinaryMoveCommandMode ||
                !LiveLadderAttackPickerMatches(module))
                return null;

            // EDI holds the selected hostile ID at the call site, but this broker does
            // not expose it. With one candidate the exact ID is determined because
            // Vanilla already accepted the picker result before reaching this query.
            var image = (byte*)module;
            if (*(int*)(image + LadderAttackPickedCountRva) != 1)
                return null;

            uint picked = *(uint*)(image + LadderAttackPickedIdsRva);
            if (!TryResolveHostileLivingUnitFromRawCursor(query.Player, picked,
                    out int targetUnit, out uint targetGlobal, out int x, out int y, out int targetTile) ||
                !GameTileManagerAPI.Instance.IsTileInsideMapBounds(x, y) ||
                !UnitAccess.TryGetById(targetUnit, out GameUnit* target, out _) || target->r_GlobalId != targetGlobal ||
                target->r_CurrentPositionTileId != (uint)targetTile ||
                target->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb ||
                (tileFlags[targetTile] & (uint)TilePropertyFlag.IsWall) == 0 ||
                !TryReadFortificationRoof(targetTile, nativeBuildingLayer[targetTile], out _))
                return null;

            int destination = unchecked((short)pathRegionGrid[targetTile]);
            if (destination <= 0 || destination != query.FirstComponent ||
                !LocalSelectionAPI.TryCapture(query.Player, out var selection) || selection.Count == 0 ||
                GamePlayerManagerAPI.Instance.GetSelectedChimpsCount(query.Player) != selection.Count)
                return null;

            for (int i = 0; i < selection.Count; i++)
            {
                int id = selection[i].UnitId;
                if (!TryGetLivingControlledCursorUnit(id, query.Player, out GameUnit* unit) ||
                    unit->r_UnitHover == 0 || !IsManualUnitAttackMelee(unit->r_UnitChimp))
                    continue;

                int sourceTile = unchecked((int)unit->r_CurrentPositionTileId);
                if (!IsValidTileId(sourceTile))
                    continue;

                int source = unchecked((short)pathRegionGrid[sourceTile]);
                if (source > 0 && source != destination && canUseLadder(id, targetTile, source, destination))
                    return 1;
            }

            return null;
        }

        private static bool LiveLadderAttackPickerMatches(IntPtr module) =>
            new ReadOnlySpan<byte>((byte*)module + LadderAttackPickerArgumentRva, LadderAttackPickerArguments.Length)
                .SequenceEqual(LadderAttackPickerArguments);
    }
}

