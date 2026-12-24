using System;
using System.Collections.Generic;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace RandomEvents
{
    internal sealed class ArcherEventMarch
    {
        private readonly int player;
        private readonly GameTribeManagerAPI tribes = GameTribeManagerAPI.Instance;
        private readonly Dictionary<int, uint> createdTribes = new Dictionary<int, uint>();
        private readonly List<FailedOrder> failedOrders = new List<FailedOrder>(2);

        internal ArcherEventMarch(int player)
        {
            this.player = player;
        }

        internal void Observe(Action dispatch)
        {
            using (TribeR3EventHooks.OnTribeCreate.Observable.Subscribe(RecordCreation))
            using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(RecordOrder))
                dispatch();
        }

        private unsafe void RecordCreation(TribeCreateEventArgs args)
        {
            if (args.Phase != EventHookPhase.Post || args.PlayerIdOwner != player ||
                args.ReturnValue <= 0 || args.ReturnValue > int.MaxValue)
                return;
            int id = (int)args.ReturnValue;
            if (tribes.TryGetTribeById(id, out GameTribe* tribe) && tribe != null &&
                tribe->r_PlayerIdOwner == player && tribe->r_GlobalId != 0)
                createdTribes[id] = tribe->r_GlobalId;
        }

        private void RecordOrder(TribeIssueOrderMoveHereEventArgs args)
        {
            if (args.Phase != EventHookPhase.Post || !createdTribes.TryGetValue(args.TribeId, out uint globalId))
                return;
            failedOrders.RemoveAll(order => order.TribeId == args.TribeId);
            if (args.ReturnValue == 0)
                failedOrders.Add(new FailedOrder(args.TribeId, globalId, args.IsPatrolPath != 0, args.IsNewOrder, args.MoveType));
        }

        internal unsafe void RetryFailedOrders()
        {
            var members = new List<int>();
            foreach (FailedOrder order in failedOrders)
            {
                if (!tribes.TryGetTribeById(order.TribeId, out GameTribe* tribe) || tribe == null ||
                    tribe->r_GlobalId != order.GlobalId || tribe->r_PlayerIdOwner != player ||
                    !IsEventTribe(order.TribeId, tribe, members) ||
                    !APIShared.UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* leader, out _))
                    continue;

                ushort component = FortificationApproach.ComponentAt(leader->r_CurrentTilePositionX, leader->r_CurrentTilePositionY);
                if (FortificationApproach.TryFind(player, component, out int x, out int y, includeBuildings: true))
                    tribes.IssueMoveHereCommand(order.TribeId, x, y, order.IsPatrol, order.IsNewOrder ? 1 : 0, order.MoveType);
            }
        }

        private unsafe bool IsEventTribe(int id, GameTribe* tribe, List<int> members)
        {
            members.Clear();
            if (tribe->r_UnitsInGroup <= 0 || !tribes.GetUnits(id, members) ||
                members.Count != tribe->r_UnitsInGroup || !members.Contains(tribe->r_LeaderUnitId))
                return false;
            foreach (int unitId in members)
            {
                if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                    unit->r_ControllableForPlayerId != player || unit->r_TribeId != id ||
                    (unit->r_UnitChimp != eChimps.CHIMP_TYPE_ARCHER && unit->r_UnitChimp != eChimps.CHIMP_TYPE_MONK))
                    return false;
            }
            return true;
        }

        private readonly struct FailedOrder
        {
            internal FailedOrder(int tribeId, uint globalId, bool isPatrol, bool isNewOrder, TribeMoveType moveType)
            {
                TribeId = tribeId;
                GlobalId = globalId;
                IsPatrol = isPatrol;
                IsNewOrder = isNewOrder;
                MoveType = moveType;
            }

            internal int TribeId { get; }
            internal uint GlobalId { get; }
            internal bool IsPatrol { get; }
            internal bool IsNewOrder { get; }
            internal TribeMoveType MoveType { get; }
        }
    }
}
