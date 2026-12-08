using System;
using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        internal bool IsForbiddenMoveDestination(int player, int x, int y) =>
            EngineEnabled && RouteTileRules.HasRules && (uint)(player - 1) < 8 &&
            (uint)x < MapWidth && (uint)y < MapWidth &&
            RouteTileRules.GetEffect(x, y, player, out _) == RouteTileEffect.Forbidden;

        private bool IsForbiddenGroundCursorDestination(IntPtr selectionState, int unitId)
        {
            if (!EngineEnabled || !RouteTileRules.HasRules || selectionState != (IntPtr)nativeUnitManager ||
                manualGroundCommandMode?.Read() != APIShared.Internal.GroundMovePreviewEligibility.OrdinaryMoveCommandMode ||
                unitId <= 0 || !APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                !APIShared.UnitAccess.IsReallyAlive(unit)) return false;
            return IsForbiddenMoveDestination(unit->r_ControllableForPlayerId, *cursorTargetX, *cursorTargetY);
        }

        // Reject only a verified rule of the active engine's real group owner. This is a
        // command boundary, not a replacement target search or a change to Vanilla's APIs.
        private bool IsForbiddenMoveTarget(int tribeId, int x, int y)
        {
            try
            {
                if (!EngineEnabled || !RouteTileRules.HasRules || tribeId <= 0 || tribeId >= MaximumTribeCount ||
                    (uint)x >= MapWidth || (uint)y >= MapWidth ||
                    !GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) || tribe == null ||
                    tribe->r_AliveState != AliveState.IsAlive) return false;
                return IsForbiddenMoveDestination(tribe->r_PlayerIdOwner, x, y);
            }
            catch (Exception exception)
            {
                // Unknown context retains Vanilla. Never let a rule-read failure unwind into native code.
                ReportNativeDetourBarrier("forbidden-move-target", exception);
                return false;
            }
        }
    }
}
