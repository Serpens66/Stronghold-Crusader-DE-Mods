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
        // Simulate an external ownership write and its notification under a single engine lock.
        // Restore the field before the game can advance. This is not a permanent transfer command.
        private static unsafe void OwnerTransition(EffectSubject originalSubject, int enemyUnit)
        {
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(originalSubject.Id, out var u) && u != null, "Missing owner target.");
            Require(GameEffects.TryGet(EffectDomain.Unit, enemyUnit, out var enemy) && enemy.Owner != originalSubject.Owner, "No enemy.");
            var session = GameEffects.Current;
            var handle = session.For(A);
            int changes = 0, removed = 0;
            Action<EffectSubject, EffectSubject?> onOwner = (old, current) => { if (old.Id == originalSubject.Id && current?.Owner != old.Owner) changes++; };
            Action<EffectChange, EffectInstance> onChange = (reason, e) => { if (reason == EffectChange.OwnerChanged && e.Instance == "bound") removed++; };
            session.SubjectChanged += onOwner;
            session.Changed += onChange;
            ushort owner = u->r_ControllableForPlayerId;
            EffectSubject? transferred = null;
            try
            {
                Require(handle.TryApply("bound", EffectCatalog.Incoming, new EffectTarget(originalSubject), 2, binding: EffectBinding.TargetOwner) &&
                    handle.TryApply("free", EffectCatalog.Incoming, new EffectTarget(originalSubject), 2), "Owner setup rejected.");
                u->r_ControllableForPlayerId = checked((ushort)enemy.Owner);
                GameEffects.Refresh(originalSubject);
                Require(GameEffects.TryGet(EffectDomain.Unit, originalSubject.Id, out var changed) && changed.Owner == enemy.Owner, "Owner read failed.");
                transferred = changed;
                Require(removed == 1 && !handle.TryRemove("bound") && session.GetActive(changed).Length == 1, "Unexpected ownership effects.");
            }
            finally
            {
                u->r_ControllableForPlayerId = owner;
                if (transferred.HasValue) GameEffects.Refresh(transferred.Value);
                session.SubjectChanged -= onOwner;
                session.Changed -= onChange;
            }
            Require(changes == 2 && handle.TryRemove("free"), "Unbound effect lost.");
        }

        private static IEnumerable<AutomationWait> Check(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int id = 0, baseline = 0;
            EffectSubject swordsman = default;
            int attacker = run.InSimulation(mission, () =>
            {
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
                    if (p != player && GamePlayerManagerAPI.Instance.IsPlayerIdValid(p) && GamePlayerManagerAPI.Instance.IsAIPlayer(p))
                        return Spawn(p, 30, eChimps.CHIMP_TYPE_ARCHER);
                throw new InvalidOperationException("Missing AI.");
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                var group = new EffectTarget(domain: EffectDomain.Unit, owner: player,
                    type: GameEffects.Unit(eChimps.CHIMP_TYPE_SWORDSMAN), categories: new[] { GameEffects.HeavyArmor });
                Require(GameEffects.Current.For(A).TryApply("before-spawn", EffectCatalog.MaximumHealth, group, 2),
                    "Failed to activate group.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            heavyTarget = run.InSimulation(mission, () => Spawn(player, -12, eChimps.CHIMP_TYPE_SWORDSMAN));
            int demolisher = run.InSimulation(mission, () => Spawn(player, -19, eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER));
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, heavyTarget, out var newcomer) &&
                    Maximum(heavyTarget, newcomer) == original * 2 && Maximum(saved.Id, saved) == original * 2 &&
                    GameEffects.Current.GetActive(newcomer).Length == 1, "Group missed existing or newly spawned swordsman.");
                Require(GameEffects.TryGet(EffectDomain.Unit, attacker, out var archer) &&
                    GameEffects.Current.GetActive(archer).Length == 0, "Group leaked to AI archer.");
                Require(GameEffects.Current.For(A).TryRemove("before-spawn"), "Failed to end group.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            for (int step = 0; step < 4; step++)
            {
                run.InSimulation(mission, () =>
                {
                    var session = GameEffects.Current ?? throw new InvalidOperationException("No effect session.");
                    if (step == 0)
                    {
                        id = saved.Id;
                        Require(GameEffects.TryGet(EffectDomain.Unit, id, out swordsman) && swordsman.Owner == player, "Local swordsman missing.");
                        OwnerTransition(swordsman, attacker);
                        baseline = Maximum(id, swordsman);
                        Require(baseline > 100 && baseline < 1000000, "Unexpected HP fixture.");
                    }
                    int expected = baseline * (step == 1 ? 6 : step == 2 ? 3 : 1);
                    int observed = Maximum(id, swordsman);
                    Require(observed == expected, $"Stage {step} expected {expected}, observed {observed}");
                    var a = session.For(A); var b = session.For(B);
                    if (step == 0)
                    {
                        Require(a.TryApply("one", EffectCatalog.MaximumHealth, new EffectTarget(swordsman), 2), "First effect");
                        Require(b.TryApply("two", EffectCatalog.MaximumHealth, new EffectTarget(swordsman), 3), "Second effect");
                    }
                    if (step == 1) Require(a.TryRemove("one"), "Remove first");
                    if (step == 2) Require(b.TryRemove("two"), "Remove second");
                    if (step == 3)
                    {
                        Require(a.TryApply("immune", EffectCatalog.Incoming, new EffectTarget(swordsman), 0), "Block damage");
                        Require(attacker > 0 && attacker != id, "AI shooter missing.");
                        last = null;
                        GameUnitManagerAPI.Instance.DamageUnitMelee(attacker, id, 20);
                        Require(last != null && last.Target.GlobalId == swordsman.GlobalId && last.Attack.Source?.Id == attacker &&
                            last.Prevented && last.HealthLost == 0, "Blocked native melee was not confirmed.");
                        Require(a.TryRemove("immune"), "Remove block");
                        last = null;
                        GameUnitManagerAPI.Instance.DamageUnitMelee(attacker, id, 20);
                        Require(last != null && last.Target.GlobalId == swordsman.GlobalId && last.HealthLost > 0 &&
                            last.HealthLost == last.Original, "Unmodified native hit missing.");
                        int? ordinary = last.HealthLost;
                        last = null;
                        Arrow(session, attacker, id);
                        SpecialHits(session, attacker, id, demolisher, log);
                        Fire(session, id, demolisher, log);
                        last = null;
                        FearRescue(session, attacker, swordsman, log);
                        Require(spent == 1 && last != null && last.Rescue != null && last.HealthLost == last.CurrentHealth - 1,
                            "One confirmed rescue must leave one HP and debit exactly once.");
                        log.LogInfo($"Verified HP {baseline}, native loss {ordinary}, rescue cost {spent}.");
                    }
                    return true;
                });
                yield return run.WaitForTicks(mission, 3);
            }
        }

        private static IEnumerable<AutomationWait> Building(AutomationRun run)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int center = run.InSimulation(mission, () => GameTileManagerAPI.Instance.GetCurrentMapSize() / 2);
            int id = 0;
            uint global = 0;
            for (int y = center - 12; y <= center + 12 && id == 0; y += 3)
                for (int x = center - 12; x <= center + 12 && id == 0; x += 3)
                {
                    if (!run.InSimulation(mission, () => GameTileManagerAPI.Instance.IsTileInsideMapBounds(x, y))) continue;
                    if (!run.TrySpawnBuilding(mission, player, x, y, eMappers.MAPPER_WELL, 0, out id, out global)) id = 0;
                }
            Require(id != 0 && global != 0, "No well in fixture.");
            yield return run.WaitForTicks(mission, 5);
            int baseline = 0;
            var subject = default(EffectSubject);
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Building, id, out subject) && subject.GlobalId == global &&
                    subject.Owner == player, "Well identity missing.");
                baseline = Well(id, global);
                Require(baseline > 20 && baseline < 16000, "Unexpected well HP " + baseline);
                Require(GameEffects.Current.For(A).TryApply("well", EffectCatalog.MaximumHealth, new EffectTarget(subject), 2), "Well buff failed.");
                return true;
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                Require(Well(id, global) == baseline * 2, "Wrong well HP after buff.");
                var handle = GameEffects.Current.For(A);
                Require(handle.TryApply("barrier", EffectCatalog.Incoming, new EffectTarget(subject), 0), "Barrier failed.");
                last = null;
                GameBuildingManagerAPI.Instance.Damage(id, 20);
                Require(last != null && last.Target.GlobalId == global && last.Prevented && last.HealthLost == 0, "Well barrier failed.");
                Require(handle.TryRemove("barrier"), "Barrier removal failed.");
                last = null;
                GameBuildingManagerAPI.Instance.Damage(id, 20);
                Require(last != null && last.HealthLost == 20, "Well damage failed.");
                Require(handle.TryRemove("well"), "Well removal failed.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            Require(run.InSimulation(mission, () => Well(id, global, 10)) == baseline, "Well HP after damage and expiry.");
        }
        private static unsafe int Well(int id, uint global, int injury = 0)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(id, out var b) && b != null &&
                b->r_GlobalId == global && b->r_CurrentHealth == b->r_MaxHealth - injury, "Well injury mismatch.");
            return b->r_MaxHealth;
        }

        // 1991F5 calls 180560 before the final melee write. No modifier increases the input.
        private static unsafe void FearRescue(EffectSession session, int attacker, EffectSubject victim, ManualLogSource log)
        {
            Require(GameEffects.TryGet(EffectDomain.Unit, attacker, out var source), "Missing fear provider.");
            Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(source.Owner, out var economy) &&
                economy != null && (IntPtr)(&economy->r_GoodBadThingBoost) == image + 0x379CF04 + source.Owner * 0x583C, "Fear field mismatch.");
            var units = GameUnitManagerAPI.Instance;
            Require(units.TryGetUnitById(victim.Id, out var u) && u != null && u->r_GlobalId == victim.GlobalId, "No fear target.");
            int old = economy->r_GoodBadThingBoost;
            int hp = checked((int)u->r_CurrentHealth);
            int raw = hp * 9 / 10;
            int lethal = raw * 125 / 100;
            Require(raw < hp && lethal > hp && spent == 0, "Invalid threshold test.");
            var handle = session.For(A);
            try
            {
                rescueTarget = victim.Id;
                economy->r_GoodBadThingBoost = 5;
                Require(handle.TryApply("prevent-fear", EffectCatalog.Incoming, new EffectTarget(victim), 0), "Fear guard failed.");
                units.DamageUnitMelee(attacker, victim.Id, raw);
                Require(last?.Original == lethal && last.Prevented && last.HealthLost == 0 && spent == 0 &&
                    u->r_CurrentHealth == hp, "Prevented lethal hit spent a charge or changed HP.");
                Require(handle.TryRemove("prevent-fear"), "Guard stuck.");
                last = null;
                units.DamageUnitMelee(attacker, victim.Id, raw);
                Require(last?.Original == lethal && last.Rescue != null && u->r_CurrentHealth == 1 && spent == 1,
                    "Fear-only lethal hit was not rescued.");
                log.LogInfo($"Verified fear input={raw} hp={hp} lethal={lethal} remaining={u->r_CurrentHealth} cost={spent}");
            }
            finally
            {
                rescueTarget = 0;
                economy->r_GoodBadThingBoost = old;
            }
        }

        private static unsafe void SpecialHits(EffectSession session, int attacker, int id, int demolisher, ManualLogSource log)
        {
            Require(GameEffects.TryGet(EffectDomain.Unit, id, out var subject), "Victim lost.");
            Require(GameEffects.TryGet(EffectDomain.Unit, attacker, out var shooter), "Shooter lost.");
            var units = GameUnitManagerAPI.Instance;
            Require(units.TryGetUnitById(attacker, out var u) && u != null, "Attacker not found.");
            Require(units.TryGetUnitById(demolisher, out var shield) && shield != null && shield->r_DemolisherShieldHealth > 0,
                "No demolisher shield.");
            Require(GameEffects.TryGet(EffectDomain.Unit, demolisher, out var defender), "No defender identity.");
            var handle = session.For(B);
            Require(handle.TryApply("protect", EffectCatalog.Incoming, new EffectTarget(subject), 0), "Missing prevention.");
            var manager = GameProjectileManagerAPI.Instance;
            foreach (var type in new[] { ProjectileType.ArcherArrow, ProjectileType.Disease, ProjectileType.CatapultRocks })
            {
                int slot = checked((int)manager.CreateProjectile(attacker, shooter.Owner, u->r_CurrentWorldPositionX,
                    u->r_CurrentWorldPositionY, u->r_HeightElevation, u->r_CurrentWorldPositionX + 64,
                    u->r_CurrentWorldPositionY, u->r_HeightElevation, type, 0));
                Require(slot > 0 && manager.IsValid(slot), "No projectile for " + type);
                try
                {
                    last = null;
                    if (type == ProjectileType.ArcherArrow)
                    {
                        var body = shield->r_CurrentHealth;
                        int old = shield->r_DemolisherShieldHealth;
                        Require(handle.TryApply("shield", EffectCatalog.Incoming, new EffectTarget(defender), 0), "Shield protection failed.");
                        units.DamageUnitRanged(demolisher, slot, 20);
                        Require(shield->r_DemolisherShieldHealth == old && shield->r_CurrentHealth == body && last?.ShieldLost == 0 && last.HealthLost == 0, "Protected shield changed.");
                        Require(handle.TryRemove("shield"), "Shield removal failed.");
                        units.DamageUnitRanged(demolisher, slot, 20);
                        Require(shield->r_DemolisherShieldHealth < old && shield->r_CurrentHealth == body && last?.ShieldLost == old - shield->r_DemolisherShieldHealth && last.HealthLost == 0, "Shield absorption failed.");
                        log.LogInfo("Verified separate shield loss " + (old - shield->r_DemolisherShieldHealth));
                    }
                    else
                    {
                        units.DamageUnitRanged(id, slot, 0);
                        Require(last != null && last.Target.Id == id && last.Prevented && last.HealthLost == 0,
                            "Missing prevented body contact for " + type);
                        log.LogInfo("Verified prevention of " + type + " baseline=" + last.Original);
                        if (type == ProjectileType.CatapultRocks)
                        {
                            Require(GameEffects.TryGet(EffectDomain.Unit, heavyTarget, out var heavy), "Missing heavy target.");
                            int hp = Maximum(heavyTarget, heavy);
                            Require(hp > 20000 && heavySpent == 0, "Heavy rescue fixture must exceed the kill threshold.");
                            last = null;
                            units.DamageUnitRanged(heavyTarget, slot, 0);
                            Require(last != null && last.Target.Id == heavyTarget && last.HealthLost == hp - 1 &&
                                last.Rescue != null && heavySpent == 1, "Heavy rescue failed.");
                            log.LogInfo("Verified heavy rescue hp=" + hp + " loss=" + last.HealthLost + " cost=" + heavySpent);
                            heavyTarget = 0;
                        }
                    }
                }
                finally { manager.DeleteProjectileSafe(slot); }
            }
            Require(handle.TryRemove("protect"), "Failed to remove special protection.");
        }

        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)]
        private delegate void BurnUnit(IntPtr manager, int victim, int player, int half);
        private static IntPtr image;
        private static BurnUnit burn;

        private static void PrepareFire()
        {
            string path = Path.Combine(Paths.GameRootPath, "Stronghold Crusader Definitive Edition_Data", "Plugins", "x86_64", "CrusaderDE.dll");
            using (var file = File.OpenRead(path))
            using (var hash = System.Security.Cryptography.SHA256.Create())
                Require(BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "") ==
                    "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2", "Unsupported fire fixture.");
            Require(image != IntPtr.Zero, "Missing game library.");
            var address = image + 0x192400;
            var bytes = new byte[16];
            System.Runtime.InteropServices.Marshal.Copy(address, bytes, 0, bytes.Length);
            Require(BitConverter.ToString(bytes) == "40-53-48-83-EC-20-45-8B-D9-45-8B-D0-85-D2-0F-8E", "Changed fire entry.");
            burn = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<BurnUnit>(address);
        }

        // Mirrors the per-victim call from 9E07B. Use a neutral source and a real shield carrier.
        private static unsafe void Fire(EffectSession session, int id, int demolisher, ManualLogSource log)
        {
            var units = GameUnitManagerAPI.Instance;
            Require(units.TryGetUnitById(demolisher, out var u) && u != null &&
                u->r_DemolisherShieldHealth > 100 && u->r_CurrentHealth > 100, "Missing fire test shield.");
            Require(GameEffects.TryGet(EffectDomain.Unit, demolisher, out var defender), "Missing fire defender.");
            var manager = image + 0x67E8400;
            var handle = session.For(B);
            var hits = new List<HitDecision>();
            Action<HitDecision> collect = hit => { if (hit.Attack.Kind == HitKind.Fire) hits.Add(hit); };
            DamageModifiers.Applied += collect;
            try
            {
                int shield = u->r_DemolisherShieldHealth;
                uint hp = u->r_CurrentHealth;
                Require(handle.TryApply("fire", EffectCatalog.Incoming, new EffectTarget(defender), 0), "Fire guard failed.");
                burn(manager, demolisher, 0, 0);
                Require(u->r_DemolisherShieldHealth == shield && u->r_CurrentHealth == hp && hits.Count == 2 &&
                    hits[0].ShieldLost == 0 && hits[1].HealthLost == 0, "Fire penetrated guard, contacts=" + hits.Count);
                Require(handle.TryRemove("fire"), "Guard expiry failed.");
                hits.Clear();
                burn(manager, demolisher, 0, 0);
                Require(u->r_DemolisherShieldHealth == shield - 100 && u->r_CurrentHealth == hp - 5 &&
                    hits.Count == 2 && hits[0].ShieldLost == 100 && hits[0].HealthLost == 0 && hits[1].HealthLost == 5,
                    "Unexpected shield/body fire loss " + (shield - u->r_DemolisherShieldHealth) + "/" + (hp - u->r_CurrentHealth));
                hits.Clear();
                burn(manager, id, 0, 1);
                Require(hits.Count == 1 && hits[0].Target.Id == id && hits[0].HealthLost == 50, "Wrong half fire loss.");
                log.LogInfo("Verified fire shield=100 body=5 half=50");
            }
            finally { DamageModifiers.Applied -= collect; }
        }

        private static unsafe int LaunchArrow(EffectSession session, int attacker, int distance, int victim = 0)
        {
            Require(GameEffects.TryGet(EffectDomain.Unit, attacker, out var shooter), "No shooter.");
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(attacker, out var u) && u != null, "Invalid shooter slot.");
            var handle = session.For(A);
            Require(handle.TryApply("launch", EffectCatalog.Outgoing, new EffectTarget(shooter), 2), "Launch factor missing.");
            var manager = GameProjectileManagerAPI.Instance;
            int x = u->r_CurrentWorldPositionX + distance, y = u->r_CurrentWorldPositionY, z = u->r_HeightElevation;
            if (victim != 0)
            {
                Require(GameUnitManagerAPI.Instance.TryGetUnitById(victim, out var v) && v != null, "Missing arrow target.");
                x = v->r_CurrentWorldPositionX; y = v->r_CurrentWorldPositionY; z = v->r_HeightElevation;
            }
            int slot = checked((int)manager.CreateProjectile(attacker, shooter.Owner, u->r_CurrentWorldPositionX,
                u->r_CurrentWorldPositionY, u->r_HeightElevation, x, y, z, ProjectileType.ArcherArrow, victim));
            Require(slot >= 25 && manager.IsValid(slot), "No identifiable projectile.");
            Require(handle.TryRemove("launch"), "Remove launch factor");
            return slot;
        }

        private static void Arrow(EffectSession session, int attacker, int victim, int expected = 0)
        {
            HitArrow(LaunchArrow(session, attacker, 64), attacker, victim, expected);
        }

        private static void HitArrow(int slot, int attacker, int victim, int expected)
        {
            var manager = GameProjectileManagerAPI.Instance;
            try
            {
                last = null;
                GameUnitManagerAPI.Instance.DamageUnitRanged(victim, slot, expected == 0 ? 20 : 0);
                Require(last != null && last.Attack.Kind == HitKind.Projectile && last.Attack.Source?.Id == attacker &&
                    last.Target.Id == victim && last.Original > 0 && last.HealthLost == (expected == 0 ? last.Original : expected) * 2, "Arrow lost its launch factor or victim identity, loss=" + last?.HealthLost + " original=" + last?.Original);
            }
            finally { manager.DeleteProjectileSafe(slot); }
        }
    }
}
