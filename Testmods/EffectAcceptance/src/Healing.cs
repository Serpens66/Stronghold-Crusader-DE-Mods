using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Automation;
using APIShared.Modifiers;
using BepInEx.Logging;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private static IEnumerable<AutomationWait> Healing(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int player = saved.Owner;
            const eChimps patientType = eChimps.CHIMP_TYPE_SWORDSMAN;
            var units = GameUnitManagerAPI.Instance;
            int patient = run.InSimulation(mission, () => Spawn(player, 0, patientType));
            int healer = run.InSimulation(mission, () => Spawn(player, 1, eChimps.CHIMP_TYPE_BEDOUIN_HEALER));
            yield return run.WaitForTicks(mission, 5);
            int permanent = run.InSimulation(mission, () => units.GetBedouinHeal(patientType));
            int pulses = 0, amount = -1, before = 0, after = 0;
            using (UnitR3EventHooks.OnUnitHealByBedouinHealer.Observable.Subscribe(e =>
            {
                if (e.Phase != EventHookPhase.Pre || e.HealerUnitId != healer || e.HealedUnitId != patient) return;
                if (pulses++ == 0) { amount = e.Heal; before = units.GetCurrentHealth(patient); }
            }))
            {
                try
                {
                    for (int stage = 0; stage < 4; stage++)
                    {
                        int expected = new[] { 7, 0, 3, 5 }[stage];
                        Require(run.InSimulation(mission, () =>
                        {
                            Require(GameEffects.TryGet(EffectDomain.Unit, healer, out var source), "Healer unavailable.");
                            Require(GameEffects.TryGet(EffectDomain.Unit, patient, out var target), "Patient unavailable.");
                            var effects = GameEffects.Current.For(A);
                            if (stage == 0)
                            {
                                units.SetBedouinHeal(patientType, 9);
                                Require(GameEffects.Current.Evaluate(source, EffectCatalog.HealingGiven, 10) == 5 &&
                                    effects.TryApply("recipient", EffectCatalog.HealingReceived, new EffectTarget(target), 1.5m),
                                    "Could not apply healing effects.");
                            }
                            if (stage == 1) Require(effects.TryUpdate("recipient", 0m), "Block healing.");
                            if (stage == 2) Require(effects.TryRemove("giver") && effects.TryUpdate("recipient", 2m), "Remove giver.");
                            if (stage == 3)
                            {
                                Require(effects.TryRemove("recipient"), "Remove recipient.");
                                units.SetBedouinHeal(patientType, 5);
                            }
                            pulses = 0;
                            amount = -1;
                            int maximum = units.GetMaxHealth(patient);
                            Require(maximum > 30, "Patient health too small.");
                            units.SetCurrentHealth(patient, maximum - (stage == 2 ? 3 : 30));
                            return true;
                        }), "Setup healing pulse.");
                        yield return AutomationWait.Until("native healing pulse", () =>
                            run.InSimulation(mission, () =>
                            {
                                if (pulses == 0) return false;
                                after = units.GetCurrentHealth(patient);
                                return true;
                            }));
                        log.LogInfo($"HEAL phase={stage} pulses={pulses} amount={amount} hp={before}->{after}");
                        Require(amount == expected && after - before == expected, "Unexpected healing pulse.");
                    }
                }
                finally { run.InSimulation(mission, () => { units.SetBedouinHeal(patientType, permanent); return true; }); }
            }
            foreach (var wait in HealingPair(run, log, healer, patient)) yield return wait;
        }

        private static IEnumerable<AutomationWait> HealingPair(AutomationRun run, ManualLogSource log,
            int first, int patient)
        {
            var mission = run.CurrentMission;
            var units = GameUnitManagerAPI.Instance;
            const eChimps type = eChimps.CHIMP_TYPE_SWORDSMAN;
            int second = run.InSimulation(mission, () => Spawn(saved.Owner, -1, eChimps.CHIMP_TYPE_BEDOUIN_HEALER));
            int other = run.InSimulation(mission, () => Spawn(saved.Owner, 2, type));
            yield return run.WaitForTicks(mission, 5);
            var events = new List<(int tick, int healer, int target, int amount, int before)>();
            int permanent = run.InSimulation(mission, () => units.GetBedouinHeal(type));
            var patients = new[] { patient, other };
            var initial = new int[2];
            using (UnitR3EventHooks.OnUnitHealByBedouinHealer.Observable.Subscribe(e =>
            {
                if (e.Phase != EventHookPhase.Pre || (e.HealedUnitId != patient && e.HealedUnitId != other)) return;
                bool known = APIShared.Simulation.SimulationTickEvents.TryGetCurrentTick(out int tick);
                events.Add((known ? tick : -1, e.HealerUnitId, e.HealedUnitId, e.Heal,
                    units.GetCurrentHealth(e.HealedUnitId)));
            }))
            {
                try
                {
                    run.InSimulation(mission, () =>
                    {
                        var handle = GameEffects.Current.For(A);
                        Require(GameEffects.TryGet(EffectDomain.Unit, first, out var one) &&
                            handle.TryApply("one", EffectCatalog.HealingGiven, new EffectTarget(one), .5m),
                            "First healer unavailable.");
                        Require(GameEffects.TryGet(EffectDomain.Unit, second, out var two) &&
                            handle.TryApply("two", EffectCatalog.HealingGiven, new EffectTarget(two), 1.5m),
                            "Second healer unavailable.");
                        Require(GameEffects.TryGet(EffectDomain.Unit, patient, out var target) &&
                            handle.TryApply("block", EffectCatalog.HealingReceived, new EffectTarget(target), 0m),
                            "Patient unavailable.");
                        units.SetBedouinHeal(type, 8);
                        return true;
                    });
                    for (int stage = 0; stage < 3; stage++)
                    {
                        run.InSimulation(mission, () =>
                        {
                            var handle = GameEffects.Current.For(A);
                            if (stage == 1) Require(handle.TryUpdate("block", 2m), "Could not enable healing.");
                            if (stage == 2) Require(handle.TryRemove("block") && handle.TryRemove("two") &&
                                handle.TryRemove("one"), "Could not remove healing factors.");
                            events.Clear();
                            for (int i = 0; i < patients.Length; i++)
                            {
                                int id = patients[i], maximum = units.GetMaxHealth(id);
                                Require(maximum > 4000, "Insufficient health for two-healer observation.");
                                initial[i] = maximum - (stage == 0 && i == 1 ? 0 : 4000);
                                units.SetCurrentHealth(id, initial[i]);
                            }
                            // Direct HP changes do not use the healer event, even with zero recovery.
                            initial[0] += 3;
                            units.SetCurrentHealth(patient, initial[0]);
                            Require(events.Count == 0 && units.GetCurrentHealth(patient) == initial[0],
                                "A direct HP write was treated as a healing pulse.");
                            return true;
                        });
                        yield return run.WaitForTicks(mission, 100);
                        run.InSimulation(mission, () =>
                        {
                            var contacts = new HashSet<(int tick, int id)>();
                            var sources = new HashSet<(int tick, int id)>();
                            var ticks = new HashSet<int>();
                            int parallel = 0;
                            foreach (var pulse in events)
                            {
                                int i = pulse.target == patient ? 0 : 1;
                                Require(pulse.tick >= 0 && (pulse.healer == first || pulse.healer == second),
                                    "Unknown heal source or tick.");
                                Require(contacts.Add((pulse.tick, pulse.target)) && sources.Add((pulse.tick, pulse.healer)),
                                    "Duplicate healer or patient within one tick.");
                                if (!ticks.Add(pulse.tick)) parallel++;
                                int basis = stage == 2 ? 8 : pulse.healer == first ? 4 : 12;
                                int expected = i == 1 || stage == 2 ? basis : stage == 0 ? 0 : basis * 2;
                                Require(initial[i] == pulse.before && pulse.amount == expected,
                                    $"stage={stage} source={pulse.healer} patient={pulse.target} HP={pulse.before}/{initial[i]} amount={pulse.amount}/{expected}");
                                initial[i] += pulse.amount;
                            }
                            log.LogInfo($"HEAL_PAIR stage={stage} pulses={events.Count} parallel={parallel} ticks={ticks.Count}");
                            Require(ticks.Count >= 5 && (stage == 0 ? parallel == 0 : parallel >= 5),
                                "Insufficient simultaneous healer coverage.");
                            for (int i = 0; i < patients.Length; i++)
                                Require(units.GetCurrentHealth(patients[i]) == initial[i], "Unexpected HP outside observed pulses.");
                            return true;
                        });
                    }
                }
                finally { run.InSimulation(mission, () => { units.SetBedouinHeal(type, permanent); return true; }); }
            }
        }
    }
}
