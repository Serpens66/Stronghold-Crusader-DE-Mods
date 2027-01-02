using System;
using System.Collections.Generic;
using System.IO;
using APIShared;
using APIShared.Modifiers;
using SHCDESE.API.LowLevel;
using APIShared.Automation;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        // These two callbacks bracket the HP service at order 500. No game work or logging
        // inside the measurement window. Record the whole interval including event dispatch.
        private static long begin;
        private static int beginTick, samples;
        private static readonly long[] costs = new long[512];
        private static bool InstallTimer() =>
            APIShared.Simulation.SimulationTickEvents.TryRegister(Guid, "begin-cost", tick =>
            {
                beginTick = tick;
                begin = System.Diagnostics.Stopwatch.GetTimestamp();
            }, out failure, 499) &&
            APIShared.Simulation.SimulationTickEvents.TryRegister(Guid, "end-cost", tick =>
            {
                long end = System.Diagnostics.Stopwatch.GetTimestamp();
                if (beginTick == tick && samples < costs.Length) costs[samples++] = end - begin;
            }, out failure, 501);

        private static IEnumerable<AutomationWait> Endurance(AutomationRun run, ManualLogSource log, bool control)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int id = run.InSimulation(mission, () => Spawn(player, -30, eChimps.CHIMP_TYPE_SWORDSMAN));
            yield return run.WaitForTicks(mission, 8);
            foreach (int count in new[] { 0, 1, 3, 5, 50 })
            {
                var target = default(EffectSubject);
                int max = run.InSimulation(mission, () =>
                {
                    if (control) return 25000;
                    Require(GameEffects.TryGet(EffectDomain.Unit, id, out target), "Missing subject.");
                    var handle = GameEffects.Current.For(A);
                    decimal factor = 1;
                    for (int i = 0; i < count; i++)
                    {
                        Require(handle.TryApply("factor" + i, EffectCatalog.MaximumHealth, new EffectTarget(target), 1.01m),
                            "Endurance registration failed.");
                        factor *= 1.01m;
                    }
                    return (int)Math.Round(factor * 25000, MidpointRounding.AwayFromZero);
                });
                yield return run.WaitForTicks(mission, 5);
                run.InSimulation(mission, () => { samples = 0; return true; });
                yield return run.WaitForTicks(mission, costs.Length + 2);
                run.InSimulation(mission, () =>
                {
                    Require(samples == costs.Length, "Incomplete interval.");
                    CheckDisplay(id, max, max, 100);
                    Array.Sort(costs);
                    double ns = 1e9 / System.Diagnostics.Stopwatch.Frequency;
                    int bytes = control ? 0 : GameEffects.Current.Capture().Length;
                    log.LogInfo($"Tick window control={control} series={count} medianNs={costs[256]*ns:F0} p95Ns={costs[486]*ns:F0} archive={bytes} hp={max}");
                    if (!control)
                    {
                        var handle = GameEffects.Current.For(A);
                        for (int i = count - 1; i >= 0; i--)
                            Require(handle.TryRemove("factor" + i), "Endurance removal failed.");
                    }
                    return true;
                });
                yield return run.WaitForTicks(mission, 4);
                run.InSimulation(mission, () => { CheckDisplay(id, 25000, 25000, 100); return true; });
            }
        }

        private static unsafe void CheckDisplay(int id, int maximum, int current, int percent)
        {
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(id, out var u) && u != null, "Missing display subject.");
            Require(u->r_MaxHealth == maximum && u->r_CurrentHealth == current &&
                u->r_CurrentHealthPercentage == percent && u->r_HealthBarBlocks == percent / 10,
                $"Display {u->r_CurrentHealth}/{u->r_MaxHealth} {u->r_CurrentHealthPercentage}% {u->r_HealthBarBlocks} blocks");
        }

        private static unsafe void Injure(int id)
        {
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(id, out var unit) && unit != null, "Missing subject.");
            unit->r_CurrentHealth = 90000;
        }

        private static IEnumerable<AutomationWait> Providers(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int id = run.InSimulation(mission, () => Spawn(player, -30, eChimps.CHIMP_TYPE_SWORDSMAN));
            yield return run.WaitForTicks(mission, 5);
            var alpha = new EffectKey("EffectAlpha", "group");
            var beta = new EffectKey("EffectBeta", "group");
            EffectSubject subject = default;
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, id, out subject), "Missing provider target.");
                var effects = GameEffects.Current.GetActive(subject);
                Require(effects.Length == 2 && effects[0].Definition.Equals(alpha) && effects[1].Definition.Equals(beta),
                    "Unexpected independent providers.");
                CheckDisplay(id, 150000, 150000, 100);
                Injure(id);
                Require(GameEffects.Current.For(alpha).TryRemove("group"), "First provider failed.");
                return true;
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                CheckDisplay(id, 75000, 45000, 60);
                Require(GameEffects.Current.For(beta).TryRemove("group"), "Second provider failed.");
                return true;
            });
            yield return run.WaitForTicks(mission, 4);
            for (int cycle = 0; cycle < 100; cycle++)
            {
                run.InSimulation(mission, () =>
                {
                    CheckDisplay(id, 25000, 15000, 60);
                    Require(GameEffects.Current.For(A).TryApply("cycle", EffectCatalog.MaximumHealth,
                        new EffectTarget(subject), 1.01m), "Repeated application failed.");
                    return true;
                });
                yield return run.WaitForTicks(mission, 3);
                run.InSimulation(mission, () =>
                {
                    CheckDisplay(id, 25250, 15150, 60);
                    Require(GameEffects.Current.For(A).TryRemove("cycle"), "Repeated removal failed.");
                    return true;
                });
                yield return run.WaitForTicks(mission, 3);
            }
            run.InSimulation(mission, () =>
            {
                CheckDisplay(id, 25000, 15000, 60);
                Require(GameEffects.Current.GetActive(subject).Length == 0, "Leaked effect.");
                return true;
            });
            log.LogInfo("PROVIDERS 150000 -> 75000 -> 25000. 100 cycles, 60%, 6 blocks.");
        }

        private static IEnumerable<AutomationWait> Measure(AutomationRun run, ManualLogSource log, bool baseline)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int target = run.InSimulation(mission, () => Spawn(player, 0, eChimps.CHIMP_TYPE_SWORDSMAN));
            int attacker = run.InSimulation(mission, () =>
            {
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
                    if (p != player && GamePlayerManagerAPI.Instance.IsPlayerIdValid(p) && GamePlayerManagerAPI.Instance.IsAIPlayer(p))
                        return Spawn(p, 30, eChimps.CHIMP_TYPE_ARCHER);
                throw new InvalidOperationException("No AI attacker.");
            });
            yield return run.WaitForTicks(mission, 6);
            run.InSimulation(mission, () => { MeasureHits(target, attacker, baseline, log); return true; });
        }

        private static unsafe void MeasureHits(int target, int attacker, bool baseline, ManualLogSource log)
        {
            var api = GameUnitManagerAPI.Instance;
            Require(api.TryGetUnitById(target, out var u) && u != null && u->r_CurrentHealth == 25000, "Wrong benchmark target.");
            var counter = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
            Func<long> allocated = counter == null ? null : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), counter);
            if (allocated != null)
            {
                long beforeProbe = allocated();
                var probe = new byte[16384];
                long delta = allocated() - beforeProbe;
                GC.KeepAlive(probe);
                if (delta < probe.Length) allocated = null;
            }
            for (int i = 0; i < 16; i++) api.DamageUnitMelee(attacker, target, 5);
            Require(u->r_CurrentHealth == 24920, "Unexpected control damage.");
            EffectSubject subject = default;
            if (!baseline) Require(GameEffects.TryGet(EffectDomain.Unit, target, out subject), "No benchmark identity.");
            var timer = new System.Diagnostics.Stopwatch();
            const int samples = 64;
            foreach (int count in new[] { 0, 1, 3, 5, 50 })
            {
                EffectHandle handle = baseline ? null : GameEffects.Current.For(A);
                if (!baseline) for (int i = 0; i < count; i++)
                    Require(handle.TryApply("perf" + i, EffectCatalog.Incoming, new EffectTarget(subject), 1.01m), "Factor failed.");
                int loss = baseline || count < 50 ? 5 : 8;
                uint before = u->r_CurrentHealth;
                api.DamageUnitMelee(attacker, target, 5);
                long[] timings = new long[5];
                long bytes = allocated?.Invoke() ?? 0;
                for (int pass = 0; pass < timings.Length; pass++)
                {
                    timer.Restart();
                    for (int i = 0; i < samples; i++) api.DamageUnitMelee(attacker, target, 5);
                    timer.Stop();
                    timings[pass] = timer.ElapsedTicks;
                }
                int hits = timings.Length * samples;
                bytes = allocated == null ? -1 : (allocated() - bytes) / hits;
                Array.Sort(timings);
                long ns = (long)(timings[2] * 1e9 / System.Diagnostics.Stopwatch.Frequency / samples);
                log.LogInfo($"Native costs baseline={baseline} count={count} ns={ns} bytes={bytes} loss={before - u->r_CurrentHealth}");
                Require(before - u->r_CurrentHealth == loss * (hits + 1), "Incorrect repeated melee damage.");
                if (!baseline) for (int i = 0; i < count; i++) Require(handle.TryRemove("perf" + i), "Leaked factor.");
            }
        }
    }
}
