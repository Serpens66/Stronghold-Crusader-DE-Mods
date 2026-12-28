using System;
using SHCDESE.API;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // 123090 can discard all DA020 pairs because its ground flood cannot cross
        // a private ladder. Supply a leader witness only for that failed outpost order.
        private void SeedOutpostBuildingLadder(int tribeId, byte* manager, byte* first)
        {
            var command = activeAttackCommand;
            if (!manualBuildingAttackReady || nativeManualProbe || !CanDispatchSlotlessLadders ||
                command == null || command.TribeId != tribeId || command.Command != TribeAICommand.AttackBuilding ||
                !IsCurrentSlotlessBuildingAttack(command) ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out var tribe) || tribe == null ||
                !TryReadManualAttackMember(tribe->r_LeaderUnitId, tribeId, out var leader) ||
                leader->r_ControllableForPlayerId != tribe->r_PlayerIdOwner || !IsManualBuildingMelee(leader) ||
                !CanClimbSlotlessLadders(leader) || CanUseAssassinClimb(leader) ||
                !TryValidateHostileBuildingTarget(command.TargetValue1, unchecked((uint)command.TargetValue2),
                    tribe->r_PlayerIdOwner, out var building) ||
                SlotlessLadderCandidate.Runtime?.HasTeamLadder(tribe->r_PlayerIdOwner) != true) return;

            BeginNativeProbeBatch();
            try
            {
                command.ManualBuildingAttackApproaches = CaptureManualBuildingAttackApproaches(command.TargetValue1, building);
                if (!TryResolveSlotlessBuildingAttack(command, leader, tribe->r_LeaderUnitId,
                    out int approach, out int footprint, out _)) return;
                command.OutpostBuildingLadder = true;
                WriteBuildingApproachCandidate(manager, 0, new BuildingApproachCandidate(approach, footprint, 1));
                *(int*)(first + PathManagerFloodResultStride + BuildingCandidateApproachTileOffset) = 0;
            }
            finally { EndNativeProbeBatch(); }
        }

        private bool TryResolveSlotlessBuildingAttack(AttackCommandScope command, GameUnit* unit, int unitId,
            out int approach, out int footprint, out SlotlessLadderApproach route)
        {
            approach = footprint = 0;
            route = null;
            var ladder = SlotlessLadderCandidate.Runtime;
            if (ladder == null || !IsCurrentSlotlessBuildingAttack(command) ||
                !IsDamageableHostileForcedAttack(command, unit->r_ControllableForPlayerId))
                return false;

            // Route graph (WEG-05): the member's route to an approach of the paired ring over slotless
            // ladders, with dry or wet stages in any order. A route without a ladder was decided by the
            // earlier stages (TryRouteToManualBuildingAttackApproach). The reverse fields are shared,
            // but their per-member lookup and first-stage cost must not exhaust the next member's budget.
            var tiles = GameTileManagerAPI.Instance;
            var surface = ResolveMovementSurface(unit);
            int remaining = GroupCommandRules.MemberMoatRouteBudget;
            foreach (var candidate in command.ManualBuildingAttackApproaches)
            {
                if (remaining <= 0) break;
                if (!IsAllowedBuildingAttackApproach(unit->r_ControllableForPlayerId, surface, candidate.ApproachTileId))
                    continue;
                remaining--;
                var target = tiles.GetTileVectorFromId(candidate.ApproachTileId);
                if (ClassifyMemberRoute(unit, unitId, unit->r_ControllableForPlayerId, target.X, target.Y, cursor: false,
                        fullField: false, ref remaining, ref command.BuildingLadderSearchRefreshed,
                        null, out _, out SlotlessLadderApproach leg) != ManualRegionAdmission.Reachable || leg == null)
                    continue;
                approach = candidate.ApproachTileId;
                footprint = candidate.FootprintTileId;
                route = leg;
                return true;
            }
            return false;
        }
        private bool IsCurrentSlotlessBuildingAttack(AttackCommandScope command)
        {
            // Commands 9 (AttackBuilding) and 36 (ForceAttackBuilding, HUD mode) share the building branch of
            // 11E960: 0x11FC25 commits the target to tribe +0x622/+0x626 before the member loop for both
            // (UNIT_COMMAND_PROBE_SCRATCH 2026-12-12), so the forced attack takes the same ladder stage.
            if (command == null || !IsBuildingAttackCommand(command.Command) || !ReferenceEquals(activeAttackCommand, command) ||
                command.MapEpoch != mapEpoch || !GameTribeManagerAPI.Instance.TryGetTribeById(command.TribeId, out var tribe) ||
                tribe == null)
                return false;
            // Command 9 commits the effective target at 11FC2C/11FC38 before the pair list.
            byte* state = (byte*)tribe;
            return *(ushort*)(state + 0x622) == command.TargetValue1 &&
                *(uint*)(state + 0x626) == unchecked((uint)command.TargetValue2);
        }

        private bool TryApplySlotlessBuildingAttackDestination(UnitMoveHereEventArgs args,
            out AttackCommandScope command, out SlotlessLadderApproach route)
        {
            command = activeAttackCommand;
            route = null;
            if (args.SkipOriginalFunction || GetCurrentUnitMoveFrame() != null ||
                command?.SlotlessBuildingAttackMember != args.UnitId)
                return false;
            var selected = command.SlotlessBuildingAttackRoute;
            command.SlotlessBuildingAttackMember = 0;
            command.SlotlessBuildingAttackRoute = null;
            if (selected == null || !IsCurrentSlotlessBuildingAttack(command) ||
                !TryReadManualAttackMember(args.UnitId, command.TribeId, out GameUnit* unit) ||
                unit->r_GlobalId != selected.ActorGlobalId ||
                selected.TargetX != args.TileX || selected.TargetY != args.TileY ||
                !TryValidateHostileBuildingTarget(command.TargetValue1, unchecked((uint)command.TargetValue2),
                    unit->r_ControllableForPlayerId, out _))
                return false;
            route = selected;
            args.TileX = route.EntryX;
            args.TileY = route.EntryY;
            return true;
        }
    }
}
