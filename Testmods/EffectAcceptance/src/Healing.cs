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
            int permanent = units.GetBedouinHeal(patientType);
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
        }
    }
}
