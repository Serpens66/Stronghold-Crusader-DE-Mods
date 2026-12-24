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
        private readonly List<int> slotlessAttackMembers = new List<int>();

        // The target chooser publishes an actual attack contact. Only that unit's
        // movement wrapper is redirected to the ladder; the attack remains native.
        private bool TryApplySlotlessAttackDestination(UnitMoveHereEventArgs args,
            out AttackCommandScope command, out SlotlessLadderApproach route)
        {
            command = activeAttackCommand;
            route = null;
            if (args.SkipOriginalFunction || GetCurrentUnitMoveFrame() != null ||
                !IsCurrentSlotlessUnitAttack(command) || command.SlotlessUnitAttackChosen?.Remove(args.UnitId) != true ||
                !command.ManualUnitAttackRoutes.TryGetValue(args.UnitId, out var selected) || selected.SlotlessRoute == null ||
                !TryReadManualAttackMember(args.UnitId, command.TribeId, out GameUnit* unit) ||
                unit->r_GlobalId != selected.GlobalId ||
                selected.SlotlessRoute.TargetX != args.TileX || selected.SlotlessRoute.TargetY != args.TileY)
                return false;
            route = selected.SlotlessRoute;
            args.TileX = route.EntryX;
            args.TileY = route.EntryY;
            return true;
        }

        private void DeferSlotlessAttackReissue(TribeIssueOrderWithTargetEventArgs args)
        {
            var ladder = SlotlessLadderCandidate.Runtime;
            if (disposed || ladder == null || args.SkipOriginalFunction || args.a6 != 1 ||
                args.AICommand != TribeAICommand.AttackUnit ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                tribe->r_AliveState != AliveState.IsAlive || tribe->r_AttackTargetUnitId != args.TargetValue1 ||
                tribe->r_UnkRefGlobalId != unchecked((uint)args.TargetValue2) ||
                !MustWaitForSlotlessAttackMembers(args.TribeId, tribe, ladder) ||
                !UnitAccess.TryGetById(args.TargetValue1, out GameUnit* target, out _) ||
                !UnitAccess.IsReallyAlive(target) || target->r_GlobalId != unchecked((uint)args.TargetValue2))
                return;

            var players = GamePlayerManagerAPI.Instance;
            int player = tribe->r_PlayerIdOwner, enemy = target->r_ControllableForPlayerId;
            if (enemy == player || !players.IsPlayerIdValid(enemy) || players.IsPlayerAlliedTo(player, enemy))
                return;

            // 11E960 clears the stored pursuit before discovering that no member
            // can act. 11A980 retries from that pursuit when a member can move.
            args.ReturnValue = 1;
            args.SkipOriginalFunction = true;
        }

        private bool MustWaitForSlotlessAttackMembers(int tribeId, GameTribe* tribe, SlotlessLadderRuntime ladder)
        {
            int count = tribe->r_UnitsInGroup;
            int leader = tribe->r_LeaderUnitId;
            if (count <= 0 || count >= MaximumUnitCount ||
                !UnitAccess.TryGetById(leader, out GameUnit* leaderUnit, out _) ||
                leaderUnit->r_TribeId != tribeId || CanReceiveNativeAttackReissue(leaderUnit))
                return false;
            if (count == 1)
                return UnitAccess.IsReallyAlive(leaderUnit) && ladder.IsClimbing(leader, leaderUnit);

            slotlessAttackMembers.Clear();
            if (!GameTribeManagerAPI.Instance.GetUnits(tribeId, slotlessAttackMembers) ||
                slotlessAttackMembers.Count != count)
                return false;

            bool privateClimber = false;
            foreach (int id in slotlessAttackMembers)
            {
                if (!UnitAccess.TryGetById(id, out GameUnit* member, out _) ||
                    member->r_TribeId != tribeId || CanReceiveNativeAttackReissue(member))
                    return false;
                privateClimber |= UnitAccess.IsReallyAlive(member) && ladder.IsClimbing(id, member);
            }
            return privateClimber;
        }

        // The native first pass may dispatch a ranged or siege attack even
        // when there are no melee recipients. Leave every available type to it.
        private static bool CanReceiveNativeAttackReissue(GameUnit* member) =>
            UnitAccess.IsReallyAlive(member) &&
            member->N000001F6_3 == 0 && member->r_InterestingTodo1 != (ushort)PathConnectionClass.LadderClimb;

        private bool IsCurrentSlotlessUnitAttack(AttackCommandScope command) =>
            command?.Command == TribeAICommand.AttackUnit && ReferenceEquals(activeAttackCommand, command) &&
            command.MapEpoch == mapEpoch && command.SlotlessObservedTargetTile != 0 &&
            UnitAccess.TryGetById(command.TargetValue1, out GameUnit* target, out _) &&
            UnitAccess.IsReallyAlive(target) && target->r_GlobalId == unchecked((uint)command.TargetValue2) &&
            target->r_CurrentPositionTileId == command.SlotlessObservedTargetTile;
    }
}
