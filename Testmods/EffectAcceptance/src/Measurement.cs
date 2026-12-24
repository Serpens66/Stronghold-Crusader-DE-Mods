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
