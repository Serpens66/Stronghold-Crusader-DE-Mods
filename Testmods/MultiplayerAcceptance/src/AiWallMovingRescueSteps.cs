using System.Threading;
using APIShared.Simulation;
using APIShared.Units;
using SHCDESE.API;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private sealed unsafe partial class AiWallRescueProbe
        {
            private const int MoveTick = 451, GoalX = X, GoalY = Y - 9;
            private int reissueCalls, reissueTick, originalNext, originalSubstep;

            private void StartMovement(int tick)
            {
                VerifyStanding(Tile, compareBaseline: false);
                var tiles = GameTileManagerAPI.Instance;
                int goal = tiles.GetTileId(GoalX, GoalY);
                Runner.Require(tiles.IsValidTileId(goal) && tiles.IsTileWalkableAndUnoccupied(goal) && tiles.GetTileUnitId(goal) == 0,
                    "the specified movement target is not vacant walkable ground");
                Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribeId, GoalX, GoalY),
                    "the native tribe move order was refused");
                AcceptLog.Info($"AI_WALL_MOVING_ORDER tick={tick} tribe={tribeId}/{tribeGlobal} goal=({GoalX},{GoalY})");
            }

            private (ushort State, ushort TargetX, ushort TargetY) VerifyMovingAtWall()
            {
                var unit = ReadActor();
                var tiles = GameTileManagerAPI.Instance;
                if (siege) CheckMountedCrew(Tile);
                int current = (int)unit->r_CurrentPositionTileId, next = (int)unit->r_NextPositionTileId2;
                int flags = unit->r_PathPlanStateBitFlags, substep = unit->r_MovementSubstep;
                Runner.Require(current == Tile && tiles.GetTileUnitId(Tile) == unitId && next != current &&
                    tiles.GetTileId(unit->r_NextTilePositionX2, unit->r_NextTilePositionY2) == next &&
                    (flags == 2 || flags == 4) && substep > 0 && substep < SettledSubstep &&
                    unit->r_TargetTilePositionX2 == GoalX && unit->r_TargetTilePositionY2 == GoalY,
                    $"the actual wall did not intersect an accepted step from its tile: current={current} next={next} " +
                    $"flags={flags} substep={substep} target=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2})");
                if (!IsWall())
                {
                    originalNext = next;
                    originalSubstep = substep;
                    AcceptLog.Info($"AI_WALL_MOVING_INTERSECTION tick={WallTick} current={current} next={next} flags={flags} substep={substep}");
                }
                else Runner.Require(next == originalNext && substep == originalSubstep,
                    "the move state changed during the native wall original");
                return (unit->r_AIState, unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2);
            }

            IUnitMoveInvocation IUnitMoveObserver.TryBegin(UnitMoveContext context) =>
                context.SessionId == session && context.UnitId == unitId && context.OriginOwnerGuid == BugfixesGuid ? this : null;

            void IUnitMoveInvocation.Complete(UnitMoveCompletion completion)
            {
                try
                {
                    var move = completion.Context;
                    Runner.Require(completedWall && move.X == GoalX && move.Y == GoalY && completion.NativeInvoked &&
                        completion.NativeReturned && completion.NativeResult == 1 && completion.IsCurrentWorld &&
                        SimulationTickEvents.TryGetCurrentTick(out reissueTick), "the BugfixesAndQoL move did not accept the original target");
                    reissueCalls++;
                    AcceptLog.Info($"AI_WALL_MOVING_REISSUE tick={reissueTick} unit={unitId}/{globalId} goal=({move.X},{move.Y}) native={completion.NativeResult}");
                }
                catch (System.Exception error) { Volatile.Write(ref failure, error.Message); }
            }

            private void CheckMovingResult(int? observationTick = null)
            {
                var tiles = GameTileManagerAPI.Instance;
                int goal = tiles.GetTileId(GoalX, GoalY);
                var unit = ReadActor();
                Runner.Require(relocationCalls == 1 && reissueCalls == 1 && relocationTick >= WallTick && reissueTick >= relocationTick,
                    $"expected one relocation and one accepted reissue: relocations={relocationCalls} reissues={reissueCalls}");
                Runner.Require(unit->r_CurrentPositionTileId == goal && unit->r_CurrentTilePositionX == GoalX &&
                    unit->r_CurrentTilePositionY == GoalY && unit->r_TargetTilePositionX2 == GoalX && unit->r_TargetTilePositionY2 == GoalY &&
                    tiles.GetTileUnitId(Tile) == 0 && tiles.GetTileUnitId(goal) == unitId && unit->r_InterestingTodo4MaybeRandomPathing == 0 &&
                    IsWall() && tiles.GetTileHeight(Tile) == postHeight,
                    $"the actor did not settle at its original target: current={unit->r_CurrentPositionTileId} goal={goal} " +
                    $"next={unit->r_NextPositionTileId2} flags={unit->r_PathPlanStateBitFlags} substep={unit->r_MovementSubstep} " +
                    $"target=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2})");
                if (siege)
                {
                    Runner.Require(unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == SettledSubstep,
                        "the catapult has not settled at its original target");
                    ReportSiege(goal);
                }
                Volatile.Write(ref result, $"wallTick={WallTick} rescueTick={relocationTick} reissueTick={reissueTick} settledTick={observationTick ?? EndTick} " +
                    $"player={Owner} frame={Frame} source={Tile} originalNext={originalNext} substep={originalSubstep} " +
                    $"unit={unitId}/{globalId} tribe={tribeId}/{tribeGlobal} hp={health} goal=({GoalX},{GoalY}) " +
                    $"relocated=({movedX},{movedY}) sourceCount=0 destinationCount=1 postHeight={postHeight} rescues=1 reissues=1");
            }
        }
    }
}
