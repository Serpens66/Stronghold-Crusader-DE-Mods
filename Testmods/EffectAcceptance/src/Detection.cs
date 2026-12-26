using System;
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
        private static IEnumerable<AutomationWait> Detection(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int scout = 0, control = 0, assassin = 0, ambusher = 0;
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, archer, out var ai) &&
                    ai.Owner > 0 && ai.Owner != saved.Owner, "No opponent.");
                scout = Spawn(saved.Owner, -6, eChimps.CHIMP_TYPE_SWORDSMAN);
                control = Spawn(saved.Owner, -2, eChimps.CHIMP_TYPE_SWORDSMAN);
                assassin = Spawn(ai.Owner, 22, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                ambusher = Spawn(ai.Owner, 22, eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER);
                return true;
            });
            yield return run.WaitForTicks(mission, 5);
            run.InSimulation(mission, () => MarkTimed(scout));
            foreach (int scale in new[] { 4, 2, 1 })
            {
                run.InSimulation(mission, () =>
                {
                    var session = GameEffects.Current;
                    var key = EffectCatalog.DetectionRange;
                    Require(GameEffects.TryGet(EffectDomain.Unit, scout, out var unit), "Lost scout.");
                    if (scale == 2) Require(session.For(B).TryApply("fog", key, new EffectTarget(unit), .5m), "Fog failed.");
                    if (scale == 1) Require(session.For(A).TryRemove("scouting") && session.For(B).TryRemove("fog"), "Removal failed.");
                    Require(session.TryInspect(unit, key, out var value) && value.Calculated == scale * 1000 &&
                        GameEffects.TryGet(EffectDomain.Unit, control, out var plain) &&
                        session.TryInspect(plain, key, out var other) && other.Calculated == 1000, "Variant selection failed.");
                    return true;
                });
                // Each target scans on its own staggered clock. Match a pair of cached
                // distances to one observed geometry, never to two unrelated ticks.
                var first = new HashSet<(int raw, int seen)>();
                var second = new HashSet<(int raw, int seen)>();
                string a = "", b = "";
                bool one = false, two = false;
                try
                {
                    run.InSimulation(mission, () =>
                    {
                        intervalTick = tick =>
                        {
                            if (!one) one = CheckDetection(scout, control, assassin, scale, first, out a);
                            if (!two) two = CheckDetection(scout, control, ambusher, scale, second, out b);
                        };
                        return true;
                    });
                    for (int attempt = 0; attempt < 48 && !run.InSimulation(mission, () => one && two); ++attempt)
                        yield return run.WaitForTicks(mission, 5);
                }
                finally { run.InSimulation(mission, () => { intervalTick = null; return true; }); }
                string sample = $"DETECTION scale={scale} assassin={a} ambusher={b}";
                log.LogInfo(sample);
                Require(one && two, sample);
            }
        }

        private static unsafe bool CheckDetection(int scout, int control, int hidden, int scale,
            HashSet<(int raw, int seen)> samples, out string sample)
        {
            var api = GameUnitManagerAPI.Instance;
            if (!api.TryGetUnitById(scout, out var s) || !api.TryGetUnitById(control, out var c) ||
                !api.TryGetUnitById(hidden, out var h) || s == null || c == null || h == null)
                throw new InvalidOperationException("Lost detection fixture.");
            int far = DetectionDistance(s, h), near = DetectionDistance(c, h);
            int expected = Math.Min(near, (far + scale - 1) / scale);
            if (s->r_SelectionAllowed != 0 && c->r_SelectionAllowed != 0 &&
                near > 160 && near < far && far <= 320)
                samples.Add((near, expected));
            int raw = h->r_WorldDistanceToNearestEnemy, seen = (int)h->r_NearestEnemyWorldTiles;
            sample = $"raw:{raw},seen:{seen},currentScout:{far},currentControl:{near},pairs:{samples.Count}";
            return samples.Contains((raw, seen));
        }

        private static unsafe int DetectionDistance(GameUnit* a, GameUnit* b)
        {
            int dx = Math.Abs(a->r_CurrentWorldPositionX - b->r_CurrentWorldPositionX);
            int dy = Math.Abs(a->r_CurrentWorldPositionY - b->r_CurrentWorldPositionY);
            int min = Math.Min(dx, dy), max = Math.Max(dx, dy);
            return max == 0 ? 0 : max + (2 * min / 5) * min / max;
        }
    }
}
