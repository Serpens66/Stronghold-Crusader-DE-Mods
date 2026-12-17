using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class SlotlessLadderRuntime
    {
        private const int WaitingCheckInterval = 16;
        private const int WaitingReplansPerTick = 16;
        private readonly List<int> stoppedLadderApproaches = new List<int>();
        private readonly List<int> invalidLadderApproaches = new List<int>();
        private readonly List<int> idleLadderApproaches = new List<int>();

        private void OnStopWaitingMoves(TribeIssueOrderWithTargetEventArgs args)
        {
            var session = Volatile.Read(ref current);
            if (session?.AcceptingOrders != true || args.Phase != EventHookPhase.Post ||
                args.AICommand != TribeAICommand.UnitStop || session.Actors.Count == 0)
                return;
            stoppedLadderApproaches.Clear();
            foreach (var pair in session.Actors)
                if (!pair.Value.Climbing && UnitAccess.TryGetById(pair.Key, out GameUnit* actor, out _) &&
                    actor->r_GlobalId == pair.Value.ActorGlobalId && actor->r_TribeId == args.TribeId)
                    stoppedLadderApproaches.Add(pair.Key);
            foreach (int id in stoppedLadderApproaches)
                Release(session, id, session.Actors[id]);
        }

        private void AdvanceWaitingMoves(int tick)
        {
            var session = Volatile.Read(ref current);
            if (session?.AcceptingOrders != true || session.Ended || session.Actors.Count == 0)
                return;
            bool auditGeometry = tick % WaitingCheckInterval == 0 || session.TeamOrLadderChanged;
            if (!session.CapacityChanged && !auditGeometry)
                return;
            session.CapacityChanged = false;
            session.TeamOrLadderChanged = false;
            int replans = auditGeometry ? ReplanInvalidReservations(session) : 0;
            if (auditGeometry) RetryIdleReservations(session, WaitingReplansPerTick - replans);
            for (var node = session.Waiting.First; node != null;)
            {
                var next = node.Next;
                int id = node.Value;
                var route = session.Actors[id];
                if (!auditGeometry && ReadParticipants(route.Ladder) >= NativeReservationLimit)
                {
                    node = next;
                    continue;
                }
                if (!UnitAccess.TryGetById(id, out GameUnit* actor, out _) || !UnitAccess.IsReallyAlive(actor) ||
                    actor->r_GlobalId != route.ActorGlobalId || !StillFollowsApproach(actor, route))
                    Release(session, id, route);
                else if (!TryReadLadder(session, route, out var geometry) ||
                    !geometry.TryGetLeg(actor->r_ControllableForPlayerId, APIShared.Pathfinding.UnitPathTraits.GetEffectivePathfindingType(actor->r_GlobalId, actor->r_UnitChimp),
                        ReadComponent(GamePathingManagerAPI.Instance, route.EntryTile),
                        ReadComponent(GamePathingManagerAPI.Instance, route.ExitTile), out int entry, out int exit) ||
                    entry != route.EntryTile || exit != route.ExitTile)
                {
                    if (replans == WaitingReplansPerTick)
                    {
                        session.CapacityChanged = true;
                        break;
                    }
                    replans++;
                    ReplanLadderApproach(session, id, route);
                }
                else if (ReadParticipants(route.Ladder) < NativeReservationLimit)
                {
                    session.Waiting.Remove(node);
                    route.WaitingNode = null;
                    route.Ladder.WaitingParticipants--;
                    route.Reserved = true;
                    route.Ladder.Participants++;
                    if (actor->r_CurrentPositionTileId == route.EntryTile &&
                        actor->r_PathPlanStateBitFlags == 0 && actor->r_MovementSubstep == 8)
                        hooks.EnterFromFinishedApproach(id, (IntPtr)GameUnitManagerAPI.Instance.GetUnitManager().Pointer);
                }

                // Replanning or entering may synchronously start another approach.
                node = next;
            }
        }

        private void RetryIdleReservations(Session session, int budget)
        {
            if (budget <= 0) return;
            idleLadderApproaches.Clear();
            foreach (var pair in session.Actors)
            {
                var route = pair.Value;
                if (!route.Reserved || route.Climbing || !route.HasFinalMoveMarker ||
                    !UnitAccess.TryGetById(pair.Key, out GameUnit* actor, out _) ||
                    actor->r_GlobalId != route.ActorGlobalId || !HasMatchingFinalMoveMarker(actor, route) ||
                    (actor->r_SelectedConnectionRecordId != 0 && actor->r_SelectedConnectionRecordId != GateRouteWithoutPortal) ||
                    actor->r_PathPlanStateBitFlags != 0 || actor->r_MovementSubstep != 8)
                    continue;
                idleLadderApproaches.Add(pair.Key);
                if (idleLadderApproaches.Count == budget) break;
            }
            foreach (int id in idleLadderApproaches)
            {
                if (!session.Actors.TryGetValue(id, out var route) || route.Climbing ||
                    !UnitAccess.TryGetById(id, out GameUnit* actor, out _))
                    continue;
                ushort portal = actor->r_SelectedConnectionRecordId;
                if (portal != 0 && portal != GateRouteWithoutPortal) continue;
                // Finish a settled gate-only approach through the same replan as native 1855A0.
                // Only enter the private ladder after that call has cleared the sentinel.
                if (portal == GateRouteWithoutPortal || actor->r_CurrentPositionTileId != route.EntryTile || !HasApproachTarget(actor, route))
                {
                    if (APIShared.UnitAccess.TryGetById(id, out _, out _))
                        GameUnitManagerAPI.Instance.MoveToTile(id, route.EntryX, route.EntryY);
                }
                else
                    hooks.EnterFromFinishedApproach(id, (IntPtr)GameUnitManagerAPI.Instance.GetUnitManager().Pointer);
            }
        }

        private int ReplanInvalidReservations(Session session)
        {
            invalidLadderApproaches.Clear();
            foreach (var pair in session.Actors)
            {
                var route = pair.Value;
                if (!route.Reserved || route.Climbing || HasLiveLadderLeg(session, pair.Key, route))
                    continue;
                if (invalidLadderApproaches.Count == WaitingReplansPerTick)
                {
                    session.TeamOrLadderChanged = true;
                    break;
                }
                invalidLadderApproaches.Add(pair.Key);
            }
            foreach (int id in invalidLadderApproaches)
                if (session.Actors.TryGetValue(id, out var route) && route.Reserved && !route.Climbing)
                    ReplanLadderApproach(session, id, route);
            return invalidLadderApproaches.Count;
        }

        private static bool HasLiveLadderLeg(Session session, int id, SlotlessLadderApproach route)
        {
            var pathing = GamePathingManagerAPI.Instance;
            return UnitAccess.TryGetById(id, out GameUnit* actor, out _) &&
                UnitAccess.IsReallyAlive(actor) && actor->r_GlobalId == route.ActorGlobalId && StillFollowsApproach(actor, route) &&
                TryReadLadder(session, route, out var geometry) &&
                geometry.TryGetLeg(actor->r_ControllableForPlayerId, APIShared.Pathfinding.UnitPathTraits.GetEffectivePathfindingType(actor->r_GlobalId, actor->r_UnitChimp),
                    ReadComponent(pathing, route.EntryTile), ReadComponent(pathing, route.ExitTile), out int entry, out int exit) &&
                entry == route.EntryTile && exit == route.ExitTile;
        }

        private void ReplanLadderApproach(Session session, int id, SlotlessLadderApproach route)
        {
            Release(session, id, route);
            if (!UnitAccess.TryGetById(id, out GameUnit* actor, out _) || !UnitAccess.IsReallyAlive(actor) ||
                actor->r_GlobalId != route.ActorGlobalId || !StillFollowsApproach(actor, route))
                return;
            if (APIShared.UnitAccess.TryGetById(id, out _, out _))
                GameUnitManagerAPI.Instance.MoveToTile(id, route.TargetX, route.TargetY);
            else return;
            if (session.Actors.TryGetValue(id, out var next) && next.ActorGlobalId == route.ActorGlobalId &&
                next.TargetX == route.TargetX && next.TargetY == route.TargetY)
                next.GroupSlots = route.GroupSlots;
        }
    }
}
