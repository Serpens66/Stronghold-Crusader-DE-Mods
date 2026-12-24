using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Pathfinding;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal sealed unsafe class SlotlessLadderRuntime
    {
        private readonly Action<string> note;
        private readonly Action<string> error;
        private NativeLadderHooks hooks;
        private IDisposable moveSubscription;
        private IDisposable unitMoveSubscription;
        private IDisposable deleteSubscription;
        private Session current;
        private volatile bool expectCandidate;

        private sealed class Session
        {
            internal readonly long Id;
            // The input dispatcher also reads ladders without taking the simulation monitor.
            internal readonly ConcurrentDictionary<int, Ladder> Ladders = new ConcurrentDictionary<int, Ladder>();
            internal readonly Dictionary<int, Approach> Actors = new Dictionary<int, Approach>();
            internal uint NextSerial;
            internal volatile bool AcceptingOrders = true;

            internal Session(long id) => Id = id;
        }

        private sealed class Ladder
        {
            internal readonly int Id;
            internal readonly uint GlobalId;
            internal readonly uint Serial;
            internal volatile int Participants;

            internal Ladder(int id, uint globalId, uint serial)
            {
                Id = id;
                GlobalId = globalId;
                Serial = serial;
            }
        }

        private sealed class Approach
        {
            internal Ladder Ladder;
            internal int TribeId;
            internal uint ActorGlobalId;
            internal int EntryTile;
            internal int ExitTile;
            internal int EntryX, EntryY, TargetX, TargetY;
            internal bool Confirmed;
            internal bool Climbing;
        }

        internal SlotlessLadderRuntime(Action<string> note, Action<string> error)
        {
            this.note = note;
            this.error = error;
        }

        internal void EnableForNextMission() => expectCandidate = true;

        internal bool Activate(ModApiClient api, NativeLadderHooks nativeHooks, out string reason)
        {
            hooks = nativeHooks;
            moveSubscription = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(OnMove);
            unitMoveSubscription = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(OnUnitMove);
            deleteSubscription = UnitR3EventHooks.OnUnitDelete.Observable.Subscribe(OnUnitDeleted);
            if (!api.TryGetMissionLifecycle(out var missions, out var diagnostic) ||
                !missions.TryRegisterObserver("ladder-candidate", OnMissionStart, OnMissionEnd, null, out diagnostic))
            {
                reason = diagnostic.Reason;
                return false;
            }

            reason = null;
            return true;
        }

        private void OnMissionStart(MissionLifecycleNotification notification)
        {
            var context = notification.Context;
            // This test candidate has no external-record save format or peer negotiation yet.
            if (!expectCandidate || context.IsSave || context.Mode.IsRealMultiplayer || !hooks.Recheck())
            {
                Volatile.Write(ref current, null);
                return;
            }
            Volatile.Write(ref current, new Session(context.SessionId));
            note($"CANDIDATE_ACTIVE mission={context.SessionId}");
        }

        private void OnMissionEnd(MissionLifecycleNotification notification)
        {
            var session = Volatile.Read(ref current);
            if (session != null && session.Id == notification.Context.SessionId)
                session.AcceptingOrders = false;
        }

        private void OnUnitDeleted(UnitDeleteEventArgs args)
        {
            var session = Volatile.Read(ref current);
            if (session == null || args.Phase != EventHookPhase.Post || args.UnitId > int.MaxValue)
                return;

            int unitId = (int)args.UnitId;
            bool live = UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit);
            if (session.Ladders.TryGetValue(unitId, out var ladder) && (!live || unit->r_GlobalId != ladder.GlobalId))
                session.Ladders.TryRemove(unitId, out _);
            if (session.Actors.TryGetValue(unitId, out var actor) && (!live || unit->r_GlobalId != actor.ActorGlobalId))
                Release(session, unitId, actor);
        }

        private void OnUnitMove(UnitMoveHereEventArgs args)
        {
            var session = Volatile.Read(ref current);
            if (session != null && args.Phase == EventHookPhase.Post && args.ReturnValue == 1 &&
                session.Actors.TryGetValue(args.UnitId, out var approach) && approach.Confirmed &&
                !approach.Climbing && (args.TileX != approach.EntryX || args.TileY != approach.EntryY))
                Release(session, args.UnitId, approach);
        }

        internal bool TryPlace(int unitId, Action<int> placeWithoutPortal)
        {
            var session = Volatile.Read(ref current);
            if (session == null || !session.AcceptingOrders ||
                !UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                !SlotlessLadderGeometry.TryReadPlacement(unitId, unit->r_GlobalId, out _))
                return false;

            var ladder = new Ladder(unitId, unit->r_GlobalId, ++session.NextSerial);
            session.Ladders[unitId] = ladder;
            placeWithoutPortal(unitId);
            return true;
        }

        private void OnMove(TribeIssueOrderMoveHereEventArgs args)
        {
            var session = Volatile.Read(ref current);
            if (session == null || !session.AcceptingOrders || session.Ladders.Count == 0)
                return;

            try
            {
                if (!GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) ||
                    tribe == null || tribe->r_LeaderUnitId == 0 ||
                    !UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* actor, out _))
                    return;

                int actorId = tribe->r_LeaderUnitId;
                session.Actors.TryGetValue(actorId, out var existing);
                if (args.Phase == EventHookPhase.Post)
                {
                    if (existing == null || existing.Confirmed || existing.ActorGlobalId != actor->r_GlobalId ||
                        existing.TribeId != args.TribeId || existing.TargetX != args.TileX || existing.TargetY != args.TileY)
                        return;
                    if (args.ReturnValue == 1 && HasApproachTarget(actor, existing))
                    {
                        existing.Confirmed = true;
                        existing.Ladder.Participants++;
                        note($"APPROACH actor={actorId}/{actor->r_GlobalId} ladder={existing.Ladder.Id}/{existing.Ladder.GlobalId} " +
                             $"entry={existing.EntryX},{existing.EntryY} target={existing.TargetX},{existing.TargetY}");
                        // 196280 returns success with an empty plan when the actor already
                        // stands at its requested tile. No later native route-end hook fires.
                        if (actor->r_CurrentPositionTileId == existing.EntryTile &&
                            actor->r_PathPlanStateBitFlags == 0 && actor->r_MovementSubstep == 8)
                            hooks.EnterFromFinishedApproach(actorId,
                                (IntPtr)GameUnitManagerAPI.Instance.GetUnitManager().Pointer);
                    }
                    else
                        Release(session, actorId, existing);
                    return;
                }

                if (args.Phase != EventHookPhase.Pre)
                    return;
                if (existing != null)
                {
                    if (existing.Climbing && existing.ActorGlobalId == actor->r_GlobalId)
                        return;
                    Release(session, actorId, existing);
                }

                // The first acceptance scenario uses one recipient. Group formations and
                // per-member fallback require a per-unit admission at the native dispatcher.
                if (args.SkipOriginalFunction || !args.IsNewOrder || args.IsPatrolPath != 0 ||
                    tribe->r_UnitsInGroup != 1 || !UnitAccess.IsReallyAlive(actor) ||
                    !TrySelectApproach(session, actor, args, out var approach))
                    return;

                session.Actors[actorId] = approach;
                args.TileX = approach.EntryX;
                args.TileY = approach.EntryY;
            }
            catch (Exception exception)
            {
                error($"group route integration failed: {exception}");
            }
        }

        private static bool TrySelectApproach(Session session, GameUnit* actor, TribeIssueOrderMoveHereEventArgs args,
            out Approach approach)
        {
            approach = null;
            var tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(args.TileX, args.TileY))
                return false;

            var pathing = GamePathingManagerAPI.Instance;
            int currentTile = checked((int)actor->r_CurrentPositionTileId);
            int source = ReadComponent(pathing, currentTile);
            int target = ReadComponent(pathing, tiles.GetTileId(args.TileX, args.TileY));
            if (source <= 0 || target <= 0 || source == target)
                return false;

            if (!TryFindLeg(session, actor, source, target, out var leg) ||
                HasGroundRoute(pathing, actor->r_ControllableForPlayerId, source, target))
                return false;

            approach = new Approach
            {
                Ladder = leg.Ladder,
                ActorGlobalId = actor->r_GlobalId,
                EntryTile = leg.EntryTile,
                ExitTile = leg.ExitTile,
                EntryX = leg.EntryX,
                EntryY = leg.EntryY,
                TribeId = args.TribeId,
                TargetX = args.TileX,
                TargetY = args.TileY
            };
            return true;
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

        private static bool TryFindLeg(Session session, GameUnit* actor, int source, int target,
            out (Ladder Ladder, int EntryTile, int ExitTile, int EntryX, int EntryY) leg)
        {
            leg = default;
            const int NativeSelectionCeiling = 1000;
            const int NativeReservationLimit = 50;
            const int NativeParticipantCost = 8;
            int bestScore = NativeSelectionCeiling;
            foreach (var entryPair in session.Ladders)
            {
                var ladder = entryPair.Value;
                int participants = ladder.Participants;
                if (participants >= NativeReservationLimit ||
                    !SlotlessLadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry) ||
                    !geometry.TryGetLeg(actor->r_ControllableForPlayerId, actor->r_UnitChimp,
                        source, target, out int entry, out int exit))
                    continue;

                (int x, int y) = geometry.GetEntryCoordinates(entry);
                int score = Math.Max(Math.Abs(actor->r_CurrentTilePositionX - x),
                    Math.Abs(actor->r_CurrentTilePositionY - y)) + NativeParticipantCost * participants;
                if (score > bestScore || (score == bestScore && (leg.Ladder == null || ladder.Id >= leg.Ladder.Id)))
                    continue;
                bestScore = score;
                leg = (ladder, entry, exit, x, y);
            }
            return leg.Ladder != null;
        }

        internal bool TryEnter(IntPtr manager, int unitId, NativeLadderHooks.EnterDelegate enter)
        {
            var session = Volatile.Read(ref current);
            if (session == null || !session.AcceptingOrders || !session.Actors.TryGetValue(unitId, out var approach) ||
                !approach.Confirmed || approach.Climbing)
                return false;

            if (!UnitAccess.TryGetById(unitId, out GameUnit* actor, out _) ||
                actor->r_GlobalId != approach.ActorGlobalId || !UnitAccess.IsReallyAlive(actor) ||
                actor->r_SelectedConnectionRecordId != 0 || actor->r_CurrentPositionTileId != approach.EntryTile ||
                !HasApproachTarget(actor, approach) || !TryReadLadder(session, approach, out var geometry))
            {
                Release(session, unitId, approach);
                return false;
            }

            int destination = ReadComponent(GamePathingManagerAPI.Instance,
                GameTileManagerAPI.Instance.GetTileId(approach.TargetX, approach.TargetY));
            int source = ReadComponent(GamePathingManagerAPI.Instance, approach.EntryTile);
            if (!geometry.TryGetLeg(actor->r_ControllableForPlayerId, actor->r_UnitChimp, source, destination,
                    out int entry, out int exit) || entry != approach.EntryTile || exit != approach.ExitTile)
            {
                Release(session, unitId, approach);
                return false;
            }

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

        private static bool HasApproachTarget(GameUnit* actor, Approach approach) =>
            actor->r_TargetTilePositionX2 == approach.EntryX && actor->r_TargetTilePositionY2 == approach.EntryY;

        private static bool TryReadLadder(Session session, Approach approach, out SlotlessLadderGeometry geometry)
        {
            geometry = default;
            return session.Ladders.TryGetValue(approach.Ladder.Id, out var registered) &&
                ReferenceEquals(registered, approach.Ladder) &&
                SlotlessLadderGeometry.TryReadInstalled(registered.Id, registered.GlobalId, out geometry);
        }

        private static int ReadComponent(GamePathingManagerAPI pathing, int tile)
        {
            var components = pathing.GetPathComponentGrid();
            return (uint)tile < (uint)components.Length ? (short)components[tile] : 0;
        }

        private static bool HasGroundRoute(GamePathingManagerAPI pathing, int player, int source, int target)
        {
            // E2610 changes only these three non-stack words (MANUAL_GROUP_REGION_RECOVERY).
            // This call is advisory. Preserve the native context of the real order.
            byte* context = (byte*)pathing.GetPathfindingContextView().Address;
            int* fallback = (int*)(context + 0x98);
            int* state = (int*)(context + 0xC0);
            int* counter = (int*)(context + 0xC4);
            int savedFallback = *fallback, savedState = *state, savedCounter = *counter;
            try
            {
                return PclReachabilityBroker.CallOriginal((IntPtr)context, player, source, target,
                    (int)PathConnectionQueryMode.ExcludeLadderClimb) != 0;
            }
            finally
            {
                *fallback = savedFallback;
                *state = savedState;
                *counter = savedCounter;
            }
        }

        private static void Release(Session session, int actorId, Approach approach)
        {
            if (!session.Actors.TryGetValue(actorId, out var registered) || !ReferenceEquals(registered, approach))
                return;
            session.Actors.Remove(actorId);
            if (approach.Confirmed)
                approach.Ladder.Participants--;
        }
    }
}
