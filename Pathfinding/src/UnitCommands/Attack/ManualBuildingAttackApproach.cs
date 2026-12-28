using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // FBCB9319: C0270 offset tables and DA020's ring counts, damage neighbours
        // and building-type height class. The runtime binds this image before use.
        private static readonly int[] BuildingAttackRingTableRvas =
        {
            0, 0x2E3FA0, 0x2E3FC0, 0x2E4000, 0x2E4060, 0x2E40E0, 0x2E4180,
            0x2E4240, 0x2E4320, 0x2E4420, 0x2E4540, 0x2E4680, 0x2E47E0, 0x2E4960
        };

        private void TrySeedManualBuildingAttackApproach(int tribeId)
        {
            bool outpost = tribeId > 0 && CurrentOutpost.Tribe == tribeId;
            if ((!outpost && !IsManualBuildingAttackDispatchEnabled(tribeId)) || nativePathManager == IntPtr.Zero)
                return;

            byte* manager = (byte*)nativePathManager;
            byte* first = manager + PathManagerFloodResultTileOffset;
            if (*(int*)(first + BuildingCandidateApproachTileOffset) > 0 &&
                *(int*)(first + BuildingCandidateFootprintTileOffset) > 0)
                return;
            if (outpost)
            {
                SeedOutpostBuildingLadder(tribeId, manager, first);
                return;
            }
            if (!TryCaptureOrderedActiveGroupUnits(nativeTribeManager, tribeId, out int[] units))
                return;

            // 11FFAC dispatches the melee loop only for a paired candidate. Supply
            // one exact witness; the per-member gate still checks every assignment.
            BeginNativeProbeBatch();
            try
            {
                foreach (int unitId in units)
                {
                    if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) || unit == null ||
                        !IsManualBuildingMelee(unit))
                        continue;
                    if (!TryResolveManualBuildingAttackApproach(unitId, 0, 0,
                        out int approach, out int footprint, out _, out _))
                        continue;
                    WriteBuildingApproachCandidate(manager, 0, new BuildingApproachCandidate(approach, footprint, 1));
                    // 123090 only consumes the approach field of its sentinel.
                    *(int*)(first + PathManagerFloodResultStride + BuildingCandidateApproachTileOffset) = 0;
                    return;
                }
            }
            finally { EndNativeProbeBatch(); }
        }

        internal static bool IsManualBuildingMelee(GameUnit* unit)
        {
            switch (unit->r_UnitChimp)
            {
                // Building commands 9 and 36 share these melee cases in 11E960.
                // The ram and other siege branches retain their native approach.
                case eChimps.CHIMP_TYPE_TUNNELER:
                case eChimps.CHIMP_TYPE_SPEARMAN:
                case eChimps.CHIMP_TYPE_PIKEMAN:
                case eChimps.CHIMP_TYPE_MACEMAN:
                case eChimps.CHIMP_TYPE_SWORDSMAN:
                case eChimps.CHIMP_TYPE_KNIGHT:
                case eChimps.CHIMP_TYPE_MONK:
                case eChimps.CHIMP_TYPE_LORD:
                case eChimps.CHIMP_TYPE_ARAB_SLAVE:
                case eChimps.CHIMP_TYPE_ARAB_ASSASIN:
                case eChimps.CHIMP_TYPE_ARAB_SWORDSMAN:
                case eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER:
                case eChimps.CHIMP_TYPE_BEDOUIN_EUNUCH:
                case eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL:
                case eChimps.CHIMP_TYPE_BEDOUIN_SAPPER:
                case eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER:
                    return true;
                default:
                    return false;
            }
        }

        internal bool TryResolveManualBuildingAttackApproach(int unitId, int nativeApproachTileId,
            int nativeFootprintTileId, out int approachTileId, out int footprintTileId, out bool assassinMode,
            out SlotlessLadderApproach slotlessRoute)
        {
            slotlessRoute = null;
            approachTileId = footprintTileId = 0;
            assassinMode = false;
            AttackCommandScope command = activeAttackCommand;
            if (disposed || command == null || command.MapEpoch != mapEpoch ||
                !IsBuildingAttackCommand(command.Command) || nativeManualProbe ||
                !APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) || unit == null ||
                unit->r_TribeId != command.TribeId || !APIShared.UnitAccess.IsReallyAlive(unit) ||
                !TryValidateHostileBuildingTarget(command.TargetValue1, unchecked((uint)command.TargetValue2),
                    unit->r_ControllableForPlayerId, out GameBuilding* building))
                return false;

            GetNativeMovementStart(unit, out int startX, out int startY);
            if ((uint)startX >= MapWidth || (uint)startY >= MapWidth) return false;
            int startTile = GameTileManagerAPI.Instance.GetTileId(startX, startY);
            if (!IsValidTileId(startTile)) return false;

            // This is the ordinary 18E1E0 gate. Its zero result also rules out the
            // first dry leg of a segmented native ladder probe.
            bool canRejectDry = cursorRejectContractReady && originalRegionPairReachability != null &&
                nativePathManager != IntPtr.Zero && activeLadderAttackProbe == null &&
                activeDirectCursorMove == null && activeDirectFillCommand == null && activeMoatWorkSelection == null &&
                CanUseVanillaRegionRejection() && !CanUseAssassinClimb(unit) && !IsCompletedMoatTile(startTile);
            command.ManualBuildingAttackPlan = null;
            var places = command.Placement ??= new MeleePlacement();
            if ((!settings.EnableAllMeleeAttack || places.Load(nativeApproachTileId) == 0) &&
                IsValidBuildingApproachPair(command.TargetValue1, building, nativeApproachTileId, nativeFootprintTileId) &&
                TryRouteToManualBuildingAttackApproach(command, unit, unitId, startTile,
                    nativeApproachTileId, nativeFootprintTileId, canRejectDry, out assassinMode))
            {
                approachTileId = nativeApproachTileId;
                footprintTileId = nativeFootprintTileId;
                return true;
            }

            // DA020 already certifies the native pair's original height checks. An
            // alternative must come from the same paired ring and pass those checks.
            command.ManualBuildingAttackApproaches ??= CaptureManualBuildingAttackApproaches(command.TargetValue1, building);
            places.OrderByLoad(command.ManualBuildingAttackApproaches.AsSpan(), pair => pair.ApproachTileId);
            foreach (BuildingApproachCandidate candidate in command.ManualBuildingAttackApproaches)
            {
                if (!TryRouteToManualBuildingAttackApproach(command, unit, unitId, startTile,
                    candidate.ApproachTileId, candidate.FootprintTileId, canRejectDry, out assassinMode))
                    continue;
                approachTileId = candidate.ApproachTileId;
                footprintTileId = candidate.FootprintTileId;
                return true;
            }
            return TryResolveSlotlessBuildingAttack(command, unit, unitId, out approachTileId,
                out footprintTileId, out slotlessRoute);
        }

        private bool TryRouteToManualBuildingAttackApproach(AttackCommandScope command, GameUnit* unit, int unitId,
            int startTile, int approach, int footprint, bool canRejectDry, out bool assassinMode)
        {
            assassinMode = false;
            if (startTile == approach)
                return true;

            RouteSurfaceClass surface = ResolveMovementSurface(unit);
            if (!IsAllowedBuildingAttackApproach(unit->r_ControllableForPlayerId, surface, approach)) return false;
            var target = GameTileManagerAPI.Instance.GetTileVectorFromId(approach);
            bool plainGround = surface == RouteSurfaceClass.Any && !APIShared.Pathfinding.RouteTileRules.HasRules &&
                pathRegionGrid[startTile] > 0 && pathRegionGrid[startTile] == pathRegionGrid[approach] &&
                ((tileFlags[startTile] | tileFlags[approach]) & (CursorSpecialStructureTileFlagMask | CompletedMoatTileFlag)) == 0;
            if (plainGround) return true;
            if ((!canRejectDry || IsNativeBuildingRegionPairPossible(command, unit, startTile, approach)) &&
                ProbeManualAdmissionPath(unitId, target.X, target.Y, out bool usedLadder))
            {
                assassinMode = CanUseAssassinClimb(unit) && !usedLadder;
                return true;
            }
            if (!TraversalEnabled || !CanDigMoat(unit)) return false;
            IntPtr tileManager = GameTileManagerAPI.Instance.GetTileManager();
            if (tileManager == IntPtr.Zero || *(int*)((byte*)tileManager + MoatRecordCountOffset) == 0)
                return false;

            var start = GameTileManagerAPI.Instance.GetTileVectorFromId(startTile);
            var plan = CreateExactAttackApproachPlan(unitId, unit, start.X, start.Y, target.X, target.Y);
            // A route over slotless ladders (route graph) is the separate last stage, TryResolveSlotlessBuildingAttack.
            if (!TryFindRequiredFriendlyCompletedMoatRouteForPlan(plan, exactTarget: true,
                allowReservedTarget: nativeBuildingLayer[approach] != 0, out _))
                return false;

            plan.FriendlyRouteQualified = true;
            command.ManualBuildingAttackPlan = plan;
            if (!command.PublishedBuildingApproaches.TryGetValue(approach, out HashSet<int> footprints))
                command.PublishedBuildingApproaches.Add(approach, footprints = new HashSet<int>());
            footprints.Add(footprint);
            return true;
        }

        private bool IsNativeBuildingRegionPairPossible(AttackCommandScope command, GameUnit* unit, int start, int approach)
        {
            int source = unchecked((short)pathRegionGrid[start]), target = unchecked((short)pathRegionGrid[approach]);
            if (source <= 0 || target <= 0 || source == target) return true;

            // E2610 reads portal connectivity and access, not occupied ladder slots. Native
            // movement of earlier members cannot open a path by consuming a slot. Discard the
            // cache if movement recovery rebuilds the terrain or changes its region labels.
            var regions = command.NativeBuildingRegions ??= new Dictionary<(int Player, int Source, int Target, int Mode), bool>();
            if (command.NativeBuildingRegionRevision != placementRevision)
            {
                command.NativeBuildingRegionRevision = placementRevision;
                regions.Clear();
            }
            int player = unit->r_ControllableForPlayerId, mode = unchecked((short)unit->r_PathConnectionMode);
            var key = (player, source, target, mode);
            if (!regions.TryGetValue(key, out bool possible))
                regions[key] = possible = QueryGroupRegionPreservingState(player, source, target, mode) != 0;
            return possible;
        }

        internal bool IsAllowedBuildingAttackApproach(int playerId, RouteSurfaceClass surface, int tile)
        {
            if (!IsMovementSurfaceAllowed(surface, tile)) return false;
            if (!APIShared.Pathfinding.RouteTileRules.HasRules) return true;
            var target = GameTileManagerAPI.Instance.GetTileVectorFromId(tile);
            return !IsForbiddenMoveDestination(playerId, target.X, target.Y);
        }

        internal BuildingApproachCandidate[] CaptureManualBuildingAttackApproaches(int buildingId, GameBuilding* building)
        {
            int size = (int)building->r_OccupyTileGridSize;
            int type = (int)building->r_BuildingType;
            int origin = (int)building->r_TileIdBegin;
            if ((uint)(size - 1) >= BuildingAttackRingTableRvas.Length - 1 ||
                (uint)type >= 336 || !IsValidTileId(origin))
                return Array.Empty<BuildingApproachCandidate>();

            byte* image = nativeHeightLayer - NativeHeightLayerRva;
            int count = ((int*)(image + 0x2E8FD8))[size];
            int* offsets = (int*)(image + BuildingAttackRingTableRvas[size]);
            int* neighbours = (int*)(image + 0x3123B0);
            int heightTolerance = ((int*)(image + 0x2E5360))[type] == 0x28 ? 32 : 16;
            int defaultHeight = (nativeHeightLayer + NativeTileCount)[origin];
            int buildingHeight = unchecked((short)building->r_HeightElevation);
            var tiles = GameTileManagerAPI.Instance;
            var result = new List<BuildingApproachCandidate>(count);
            for (int ordinal = 0; ordinal < count; ordinal++)
            {
                int x = building->r_TilePositionXBegin + offsets[ordinal * 2];
                int y = building->r_TilePositionYBegin + offsets[ordinal * 2 + 1];
                if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                int approach = tiles.GetTileId(x, y);
                if (!IsWalkableBuildingApproachEndpoint(approach)) continue;
                int height = nativeHeightLayer[approach];
                if (Math.Abs(defaultHeight - height) >= 32 || Math.Abs(buildingHeight - height) >= heightTolerance)
                    continue;

                for (int direction = 0; direction < 4; direction++)
                {
                    int dx = x + neighbours[direction * 2];
                    int dy = y + neighbours[direction * 2 + 1];
                    if ((uint)dx >= MapWidth || (uint)dy >= MapWidth) continue;
                    int footprint = tiles.GetTileId(dx, dy);
                    if (!IsExactBuildingContextTile(buildingId, building, footprint)) continue;
                    result.Add(new BuildingApproachCandidate(approach, footprint, 0));
                    break;
                }
            }
            return result.ToArray();
        }
    }
}
