using System;
using System.Collections.Generic;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal enum QueueTargetRecipient { Unobserved, Excluded, Accepted }

    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private void ObserveQueueBuildingCandidateGate(int tribeId)
        {
            TribeIssueOrderWithTargetEventArgs args = pendingQueueTarget;
            AttackCommandScope command = activeAttackCommand;
            if (args == null || args.AICommand != TribeAICommand.AttackBuilding ||
                args.TribeId != tribeId || nativeManualProbe || nativePathManager == IntPtr.Zero ||
                command?.Matches(args, mapEpoch) != true) return;

            // After 123090 and the final candidate restoration, 11FFAC tests this
            // exact field. Earlier ranged assignments have their own receipt.
            command.QueueBuildingConsumerWasEmpty =
                *(int*)((byte*)nativePathManager + PathManagerFloodResultTileOffset + BuildingCandidateFootprintTileOffset) == 0;
        }

        private void RecordQueueBuildingAssignment(AttackCommandScope command, int unitId, uint globalId, int footprint)
        {
            TribeIssueOrderWithTargetEventArgs args = pendingQueueTarget;
            if (args == null || !command.Matches(args, mapEpoch)) return;
            (command.QueueBuildingAssignments ??= new Dictionary<QueueUnitIdentity, int>())
                [new QueueUnitIdentity(unitId, globalId)] = footprint;
        }

        internal bool HasProvedAttackUnitExclusion(TribeIssueOrderWithTargetEventArgs args, int unitId, uint globalId)
        {
            AttackCommandScope command = activeAttackCommand;
            return args.AICommand == TribeAICommand.AttackUnit && manualUnitAttackReady &&
                command?.Matches(args, mapEpoch) == true &&
                command.ManualUnitAttackRoutes?.TryGetValue(unitId, out ManualUnitAttackRoute route) == true &&
                route.GlobalId == globalId && route.Tile == 0;
        }

        internal QueueTargetRecipient GetQueueTargetRecipient(
            TribeIssueOrderWithTargetEventArgs args, QueueUnitIdentity member)
        {
            if (!APIShared.UnitAccess.TryGetById(member.UnitId, out GameUnit* unit, out _) ||
                unit == null || !APIShared.UnitAccess.IsReallyAlive(unit) ||
                unit->r_GlobalId != member.GlobalId || unit->r_TribeId != args.TribeId)
                return QueueTargetRecipient.Unobserved;

            AttackCommandScope command = activeAttackCommand;
            if (command?.Matches(args, mapEpoch) != true)
                command = null;
            TribeAICommand nativeCommand = (TribeAICommand)unit->r_AI_LastIssuedTribeCommand;

            if (args.AICommand == TribeAICommand.AttackUnit)
            {
                if (HasProvedAttackUnitExclusion(args, member.UnitId, member.GlobalId))
                    return QueueTargetRecipient.Excluded;
                if (nativeCommand == TribeAICommand.AttackUnit && MatchesAttackTargetContext(
                    unit, args.AICommand, args.TargetValue1, args.TargetValue2))
                    return QueueTargetRecipient.Accepted;
            }
            else if (IsBuildingAttackCommand(args.AICommand))
            {
                if (command?.QueueBuildingAssignments?.TryGetValue(member, out int footprint) == true)
                {
                    if (footprint == 0) return QueueTargetRecipient.Excluded;
                    if (unit->r_AI_ContextTargetBuildingTileId == (uint)footprint &&
                        MatchesAttackTargetContext(unit, args.AICommand, args.TargetValue1, args.TargetValue2))
                        return QueueTargetRecipient.Accepted;
                }

                if (IsManualBuildingMelee(unit))
                    return command?.QueueBuildingConsumerWasEmpty == true
                        ? QueueTargetRecipient.Excluded : QueueTargetRecipient.Unobserved;

                // 11FE2C/11FE38/11FE4C publish identity and command independently
                // of the second, melee assignment loop.
                if (nativeCommand == TribeAICommand.AttackBuilding &&
                    unit->N000000B9_2 == args.TargetValue1 &&
                    unit->r_AI_ContextTargetUnitGlobalId == unchecked((uint)args.TargetValue2))
                    return QueueTargetRecipient.Accepted;
            }

            return QueueTargetRecipient.Unobserved;
        }
    }
}
