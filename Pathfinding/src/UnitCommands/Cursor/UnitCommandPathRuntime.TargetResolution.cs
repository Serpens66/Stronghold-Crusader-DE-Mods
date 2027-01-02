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
        internal bool TryResolveHostileLivingUnitFromRawCursor(
            int playerId,
            uint rawUnitId,
            out int targetUnitId,
            out uint targetUnitGlobalId,
            out int targetX,
            out int targetY,
            out int targetTileId)
        {
            targetUnitId = -1;
            targetUnitGlobalId = 0;
            targetX = -1;
            targetY = -1;
            targetTileId = -1;
            GamePlayerManagerAPI playerApi = GamePlayerManagerAPI.Instance;
            if (!playerApi.IsPlayerIdValid(playerId) || rawUnitId == 0 || rawUnitId > int.MaxValue)
                return false;

            int unitId = (int)rawUnitId;
            if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* target, out _) ||
                target == null || !APIShared.UnitAccess.IsReallyAlive(target) ||
                target->r_GlobalId == 0)
            {
                return false;
            }

            int ownerId = target->r_ControllableForPlayerId;
            if (!playerApi.IsPlayerIdValid(ownerId) || ownerId == playerId ||
                playerApi.IsPlayerAlliedTo(playerId, ownerId))
            {
                return false;
            }

            int x = target->r_CurrentTilePositionX;
            int y = target->r_CurrentTilePositionY;
            if (x < 0 || x >= MapWidth || y < 0 || y >= MapWidth)
                return false;
            int tileId = GameTileManagerAPI.Instance.GetTileId(x, y);
            if (!IsValidTileId(tileId))
                return false;

            targetUnitId = unitId;
            targetUnitGlobalId = target->r_GlobalId;
            targetX = x;
            targetY = y;
            targetTileId = tileId;
            return true;
        }

        internal bool TryResolveHostileLivingBuildingFromRawCursor(
            int playerId,
            uint rawBuildingId,
            uint rawHoverBuildingTileId,
            uint rawMouseTileId2,
            uint rawMouseTileId,
            int rawMouseX,
            int rawMouseY,
            out int targetX,
            out int targetY,
            out int targetTileId,
            out BuildingCursorTarget target)
        {
            targetX = -1;
            targetY = -1;
            targetTileId = -1;
            target = default;
            GamePlayerManagerAPI playerApi = GamePlayerManagerAPI.Instance;
            if (!playerApi.IsPlayerIdValid(playerId) || rawBuildingId == 0 ||
                rawBuildingId > int.MaxValue)
            {
                return false;
            }

            int buildingId = (int)rawBuildingId;
            if (!APIShared.BuildingAccess.TryGetById(
                    buildingId, out GameBuilding* building, out _) ||
                building == null || building->r_AliveState != AliveState.IsAlive ||
                building->r_GlobalId == 0 || IsWallStairOrRampStructure(building->r_BuildingType))
            {
                return false;
            }

            int ownerId = building->r_PlayerIdOwner;
            if (!playerApi.IsPlayerIdValid(ownerId) || ownerId == playerId ||
                playerApi.IsPlayerAlliedTo(playerId, ownerId))
            {
                return false;
            }

            BuildingHoverTileSource hoverTileSource;
            if (TryResolveRawBuildingFootprintTile(
                    buildingId, building, rawHoverBuildingTileId,
                    out targetX, out targetY, out targetTileId))
            {
                hoverTileSource = BuildingHoverTileSource.BuildingTile;
            }
            else if (TryResolveRawBuildingFootprintTile(
                         buildingId, building, rawMouseTileId2,
                         out targetX, out targetY, out targetTileId))
            {
                hoverTileSource = BuildingHoverTileSource.MouseTile2;
            }
            else if (TryResolveRawBuildingFootprintTile(
                         buildingId, building, rawMouseTileId,
                         out targetX, out targetY, out targetTileId))
            {
                hoverTileSource = BuildingHoverTileSource.MouseTile;
            }
            else if (TryResolveNearestBuildingFootprintTile(
                         buildingId, building, rawMouseTileId, rawMouseX, rawMouseY,
                         out targetX, out targetY, out targetTileId))
            {
                hoverTileSource = BuildingHoverTileSource.NearestFootprint;
            }
            else
            {
                return false;
            }

            target = new BuildingCursorTarget
            {
                BuildingId = buildingId,
                GlobalId = building->r_GlobalId,
                OwnerId = ownerId,
                BuildingType = building->r_BuildingType,
                HoverTileId = targetTileId,
                HoverTileSource = hoverTileSource
            };
            return true;
        }

        internal bool TryResolveNearestBuildingFootprintTile(
            int buildingId,
            GameBuilding* building,
            uint rawMouseTileId,
            int rawMouseX,
            int rawMouseY,
            out int targetX,
            out int targetY,
            out int targetTileId)
        {
            targetX = -1;
            targetY = -1;
            targetTileId = -1;
            if (building == null)
                return false;

            int mouseX;
            int mouseY;
            if (rawMouseTileId <= int.MaxValue && IsValidTileId((int)rawMouseTileId))
            {
                // The cursor dispatcher can leave r_MouseTileX/Y at (0,0) over a sprite
                // overhang while r_MouseTileId and r_HoverOverBuildingId remain valid.
                UnmanagedVector2<ushort> mousePosition =
                    GameTileManagerAPI.Instance.GetTileVectorFromId((int)rawMouseTileId);
                mouseX = mousePosition.X;
                mouseY = mousePosition.Y;
                if (rawMouseX >= 0 && rawMouseX < MapWidth &&
                    rawMouseY >= 0 && rawMouseY < MapWidth &&
                    GameTileManagerAPI.Instance.GetTileId(rawMouseX, rawMouseY) ==
                        (int)rawMouseTileId)
                {
                    mouseX = rawMouseX;
                    mouseY = rawMouseY;
                }
            }
            else
            {
                return false;
            }

            long bestDistanceSquared = long.MaxValue;
            uint gridSize = building->r_OccupyTileGridSize;
            if (gridSize == 0 || gridSize > Shared.GameBuildingFootprint.MaximumGridSize)
                return false;
            int tileCount = checked((int)(gridSize * gridSize));
            uint* occupiedTileIds = &building->r_OccupiedTileIdsArrayBegin;
            for (int index = 0; index < tileCount; index++)
            {
                uint rawCandidateTileId = occupiedTileIds[index];
                if (rawCandidateTileId > int.MaxValue)
                    continue;
                int candidateTileId = (int)rawCandidateTileId;
                if (!IsValidTileId(candidateTileId) ||
                    GameTileManagerAPI.Instance.GetTileBuildingId(candidateTileId) != buildingId)
                    continue;
                UnmanagedVector2<ushort> candidate = GameTileManagerAPI.Instance.GetTileVectorFromId(candidateTileId);
                int x = candidate.X;
                int y = candidate.Y;

                    long deltaX = x - mouseX;
                    long deltaY = y - mouseY;
                    long distanceSquared = deltaX * deltaX + deltaY * deltaY;
                    if (distanceSquared > bestDistanceSquared ||
                        (distanceSquared == bestDistanceSquared &&
                         targetTileId >= 0 && candidateTileId >= targetTileId))
                    {
                        continue;
                    }

                    bestDistanceSquared = distanceSquared;
                    targetX = x;
                    targetY = y;
                    targetTileId = candidateTileId;
            }

            return targetTileId >= 0;
        }

        internal static string FormatBuildingHoverTileSource(BuildingHoverTileSource source)
        {
            switch (source)
            {
                case BuildingHoverTileSource.BuildingTile:
                    return "buildingTile";
                case BuildingHoverTileSource.MouseTile2:
                    return "mouse2";
                case BuildingHoverTileSource.MouseTile:
                    return "mouse";
                case BuildingHoverTileSource.NearestFootprint:
                    return "nearest-footprint";
                default:
                    return "none";
            }
        }

        internal bool TryResolveRawBuildingFootprintTile(
            int buildingId,
            GameBuilding* building,
            uint rawTileId,
            out int targetX,
            out int targetY,
            out int targetTileId)
        {
            targetX = -1;
            targetY = -1;
            targetTileId = -1;
            if (building == null || rawTileId > int.MaxValue || !IsValidTileId((int)rawTileId))
                return false;

            int candidateTileId = (int)rawTileId;
            if (GameTileManagerAPI.Instance.GetTileBuildingId(candidateTileId) != buildingId ||
                !Shared.GameBuildingFootprint.ContainsTileId(building, candidateTileId))
                return false;
            UnmanagedVector2<ushort> candidatePosition =
                GameTileManagerAPI.Instance.GetTileVectorFromId(candidateTileId);
            targetX = candidatePosition.X;
            targetY = candidatePosition.Y;
            targetTileId = candidateTileId;
            return true;
        }

        internal bool TryGetHostileLivingBuildingForCursor(
            int playerId,
            int targetTileId,
            out BuildingCursorTarget target,
            out bool wallLike)
        {
            target = default;
            wallLike = false;
            GamePlayerManagerAPI playerApi = GamePlayerManagerAPI.Instance;
            if (!playerApi.IsPlayerIdValid(playerId) || !IsValidTileId(targetTileId))
                return false;

            int hoveredBuildingId = playerApi.GetHoveredBuildingId();
            int hoverTileId = playerApi.GetHoveredBuildingTileId();
            int structureBuildingId = GameTileManagerAPI.Instance.GetTileBuildingId(targetTileId);
            int buildingId = hoveredBuildingId > 0 ? hoveredBuildingId : structureBuildingId;
            bool hoverTileBelongs = IsValidTileId(hoverTileId) && buildingId > 0 &&
                GameTileManagerAPI.Instance.GetTileBuildingId(hoverTileId) == buildingId;
            if (buildingId <= 0 ||
                (structureBuildingId != buildingId && !hoverTileBelongs) ||
                !APIShared.BuildingAccess.TryGetById(buildingId, out GameBuilding* building, out _) ||
                building == null || building->r_AliveState != AliveState.IsAlive ||
                building->r_GlobalId == 0)
            {
                return false;
            }

            eStructs buildingType = building->r_BuildingType;
            wallLike = IsWallStairOrRampStructure(buildingType);
            target = new BuildingCursorTarget
            {
                BuildingId = buildingId,
                GlobalId = building->r_GlobalId,
                OwnerId = building->r_PlayerIdOwner,
                BuildingType = buildingType,
                HoverTileId = hoverTileId
            };
            if (wallLike)
                return false;

            int ownerId = building->r_PlayerIdOwner;
            return playerApi.IsPlayerIdValid(ownerId) && ownerId != playerId &&
                !playerApi.IsPlayerAlliedTo(playerId, ownerId);
        }

        internal static bool IsWallStairOrRampStructure(eStructs buildingType) =>
            buildingType == eStructs.STRUCT_WOOD_WALL ||
            buildingType == eStructs.STRUCT_STONE_WALL ||
            buildingType == eStructs.STRUCT_CRENAL_WALL ||
            buildingType == eStructs.STRUCT_STAIRS ||
            buildingType == eStructs.STRUCT_WAS_WALL;

        private bool TryPrepareKeepMoveCursor(IntPtr selectionState, int nativeRepresentative,
            out AttackCursorPairScope witness)
        {
            witness = null;
            if (!ExtensionsEnabled || selectionState != (IntPtr)nativeUnitManager || nativeRepresentative <= 0 ||
                manualGroundCommandMode?.Read() != APIShared.Internal.GroundMovePreviewEligibility.OrdinaryMoveCommandMode)
                return false;

            var players = GamePlayerManagerAPI.Instance;
            GameCursorManager* cursor = players.GetCursorManager().Pointer;
            if (cursor == null || cursor->r_HoverOverBuildingId == 0 ||
                cursor->r_HoverOverUnitId != 0 ||
                !APIShared.UnitAccess.TryGetById(nativeRepresentative, out GameUnit* unit, out _) ||
                !APIShared.UnitAccess.IsReallyAlive(unit))
                return false;

            int requestedTile = unchecked((int)cursor->r_MouseTileId2);
            int keepId = unchecked((int)cursor->r_HoverOverBuildingId);
            int player = unit->r_ControllableForPlayerId;
            if (!TryReadKeepMoveTarget(cursor, requestedTile, keepId, out GameBuilding* keep) ||
                !TryCaptureSelectedGroup(player, out int[] ids, out string token))
                return false;
            foreach (int id in ids)
                if (APIShared.UnitAccess.TryGetById(id, out GameUnit* selected, out _) &&
                    APIShared.UnitAccess.IsReallyAlive(selected) && selected->r_ControllableForPlayerId == player &&
                    selected->r_UnitChimp == eChimps.CHIMP_TYPE_LORD)
                    return false; // Vanilla's Lord/Keep interaction follows the route check.

            // A Keep sprite reaches Vanilla's movement branch. Prefer the actual clicked
            // surface, then the native doorway of this exact Keep for an unreachable roof.
            int owner = keep->r_PlayerIdOwner;
            if (!TryQualifyKeepMoveEndpoint(nativeRepresentative, unit, keep, keepId, requestedTile, ids, token, out witness))
            {
                if (!players.IsPlayerIdValid(owner) || players.GetPlayerKeepId(owner) != keepId)
                    return false;
                var tiles = GameTileManagerAPI.Instance;
                var door = players.GetPlayerKeepDoorPosition(owner);
                if (!tiles.IsTileInsideMapBounds(door.X, door.Y))
                    return false;
                int doorTile = tiles.GetTileId(door.X, door.Y);
                if (doorTile == requestedTile ||
                    !TryQualifyKeepMoveEndpoint(nativeRepresentative, unit, keep, keepId, doorTile, ids, token, out witness))
                    return false;
            }
            witness.KeepMove = true;
            witness.CursorPairTargetTileId = requestedTile;
            witness.QualifiedTick = CaptureCurrentGameTick();
            witness.QualifiedPlacementRevision = placementRevision;
            witness.HasCompletedGroupWitness = true;
            return true;
        }

        private bool TryQualifyKeepMoveEndpoint(int unitId, GameUnit* unit, GameBuilding* keep,
            int keepId, int tile, int[] ids, string token, out AttackCursorPairScope witness)
        {
            witness = null;
            if (!IsWalkableBuildingApproachEndpoint(tile)) return false;
            var point = GameTileManagerAPI.Instance.GetTileVectorFromId(tile);
            int player = unit->r_ControllableForPlayerId;
            if (IsForbiddenMoveDestination(player, point.X, point.Y)) return false;
            var candidate = new AttackCursorPairScope(mapEpoch, unitId, player,
                unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY,
                unchecked((int)unit->r_CurrentPositionTileId), point.X, point.Y, tile,
                CursorPairFallbackKind.DirectTile, keepId, keep->r_GlobalId, keep->r_PlayerIdOwner,
                keep->r_BuildingType);
            candidate.OrdinaryGroundMove = (tileFlags[tile] & CursorSpecialStructureTileFlagMask) == 0;
            if (!TryQualifyCapturedGroupCursorRoute(candidate, ids, token, out witness, out CursorGroupRouteSummary group) ||
                !group.AllowFallback || witness == null)
                return false;
            return true;
        }

        private bool TryReadKeepMoveTarget(GameCursorManager* cursor, int rawTile, int keepId,
            out GameBuilding* keep)
        {
            keep = null;
            if (cursor == null || keepId <= 0 || cursor->r_HoverOverBuildingId != (uint)keepId ||
                !IsValidTileId(rawTile) || !TryReadLivingKeep(keepId, out keep))
                return false;
            var tiles = GameTileManagerAPI.Instance;
            int hoverTile = unchecked((int)cursor->r_HoverOverBuildingTileId);
            // Vanilla can mark the Keep roof itself as a climb surface. A separate
            // wall in front of the sprite keeps its own target and feedback.
            return tiles.GetTileBuildingId(rawTile) == keepId ||
                (cursor->r_HoveringOverWall == 0 && IsValidTileId(hoverTile) &&
                 tiles.GetTileBuildingId(hoverTile) == keepId);
        }

        private bool TryReadLivingKeep(int id, out GameBuilding* keep) =>
            APIShared.BuildingAccess.TryGetById(id, out keep, out _) && keep != null &&
            keep->r_AliveState == AliveState.IsAlive && keep->r_GlobalId != 0 &&
            keep->r_BuildingType >= eStructs.STRUCT_KEEP_ONE && keep->r_BuildingType <= eStructs.STRUCT_KEEP_FIVE;

        private bool IsKeepMoveSurface(int tile) =>
            IsValidTileId(tile) && (tileFlags[tile] & CursorSpecialStructureTileFlagMask) != 0 &&
            TryReadLivingKeep(nativeBuildingLayer[tile], out _);

        private bool TryPublishKeepMoveCursor(AttackCursorPairScope witness, int requestedTile)
        {
            GameCursorManager* cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
            if (witness.CursorPairTargetTileId != requestedTile ||
                !TryReadKeepMoveTarget(cursor, requestedTile, witness.BuildingId, out GameBuilding* keep) ||
                keep->r_GlobalId != witness.BuildingGlobalId || keep->r_PlayerIdOwner != witness.BuildingOwnerId ||
                cursor->r_MouseTileId2 != (uint)requestedTile)
                return false;
            if (witness.TargetTileId != requestedTile)
            {
                // 8F350 resumes in 8C5F0. Its movement and waypoint stagers both
                // serialize these coordinates; the separate raw sprite hit stays intact.
                cursor->r_MouseTileId2 = (uint)witness.TargetTileId;
                cursor->r_MouseTileX = (uint)witness.TargetX;
                cursor->r_MouseTileY = (uint)witness.TargetY;
                if ((tileFlags[witness.TargetTileId] & (uint)TilePropertyFlag.IsWall) == 0)
                    cursor->r_HoveringOverWall = 0;
            }
            return true;
        }

        internal bool TryValidateHostileBuildingTarget(
            int buildingId,
            uint buildingGlobalId,
            int playerId,
            out GameBuilding* building)
        {
            building = null;
            GamePlayerManagerAPI playerApi = GamePlayerManagerAPI.Instance;
            if (buildingId <= 0 || buildingGlobalId == 0 ||
                !playerApi.IsPlayerIdValid(playerId) ||
                !APIShared.BuildingAccess.TryGetById(
                    buildingId, out GameBuilding* candidate, out _) ||
                candidate == null || candidate->r_AliveState != AliveState.IsAlive ||
                candidate->r_GlobalId != buildingGlobalId ||
                IsWallStairOrRampStructure(candidate->r_BuildingType))
            {
                return false;
            }

            int ownerId = candidate->r_PlayerIdOwner;
            if (!playerApi.IsPlayerIdValid(ownerId) || ownerId == playerId ||
                playerApi.IsPlayerAlliedTo(playerId, ownerId))
            {
                return false;
            }

            building = candidate;
            return true;
        }

        internal static bool TryGetUnitAttackMoveTile(GameUnit* unit, out int tileId)
        {
            tileId = -1;
            if (unit == null || unit->r_AttackMoveToTargetTileX < 0 ||
                unit->r_AttackMoveToTargetTileX >= MapWidth ||
                unit->r_AttackMoveToTargetTileY < 0 ||
                unit->r_AttackMoveToTargetTileY >= MapWidth)
            {
                return false;
            }

            tileId = GameTileManagerAPI.Instance.GetTileId(
                unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY);
            return IsValidTileId(tileId);
        }

        internal bool IsExactBuildingContextTile(
            int buildingId, GameBuilding* building, int footprintTileId)
        {
            if (building == null || !IsValidTileId(footprintTileId) ||
                GameTileManagerAPI.Instance.GetTileBuildingId(footprintTileId) != buildingId)
            {
                return false;
            }

            // DA020 uses the StructureGrid identity and this exact flag mask. Some buildings
            // reserve valid context tiles outside their smaller record bounding rectangle.
            return (tileFlags[footprintTileId] & BuildingContextBlockingTileFlagMask) == 0;
        }

        internal bool IsValidBuildingApproachPair(
            int buildingId,
            GameBuilding* building,
            int approachTileId,
            int footprintTileId)
        {
            if (!IsExactBuildingContextTile(buildingId, building, footprintTileId) ||
                !IsValidTileId(approachTileId))
            {
                return false;
            }

            // StructureGrid also reserves surrounding tiles for some buildings. Those tiles
            // remain valid movement endpoints when Vanilla's native occupancy mask exposes at
            // least one traversable direction; the Assassin fix uses the same distinction.
            ushort approachBuildingId =
                GameTileManagerAPI.Instance.GetTileBuildingId(approachTileId);
            if (approachBuildingId != 0 && nativeMovementMasks[approachTileId] == 0)
                return false;

            UnmanagedVector2<ushort> approach =
                GameTileManagerAPI.Instance.GetTileVectorFromId(approachTileId);
            UnmanagedVector2<ushort> footprint =
                GameTileManagerAPI.Instance.GetTileVectorFromId(footprintTileId);
            int approachX = approach.X;
            int approachY = approach.Y;
            int footprintX = footprint.X;
            int footprintY = footprint.Y;
            if (approachX < 0 || approachX >= MapWidth || approachY < 0 ||
                approachY >= MapWidth ||
                GameTileManagerAPI.Instance.GetTileId(approachX, approachY) != approachTileId ||
                Math.Abs(approachX - footprintX) + Math.Abs(approachY - footprintY) != 1)
            {
                return false;
            }

            return IsWalkableBuildingApproachEndpoint(approachTileId);
        }

        internal bool IsWalkableBuildingApproachEndpoint(int tileId)
        {
            if (!IsValidTileId(tileId))
                return false;
            UnmanagedVector2<ushort> position =
                GameTileManagerAPI.Instance.GetTileVectorFromId(tileId);
            int x = position.X;
            int y = position.Y;
            if (x < 0 || x >= MapWidth || y < 0 || y >= MapWidth ||
                GameTileManagerAPI.Instance.GetTileId(x, y) != tileId ||
                movementTargetAvailability[y * MapWidth + x] == 0)
            {
                return false;
            }

            ushort reservedByBuilding = GameTileManagerAPI.Instance.GetTileBuildingId(tileId);
            if (reservedByBuilding != 0)
                return nativeMovementMasks[tileId] != 0;
            return IsOrdinaryGroundCandidate(tileId);
        }

        // Candidate filter only. Callers still check occupancy, reachability,
        // owner permissions and any contact-specific height constraints.
        internal bool IsOrdinaryGroundCandidate(int tileId)
        {
            uint flags = tileFlags[tileId];
            if ((flags & CursorSpecialStructureTileFlagMask) != 0) return false;
            if ((flags & TerrainLandMarker) != 0) return true;

            // Hill ground can lack IsLand. D86F0 still builds directions for it,
            // and DA590 follows those edges. Require a live ground component and
            // directions before the caller checks the route for this member.
            return (flags & (CompletedMoatTileFlag | MovementBlockedLowTileFlagMask)) == 0 &&
                pathRegionGrid[tileId] > 0 && nativeMovementMasks[tileId] != 0;
        }

    }
}
