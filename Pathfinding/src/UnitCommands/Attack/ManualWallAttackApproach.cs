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
        private sealed class WetWallAttackScope
        {
            internal WetWallAttackScope Parent;
            internal int Tribe, Tile, Epoch;
            internal TribeAICommand Command;
            // Per-member wall decisions (GRP-01): Tile > 0 own contact, Tile 0 excluded, absent native.
            internal Dictionary<int, ManualUnitAttackRoute> Routes;
            internal PlanScope PublishedPlan;
            internal int SharedContacts;

            internal bool Matches(TribeIssueOrderWithTargetEventArgs args) =>
                Tribe == args.TribeId && Tile == args.TargetValue1 && Command == args.AICommand;
        }

        private WetWallAttackScope wetWallAttack;
        private (APIShared.LocalSelectionSnapshot Selection, int Tile, int Mode, int Epoch, int Tick, long Placement, ulong Diplomacy, long RuleVersion) wetWallCursorKey;
        private int wetWallCursorAnswer;
        private AttackCursorPairScope wetWallCursorMoveWitness;

        private static bool IsWallAttackCommand(TribeAICommand command) =>
            command == TribeAICommand.AttackWallTileId || command == TribeAICommand.Unknown35;

        private void BeginWetWallAttack(TribeIssueOrderWithTargetEventArgs args)
        {
            // Historically wet-only; the scope now carries every member decision of a wall attack.
            if (!manualWallAttackReady || (!TraversalEnabled && !ManualCommandsEnabled) || args.SkipOriginalFunction ||
                !IsWallAttackCommand(args.AICommand)) return;
            wetWallAttack = new WetWallAttackScope {
                Parent = wetWallAttack, Tribe = args.TribeId, Tile = args.TargetValue1, Command = args.AICommand, Epoch = mapEpoch
            };
        }

        private void EndWetWallAttack(TribeIssueOrderWithTargetEventArgs args)
        {
            WetWallAttackScope scope = wetWallAttack;
            if (scope == null || !scope.Matches(args)) return;
            if (scope.PublishedPlan != null && ReferenceEquals(pendingPlan, scope.PublishedPlan)) pendingPlan = null;
            wetWallAttack = scope.Parent;
        }

        private bool TryGetWetWallAttackContacts(int player, int targetTile, Span<int> contacts, out int count)
        {
            count = 0;
            IntPtr manager = GameTileManagerAPI.Instance.GetTileManager();
            if (!TraversalEnabled || manager == IntPtr.Zero || *(int*)((byte*)manager + MoatRecordCountOffset) == 0) return false;
            return TryGetWallAttackContacts(player, targetTile, contacts, out count);
        }

        private bool TryGetWallAttackContacts(int player, int targetTile, Span<int> contacts, out int count)
        {
            count = 0;
            if (!IsValidTileId(targetTile) || nativeBuildingLayer[targetTile] != 0 ||
                (tileFlags[targetTile] & ((uint)TilePropertyFlag.IsWall | 2u)) != (uint)TilePropertyFlag.IsWall) return false;
            var tiles = GameTileManagerAPI.Instance;
            int owner = (tiles.GetTilePlayerOwnerId(targetTile) & 7) + 1;
            var players = GamePlayerManagerAPI.Instance;
            if (!players.IsPlayerIdValid(player) || !players.IsPlayerIdValid(owner) || owner == player ||
                players.IsPlayerAlliedTo(player, owner)) return false;

            var center = tiles.GetTileVectorFromId(targetTile);
            // DC3C0 links only the four cardinal, non-structure contact banks to a wall.
            for (int direction = 0; direction < 8; direction += 2)
            {
                int x = center.X + WeightedMoatRoutePlanner.DirectionX[direction];
                int y = center.Y + WeightedMoatRoutePlanner.DirectionY[direction];
                if ((uint)x >= MapWidth || (uint)y >= MapWidth) continue;
                int contact = tiles.GetTileId(x, y);
                if (IsValidTileId(contact) && nativeBuildingLayer[contact] == 0 && !IsCompletedMoatTile(contact) &&
                    IsWalkableBuildingApproachEndpoint(contact) && !IsForbiddenMoveDestination(player, x, y))
                    contacts[count++] = contact;
            }
            return count != 0;
        }

        private bool TryPrepareWetWallAttack(int tribe, int command, int targetTile, int player, byte* manager)
        {
            WetWallAttackScope scope = wetWallAttack;
            if (scope == null || scope.Tribe != tribe || (int)scope.Command != command ||
                scope.Epoch != mapEpoch || scope.Tile != targetTile) return false;
            Span<int> contacts = stackalloc int[4];
            if (!TryGetWetWallAttackContacts(player, targetTile, contacts, out int count) ||
                !TryCaptureOrderedActiveGroupUnits(nativeTribeManager, tribe, out int[] units)) return false;

            var tiles = GameTileManagerAPI.Instance;
            Span<int> dryBankRegions = stackalloc int[4];
            int dryRegionCount = 0;
            if (!APIShared.Pathfinding.RouteTileRules.HasRules)
            {
                for (int i = 0; i < VanillaAttackFloodResultCapacity && dryRegionCount < dryBankRegions.Length; i++)
                {
                    byte* entry = manager + PathManagerFloodResultTileOffset + i * PathManagerFloodResultStride;
                    int approach = *(int*)(entry + BuildingCandidateApproachTileOffset);
                    if (approach == 0) break;
                    if (*(int*)(entry + BuildingCandidateFootprintTileOffset) != targetTile || !IsValidTileId(approach)) continue;
                    int region = pathRegionGrid[approach];
                    if (region > 0 && dryBankRegions.Slice(0, dryRegionCount).IndexOf(region) < 0)
                        dryBankRegions[dryRegionCount++] = region;
                }
            }
            int remaining = 32768, first = 0;
            bool refreshed = false;
            foreach (int id in units)
            {
                if (!TryReadManualAttackMember(id, tribe, out GameUnit* unit) || unit->r_ControllableForPlayerId != player ||
                    !IsManualUnitAttackMelee(unit->r_UnitChimp) || !CanDigMoat(unit) ||
                    !TryReadManualAttackStart(unit, out int start)) continue;
                if ((tileFlags[start] & CursorSpecialStructureTileFlagMask) == 0 && !IsCompletedMoatTile(start) &&
                    dryBankRegions.Slice(0, dryRegionCount).IndexOf((int)pathRegionGrid[start]) >= 0) continue;

                var origin = tiles.GetTileVectorFromId(start);
                foreach (int approach in contacts.Slice(0, count))
                {
                    var target = tiles.GetTileVectorFromId(approach);
                    var plan = CreateExactAttackApproachPlan(id, unit, origin.X, origin.Y, target.X, target.Y);
                    if (Traversal.ClassifyManualMoatRoute(plan, unit, ref remaining, ref refreshed) != ManualRegionAdmission.Reachable)
                        continue;
                    plan.FriendlyRouteQualified = true;
                    (scope.Routes ??= new Dictionary<int, ManualUnitAttackRoute>()).Add(id,
                        new ManualUnitAttackRoute(unit->r_GlobalId, approach, false, plan));
                    if (first == 0) first = approach;
                    break;
                }
            }
            return first != 0;
        }

        // GRP-01 for a dry wall attack. 11E960 assigns DC3C0's pairs, flooded from the leader's PCL,
        // to every member. A single unit floods from its own PCL, so a member is native only in the
        // leader's PCL. Every other melee member needs its own N4 contact of the clicked wall tile:
        // a proved region pair (DC3C0's own standard), or the exact probe for a crossing climber or
        // a start on a structure or in a moat. Otherwise it keeps its order (Tile 0).
        private void PrepareDryWallAttackMembers(WetWallAttackScope scope, GameTribe* tribe, int targetTile)
        {
            int player = tribe->r_PlayerIdOwner;
            if (!TryReadManualAttackLeaderRegion(tribe, scope.Tribe, out int leaderRegion) ||
                !TryCaptureOrderedActiveGroupUnits(nativeTribeManager, scope.Tribe, out int[] units)) return;
            Span<int> contacts = stackalloc int[4];
            TryGetWallAttackContacts(player, targetTile, contacts, out int count);
            var tiles = GameTileManagerAPI.Instance;
            var regions = new Dictionary<(int Source, int Target, int Mode), bool>();
            bool regionQueries = originalRegionPairReachability != null && CanUseVanillaRegionRejection();
            int rotation = 0;
            BeginNativeProbeBatch();
            try
            {
                foreach (int id in units)
                {
                    if ((scope.Routes?.ContainsKey(id) ?? false) || !TryReadManualAttackMember(id, scope.Tribe, out GameUnit* unit) ||
                        unit->r_ControllableForPlayerId != player || !IsManualUnitAttackMelee(unit->r_UnitChimp)) continue;
                    bool climber = CanUseAssassinClimb(unit);
                    // 11E960 gives Assassins a wall slot only for command 35.
                    if (unit->r_UnitChimp == eChimps.CHIMP_TYPE_ARAB_ASSASIN && scope.Command == TribeAICommand.AttackWallTileId) continue;
                    int current = unchecked((int)unit->r_CurrentPositionTileId);
                    if (!climber && IsValidTileId(current) && pathRegionGrid[current] == leaderRegion) continue;
                    var route = new ManualUnitAttackRoute(unit->r_GlobalId, 0, false);
                    // count == 0 excluding everyone here is the single-unit standard (review 12.12.2026): the
                    // dispatch only takes pairs of the exact tile (mode 2 replays the footprint test), and
                    // those are N4 contacts of that tile, so no own flood and no leader-PCL member gets one either.
                    if (count > 0 && TryReadManualAttackStart(unit, out int start))
                    {
                        int source = pathRegionGrid[start], mode = unchecked((short)unit->r_PathConnectionMode);
                        bool plain = !climber && !APIShared.Pathfinding.RouteTileRules.HasRules &&
                            (tileFlags[start] & (CursorSpecialStructureTileFlagMask | CompletedMoatTileFlag)) == 0;
                        RouteSurfaceClass surface = ResolveMovementSurface(unit);
                        for (int i = 0; i < count; i++)
                        {
                            int contact = contacts[(i + rotation) % count];
                            if (!IsMovementSurfaceAllowed(surface, contact)) continue;
                            int target = pathRegionGrid[contact];
                            bool reachable;
                            if (plain && source > 0 && (source == target || regionQueries))
                            {
                                var key = (source, target, mode);
                                if (!regions.TryGetValue(key, out reachable))
                                    regions[key] = reachable = source == target ||
                                        QueryGroupRegionPreservingState(player, source, target, mode) != 0;
                            }
                            else
                            {
                                var position = tiles.GetTileVectorFromId(contact);
                                reachable = ProbeNativeManualPath(id, position.X, position.Y, fromMovementStart: true);
                            }
                            if (!reachable) continue;
                            route = new ManualUnitAttackRoute(unit->r_GlobalId, contact, false);
                            break;
                        }
                        rotation++;
                    }
                    (scope.Routes ??= new Dictionary<int, ManualUnitAttackRoute>()).Add(id, route);
                }
            }
            finally { EndNativeProbeBatch(); }
        }

        private bool TryReadManualAttackLeaderRegion(GameTribe* tribe, int tribeId, out int region)
        {
            region = 0;
            if (!TryReadManualAttackMember(tribe->r_LeaderUnitId, tribeId, out GameUnit* leader) ||
                leader->r_ControllableForPlayerId != tribe->r_PlayerIdOwner) return false;
            int tile = unchecked((int)leader->r_CurrentPositionTileId);
            if (!IsValidTileId(tile)) return false;
            region = pathRegionGrid[tile];
            return region > 0;
        }

        // Keep the native loop open when DC3C0 left no exact pair. An own-contact member uses its
        // admitted route; a native member cannot use this marker (its footprint is -1).
        private static void OpenWallAttackLoop(byte* manager, WetWallAttackScope scope)
        {
            if (*(int*)(manager + PathManagerFloodResultTileOffset + BuildingCandidateFootprintTileOffset) != 0 ||
                scope?.Routes == null) return;
            foreach (ManualUnitAttackRoute route in scope.Routes.Values)
            {
                if (route.Tile == 0) continue;
                WriteBuildingApproachCandidate(manager, 0, new BuildingApproachCandidate(route.Tile, -1, 0));
                return;
            }
        }

        // Member choice of a wall attack: > 0 own contact, -1 keep the old order, 0 native pair.
        private int ChooseWetWallAttackContact(int unitId, int tile, int* nativePair)
        {
            WetWallAttackScope scope = wetWallAttack;
            if (scope == null || scope.Tile != tile || scope.Epoch != mapEpoch) return 0;
            try
            {
                if (scope.Routes?.TryGetValue(unitId, out ManualUnitAttackRoute route) != true)
                    return ShareExhaustedWallContact(scope, unitId, tile, nativePair);
                if (!TryReadManualAttackMember(unitId, scope.Tribe, out GameUnit* unit) || route.GlobalId != unit->r_GlobalId) return 0;
                if (route.Tile == 0) return -1;
                if (route.MoatPlan == null) return route.Tile;
                if (GetReusableQualifiedRoute(route.MoatPlan, unit) == null) return 0;
                pendingPlan = scope.PublishedPlan = route.MoatPlan;
                return route.Tile;
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("manual-wall-attack-contact", exception);
                return 0;
            }
        }

        // A native member past DC3C0's exact pairs shares one of them (user decision 11.12.2026:
        // share slots, do not create new ones). The list is the exact one KeepExactWallAttackCandidates left.
        // Sharing belongs to the GRP-01 attack rule only. With improved manual commands off, a wet member
        // still forces mode 2 (PrepareExactWallAttack), but the group keeps Vanilla plus traversal
        // (NamedGroupException.ManualCommandsDisabled): 0 replays 120AAE, whose je +0x10B skips the member.
        private int ShareExhaustedWallContact(WetWallAttackScope scope, int unitId, int tile, int* nativePair)
        {
            if (!ManualCommandsEnabled || nativePair[-1] != 0 || nativePathManager == IntPtr.Zero ||
                !TryReadManualAttackMember(unitId, scope.Tribe, out _)) return 0;
            byte* results = (byte*)nativePathManager + PathManagerFloodResultTileOffset;
            int exact = 0;
            while (exact < VanillaAttackFloodResultCapacity &&
                *(int*)(results + exact * PathManagerFloodResultStride + BuildingCandidateApproachTileOffset) != 0 &&
                *(int*)(results + exact * PathManagerFloodResultStride + BuildingCandidateFootprintTileOffset) == tile) exact++;
            if (exact == 0) return 0;
            return *(int*)(results + (scope.SharedContacts++ % exact) * PathManagerFloodResultStride);
        }

        private int ObserveWallCursorReachability(IntPtr manager, int tile, int representative)
        {
            int native = wallCursorDetour.Original(manager, tile, representative);
            if (native != 0 || !manualWallAttackReady || !TraversalEnabled || nativeManualProbe) return native;
            try
            {
                if (!APIShared.UnitAccess.TryGetById(representative, out GameUnit* selected, out _) || selected == null) return native;
                int player = selected->r_ControllableForPlayerId;
                if (!APIShared.LocalSelectionAPI.TryCapture(player, out APIShared.LocalSelectionSnapshot selection)) return native;
                int tick = CaptureCurrentGameTick();
                int mode = manualGroundCommandMode?.Read() ?? -1;
                var key = (selection, tile, mode, mapEpoch, tick, placementRevision, cursorDiplomacy,
                    APIShared.Pathfinding.RouteTileRules.Version);
                if (tick >= 0 && wetWallCursorKey == key)
                {
                    if (wetWallCursorMoveWitness != null) priorityFortificationWitness = wetWallCursorMoveWitness;
                    return wetWallCursorAnswer;
                }
                wetWallCursorKey = key;
                wetWallCursorAnswer = 0;
                wetWallCursorMoveWitness = null;
                Span<int> contacts = stackalloc int[4];
                if (!TryGetWetWallAttackContacts(player, tile, contacts, out int count)) return native;
                var tiles = GameTileManagerAPI.Instance;
                for (int index = 0; index < selection.Count; index++)
                {
                    if (!APIShared.UnitAccess.TryGetById(selection[index].UnitId, out GameUnit* unit, out _) || unit == null ||
                        !APIShared.UnitAccess.IsReallyAlive(unit) ||
                        unit->r_ControllableForPlayerId != player || !IsManualUnitAttackMelee(unit->r_UnitChimp) || !CanDigMoat(unit)) continue;
                    foreach (int contact in contacts.Slice(0, count))
                    {
                        var target = tiles.GetTileVectorFromId(contact);
                        if (!Traversal.TryProbeShortManualMoatRoute(player, unit, target.X, target.Y)) continue;
                        // B72C0 runs before the ordinary ground dispatcher. A new attack
                        // witness must leave that dispatcher available to a proved ascent.
                        if (mode == APIShared.Internal.GroundMovePreviewEligibility.OrdinaryMoveCommandMode &&
                            TryChooseFortificationMove(0, representative) != 0 && priorityFortificationWitness?.TargetTileId == tile)
                        {
                            wetWallCursorMoveWitness = priorityFortificationWitness;
                            return native;
                        }
                        return wetWallCursorAnswer = 1;
                    }
                }
            }
            catch (Exception exception) { ReportNativeDetourBarrier("manual-wall-cursor", exception); }
            return native;
        }
    }
}
