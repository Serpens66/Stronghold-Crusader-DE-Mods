using APIShared.Pathfinding;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using APIShared.Units;
using SHCDESE.EventAPI.Units;
using SHCDESE.EventAPI.Tribes;
using APIShared.Simulation;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class SlotlessLadderRuntime : IUnitMoveObserver
    {
        // F4630's participant bound, kept by the private records as well (at most 50 per ladder).
        private const int NativeReservationLimit = UnitCommandPathRuntime.SlotlessLadderCapacity;
        // DF720's gate-only result has no row or reservation. 1855A0 finishes it by replanning to the same tile.
        private const ushort GateRouteWithoutPortal = 200;
        private readonly Action<string> note;
        private NativeLadderHooks hooks;
        private IDisposable unitMoveSubscription;
        private IDisposable deleteSubscription;
        private IDisposable stopSubscription;
        private Session current;
        private readonly Func<bool> enabled;
        private readonly Func<bool> commandHooksReady;
        private readonly Func<UnitMoveContext, (SlotlessLadderApproach Route, Func<bool> ScopeCurrent)> getRoute;

        private sealed class Session
        {
            internal readonly long Id;
            // The input dispatcher also reads ladders without taking the simulation monitor.
            internal readonly ConcurrentDictionary<int, SlotlessLadderRecord> Ladders = new ConcurrentDictionary<int, SlotlessLadderRecord>();
            internal readonly Dictionary<int, SlotlessLadderApproach> Actors = new Dictionary<int, SlotlessLadderApproach>();
            internal readonly LinkedList<int> Waiting = new LinkedList<int>();
            internal bool CapacityChanged, TeamOrLadderChanged;
            internal bool HasBorrowedPortals;
            internal uint NextSerial;
            internal volatile bool AcceptingOrders = true;
            internal volatile bool Ended;

            internal Session(long id) => Id = id;
        }

        private sealed class PendingMovement : IUnitMoveInvocation
        {
            internal SlotlessLadderRuntime Runtime;
            internal Session Session;
            internal int UnitId;
            internal SlotlessLadderApproach Route;
            internal Func<bool> ScopeCurrent;

            public void Complete(UnitMoveCompletion move)
            {
                if (move.IsCurrentWorld && move.NativeReturned && move.NativeResult == 1 && ScopeCurrent())
                    Runtime.Confirm(Session, UnitId, Route);
            }
        }

        internal SlotlessLadderRuntime(Action<string> note, Func<bool> enabled, Func<bool> commandHooksReady,
            Func<UnitMoveContext, (SlotlessLadderApproach Route, Func<bool> ScopeCurrent)> getRoute)
        {
            this.note = note;
            this.enabled = enabled;
            this.commandHooksReady = commandHooksReady;
            this.getRoute = getRoute;
        }

        internal bool Activate(ModApiClient api, NativeLadderHooks nativeHooks, out string reason)
        {
            hooks = nativeHooks;
            if (!UnitMoveEvents.TryRegister(PathfindingPlugin.PluginGuid, "slotless-ladder", this, out reason,
                enabled: () => Volatile.Read(ref current)?.AcceptingOrders == true))
                return false;
            if (!api.TryGetMissionLifecycle(out var missions, out var diagnostic) ||
                !missions.TryRegisterObserver("ladder-candidate", OnMissionStart, OnMissionEnd, null, out diagnostic))
            {
                reason = diagnostic.Reason;
                return false;
            }
            if (!SimulationTickEvents.TryRegister(PathfindingPlugin.PluginGuid, "ladder-waiting-moves", AdvanceWaitingMoves, out reason) ||
                !RegisterSaves(out reason))
                return false;
            RegisterMultiplayerRepair();
            unitMoveSubscription = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(OnUnitMove);
            deleteSubscription = UnitR3EventHooks.OnUnitDelete.Observable.Subscribe(OnUnitDeleted);
            stopSubscription = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(OnStopWaitingMoves);
            reason = null;
            return true;
        }

        private void OnMissionStart(MissionLifecycleNotification notification)
        {
            var context = notification.Context;
            // For a loaded map or save the raw native callback publishes the
            // matching state before managed readiness. Keep its active climbers.
            bool multiplayer = context.Mode.IsRealMultiplayer;
            bool admitted = !multiplayer || SlotlessLadderCandidate.MultiplayerAdmitted;
            bool accepting = admitted && enabled();
            var restored = Volatile.Read(ref current);
            if (restored?.Id == context.SessionId)
            {
                restored.AcceptingOrders = accepting;
                return;
            }
            if (!admitted || context.IsSave || context.StartKind == MissionStartKind.EditorLoaded ||
                (!multiplayer && !accepting))
            {
                Volatile.Write(ref current, null);
                if (multiplayer && admitted)
                    ReportMultiplayerFault("restore-missing", "The agreed ladder state was not restored.");
                return;
            }
            if (!hooks.Recheck())
            {
                Volatile.Write(ref current, null);
                if (multiplayer)
                    ReportMultiplayerFault("hook-integrity", "The agreed ladder hooks are unavailable.");
                return;
            }
            Volatile.Write(ref current, new Session(context.SessionId) { AcceptingOrders = accepting });
            RefreshTransitDemand(Volatile.Read(ref current));
            note($"CANDIDATE_ACTIVE mission={context.SessionId} multiplayer={multiplayer} accepting={accepting}");
        }

        private void OnMissionEnd(MissionLifecycleNotification notification)
        {
            var session = Volatile.Read(ref current);
            if (session != null && session.Id == notification.Context.SessionId)
            {
                session.AcceptingOrders = false;
                session.Ended = true;
            }
            var load = Volatile.Read(ref prepared);
            if (load?.Mission == notification.Context.SessionId)
                Interlocked.CompareExchange(ref prepared, null, load);
        }

        private void OnUnitDeleted(UnitDeleteEventArgs args)
        {
            var session = Volatile.Read(ref current);
            if (session == null || args.Phase != EventHookPhase.Post || args.UnitId > int.MaxValue)
                return;

            int unitId = (int)args.UnitId;
            bool live = UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit);
            if (session.Ladders.TryGetValue(unitId, out var ladder) && (!live || unit->r_GlobalId != ladder.GlobalId))
            {
                session.Ladders.TryRemove(unitId, out _);
                session.TeamOrLadderChanged = true;
            }
            if (session.Actors.TryGetValue(unitId, out var actor) && (!live || unit->r_GlobalId != actor.ActorGlobalId))
                Release(session, unitId, actor);
        }

        private void OnUnitMove(UnitMoveHereEventArgs args)
        {
            var session = Volatile.Read(ref current);
            if (session == null || args.Phase != EventHookPhase.Post ||
                !session.Actors.TryGetValue(args.UnitId, out var route) || route.Climbing ||
                !UnitAccess.TryGetById(args.UnitId, out GameUnit* actor, out _) ||
                actor->r_GlobalId != route.ActorGlobalId)
                return;
            if (!HasApproachTarget(actor, route))
            {
                if (!HasMatchingFinalMoveMarker(actor, route))
                    Release(session, args.UnitId, route);
                return;
            }

            // The final-original receipt only publishes private state. This native
            // transition runs afterward, when an empty approach cannot end on a tick.
            if (route.AwaitingImmediate && actor->r_CurrentPositionTileId == route.EntryTile &&
                actor->r_PathPlanStateBitFlags == 0 && actor->r_MovementSubstep == 8)
                hooks.EnterFromFinishedApproach(args.UnitId,
                    (IntPtr)GameUnitManagerAPI.Instance.GetUnitManager().Pointer);
            route.AwaitingImmediate = false;
        }

        internal bool TryPlace(int unitId, Action<int> placeWithoutPortal)
        {
            var session = Volatile.Read(ref current);
            if (session == null || !session.AcceptingOrders ||
                !UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                !LadderGeometry.TryReadPlacement(unitId, unit->r_GlobalId, out _))
                return false;

            var ladder = new SlotlessLadderRecord(unitId, unit->r_GlobalId, ++session.NextSerial);
            session.Ladders[unitId] = ladder;
            placeWithoutPortal(unitId);
            return true;
        }

        internal bool HasBorrowedPortals => Volatile.Read(ref current)?.HasBorrowedPortals == true;

        internal bool HasActiveLadders
        {
            get
            {
                var session = Volatile.Read(ref current);
                return session?.AcceptingOrders == true && !session.Ladders.IsEmpty;
            }
        }

        // Spearman ladder search 0x18E760 asks 0xE2C60(pathManager, own component, ladderman portal id) for each
        // installed hostile ladderman. A slotless ladderman has portal id 0; this answers the record Vanilla would
        // have allocated: active and enabled (see TryReadPortalRecord) and region A (foot) or B (crest) equal to
        // the component. 0xE2C60 compares no owner or team: the caller's unit list and the push 0x18CD10 decide that.
        // Every peer holds the same records (simulation state), so the answer is deterministic.
        internal bool IsDefendable(int laddermanId, int component)
        {
            var session = Volatile.Read(ref current);
            return session != null && !session.Ended && session.Ladders.TryGetValue(laddermanId, out var ladder) &&
                LadderGeometry.TryReadPortalRecord(ladder.Id, ladder.GlobalId, out var geometry) &&
                (geometry.FootComponent == component || geometry.CrestComponent == component);
        }

        internal bool HasAiSiegeConnection(int player, int source, int destination)
        {
            var session = Volatile.Read(ref current);
            if (session?.AcceptingOrders != true)
                return false;
            foreach (var entry in session.Ladders)
            {
                var ladder = entry.Value;
                if (LadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry) &&
                    geometry.ConnectsForPlayer(player, source, destination))
                    return true;
            }
            return false;
        }

        internal bool HasRallyAscent(int player, int foot)
        {
            var session = Volatile.Read(ref current);
            if (session?.AcceptingOrders != true) return false;
            foreach (var entry in session.Ladders)
            {
                var ladder = entry.Value;
                if (IsLiveLadderRecord(ladder) &&
                    LadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry) &&
                    geometry.FootComponent == foot &&
                    geometry.ConnectsForPlayer(player, foot, geometry.CrestComponent))
                    return true;
            }
            return false;
        }

        // One installed ladder as the route graph reads it (edge kind Ladder). Field nodes are built
        // from the coordinates; components only filter (both positive and different).
        internal readonly struct InstalledLadder
        {
            internal InstalledLadder(SlotlessLadderRecord record, in LadderGeometry geometry)
            {
                Id = record.Id; Participants = record.Participants; Owner = geometry.Owner;
                Foot = geometry.Foot; Crest = geometry.Crest;
                (FootX, FootY) = geometry.FootPosition; (CrestX, CrestY) = geometry.CrestPosition;
                FootComponent = geometry.FootComponent; CrestComponent = geometry.CrestComponent;
            }
            internal readonly int Id, Participants, Owner, Foot, Crest, FootX, FootY, CrestX, CrestY, FootComponent, CrestComponent;
        }

        // Every installed ladder of the active session. Simulation callers read simulation state;
        // the local UI reads the same records (concurrent dictionary) without writing anything.
        internal void CollectInstalled(List<InstalledLadder> output)
        {
            var session = Volatile.Read(ref current);
            if (session == null || !session.AcceptingOrders || session.Ladders.IsEmpty) return;
            foreach (var entry in session.Ladders)
                if (IsLiveLadderRecord(entry.Value) && LadderGeometry.TryReadInstalled(entry.Value.Id, entry.Value.GlobalId, out var geometry))
                    output.Add(new InstalledLadder(entry.Value, geometry));
        }

        // The approach for a Ladder edge the route graph chose: walk to the entry endpoint, climb to
        // the other one, then the landing replan continues to (targetX, targetY). The ladder must still
        // connect the two endpoint components for this player and unit class (the graph's own filter).
        // localUi: cursor witness and formation preview, which must not read the simulation-owned actor
        // table; a private climber is recognized by its native climb state instead. Writes nothing.
        internal bool TryCreateApproach(int unitId, int ladderId, int entryTile, int targetX, int targetY, bool localUi,
            out SlotlessLadderApproach route)
        {
            route = null;
            var session = Volatile.Read(ref current);
            if (session == null || !session.AcceptingOrders ||
                !GameTileManagerAPI.Instance.IsTileInsideMapBounds(targetX, targetY) ||
                !session.Ladders.TryGetValue(ladderId, out var ladder) || !IsLiveLadderRecord(ladder) ||
                !LadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry) ||
                (entryTile != geometry.Foot && entryTile != geometry.Crest) ||
                !UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) || !UnitAccess.IsReallyAlive(actor))
                return false;
            // A climbing actor gets no new approach, except its own landing replan (WEG-05 ladder -> ladder,
            // run 029: the second ladder was always refused here). 0x19AB10 commits the exit tile and calls
            // 196280(final target) while the actor is still registered as climbing; Confirm then releases
            // the finished climb (Release) and registers the next leg, TryTick's own Release only drops the
            // instance it still holds.
            if (localUi
                ? actor->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb && actor->r_SelectedConnectionRecordId == 0
                : session.Actors.TryGetValue(unitId, out var existing) &&
                  existing.Climbing && existing.ActorGlobalId == actor->r_GlobalId &&
                  !(actor->r_CurrentPositionTileId == existing.ExitTile && existing.TargetX == targetX && existing.TargetY == targetY))
                return false;
            int exitTile = entryTile == geometry.Foot ? geometry.Crest : geometry.Foot;
            var pathing = GamePathingManagerAPI.Instance;
            if (!geometry.TryGetLeg(actor->r_ControllableForPlayerId, actor->r_GlobalId, actor->r_UnitChimp, ReadComponent(pathing, entryTile),
                    ReadComponent(pathing, exitTile), out int entry, out int exit) || entry != entryTile || exit != exitTile)
                return false;
            (int x, int y) = geometry.GetEntryCoordinates(entry);
            route = new SlotlessLadderApproach
            {
                Ladder = ladder, ActorGlobalId = actor->r_GlobalId,
                EntryTile = entry, ExitTile = exit, EntryX = x, EntryY = y, TargetX = targetX, TargetY = targetY
            };
            return true;
        }

        // The native replan after a private climb: 0x19AB10 commits the exit tile as Current and calls
        // 196280(+0x744 final target) at 0x19B156 while the actor is still registered as climbing.
        internal bool IsLandingReplan(int unitId, int x, int y, out SlotlessLadderApproach approach)
        {
            approach = null;
            var session = Volatile.Read(ref current);
            return session != null && !session.Ended && session.AcceptingOrders &&
                session.Actors.TryGetValue(unitId, out approach) && approach.Climbing &&
                approach.TargetX == x && approach.TargetY == y &&
                UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) && UnitAccess.IsReallyAlive(actor) &&
                actor->r_GlobalId == approach.ActorGlobalId && actor->r_CurrentPositionTileId == approach.ExitTile;
        }

        // G18: the admitted leg toward the member's own slot. The slot must lie in the component of the
        // admitted target (the slots come from the target component's flood); the landing replan then
        // routes from the exit to the slot like to the clicked tile.
        internal static bool TryRetarget(SlotlessLadderApproach admitted, int x, int y, out SlotlessLadderApproach route)
        {
            route = null;
            var tiles = GameTileManagerAPI.Instance;
            if (admitted == null || !tiles.IsTileInsideMapBounds(x, y) ||
                !tiles.IsTileInsideMapBounds(admitted.TargetX, admitted.TargetY))
                return false;
            var pathing = GamePathingManagerAPI.Instance;
            int component = ReadComponent(pathing, tiles.GetTileId(x, y));
            if (component <= 0 || component != ReadComponent(pathing, tiles.GetTileId(admitted.TargetX, admitted.TargetY)))
                return false;
            route = admitted.WithTarget(x, y);
            return true;
        }

        public IUnitMoveInvocation TryBegin(UnitMoveContext context)
        {
            var session = Volatile.Read(ref current);
            if (session?.AcceptingOrders != true || session.Id != context.SessionId)
                return null;
            var (route, scopeCurrent) = getRoute(context);
            if (route == null || !UnitAccess.TryGetById(context.UnitId, out GameUnit* actor, out _) ||
                !UnitAccess.IsReallyAlive(actor) || actor->r_GlobalId != route.ActorGlobalId)
                return null;
            return new PendingMovement
            {
                Runtime = this, Session = session, UnitId = context.UnitId, Route = route, ScopeCurrent = scopeCurrent
            };
        }

        private void Confirm(Session session, int unitId, SlotlessLadderApproach route)
        {
            if (session != Volatile.Read(ref current) || !session.AcceptingOrders ||
                !UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) || !UnitAccess.IsReallyAlive(actor) ||
                actor->r_GlobalId != route.ActorGlobalId || !HasApproachTarget(actor, route))
                return;
            if (session.Actors.TryGetValue(unitId, out var previous))
                Release(session, unitId, previous);
            route.AwaitingImmediate = true;
            route.HasFinalMoveMarker = HasFinalMoveMarker(actor, route);
            session.Actors[unitId] = route;
            if (route.Ladder.WaitingParticipants == 0 && ReadParticipants(route.Ladder) < NativeReservationLimit)
            {
                route.Reserved = true;
                route.Ladder.Participants++;
            }
            else
            {
                route.WaitingNode = session.Waiting.AddLast(unitId);
                route.Ladder.WaitingParticipants++;
            }
            RefreshTransitDemand(session);
            Shared.DevDiag.Log(() => $"SLOTLESS_APPROACH actor={unitId}/{route.ActorGlobalId} ladder={route.Ladder.Id}/{route.Ladder.GlobalId} " +
                 $"entry={route.EntryX},{route.EntryY} target={route.TargetX},{route.TargetY}");
        }

        internal bool TryOfferCursor(int unitId, int targetTileId, int sourceComponent, int destinationComponent)
        {
            var session = Volatile.Read(ref current);
            if (session == null || !session.AcceptingOrders || sourceComponent <= 0 || destinationComponent <= 0 ||
                sourceComponent == destinationComponent ||
                !UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) || !UnitAccess.IsReallyAlive(actor))
                return false;

            var pathing = GamePathingManagerAPI.Instance;
            return ReadComponent(pathing, checked((int)actor->r_CurrentPositionTileId)) == sourceComponent &&
                ReadComponent(pathing, targetTileId) == destinationComponent &&
                TryFindLeg(session, actor, sourceComponent, destinationComponent, out _);
        }

        // G15 (user decision "ladder load like the game"): DF720's choice among the ladders of one
        // directional component pair, for a route-graph ladder edge: maximum axis distance from the
        // actor's current tile + 8 x (participants + the command's pending members), capacity 50, equal
        // score keeps the lower ladder id. pending: the earlier members of the same command in 119F90
        // order (null: live load only, e.g. the local UI). Reads only; the caller writes nothing either.
        internal bool TrySelectLadder(int unitId, int source, int target, Func<int, int> pending, out int ladderId, out int entryTile)
        {
            ladderId = entryTile = 0;
            var session = Volatile.Read(ref current);
            if (session == null || !session.AcceptingOrders ||
                !UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) || !UnitAccess.IsReallyAlive(actor) ||
                !TryFindLeg(session, actor, source, target, out var leg, pending))
                return false;
            ladderId = leg.Ladder.Id; entryTile = leg.EntryTile;
            return true;
        }

        private static bool TryFindLeg(Session session, GameUnit* actor, int source, int target,
            out (SlotlessLadderRecord Ladder, int EntryTile, int ExitTile, int EntryX, int EntryY) leg,
            Func<int, int> pending = null)
        {
            leg = default;
            const int NativeParticipantCost = 8;
            int bestScore = int.MaxValue;
            bool bestFull = true;
            foreach (var entryPair in session.Ladders)
            {
                var ladder = entryPair.Value;
                int participants = ReadParticipants(ladder) + ladder.WaitingParticipants + (pending?.Invoke(ladder.Id) ?? 0);
                if (!IsLiveLadderRecord(ladder) || !LadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry) ||
                    !geometry.TryGetLeg(actor->r_ControllableForPlayerId, actor->r_GlobalId, actor->r_UnitChimp,
                        source, target, out int entry, out int exit))
                    continue;

                (int x, int y) = geometry.GetEntryCoordinates(entry);
                int score = Math.Max(Math.Abs(actor->r_CurrentTilePositionX - x),
                    Math.Abs(actor->r_CurrentTilePositionY - y)) + NativeParticipantCost * participants;
                bool full = participants >= NativeReservationLimit;
                if (leg.Ladder != null && (full != bestFull ? full :
                    score > bestScore || (score == bestScore && ladder.Id >= leg.Ladder.Id)))
                    continue;
                bestScore = score;
                bestFull = full;
                leg = (ladder, entry, exit, x, y);
            }
            return leg.Ladder != null;
        }

        internal bool IsClimbing(int unitId, GameUnit* actor, int exitTile = -1)
        {
            var session = Volatile.Read(ref current);
            return session != null && !session.Ended && session.Actors.TryGetValue(unitId, out var approach) &&
                approach.Climbing && (exitTile < 0 || (approach.Reserved && approach.ExitTile == exitTile)) &&
                actor->r_GlobalId == approach.ActorGlobalId &&
                actor->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb &&
                actor->r_SelectedConnectionRecordId == 0 &&
                actor->r_SelectedConnectionRecordGlobalId == approach.Ladder.Serial;
        }

        internal bool IsPendingBuildingAttackEntry(IntPtr manager, int unitId)
        {
            var session = Volatile.Read(ref current);
            if (session == null || session.Ended || !session.Actors.TryGetValue(unitId, out var approach) ||
                approach.Climbing || manager != (IntPtr)GameUnitManagerAPI.Instance.GetUnitManager().Pointer ||
                !UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) ||
                actor->r_GlobalId != approach.ActorGlobalId || !UnitAccess.IsReallyAlive(actor) ||
                actor->r_CurrentPositionTileId != approach.EntryTile || !HasApproachTarget(actor, approach) ||
                actor->r_AttackMoveToTargetTileX != approach.TargetX || actor->r_AttackMoveToTargetTileY != approach.TargetY ||
                !TryReadLadder(session, approach, out var geometry))
                return false;

            var pathing = GamePathingManagerAPI.Instance;
            int source = ReadComponent(pathing, approach.EntryTile);
            int destination = ReadComponent(pathing, approach.ExitTile);
            return geometry.TryGetLeg(actor->r_ControllableForPlayerId, actor->r_GlobalId, actor->r_UnitChimp, source, destination,
                out int entry, out int exit) && entry == approach.EntryTile && exit == approach.ExitTile;
        }

        internal bool TryEnter(IntPtr manager, int unitId, NativeLadderHooks.EnterDelegate enter)
        {
            var session = Volatile.Read(ref current);
            if (session == null || session.Ended || !session.Actors.TryGetValue(unitId, out var approach) ||
                approach.Climbing || !approach.Reserved)
                return false;

            if (!UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) ||
                actor->r_GlobalId != approach.ActorGlobalId || !UnitAccess.IsReallyAlive(actor))
            {
                Release(session, unitId, approach);
                return false;
            }

            // The native route can finish on a neighbouring tile after separating stacked units.
            // A gate route may also still be completing. Keep the final order for the tick-bound retry.
            if (actor->r_SelectedConnectionRecordId != 0 || actor->r_CurrentPositionTileId != approach.EntryTile)
                return false;

            if (!HasApproachTarget(actor, approach) || !TryReadLadder(session, approach, out var geometry))
            {
                if (!HasMatchingFinalMoveMarker(actor, approach)) Release(session, unitId, approach);
                else session.TeamOrLadderChanged = true;
                return false;
            }

            // The leg is the ladder edge itself (entry -> exit); the target may lie further on (route
            // graph: the landing replan continues from the exit, whatever obstacle follows).
            int destination = ReadComponent(GamePathingManagerAPI.Instance, approach.ExitTile);
            int source = ReadComponent(GamePathingManagerAPI.Instance, approach.EntryTile);
            if (!geometry.TryGetLeg(actor->r_ControllableForPlayerId, actor->r_GlobalId, actor->r_UnitChimp, source, destination,
                    out int entry, out int exit) || entry != approach.EntryTile || exit != approach.ExitTile)
            {
                session.TeamOrLadderChanged = true;
                return false;
            }

            if (approach.Ladder.NativePortalId != 0)
                return TryEnterBorrowedPortal(session, manager, unitId, actor, approach, geometry, enter);

            var record = geometry.CreateClimbRecord(approach.Ladder.Id, approach.Ladder.GlobalId, approach.Ladder.Serial);
            uint previousSerial = actor->r_SelectedConnectionRecordGlobalId;
            ushort previousDirection = actor->N000000A6;
            ushort previousTargetX = actor->r_TargetTilePositionX2;
            ushort previousTargetY = actor->r_TargetTilePositionY2;
            actor->r_SelectedConnectionRecordGlobalId = approach.Ladder.Serial;
            actor->N000000A6 = (ushort)(entry == geometry.Crest ? 1 : 0); // native side at Unit+0x298
            actor->r_TargetTilePositionX2 = (ushort)approach.TargetX;
            actor->r_TargetTilePositionY2 = (ushort)approach.TargetY;
            if (enter(manager, unitId, ref record) != 0)
            {
                approach.Climbing = true;
                return true;
            }

            actor->r_SelectedConnectionRecordGlobalId = previousSerial;
            actor->N000000A6 = previousDirection;
            actor->r_TargetTilePositionX2 = previousTargetX;
            actor->r_TargetTilePositionY2 = previousTargetY;
            Release(session, unitId, approach);
            return false;
        }

        internal bool TryTick(IntPtr manager, int unitId, NativeLadderHooks.TickDelegate tick)
        {
            var session = Volatile.Read(ref current);
            if (session == null || !session.Actors.TryGetValue(unitId, out var approach) || !approach.Climbing)
                return false;
            if (!UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) || actor->r_GlobalId != approach.ActorGlobalId ||
                actor->r_InterestingTodo1 != (ushort)PathConnectionClass.LadderClimb || actor->r_SelectedConnectionRecordId != 0)
            {
                Release(session, unitId, approach);
                return false;
            }

            PathConnectionRecord record = default;
            if (TryReadLadder(session, approach, out var geometry) &&
                ((geometry.Foot == approach.EntryTile && geometry.Crest == approach.ExitTile) ||
                 (geometry.Crest == approach.EntryTile && geometry.Foot == approach.ExitTile)))
                record = geometry.CreateClimbRecord(approach.Ladder.Id, approach.Ladder.GlobalId, approach.Ladder.Serial);
            // An inactive private record is the native removal case for a climber already in flight.
            tick(manager, unitId, ref record);
            if (!UnitAccess.TryGetById(unitId, out actor, out _) || actor->r_GlobalId != approach.ActorGlobalId ||
                actor->r_InterestingTodo1 != (ushort)PathConnectionClass.LadderClimb)
                Release(session, unitId, approach);
            return true;
        }

        // 0x188340 (idle test of 1178D0 and others): idle <=> path flags 0 and (portal id 0, or the current
        // tile equals the request +0x744/+0x746). A native ladder keeps its portal id and the FINAL target in
        // +0x744 at the entry and during the climb, so such a unit is not idle. A private actor has portal id 0;
        // without this answer native saw it idle at its entry and while climbing, and a patrol advanced its
        // leg (Serie 14 patrol). Same comparison as the native portal branch, against the final target: the
        // stored approach target before the climb (+0x744 still holds the entry), +0x744 itself once TryEnter
        // wrote the target. Reached only with path flags 0 (0x18834A) and portal id 0 (completion stub).
        internal bool IsPendingPrivateTransit(IntPtr manager, int unitId)
        {
            var session = Volatile.Read(ref current);
            if (session == null || session.Ended || !session.Actors.TryGetValue(unitId, out var approach) ||
                manager != (IntPtr)GameUnitManagerAPI.Instance.GetUnitManager().Pointer ||
                !UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) || !UnitAccess.IsReallyAlive(actor) ||
                actor->r_GlobalId != approach.ActorGlobalId)
                return false;
            if (approach.Climbing)
                return actor->r_CurrentTilePositionX != actor->r_TargetTilePositionX2 ||
                    actor->r_CurrentTilePositionY != actor->r_TargetTilePositionY2;
            // State 0x67 installs the ladder wherever the unit is idle, also on a tile beside the entry where the
            // native route may end; RetryIdleReservations brings it to the entry from there.
            if (IsPlacingLadderAt(actor, approach.TargetX, approach.TargetY))
                return actor->r_CurrentTilePositionX != approach.TargetX || actor->r_CurrentTilePositionY != approach.TargetY;
            return actor->r_CurrentPositionTileId == approach.EntryTile && HasApproachTarget(actor, approach) &&
                (actor->r_CurrentTilePositionX != approach.TargetX || actor->r_CurrentTilePositionY != approach.TargetY);
        }

        // The completion stub enters managed code only while a private actor may exist (native demand byte).
        private void RefreshTransitDemand(Session session) => hooks?.SetTransitDemand(session != null && session.Actors.Count != 0);
        private static bool HasFinalMoveMarker(GameUnit* actor, SlotlessLadderApproach approach) =>
            (actor->r_AttackMoveToTargetTileX == approach.TargetX && actor->r_AttackMoveToTargetTileY == approach.TargetY) ||
            IsPlacingLadderAt(actor, approach.TargetX, approach.TargetY);
        // A ladder order sets no move marker. 0x11E960 case 0x18 keeps the ladder's place at +0x934/+0x936 and state 0x67,
        // both before it calls 0x196280.
        private static bool IsPlacingLadderAt(GameUnit* actor, int x, int y) =>
            TryGetLadderPlace(actor, out int placeX, out int placeY) && placeX == x && placeY == y;
        internal static bool TryGetLadderPlace(GameUnit* actor, out int x, out int y)
        {
            x = (&actor->r_AIState)[LadderPlaceFromState];
            y = (&actor->r_AIState)[LadderPlaceFromState + 1];
            return actor->r_AIState == WalkingToLadderPlace;
        }
        internal static bool TryGetStandingLadder(GameUnit* ladderman, out int x, out int y)
        {
            x = ladderman->r_CurrentTilePositionX;
            y = ladderman->r_CurrentTilePositionY;
            return ladderman->r_AIState == StandingWithLadder;
        }
        // The place of a ladderman who climbs on his way there, too: 0x1988F0 keeps the state from before the climb.
        internal static bool TryGetOrderedLadderPlace(GameUnit* ladderman, out int x, out int y) =>
            TryGetLadderPlace(ladderman, out x, out y) || (ladderman->r_AIState == ClimbingState &&
                (&ladderman->r_AIState)[StateAfterClimbFromState] == WalkingToLadderPlace);
        // 0x19AB10 restores this state at the landing.
        internal static void SetStateAfterClimb(GameUnit* actor, ushort state) => (&actor->r_AIState)[StateAfterClimbFromState] = state;

        // A new order during a private climb: the landing replan continues to the new target.
        internal void RetargetClimb(int unitId, GameUnit* actor, int x, int y)
        {
            var session = Volatile.Read(ref current);
            if (session == null || session.Ended || !session.Actors.TryGetValue(unitId, out var approach) || !approach.Climbing ||
                approach.ActorGlobalId != actor->r_GlobalId) return;
            approach.GroupSlots = null;
            approach.TargetX = x;
            approach.TargetY = y;
        }
        // The record offsets count from the unit manager, so the place is addressed from the state at +0x918.
        internal const int ClimbingState = 0x68, TopplingState = 0x6C, WalkingToLadderPlace = 0x67;
        private const int StandingWithLadder = 3, LadderPlaceFromState = (0x934 - 0x918) / sizeof(ushort),
            StateAfterClimbFromState = (0x9CE - 0x918) / sizeof(ushort);
        private static bool HasMatchingFinalMoveMarker(GameUnit* actor, SlotlessLadderApproach approach) =>
            approach.HasFinalMoveMarker && HasFinalMoveMarker(actor, approach);
        private static bool StillFollowsApproach(GameUnit* actor, SlotlessLadderApproach approach) =>
            HasApproachTarget(actor, approach) || HasMatchingFinalMoveMarker(actor, approach);

        private static bool HasApproachTarget(GameUnit* actor, SlotlessLadderApproach approach) =>
            actor->r_TargetTilePositionX2 == approach.EntryX && actor->r_TargetTilePositionY2 == approach.EntryY;

        private static bool TryReadLadder(Session session, SlotlessLadderApproach approach, out LadderGeometry geometry)
        {
            geometry = default;
            return session.Ladders.TryGetValue(approach.Ladder.Id, out var registered) &&
                ReferenceEquals(registered, approach.Ladder) && IsLiveLadderRecord(registered) &&
                LadderGeometry.TryReadInstalled(registered.Id, registered.GlobalId, out geometry);
        }

        private static int ReadComponent(GamePathingManagerAPI pathing, int tile)
        {
            var components = pathing.GetPathComponentGrid();
            return (uint)tile < (uint)components.Length ? (short)components[tile] : 0;
        }

        private void Release(Session session, int actorId, SlotlessLadderApproach approach)
        {
            if (!session.Actors.TryGetValue(actorId, out var registered) || !ReferenceEquals(registered, approach))
                return;
            session.Actors.Remove(actorId);
            if (approach.Reserved)
            {
                approach.Ladder.Participants--;
                session.CapacityChanged = true;
            }
            else
            {
                session.Waiting.Remove(approach.WaitingNode);
                approach.Ladder.WaitingParticipants--;
            }
            if (session.Actors.Count == 0) RefreshTransitDemand(session);
        }
    }
}
