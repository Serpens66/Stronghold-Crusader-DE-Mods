using System;
using System.Collections.Generic;
using APIShared.Modifiers;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.API.LowLevel;

namespace InGameTestFramework
{
    // Both peers apply identical HP. Only a byte of provider-owned state differs.
    internal static class EffectRepairProbe
    {
        private static readonly EffectKey Key = new EffectKey(FrameworkPlugin.Guid, "effect-repair");
        private static volatile string failure;
        private static volatile bool done;
        private static EffectSession initial, repaired;
        private static EffectSubject subject;
        private static int baseline, repairedAt, removedAt, id;

        internal static void Install(bool client)
        {
            Runner.Register("Paired.Effects", Verify);
            CrusaderLibrary.Instance.LibraryLoaded += _ =>
            {
                try
                {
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
                    return;
                }
                if (tick < 205) return;
                if (!GameUnitManagerAPI.Instance.TryGetUnitById(id, out var unit) || unit == null)
                    throw new InvalidOperationException("Missing test unit.");
                if (initial == null)
                {
                    initial = current;
                    baseline = (int)unit->r_MaxHealth;
                    if (baseline <= 0 || !GameEffects.TryGet(EffectDomain.Unit, id, out subject) ||
                        !handle.TryApply("shared", EffectCatalog.MaximumHealth, new EffectTarget(subject), 2,
                            state: new[] { (byte)(client ? 53 : 52) })) throw new InvalidOperationException("Initial effect failed.");
                    return;
                }
                if (subject.GlobalId != unit->r_GlobalId || unit->r_MaxHealth != baseline * (removedAt == 0 ? 2 : 1))
                    throw new InvalidOperationException("Unexpected HP or generation at tick " + tick);
                if (current == initial)
                {
                    if (tick > 1800) throw new InvalidOperationException("Automatic repair missing.");
                    return;
                }
                if (repaired == null)
                {
                    repaired = current; repairedAt = tick;
                    AcceptLog.Info("EFFECT_REPAIR tick=" + tick + " hp=" + unit->r_MaxHealth);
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
