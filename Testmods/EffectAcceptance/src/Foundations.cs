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
        private static void SeedGroup(EffectHandle handle)
        {
            var guard = new EffectTarget(saved).WithContext(new EffectContext(EffectAxis.Opponent, EffectCategories.Cavalry, true));
            var wood = new EffectTarget(domain: EffectDomain.Building, owner: saved.Owner)
                .WithContext(new EffectContext(EffectAxis.Output, EffectCategories.Materials, true));
            Require(handle.TryBatch(batch => batch.TryApply("guard", EffectCatalog.Incoming, guard, .5m) &&
                batch.TryApply("timber", EffectCatalog.Production, wood, 1.25m)), "Group rejected.");
        }

        private static unsafe bool CheckGroup(ManualLogSource log)
        {
            var session = GameEffects.Current;
            var handle = session.For(A);
            var knight = new EffectContext(EffectAxis.Opponent, GameEffects.Unit(eChimps.CHIMP_TYPE_KNIGHT));
            var wood = new EffectContext(EffectAxis.Output, GameEffects.Good(eGoods.STORED_WOOD_PLANKS));
            var bread = new EffectContext(EffectAxis.Output, GameEffects.Good(eGoods.STORED_FOOD_BREAD));
            var home = Home(saved.Owner);
            Require(session.Evaluate(saved, EffectCatalog.Incoming, 10, knight) == 5 &&
                session.Evaluate(saved, EffectCatalog.Incoming, 10) == 10 &&
                session.Evaluate(home, EffectCatalog.Production, 4, wood) == 5 &&
                session.Evaluate(home, EffectCatalog.Production, 4, bread) == 4, "Restored filters differ.");
            Require(!handle.TryBatch(b => b.TryRemove("guard") && b.TryRemove("absent")) &&
                session.Evaluate(saved, EffectCatalog.Incoming, 10, knight) == 5, "Partial removal.");
            Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(saved.Owner, out var r) && r != null, "Missing owner.");
            CheckBatch(r, log);
            Require(handle.TryBatch(b => b.TryRemove("guard") && b.TryRemove("timber") &&
                b.TryApply("inspect", EffectCatalog.MaximumHealth, new EffectTarget(saved), 2m)), "Exchange failed.");
            Require(session.TryInspect(saved, EffectCatalog.MaximumHealth, out var hp) &&
                hp.Basis.Permanent == original && hp.Calculated == original * 2 && hp.Contributions.Count == 1 &&
                hp.Basis.Observed == original, "Pending projection unavailable.");
            log.LogInfo($"Group restored, HP permanent={hp.Basis.Permanent} pending={hp.Calculated} observed={hp.Basis.Observed}");
            return true;
        }

        private static IEnumerable<AutomationWait> Foundations(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            run.InSimulation(mission, () => CheckGroup(log));
            yield return run.WaitForTicks(mission, 4);
            Require(run.InSimulation(mission, () => GameEffects.Current.TryInspect(saved, EffectCatalog.MaximumHealth, out var hp) &&
                hp.Basis.Observed == original * 2 && hp.Basis.Permanent == original &&
                GameEffects.Current.For(A).TryRemove("inspect")), "Applied maximum mismatch.");
            yield return run.WaitForTicks(mission, 4);
            Require(run.InSimulation(mission, () => Maximum(saved.Id, saved) == original), "Permanent maximum was not restored.");
        }
    }
}
