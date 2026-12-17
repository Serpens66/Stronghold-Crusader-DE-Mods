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
        [ThreadStatic] private static ClimbingMoveBatch stagedClimbingMoves;
        [ThreadStatic] private static ClimbingMoveOrder publishingClimbingMove;

        private sealed class ClimbingMoveBatch
        {
            internal TribeIssueOrderMoveHereEventArgs Arguments;
            internal bool LocallyAccepted;
            internal readonly List<ClimbingMoveOrder> Orders = new List<ClimbingMoveOrder>();
        }

        private sealed class ClimbingMoveOrder
        {
            internal int UnitId, Player, X, Y, LandingX, LandingY, PreviousX, PreviousY;
            internal uint GlobalId, PortalSerial;
            internal ushort PortalId, PreviousCommand;
            internal bool Ladder;
        }

        private bool IsActiveClimbingTransition(GameUnit* unit) =>
            climbingMoveOrdersReady && (unit->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb ||
                (unit->r_UnitChimp == eChimps.CHIMP_TYPE_ARAB_ASSASIN &&
                 AssassinClimbCancellationPolicy.IsClimbingState(unit->r_AIState)));

        private void StageClimbingMoves(TribeIssueOrderMoveHereEventArgs args, bool alreadyVetoed)
        {
            bool formation = manualAdmission?.FormationOrder == true && ReferenceEquals(manualAdmission.NativeArguments, args);
            if (alreadyVetoed || !climbingMoveOrdersReady || !settings.EnableMod || nativeManualProbe || !TribeCommandDispatchBoundary.IsDispatching ||
                (!formation && !ReferenceEquals(manualPlayerMove.GroupArguments, args)) ||
                !args.IsNewOrder || args.IsPatrolPath != (short)TribePatrolMode.None ||
                queueDefersMove?.Invoke(args) == true ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                !ManualCommandOwner.Is(tribe->r_PlayerIdOwner) ||
                !TryCreateMoveRuleQuery(args.TribeId, tribe->r_PlayerIdOwner, args.TileX, args.TileY, null,
                    out _, out _, requireManualCommands: false))
                return;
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
                        !TryReadClimbingLanding(unitId, unit, out bool ladder, out int x, out int y) ||
                        !CanFinishClimbingMove(unitId, unit, args.TileX, args.TileY, x, y))
                        continue;
                    batch ??= new ClimbingMoveBatch { Arguments = args, LocallyAccepted = locallyAccepted };
                    batch.Orders.Add(new ClimbingMoveOrder
                    {
                        UnitId = unitId, GlobalId = unit->r_GlobalId, Player = unit->r_ControllableForPlayerId,
                        Ladder = ladder, LandingX = x, LandingY = y, X = args.TileX, Y = args.TileY,
                        PreviousX = unit->r_TargetTilePositionX2, PreviousY = unit->r_TargetTilePositionY2,
                        PreviousCommand = unit->r_AI_LastIssuedTribeCommand,
                        PortalId = unit->r_SelectedConnectionRecordId, PortalSerial = unit->r_SelectedConnectionRecordGlobalId
                    });
                }
            }
            finally { EndNativeProbeBatch(); }
            if (batch == null) return;
            stagedClimbingMoves = batch;
            if (locallyAccepted) args.ReturnValue = 1;
        }

        internal long CommitClimbingMoves(long result)
        {
            ClimbingMoveBatch batch = stagedClimbingMoves;
            if (batch == null) return result;
            var args = batch.Arguments;
            if (args.SkipOriginalFunction && (!batch.LocallyAccepted || result <= 0)) return result;
            bool committed = false;
            foreach (ClimbingMoveOrder order in batch.Orders)
            {
                if (order.X != args.TileX || order.Y != args.TileY ||
                    !TryGetClimbingMoveUnit(order, out GameUnit* unit) || unit->r_TribeId != args.TribeId ||
                    !TryReadClimbingLanding(order.UnitId, unit, out bool ladder, out int x, out int y) ||
                    ladder != order.Ladder || x != order.LandingX || y != order.LandingY)
                    continue;
                climbingMoveOrders[order.UnitId] = order;
                committed = true;
            }
            if (!committed) return batch.LocallyAccepted ? 0 : result;
            if (batch.LocallyAccepted && ReferenceEquals(manualPlayerMove.GroupArguments, args)) manualPlayerMove.Rejected = false;
            return result > 0 ? result : 1;
        }

        internal void CollectClimbingMoveMarkers(int tribe, Action<int> add)
        {
            foreach (var order in climbingMoveOrders.Values)
                if (TryGetClimbingMoveUnit(order, out var unit) && unit->r_TribeId == tribe)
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
            if (order.Ladder) return unit->r_MovementSubstep == 8;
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

        private void RedirectClimbingLanding(UnitMoveHereEventArgs args)
        {
            TakeRestoredClimbingMoveOrders();
            if (args.SkipOriginalFunction || !settings.EnableMod ||
                !climbingMoveOrders.TryGetValue(args.UnitId, out var order) || !order.Ladder ||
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
            if (!CanFinishClimbingMove(args.UnitId, unit, order.X, order.Y, order.LandingX, order.LandingY))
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
            foreach (int unitId in finishedClimbingMoveOrders)
            {
                if (!climbingMoveOrders.TryGetValue(unitId, out var order)) continue;
                climbingMoveOrders.Remove(unitId);
                if (order.Ladder || !TryGetClimbingMoveUnit(order, out GameUnit* unit) ||
                    !TryGetClimbingMoveStart(unit, order, out int x, out int y) ||
                    !CanFinishClimbingMove(unitId, unit, order.X, order.Y, x, y))
                    continue;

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
