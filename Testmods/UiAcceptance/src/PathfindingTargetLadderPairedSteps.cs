using System;
using System.Collections.Generic;
using System.Threading;
using APIShared.Simulation;
using SHCDESE.API;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private static PairedTargetLadder pairedTargetLadder;

        private static IEnumerable<Wait> ArmPairedTargetLadder(Step step)
        {
            Runner.Require(UiAcceptancePlugin.Missions.Current == null && pairedTargetLadder == null,
                "arm the ladder comparison once before the paired mission starts");
            pairedTargetLadder = new PairedTargetLadder(step.Int(0));
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "paired-target-ladder",
                pairedTargetLadder.Tick, out string reason, 900), reason);
            yield break;
        }

        private static IEnumerable<Wait> WaitPairedTargetLadder(Step step)
        {
            Runner.Require(pairedTargetLadder != null && UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer == true,
                "the ladder comparison requires two connected human peers");
            yield return new Until("both ladder trials complete on native map ticks", () => pairedTargetLadder.Finished);
            Runner.Require(pairedTargetLadder.Failure == null, pairedTargetLadder.Failure);
        }

        private sealed class PairedTargetLadder
        {
            private readonly int startTick;
            private long session;
            private IEnumerator<Wait> trial;
            private Until waiting;
            private bool finished;
            internal bool Finished => Volatile.Read(ref finished);
            internal string Failure { get; private set; }

            internal PairedTargetLadder(int startTick)
            {
                Runner.Require(startTick > 0, "the native fixture start tick must be positive");
                this.startTick = startTick;
            }

            internal void Tick(int tick)
            {
                var mission = UiAcceptancePlugin.Missions.Current;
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

            private static IEnumerable<Wait> RunTrials()
            {
                const int host = 1, client = 2;
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.GetPlayerKeepId(host) > 0 && players.GetPlayerKeepId(client) > 0 &&
                    !players.IsAIPlayer(host) && !players.IsAIPlayer(client) && !players.IsPlayerAlliedTo(host, client),
                    "the paired mission needs two living hostile human players");
                PrepareRegressionWallReference(host);
                int NativeTick() => GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                foreach (Wait wait in ClosedWallFixture(NativeTick)) yield return wait;
                foreach (Wait wait in PrepareTargetLadder(NativeTick, suspendEnemyAi: false)) yield return wait;
                foreach (Wait wait in RegressionAttackTargetChangingRegion(false, NativeTick, paired: true)) yield return wait;
                foreach (Wait wait in RegressionAttackTargetChangingRegion(true, NativeTick, paired: true)) yield return wait;
                foreach (Wait wait in RegressionDetachLadder(null)) yield return wait;
            }
        }
    }
}
