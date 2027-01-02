using System;
using System.Collections.Generic;
using APIShared;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private readonly SortedDictionary<int, ClimbingMoveOrder> climbingMoveOrders =
            new SortedDictionary<int, ClimbingMoveOrder>();
        private readonly List<int> finishedClimbingMoveOrders = new List<int>();
        private bool climbingMoveOrdersReady;
        internal Action<int, uint> retireClimberQueue;
        internal Action<int, QueueCommand, List<QueueUnitIdentity>> dispatchLandedAttack;
        internal bool IsClimbingForQueue(GameUnit* unit) => settings.EnableMod && IsActiveClimbingTransition(unit);
        [ThreadStatic] private static ClimbingMoveBatch stagedClimbingMoves;
        [ThreadStatic] private static ClimbingMoveOrder publishingClimbingMove;

        private sealed class ClimbingMoveBatch
        {
            internal TribeIssueOrderMoveHereEventArgs Arguments;
            internal bool LocallyAccepted;
            internal int AnchorX, AnchorY;
            internal readonly List<ClimbingMoveOrder> Orders = new List<ClimbingMoveOrder>();
        }

        private sealed class ClimbingMoveOrder
        {
            internal int UnitId, Player, X, Y, AnchorX, AnchorY, LandingX, LandingY, PreviousX, PreviousY;
            internal uint GlobalId, PortalSerial;
            internal ushort PortalId, PreviousCommand;
            internal bool Ladder;
            internal QueueCommand Attack;
        }

        private bool IsActiveClimbingTransition(GameUnit* unit) =>
            climbingMoveOrdersReady && (unit->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb ||
                (unit->r_UnitChimp == eChimps.CHIMP_TYPE_ARAB_ASSASIN &&
                 AssassinClimbCancellationPolicy.IsClimbingState(unit->r_AIState)));

        private bool TryPlanClimbingMove(int id, GameUnit* unit, in MoveRuleQuery query, out int x, out int y)
        {
            x = y = 0;
            return UnitAccess.IsReallyAlive(unit) && unit->r_ControllableForPlayerId == query.Player &&
                (query.Tribe <= 0 || unit->r_TribeId == query.Tribe) &&
                TryReadClimbingLanding(id, unit, out _, out x, out y, cursor: query.Tribe < 0) &&
                CanFinishClimbingMove(id, unit, query.X, query.Y, x, y, cursor: query.Tribe < 0);
        }

        private void StageClimbingMoves(TribeIssueOrderMoveHereEventArgs args, bool alreadyVetoed)
        {
            bool formation = manualAdmission?.FormationOrder == true && ReferenceEquals(manualAdmission.NativeArguments, args);
            if (alreadyVetoed || !climbingMoveOrdersReady || !settings.EnableMod || nativeManualProbe || !TribeCommandDispatchBoundary.IsDispatching ||
                (!formation && !ReferenceEquals(manualPlayerMove.GroupArguments, args) &&
                    !(manualAdmission?.DeferredCount > 0 && ReferenceEquals(manualAdmission.NativeArguments, args))) ||
                !args.IsNewOrder ||
                queueDefersMove?.Invoke(args) == true ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                !ManualCommandOwner.Is(tribe->r_PlayerIdOwner) ||
                !TryCreateMoveRuleQuery(args.TribeId, tribe->r_PlayerIdOwner, args.TileX, args.TileY, null,
                    out _, out _, requireManualCommands: false))
                return;
            var admission = manualAdmission;
            bool planned = ManualCommandsEnabled && admission?.Supported == true && ReferenceEquals(admission.NativeArguments, args);
            if (planned && admission.DeferredCount == 0) return;
            bool locallyAccepted = args.SkipOriginalFunction && (formation || manualPlayerMove.Rejected) &&
                manualAdmission?.RejectAll == true;
            if (args.SkipOriginalFunction && !locallyAccepted) return;
            ClimbingMoveBatch batch = null;
            BeginNativeProbeBatch();
            try
            {
                for (int ordinal = 0; ordinal < tribe->r_UnitsInGroup; ordinal++)
                {
                    int unitId = getGroupUnitId(nativeTribeManager, args.TribeId, ordinal);
                    if (!UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) || unit == null ||
                        !UnitAccess.IsReallyAlive(unit) || unit->r_TribeId != args.TribeId ||
                        unit->r_ControllableForPlayerId != tribe->r_PlayerIdOwner ||
                        !TryReadClimbingLanding(unitId, unit, out bool ladder, out int x, out int y))
                        continue;
                    int goalX = args.TileX, goalY = args.TileY;
                    if (planned)
                    {
                        if (!admission.IsDeferred(unitId, unit->r_GlobalId)) continue;
                        if (admission.TryGetDefaultDestination(unitId, unit->r_GlobalId, out int sx, out int sy))
                        { goalX = sx; goalY = sy; }
                    }
                    else if (!CanFinishClimbingMove(unitId, unit, goalX, goalY, x, y)) continue;
                    batch ??= new ClimbingMoveBatch { Arguments = args, LocallyAccepted = locallyAccepted,
                        AnchorX = args.TileX, AnchorY = args.TileY };
                    batch.Orders.Add(new ClimbingMoveOrder
                    {
                        UnitId = unitId, GlobalId = unit->r_GlobalId, Player = unit->r_ControllableForPlayerId,
                        AnchorX = args.TileX, AnchorY = args.TileY,
                        Ladder = ladder, LandingX = x, LandingY = y, X = goalX, Y = goalY,
                        PreviousX = unit->r_TargetTilePositionX2, PreviousY = unit->r_TargetTilePositionY2,
                        PreviousCommand = unit->r_AI_LastIssuedTribeCommand,
                        PortalId = unit->r_SelectedConnectionRecordId, PortalSerial = unit->r_SelectedConnectionRecordGlobalId
                    });
                }
            }
            finally { EndNativeProbeBatch(); }
            if (batch == null) return;
            if (planned && args.IsPatrolPath == (short)TribePatrolMode.None && admission.Reachable == admission.DeferredCount)
            {
                args.SkipOriginalFunction = true;
                batch.LocallyAccepted = locallyAccepted = true;
            }
            stagedClimbingMoves = batch;
            if (locallyAccepted) args.ReturnValue = 1;
        }

        internal long CommitClimbingMoves(long result)
        {
            ClimbingMoveBatch batch = stagedClimbingMoves;
            if (batch == null) return result;
            var args = batch.Arguments;
            if (args.SkipOriginalFunction && (!batch.LocallyAccepted || result <= 0)) return result;
            // A newly accepted order must take precedence over a restored order for the same unit.
            TakeRestoredClimbingMoveOrders();
            int committed = 0;
            foreach (ClimbingMoveOrder order in batch.Orders)
            {
                if (batch.AnchorX != args.TileX || batch.AnchorY != args.TileY ||
                    !TryGetClimbingMoveUnit(order, out GameUnit* unit) || unit->r_TribeId != args.TribeId ||
                    !TryReadClimbingLanding(order.UnitId, unit, out bool ladder, out int x, out int y) ||
                    ladder != order.Ladder || x != order.LandingX || y != order.LandingY)
                    continue;
                climbingMoveOrders[order.UnitId] = order;
                committed++;
                retireClimberQueue?.Invoke(order.UnitId, order.GlobalId);
            }
            if (batch.LocallyAccepted) formationRuntime?.CompleteDeferredFormation(args, committed);
            if (committed == 0) return batch.LocallyAccepted ? 0 : result;
            if (batch.LocallyAccepted && ReferenceEquals(manualPlayerMove.GroupArguments, args)) manualPlayerMove.Rejected = false;
            return result > 0 ? result : 1;
        }

        internal void CollectClimbingMoveMarkers(int tribe, Action<int> add)
        {
            foreach (var order in climbingMoveOrders.Values)
                if (order.Attack == null && TryGetClimbingMoveUnit(order, out var unit) && unit->r_TribeId == tribe)
                    add(GameTileManagerAPI.Instance.GetTileId(order.X, order.Y));
        }

        private bool TryGetClimbingMoveUnit(ClimbingMoveOrder order, out GameUnit* unit) =>
            UnitAccess.TryGetById(order.UnitId, out unit, out _) && unit != null && UnitAccess.IsReallyAlive(unit) &&
            unit->r_GlobalId == order.GlobalId && unit->r_ControllableForPlayerId == order.Player &&
            unit->r_TargetTilePositionX2 == order.PreviousX && unit->r_TargetTilePositionY2 == order.PreviousY &&
            unit->r_AI_LastIssuedTribeCommand == order.PreviousCommand;

        private bool TryReadClimbingLanding(int unitId, GameUnit* unit, out bool ladder, out int x, out int y, bool cursor = false)
        {
            ladder = unit->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb;
            x = unit->r_NextTilePositionX2;
            y = unit->r_NextTilePositionY2;
            if (!ladder && (unit->r_UnitChimp != eChimps.CHIMP_TYPE_ARAB_ASSASIN ||
                !AssassinClimbCancellationPolicy.IsClimbingState(unit->r_AIState)))
                return false;
            if ((uint)x >= MapWidth || (uint)y >= MapWidth) return false;
            int tile = GameTileManagerAPI.Instance.GetTileId(x, y);
            if (!IsValidTileId(tile)) return false;
            if (!ladder) return tile == unit->r_NextPositionTileId2;

            // 1988F0 writes the ladder exit X/Y and leaves the packed Next tile from
            // the approach untouched. 187110 reconstructs the packed ID at landing.
            // Verify the exact exit against the actor's current portal reservation.
            int portalId = unit->r_SelectedConnectionRecordId;
            uint serial = unit->r_SelectedConnectionRecordGlobalId;
            if (serial == 0) return false;
            if (portalId == 0)
                return cursor
                    ? SlotlessLadderCandidate.Runtime?.TryReadClimbingCursorExit(serial, tile) == true
                    : SlotlessLadderCandidate.Runtime?.IsClimbing(unitId, unit, tile) == true;
            Span<PathConnectionRecord> records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            if ((uint)portalId >= (uint)records.Length) return false;
            ref PathConnectionRecord record = ref records[portalId];
            if (record.r_IsActive == 0 || record.r_IsEnabledOrOpen == 0 ||
                record.r_ConnectionClass != PathConnectionClass.LadderClimb || record.r_RecordGlobalId != serial ||
                tile != (unit->N000000A6 == 0 ? record.r_ExitTileId : record.r_EntryTileId))
                return false;
            for (int i = 0; i < NativePortalRegistrationCapacity; i++)
                if (record.r_RegisteredUnitIds[i] == unitId && record.r_RegisteredUnitGlobalIds[i] == unit->r_GlobalId)
                    return true;
            return false;
        }

        private bool CanFinishClimbingMove(int unitId, GameUnit* unit, int x, int y, int landingX, int landingY, bool cursor = false)
        {
            if (!CanUseVanillaRegionRejection()) return false;
            var tiles = GameTileManagerAPI.Instance;
            int destination = tiles.GetTileId(x, y);
            int landing = tiles.GetTileId(landingX, landingY);
            if (!IsValidTileId(destination) || !IsValidTileId(landing) ||
                movementTargetAvailability[y * MapWidth + x] == 0 ||
                IsForbiddenMoveDestination(unit->r_ControllableForPlayerId, x, y) ||
                !IsMovementSurfaceAllowed(ResolveMovementSurface(unit), destination))
                return false;
            if ((x == landingX && y == landingY) ||
                ProbeNativeManualPath(unitId, x, y, out _, fromMovementStart: false, landingX, landingY)) return true;

            // The landing route may itself need another ladder or a friendly moat. The graph
            // reads the simulated pose of this copy without changing the registered climber.
            bool moat = TraversalEnabled && CanDigMoat(unit);
            int portals = CanClimbSlotlessLadders(unit) ? 1 : 0;
            if (Traversal == null || (!moat && portals == 0) || CanUseAssassinClimb(unit)) return false;
            GameUnit landed = *unit;
            landed.r_CurrentTilePositionX = (ushort)landingX;
            landed.r_CurrentTilePositionY = (ushort)landingY;
            landed.r_CurrentPositionTileId = (uint)landing;
            landed.r_PathPlanStateBitFlags = 0;
            landed.r_MovementSubstep = 8;
            var plan = new PlanScope(unitId, x, y) { PlayerId = unit->r_ControllableForPlayerId,
                UnitGlobalId = unit->r_GlobalId, IdentityBound = true };
            int remaining = GroupCommandRules.MemberMoatRouteBudget;
            bool refreshed = false;
            return Traversal.ClassifyManualRoute(plan, &landed, moat, portals, ref remaining, ref refreshed,
                cursor, fullField: false, out _) == ManualRegionAdmission.Reachable;
        }

        private bool ArrivedFromClimbing(GameUnit* unit, ClimbingMoveOrder order) =>
            TryGetClimbingMoveStart(unit, order, out _, out _);

        private bool TryGetClimbingMoveStart(GameUnit* unit, ClimbingMoveOrder order, out int x, out int y)
        {
            x = order.LandingX;
            y = order.LandingY;
            var tiles = GameTileManagerAPI.Instance;
            int landing = tiles.GetTileId(x, y);
            if (unit->r_CurrentTilePositionX != x || unit->r_CurrentTilePositionY != y ||
                unit->r_CurrentPositionTileId != landing || unit->r_HeightElevation != tiles.GetTileHeight(landing))
                return false;
            if (order.Ladder && order.Attack == null) return unit->r_MovementSubstep == 8;
            if (unit->N000001F6_3 != 0 || AssassinClimbCancellationPolicy.IsClimbingState(unit->r_AIState) ||
                unit->r_InterestingTodo1 != 0)
                return false;

            // State 129 commits the lower tile before the descent animation ends. By the
            // first observed state 101, Vanilla can already have started one ordinary step.
            // Give 196280 the same start it uses for any Move at that moment.
            GetNativeMovementStart(unit, out x, out y);
            if (x == order.LandingX && y == order.LandingY) return unit->r_MovementSubstep == 8;
            return unit->r_MovementSubstep < 8 &&
                Math.Abs(x - order.LandingX) <= 1 && Math.Abs(y - order.LandingY) <= 1 &&
                (uint)x < MapWidth && (uint)y < MapWidth &&
                tiles.GetTileId(x, y) == unit->r_NextPositionTileId2;
        }

        // A later loss of one slot must not redistribute the rest of the selection.
        private bool ResolveLandingGoal(ClimbingMoveOrder order, GameUnit* unit, int x, int y)
        {
            if (CanFinishClimbingMove(order.UnitId, unit, order.X, order.Y, x, y)) return true;
            if (!CanUseVanillaRegionRejection() || IsForbiddenMoveDestination(order.Player, order.AnchorX, order.AnchorY))
                return false;
            var group = new LadderGroupSlots { X = order.AnchorX, Y = order.AnchorY };
            var tiles = GameTileManagerAPI.Instance;
            foreach (var other in climbingMoveOrders.Values)
                if (other.Player == order.Player && TryGetClimbingMoveUnit(other, out _))
                    group.Assigned.Add(tiles.GetTileId(other.X, other.Y));
            int tribeId = unit->r_TribeId;
            if (tribeId > 0 && GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null)
                for (int i = 0; i < tribe->r_UnitsInGroup; i++)
                {
                    int id = getGroupUnitId(nativeTribeManager, tribeId, i);
                    if (id == order.UnitId || !UnitAccess.TryGetById(id, out GameUnit* peer, out _) ||
                        peer == null || !UnitAccess.IsReallyAlive(peer)) continue;
                    group.Assigned.Add(tiles.GetTileId(peer->r_TargetTilePositionX2, peer->r_TargetTilePositionY2));
                    group.Assigned.Add(tiles.GetTileId(peer->r_AttackMoveToTargetTileX, peer->r_AttackMoveToTargetTileY));
                }
            if (!TryFindLandingSlot(group, unit, order.Player, out var slot) ||
                !CanFinishClimbingMove(order.UnitId, unit, slot.X, slot.Y, x, y)) return false;
            order.X = slot.X;
            order.Y = slot.Y;
            return true;
        }

        private void RedirectClimbingLanding(UnitMoveHereEventArgs args)
        {
            TakeRestoredClimbingMoveOrders();
            if (args.SkipOriginalFunction || !settings.EnableMod ||
                !climbingMoveOrders.TryGetValue(args.UnitId, out var order) || !order.Ladder || order.Attack != null ||
                args.TileX != order.PreviousX || args.TileY != order.PreviousY ||
                !TryGetClimbingMoveUnit(order, out GameUnit* unit) || !ArrivedFromClimbing(unit, order) ||
                unit->r_InterestingTodo1 != 0 || unit->r_PathPlanStateBitFlags != 0 ||
                unit->r_SelectedConnectionRecordId != order.PortalId ||
                unit->r_SelectedConnectionRecordGlobalId != order.PortalSerial)
                return;
            SlotlessLadderApproach approach = null;
            if (order.PortalId == 0 &&
                SlotlessLadderCandidate.Runtime?.IsLandingReplan(args.UnitId, args.TileX, args.TileY, out approach) != true)
                return;
            climbingMoveOrders.Remove(args.UnitId);
            if (!ResolveLandingGoal(order, unit, order.LandingX, order.LandingY))
                return;

            // 19AB10 has committed the landing and is about to replan. The private executor
            // identifies its active stage by the original target before we give it the new one.
            if (approach != null)
            {
                approach.GroupSlots = null;
                approach.TargetX = order.X;
                approach.TargetY = order.Y;
            }
            args.TileX = order.X;
            args.TileY = order.Y;
            unit->r_AttackMoveToTargetTileX = (ushort)order.X;
            unit->r_AttackMoveToTargetTileY = (ushort)order.Y;
            // The landing brought back the ladder order from before the climb. The move replaces it.
            const ushort placingLadder = 0x67, walking = 0x65;
            if (unit->r_UnitChimp == eChimps.CHIMP_TYPE_LADDERMAN && unit->r_AIState == placingLadder) unit->r_AIState = walking;
        }

        private void ExecuteClimbingMoveOrders(int mapTick)
        {
            TakeRestoredClimbingMoveOrders();
            if (climbingMoveOrders.Count == 0) return;
            if (disposed || !climbingMoveOrdersReady || !settings.EnableMod)
            {
                climbingMoveOrders.Clear();
                return;
            }
            // The Extender's AI-state event is raised before the value is stored. The tick
            // boundary sees the committed tile, height and AI state after the climb.
            finishedClimbingMoveOrders.Clear();
            foreach (KeyValuePair<int, ClimbingMoveOrder> entry in climbingMoveOrders)
            {
                ClimbingMoveOrder order = entry.Value;
                if (!TryGetClimbingMoveUnit(order, out GameUnit* unit) ||
                    (order.Ladder
                        ? unit->r_InterestingTodo1 != (ushort)PathConnectionClass.LadderClimb ||
                            unit->r_SelectedConnectionRecordId != order.PortalId ||
                            unit->r_SelectedConnectionRecordGlobalId != order.PortalSerial
                        : !AssassinClimbCancellationPolicy.IsClimbingState(unit->r_AIState)))
                    finishedClimbingMoveOrders.Add(entry.Key);
            }
            if (finishedClimbingMoveOrders.Count == 0) return;
            var targets = new List<(int Tribe, QueueCommand Order, List<QueueUnitIdentity> Members)>();
            foreach (int unitId in finishedClimbingMoveOrders)
            {
                if (!climbingMoveOrders.TryGetValue(unitId, out var order)) continue;
                climbingMoveOrders.Remove(unitId);
                if (!TryGetClimbingMoveUnit(order, out GameUnit* unit) ||
                    !TryGetClimbingMoveStart(unit, order, out int x, out int y)) continue;
                if (order.Attack != null)
                {
                    int tribe = unit->r_TribeId;
                    var members = targets.Find(t => t.Tribe == tribe && t.Order.HasSamePayload(order.Attack)).Members;
                    if (members == null)
                        targets.Add((tribe, order.Attack, members = new List<QueueUnitIdentity>()));
                    members.Add(new QueueUnitIdentity(unitId, order.GlobalId));
                    continue;
                }
                if (order.Ladder || !ResolveLandingGoal(order, unit, x, y)) continue;

                // Vanilla has already returned the Assassin to normal movement. Match the receipt
                // for this exact unit before displaying the new destination.
                ClimbingMoveOrder parent = publishingClimbingMove;
                publishingClimbingMove = order;
                try
                {
                    if (APIShared.UnitAccess.TryGetById(unitId, out _, out _))
                        GameUnitManagerAPI.Instance.MoveToTile(unitId, order.X, order.Y);
                }
                finally { publishingClimbingMove = parent; }
            }
            foreach (var target in targets)
                dispatchLandedAttack?.Invoke(target.Tribe, target.Order, target.Members);
        }

        private bool CanPublishAssassinClimbMove(int unitId, UnitMoveHereEventArgs args)
        {
            ClimbingMoveOrder order = publishingClimbingMove;
            return order != null && !order.Ladder && order.UnitId == unitId && args.UnitId == unitId &&
                args.TileX == order.X && args.TileY == order.Y &&
                TryGetClimbingMoveUnit(order, out GameUnit* unit) && CanUseAssassinClimb(unit);
        }

        private void ObserveClimbingMovePublication(UnitMoveHereEventArgs args)
        {
            ClimbingMoveOrder order = publishingClimbingMove;
            if (order == null || args.ReturnValue != 1 || args.UnitId != order.UnitId ||
                args.TileX != order.X || args.TileY != order.Y ||
                !UnitAccess.TryGetById(args.UnitId, out GameUnit* unit, out _) || unit == null ||
                !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != order.GlobalId)
                return;
            unit->r_AttackMoveToTargetTileX = (ushort)order.X;
            unit->r_AttackMoveToTargetTileY = (ushort)order.Y;
        }

        private bool CanReachAfterClimb(int id, GameUnit* unit, int[] contacts, bool cursor)
        {
            if (contacts == null || !TryReadClimbingLanding(id, unit, out _, out int x, out int y, cursor)) return false;
            foreach (int tile in contacts)
            {
                if (!IsValidTileId(tile)) continue;
                var point = GameTileManagerAPI.Instance.GetTileVectorFromId(tile);
                if (CanFinishClimbingMove(id, unit, point.X, point.Y, x, y, cursor)) return true;
            }
            return false;
        }

        // Keep the target identity alongside the transition until the ordinary executor can run. Do not issue a second
        // attack to walkers, automatic chase updates or members already in contact.
        internal void RememberClimbingAttacks(TribeIssueOrderWithTargetEventArgs args, GameTribe* tribe, QueueCommandKind kind)
        {
            if (!ManualCommandsEnabled || !climbingMoveOrdersReady || args.a6 == 1 || !CanUseVanillaRegionRejection() ||
                !ManualCommandOwner.Is(tribe->r_PlayerIdOwner)) return;
            QueueCommand attack = null;
            int[] contacts = null;
            int player = tribe->r_PlayerIdOwner;
            uint global = unchecked((uint)args.TargetValue2);
            for (int i = 0; i < tribe->r_UnitsInGroup; i++)
            {
                int id = getGroupUnitId(nativeTribeManager, args.TribeId, i);
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null ||
                    !IsActiveClimbingTransition(unit) || !UnitAccess.IsReallyAlive(unit) ||
                    unit->r_TribeId != args.TribeId || unit->r_ControllableForPlayerId != player ||
                    unit->r_IsKilledByProjectile != 0) continue;
                var member = new QueueUnitIdentity(id, unit->r_GlobalId);
                if (GetQueueTargetRecipient(args, member) == QueueTargetRecipient.Accepted) continue;
                if (contacts == null)
                {
                    if (args.AICommand == TribeAICommand.AttackUnit)
                    {
                        if (!UnitAccess.TryGetById(args.TargetValue1, out GameUnit* target, out _) || target == null ||
                            !UnitAccess.IsReallyAlive(target) || target->r_GlobalId != global ||
                            target->r_ControllableForPlayerId == player ||
                            !GamePlayerManagerAPI.Instance.IsPlayerIdValid(target->r_ControllableForPlayerId) ||
                            GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(player, target->r_ControllableForPlayerId)) return;
                        contacts = CreateContactRule(unchecked((int)target->r_CurrentPositionTileId))?.Contacts;
                    }
                    else if (IsBuildingAttackCommand(args.AICommand) &&
                        TryValidateHostileBuildingTarget(args.TargetValue1, global, player, out var building))
                        contacts = CreateHudBuildingCursorRule(args.TargetValue1, building).Approaches;
                    if (contacts == null || contacts.Length == 0) return;
                }
                if (!CanReachAfterClimb(id, unit, contacts, false)) continue;
                if (!TryReadClimbingLanding(id, unit, out bool ladder, out int x, out int y)) continue;
                attack ??= new QueueCommand(kind, args.TargetValue1, args.TargetValue2, args.a6);
                climbingMoveOrders[id] = new ClimbingMoveOrder {
                    UnitId = id, GlobalId = member.GlobalId, Player = player, Attack = attack,
                    Ladder = ladder, LandingX = x, LandingY = y, X = x, Y = y, AnchorX = x, AnchorY = y,
                    PreviousX = unit->r_TargetTilePositionX2, PreviousY = unit->r_TargetTilePositionY2,
                    PreviousCommand = unit->r_AI_LastIssuedTribeCommand,
                    PortalId = unit->r_SelectedConnectionRecordId, PortalSerial = unit->r_SelectedConnectionRecordGlobalId
                };
                retireClimberQueue?.Invoke(id, member.GlobalId);
            }
        }

        internal void CancelClimbingMoves(TribeIssueOrderWithTargetEventArgs args)
        {
            if (args.AICommand != TribeAICommand.UnitStop) return;
            TakeRestoredClimbingMoveOrders();
            if (climbingMoveOrders.Count == 0) return;
            if (!GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null) return;
            for (int ordinal = 0; ordinal < tribe->r_UnitsInGroup; ordinal++)
                climbingMoveOrders.Remove(getGroupUnitId(nativeTribeManager, args.TribeId, ordinal));
        }
    }
}
