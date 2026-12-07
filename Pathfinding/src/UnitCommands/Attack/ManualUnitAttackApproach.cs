using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        internal readonly struct ManualUnitAttackRoute
        {
            internal readonly uint GlobalId;
            internal readonly int Tile;
            internal readonly bool Climb;
            internal readonly PlanScope MoatPlan;

            internal ManualUnitAttackRoute(uint globalId, int tile, bool climb, PlanScope moatPlan = null)
            { GlobalId = globalId; Tile = tile; Climb = climb; MoatPlan = moatPlan; }
        }

        private void PrepareManualUnitAttack(TribeIssueOrderWithTargetEventArgs args, AttackCommandScope command)
        {
            var players = GamePlayerManagerAPI.Instance;
            if (!manualUnitAttackReady || !ManualCommandsEnabled || args.AICommand != TribeAICommand.AttackUnit ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                tribe->r_UnitsInGroup < 2 || !players.IsPlayerIdValid(tribe->r_PlayerIdOwner) || players.IsAIPlayer(tribe->r_PlayerIdOwner) ||
                !APIShared.UnitAccess.TryGetById(args.TargetValue1, out GameUnit* target, out _) || target == null ||
                !APIShared.UnitAccess.IsReallyAlive(target) || target->r_GlobalId != unchecked((uint)args.TargetValue2) ||
                target->r_PathPlanStateBitFlags == 2 || // 118310 predicts a moving target's approach.
                target->r_UnitChimp == eChimps.CHIMP_TYPE_DEER || target->r_UnitChimp == eChimps.CHIMP_TYPE_GOAT ||
                (args.a6 == 1 && target->r_AIState == 0x6A) ||
                !players.IsPlayerIdValid(target->r_ControllableForPlayerId) ||
                target->r_ControllableForPlayerId == tribe->r_PlayerIdOwner ||
                players.IsPlayerAlliedTo(tribe->r_PlayerIdOwner, target->r_ControllableForPlayerId)) return;

            int targetTile = unchecked((int)target->r_CurrentPositionTileId);
            if (!IsValidTileId(targetTile) || nativeBuildingLayer[targetTile] != 0 || pathRegionGrid[targetTile] <= 0 ||
                IsCompletedMoatTile(targetTile)) return;
            bool wallTarget = (tileFlags[targetTile] & (uint)TilePropertyFlag.IsWall) != 0;
            if (!(wallTarget ? IsFortificationRoofDestination(targetTile) : IsWalkableBuildingApproachEndpoint(targetTile)) ||
                !TryCaptureOrderedActiveGroupUnits(nativeTribeManager, args.TribeId, out int[] units)) return;

            int targetRegion = pathRegionGrid[targetTile];
            bool mixed = false, crossingAssassin = false, differentComponent = false;
            foreach (int id in units)
            {
                if (!TryReadManualAttackMember(id, command.TribeId, out GameUnit* unit)) continue;
                mixed |= unit->r_UnitChimp != eChimps.CHIMP_TYPE_ARAB_ASSASIN;
                if (!TryReadManualAttackStart(unit, out int start) || pathRegionGrid[start] == targetRegion) continue;
                differentComponent = true;
                crossingAssassin |= CanUseAssassinClimb(unit);
            }
            if (wallTarget ? !differentComponent : !mixed || !crossingAssassin) return;

            Span<int> candidates = stackalloc int[24];
            int candidateCount = CaptureManualUnitAttackPositions(targetTile, targetRegion, wallTarget, candidates);
            if (candidateCount == 0) return;
            var routes = new Dictionary<int, ManualUnitAttackRoute>(units.Length);
            var ordinaryRegions = new Dictionary<(int Player, int Source, int Mode), bool>();
            IntPtr tileManager = GameTileManagerAPI.Instance.GetTileManager();
            bool moatPossible = TraversalEnabled && tileManager != IntPtr.Zero &&
                *(int*)((byte*)tileManager + MoatRecordCountOffset) != 0;
            bool foundClimb = false;
            BeginNativeProbeBatch();
            try
            {
                // Confirm a cross-component climb before probing any ordinary companion.
                // A failed climbing order does not add native searches for the rest of the group.
                if (!wallTarget)
                {
                    foreach (int id in units)
                    {
                        if (!TryReadManualAttackMember(id, command.TribeId, out GameUnit* unit) || !CanUseAssassinClimb(unit) ||
                            !TryReadManualAttackStart(unit, out int start) || pathRegionGrid[start] == targetRegion) continue;
                        ManualUnitAttackRoute route = ResolveManualUnitAttackPosition(id, unit, start, targetRegion,
                            candidates.Slice(0, candidateCount), ordinaryRegions, moatPossible, wallTarget: false);
                        routes.Add(id, route);
                        if (!route.Climb) continue;
                        foundClimb = true;
                        break;
                    }
                    if (!foundClimb) return;
                }
                foreach (int id in units)
                {
                    if (routes.ContainsKey(id) || !TryReadManualAttackMember(id, command.TribeId, out GameUnit* unit) ||
                        !IsManualUnitAttackMelee(unit->r_UnitChimp)) continue;
                    ManualUnitAttackRoute route = TryReadManualAttackStart(unit, out int start)
                        ? ResolveManualUnitAttackPosition(id, unit, start, targetRegion, candidates.Slice(0, candidateCount), ordinaryRegions, moatPossible, wallTarget)
                        : new ManualUnitAttackRoute(unit->r_GlobalId, 0, false);
                    routes.Add(id, route);
                }
            }
            finally { EndNativeProbeBatch(); }
            command.ManualUnitAttackRoutes = routes;
        }

        private static bool TryReadManualAttackMember(int unitId, int tribeId, out GameUnit* unit) =>
            APIShared.UnitAccess.TryGetById(unitId, out unit, out _) && unit != null &&
            APIShared.UnitAccess.IsReallyAlive(unit) && unit->r_TribeId == tribeId;

        private bool TryReadManualAttackStart(GameUnit* unit, out int start)
        {
            GetNativeMovementStart(unit, out int x, out int y);
            start = (uint)x < MapWidth && (uint)y < MapWidth ? GameTileManagerAPI.Instance.GetTileId(x, y) : -1;
            return IsValidTileId(start);
        }

        private static PlanScope CreateExactAttackApproachPlan(int unitId, GameUnit* unit,
            int startX, int startY, int approachX, int approachY) =>
            new PlanScope(unitId, approachX, approachY)
            {
                PlayerId = unit->r_ControllableForPlayerId,
                UnitGlobalId = unit->r_GlobalId,
                IdentityBound = true,
                RouteStartX = startX,
                RouteStartY = startY,
                AttackMovementQualified = true,
                ExactRouteEndpoints = true,
                VanillaFailureProven = true
            };

        private int CaptureManualUnitAttackPositions(int targetTile, int targetRegion, bool wallTarget, Span<int> candidates)
        {
            var tiles = GameTileManagerAPI.Instance;
            var target = tiles.GetTileVectorFromId(targetTile);
            int count = 0;
            // DBC60's attack slots are within two tiles of the target and less than 32 height units apart.
            // A plain wall has no building elevation offset. Linked roofs require the native footprint rule.
            for (int distance = 2; distance >= 1; distance--)
            for (int dy = -distance; dy <= distance; dy++)
            for (int dx = -distance; dx <= distance; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != distance) continue;
                int x = target.X + dx, y = target.Y + dy;
                if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                int approach = tiles.GetTileId(x, y);
                if (!IsValidTileId(approach) || pathRegionGrid[approach] != targetRegion ||
                    nativeBuildingLayer[approach] != 0 || IsCompletedMoatTile(approach) ||
                    Math.Abs(nativeHeightLayer[targetTile] - nativeHeightLayer[approach]) >= 32 ||
                    !(wallTarget ? IsFortificationRoofDestination(approach) : IsWalkableBuildingApproachEndpoint(approach))) continue;
                candidates[count++] = approach;
            }
            return count;
        }

        private ManualUnitAttackRoute ResolveManualUnitAttackPosition(int unitId, GameUnit* unit, int start, int targetRegion,
            ReadOnlySpan<int> candidates, Dictionary<(int Player, int Source, int Mode), bool> ordinaryRegions, bool moatPossible, bool wallTarget)
        {
            bool assassin = CanUseAssassinClimb(unit);
            bool dryPossible = true;
            bool wetPossible = moatPossible && CanDigMoat(unit);
            int source = pathRegionGrid[start], player = unit->r_ControllableForPlayerId;
            if (!assassin && source > 0 && source != targetRegion && !IsCompletedMoatTile(start) &&
                originalRegionPairReachability != null && CanUseVanillaRegionRejection())
            {
                int mode = unchecked((short)unit->r_PathConnectionMode);
                var key = (player, source, mode);
                if (!ordinaryRegions.TryGetValue(key, out dryPossible))
                    ordinaryRegions[key] = dryPossible = QueryGroupRegionPreservingState(player, source, targetRegion, mode) != 0;
            }
            if (!dryPossible && !wetPossible) return new ManualUnitAttackRoute(unit->r_GlobalId, 0, false);

            RouteSurfaceClass surface = ResolveMovementSurface(unit);
            var tiles = GameTileManagerAPI.Instance;
            Span<int> legal = stackalloc int[candidates.Length];
            int legalCount = 0;
            foreach (int approach in candidates)
            {
                var position = tiles.GetTileVectorFromId(approach);
                if (!IsMovementSurfaceAllowed(surface, approach) || IsForbiddenMoveDestination(player, position.X, position.Y)) continue;
                if (approach == start) return new ManualUnitAttackRoute(unit->r_GlobalId, approach, false);
                if (wallTarget && source == targetRegion && HasDirectWallAttackRoute(start, position.X, position.Y, targetRegion, player, surface))
                    return new ManualUnitAttackRoute(unit->r_GlobalId, approach, false);
                if (dryPossible && ProbeNativeManualPath(unitId, position.X, position.Y, out bool ladder, fromMovementStart: true))
                    return new ManualUnitAttackRoute(unit->r_GlobalId, approach, assassin && !ladder && (!wallTarget || source != targetRegion));
                if (wetPossible) legal[legalCount++] = approach;
            }
            var origin = tiles.GetTileVectorFromId(start);
            foreach (int approach in legal.Slice(0, legalCount))
            {
                var position = tiles.GetTileVectorFromId(approach);
                var plan = CreateExactAttackApproachPlan(unitId, unit, origin.X, origin.Y, position.X, position.Y);
                if (!TryFindRequiredFriendlyCompletedMoatRouteForPlan(plan, exactTarget: true, allowReservedTarget: false, out _)) continue;
                plan.FriendlyRouteQualified = true;
                return new ManualUnitAttackRoute(unit->r_GlobalId, approach, false, plan);
            }
            return new ManualUnitAttackRoute(unit->r_GlobalId, 0, false);
        }

        private bool HasDirectWallAttackRoute(int start, int targetX, int targetY, int region, int player, RouteSurfaceClass surface)
        {
            var tiles = GameTileManagerAPI.Instance;
            var origin = tiles.GetTileVectorFromId(start);
            int x = origin.X, y = origin.Y, tile = start;
            // Positive witness only. A different direction, portal, or longer detour stays in the native probe.
            if (Math.Max(Math.Abs(targetX - x), Math.Abs(targetY - y)) > 16) return false;
            while (x != targetX || y != targetY)
            {
                int dx = Math.Sign(targetX - x), dy = Math.Sign(targetY - y);
                int direction = dy < 0 ? (dx < 0 ? 7 : dx) : dy > 0 ? 4 - dx : dx > 0 ? 2 : 6;
                if ((nativeMovementMasks[tile] & nativeDirectionMasks[direction]) == 0) return false;
                x += dx;
                y += dy;
                tile = tiles.GetTileId(x, y);
                if (!IsFortificationRoofDestination(tile) || pathRegionGrid[tile] != region ||
                    nativeBuildingLayer[tile] != 0 || !IsMovementSurfaceAllowed(surface, tile) ||
                    IsForbiddenMoveDestination(player, x, y)) return false;
            }
            return true;
        }

        private static bool IsManualUnitAttackMelee(eChimps type)
        {
            switch (type)
            {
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
                case eChimps.CHIMP_TYPE_BEDOUIN_HEALER:
                case eChimps.CHIMP_TYPE_BEDOUIN_EUNUCH:
                case eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER:
                case eChimps.CHIMP_TYPE_BEDOUIN_SAPPER:
                case eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER:
                    return true;
                default:
                    return false;
            }
        }
    }
}
