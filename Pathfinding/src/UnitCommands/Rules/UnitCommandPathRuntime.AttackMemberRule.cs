using APIShared;
using Pathfinding.Engine;
using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal enum UnitAttackMemberDecision : byte
    {
        // The member's own flood equals the leader's: Vanilla's slot is what it would get alone.
        Native,
        // The member gets its own contact tile from the same per-member route rule.
        OwnContact,
        // The member would not attack alone; it keeps order, route and queue.
        Excluded
    }

    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // GRP-01 for AttackUnit on a stationary target (user decision 11.12.2026: the single-unit
        // standard). 11E960 case 4 floods DBC60 once from the leader's PCL and hands those slots
        // to every melee member. A single unit floods from its own PCL instead, so a member is
        // native only when its PCL and player equal the leader's. Every other melee member is
        // decided by ResolveManualUnitAttackPosition from its own movement start. Ranged and
        // siege members get their order directly in 11E960 and stay native.
        private void PrepareUnitAttackByRule(AttackCommandScope command, GameTribe* tribe, int[] units,
            int targetTile, bool wallTarget, SlotlessLadderRuntime slotless)
        {
            // Named exception NativeLeaderUnavailable: the native flood has no source without a leader.
            if (!TryReadManualAttackLeader(command, tribe, out _, out int leaderRegion) || leaderRegion <= 0) return;
            int targetRegion = pathRegionGrid[targetTile];
            Span<int> candidates = stackalloc int[MaximumUnitAttackContacts];
            int candidateCount = CaptureManualUnitAttackPositions(targetTile, targetRegion, wallTarget, candidates,
                preferAdjacent: false, out _);
            var routes = new Dictionary<int, ManualUnitAttackRoute>();
            var regions = new Dictionary<(int Player, int Source, int Mode), bool>();
            IntPtr tileManager = GameTileManagerAPI.Instance.GetTileManager();
            bool moatPossible = TraversalEnabled && tileManager != IntPtr.Zero &&
                *(int*)((byte*)tileManager + MoatRecordCountOffset) != 0;
            // DBC60 floods with E2CA0 only for an Assassin-only tribe; a mixed tribe uses E2610,
            // which is not what a single climbing Assassin gets.
            bool assassinsOnly = true;
            foreach (int id in units)
                if (TryReadManualAttackMember(id, command.TribeId, out GameUnit* member) &&
                    member->r_UnitChimp != eChimps.CHIMP_TYPE_ARAB_ASSASIN) assassinsOnly = false;
            bool leaderFloodReaches = CanLeaderFloodReachTarget(command.TribeId, tribe->r_PlayerIdOwner,
                leaderRegion, targetRegion, assassinsOnly);
            int rotation = 0;
            // G17/G15: `units` follows 119F90's ordinals, the order of 11E960's member loops, so each
            // member's slotless ladder choice counts the members before it (DF720: distance + 8 * load).
            var ladders = new RouteLadderLoad();
            BeginNativeProbeBatch();
            try
            {
                foreach (int id in units)
                {
                    if (!TryReadManualAttackMember(id, command.TribeId, out GameUnit* unit)) continue;
                    UnitAttackMemberDecision decision = ResolveUnitAttackMember(id, unit, tribe->r_PlayerIdOwner,
                        leaderRegion, leaderFloodReaches, targetRegion, candidates.Slice(0, candidateCount), regions,
                        moatPossible, wallTarget, assassinsOnly, ladders, ref rotation, out ManualUnitAttackRoute route);
                    // A contact over a slotless ladder (route graph stage of ResolveManualUnitAttackPosition)
                    // is published at the member's internal move (TryApplySlotlessAttackDestination).
                    if (route.SlotlessRoute != null) command.SlotlessObservedTargetTile = targetTile;
                    if (decision != UnitAttackMemberDecision.Native) routes.Add(id, route);
                }
            }
            finally { EndNativeProbeBatch(); }
            command.UnitAttackByRule = true;
            if (routes.Count > 0) command.ManualUnitAttackRoutes = routes;
        }

        // G17: DBC60 hands out attack slots only if its flood from the leader's PCL reaches the
        // target region. The flood asks E2610 with mode 0; the ladder attack fix retries a rejected
        // pair with the tribe's MoveHere mode (TryCreateLadderAttackProbe, TryHandleVanillaLadderRegionPair).
        // An Assassin-only tribe also falls back to E2CA0, which is not modelled here, so it keeps
        // the former native slots; so does a context without a usable proof (foreign PCL transform).
        // Leader and target are fixed for the command, so this runs once and not per member.
        private bool CanLeaderFloodReachTarget(int tribeId, int player, int leaderRegion, int targetRegion, bool assassinsOnly)
        {
            if (leaderRegion == targetRegion || assassinsOnly || originalRegionPairReachability == null ||
                nativePathManager == IntPtr.Zero || !CanUseVanillaRegionRejection()) return true;
            if (QueryGroupRegionPreservingState(player, leaderRegion, targetRegion, 0) != 0) return true;
            if (!settings.EnableMod || getTribeMovementMode == null) return false;
            int mode = getTribeMovementMode(nativeTribeManager, tribeId);
            return mode > 0 && QueryGroupRegionPreservingState(player, leaderRegion, targetRegion, mode) != 0;
        }

        // The only per-member decision for a stationary unit target. Excluded routes carry Tile 0.
        private UnitAttackMemberDecision ResolveUnitAttackMember(int id, GameUnit* unit, int tribePlayer,
            int leaderRegion, bool leaderFloodReaches, int targetRegion, ReadOnlySpan<int> candidates,
            Dictionary<(int Player, int Source, int Mode), bool> regions, bool moatPossible, bool wallTarget,
            bool assassinsOnly, RouteLadderLoad ladders, ref int rotation, out ManualUnitAttackRoute route)
        {
            route = default;
            // 11E960 gives ranged and siege members their order directly, without a slot.
            if (!IsManualUnitAttackMelee(unit->r_UnitChimp)) return UnitAttackMemberDecision.Native;
            int current = unchecked((int)unit->r_CurrentPositionTileId);
            // A member in the leader's PCL gets the leader's flood, which is its own only when that
            // flood reaches the target at all (G17: leader behind its own moat; a single unit is its own leader).
            if (leaderFloodReaches && unit->r_ControllableForPlayerId == tribePlayer && IsValidTileId(current) &&
                (assassinsOnly || !CanUseAssassinClimb(unit)) &&
                pathRegionGrid[current] == leaderRegion)
                return UnitAttackMemberDecision.Native;
            if (candidates.IsEmpty || !TryReadManualAttackStart(unit, out int start))
            {
                route = new ManualUnitAttackRoute(unit->r_GlobalId, 0, false);
                return UnitAttackMemberDecision.Excluded;
            }
            route = ResolveManualUnitAttackPosition(id, unit, start, targetRegion, candidates, regions, moatPossible,
                wallTarget, regionLevel: true, rotation: rotation++, ladders: ladders);
            return route.Tile != 0 ? UnitAttackMemberDecision.OwnContact : UnitAttackMemberDecision.Excluded;
        }

        internal sealed class UnitAttackCursorRule
        {
            internal int[] Contacts;
            internal int TargetRegion;
            // The click's moat stage (moat records present).
            internal bool MoatPossible;
            internal readonly Dictionary<(int Player, int Source, int Mode), bool> Regions =
                new Dictionary<(int Player, int Source, int Mode), bool>();
        }

        // G13: the cursor witness for a stationary hostile unit uses the click's contact set and
        // order of stages (ResolveManualUnitAttackPosition with regionLevel). Only the probe stage
        // differs: the cursor's bounded wet search replaces the click's exact moat planner.
        // A moving target is the named exception MovingUnitTarget and keeps the former witness.
        // Open point (G17): a target on a tower or gatehouse tile (building layer) keeps the former
        // witness and click; DBC60's elevated contacts add a building-type height offset that
        // CaptureManualUnitAttackPositions models only for a Keep roof (CaptureKeepUnitAttackPositions).
        private UnitAttackCursorRule CreateUnitAttackCursorRule(AttackCursorPairScope template)
        {
            if (template.FallbackKind != CursorPairFallbackKind.UnitApproach || template.TargetUnitId <= 0 ||
                !APIShared.UnitAccess.TryGetById(template.TargetUnitId, out GameUnit* target, out _) || target == null ||
                target->r_GlobalId != template.TargetUnitGlobalId || target->r_PathPlanStateBitFlags == 2) return null;
            return CreateContactRule(template.TargetTileId);
        }

        private UnitAttackCursorRule CreateContactRule(int tile)
        {
            if (!IsValidTileId(tile) || pathRegionGrid[tile] <= 0 || IsCompletedMoatTile(tile)) return null;
            bool keepTarget = nativeBuildingLayer[tile] != 0;
            if (keepTarget && !IsKeepUnitAttackTarget(tile)) return null;
            bool wallTarget = !keepTarget && (tileFlags[tile] & (uint)TilePropertyFlag.IsWall) != 0;
            // Same target predicate as PrepareManualUnitAttack: where the click keeps the native leader
            // flood, the cursor keeps the former witness instead of promising a member-rule contact.
            if (!(wallTarget ? IsFortificationRoofDestination(tile) : IsWalkableBuildingApproachEndpoint(tile))) return null;
            Span<int> contacts = stackalloc int[MaximumUnitAttackContacts];
            int count = CaptureManualUnitAttackPositions(tile, pathRegionGrid[tile], wallTarget, contacts,
                preferAdjacent: false, out _);
            IntPtr tileManager = GameTileManagerAPI.Instance.GetTileManager();
            bool moatPossible = TraversalEnabled && tileManager != IntPtr.Zero &&
                *(int*)((byte*)tileManager + MoatRecordCountOffset) != 0;
            return new UnitAttackCursorRule { Contacts = contacts.Slice(0, count).ToArray(), TargetRegion = pathRegionGrid[tile],
                MoatPossible = moatPossible };
        }

        private bool WitnessUnitAttackContact(int id, GameUnit* unit, UnitAttackCursorRule rule,
            ref PortalFingerprintCache portalSearch)
        {
            if (rule.Contacts.Length == 0 || !TryReadManualAttackStart(unit, out int start)) return false;
            // Same wet conditions as the click (wetPossible and its ladder stage).
            bool climber = CanUseAssassinClimb(unit), dig = rule.MoatPossible && CanDigMoat(unit);
            // Route graph (WEG-05), as the click's member rule: moat and slotless ladders in any order.
            bool graph = dig || CanClimbSlotlessLadders(unit);
            int source = pathRegionGrid[start], player = unit->r_ControllableForPlayerId;
            RouteSurfaceClass surface = ResolveMovementSurface(unit);
            var tiles = GameTileManagerAPI.Instance;
            bool plain = !APIShared.Pathfinding.RouteTileRules.HasRules &&
                (tileFlags[start] & (CursorSpecialStructureTileFlagMask | CompletedMoatTileFlag)) == 0;
            bool sameRegion = source > 0 && source == rule.TargetRegion;
            bool dryRejected = false;
            if (plain && (sameRegion || (!climber && source > 0 &&
                originalRegionPairReachability != null && CanUseVanillaRegionRejection())))
            {
                bool reachable = sameRegion;
                if (!reachable)
                {
                    int mode = unchecked((short)unit->r_PathConnectionMode);
                    var key = (player, source, mode);
                    if (!rule.Regions.TryGetValue(key, out reachable))
                        rule.Regions[key] = reachable = QueryGroupRegionPreservingState(player, source, rule.TargetRegion, mode) != 0;
                }
                if (reachable)
                {
                    foreach (int contact in rule.Contacts)
                    {
                        var position = tiles.GetTileVectorFromId(contact);
                        if (IsMovementSurfaceAllowed(surface, contact) && !IsForbiddenMoveDestination(player, position.X, position.Y))
                            return true;
                    }
                }
                if (!graph) return false;
                // G17 (cost): E2610 with the member's own mode already rejected every dry route, like
                // the click's dryPossible. No native dry probe per contact; only the route graph stage.
                dryRejected = !reachable;
            }
            bool refreshed = false;
            foreach (int contact in rule.Contacts)
            {
                var position = tiles.GetTileVectorFromId(contact);
                if (!IsMovementSurfaceAllowed(surface, contact) || IsForbiddenMoveDestination(player, position.X, position.Y)) continue;
                if (contact == start) return true;
                int remaining = GroupCommandRules.MemberMoatRouteBudget;
                if (dryRejected
                    ? ClassifyMemberRoute(unit, id, player, position.X, position.Y, cursor: true, fullField: false, ref remaining,
                        ref refreshed, null, out _, out _) == ManualRegionAdmission.Reachable
                    : ProbeNativeCursorPath(id, position.X, position.Y, graph, ref portalSearch, fromMovementStart: true)) return true;
            }
            return false;
        }

        // A native-member slot once DBC60's list is exhausted: like a single unit, the member keeps
        // attacking from a contact the same flood produced (user decision 11.12.2026: share slots,
        // do not create new ones).
        private int ShareExhaustedUnitAttackSlot(AttackCommandScope command)
        {
            if (nativePathManager == IntPtr.Zero) return 0;
            byte* results = (byte*)nativePathManager + PathManagerFloodResultTileOffset;
            int count = 0;
            while (count < VanillaAttackFloodResultCapacity &&
                IsValidTileId(*(int*)(results + count * PathManagerFloodResultStride))) count++;
            if (count == 0) return 0;
            int index = command.SharedUnitAttackSlots++ % count;
            return *(int*)(results + index * PathManagerFloodResultStride);
        }
    }
}
