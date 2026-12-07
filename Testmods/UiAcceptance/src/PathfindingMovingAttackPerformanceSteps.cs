using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private static void RegisterMovingAttackPerformance()
        {
            Runner.Register("PathfindingRegression.MeasureMovingAttack", MeasureMovingAttack);
        }

        private static IEnumerable<Wait> MeasureMovingAttack(Step step)
        {
            int companionCount = step.Int(0);
            Runner.Require(companionCount >= 0 && companionCount <= 2500, "moving attack benchmark accepts up to 2,500 Macemen");
            Runner.Require(GameTileManagerAPI.Instance.GetCurrentMapSize() == 800 && GameData.Instance.lastGameState.chimps_limit == 9999,
                "moving attack benchmark requires Back to Back's 800 map with the native Extreme Troops limit");
            Runner.Require(regressionLadderId == 0, "moving attack benchmark needs a closed ring without a ladder");

            var (defenderStart, defenderEnd, exterior) = FindMovingAttackPerfLane();
            var assassinStart = (X: wallCenter.X, Y: wallCenter.Y);
            int interior = RegressionRegion(assassinStart);
            Runner.Require(interior > 0 && interior != exterior && IsFreeGround(assassinStart.X, assassinStart.Y),
                "the Assassin needs a dry starting tile in a separate enclosed component");

            var troopStarts = FindMovingAttackPerfTroopStarts(defenderStart, exterior, companionCount);
            Runner.Require(troopStarts.Count == companionCount,
                $"found {troopStarts.Count}/{companionCount} distinct distant dry Maceman starts on target component {exterior}");
            ulong layout = 14695981039346656037UL;
            foreach (var site in troopStarts)
                layout = unchecked((layout ^ (uint)GameTileManagerAPI.Instance.GetTileId(site.X, site.Y)) * 1099511628211UL);
            AcceptLog.Info($"PATHFINDING_MOVING_ATTACK_PERF_FIXTURE selected={companionCount + 1} " +
                $"assassin={assassinStart}/{interior} lane={defenderStart}->{defenderEnd}/{exterior} layout={layout:X16}");

            var companions = new List<(int Id, uint Global)>(companionCount);
            int assassin = 0, defender = 0;
            uint assassinGlobal = 0, defenderGlobal = 0;
            bool accepted = false, reachedAndDamaged = false;
            int redispatches = 0, targetSettledAt = -1;
            try
            {
                lock (HuntSteps.Engine())
                {
                    assassin = SpawnRegressionActor(owner, assassinStart, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                    assassinGlobal = ReadRegressionActorIdentity(assassin);
                    defender = SpawnRegressionActor(enemy, defenderStart, eChimps.CHIMP_TYPE_SPEARMAN);
                    defenderGlobal = ReadRegressionActorIdentity(defender);
                    foreach (var site in troopStarts)
                    {
                        int id = SpawnRegressionActor(owner, site, eChimps.CHIMP_TYPE_MACEMAN);
                        companions.Add((id, ReadRegressionActorIdentity(id)));
                    }
                }

                foreach (Wait wait in HoldRegressionDefender(defender, defenderStart)) yield return wait;
                int[] selection = new[] { assassin }.Concat(companions.Select(actor => actor.Id)).ToArray();
                foreach (Wait wait in SelectRegressionActors(selection, assassin)) yield return wait;

                lock (HuntSteps.Engine())
                {
                    for (int i = 0; i < companions.Count; i++)
                    {
                        var actor = companions[i];
                        var state = ObserveAttackTarget(actor.Id, actor.Global);
                        Runner.Require(IsRegressionActorAlive(actor.Id, actor.Global) && state.Tile == troopStarts[i] &&
                            RegressionRegion(state.Tile) == exterior,
                            $"Maceman {actor.Id}/{actor.Global} left its designated dry start {troopStarts[i]} before the benchmark");
                    }
                    var tribes = GameTribeManagerAPI.Instance;
                    int defenderTribe = RegressionTribe(defender);
                    Runner.Require(tribes.SetAttackNearestUnit(defenderTribe, false) &&
                        tribes.IssueMoveHereCommand(defenderTribe, defenderEnd.X, defenderEnd.Y),
                        "the moving benchmark defender's native move was rejected");
                }
                yield return new Until("benchmark defender moved and still has at least two active path transitions", () =>
                {
                    var target = ObserveAttackTarget(defender, defenderGlobal);
                    return target.Tile != defenderStart && target.HasPlan && target.Length - target.Index >= 2;
                });

                int tribe = RegressionTribe(assassin);
                bool sawDispatch = false;
                AttackTargetObservation atDispatch = default;
                uint healthBeforeContact = 0;
                var previousOrder = ReadRegressionOrder(assassin, assassinGlobal);
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Pre || args.TribeId != tribe || args.AICommand != TribeAICommand.AttackUnit ||
                        args.TargetValue1 != defender || unchecked((uint)args.TargetValue2) != defenderGlobal) return;
                    if (sawDispatch)
                    {
                        Interlocked.Increment(ref redispatches);
                        return;
                    }
                    atDispatch = ObserveAttackTarget(defender, defenderGlobal);
                    sawDispatch = true;
                }))
                using (UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
                {
                    if (Volatile.Read(ref reachedAndDamaged) || args.AttackingUnitId != assassin || args.DamagedUnitId != defender ||
                        !IsRegressionActorAlive(assassin, assassinGlobal)) return;
                    var target = ObserveAttackTarget(defender, defenderGlobal);
                    if (args.Phase == EventHookPhase.Pre)
                    {
                        healthBeforeContact = target.Health;
                        return;
                    }
                    if (args.Phase != EventHookPhase.Post || !target.IdentityPresent || target.Health >= healthBeforeContact ||
                        IsInsideWall(assassin) || IsOnWall(assassin) || RegressionRegion(PathfindingShiftOrders.Tile(assassin)) != exterior) return;
                    Volatile.Write(ref reachedAndDamaged, true);
                    AcceptLog.Info($"PATHFINDING_MOVING_ATTACK_PERF_HIT selected={selection.Length} assassin={assassin}/{assassinGlobal} " +
                        $"defender={defender}/{defenderGlobal} hp={healthBeforeContact}->{target.Health}");
                }))
                {
                    double elapsedMs;
                    lock (HuntSteps.Engine())
                    {
                        var tribes = GameTribeManagerAPI.Instance;
                        int targetGlobal = unchecked((int)defenderGlobal);
                        long started = Stopwatch.GetTimestamp();
                        accepted = tribes.IssueTargettedCommand(tribe, TribeAICommand.AttackUnit, defender, targetGlobal);
                        elapsedMs = (Stopwatch.GetTimestamp() - started) * (1000.0 / Stopwatch.Frequency);
                    }
                    var afterDispatch = ReadRegressionOrder(assassin, assassinGlobal);
                    AcceptLog.Info(FormattableString.Invariant(
                        $"PATHFINDING_MOVING_ATTACK_PERF_TIMING selected={selection.Length} dispatchMs={elapsedMs:F3} accepted={accepted} actorChanged={afterDispatch != previousOrder} assassin={assassin}/{assassinGlobal} defender={defender}/{defenderGlobal} state={atDispatch}"));
                    Runner.Require(sawDispatch && atDispatch.HasPlan && atDispatch.Tile != defenderStart &&
                        RegressionRegion(atDispatch.Tile) == exterior,
                        "the measured native command did not target the moving defender in the expected component");
                    if (accepted)
                    {
                        yield return new Until("exact Assassin contact or a finished phase without an Assassin order", () =>
                        {
                            if (Volatile.Read(ref reachedAndDamaged)) return true;
                            var target = ObserveAttackTarget(defender, defenderGlobal);
                            if (target.Health == 0 || !IsRegressionActorAlive(assassin, assassinGlobal)) return true;
                            var currentOrder = ReadRegressionOrder(assassin, assassinGlobal);
                            if (target.HasPlan || currentOrder.Position != assassinStart || currentOrder.PlanIndex < currentOrder.PlanLength ||
                                currentOrder.AIOrder != previousOrder.AIOrder) return false;
                            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                            if (targetSettledAt < 0) targetSettledAt = tick;
                            return tick - targetSettledAt >= 12;
                        });
                    }
                }
            }
            finally
            {
                AcceptLog.Info($"PATHFINDING_MOVING_ATTACK_PERF_RESULT selected={companions.Count + 1} accepted={accepted} " +
                    $"contact={Volatile.Read(ref reachedAndDamaged)} redispatches={Volatile.Read(ref redispatches)} " +
                    $"assassin={DescribeRegressionActor(assassin)} defender={ObserveAttackTarget(defender, defenderGlobal)}");
                lock (HuntSteps.Engine())
                {
                    RemoveRegressionActor(assassin, assassinGlobal);
                    RemoveRegressionActor(defender, defenderGlobal);
                    foreach (var actor in companions) RemoveRegressionActor(actor.Id, actor.Global);
                }
            }
            yield return new Until("moving attack fixture actors are removed from their native slots", () =>
                !ObserveAttackTarget(assassin, assassinGlobal).IdentityPresent && !ObserveAttackTarget(defender, defenderGlobal).IdentityPresent &&
                companions.All(actor => !ObserveAttackTarget(actor.Id, actor.Global).IdentityPresent));
            Runner.Require(accepted && Volatile.Read(ref reachedAndDamaged),
                "measured AttackUnit did not result in exact Assassin damage across the wall");
        }

        private static ((int X, int Y) From, (int X, int Y) To, int Region) FindMovingAttackPerfLane()
        {
            for (int offset = 3; offset <= 8; offset++)
            foreach (var (start, increment) in new[]
            {
                ((X: west - offset, Y: wallCenter.Y - 4), (X: 0, Y: 1)),
                ((X: east + offset, Y: wallCenter.Y - 4), (X: 0, Y: 1)),
                ((X: wallCenter.X - 4, Y: north - offset), (X: 1, Y: 0)),
                ((X: wallCenter.X - 4, Y: south + offset), (X: 1, Y: 0))
            })
            {
                if (!IsFreeGround(start.X, start.Y)) continue;
                int region = RegressionRegion(start);
                if (region <= 0 || !Enumerable.Range(1, 8).All(i =>
                {
                    var point = (X: start.X + increment.X * i, Y: start.Y + increment.Y * i);
                    return IsFreeGround(point.X, point.Y) && RegressionRegion(point) == region;
                })) continue;
                return (start, (start.X + increment.X * 8, start.Y + increment.Y * 8), region);
            }
            throw new StepFailure("no uninterrupted dry eight-tile moving target lane on the outside of the wall");
        }

        private static List<(int X, int Y)> FindMovingAttackPerfTroopStarts((int X, int Y) target, int region, int count)
        {
            var starts = new List<(int X, int Y)>(count);
            // A whole row of nearby Macemen can kill the defender before the Assassin climbs out.
            // The outer annulus keeps the other attackers on the same live component and gives the climber a head start.
            for (int radius = 96; radius <= 160 && starts.Count < count; radius++)
            {
                for (int x = target.X - radius; x <= target.X + radius && starts.Count < count; x++)
                {
                    AddIfEligible(x, target.Y - radius);
                    AddIfEligible(x, target.Y + radius);
                }
                for (int y = target.Y - radius + 1; y < target.Y + radius && starts.Count < count; y++)
                {
                    AddIfEligible(target.X - radius, y);
                    AddIfEligible(target.X + radius, y);
                }
            }
            return starts;

            void AddIfEligible(int x, int y)
            {
                if (starts.Count < count && Math.Max(Math.Abs(x - keepTile.X), Math.Abs(y - keepTile.Y)) >= 24 &&
                    IsFreeGround(x, y) && RegressionRegion((x, y)) == region)
                    starts.Add((x, y));
            }
        }
    }
}
