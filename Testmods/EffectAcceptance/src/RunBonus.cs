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
        private static IEnumerable<AutomationWait> CheckRun(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int actor = 0, enemy = 0;
            var key = EffectCatalog.RunSpeedBonus;
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, archer, out var ai) &&
                    ai.Owner > 0 && ai.Owner != saved.Owner, "No opponent.");
                var tiles = GameTileManagerAPI.Instance;
                int center = tiles.GetCurrentMapSize() / 2;
                for (int y = center; y < center + 25; y++)
                {
                    int x = center - 7;
                    bool clear = true;
                    for (int i = 0; i <= 14; i++)
                    {
                        if (!tiles.IsTileInsideMapBounds(x + i, y)) { clear = false; break; }
                        int tile = tiles.GetTileId(x + i, y);
                        if (!tiles.IsTileWalkableAndUnoccupied(tile) ||
                            tiles.GetTileHeight(tile) != tiles.GetTileHeight(tiles.GetTileId(x, y)))
                        { clear = false; break; }
                    }
                    if (!clear) continue;
                    int SpawnAt(int player, int tx, eChimps type) => checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(
                        player, player, tx, y, tiles.GetTileHeight(tiles.GetTileId(tx, y)), type));
                    actor = SpawnAt(saved.Owner, x, eChimps.CHIMP_TYPE_KNIGHT);
                    enemy = SpawnAt(ai.Owner, x + 14, eChimps.CHIMP_TYPE_PIKEMAN);
                    Require(actor > 0 && enemy > 0 && actor != enemy, "Charge fixture failed.");
                    return true;
                }
                throw new InvalidOperationException("No flat charge lane.");
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, actor, out var knight) &&
                    GameEffects.Current.TryInspect(knight, key, out var plain) && plain.Calculated == 1000,
                    "Unmarked knight affected.");
                return MarkTimed(actor);
            });
            yield return run.WaitForTicks(mission, 4);
            foreach (int factor in new[] { 2000, 0, 1000 })
            {
                var sample = new RunSample();
                try
                {
                    run.InSimulation(mission, () =>
                    {
                        var session = GameEffects.Current;
                        Require(GameEffects.TryGet(EffectDomain.Unit, actor, out var knight), "Lost knight.");
                        if (factor == 2000) Require(GameTribeManagerAPI.Instance.AttackUnit(Tribe(saved.Owner, actor), enemy),
                            "Charge order rejected.");
                        if (factor == 0) Require(session.For(B).TryApply("slow", key, new EffectTarget(knight), 0m), "Slow failed.");
                        if (factor == 1000) Require(session.For(A).TryRemove("charge") && session.For(B).TryRemove("slow"),
                            "Removal failed.");
                        Require(session.TryInspect(knight, key, out var value) && value.Calculated == factor, "Running rule failed.");
                        return true;
                    });
                    yield return run.WaitForTicks(mission, 2);
                    run.InSimulation(mission, () =>
                    {
                        intervalTick = tick => sample.Observe(actor, factor / 500);
                        return true;
                    });
                    for (int i = 0; i < 80 && !run.InSimulation(mission, () => sample.Finished); ++i)
                        yield return run.WaitForTicks(mission, 2);
                }
                finally { run.InSimulation(mission, () => { intervalTick = null; return true; }); }
                string result = $"RUN scale={factor} {sample.Detail}";
                log.LogInfo(result);
                Require(sample.Passed, result);
            }
        }

        private sealed class RunSample
        {
            private int x, y, last, clock, delay, raw, extra, terrain, matches;
            private bool sawInterpolation;
            internal bool Finished, Passed;
            internal string Detail = "No simulation callback.";

            internal unsafe void Observe(int actor, int bonus)
            {
                if (Finished) return;
                if (!GameUnitManagerAPI.Instance.TryGetUnitById(actor, out var unit) || unit == null ||
                    unit->r_UnitChimp != eChimps.CHIMP_TYPE_KNIGHT)
                { Detail = "Lost knight."; Finished = true; return; }
                byte* slot = (byte*)image + 0x67E8400 + actor * 0x490;
                if (&unit->r_SpeedBonus != (ushort*)(slot + 0x916))
                { Detail = "Bonus layout mismatch."; Finished = true; return; }
                int now = *(int*)(slot + 0x9AC), step = *(int*)(slot + 0x9A8);
                int distance = Math.Max(Math.Abs(unit->r_CurrentWorldPositionX - x), Math.Abs(unit->r_CurrentWorldPositionY - y));
                int strength = (short)unit->r_SpeedBonus;
                // Require consecutive movement ticks and a complete interval on stable ground.
                if (raw == 2 && strength == 2 && now == clock + 1 && step == now && last != step &&
                    extra == 0 && terrain == 0 && delay == unit->r_CurrentSpeed2 && distance > 0)
                {
                    byte* interpolation = (byte*)image + 0x67E8400 + actor * 0x12 + 0xB23F58;
                    int duration = *(short*)(interpolation + 0xE);
                    Detail = $"native={strength} moved={distance} interval={step-last} delay={delay} interpolation={duration} active={*interpolation} matches={matches}";
                    if (distance != bonus + 1 || (*interpolation == 1 && duration != delay + bonus)) { Finished = true; return; }
                    sawInterpolation |= *interpolation == 1;
                    // First step may be part of an interval begun under the previous factor.
                    if (matches++ > 0)
                    {
                        Finished = true;
                        Passed = sawInterpolation && step - last == delay + bonus + 1;
                        return;
                    }
                }
                else if (matches == 0)
                    Detail = $"native={strength} moved={distance} time={now} step={step} delay={delay} extra={extra} terrain={terrain}";
                x = unit->r_CurrentWorldPositionX; y = unit->r_CurrentWorldPositionY;
                last = step; clock = now; raw = strength; delay = unit->r_CurrentSpeed2;
                terrain = *(short*)(slot + 0x74C); extra = *(short*)(slot + 0xA2A);
            }
        }
    }
}
