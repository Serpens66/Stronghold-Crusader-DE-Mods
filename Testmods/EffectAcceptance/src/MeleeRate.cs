using System;
using System.Collections.Generic;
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
        private static unsafe int DuelOpponent(int actor, int player)
        {
            var units = GameUnitManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            Require(units.TryGetUnitById(actor, out var u) && u != null, "Lost swordsman.");
            foreach (var direction in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
            {
                int x = u->r_CurrentTilePositionX + direction.Item1;
                int y = u->r_CurrentTilePositionY + direction.Item2;
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int tile = tiles.GetTileId(x, y);
                if (!tiles.IsTileWalkableAndUnoccupied(tile)) continue;
                int id = checked((int)units.CreateUnitLocal(player, player, x, y,
                    tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_SWORDSMAN));
                if (id > 0) return id;
            }
            throw new InvalidOperationException("No adjacent tile for duel.");
        }

        private static IEnumerable<AutomationWait> MeleeRate(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            var rate = EffectCatalog.MeleeAttackRate;
            int actor = 0, enemy = 0, tick = 0;
            var forward = new Dictionary<int, int>();
            var reverse = new Dictionary<int, int>();
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.Current.For(A).TryApply("duel", EffectCatalog.Incoming,
                    new EffectTarget(domain: EffectDomain.Unit), 0m), "Duel protection failed.");
                actor = Spawn(saved.Owner, 0, eChimps.CHIMP_TYPE_SWORDSMAN);
                return true;
            });
            yield return run.WaitForTicks(mission, 5);
            run.InSimulation(mission, () => MarkTimed(actor));
            yield return run.WaitForTicks(mission, 4);
            using (UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(e =>
            {
                if (e.Phase != EventHookPhase.Post) return;
                var hits = e.AttackingUnitId == actor && e.DamagedUnitId == enemy ? forward :
                    e.AttackingUnitId == enemy && e.DamagedUnitId == actor ? reverse : null;
                if (hits == null) return;
                hits.TryGetValue(tick, out int n);
                hits[tick] = n + 1;
            }))
            {
                try
                {
                    run.InSimulation(mission, () =>
                    {
                        Require(GameEffects.TryGet(EffectDomain.Unit, archer, out var ai) &&
                            ai.Owner > 0 && ai.Owner != saved.Owner, "No opponent.");
                        intervalTick = value => tick = value;
                        enemy = DuelOpponent(actor, ai.Owner);
                        return true;
                    });
                    yield return run.WaitForTicks(mission, 20);
                    foreach (int expected in new[] { 1500, 750, 500, 1000 })
                    {
                        int start = run.InSimulation(mission, () =>
                        {
                            var session = GameEffects.Current;
                            Require(GameEffects.TryGet(EffectDomain.Unit, actor, out var unit), "Lost fighter.");
                            if (expected == 750) Require(session.For(B).TryApply("slow", rate,
                                new EffectTarget(unit), .5m), "Cannot slow fighter.");
                            if (expected == 500) Require(session.For(A).TryRemove("haste"), "Cannot remove haste.");
                            if (expected == 1000) Require(session.For(B).TryRemove("slow"), "Cannot remove slow.");
                            Require(session.TryInspect(unit, rate, out var breakdown) &&
                                breakdown.Calculated == expected, "Wrong melee rate " + expected);
                            return tick + 4;
                        });
                        yield return run.WaitForTicks(mission, 48);
                        run.InSimulation(mission, () =>
                        {
                            int hits = 0, control = 0;
                            for (int i = start; i < start + 40; ++i)
                            {
                                forward.TryGetValue(i, out int n);
                                reverse.TryGetValue(i, out int m);
                                hits += n;
                                control += m;
                            }
                            log.LogInfo($"MELEE_RATE rate={expected} ticks=40 hits={hits} control={control}");
                            Require(control == 40 && hits == expected / 25, "Unexpected melee cadence.");
                            return true;
                        });
                    }
                }
                finally { run.InSimulation(mission, () => { intervalTick = null; return true; }); }
            }
        }
    }
}
