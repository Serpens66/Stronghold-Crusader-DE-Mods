using System;
using APIShared;
using APIShared.Internal;
using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // The two wall choices precede the ordinary ground decision. The gate adapter
        // forwards that final decision as a verified dispatcher query with RVA -1.
        private const int WallClimbQueryReturn = 0x8E872;
        private const int WallGroundQueryReturn = 0x8E8EF;
        private const int GroundMoveQueryReturn = 0x8F1C4;

        // Call on the Unity thread during LibraryLoaded. The ladder owner retains the
        // registration and controls its activation with the installed runtime.
        internal bool TryBindSlotlessLadderCursor(out PclReachabilityRegistration registration, out string reason) =>
            PclReachabilityBroker.TryRegister(PathfindingPlugin.PluginGuid, "slotless-ladder-move-cursor", 1,
                PclReachabilityScope.DispatcherBoolean,
                (in PclReachabilityResult query) => OfferSlotlessLadderMove(in query),
                out registration, out reason);

        private int? OfferSlotlessLadderMove(in PclReachabilityResult query)
        {
            if (disposed || !query.IsDispatcherBoolean || !IsSlotlessLadderMoveQuery(query.NativeReturnRva) ||
                query.OriginalResult != 0 || query.CurrentResult != 0 || query.Manager != nativePathManager ||
                manualGroundCommandMode?.Read() != GroundMovePreviewEligibility.OrdinaryMoveCommandMode)
                return null;
            // Without improved manual commands the ladder replaces exactly the native portal query (user decision
            // 12.12.2026, exact Vanilla): 0xE2610 admits type-1 ladder records only for mode != 0 (0xE26DD), so a
            // mode-0 query (e.g. the wall ground choice of a mixed group) keeps Vanilla's wall attack cursor.
            if (!ManualCommandsEnabled && query.Mode == 0)
                return null;

            var players = GamePlayerManagerAPI.Instance;
            GameCursorManager* cursor = players.GetCursorManager().Pointer;
            if (!players.IsPlayerIdValid(query.Player) || cursor == null || cursor->r_HoverOverUnitId != 0)
                return null;

            var tiles = GameTileManagerAPI.Instance;
            int x = *cursorTargetX, y = *cursorTargetY;
            if (!tiles.IsTileInsideMapBounds(x, y))
                return null;

            int target = tiles.GetTileId(x, y);
            if (!IsValidTileId(target) || cursor->r_MouseTileId != (uint)target ||
                (tileFlags[target] & (uint)TilePropertyFlag.IsWall) == 0 ||
                !TryReadFortificationRoof(target, nativeBuildingLayer[target], out _) ||
                IsForbiddenMoveDestination(query.Player, x, y))
                return null;

            int destination = unchecked((short)pathRegionGrid[target]);
            if (destination <= 0 || destination != query.FirstComponent ||
                !LocalSelectionAPI.TryCapture(query.Player, out var selection) || selection.Count == 0 ||
                players.GetSelectedChimpsCount(query.Player) != selection.Count)
                return null;

            // The input query may represent a different selected unit. Each candidate is decided
            // by the member rule's gate and slotless ladder stage (GRP-01: the click's own decision).
            for (int i = 0; i < selection.Count; i++)
            {
                int id = selection[i].UnitId;
                if (!TryGetLivingControlledCursorUnit(id, query.Player, out GameUnit* unit) ||
                    unit->r_UnitHover == 0 || !CanWitnessGroundMove(unit))
                    continue;
                if (WitnessSlotlessMoveMember(id, unit, query.Player, x, y))
                    return 1;
            }

            return null;
        }

        private static bool IsSlotlessLadderMoveQuery(int returnRva) =>
            returnRva == WallClimbQueryReturn || returnRva == WallGroundQueryReturn ||
            returnRva == GroundMoveQueryReturn || returnRva == -1;
    }
}

