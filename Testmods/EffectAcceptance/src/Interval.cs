using System;
using System.Collections.Generic;
using APIShared.Automation;
using APIShared.Modifiers;
using APIShared.Units;
using BepInEx.Logging;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Projectiles;
using SHCDESE.Interop;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private static UnitVariantRegistration timedVariant;
        private static Action<int> intervalTick;

        private static bool MarkTimed(int id)
        {
            Require(GameEffects.TryGet(EffectDomain.Unit, id, out var before), "Untracked archer.");
            Require(timedVariant.TryMark(id, before.GlobalId, out string reason), reason);
            GameEffects.Refresh(before);
            return true;
        }

        private sealed class CycleSample
        {
            internal int Slot, Phase, Frame, At;
            private bool observedBoundary;
            internal readonly int[] Steps = new int[3];
            internal readonly List<int> Shots = new List<int>();

            internal unsafe void Observe(int tick, bool slow)
            {
                Require(GameUnitManagerAPI.Instance.TryGetUnitById(Slot, out var u) && u != null, "Lost crossbowman.");
                int phase = u->r_AIState, frame = (int)u->r_AnimationTimer;
                if (Phase == phase && Frame == frame) return;
                // Sampling can start mid-frame. Time only consecutive observed
                // advances in one phase, after the preceding action's delay.
                bool advanced = phase == Phase && frame == Frame + 1;
                if (observedBoundary && advanced && phase >= 4 && phase <= 6 && Frame >= 2)
                {
                    int expected = slow && phase != 5 ? 6 : 3;
                    Require(tick - At == expected, $"slot={Slot} phase={phase} frame={frame} delta={tick - At} expected={expected}");
                    Steps[phase - 4]++;
                }
                observedBoundary = advanced;
                Phase = phase;
                Frame = frame;
                At = tick;
            }

            internal bool Covered => Steps[0] >= 10 && Steps[1] >= 2 && Steps[2] >= 5;
            public override string ToString() => $"steps={string.Join("/", Steps)} shots={string.Join("/", Shots)}";
        }

        private static IEnumerable<AutomationWait> Cycle(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            var normal = new CycleSample();
            var timed = new CycleSample();
            var resumed = new CycleSample();
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.Current.For(A).TryApply("protect", EffectCatalog.Incoming,
                    new EffectTarget(domain: EffectDomain.Unit), 0m), "Cannot protect targets.");
                normal.Slot = Spawn(saved.Owner, -2, eChimps.CHIMP_TYPE_XBOWMAN);
                resumed.Slot = timed.Slot = Spawn(saved.Owner, 0, eChimps.CHIMP_TYPE_XBOWMAN);
                return true;
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () => MarkTimed(timed.Slot));
            yield return run.WaitForTicks(mission, 3);
            int now = 0, opponent = 0;
            string error = null;
            var active = timed;
            using (ProjectileR3EventHooks.OnProjectileSpawn.Observable.Subscribe(e =>
            {
                if (e.Phase != EventHookPhase.Post || e.ReturnValue <= 0) return;
                if (e.SourceUnitId == normal.Slot) normal.Shots.Add(now);
                if (e.SourceUnitId == timed.Slot) active.Shots.Add(now);
            }))
            {
                try
                {
                    run.InSimulation(mission, () =>
                    {
                        var session = GameEffects.Current;
                        Require(GameEffects.TryGet(EffectDomain.Unit, timed.Slot, out var variant) &&
                            session.TryInspect(variant, EffectCatalog.RangedReloadFrameInterval, out var reload) &&
                            reload.Calculated == 6, "Lost cycle after load.");
                        Require(session.For(B).TryApply("aim", EffectCatalog.RangedAimFrameInterval,
                            new EffectTarget(variant), .5m), "Cannot combine aim and cycle.");
                        Require(GameEffects.TryGet(EffectDomain.Unit, archer, out var enemy) &&
                            enemy.Owner != saved.Owner && enemy.Owner > 0, "No opponent.");
                        opponent = enemy.Owner;
                        Spawn(opponent, 10, eChimps.CHIMP_TYPE_ARCHER);
                        intervalTick = tick =>
                        {
                            if (error != null) return;
                            try
                            {
                                now = tick;
                                normal.Observe(tick, false);
                                if (active == timed && timed.Shots.Count >= 2)
                                {
                                    Require(session.For(A).TryRemove("cycle") && session.For(B).TryRemove("aim"),
                                        "Cannot remove cycle and aim.");
                                    active = resumed;
                                }
                                active.Observe(tick, active == timed);
                            }
                            catch (Exception ex) { error = ex.ToString(); }
                        };
                        return true;
                    });
                    for (int i = 0; i < 32; ++i)
                    {
                        yield return run.WaitForTicks(mission, 50);
                        if (run.InSimulation(mission, () =>
                        {
                            if (error != null || resumed.Shots.Count >= 2) return true;
                            // The AI can recall its archers. Keep a fresh target near
                            // the pair for the entire four-shot observation window.
                            if ((i + 1) % 4 == 0) Spawn(opponent, 8, eChimps.CHIMP_TYPE_ARCHER);
                            return false;
                        })) break;
                    }
                    run.InSimulation(mission, () =>
                    {
                        log.LogInfo($"ATTACK_CYCLE normal={normal} timed={timed} resumed={resumed}");
                        Require(error == null, error);
                        Require(normal.Covered && timed.Covered && resumed.Covered &&
                            normal.Shots.Count >= 2 && timed.Shots.Count == 2 && resumed.Shots.Count >= 2,
                            "Incomplete crossbow cycles.");
                        int slow = timed.Shots[1] - timed.Shots[0];
                        Require(slow > normal.Shots[1] - normal.Shots[0] &&
                            slow > resumed.Shots[1] - resumed.Shots[0], "No change in shot spacing.");
                        return true;
                    });
                }
                finally { run.InSimulation(mission, () => { intervalTick = null; return true; }); }
            }
        }

        private sealed class FrameSample
        {
            internal int Slot, Frame, At, Steps, Shots, Launch;
            internal bool InAction;
            internal unsafe int Advance(int tick)
            {
                Require(GameUnitManagerAPI.Instance.TryGetUnitById(Slot, out var u) && u != null, "Lost archer.");
                if (u->r_AIState != 6) { InAction = false; return 0; }
                int next = (int)u->r_AnimationTimer;
                if (InAction && next == Frame) return 0;
                int delta = InAction && next == Frame + 1 ? tick - At : 0;
                InAction = true; Frame = next; At = tick;
                if (delta > 0) Steps++;
                return delta;
            }
        }

        private static unsafe (uint, ushort, ushort) Flight(int id)
        {
            Require(GameProjectileManagerAPI.Instance.TryGetProjectileById(id, out var p) && p != null, "Lost arrow.");
            return (p->r_GlobalId, p->r_InitialVelocityMagnitude, p->r_FiringAngle);
        }

        private static IEnumerable<AutomationWait> Interval(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            var normal = new FrameSample();
            var timed = new FrameSample();
            run.InSimulation(mission, () =>
            {
                normal.Slot = Spawn(saved.Owner, -2, eChimps.CHIMP_TYPE_ARCHER);
                timed.Slot = Spawn(saved.Owner, 0, eChimps.CHIMP_TYPE_ARCHER);
                return true;
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () => MarkTimed(timed.Slot));
            yield return run.WaitForTicks(mission, 3);
            int slow = 0, fast = 0, restored = 0, stage = 0;
            (uint, ushort, ushort) flight = default;
            string error = null;
            var key = EffectCatalog.RangedAttackFrameInterval;
            using (ProjectileR3EventHooks.OnProjectileSpawn.Observable.Subscribe(e =>
            {
                if (e.Phase != EventHookPhase.Post || e.ReturnValue <= 0) return;
                var sample = e.SourceUnitId == timed.Slot ? timed : e.SourceUnitId == normal.Slot ? normal : null;
                if (sample == null) return;
                sample.Shots++;
                sample.Launch = (int)e.ReturnValue;
            }))
            {
                try
                {
                    run.InSimulation(mission, () =>
                    {
                        Require(GameEffects.TryGet(EffectDomain.Unit, timed.Slot, out var variant) &&
                            variant.Type.Equals(GameEffects.UnitVariant(Guid, "timed-archer")), "Missing variant.");
                        Require(GameEffects.Current.TryInspect(variant, key, out var breakdown) &&
                            breakdown.Calculated == 6, "Lost interval at load.");
                        Require(GameEffects.TryGet(EffectDomain.Unit, archer, out var enemy), "Lost AI archer.");
                        int opponent = enemy.Owner;
                        Require(opponent != saved.Owner && opponent > 0, "No opponent.");
                        Spawn(opponent, 10, eChimps.CHIMP_TYPE_ARCHER);
                        intervalTick = tick =>
                        {
                            if (error != null) return;
                            try
                            {
                                int ordinary = normal.Advance(tick);
                                Require(ordinary == 0 || ordinary == 3, "Ordinary delta " + ordinary);
                                int delta = timed.Advance(tick);
                                if (stage == 0 && delta != 0 && timed.Frame >= 3)
                                {
                                    Require(delta == 6, "Slow delta " + delta);
                                    if (++slow == 3)
                                    {
                                        Require(GameEffects.Current.For(B).TryApply("quick", key,
                                            new EffectTarget(variant), .2m), "Individual interval.");
                                        stage = 1;
                                    }
                                }
                                else if (stage == 1 && delta == 1) fast++;
                                if (stage == 1 && timed.Shots != 0)
                                {
                                    Require(fast >= 4 && timed.Shots == 1, "Missing fast steps " + fast);
                                    flight = Flight(timed.Launch);
                                    Require(GameEffects.Current.For(A).TryRemove("draw") &&
                                        GameEffects.Current.For(B).TryRemove("quick"), "Removal failed.");
                                    stage = 2;
                                }
                                else if (stage == 2)
                                {
                                    Require(Flight(timed.Launch) == flight, "Launch parameters changed.");
                                    stage = 3;
                                }
                                else if (stage == 3 && delta == 3) restored++;
                            }
                            catch (Exception ex) { error = ex.ToString(); }
                        };
                        return true;
                    });
                    yield return run.WaitForTicks(mission, 165);
                    run.InSimulation(mission, () =>
                    {
                        log.LogInfo($"FRAME_INTERVAL slow={slow} fast={fast} restored={restored} normal={normal.Steps} shots={timed.Shots}/{normal.Shots} arrow={flight}");
                        Require(error == null, error);
                        Require(restored >= 3 && normal.Steps >= 8 && normal.Shots > 0 && timed.Shots > 0,
                            "Incomplete ranged cycle.");
                        return true;
                    });
                }
                finally { run.InSimulation(mission, () => { intervalTick = null; return true; }); }
            }
        }
    }
}
