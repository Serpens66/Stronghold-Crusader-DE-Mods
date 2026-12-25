using System.Collections.Generic;
using APIShared.Automation;
using APIShared.Modifiers;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Interop;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private static int carrier;
        private static EffectSubject shieldSubject;
        private static unsafe void SeedShield()
        {
            Require(GameEffects.TryGet(EffectDomain.Unit, carrier, out shieldSubject), "Missing carrier.");
            CheckShield(40000, 40000);
            GameUnitManagerAPI.Instance.TryGetUnitById(carrier, out var u);
            u->r_DemolisherShieldHealth = 30001;
            Require(previous.TryApply("shield-group", EffectCatalog.MaximumShieldHealth,
                new EffectTarget(domain: EffectDomain.Unit, type: shieldSubject.Type, owner: shieldSubject.Owner), .5m),
                "Missing group effect.");
        }

        private static unsafe bool CheckShield(int maximum, int current)
        {
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(carrier, out var u) && u != null &&
                u->r_GlobalId == shieldSubject.GlobalId, "Wrong shield identity.");
            Require(GameEffects.Current.TryInspect(shieldSubject, EffectCatalog.MaximumShieldHealth, out var result) &&
                result.Basis.Permanent == 40000 && result.Basis.Observed == maximum && result.Calculated == maximum &&
                u->r_DemolisherShieldHealth == current, "Expected shield " + current + "/" + maximum +
                " got " + u->r_DemolisherShieldHealth + "/" + result?.Basis.Observed);
            return true;
        }

        private static unsafe bool DamageShield(bool broken)
        {
            GameUnitManagerAPI.Instance.TryGetUnitById(carrier, out var u);
            if (broken) u->r_DemolisherShieldHealth = 50;
            uint hp = u->r_CurrentHealth;
            burn(image + 0x67E8400, carrier, 0, 0);
            Require(u->r_CurrentHealth == hp - 5, "Body fire path changed.");
            return true;
        }

        private static IEnumerable<AutomationWait> Shield(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            GamePlayerManagerAPI.Instance.SetScreenCenterToUnit(carrier);
            Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(new List<int> { carrier }), "Select demolisher.");
            yield return run.WaitForTicks(mission, 16);
            IEnumerable<AutomationWait> Capture(int maximum, int current)
            {
                run.InSimulation(mission, () => CheckShield(maximum, current));
                string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    System.IO.Path.GetFileNameWithoutExtension(path) + "-shield-" + current + ".png");
                Require(run.TryCaptureScreenshot(file, out string why), why);
                yield return AutomationWait.Until("shield screenshot", () => System.IO.File.Exists(file));
                yield return AutomationWait.NextFrame;
                log.LogInfo("SHIELD_IMAGE " + file);
            }
            foreach (var wait in Capture(20000, 15001)) yield return wait;
            run.InSimulation(mission, () =>
            {
                CheckShield(20000, 15001);
                DamageShield(false);
                CheckShield(20000, 14901);
                Require(GameEffects.Current.For(B).TryApply("shield-unit", EffectCatalog.MaximumShieldHealth,
                    new EffectTarget(shieldSubject), 2m), "Missing individual effect.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            run.InSimulation(mission, () =>
            {
                CheckShield(40000, 29801);
                Require(GameEffects.Current.For(A).TryRemove("shield-group"), "Group removal.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            foreach (var wait in Capture(65535, 48825)) yield return wait;
            run.InSimulation(mission, () =>
            {
                CheckShield(65535, 48825);
                DamageShield(true);
                CheckShield(65535, 0);
                Require(GameEffects.Current.For(B).TryRemove("shield-unit"), "Unit removal.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            foreach (var wait in Capture(40000, 0)) yield return wait;
            log.LogInfo("SHIELD 30001 -> 15001 saved, fire -> 14901 -> 29801 -> 48825, broken remains zero");
        }
    }
}
