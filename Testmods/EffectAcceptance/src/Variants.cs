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
        // Optional black-box integration. Use the same finishing step as the mod's recruitment.
        // No APIShared internals or test-specific variant registrations.
        private static void MarkCara(string key, int id)
        {
            const string provider = "xcara.sultansbarracks";
            Require(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(provider, out var plugin),
                "Include Sultan's Barracks in the isolated plugin layout.");
            var assembly = plugin.Instance.GetType().Assembly;
            var prices = assembly.GetType("xCara.SultansBarracks.Prices", true);
            var variants = assembly.GetType("xCara.SultansBarracks.Variants", true);
            var all = (System.Collections.IEnumerable)prices.GetField("All").GetValue(null);
            foreach (var troop in all)
            {
                if ((string)troop.GetType().GetField("Variant").GetValue(troop) != key) continue;
                var method = variants.GetMethod("Mark", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                Require((bool)method.Invoke(null, new object[] { troop, id }), "Failed to mark " + key);
                return;
            }
            throw new InvalidOperationException("Missing troop " + key);
        }
        // The unmodified provider may adjust health after the native write. Read the
        // final body value separately from the native receipt.
        private static unsafe void CaraMelee(int attacker, EffectSubject victim, ManualLogSource log)
        {
            var units = GameUnitManagerAPI.Instance;
            Require(units.TryGetUnitById(victim.Id, out var u) && u != null && u->r_GlobalId == victim.GlobalId, "No Mamluk.");
            var hp = u->r_CurrentHealth;
            var handle = GameEffects.Current.For(B);
            Require(handle.TryApply("guard", EffectCatalog.Incoming, new EffectTarget(victim), 0), "No Mamluk guard.");
            units.DamageUnitMelee(attacker, victim.Id, 0);
            Require(u->r_CurrentHealth == hp && last?.Prevented == true, "Melee passed guard.");
            Require(handle.TryRemove("guard"), "Mamluk guard stuck.");
            last = null;
            units.DamageUnitMelee(attacker, victim.Id, 0);
            log.LogInfo($"Cara melee body={hp - u->r_CurrentHealth} lastNative={last?.HealthLost}");
            Require(hp - u->r_CurrentHealth == 10 && last?.Target.Id == victim.Id, "Archer versus Mamluk melee table changed.");
        }

        private static IEnumerable<AutomationWait> Cara(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            const eChimps camel = eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL;
            int originalCamel = run.InSimulation(mission, () => Spawn(player, 0, camel));
            int mamluk = run.InSimulation(mission, () => Spawn(player, 3, camel));
            int shield = run.InSimulation(mission, () => Spawn(player, 6, eChimps.CHIMP_TYPE_PIKEMAN));
            int archer = run.InSimulation(mission, () =>
            {
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
                    if (p != player && GamePlayerManagerAPI.Instance.IsPlayerIdValid(p) && GamePlayerManagerAPI.Instance.IsAIPlayer(p))
                        return Spawn(p, 30, eChimps.CHIMP_TYPE_ARCHER);
                throw new InvalidOperationException("No AI archer.");
            });
            yield return run.WaitForTicks(mission, 6);
            const string owner = "xcara.sultansbarracks";
            var mounted = GameEffects.UnitVariant(owner, "mamluk");
            var infantry = GameEffects.UnitVariant(owner, "shieldbearer");
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, mamluk, out var former), "Missing unmarked unit.");
                var session = GameEffects.Current;
                int changed = 0;
                Action<EffectChange, EffectInstance> observe = (cause, e) => { if (cause == EffectChange.TypeChanged && e.Instance == "former") changed++; };
                session.Changed += observe;
                try
                {
                    Require(session.For(A).TryApply("former", EffectCatalog.Incoming, new EffectTarget(former), 2), "Missing pre-variant buff.");
                    MarkCara("mamluk", mamluk);
                    GameEffects.Refresh(former);
                    Require(changed == 1 && !session.For(A).TryRemove("former"), "Individual effect survived type change.");
                }
                finally { session.Changed -= observe; }
                MarkCara("shieldbearer", shield);
                return true;
            });
            yield return run.WaitForTicks(mission, 5);
            int baseHp = run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, originalCamel, out var v) && v.Type.Equals(GameEffects.Unit(camel)), "Wrong carrier.");
                Require(GameEffects.TryGet(EffectDomain.Unit, mamluk, out var m) && m.Type.Equals(mounted) && Maximum(mamluk, m) == 21000, "Wrong Mamluk.");
                Require(GameEffects.TryGet(EffectDomain.Unit, shield, out var s) && s.Type.Equals(infantry) && Maximum(shield, s) == 50000, "Wrong Shield Bearer.");
                Require(GameEffects.Current.For(A).TryApply("variant", EffectCatalog.MaximumHealth, new EffectTarget(type: mounted), 2), "Missing variant buff.");
                return Maximum(originalCamel, v);
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, originalCamel, out var v) && Maximum(originalCamel, v) == baseHp, "Carrier changed.");
                Require(GameEffects.TryGet(EffectDomain.Unit, mamluk, out var m) && Maximum(mamluk, m) == 42000, "Mamluk buff missing.");
                Require(GameEffects.TryGet(EffectDomain.Unit, shield, out var s) && Maximum(shield, s) == 50000, "Shield Bearer leaked.");
                Require(GameEffects.Current.For(A).TryRemove("variant"), "Removal failed.");
                return true;
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, mamluk, out var m) && Maximum(mamluk, m) == 21000, "Variant baseline lost.");
                CaraMelee(archer, m, log);
                Arrow(GameEffects.Current, archer, mamluk, 200);
                Arrow(GameEffects.Current, archer, shield, 300);
                log.LogInfo("Verified variant carrier=" + baseHp + " mamluk=21000 shieldbearer=50000 arrows=400/600");
                return true;
            });
        }
    }
}
