using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using APIShared;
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
            private readonly bool groupFlood;
            private readonly IEnumerator<bool> siege;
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
                groupFlood = mode == "group-flood";
                bool ai = mode == "siege" || mode == "post" || mode == "building" || mode == "chain";
                Runner.Require(groupFlood || ai || mode == "attack", "unknown paired trial");
                if (ai)
                {
                    var fixture = Type.GetType("SlotlessLadder.LadderAcceptanceFixture, SlotlessLadder", true);
                    siege = (IEnumerator<bool>)fixture.GetMethod("PreparePairedSiege").Invoke(null,
                        new object[] { new Action<string>(line => AcceptLog.Info(line)), mode });
                }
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
                    Runner.Require(mission.SessionId == session && tick - startTick < (siege != null ? 13000 : 2400),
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
                if (siege != null)
                {
                    using (siege)
                        yield return new Until("AI storm and follow-up ticks", () => !siege.MoveNext());
                    yield break;
                }
                const int host = 1, client = 2;
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.GetPlayerKeepId(host) > 0 && players.GetPlayerKeepId(client) > 0 &&
                    !players.IsAIPlayer(host) && !players.IsAIPlayer(client) && !players.IsPlayerAlliedTo(host, client),
                    "the paired mission needs two living hostile human players");
                PrepareRegressionWallReference(host);
                int NativeTick() => GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                foreach (Wait wait in ClosedWallFixture(NativeTick)) yield return wait;
                foreach (Wait wait in PrepareTargetLadder(NativeTick, suspendEnemyAi: false)) yield return wait;
                if (groupFlood)
                {
                    foreach (Wait wait in VerifyNativeGroupFlood(NativeTick)) yield return wait;
                    yield break;
                }
                foreach (Wait wait in RegressionAttackTargetChangingRegion(false, NativeTick, paired: true)) yield return wait;
                foreach (Wait wait in RegressionAttackTargetChangingRegion(true, NativeTick, paired: true)) yield return wait;
                foreach (Wait wait in RegressionDetachLadder(null)) yield return wait;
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
