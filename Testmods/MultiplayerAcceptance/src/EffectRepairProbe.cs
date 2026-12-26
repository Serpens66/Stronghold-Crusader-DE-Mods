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
                    if (!GameplayEffects.TryEnable(EffectCatalog.MeleeAttackRate, out error) ||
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
                        if (!handle.TryApply("melee", EffectCatalog.MeleeAttackRate, new EffectTarget(subject), client ? .5m : 1.5m) ||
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

        private static IEnumerable<Wait> Verify(Step step)
        {
            yield return new Until("effect repair, removal and stable continuation", () => done || failure != null);
            Runner.Require(done && failure == null, failure ?? "Repair not observed.");
        }
    }
}
