using BepInEx.Logging;
using APIShared;
using RedBird.Backends.NativeX64;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Core.Memory;
using RedBird.X64.Assembly;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using R3;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime : IDisposable
    {
        internal bool TryQualifySelectedGroupCursorRoute(
            AttackCursorPairScope template,
            out AttackCursorPairScope boundScope,
            out CursorGroupRouteSummary group)
        {
            boundScope = null; group = default;
            if (!ExtensionsEnabled || template == null || !TryCaptureSelectedGroup(template.PlayerId, out int[] ids, out string token)) return false;
            return TryQualifyCapturedGroupCursorRoute(template, ids, token, out boundScope, out group);
        }

        // Selection without the member rule and without a Vanilla digger (ObserveCursorTilePairFallbackSelection):
        // only the slotless ladder ground witness, never the moat/traversal witness. Without active ladders it
        // returns before capturing the selection, so such cursors stay Vanilla.
        internal bool TryQualifySelectedLadderGroundRoute(AttackCursorPairScope template,
            out AttackCursorPairScope boundScope, out CursorGroupRouteSummary group)
        {
            boundScope = null; group = default;
            if (!ExtensionsEnabled || template == null || SlotlessLadderCandidate.Runtime?.HasActiveLadders != true ||
                !TryCaptureSelectedGroup(template.PlayerId, out int[] ids, out string token)) return false;
            group.SelectionSignature = token;
            if (!TryQualifyLadderGroundWitness(template, ids, token, ref boundScope, ref group)) return false;
            boundScope.LadderGroundOnly = true;
            return true;
        }

        private bool TryQualifyCapturedGroupCursorRoute(AttackCursorPairScope template, int[] ids, string token,
            out AttackCursorPairScope boundScope, out CursorGroupRouteSummary group)
        {
            boundScope = null;
            group = default;
            group.SelectionSignature = token;
            // GRP-01: Move witnesses use exactly the click admission's member rule (ResolveMoveMember).
            if (ManualCommandsEnabled && template.FallbackKind == CursorPairFallbackKind.DirectTile &&
                TryCreateMoveRuleQuery(-1, template.PlayerId, template.TargetX, template.TargetY, null, out MoveRuleQuery query, out _))
                return TryQualifyMoveWitness(template, ids, token, ref query, out boundScope, out group);
            // Named exceptions (ManualCommandsDisabled, MoatTileTarget, InvalidTarget) keep the former witnesses below,
            // exactly like the click admission keeps the former routing for them.
            if (template.FriendlyGroundMove)
            {
                bool evaluated = TraversalEnabled &&
                    Traversal.TryQualifySelectedGroupCursorRouteTraversal(template, ids, token, ref boundScope, out group);
                if (group.AllowFallback) return true;
                // The moat topology cannot witness a wall climb to an occupied tile.
                // Keep ordinary members on the cheap path and look only for a climber.
                if (ManualCommandsEnabled && TryQualifyNativeSelection(template, ids, token, out var climbScope, out var climbGroup) &&
                    climbGroup.AllowFallback)
                {
                    boundScope = climbScope;
                    group = climbGroup;
                    return true;
                }
                // Without the member rule: a route over a slotless ladder, which the moat topology has no edge for.
                if (TryQualifyLadderGroundWitness(template, ids, token, ref boundScope, ref group)) return true;
                return evaluated || group.SelectedUnits > 0;
            }
            if (ManualCommandsEnabled && TryQualifyNativeSelection(template, ids, token, out boundScope, out group) && group.AllowFallback)
                return true;
            bool qualified = TraversalEnabled
                ? Traversal.TryQualifySelectedGroupCursorRouteTraversal(template, ids, token, ref boundScope, out group)
                : group.SelectedUnits > 0;
            // Without the member rule: a route over a slotless ladder, which the traversal witness has no edge for.
            if (!group.AllowFallback && TryQualifyLadderGroundWitness(template, ids, token, ref boundScope, ref group)) return true;
            return qualified;
        }

        internal static AttackCursorPairScope CreateCursorScopeForSnapshot(
            AttackCursorPairScope template, SelectedCursorUnitSnapshot unit)
        {
            AttackCursorPairScope scope = new AttackCursorPairScope(
                template.MapEpoch,
                unit.UnitId,
                template.PlayerId,
                unit.StartX,
                unit.StartY,
                unit.StartTileId,
                template.TargetX,
                template.TargetY,
                template.TargetTileId,
                template.FallbackKind,
                template.BuildingId,
                template.BuildingGlobalId,
                template.BuildingOwnerId,
                template.BuildingType,
                template.HoverBuildingTileId);
            scope.TargetUnitId = template.TargetUnitId;
            scope.TargetUnitGlobalId = template.TargetUnitGlobalId;
            scope.CursorPairTargetTileId = template.CursorPairTargetTileId;
            scope.FriendlyGroundMove = template.FriendlyGroundMove;
            scope.OrdinaryGroundMove = template.OrdinaryGroundMove;
            scope.FriendlyUnitId = template.FriendlyUnitId;
            scope.FriendlyUnitGlobalId = template.FriendlyUnitGlobalId;
            return scope;
        }

        internal bool TryCaptureSelectedGroup(
            int playerId, out int[] selectedUnitIds, out string signature)
        { return CaptureCursorSelection(playerId, out selectedUnitIds, out signature); }

        internal bool CursorScopeMatchesTargetTile(AttackCursorPairScope scope, int targetTileId)
        {
            if (scope.FriendlyGroundMove &&
                (!APIShared.UnitAccess.TryGetById(scope.FriendlyUnitId, out GameUnit* friendly, out _) ||
                 friendly == null || !APIShared.UnitAccess.IsReallyAlive(friendly) ||
                 friendly->r_GlobalId != scope.FriendlyUnitGlobalId ||
                 (friendly->r_ControllableForPlayerId != scope.PlayerId &&
                  (!IsFriendlyMoatGroundCursorTarget(scope.PlayerId, scope.TargetTileId) ||
                   !IsAlliedGroundOccupant(scope.PlayerId, friendly->r_ControllableForPlayerId))))) return false;
            if (scope.FallbackKind == CursorPairFallbackKind.UnitApproach)
            {
                return (scope.CursorPairTargetTileId == targetTileId ||
                        scope.TargetTileId == targetTileId) &&
                    scope.TargetUnitId > 0 &&
                    TryGetHostileLivingUnitAtTile(
                        scope.PlayerId,
                        scope.TargetX,
                        scope.TargetY,
                        scope.TargetUnitId,
                        -1,
                        out _,
                        out _) &&
                    APIShared.UnitAccess.TryGetById(
                        scope.TargetUnitId, out GameUnit* targetUnit, out _) &&
                    targetUnit != null && targetUnit->r_GlobalId == scope.TargetUnitGlobalId &&
                    targetUnit->r_CurrentTilePositionX == scope.TargetX && targetUnit->r_CurrentTilePositionY == scope.TargetY;
            }
            return scope.TargetTileId == targetTileId;
        }

        internal static bool TryGetLivingControlledCursorUnit(int id, int playerId, out GameUnit* unit) =>
            APIShared.UnitAccess.TryGetById(id, out unit, out _) && unit != null &&
            APIShared.UnitAccess.IsReallyAlive(unit) && unit->r_ControllableForPlayerId == playerId;

        internal static bool CanWitnessGroundMove(GameUnit* unit) =>
            unit->N000000DB != 0 && !IsStationarySiege((int)unit->r_UnitChimp);

        // 1811A0 and 11B520 skip types 0x28/0x29/0x3D (FORMATION_MOVEMENT_PERMISSION).
        internal static bool IsStationarySiege(int type) =>
            type == (int)eChimps.CHIMP_TYPE_TREBUCHET || type == (int)eChimps.CHIMP_TYPE_MANGONEL ||
            type == (int)eChimps.CHIMP_TYPE_BALLISTA;

        private bool IsFriendlyMoatGroundCursorTarget(int player, int tile) =>
            ManualCommandsEnabled && TraversalEnabled && IsValidTileId(tile) && IsCompletedMoatTile(tile) &&
            ResolveCompletedMoatRelationship(player, tile) == CompletedMoatRelationship.Friendly;

        private static bool IsAlliedGroundOccupant(int player, int owner) =>
            GamePlayerManagerAPI.Instance.IsPlayerIdValid(owner) && GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(player, owner);

        private bool TryGetFriendlyCursorUnit(int player, uint rawId, int targetTile, bool allowAllied,
            out int id, out uint globalId)
        {
            id = rawId > 0 && rawId <= ManualRegionAdmissionBatch.Capacity ? (int)rawId :
                GameTileManagerAPI.Instance.GetTileUnitId(targetTile);
            globalId = 0;
            if (id <= 0 || !APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null ||
                !APIShared.UnitAccess.IsReallyAlive(unit) ||
                (unit->r_ControllableForPlayerId != player &&
                 (!allowAllied || !IsAlliedGroundOccupant(player, unit->r_ControllableForPlayerId)))) return false;
            globalId = unit->r_GlobalId;
            return globalId != 0;
        }

        private bool TryBindFriendlyGroundCursor(int player, uint rawId, int targetTile, int callSite,
            int nativePermission, int commandMode, bool otherInteraction, out int id, out uint globalId)
        {
            id = 0; globalId = 0;
            bool accepted = false;
            if (callSite == 0x8F325 && nativePermission != 0 &&
                commandMode == APIShared.Internal.GroundMovePreviewEligibility.OrdinaryMoveCommandMode && !otherInteraction &&
                IsValidTileId(targetTile) && (tileFlags[targetTile] & CursorSpecialStructureTileFlagMask) == 0)
            {
                bool wet = IsCompletedMoatTile(targetTile);
                bool friendlyMoat = wet && IsFriendlyMoatGroundCursorTarget(player, targetTile);
                accepted = (!wet || friendlyMoat) &&
                    TryGetFriendlyCursorUnit(player, rawId, targetTile, friendlyMoat, out id, out globalId);
            }
            Shared.DevDiag.Count(accepted ? "manual.cursor.friendlyCandidate" : "manual.cursor.friendlyRejected");
            return accepted;
        }

        internal bool CursorStartMatchesBoundSelection(
            AttackCursorPairScope scope, int actualSelectedUnitTileId)
        {
            if (scope.GroupCursorAuthorized)
            {
                return !string.IsNullOrEmpty(scope.GroupSelectionSignature) &&
                    TryCaptureSelectedGroup(
                        scope.PlayerId, out _, out string currentSelectionSignature) &&
                    string.Equals(
                        scope.GroupSelectionSignature,
                        currentSelectionSignature,
                        StringComparison.Ordinal);
            }

            if (scope.StartTileId == actualSelectedUnitTileId)
                return true;

            // E2CA0 can receive another representative member of a mixed selection.
            // The cursor is group-wide, while the later movement hooks filter every unit.
            return TryGetSelectedVanillaDigger(
                       scope.UnitId, scope.PlayerId, out int selectedDiggerId, out GameUnit* selectedDigger) &&
                   selectedDiggerId == scope.UnitId && selectedDigger != null &&
                   GameTileManagerAPI.Instance.GetTileId(
                       selectedDigger->r_CurrentTilePositionX,
                       selectedDigger->r_CurrentTilePositionY) == scope.StartTileId;
        }

        internal bool TryGetHostileLivingUnitAtTile(
            int playerId,
            int targetX,
            int targetY,
            int requiredUnitId,
            int requiredGlobalId,
            out int targetUnitId,
            out bool occupiedByLivingUnit)
        {
            targetUnitId = -1;
            occupiedByLivingUnit = false;
            GamePlayerManagerAPI playerApi = GamePlayerManagerAPI.Instance;
            if (!playerApi.IsPlayerIdValid(playerId) || targetX < 0 || targetX >= MapWidth ||
                targetY < 0 || targetY >= MapWidth)
            {
                return false;
            }

            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            for (int unitId = requiredUnitId > 0 ? requiredUnitId : 1; unitId <= (requiredUnitId > 0 ? requiredUnitId : units.Length); unitId++)
            {
                if (requiredUnitId > 0 && unitId != requiredUnitId)
                    continue;
                if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* target, out _) ||
                    target == null || !APIShared.UnitAccess.IsReallyAlive(target) ||
                    target->r_CurrentTilePositionX != targetX ||
                    target->r_CurrentTilePositionY != targetY)
                {
                    continue;
                }
                if (requiredGlobalId >= 0 &&
                    target->r_GlobalId != unchecked((uint)requiredGlobalId))
                {
                    continue;
                }

                occupiedByLivingUnit = true;

                int targetPlayerId = target->r_ControllableForPlayerId;
                if (!playerApi.IsPlayerIdValid(targetPlayerId) || targetPlayerId == playerId ||
                    playerApi.IsPlayerAlliedTo(playerId, targetPlayerId))
                {
                    continue;
                }

                targetUnitId = unitId;
                return true;
            }

            return false;
        }

        internal readonly struct SelectedCursorUnitSnapshot
        {
            public SelectedCursorUnitSnapshot(
                int unitId, int startX, int startY, int startTileId, bool canDig)
            {
                UnitId = unitId;
                StartX = startX;
                StartY = startY;
                StartTileId = startTileId;
                CanDig = canDig;
            }

            public int UnitId { get; }
            public int StartX { get; }
            public int StartY { get; }
            public int StartTileId { get; }
            public bool CanDig { get; }
        }

    }
}
