using System;
using System.Collections.Generic;
using R3;
using SHCDESE.EventAPI;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        internal static void RegisterBaselineMovingTargetSteps()
        {
            Runner.Register("PathfindingBaseline.PreservedTargetTransition", PreservedTargetTransition);
        }

        private static IEnumerable<Wait> PreservedTargetTransition(Step step)
        {
            string kind = step.Arg(0, "attack");
            Runner.Require(kind == "control" || kind == "attack", "expected control or attack");
            Runner.Require(UiAcceptancePlugin.Missions.Current != null &&
                !UiAcceptancePlugin.Missions.Current.Mode.IsRealMultiplayer,
                "the preserved-target baseline is a local preparation; run the existing paired fixture separately");
            return RegressionAttackTargetChangingRegion(kind == "attack", ReadLocalEngineTick, paired: false,
                preserveDefender: true);
        }

        private static BaselineMovingTargetLifetime PreserveBaselineMovingTarget(int target, uint global)
        {
            lock (HuntSteps.Engine())
            {
                Runner.Require(IsRegressionActorAlive(target, global), "the preserved target identity must be initialized");
                // This is a disposable fixture actor, never a user's unit. Keep real damage for the
                // first contact; the health reserve prevents early death before that contact is proved.
                SetMovingAttackFixtureHealth(target, global);
                AcceptLog.Info($"PATHFINDING_BASELINE_TARGET_HEALTH actor={target}/{global} hp={ObserveAttackTarget(target, global).Health}");
                return new BaselineMovingTargetLifetime(target, global, UiAcceptancePlugin.Missions.Current.SessionId);
            }
        }

        private sealed class BaselineMovingTargetLifetime : IDisposable
        {
            private readonly IDisposable melee;
            private bool contact;
            internal int BlockedAfterContact { get; private set; }

            internal BaselineMovingTargetLifetime(int target, uint global, long session)
            {
                // Reuse the Extender's published damage observation; no native detour or stat polling.
                melee = UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Pre || args.DamagedUnitId != target) return;
                    lock (HuntSteps.Engine())
                    {
                        if (!contact || UiAcceptancePlugin.Missions.Current?.SessionId != session ||
                            !IsRegressionActorAlive(target, global)) return;
                        args.SkipOriginalFunction = true;
                        BlockedAfterContact++;
                    }
                });
            }

            // Called only after the existing observer proved an actual health decrease of the same
            // identity, with source and defender on the crest. Suppressed damage is never contact proof.
            internal void RecordContact() => contact = true;
            public void Dispose() => melee.Dispose();
        }
    }
}
