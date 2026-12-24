using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using APIShared;
using R3;
using SHCDESE.EventAPI;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static PairedTargetLadder pairedTargetLadder;

        private static IEnumerable<Wait> ArmPairedTargetLadder(Step step)
        {
            Runner.Require(FrameworkPlugin.Missions.Current == null && pairedTargetLadder == null,
                "arm the ladder comparison once before the paired mission starts");
            pairedTargetLadder = new PairedTargetLadder(step.Int(0), step.Arg(1, "attack"));
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "paired-target-ladder",
                pairedTargetLadder.Tick, out string reason, 900), reason);
            yield break;
        }

        private static IEnumerable<Wait> WaitPairedTargetLadder(Step step)
        {
            Runner.Require(pairedTargetLadder != null && FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer == true,
                "the ladder comparison requires two connected human peers");
            yield return new Until("both ladder trials complete on native map ticks", () => pairedTargetLadder.Finished);
            Runner.Require(pairedTargetLadder.Failure == null, pairedTargetLadder.Failure);
        }

        private sealed class PairedTargetLadder
        {
            private readonly int startTick;
            private readonly string mode;
            private long session;
            private IEnumerator<Wait> trial;
            private Until waiting;
            private bool finished;
            internal bool Finished => Volatile.Read(ref finished);
            internal string Failure { get; private set; }

            internal PairedTargetLadder(int startTick, string mode)
            {
                Runner.Require(startTick > 0, "the native fixture start tick must be positive");
                this.startTick = startTick;
                Runner.Require(mode == "attack" || mode == "group-flood" || mode == "assassins" || mode == "infantry", "unknown paired trial");
                this.mode = mode;
            }

            internal void Tick(int tick)
            {
                var mission = FrameworkPlugin.Missions.Current;
                if (Finished || mission?.Mode.IsRealMultiplayer != true || tick < startTick) return;
                try
                {
                    if (trial == null)
                    {
                        Runner.Require(tick == startTick, $"the native fixture missed its agreed start tick {startTick}");
                        session = mission.SessionId;
                        trial = RunTrials().GetEnumerator();
                    }
                    Runner.Require(mission.SessionId == session && tick - startTick < 2400,
                        "the paired ladder trials did not complete in the original mission within 2,400 ticks");
                    while (waiting == null || waiting.Condition())
                    {
                        if (!trial.MoveNext())
                        {
                            Complete();
                            return;
                        }
                        waiting = trial.Current as Until ?? throw new StepFailure("paired ladder waits must read simulation state");
                    }
                }
                catch (Exception error) { Complete(error.Message); }
            }

            private void Complete(string failure = null)
            {
                try { trial?.Dispose(); }
                finally
                {
                    trial = null;
                    Failure = failure;
                    Volatile.Write(ref finished, true);
                }
            }

            private IEnumerable<Wait> RunTrials()
            {
                const int host = 1, client = 2;
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.GetPlayerKeepId(host) > 0 && players.GetPlayerKeepId(client) > 0 &&
                    !players.IsAIPlayer(host) && !players.IsAIPlayer(client) && !players.IsPlayerAlliedTo(host, client),
                    "the paired mission needs two living hostile human players");
                PrepareRegressionWallReference(host);
                int NativeTick() => GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                foreach (Wait wait in ClosedWallFixture(NativeTick)) yield return wait;
                if (mode == "assassins")
                {
                    foreach (Wait wait in VerifyPairedAssassins(NativeTick)) yield return wait;
                    yield break;
                }
                foreach (Wait wait in PrepareTargetLadder(NativeTick, suspendEnemyAi: false)) yield return wait;
                if (mode == "group-flood")
                {
                    foreach (Wait wait in VerifyNativeGroupFlood(NativeTick)) yield return wait;
                    yield break;
                }
                if (mode == "infantry")
                {
                    foreach (Wait wait in VerifyPairedInfantry(NativeTick)) yield return wait;
                    yield break;
                }
                foreach (Wait wait in RegressionAttackTargetChangingRegion(false, NativeTick, paired: true)) yield return wait;
                foreach (Wait wait in RegressionAttackTargetChangingRegion(true, NativeTick, paired: true)) yield return wait;
                foreach (Wait wait in RegressionDetachLadder(null)) yield return wait;
            }

            // Run on the same simulation tick on both peers. No local selection or camera input.
            private static IEnumerable<Wait> VerifyPairedAssassins(Func<int> tick)
            {
                const int count = 200;
                int ground = RegressionRegion((west - 1, wallCenter.Y));
                int inside = RegressionRegion(wallCenter);
                var starts = GroupSquare(wallCenter, 24)
                    .Where(c => Chebyshev(c, wallCenter) >= 13 && IsFreeGround(c.X, c.Y) && RegressionRegion(c) == ground)
                    .OrderBy(c => Chebyshev(c, wallCenter)).ThenBy(c => c.X).ThenBy(c => c.Y).Take(count).ToArray();
                Runner.Require(starts.Length == count && ground != inside && IsFreeGround(wallCenter.X, wallCenter.Y),
                    "need 200 outside starts and a separate enclosed target");
                int victim = SpawnRegressionActor(enemy, wallCenter, eChimps.CHIMP_TYPE_SWORDSMAN);
                uint identity = ReadRegressionActorIdentity(victim);
                var actors = starts.Select(c => SpawnRegressionActor(owner, c, eChimps.CHIMP_TYPE_ARAB_ASSASIN)).ToArray();
                var globals = actors.ToDictionary(id => id, ReadRegressionActorIdentity);
                yield return new Until("all assassins and defender initialized", () => IsAlive(victim) && actors.All(IsAlive));
                AssignTargetLadderFixtureTribe(enemy, victim);
                SetGroupDefenderHealth(victim, identity, 10000000);
                int tribe = AssignTargetLadderFixtureTribe(owner, actors);
                Runner.Require(PathfindingShiftOrders.Tile(victim) == wallCenter &&
                    actors.All(id => RegressionRegion(PathfindingShiftOrders.Tile(id)) == ground),
                    "the target and every attacker must still be separated by the wall");
                var strikes = new HashSet<int>();
                using var damage = UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(e =>
                {
                    if (e.Phase == EventHookPhase.Post && e.DamagedUnitId == victim && globals.ContainsKey(e.AttackingUnitId))
                        strikes.Add(e.AttackingUnitId);
                });
                int issued = tick();
                GameTribeManagerAPI.Instance.IssueTargettedCommand(tribe, TribeAICommand.AttackUnit,
                    victim, unchecked((int)identity));
                var markers = new HashSet<(int X, int Y)>();
                var assignments = new List<string>();
                foreach (int id in actors)
                {
                    var order = ReadRegressionOrder(id, globals[id]);
                    var marker = ReadMassMember(id, globals[id], default).Marker;
                    Runner.Require(order.AIOrder == (int)TribeAICommand.AttackUnit && order.ContextTarget == identity &&
                        RegressionRegion(marker) == inside, $"wrong order or contact for {id} at {marker}");
                    markers.Add(marker);
                    assignments.Add($"{id}/{globals[id]}:{marker.X},{marker.Y}");
                }
                Runner.Require(markers.Count > 1, "all 200 attackers share one contact");
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={FrameworkPlugin.Missions.Current.SessionId} tick={issued} " +
                    $"label=assassin-contacts victim={victim}/{identity} unique={markers.Count} " + string.Join(" ", assignments));
                yield return new Until("individual strikes behind the wall", () => strikes.Count == count || tick() - issued >= 1800);
                Runner.Require(strikes.Count == count && IsRegressionActorAlive(victim, identity) &&
                    actors.All(id => ReadRegressionActorIdentity(id) == globals[id]),
                    $"only {strikes.Count}/{count} attackers hit the original target or actor identity changed");
                int finish = tick();
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={FrameworkPlugin.Missions.Current.SessionId} tick={finish} " +
                    $"label=assassin-strikes hits={strikes.Count} ids=" + string.Join(",", strikes.OrderBy(id => id)));
                yield return new Until("checksum interval after the last strike", () => tick() >= finish + 210);
            }

            // The types of LadderInfantry climb up and down and fall with the ladder; both peers must agree on every sample.
            private static IEnumerable<Wait> VerifyPairedInfantry(Func<int> tick)
            {
                var types = new[]
                {
                    eChimps.CHIMP_TYPE_SWORDSMAN, eChimps.CHIMP_TYPE_PIKEMAN, eChimps.CHIMP_TYPE_ARAB_SLAVE, eChimps.CHIMP_TYPE_ARAB_BOW,
                    eChimps.CHIMP_TYPE_MONK, eChimps.CHIMP_TYPE_LADDERMAN
                };
                var wall = targetLadderWall;
                int crest = RegressionRegion(wall), ground = RegressionRegion((wall.X - 2, wall.Y));
                var starts = Enumerable.Range(5, 10).SelectMany(dx => Enumerable.Range(-4, 9).Select(dy => (X: wall.X - dx, Y: wall.Y + dy)))
                    .Where(tile => IsFreeGround(tile.X, tile.Y) && RegressionRegion(tile) == ground).Take(types.Length).ToArray();
                Runner.Require(starts.Length == types.Length && ground != crest, "the climbers need free ground below a detached wall");
                var actors = types.Select((type, i) => SpawnRegressionActor(enemy, starts[i], type)).ToArray();
                var globals = actors.Select(ReadRegressionActorIdentity).ToArray();
                yield return new Until("all climbers initialized", () => actors.All(IsAlive));
                for (int i = 0; i < types.Length; i++)
                    Runner.Require(LadderPermitted(actors[i], globals[i], types[i]), types[i] + " has no ladder permission");
                int tribe = AssignTargetLadderFixtureTribe(enemy, actors);
                var climbed = new HashSet<int>();
                var fell = new HashSet<int>();
                int sampled = 0;
                bool Sample(Func<bool> done)
                {
                    var states = actors.Select((id, i) => ReadClimber(id, globals[i])).ToArray();
                    for (int i = 0; i < states.Length; i++)
                    {
                        if (states[i].State == ClimbState) climbed.Add(i);
                        if (states[i].State == LadderFallState || states[i].State == FallState) fell.Add(i);
                    }
                    if (tick() >= sampled + 20)
                    {
                        sampled = tick();
                        AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={FrameworkPlugin.Missions.Current.SessionId} tick={sampled} " +
                            "label=infantry-climb " + string.Join(" ", states.Select(state => state.Text)));
                    }
                    return done();
                }
                int limit = tick() + 1000;
                Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe, wall.X, wall.Y,
                    tribeMoveType: TribeMoveType.DefaultInSync), "the group refused the ladder approach");
                bool OnCrest(int i) => IsRegressionActorAlive(actors[i], globals[i]) && RegressionRegion(PathfindingShiftOrders.Tile(actors[i])) == crest;
                yield return new Until("every climber stands on the wall", () => Sample(() =>
                    tick() >= limit || Enumerable.Range(0, types.Length).All(OnCrest)));
                var missing = Enumerable.Range(0, types.Length).Where(i => !OnCrest(i) || !climbed.Contains(i)).Select(i => types[i].ToString()).ToArray();
                Runner.Require(missing.Length == 0, "not on the wall over the ladder: " + string.Join(", ", missing));
                Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe, starts[0].X, starts[0].Y,
                    tribeMoveType: TribeMoveType.DefaultInSync), "the group refused the way down");
                limit = tick() + 600;
                yield return new Until("one climber is down and another one is on the ladder", () => Sample(() => tick() >= limit ||
                    actors.Where((id, i) => IsRegressionActorAlive(id, globals[i])).Any(id => RegressionRegion(PathfindingShiftOrders.Tile(id)) == ground) &&
                    actors.Select((id, i) => ReadClimber(id, globals[i])).Any(state => state.State == ClimbState && state.Progress > 10 && state.Progress < 80)));
                Runner.Require(tick() < limit, "nobody came down the ladder");
                foreach (Wait wait in RegressionDetachLadder(null)) yield return wait;
                limit = tick() + 210;
                yield return new Until("the fall and a later checksum tick elapsed", () => Sample(() => tick() >= limit));
                Runner.Require(fell.Count > 0 && fell.All(i => !IsRegressionActorAlive(actors[i], globals[i])),
                    "a climber did not fall and die with the ladder: " + string.Join(", ", fell.Select(i => types[i].ToString())));
                AcceptLog.Info("LADDER_INFANTRY_PAIRED fell=" + string.Join(",", fell.Select(i => types[i].ToString())));
            }

            private static unsafe (int State, int Progress, string Text) ReadClimber(int id, uint global)
            {
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != global) return (0, 0, id + ":gone");
                int state = unit->r_AIState, progress = unchecked((short)unit->N000000BE);
                return (state, progress, $"{id}/{global}:{state:X}@{unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}" +
                    $"/{progress}/{unit->N000000FE:X}/{unit->r_SpriteAnimationGroup:X}:{unit->r_AnimationFrame}");
            }

            private static IEnumerable<Wait> VerifyNativeGroupFlood(Func<int> tickSource)
            {
                const int count = 16;
                var wall = targetLadderWall;
                int crest = RegressionRegion(wall);
                int ground = RegressionRegion((wall.X - 2, wall.Y));
                var positions = new List<(int X, int Y)>();
                for (int x = wall.X - 5; x >= wall.X - 14 && positions.Count < count; x--)
                    for (int y = wall.Y - 4; y <= wall.Y + 4 && positions.Count < count; y++)
                        if (IsFreeGround(x, y) && RegressionRegion((x, y)) == ground) positions.Add((x, y));
                Runner.Require(positions.Count == count && ground != crest, "the group needs 16 ground starts below a detached nine-tile wall");
                var actors = positions.Select(tile => SpawnRegressionActor(enemy, tile, eChimps.CHIMP_TYPE_ARCHER)).ToArray();
                var identities = actors.Select(ReadRegressionActorIdentity).ToArray();
                yield return new Until("all archers initialized", () => actors.All(IsAlive));
                int tribe = AssignTargetLadderFixtureTribe(enemy, actors);
                Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe, wall.X, wall.Y,
                    tribeMoveType: TribeMoveType.DefaultInSync), "the native group refused the slotless ladder approach");
                var results = actors.Select((id, i) => ReadGroupFloodAssignment(id, identities[i], crest)).ToArray();
                long session = FrameworkPlugin.Missions.Current.SessionId;
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tickSource()} label=native-ladder-group-orders " +
                    string.Join(" ", results));
                int until = tickSource() + 210;
                yield return new Until("one archer climbs and subsequent native checksum tick elapses", () =>
                    tickSource() >= until && actors.Select((id, i) => ReadRegressionOrder(id, identities[i]).Position)
                        .Any(tile => RegressionRegion(tile) == crest));
            }

            private static unsafe string ReadGroupFloodAssignment(int id, uint global, int crest)
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global,
                    $"archer {id}/{global} no longer exists");
                var target = ((int)unit->r_AttackMoveToTargetTileX, (int)unit->r_AttackMoveToTargetTileY);
                // Native +0x93A and +0x932 are relative to the unit manager plus the ID stride. The typed unit starts at +0x65C.
                short key = *(short*)((byte*)unit + 0x2DE), fallback = *(short*)((byte*)unit + 0x2D6);
                Runner.Require(RegressionRegion(target) == crest && key == fallback,
                    $"archer {id}/{global} has target {target} or distance {key} outside the native flood contract (expected {fallback})");
                return $"{id}/{global}:{target}:{key}";
            }
        }
    }
}
