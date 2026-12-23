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

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private const int MovingAttackHeartbeatSeconds = 12;

        private static void RegisterMovingAttackPerformance()
        {
            Runner.Register("PathfindingRegression.MeasureMovingAttack", MeasureMovingAttack);
        }

        private static IEnumerable<Wait> MeasureMovingAttack(Step step)
        {
            int companionCount = step.Int(0);
            bool companionLeads = companionCount > 0 && step.Arg(1, "") == "companion-first";
            Runner.Require(companionCount >= 0 && companionCount <= 2500, "moving attack benchmark accepts up to 2,500 Macemen");
            Runner.Require(GameTileManagerAPI.Instance.GetCurrentMapSize() == 800 && GameData.Instance.lastGameState.chimps_limit == 9999,
                "moving attack benchmark requires Back to Back's 800 map with the native Extreme Troops limit");
            Runner.Require(regressionLadderId == 0, "moving attack benchmark needs a closed ring without a ladder");
            using var suspendAi = new RegressionAiOrderScope(enemy);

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
                $"assassin={assassinStart}/{interior} lane={defenderStart}->{defenderEnd}/{exterior} layout={layout:X16} companionLeads={companionLeads}");

            var companions = new List<(int Id, uint Global)>(companionCount);
            int assassin = 0, defender = 0;
            uint assassinGlobal = 0, defenderGlobal = 0;
            bool accepted = false, reachedAndDamaged = false;
            int redispatches = 0, targetSettledAt = -1, competingMelee = 0, competingProjectiles = 0;
            long reissueStarted = 0, reissueTicks = 0;
            try
            {
                lock (WorldActions.Engine())
                {
                    if (companionLeads)
                    {
                        int leader = SpawnRegressionActor(owner, troopStarts[0], eChimps.CHIMP_TYPE_MACEMAN);
                        companions.Add((leader, ReadRegressionActorIdentity(leader)));
                    }
                    assassin = SpawnRegressionActor(owner, assassinStart, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                    assassinGlobal = ReadRegressionActorIdentity(assassin);
                    defender = SpawnRegressionActor(enemy, defenderStart, eChimps.CHIMP_TYPE_SPEARMAN);
                    defenderGlobal = ReadRegressionActorIdentity(defender);
                    SetMovingAttackFixtureHealth(defender, defenderGlobal);
                    for (int i = companions.Count; i < troopStarts.Count; i++)
                    {
                        int id = SpawnRegressionActor(owner, troopStarts[i], eChimps.CHIMP_TYPE_MACEMAN);
                        companions.Add((id, ReadRegressionActorIdentity(id)));
                    }
                }

                foreach (Wait wait in HoldRegressionDefender(defender, defenderStart)) yield return wait;
                var ordinaryMembers = companions.Select(actor => actor.Id);
                int[] selection = (companionLeads ? new[] { companions[0].Id, assassin }.Concat(ordinaryMembers.Skip(1)) :
                    ordinaryMembers.Prepend(assassin)).ToArray();
                foreach (Wait wait in SelectRegressionActors(selection, companionLeads ? companions[0].Id : assassin)) yield return wait;

                int defenderTribe;
                lock (WorldActions.Engine())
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
                    defenderTribe = RegressionTribe(defender);
                    Runner.Require(tribes.SetAttackNearestUnit(defenderTribe, false) &&
                        tribes.IssueMoveHereCommand(defenderTribe, defenderEnd.X, defenderEnd.Y),
                        "the moving benchmark defender's native move was rejected");
                }
                int tribe = RegressionTribe(assassin);
                bool measureDispatch = false, sawDispatch = false;
                AttackTargetObservation atDispatch = default;
                uint healthBeforeContact = 0;
                var previousOrder = ReadRegressionOrder(assassin, assassinGlobal);
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (!measureDispatch || args.TribeId != tribe || args.AICommand != TribeAICommand.AttackUnit ||
                        args.TargetValue1 != defender || unchecked((uint)args.TargetValue2) != defenderGlobal) return;
                    if (args.Phase == EventHookPhase.Post)
                    {
                        if (args.a6 != 1 || reissueStarted == 0) return;
                        Interlocked.Add(ref reissueTicks, Stopwatch.GetTimestamp() - reissueStarted);
                        reissueStarted = 0;
                        Interlocked.Increment(ref redispatches);
                        return;
                    }
                    if (args.Phase != EventHookPhase.Pre) return;
                    if (sawDispatch)
                    {
                        if (args.a6 == 1) reissueStarted = Stopwatch.GetTimestamp();
                        return;
                    }
                    atDispatch = ObserveAttackTarget(defender, defenderGlobal);
                    sawDispatch = true;
                }))
                using (UnitR3EventHooks.OnUnitTakeProjectileDamage.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Pre || args.AttackedUnitId != defender ||
                        !IsRegressionActorAlive(defender, defenderGlobal)) return;
                    args.SkipOriginalFunction = true;
                    Interlocked.Increment(ref competingProjectiles);
                }))
                using (UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
                {
                    if (args.DamagedUnitId != defender || !IsRegressionActorAlive(defender, defenderGlobal)) return;
                    if (args.AttackingUnitId != assassin)
                    {
                        if (args.Phase != EventHookPhase.Pre) return;
                        args.SkipOriginalFunction = true;
                        Interlocked.Increment(ref competingMelee);
                        return;
                    }
                    if (!sawDispatch || Volatile.Read(ref reachedAndDamaged) || !IsRegressionActorAlive(assassin, assassinGlobal)) return;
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
                    double elapsedMs = 0;
                    int ordinaryAccepted = 0, contactTicks = 0;
                    var afterDispatch = previousOrder;
                    bool rearmed = false;
                    long nextInputHeartbeat = Stopwatch.GetTimestamp() + MovingAttackHeartbeatSeconds * Stopwatch.Frequency;
                    yield return new Until("benchmark defender moved on the verified native path to its lane destination", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            Runner.Require(IsRegressionActorAlive(defender, defenderGlobal),
                                "the benchmark defender disappeared before the measured attack");
                            var target = ObserveAttackTarget(defender, defenderGlobal);
                            if (Stopwatch.GetTimestamp() >= nextInputHeartbeat)
                            {
                                nextInputHeartbeat = Stopwatch.GetTimestamp() + MovingAttackHeartbeatSeconds * Stopwatch.Frequency;
                                AcceptLog.Info($"PATHFINDING_MOVING_ATTACK_PERF_WAIT selected={selection.Length} " +
                                    $"companionLeads={companionLeads} stage=lane tick={Volatile.Read(ref FrameworkPlugin.Ticks)} " +
                                    $"defender={target} defenderGoal={ReadRegressionOrder(defender, defenderGlobal).Target}");
                            }
                            if (target.Tile == defenderStart) return false;
                            if (!MovingAttackFixturePathMatches(defender, defenderGlobal, target, defenderStart, defenderEnd, exterior))
                            {
                                var actualGoal = ReadRegressionOrder(defender, defenderGlobal).Target;
                                int laneLength = MovingAttackFixtureLaneRemainder(defenderStart, defenderStart, defenderEnd);
                                int remaining = MovingAttackFixtureLaneRemainder(target.Tile, defenderStart, defenderEnd);
                                bool inExterior = RegressionRegion(target.Tile) == exterior;
                                // An initial collision step can start the native plan one tile off the lane.
                                // Wait for the same goal's straight suffix before taking the sample.
                                if (inExterior && remaining < 0 && target.HasPlan && actualGoal == defenderEnd &&
                                    Math.Max(Math.Abs(target.Tile.X - defenderStart.X), Math.Abs(target.Tile.Y - defenderStart.Y)) == 1)
                                    return false;
                                Runner.Require(inExterior && remaining >= 2,
                                    $"the defender left its benchmark path before dispatch: expected goal={defenderEnd} " +
                                    $"actual goal={actualGoal} state={target}");
                                if (!target.HasPlan || rearmed || (actualGoal == defenderEnd && target.Length <= laneLength))
                                    return false;
                                // A native reaction replaced the initial order before it
                                // could be measured. Rearm this fixture input once.
                                rearmed = true;
                                var defenderOrders = GameTribeManagerAPI.Instance;
                                Runner.Require(defenderOrders.IssueMoveHereCommand(defenderTribe, defenderEnd.X, defenderEnd.Y),
                                    "the benchmark defender's rearmed native move was rejected");
                                AcceptLog.Info($"PATHFINDING_MOVING_ATTACK_PERF_REARM discarded={target} expectedGoal={defenderEnd}");
                                return false;
                            }

                            var tribes = GameTribeManagerAPI.Instance;
                            int targetGlobal = unchecked((int)defenderGlobal);
                            measureDispatch = true;
                            long started = Stopwatch.GetTimestamp();
                            accepted = tribes.IssueTargettedCommand(tribe, TribeAICommand.AttackUnit, defender, targetGlobal);
                            elapsedMs = (Stopwatch.GetTimestamp() - started) * (1000.0 / Stopwatch.Frequency);
                            Runner.Require(sawDispatch && atDispatch.Tile == target.Tile &&
                                atDispatch.Index == target.Index && atDispatch.Length == target.Length && atDispatch.HasPlan,
                                "native attack Pre did not observe the verified benchmark plan");
                            afterDispatch = ReadRegressionOrder(assassin, assassinGlobal);
                            ordinaryAccepted = companions.Count(a => HasExactUnitAttackTarget(a, (defender, defenderGlobal)));
                            contactTicks = Volatile.Read(ref FrameworkPlugin.Ticks);
                            // Only the measured input needs a fixed lane. Let the defender react during contact.
                            suspendAi.Dispose();
                            return true;
                        }
                    });

                    AcceptLog.Info(FormattableString.Invariant(
                        $"PATHFINDING_MOVING_ATTACK_PERF_TIMING selected={selection.Length} companionLeads={companionLeads} dispatchMs={elapsedMs:F3} accepted={accepted} ordinaryExactOrders={ordinaryAccepted} actorChanged={afterDispatch != previousOrder} assassin={assassin}/{assassinGlobal} defender={defender}/{defenderGlobal} state={atDispatch} verifiedGoal={defenderEnd} rearmed={rearmed}"));
                    if (accepted)
                    {
                        long nextHeartbeat = Stopwatch.GetTimestamp() + MovingAttackHeartbeatSeconds * Stopwatch.Frequency;
                        yield return new Until("exact Assassin contact or a finished phase without an Assassin order", () =>
                        {
                            if (Volatile.Read(ref reachedAndDamaged)) return true;
                            long now = Stopwatch.GetTimestamp();
                            bool report = now >= nextHeartbeat;
                            if (report) nextHeartbeat = now + MovingAttackHeartbeatSeconds * Stopwatch.Frequency;
                            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                            object engine = WorldActions.Engine();
                            // A busy native tick must not block the render observer
                            // from reporting that it could not read simulation state.
                            if (!Monitor.TryEnter(engine))
                            {
                                if (report)
                                    AcceptLog.Info($"PATHFINDING_MOVING_ATTACK_PERF_WAIT selected={selection.Length} " +
                                        $"companionLeads={companionLeads} tick={tick} elapsedTicks={tick - contactTicks} engine=busy");
                                return false;
                            }
                            try
                            {
                                var target = ObserveAttackTarget(defender, defenderGlobal);
                                Runner.Require(target.IdentityPresent && target.Health > 0 &&
                                    IsRegressionActorAlive(assassin, assassinGlobal),
                                    "the exact benchmark Assassin or defender was lost before melee contact");
                                var currentOrder = ReadRegressionOrder(assassin, assassinGlobal);
                                if (report)
                                    AcceptLog.Info($"PATHFINDING_MOVING_ATTACK_PERF_WAIT selected={selection.Length} " +
                                        $"companionLeads={companionLeads} tick={tick} elapsedTicks={tick - contactTicks} " +
                                        $"reissues={Volatile.Read(ref redispatches)} reissuePending={reissueStarted != 0} " +
                                        $"actor={currentOrder} defender={target} defenderGoal={ReadRegressionOrder(defender, defenderGlobal).Target}");
                                if (target.HasPlan || currentOrder.Position != assassinStart || currentOrder.PlanIndex < currentOrder.PlanLength ||
                                    currentOrder.AIOrder != previousOrder.AIOrder) return false;
                                if (targetSettledAt < 0) targetSettledAt = tick;
                                return tick - targetSettledAt >= 12;
                            }
                            finally { Monitor.Exit(engine); }
                        });
                    }
                    if (companionCount != 0 && reachedAndDamaged)
                        Runner.Require(ordinaryAccepted != 0,
                            "the supplemented Assassin attacked, but none of the eligible ordinary cohort received the target");
                }
            }
            finally
            {
                AcceptLog.Info($"PATHFINDING_MOVING_ATTACK_PERF_RESULT selected={companions.Count + 1} accepted={accepted} " +
                    $"contact={Volatile.Read(ref reachedAndDamaged)} redispatches={Volatile.Read(ref redispatches)} " +
                    $"excludedDamageInputs={Volatile.Read(ref competingMelee)}/{Volatile.Read(ref competingProjectiles)} " +
                    $"assassin={DescribeRegressionActor(assassin)} defender={ObserveAttackTarget(defender, defenderGlobal)}");
                AcceptLog.Info(FormattableString.Invariant(
                    $"PATHFINDING_MOVING_ATTACK_PERF_REISSUES selected={companions.Count + 1} companionLeads={companionLeads} completed={Volatile.Read(ref redispatches)} totalMs={Interlocked.Read(ref reissueTicks) * (1000.0 / Stopwatch.Frequency):F3}"));
                lock (WorldActions.Engine())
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

        private static int MovingAttackFixtureLaneRemainder((int X, int Y) tile, (int X, int Y) start, (int X, int Y) end)
        {
            if (start.X == end.X)
                return tile.X == start.X && tile.Y >= Math.Min(start.Y, end.Y) && tile.Y <= Math.Max(start.Y, end.Y)
                    ? Math.Abs(tile.Y - end.Y) : -1;
            return tile.Y == start.Y && tile.X >= Math.Min(start.X, end.X) && tile.X <= Math.Max(start.X, end.X)
                ? Math.Abs(tile.X - end.X) : -1;
        }

        private static bool MovingAttackFixturePathMatches(int defender, uint defenderGlobal, AttackTargetObservation target,
            (int X, int Y) start, (int X, int Y) end, int region)
        {
            int remaining = MovingAttackFixtureLaneRemainder(target.Tile, start, end);
            if (!target.HasPlan || remaining < 2 || target.Length - target.Index != remaining || RegressionRegion(target.Tile) != region ||
                ReadRegressionOrder(defender, defenderGlobal).Target != end ||
                !GamePathingManagerAPI.Instance.TryGetUnitPathPlanView(defender, out GameUnitPathPlanView path))
                return false;
            PackedPathDirection along = start.X == end.X
                ? (start.Y < end.Y ? PackedPathDirection.South : PackedPathDirection.North)
                : (start.X < end.X ? PackedPathDirection.East : PackedPathDirection.West);
            for (int i = target.Index; i < target.Length; i++)
                if (!path.TryGetDirection(i, out PackedPathDirection direction) || direction != along) return false;
            return true;
        }

        private static unsafe void SetMovingAttackFixtureHealth(int defender, uint globalId)
        {
            // The test observes damage from one exact Assassin after the wall crossing.
            // Preserve enough health for the ordinary cohort to arrive first in a slow run.
            const int fixtureHealth = 60_000;
            if (APIShared.UnitAccess.TryGetById(defender, out _, out _))
                GameUnitManagerAPI.Instance.SetMaxHealth(defender, fixtureHealth);
            if (APIShared.UnitAccess.TryGetById(defender, out _, out _))
                GameUnitManagerAPI.Instance.SetCurrentHealth(defender, fixtureHealth);
            Runner.Require(ObserveAttackTarget(defender, globalId).Health == fixtureHealth,
                "the moving defender did not receive enough health for the contact measurement");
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
