using APIShared;
using Pathfinding.Engine;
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
        private const int UnitAttackContactRadius = 2;
        private const int UnitAttackContactHeightLimit = 32;
        private const int MaximumUnitAttackContacts = (2 * UnitAttackContactRadius + 1) * (2 * UnitAttackContactRadius + 1) - 1;

        internal readonly struct ManualUnitAttackRoute
        {
            internal readonly uint GlobalId;
            internal readonly int Tile;
            internal readonly bool Climb;
            internal readonly PlanScope MoatPlan;
            internal readonly bool MovingSupplement, PreferNative;
            internal readonly SlotlessLadderApproach SlotlessRoute;

            internal ManualUnitAttackRoute(uint globalId, int tile, SlotlessLadderApproach approach)
                : this(globalId, tile, false)
            {
                SlotlessRoute = approach;
            }

            internal ManualUnitAttackRoute(uint globalId, int tile, bool climb, PlanScope moatPlan = null,
                bool movingSupplement = false, bool preferNative = false)
            {
                GlobalId = globalId; Tile = tile; Climb = climb; MoatPlan = moatPlan;
                MovingSupplement = movingSupplement; PreferNative = preferNative;
            }
        }

        private bool HasContinuingMeleeAttack(AttackCommandScope command, GameTribe* tribe)
        {
            if (tribe->r_AttackTargetUnitId != command.TargetValue1 ||
                tribe->r_UnkRefGlobalId != unchecked((uint)command.TargetValue2)) return false;
            for (int i = 0; i < tribe->r_UnitsInGroup; i++)
            {
                int id = getGroupUnitId(nativeTribeManager, command.TribeId, i);
                if (TryReadManualAttackMember(id, command.TribeId, out var member) &&
                    (TribeAICommand)member->r_AI_LastIssuedTribeCommand == TribeAICommand.AttackUnit &&
                    MatchesAttackTargetContext(member, command.Command, command.TargetValue1, command.TargetValue2)) return true;
            }
            return false;
        }

        private void PrepareManualUnitAttack(TribeIssueOrderWithTargetEventArgs args, AttackCommandScope command)
        {
            var players = GamePlayerManagerAPI.Instance;
            if (!manualUnitAttackReady || !ManualCommandsEnabled || args.AICommand != TribeAICommand.AttackUnit ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                !ManualCommandOwner.Is(tribe->r_PlayerIdOwner) ||
                !APIShared.UnitAccess.TryGetById(args.TargetValue1, out GameUnit* target, out _) || target == null ||
                !APIShared.UnitAccess.IsReallyAlive(target) || target->r_GlobalId != unchecked((uint)args.TargetValue2) ||
                target->r_UnitChimp == eChimps.CHIMP_TYPE_DEER || target->r_UnitChimp == eChimps.CHIMP_TYPE_GOAT ||
                (args.a6 == 1 && target->r_AIState == 0x6A) ||
                !players.IsPlayerIdValid(target->r_ControllableForPlayerId) ||
                target->r_ControllableForPlayerId == tribe->r_PlayerIdOwner ||
                players.IsPlayerAlliedTo(tribe->r_PlayerIdOwner, target->r_ControllableForPlayerId)) return;

            // A reissue may also follow an automatic order. Only carry the manual
            // policy over when a member still holds this exact direct target.
            command.SpreadAttack = args.a6 != 1 || HasContinuingMeleeAttack(command, tribe);
            bool moving = target->r_PathPlanStateBitFlags == 2;
            // G17/GRP-01: a single unit is the group of one and takes the member rule for a
            // stationary target (11E960 case 4 runs the same member loop with itself as leader).
            // The named exceptions below (moving target, a6 == 1) keep a single unit native as before,
            // except for a slotless ladder contact on a wall (checked below once the target is known).
            if ((moving || args.a6 == 1) && tribe->r_UnitsInGroup < 2 && SlotlessLadderCandidate.Runtime == null) return;
            int observedTargetTile = unchecked((int)target->r_CurrentPositionTileId);
            int targetTile = observedTargetTile;
            int leaderId = 0, leaderRegion = 0;
            if (moving || args.a6 == 1)
            {
                bool hasLeader = TryReadManualAttackLeader(command, tribe, out leaderId, out leaderRegion);
                if (moving && (!hasLeader || !TryReadMovingAttackPrediction(command, leaderId, target, out targetTile))) return;
            }
            if (!IsValidTileId(targetTile) || pathRegionGrid[targetTile] <= 0 || IsCompletedMoatTile(targetTile)) return;
            // A target on a Keep roof takes the member rule for a stationary target (ANG-02/GRP-01; DBC60's Keep
            // rule and roof heights in CaptureKeepUnitAttackPositions). Moving targets and every other building
            // tile (tower, gatehouse: G17 open point) keep the native order.
            bool keepTarget = nativeBuildingLayer[targetTile] != 0;
            if (keepTarget && (moving || args.a6 == 1 || !IsKeepUnitAttackTarget(targetTile))) return;
            bool wallTarget = !keepTarget && (tileFlags[targetTile] & (uint)TilePropertyFlag.IsWall) != 0;
            if (!(wallTarget ? IsFortificationRoofDestination(targetTile) : IsWalkableBuildingApproachEndpoint(targetTile)) ||
                !TryCaptureOrderedActiveGroupUnits(nativeTribeManager, args.TribeId, out int[] units)) return;
            if ((!moving && args.a6 != 1) || (command.SpreadAttack && !args.SkipOriginalFunction &&
                (!moving || (IsValidTileId(observedTargetTile) && pathRegionGrid[observedTargetTile] == pathRegionGrid[targetTile]))))
            {
                // The slotless ladder is the last per-member stage of the rule on a wall target.
                PrepareUnitAttackByRule(command, tribe, units, targetTile, wallTarget, observedTargetTile);
                return;
            }
            // Below: named exceptions MovingUnitTarget (moving target) and NonPlayerCommand
            // (a6 == 1, Vanilla's internal reissue of a running attack).

            // Contacts are centered on the native prediction. The commit still
            // binds the target's actual tile at the start of this synchronous order.
            var slotless = wallTarget && !args.SkipOriginalFunction &&
                (!moving || (IsValidTileId(observedTargetTile) &&
                 (tileFlags[observedTargetTile] & (uint)TilePropertyFlag.IsWall) != 0 &&
                 pathRegionGrid[observedTargetTile] == pathRegionGrid[targetTile] &&
                 IsFortificationRoofDestination(observedTargetTile)))
                ? SlotlessLadderCandidate.Runtime : null;
            bool singleton = tribe->r_UnitsInGroup == 1;
            if (singleton && slotless == null) return;
            int targetRegion = pathRegionGrid[targetTile];
            bool mixed = false, crossingAssassin = false, arrivedAssassin = false, arrivedAssassinLeads = false;
            bool differentComponent = false;
            foreach (int id in units)
            {
                if (!TryReadManualAttackMember(id, command.TribeId, out GameUnit* unit)) continue;
                mixed |= unit->r_UnitChimp != eChimps.CHIMP_TYPE_ARAB_ASSASIN;
                if (!TryReadManualAttackStart(unit, out int start)) continue;
                if (pathRegionGrid[start] == targetRegion)
                {
                    if (args.a6 == 1 && CanUseAssassinClimb(unit) &&
                        IsMovingAttackGroundTile(unchecked((int)unit->r_CurrentPositionTileId), targetRegion))
                    {
                        arrivedAssassin = true;
                        arrivedAssassinLeads |= id == leaderId;
                    }
                    continue;
                }
                differentComponent = true;
                crossingAssassin |= CanUseAssassinClimb(unit);
            }
            // Native reissue keeps the original tribe leader even after an
            // Assassin reaches the target component on its own.
            bool continueArrived = args.a6 == 1 && !wallTarget && mixed && differentComponent &&
                !crossingAssassin && arrivedAssassin && leaderRegion > 0;
            if (continueArrived && arrivedAssassinLeads && leaderRegion == targetRegion)
            {
                // Vanilla can now place the Assassin. Preserve only participants
                // still provably excluded from the exact attack contact.
                var exclusions = new Dictionary<int, ManualUnitAttackRoute>();
                PrepareMovingAttackGroundMembers(command.TribeId, units, targetTile, targetRegion, leaderRegion,
                    ReadOnlySpan<int>.Empty, exclusions, continueArrivedAssassin: false);
                if (exclusions.Count > 0) command.ManualUnitAttackRoutes = exclusions;
                return;
            }

            int continuationLeader = continueArrived && leaderRegion != targetRegion ? leaderId : 0;
            if (wallTarget ? !differentComponent : !mixed || (!crossingAssassin && continuationLeader == 0)) return;

            // Both stationary and predicted crest contacts use the exact wall
            // rules, which can admit ordinary melee units already on the crest.
            if ((moving && !wallTarget) || continuationLeader != 0)
            {
                PrepareSupplementalManualUnitAttack(command, units, targetTile, targetRegion, leaderRegion,
                    continuationLeader);
                return;
            }

            Span<int> candidates = stackalloc int[MaximumUnitAttackContacts];
            int candidateCount = CaptureManualUnitAttackPositions(targetTile, targetRegion, wallTarget, candidates, preferAdjacent: false, out _);
            if (candidateCount == 0) return;
            var routes = new Dictionary<int, ManualUnitAttackRoute>(units.Length);
            var ordinaryRegions = new Dictionary<(int Player, int Source, int Mode), bool>();
            IntPtr tileManager = GameTileManagerAPI.Instance.GetTileManager();
            bool moatPossible = TraversalEnabled && tileManager != IntPtr.Zero &&
                *(int*)((byte*)tileManager + MoatRecordCountOffset) != 0;
            bool wallExclusionProved = !moving || !wallTarget || HasOnlyMovingAttackContactRegion(targetTile, targetRegion);
            bool foundClimb = false;
            var ladderLoad = new RouteLadderLoad();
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
                    if (slotless != null && route.Tile == 0)
                    {
                        // Route graph (WEG-05) over slotless ladders to one of the contacts.
                        var alternative = ResolveGraphUnitAttack(id, unit, candidates.Slice(0, candidateCount), ladderLoad);
                        if (alternative.SlotlessRoute != null)
                        {
                            route = alternative;
                            command.SlotlessObservedTargetTile = observedTargetTile;
                        }
                    }
                    if (route.Tile != 0 || wallExclusionProved) routes.Add(id, route);
                }
            }
            finally { EndNativeProbeBatch(); }
            if (singleton && command.SlotlessObservedTargetTile == 0) return;
            command.ManualUnitAttackRoutes = routes;
        }

        private const int MovingAttackAssassinProbeBudget = 8;
        private const int MovingAttackGroundWork = 8192;
        private const int MovingAttackDirectGroundWork = 16384;
        private FastRouteField movingAttackGround;
        private IEnemyGateRoutePolicySnapshot movingAttackGroundGatePolicy;
        private int movingAttackGroundRegion;

        private bool TryReadManualAttackLeader(AttackCommandScope command, GameTribe* tribe,
            out int leaderId, out int leaderRegion)
        {
            leaderId = tribe->r_LeaderUnitId;
            leaderRegion = 0;
            if (!TryReadManualAttackMember(leaderId, command.TribeId, out GameUnit* leader) ||
                leader->r_ControllableForPlayerId != tribe->r_PlayerIdOwner)
                return false;
            int leaderTile = unchecked((int)leader->r_CurrentPositionTileId);
            if (!IsValidTileId(leaderTile)) return false;
            leaderRegion = pathRegionGrid[leaderTile];
            return true;
        }

        private bool TryReadMovingAttackPrediction(AttackCommandScope command, int leaderId, GameUnit* target, out int tile)
        {
            tile = 0;
            if (predictManualUnitAttack == null) return false;

            // This branch is hostile, so the first case-4 member loop cannot change
            // the target's path. Its leader writes affect attack state, not the
            // Current XY, pace, type or slowdown inputs read by 118310.
            int x = target->r_CurrentTilePositionX, y = target->r_CurrentTilePositionY;
            predictManualUnitAttack(nativeTribeManager, leaderId, command.TargetValue1, &x, &y);
            if ((uint)x >= MapWidth || (uint)y >= MapWidth || movementTargetAvailability[y * MapWidth + x] == 0)
                return false;
            tile = GameTileManagerAPI.Instance.GetTileId(x, y);
            return IsValidTileId(tile);
        }

        private void PrepareSupplementalManualUnitAttack(AttackCommandScope command, int[] units, int targetTile,
            int targetRegion, int leaderRegion, int continuationLeader)
        {
            Span<int> candidates = stackalloc int[MaximumUnitAttackContacts];
            int candidateCount = CaptureManualUnitAttackPositions(targetTile, targetRegion, wallTarget: false,
                candidates, preferAdjacent: true, out int adjacentCount);
            if (candidateCount == 0) return;
            var routes = new Dictionary<int, ManualUnitAttackRoute>();
            if (continuationLeader == 0)
            {
                int remainingProbes = MovingAttackAssassinProbeBudget;
                // Keep part of the command budget for the legal outer ring when
                // the nearer contacts cannot be reached.
                int remainingAdjacentProbes = candidateCount > adjacentCount
                    ? MovingAttackAssassinProbeBudget - 2
                    : MovingAttackAssassinProbeBudget;
                var tiles = GameTileManagerAPI.Instance;
                BeginNativeProbeBatch();
                try
                {
                    foreach (int id in units)
                    {
                        if (remainingProbes == 0) break;
                        if (!TryReadManualAttackMember(id, command.TribeId, out GameUnit* unit) ||
                            !CanUseAssassinClimb(unit) || !TryReadManualAttackStart(unit, out int start) ||
                            pathRegionGrid[start] == targetRegion) continue;
                        RouteSurfaceClass surface = ResolveMovementSurface(unit);
                        for (int i = remainingAdjacentProbes > 0 ? 0 : adjacentCount; i < candidateCount && remainingProbes > 0; i++)
                        {
                            bool adjacent = i < adjacentCount;
                            if (adjacent && remainingAdjacentProbes == 0)
                            {
                                i = adjacentCount - 1;
                                continue;
                            }
                            int approach = candidates[i];
                            var position = tiles.GetTileVectorFromId(approach);
                            if (!IsMovementSurfaceAllowed(surface, approach) ||
                                IsForbiddenMoveDestination(unit->r_ControllableForPlayerId, position.X, position.Y)) continue;
                            remainingProbes--;
                            if (adjacent) remainingAdjacentProbes--;
                            if (!ProbeNativeManualPath(id, position.X, position.Y, out bool ladder, fromMovementStart: true))
                                continue;
                            routes.Add(id, new ManualUnitAttackRoute(unit->r_GlobalId, approach, !ladder, movingSupplement: true));
                            break;
                        }
                    }
                }
                finally { EndNativeProbeBatch(); }
                if (routes.Count == 0) return;
            }

            // Fill independently proved ordinary paths omitted when the group's
            // native flood starts on the leader's side of a separation.
            bool continuedAssassin = PrepareMovingAttackGroundMembers(command.TribeId, units, targetTile, targetRegion,
                    leaderRegion, candidates.Slice(0, candidateCount), routes, continuationLeader != 0);
            if (continuationLeader != 0 && (!continuedAssassin ||
                !routes.TryGetValue(continuationLeader, out ManualUnitAttackRoute leaderRoute) || leaderRoute.Tile != 0))
                return;
            command.ManualUnitAttackRoutes = routes;
        }

        private bool PrepareMovingAttackGroundMembers(int tribeId, int[] units, int targetTile, int targetRegion,
            int leaderRegion, ReadOnlySpan<int> candidates, Dictionary<int, ManualUnitAttackRoute> routes,
            bool continueArrivedAssassin)
        {
            if (APIShared.Pathfinding.RouteTileRules.HasRules) return false;
            var tiles = GameTileManagerAPI.Instance;
            var roots = new List<int>(candidates.Length);
            foreach (int tile in candidates)
            {
                if (!IsMovingAttackGroundTile(tile, targetRegion)) continue;
                var position = tiles.GetTileVectorFromId(tile);
                roots.Add(position.Y * MapWidth + position.X);
            }

            foreach (ManualUnitAttackRoute route in routes.Values)
            {
                var position = tiles.GetTileVectorFromId(route.Tile);
                roots.Remove(position.Y * MapWidth + position.X);
            }

            // Do not exclude a unit from its existing order if a contact can lie in
            // another component that the exact supplement deliberately cannot model.
            bool canProveRegionRejection = CanUseVanillaRegionRejection() && originalRegionPairReachability != null &&
                HasOnlyMovingAttackContactRegion(targetTile, targetRegion);
            var regionChecks = new Dictionary<(int Player, int Source, int Mode), bool>();
            IntPtr tileManager = tiles.GetTileManager();
            bool moatPossible = TraversalEnabled && tileManager != IntPtr.Zero &&
                *(int*)((byte*)tileManager + MoatRecordCountOffset) != 0;

            IEnemyGatePathPolicy gate = EnemyGatePathPolicyBridge.Current;
            IEnemyGateRoutePolicySnapshot gatePolicy = null;
            bool canBuildGroundField = leaderRegion != targetRegion && roots.Count > 0;
            if (canBuildGroundField && gate is { HasPublishedMask: true })
            {
                canBuildGroundField = GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) &&
                    tribe != null && gate is IEnemyGateRoutePolicyProvider provider &&
                    provider.TryCaptureRoutePolicy(tribe->r_PlayerIdOwner, out gatePolicy) && gatePolicy is { IsCurrent: true };
            }
            if (canBuildGroundField)
            {
                movingAttackGround ??= new FastRouteField(MapWidth, MapWidth, IsMovingAttackGroundEdge);
                movingAttackGroundRegion = targetRegion;
                movingAttackGroundGatePolicy = gatePolicy;
            }

            int remaining = MovingAttackGroundWork, directRemaining = MovingAttackDirectGroundWork;
            int directRoot = canBuildGroundField ? roots[0] : -1;
            var directSuffixes = canBuildGroundField ? new Dictionary<int, bool> { [directRoot] = true } : null;
            Span<int> directPath = stackalloc int[MapWidth];
            bool resetGroundField = true, stagedOrdinary = false, continuedAssassin = false;
            int unprovedId = 0, unprovedCell = 0;
            uint unprovedGlobal = 0;
            try
            {
                foreach (int id in units)
                {
                    if (routes.ContainsKey(id) || !TryReadManualAttackMember(id, tribeId, out GameUnit* unit) ||
                        !IsManualUnitAttackMelee(unit->r_UnitChimp) || !TryReadManualAttackStart(unit, out int start)) continue;
                    int source = pathRegionGrid[start];
                    bool assassin = CanUseAssassinClimb(unit);
                    if (assassin && (!continueArrivedAssassin || source != targetRegion ||
                        !IsMovingAttackGroundTile(unchecked((int)unit->r_CurrentPositionTileId), targetRegion))) continue;
                    if (!IsMovingAttackGroundTile(start, source)) continue;
                    if (source != targetRegion)
                    {
                        if (canProveRegionRejection && !(moatPossible && CanDigMoat(unit)))
                        {
                            int player = unit->r_ControllableForPlayerId, mode = unchecked((short)unit->r_PathConnectionMode);
                            var key = (player, source, mode);
                            if (!regionChecks.TryGetValue(key, out bool possible))
                                regionChecks[key] = possible = QueryGroupRegionPreservingState(player, source, targetRegion, mode) != 0;
                            if (!possible) routes.Add(id, new ManualUnitAttackRoute(unit->r_GlobalId, 0, false));
                        }
                        continue;
                    }

                    if (!canBuildGroundField || roots.Count == 0) continue;
                    var position = tiles.GetTileVectorFromId(start);
                    int cell = position.Y * MapWidth + position.X;
                    int root = directRoot;
                    if (!TryProveMovingAttackDirectGround(cell, root, directSuffixes, directPath, ref directRemaining))
                    {
                        if (resetGroundField)
                        {
                            movingAttackGround.ResetRoots(roots);
                            resetGroundField = false;
                        }
                        int expanded = movingAttackGround.Expanded;
                        movingAttackGround.Advance(cell, remaining, WeightedMoatRoutePlanner.MaximumRouteEdges);
                        remaining -= movingAttackGround.Expanded - expanded;
                        root = movingAttackGround.FindRoot(cell, WeightedMoatRoutePlanner.MaximumRouteEdges);
                    }
                    if (gatePolicy is { IsCurrent: false }) continue;
                    if (root < 0)
                    {
                        if (!assassin && unprovedId == 0)
                        {
                            unprovedId = id;
                            unprovedGlobal = unit->r_GlobalId;
                            unprovedCell = cell;
                        }
                        continue;
                    }
                    continuedAssassin |= assassin;
                    stagedOrdinary |= !assassin;
                    int approach = tiles.GetTileId(root % MapWidth, root / MapWidth);
                    routes.Add(id, new ManualUnitAttackRoute(unit->r_GlobalId, approach, false,
                        movingSupplement: true, preferNative: true));
                    // Native attack contacts are distinct. Reserve a supplemental
                    // contact once, sharing the work limits across every rotation.
                    roots.Remove(root);
                    resetGroundField = true;
                    if (root == directRoot && roots.Count > 0)
                    {
                        directRoot = roots[0];
                        directSuffixes.Clear();
                        directSuffixes[directRoot] = true;
                    }
                }
            }
            finally { movingAttackGroundGatePolicy = null; }

            // The bounded shared graph can miss the only distant contender.
            // One isolated native proof restores that case without probing every start.
            if (!stagedOrdinary && unprovedId != 0 && gatePolicy is not { IsCurrent: false })
                TryPrepareMovingAttackExactOrdinary(tribeId, unprovedId, unprovedGlobal, unprovedCell, roots, routes);
            return continuedAssassin;
        }

        private void TryPrepareMovingAttackExactOrdinary(int tribeId, int unitId, uint globalId, int start,
            List<int> roots, Dictionary<int, ManualUnitAttackRoute> routes)
        {
            if (!TryReadManualAttackMember(unitId, tribeId, out GameUnit* unit) || unit->r_GlobalId != globalId) return;
            var tiles = GameTileManagerAPI.Instance;
            RouteSurfaceClass surface = ResolveMovementSurface(unit);
            int bestRoot = -1, bestDistance = int.MaxValue;
            foreach (int candidate in roots)
            {
                int x = candidate % MapWidth, y = candidate / MapWidth;
                int distance = Math.Max(Math.Abs(x - start % MapWidth), Math.Abs(y - start / MapWidth));
                if (distance >= bestDistance || !IsMovementSurfaceAllowed(surface, tiles.GetTileId(x, y)) ||
                    IsForbiddenMoveDestination(unit->r_ControllableForPlayerId, x, y)) continue;
                bestDistance = distance;
                bestRoot = candidate;
            }
            if (bestRoot < 0) return;
            int targetX = bestRoot % MapWidth, targetY = bestRoot / MapWidth;
            if (ProbeNativeManualPath(unitId, targetX, targetY, fromMovementStart: true))
                routes.Add(unitId, new ManualUnitAttackRoute(globalId, tiles.GetTileId(targetX, targetY), false,
                    movingSupplement: true, preferNative: true));
        }

        private bool TryProveMovingAttackDirectGround(int start, int root, Dictionary<int, bool> suffixes,
            Span<int> path, ref int remaining)
        {
            // A monotonic diagonal/cardinal approach can prove distant open ground
            // without visiting the whole annulus. The next edge depends only on the
            // cell and root, so even blocked suffixes are shared within the command.
            int x = start % MapWidth, y = start / MapWidth;
            int targetX = root % MapWidth, targetY = root / MapWidth;
            int cell = start, length = 0;
            bool found;
            while (!suffixes.TryGetValue(cell, out found))
            {
                if (remaining == 0) return false;
                remaining--;
                path[length++] = cell;
                int dx = Math.Sign(targetX - x), dy = Math.Sign(targetY - y);
                int direction = dy < 0 ? (dx < 0 ? 7 : dx) : dy > 0 ? 4 - dx : dx > 0 ? 2 : 6;
                x += dx;
                y += dy;
                int next = y * MapWidth + x;
                if (!IsMovingAttackGroundEdge(cell, next, direction, out _, out _)) break;
                cell = next;
            }
            foreach (int visited in path.Slice(0, length)) suffixes[visited] = found;
            return found;
        }

        private bool HasOnlyMovingAttackContactRegion(int targetTile, int targetRegion)
        {
            if ((tileFlags[targetTile] & WeightedMoatRoutePlanner.DynamicStructureHeightTileFlag) != 0) return false;
            var tiles = GameTileManagerAPI.Instance;
            var target = tiles.GetTileVectorFromId(targetTile);
            for (int dy = -UnitAttackContactRadius; dy <= UnitAttackContactRadius; dy++)
            for (int dx = -UnitAttackContactRadius; dx <= UnitAttackContactRadius; dx++)
            {
                int x = target.X + dx, y = target.Y + dy;
                if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                int tile = tiles.GetTileId(x, y);
                if (!IsValidTileId(tile) || pathRegionGrid[tile] == targetRegion) continue;
                // Include every possible native score-1 contact outside this component.
                // A structure can change the effective height used by DBC60.
                if (nativeBuildingLayer[tile] != 0 || (tileFlags[tile] & WeightedMoatRoutePlanner.DynamicStructureHeightTileFlag) != 0 ||
                    Math.Abs(nativeHeightLayer[tile] - nativeHeightLayer[targetTile]) < UnitAttackContactHeightLimit)
                    return false;
            }
            return true;
        }

        private bool IsMovingAttackGroundTile(int tile, int region) =>
            region > 0 && IsValidTileId(tile) && pathRegionGrid[tile] == region && nativeBuildingLayer[tile] == 0 &&
            (tileFlags[tile] & OrdinaryWalkableTileFlag) != 0 &&
            (tileFlags[tile] & (CursorSpecialStructureTileFlagMask | CompletedMoatTileFlag | MovementBlockedLowTileFlagMask)) == 0;

        private bool IsMovingAttackGroundEdge(int from, int to, int direction, out bool moat, out bool structure)
        {
            moat = structure = false;
            var tiles = GameTileManagerAPI.Instance;
            int tx = to % MapWidth, ty = to / MapWidth;
            if (movementTargetAvailability[to] == 0) return false;
            int source = tiles.GetTileId(from % MapWidth, from / MapWidth);
            int destination = tiles.GetTileId(tx, ty);
            return IsMovingAttackGroundTile(source, movingAttackGroundRegion) &&
                IsMovingAttackGroundTile(destination, movingAttackGroundRegion) &&
                (nativeMovementMasks[source] & nativeDirectionMasks[direction]) != 0 &&
                (movingAttackGroundGatePolicy == null || movingAttackGroundGatePolicy.IsDirectionAllowed(source, direction));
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

        private int CaptureManualUnitAttackPositions(int targetTile, int targetRegion, bool wallTarget, Span<int> candidates,
            bool preferAdjacent, out int adjacentCount)
        {
            if (nativeBuildingLayer[targetTile] != 0)
                return CaptureKeepUnitAttackPositions(targetTile, targetRegion, candidates, preferAdjacent, out adjacentCount);
            var tiles = GameTileManagerAPI.Instance;
            var target = tiles.GetTileVectorFromId(targetTile);
            int count = 0;
            adjacentCount = 0;
            // DBC60's attack slots are within two tiles of the target and less than 32 height units apart.
            // A plain wall has no building elevation offset. Linked roofs require the native footprint rule.
            for (int ring = 1; ring <= UnitAttackContactRadius; ring++)
            {
                int distance = preferAdjacent ? ring : UnitAttackContactRadius + 1 - ring;
                int firstContact = count;
                for (int dy = -distance; dy <= distance; dy++)
                for (int dx = -distance; dx <= distance; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != distance) continue;
                    int x = target.X + dx, y = target.Y + dy;
                    if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                    int approach = tiles.GetTileId(x, y);
                    if (!IsValidTileId(approach) || pathRegionGrid[approach] != targetRegion ||
                        nativeBuildingLayer[approach] != 0 || IsCompletedMoatTile(approach) ||
                        Math.Abs(nativeHeightLayer[targetTile] - nativeHeightLayer[approach]) >= UnitAttackContactHeightLimit ||
                        !(wallTarget ? IsFortificationRoofDestination(approach) : IsWalkableBuildingApproachEndpoint(approach))) continue;
                    candidates[count++] = approach;
                }
                if (distance == 1) adjacentCount = count - firstContact;
            }
            return count;
        }

        // DBC60 Keep rule (FBCB9319, 0xDBC60): a target on a Keep of type 0x29..0x2C floods into neighbours of
        // the same Keep building or a Keepdoor (type 0x49) only; KEEP_ONE (0x28) has no such rule.
        private const int FirstFloodRestrictedKeepType = 0x29, LastFloodRestrictedKeepType = 0x2C, KeepDoorBuildingType = 0x49;
        // DBC60 floods at most ten steps from the target (`if (10 < distance) break`).
        private const int UnitAttackFloodDepth = 10;

        // A stationary unit on a living Keep's roof surface (the member rule's only building-tile target).
        private bool IsKeepUnitAttackTarget(int tile) =>
            nativeBuildingLayer[tile] != 0 && weightedMoatRoutePlanner != null && IsKeepMoveSurface(tile);

        // DBC60 for a target on a Keep roof, per member at region level like CaptureManualUnitAttackPositions:
        // the 8-neighbour flood (no direction bits) from the target admits tiles of the target's component
        // (the member's own route decides the rest), obeys the Keep rule and stops at depth ten. Contacts are
        // flood tiles at Chebyshev distance two, then one, whose heights differ by less than 32; a tile with flag
        // 0x10000000 adds C07C0's roof height of its building type (same switch as DAFD0's height rule).
        private int CaptureKeepUnitAttackPositions(int targetTile, int targetRegion, Span<int> candidates,
            bool preferAdjacent, out int adjacentCount)
        {
            const int span = 2 * UnitAttackFloodDepth + 1;
            var tiles = GameTileManagerAPI.Instance;
            var target = tiles.GetTileVectorFromId(targetTile);
            int keep = nativeBuildingLayer[targetTile];
            ushort keepType = weightedMoatRoutePlanner.GetNativeBuildingType(targetTile);
            bool keepRule = keepType >= FirstFloodRestrictedKeepType && keepType <= LastFloodRestrictedKeepType;
            Span<byte> depth = stackalloc byte[span * span];
            Span<int> queue = stackalloc int[span * span];
            depth.Fill(byte.MaxValue);
            int head = 0, tail = 0, origin = UnitAttackFloodDepth * span + UnitAttackFloodDepth;
            depth[origin] = 0;
            queue[tail++] = origin;
            while (head < tail)
            {
                int cell = queue[head++];
                if (depth[cell] >= UnitAttackFloodDepth) continue;
                int cx = target.X + cell % span - UnitAttackFloodDepth, cy = target.Y + cell / span - UnitAttackFloodDepth;
                int current = tiles.GetTileId(cx, cy);
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int wx = cell % span + dx, wy = cell / span + dy;
                    if ((uint)wx >= span || (uint)wy >= span || depth[wy * span + wx] != byte.MaxValue) continue;
                    int x = cx + dx, y = cy + dy;
                    if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                    int next = tiles.GetTileId(x, y);
                    if (!IsValidTileId(next) || pathRegionGrid[next] != targetRegion) continue;
                    if (keepRule && nativeBuildingLayer[current] == keep && nativeBuildingLayer[next] != keep &&
                        (nativeBuildingLayer[next] == 0 || weightedMoatRoutePlanner.GetNativeBuildingType(next) != KeepDoorBuildingType))
                        continue;
                    depth[wy * span + wx] = (byte)(depth[cell] + 1);
                    queue[tail++] = wy * span + wx;
                }
            }
            int targetHeight = GetUnitAttackFloodHeight(targetTile);
            int count = 0;
            adjacentCount = 0;
            for (int ring = 1; ring <= UnitAttackContactRadius; ring++)
            {
                int distance = preferAdjacent ? ring : UnitAttackContactRadius + 1 - ring;
                int firstContact = count;
                for (int dy = -distance; dy <= distance; dy++)
                for (int dx = -distance; dx <= distance; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != distance ||
                        depth[(UnitAttackFloodDepth + dy) * span + UnitAttackFloodDepth + dx] == byte.MaxValue) continue;
                    int approach = tiles.GetTileId(target.X + dx, target.Y + dy);
                    if (IsCompletedMoatTile(approach) ||
                        Math.Abs(targetHeight - GetUnitAttackFloodHeight(approach)) >= UnitAttackContactHeightLimit ||
                        !IsWalkableBuildingApproachEndpoint(approach)) continue;
                    candidates[count++] = approach;
                }
                if (distance == 1) adjacentCount = count - firstContact;
            }
            return count;
        }

        private int GetUnitAttackFloodHeight(int tile) => nativeHeightLayer[tile] +
            ((tileFlags[tile] & WeightedMoatRoutePlanner.DynamicStructureHeightTileFlag) != 0
                ? weightedMoatRoutePlanner.GetNativeStructureHeight(tile) : 0);

        private ManualUnitAttackRoute ResolveManualUnitAttackPosition(int unitId, GameUnit* unit, int start, int targetRegion,
            ReadOnlySpan<int> candidates, Dictionary<(int Player, int Source, int Mode), bool> ordinaryRegions, bool moatPossible, bool wallTarget,
            bool regionLevel = false, RouteLadderLoad ladders = null)
        {
            bool assassin = CanUseAssassinClimb(unit);
            bool dryPossible = true;
            bool wetPossible = moatPossible && CanDigMoat(unit);
            // Route graph (WEG-05) for the member rule: moat and slotless ladders in any order.
            bool graphPossible = regionLevel && (wetPossible || CanClimbSlotlessLadders(unit));
            int source = pathRegionGrid[start], player = unit->r_ControllableForPlayerId;
            bool regionProved = source > 0 && source == targetRegion;
            if (!assassin && source > 0 && source != targetRegion && !IsCompletedMoatTile(start) &&
                originalRegionPairReachability != null && CanUseVanillaRegionRejection())
            {
                int mode = unchecked((short)unit->r_PathConnectionMode);
                var key = (player, source, mode);
                if (!ordinaryRegions.TryGetValue(key, out dryPossible))
                    ordinaryRegions[key] = dryPossible = QueryGroupRegionPreservingState(player, source, targetRegion, mode) != 0;
                regionProved = dryPossible;
            }
            if (!dryPossible && !wetPossible && !graphPossible) return new ManualUnitAttackRoute(unit->r_GlobalId, 0, false);

            RouteSurfaceClass surface = ResolveMovementSurface(unit);
            var tiles = GameTileManagerAPI.Instance;
            // Region level is DBC60's own standard for a single unit: a proved region pair
            // admits the contact without a tile route. Crossing climbers and starts on a structure
            // or in a moat keep the exact probe, like the Move rule (GroupCommandRules.PlanMove).
            if (regionLevel && regionProved && (!assassin || source == targetRegion) && !APIShared.Pathfinding.RouteTileRules.HasRules &&
                (tileFlags[start] & (CursorSpecialStructureTileFlagMask | CompletedMoatTileFlag)) == 0)
            {
                for (int i = 0; i < candidates.Length; i++)
                {
                    int approach = candidates[i];
                    var position = tiles.GetTileVectorFromId(approach);
                    if (IsMovementSurfaceAllowed(surface, approach) && !IsForbiddenMoveDestination(player, position.X, position.Y))
                        return new ManualUnitAttackRoute(unit->r_GlobalId, approach, false);
                }
                if (!wetPossible && !graphPossible) return new ManualUnitAttackRoute(unit->r_GlobalId, 0, false);
            }
            Span<int> legal = stackalloc int[candidates.Length];
            int legalCount = 0;
            foreach (int approach in candidates)
            {
                var position = tiles.GetTileVectorFromId(approach);
                if (!IsMovementSurfaceAllowed(surface, approach) || IsForbiddenMoveDestination(player, position.X, position.Y)) continue;
                if (approach == start) return new ManualUnitAttackRoute(unit->r_GlobalId, approach, false);
                if (wallTarget && source == targetRegion && HasDirectWallAttackRoute(start, position.X, position.Y, targetRegion, player, surface))
                    return new ManualUnitAttackRoute(unit->r_GlobalId, approach, false);
                if (dryPossible && ProbeManualAdmissionPath(unitId, position.X, position.Y, out bool ladder))
                    return new ManualUnitAttackRoute(unit->r_GlobalId, approach, assassin && !ladder && (!wallTarget || source != targetRegion));
                if (wetPossible || graphPossible) legal[legalCount++] = approach;
            }
            var origin = tiles.GetTileVectorFromId(start);
            foreach (int approach in wetPossible ? legal.Slice(0, legalCount) : Span<int>.Empty)
            {
                var position = tiles.GetTileVectorFromId(approach);
                var plan = CreateExactAttackApproachPlan(unitId, unit, origin.X, origin.Y, position.X, position.Y);
                if (!TryFindRequiredFriendlyCompletedMoatRouteForPlan(plan, exactTarget: true, allowReservedTarget: false, out _)) continue;
                plan.FriendlyRouteQualified = true;
                return new ManualUnitAttackRoute(unit->r_GlobalId, approach, false, plan);
            }
            // G17 and every further obstacle order (WEG-05): the member's route over the route graph to
            // the contact. A moat-only route was decided by the exact planner above; here the graph adds
            // the routes over slotless ladders (first stage dry or wet, the landing replan continues).
            // The budget belongs to this member alone; ladders carries the ladder load of the members
            // 11E960 dispatches before this one (G15).
            if (graphPossible && legalCount > 0)
            {
                int graphBudget = GroupCommandRules.MemberMoatRouteBudget;
                bool refreshed = false;
                foreach (int approach in legal.Slice(0, legalCount))
                {
                    if (graphBudget <= 0) break;
                    graphBudget--;
                    if (TryContactLadder(unit, unitId, player, approach, ref graphBudget, ref refreshed,
                            ladders, out var ladder))
                        return new ManualUnitAttackRoute(unit->r_GlobalId, approach, ladder);
                }
            }
            return new ManualUnitAttackRoute(unit->r_GlobalId, 0, false);
        }

        // A contact over slotless ladders (route graph, any obstacle order) for a member without another contact.
        private ManualUnitAttackRoute ResolveGraphUnitAttack(int unitId, GameUnit* unit, ReadOnlySpan<int> contacts, RouteLadderLoad load)
        {
            var tiles = GameTileManagerAPI.Instance;
            int player = unit->r_ControllableForPlayerId;
            RouteSurfaceClass surface = ResolveMovementSurface(unit);
            int budget = GroupCommandRules.MemberMoatRouteBudget;
            bool refreshed = false;
            foreach (int contact in contacts)
            {
                if (budget <= 0) break;
                budget--;
                var position = tiles.GetTileVectorFromId(contact);
                if (!IsMovementSurfaceAllowed(surface, contact) || IsForbiddenMoveDestination(player, position.X, position.Y)) continue;
                if (ClassifyMemberRoute(unit, unitId, player, position.X, position.Y, cursor: false, fullField: false,
                        ref budget, ref refreshed, load, out _, out SlotlessLadderApproach ladder) == ManualRegionAdmission.Reachable &&
                    ladder != null)
                    return new ManualUnitAttackRoute(unit->r_GlobalId, contact, ladder);
            }
            return default;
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
