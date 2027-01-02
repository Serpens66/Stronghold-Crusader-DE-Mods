using System;
using System.Collections.Generic;
using APIShared.Modifiers;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using SHCDESE.API.LowLevel;

namespace InGameTestFramework
{
    // Native HP agrees at the first checksum. The provider byte and exact shield
    // fraction differ, so undoing the projection proves host data was restored.
    internal static class EffectRepairProbe
    {
        private static readonly EffectKey Key = new EffectKey(FrameworkPlugin.Guid, "effect-repair");
        private static volatile string failure;
        private static volatile bool done;
        private static EffectSession initial, repaired;
        private static EffectSubject subject;
        private static int baseline, repairedAt, removedAt, id;
        private static int shooter, arrow, archerMax, demolisher;
        private static EffectSubject carrier;
        private static uint serial;
        private static HitDecision hit;

        internal static void Install(bool client)
        {
            Runner.Register("Paired.Effects", Verify);
            CrusaderLibrary.Instance.LibraryLoaded += _ =>
            {
                try
                {
                    if (!DamageModifiers.TryEnable(out var error)) throw new InvalidOperationException(error);
                    if (!GameplayEffects.TryEnable(EffectCatalog.MaximumShieldHealth, out error))
                        throw new InvalidOperationException(error);
                    if (!GameplayEffects.TryEnable(EffectCatalog.HealingGiven, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.HealingReceived, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.DamageFor(HitKind.Trap, true), out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.ProductionSpeed, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.DiseaseDuration, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.FireProtection, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.FireSpread, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.RunSpeedBonus, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.RangedAccuracy, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.GroundAimScatter, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.DetectionRange, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.MeleeAttackRate, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.RangedAttackCycleInterval, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.RangedReloadFrameInterval, out error) ||
                        !GameplayEffects.TryEnable(EffectCatalog.RangedAttackFrameInterval, out error))
                        throw new InvalidOperationException(error);
                    DamageModifiers.Applied += result => hit = result;
                    if (!GameEffects.Catalog.TryRegisterEffect(Key)) throw new InvalidOperationException("Duplicate effect");
                    if (!SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "check-effect-repair",
                        tick => Tick(tick, client), out string reason, 900)) failure = reason;
                }
                catch (Exception ex) { failure = ex.ToString(); }
            };
        }

        private static unsafe void Tick(int tick, bool client)
        {
            if (done || failure != null || tick < 200 || FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer != true) return;
            try
            {
                var current = GameEffects.Current;
                if (current == null) throw new InvalidOperationException("No reconciled session.");
                var handle = current.For(Key);
                if (id == 0)
                {
                    if (tick != 200) throw new InvalidOperationException("Missed spawn tick.");
                    var tiles = GameTileManagerAPI.Instance;
                    int center = tiles.GetCurrentMapSize() / 2;
                    for (int y = center - 24; y <= center + 24 && id == 0; y++)
                        for (int x = center - 24; x <= center + 24 && id == 0; x++)
                        {
                            if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                            int tile = tiles.GetTileId(x, y);
                            if (!tiles.IsTileWalkableAndUnoccupied(tile)) continue;
                            id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(1, 1, x, y, tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_SWORDSMAN));
                        }
                    if (id <= 0) throw new InvalidOperationException("Missing spawn.");
                    for (int y = center - 20; y <= center + 20 && demolisher == 0; y++)
                        for (int x = center - 20; x <= center + 20 && demolisher == 0; x++)
                        {
                            if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                            int tile = tiles.GetTileId(x, y);
                            if (!tiles.IsTileWalkableAndUnoccupied(tile)) continue;
                            demolisher = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(1, 1, x, y,
                                tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER));
                        }
                    if (demolisher <= 0) throw new InvalidOperationException("Missing shield carrier.");
                    return;
                }
                if (tick < 205) return;
                if (!GameUnitManagerAPI.Instance.TryGetUnitById(id, out var unit) || unit == null)
                    throw new InvalidOperationException("Missing test unit.");
                if (!GameUnitManagerAPI.Instance.TryGetUnitById(demolisher, out var shield) || shield == null)
                    throw new InvalidOperationException("Lost shield carrier.");
                if (initial == null)
                {
                    initial = current;
                    if (shield->r_DemolisherShieldHealth != 40000 ||
                        !GameEffects.TryGet(EffectDomain.Unit, demolisher, out carrier) ||
                        !handle.TryApply("shield", EffectCatalog.MaximumShieldHealth, new EffectTarget(carrier), .5m))
                        throw new InvalidOperationException("Initial shield failed.");
                    shield->r_DemolisherShieldHealth = (ushort)(client ? 30002 : 30001);
                    baseline = (int)unit->r_MaxHealth;
                    if (baseline <= 0 || !GameEffects.TryGet(EffectDomain.Unit, id, out subject) ||
                        !handle.TryApply("shared", EffectCatalog.MaximumHealth, new EffectTarget(subject), 2,
                            state: new[] { (byte)(client ? 53 : 52) })) throw new InvalidOperationException("Initial effect failed.");
                    return;
                }
                if (carrier.GlobalId != shield->r_GlobalId ||
                    shield->r_DemolisherShieldHealth != (repaired == null ? 15001 : 30001))
                    throw new InvalidOperationException("Shield at " + tick + " = " + shield->r_DemolisherShieldHealth);
                if (subject.GlobalId != unit->r_GlobalId || unit->r_MaxHealth != baseline * (removedAt == 0 ? 2 : 1))
                    throw new InvalidOperationException("Unexpected HP or generation at tick " + tick);
                if (current == initial)
                {
                    if (tick == 580)
                    {
                        var tiles = GameTileManagerAPI.Instance;
                        int center = tiles.GetCurrentMapSize() / 2;
                        for (int y = center + 24; y >= center && shooter == 0; y--)
                            for (int x = center + 24; x >= center && shooter == 0; x--)
                            {
                                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                                int tile = tiles.GetTileId(x, y);
                                if (tiles.IsTileWalkableAndUnoccupied(tile))
                                    shooter = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(2, 2, x, y,
                                        tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_ARCHER));
                            }
                        if (shooter <= 0) throw new InvalidOperationException("No archer.");
                    }
                    if (tick == 599)
                    {
                        if (!GameEffects.TryGet(EffectDomain.Unit, shooter, out var source) || source.Owner == subject.Owner ||
                            !GameUnitManagerAPI.Instance.TryGetUnitById(shooter, out var u) || u == null ||
                            !handle.TryApply("launch", EffectCatalog.Outgoing, new EffectTarget(source), 2))
                            throw new InvalidOperationException("Shooter not ready.");
                        if (!handle.TryApply("heal-given", EffectCatalog.HealingGiven,
                                new EffectTarget(domain: EffectDomain.Unit, owner: subject.Owner,
                                    type: GameEffects.Unit(eChimps.CHIMP_TYPE_BEDOUIN_HEALER)), client ? .5m : 2m) ||
                            !handle.TryApply("heal-received", EffectCatalog.HealingReceived,
                                new EffectTarget(domain: EffectDomain.Unit, owner: subject.Owner,
                                    type: GameEffects.Unit(eChimps.CHIMP_TYPE_SWORDSMAN)), client ? 0m : .75m))
                            throw new InvalidOperationException("Cannot seed healing rates.");
                        if (!handle.TryApply("pit", EffectCatalog.DamageFor(HitKind.Trap, true),
                            new EffectTarget(domain: EffectDomain.Building, owner: subject.Owner,
                                type: GameEffects.Building(eStructs.STRUCT_KILLING_PIT))
                                .WithContext(new EffectContext(EffectAxis.Opponent, EffectCategories.Infantry, true)),
                            client ? 2m : .5m)) throw new InvalidOperationException("Cannot seed pit.");
                        if (!handle.TryApply("workrate", EffectCatalog.ProductionSpeed,
                            new EffectTarget(domain: EffectDomain.Building, owner: subject.Owner),
                            client ? .5m : 2m)) throw new InvalidOperationException("Cannot seed production speed.");
                        if (!handle.TryApply("disease", EffectCatalog.DiseaseDuration,
                            new EffectTarget(EffectSubject.Player(subject.Owner)),
                            client ? 2m : .25m)) throw new InvalidOperationException("Cannot seed disease duration.");
                        if (!handle.TryApply("water", EffectCatalog.FireProtection,
                            new EffectTarget(domain: EffectDomain.Building, owner: subject.Owner),
                            client ? 0m : 2m)) throw new InvalidOperationException("Cannot seed fire protection.");
                        if (!handle.TryApply("rain", EffectCatalog.FireSpread, new EffectTarget(EffectSubject.Player(subject.Owner)),
                            client ? 0m : .25m)) throw new InvalidOperationException("Cannot seed fire spread.");
                        if (!handle.TryApply("run", EffectCatalog.RunSpeedBonus, new EffectTarget(subject), client ? 0m : 1.5m))
                            throw new InvalidOperationException("Cannot seed running.");
                        if (!handle.TryApply("precision", EffectCatalog.RangedAccuracy, new EffectTarget(source), client ? .5m : 2m) ||
                            !handle.TryApply("scatter", EffectCatalog.GroundAimScatter, new EffectTarget(source), client ? 1m : .25m))
                            throw new InvalidOperationException("Cannot seed aim.");
                        if (!handle.TryApply("scout", EffectCatalog.DetectionRange, new EffectTarget(subject), client ? .5m : 2m) ||
                            !handle.TryApply("melee", EffectCatalog.MeleeAttackRate, new EffectTarget(subject), client ? .5m : 1.5m) ||
                            !handle.TryApply("cycle", EffectCatalog.RangedAttackCycleInterval, new EffectTarget(source), client ? 1m : 2m) ||
                            !handle.TryApply("reload", EffectCatalog.RangedReloadFrameInterval, new EffectTarget(source), client ? 2m : .5m) ||
                            !handle.TryApply("interval", EffectCatalog.RangedAttackFrameInterval,
                            new EffectTarget(source), client ? .5m : 2m))
                            throw new InvalidOperationException("Cannot seed interval.");
                        archerMax = (int)u->r_MaxHealth;
                        u->r_CurrentHealth = 1;
                        if (!handle.TryApply("fraction", EffectCatalog.MaximumHealth, new EffectTarget(source), 0.5m))
                            throw new InvalidOperationException("Missing fractional HP test.");
                        var manager = GameProjectileManagerAPI.Instance;
                        arrow = checked((int)manager.CreateProjectile(shooter, source.Owner, u->r_CurrentWorldPositionX,
                            u->r_CurrentWorldPositionY, u->r_HeightElevation, u->r_CurrentWorldPositionX + 1024,
                            u->r_CurrentWorldPositionY, u->r_HeightElevation, ProjectileType.ArcherArrow, 0));
                        if (!manager.TryGetProjectileById(arrow, out var p) || p == null || p->r_GlobalId == 0 ||
                            !handle.TryRemove("launch")) throw new InvalidOperationException("Invalid launch.");
                        serial = p->r_GlobalId;
                    }
                    if (tick > 1800) throw new InvalidOperationException("Automatic repair missing.");
                    return;
                }
                if (repaired == null)
                {
                    repaired = current; repairedAt = tick;
                    // Evaluate a detached contact after repair. The SP suite covers actual pit activation.
                    var pit = new EffectSubject(EffectDomain.Building, 1, 1, 1,
                        GameEffects.Building(eStructs.STRUCT_KILLING_PIT), subject.Owner);
                    int TrapLoss() => current.ResolveHit(current.CaptureAttack(pit, HitKind.Trap),
                        subject, 18000, 25000, 25000).Damage;
                    if (TrapLoss() != 9000 || !handle.TryRemove("pit") || TrapLoss() != 18000)
                        throw new InvalidOperationException("Pit specialization not repaired.");
                    AcceptLog.Info("EFFECT_TRAP restored=9000 removed=18000");
                    var house = new EffectSubject(EffectDomain.Building, 1, 1, 1,
                        GameEffects.Building(eStructs.STRUCT_HOVEL), subject.Owner);
                    if (current.Evaluate(house, EffectCatalog.FireProtection, 2000) != 4000 ||
                        !handle.TryRemove("water") || current.Evaluate(house, EffectCatalog.FireProtection, 2000) != 2000)
                        throw new InvalidOperationException("Fire protection not repaired.");
                    var workshop = new EffectSubject(EffectDomain.Building, 1, 1, 1,
                        GameEffects.Building(eStructs.STRUCT_FLETCHERS_WORKSHOP), subject.Owner);
                    if (current.Evaluate(workshop, EffectCatalog.ProductionSpeed, 1000) != 2000 ||
                        !handle.TryRemove("workrate") || current.Evaluate(workshop, EffectCatalog.ProductionSpeed, 1000) != 1000)
                        throw new InvalidOperationException("Production speed not repaired.");
                    AcceptLog.Info("EFFECT_WORKRATE restored=2000 removed=1000");
                    AcceptLog.Info("EFFECT_WATER restored=4000 removed=2000");
                    var fireSource = EffectSubject.Player(subject.Owner);
                    if (!current.TryInspect(fireSource, EffectCatalog.DiseaseDuration, out var disease) ||
                        disease.Calculated != 200 || !handle.TryRemove("disease") ||
                        !current.TryInspect(fireSource, EffectCatalog.DiseaseDuration, out var normalDisease) ||
                        normalDisease.Calculated != 800) throw new InvalidOperationException("Disease duration not repaired.");
                    AcceptLog.Info("EFFECT_DISEASE restored=" + disease.Calculated + " removed=" + normalDisease.Calculated);
                    if (!current.TryInspect(fireSource, EffectCatalog.FireSpread, out var spreadRate) ||
                        spreadRate.Calculated != 250 || !handle.TryRemove("rain") ||
                        !current.TryInspect(fireSource, EffectCatalog.FireSpread, out var normalFire) ||
                        normalFire.Calculated != 1000) throw new InvalidOperationException("Fire spread not repaired.");
                    AcceptLog.Info("EFFECT_SPREAD restored=" + spreadRate.Calculated + " removed=" + normalFire.Calculated);
                    if (!current.TryInspect(subject, EffectCatalog.RunSpeedBonus, out var running) ||
                        running.Calculated != 1500 || !handle.TryRemove("run") ||
                        !current.TryInspect(subject, EffectCatalog.RunSpeedBonus, out var normalRun) ||
                        normalRun.Calculated != 1000) throw new InvalidOperationException("Running not repaired.");
                    AcceptLog.Info("EFFECT_RUN restored=" + running.Calculated + " removed=" + normalRun.Calculated);
                    if (!GameEffects.TryGet(EffectDomain.Unit, shooter, out var marksman) ||
                        !current.TryInspect(marksman, EffectCatalog.RangedAccuracy, out var accuracy) ||
                        !current.TryInspect(marksman, EffectCatalog.GroundAimScatter, out var scatter) ||
                        accuracy.Calculated != 2000 || scatter.Calculated != 250 ||
                        !handle.TryRemove("scatter") || !handle.TryRemove("precision") ||
                        !current.TryInspect(marksman, EffectCatalog.RangedAccuracy, out var normalAim) ||
                        !current.TryInspect(marksman, EffectCatalog.GroundAimScatter, out var normalSpread) ||
                        normalAim.Calculated != 1000 || normalSpread.Calculated != 1000)
                        throw new InvalidOperationException("Aim not repaired.");
                    AcceptLog.Info("EFFECT_AIM restored=" + accuracy.Calculated + "/" + scatter.Calculated + " removed=1000/1000");
                    if (!current.TryInspect(subject, EffectCatalog.DetectionRange, out var sight) ||
                        sight.Calculated != 2000 || !handle.TryRemove("scout") ||
                        !current.TryInspect(subject, EffectCatalog.DetectionRange, out var normalSight) ||
                        normalSight.Calculated != 1000) throw new InvalidOperationException("Detection range not repaired.");
                    AcceptLog.Info("EFFECT_DETECTION restored=" + sight.Calculated + " removed=" + normalSight.Calculated);
                    if (!current.TryInspect(subject, EffectCatalog.MeleeAttackRate, out var rate) ||
                        rate.Calculated != 1500 || !handle.TryRemove("melee") ||
                        !current.TryInspect(subject, EffectCatalog.MeleeAttackRate, out var plain) ||
                        plain.Calculated != 1000) throw new InvalidOperationException("Melee rate not repaired.");
                    AcceptLog.Info("EFFECT_MELEE restored=" + rate.Calculated + " removed=" + plain.Calculated);
                    if (!GameEffects.TryGet(EffectDomain.Unit, shooter, out var repairedShooter) ||
                        !current.TryInspect(repairedShooter, EffectCatalog.RangedAttackFrameInterval, out var timing) ||
                        timing.Calculated != 12 ||
                        !current.TryInspect(repairedShooter, EffectCatalog.RangedReloadFrameInterval, out var reload) ||
                        reload.Calculated != 3 || !handle.TryRemove("cycle") ||
                        !current.TryInspect(repairedShooter, EffectCatalog.RangedReloadFrameInterval, out var remaining) ||
                        remaining.Calculated != 2 || !handle.TryRemove("reload") || !handle.TryRemove("interval"))
                        throw new InvalidOperationException("Ranged interval not repaired.");
                    AcceptLog.Info("EFFECT_INTERVAL restored=" + timing.Calculated + " reload=" + reload.Calculated + " remaining=" + remaining.Calculated);
                    if (!handle.TryRemove("shield")) throw new InvalidOperationException("Missing shield effect.");
                    if (!GameUnitManagerAPI.Instance.TryGetUnitById(shooter, out var savedArcher) || savedArcher == null ||
                        savedArcher->r_CurrentHealth != 1 || savedArcher->r_MaxHealth != archerMax / 2 || !handle.TryRemove("fraction"))
                        throw new InvalidOperationException("Archer lost the fractional HP state.");
                    var manager = GameProjectileManagerAPI.Instance;
                    if (!manager.IsValid(arrow) || !manager.TryGetProjectileById(arrow, out var p) || p == null ||
                        p->r_GlobalId != serial || p->r_ProjectileType != ProjectileType.ArcherArrow)
                        throw new InvalidOperationException("Projectile missing after repair at " + tick);
                    // The native contact check needs an arrow at body height.
                    p->r_SourceElevation = unit->r_HeightElevation;
                    hit = null;
                    var before = unit->r_CurrentHealth;
                    GameUnitManagerAPI.Instance.DamageUnitRanged(id, arrow, 20);
                    if (hit == null || hit.Attack.Source?.Id != shooter || hit.Target.Id != id || hit.Original <= 0 ||
                        hit.HealthLost != 2 * hit.Original || before - unit->r_CurrentHealth != hit.HealthLost)
                        throw new InvalidOperationException("Launch factor lost after repair, loss=" + hit?.HealthLost);
                    AcceptLog.Info("EFFECT_ARROW serial=" + serial + " original=" + hit.Original + " lost=" + hit.HealthLost);
                    manager.DeleteProjectileSafe(arrow);
                    AcceptLog.Info("EFFECT_REPAIR tick=" + tick + " hp=" + unit->r_MaxHealth);
                }
                if (tick == repairedAt + 3)
                {
                    if (!GameUnitManagerAPI.Instance.TryGetUnitById(shooter, out var restoredArcher) || restoredArcher == null ||
                        restoredArcher->r_CurrentHealth != 1 || restoredArcher->r_MaxHealth != archerMax)
                        throw new InvalidOperationException("Restoring the original maximum rounded 1 HP upwards.");
                    AcceptLog.Info("EFFECT_SHIELD restored=" + shield->r_DemolisherShieldHealth);
                    AcceptLog.Info("EFFECT_FRACTION tick=" + tick + " restored=1/" + archerMax);
                }
                if (repaired != current) throw new InvalidOperationException("Repeated repair.");
                CheckHealingPair(tick - repairedAt, handle);
                if (removedAt == 0)
                {
                    if (handle.GetState("shared")?[0] != 52) throw new InvalidOperationException("Missing host byte.");
                    if (tick - repairedAt >= 420)
                    {
                        if (!handle.TryRemove("shared")) throw new InvalidOperationException("Removal failed.");
                        removedAt = tick;
                    }
                }
                else if (tick - removedAt >= 410) done = true;
            }
            catch (Exception ex) { failure = ex.ToString(); }
        }

        private static readonly int[] Patients = new int[2];
        private static readonly int[] PreviousHealth = new int[2];
        private static int parallel, permanent;

        // Two adjacent pairs away from the original archer and shield fixtures.
        // The divergent rules are repaired before their first live patients spawn.
        private static void SpawnHealingPair()
        {
            var tiles = GameTileManagerAPI.Instance;
            var units = GameUnitManagerAPI.Instance;
            int center = tiles.GetCurrentMapSize() / 2;
            for (int y = center + 12; y <= center + 24; ++y)
                for (int x = center - 24; x <= center - 12; ++x)
                {
                    bool ok = true;
                    for (int k = 0; k < 4; ++k)
                    {
                        int tx = x + k % 2, ty = y + k / 2;
                        if (!tiles.IsTileInsideMapBounds(tx, ty) ||
                            !tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(tx, ty))) ok = false;
                    }
                    if (!ok) continue;
                    for (int k = 0; k < 4; ++k)
                    {
                        int tx = x + k % 2, ty = y + k / 2;
                        int slot = checked((int)units.CreateUnitLocal(subject.Owner, subject.Owner, tx, ty,
                            tiles.GetTileHeight(tiles.GetTileId(tx, ty)),
                            k < 2 ? eChimps.CHIMP_TYPE_SWORDSMAN : eChimps.CHIMP_TYPE_BEDOUIN_HEALER));
                        if (slot <= 0) throw new InvalidOperationException("Cannot spawn healing pair.");
                        if (k < 2) Patients[k] = slot;
                    }
                    return;
                }
            throw new InvalidOperationException("Missing clear healing area.");
        }

        private static void CheckHealingPair(int elapsed, EffectHandle handle)
        {
            if (elapsed == 5) SpawnHealingPair();
            if (elapsed < 10 || elapsed > 370) return;
            var units = GameUnitManagerAPI.Instance;
            if (elapsed == 10)
            {
                permanent = units.GetBedouinHeal(eChimps.CHIMP_TYPE_SWORDSMAN);
                if (permanent != 10) throw new InvalidOperationException("Expected vanilla healing table.");
                for (int i = 0; i < Patients.Length; ++i)
                {
                    int hp = units.GetMaxHealth(Patients[i]) - 8000;
                    if (hp <= 0) throw new InvalidOperationException("Insufficient patient HP.");
                    units.SetCurrentHealth(Patients[i], hp);
                    PreviousHealth[i] = hp;
                }
                return;
            }
            int expected = elapsed <= 210 ? 15 : permanent;
            bool both = true;
            for (int i = 0; i < Patients.Length; ++i)
            {
                int hp = units.GetCurrentHealth(Patients[i]);
                int delta = hp - PreviousHealth[i];
                if (delta != 0 && delta != expected)
                    throw new InvalidOperationException($"Patient {Patients[i]} at {elapsed} gained {delta}, expected {expected}.");
                PreviousHealth[i] = hp;
                both &= delta == expected;
            }
            if (both) parallel++;
            if (elapsed != 210 && elapsed != 370) return;
            AcceptLog.Info($"EFFECT_HEAL_PAIR amount={expected} parallel={parallel}");
            if (parallel < 30) throw new InvalidOperationException("Insufficient simultaneous healing.");
            parallel = 0;
            if (elapsed == 210 && (!handle.TryRemove("heal-given") || !handle.TryRemove("heal-received")))
                throw new InvalidOperationException("Cannot remove repaired healing rates.");
        }

        private static IEnumerable<Wait> Verify(Step step)
        {
            yield return new Until("effect repair, removal and stable continuation", () => done || failure != null);
            Runner.Require(done && failure == null, failure ?? "Repair not observed.");
        }
    }
}
