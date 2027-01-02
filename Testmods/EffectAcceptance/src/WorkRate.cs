using System.Collections.Generic;
using APIShared.Automation;
using APIShared.Modifiers;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Interop.Enums;
using CrusaderDE;
using SHCDESE.Interop;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private static IEnumerable<AutomationWait> CheckWorkRate(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int player = saved.Owner;
            var door = run.InSimulation(mission, () => GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(player));
            bool Free(int x, int y)
            {
                var tiles = GameTileManagerAPI.Instance;
                for (int dy = 0; dy < 4; dy++)
                    for (int dx = 0; dx < 4; dx++)
                        if (!tiles.IsTileInsideMapBounds(x + dx, y + dy) ||
                            !tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(x + dx, y + dy))) return false;
                return true;
            }
            int Place(eMappers mapper, out uint global)
            {
                for (int dy = 8; dy <= 24; dy += 5)
                    for (int dx = -5; dx <= 15; dx += 6)
                    {
                        int x = door.X + dx, y = door.Y + dy;
                        if (run.InSimulation(mission, () => Free(x, y)) &&
                            run.TrySpawnBuilding(mission, player, x, y, mapper, 0x0F, out int id, out global)) return id;
                    }
                throw new System.InvalidOperationException("Cannot place " + mapper);
            }
            int Goods(eGoods good) => GamePlayerManagerAPI.Instance.GetGoodAmount(player, good);
            Place(eMappers.MAPPER_GRANARY, out _);
            yield return run.WaitForTicks(mission, 600);
            Place(eMappers.MAPPER_ARMOURY, out _);
            int wood = run.InSimulation(mission, () => Goods(eGoods.STORED_WOOD_PLANKS));
            Require(wood >= 3, "Missing starting wood.");
            int shop = Place(eMappers.MAPPER_FLETCHER, out uint global);
            GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(shop);
            bool Staffed()
            {
                var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                for (int i = 0; i < units.Length; i++)
                    if (units[i].r_AliveState == AliveState.IsAlive && units[i].r_ControllableForPlayerId == player &&
                        units[i].r_LinkedProductionBuildingId == shop &&
                        units[i].r_LinkedProductionBuildingGlobalId == global) return true;
                return false;
            }
            yield return run.WaitForTicks(mission, 12);
            for (int i = 0; i < 80 && !run.InSimulation(mission, Staffed); i++)
                yield return run.WaitForTicks(mission, 5);
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                System.IO.Path.GetFileNameWithoutExtension(path) + "-workrate.png");
            Require(run.TryCaptureScreenshot(file, out string why), why);
            yield return AutomationWait.Until("workrate screenshot", () => System.IO.File.Exists(file));
            yield return AutomationWait.NextFrame;
            log.LogInfo("WORKRATE_IMAGE " + file);
            Require(run.InSimulation(mission, Staffed), "No worker assigned to workshop.");
            int bows = run.InSimulation(mission, () => Goods(eGoods.STORED_BOWS));
            foreach (int rate in new[] { 2000, 500, 1000 })
            {
                string error = null;
                int count = 0, last = -1, sum = 0, basis = 0;
                try
                {
                    run.InSimulation(mission, () =>
                    {
                        var session = GameEffects.Current;
                        Require(GameEffects.TryGet(EffectDomain.Building, shop, out var subject) &&
                            subject.GlobalId == global && subject.Owner == player, "Wrong workshop.");
                        if (rate == 500) Require(session.For(B).TryApply("slow", EffectCatalog.ProductionSpeed,
                            new EffectTarget(subject), .25m), "Cannot slow workshop.");
                        if (rate == 1000) Require(session.For(A).TryRemove("fast") && session.For(B).TryRemove("slow"),
                            "Cannot remove speed effects.");
                        Require(session.TryInspect(subject, EffectCatalog.ProductionSpeed, out var info) &&
                            info.Calculated == rate, "Wrong restored work rate.");
                        // The current frame can already have elapsed ticks at the old rate.
                        // Start measuring with the first complete frame after the next boundary.
                        int transition = WorkStep(shop, global, out _);
                        intervalTick = tick =>
                        {
                            if (count >= 8 || error != null) return;
                            try
                            {
                                int stamp = WorkStep(shop, global, out basis);
                                if (stamp < 0 || stamp == transition || stamp == last) return;
                                if (last >= 0)
                                {
                                    int duration = stamp - last;
                                    Require(basis > 1 && System.Math.Abs(duration * rate - basis * 1000) < rate,
                                        $"Unexpected work step rate={rate} interval={basis} actual={duration}");
                                    sum += duration;
                                    count++;
                                }
                                last = stamp;
                            }
                            catch (System.Exception ex) { error = ex.ToString(); }
                        };
                        return true;
                    });
                    for (int i = 0; i < 550 && !run.InSimulation(mission, () => count >= 8 || error != null); i++)
                        yield return run.WaitForTicks(mission, 10);
                }
                finally { run.InSimulation(mission, () => { intervalTick = null; return true; }); }
                log.LogInfo($"WORKRATE rate={rate} ticks={sum} steps={count} base={basis} stamp={last} wood={run.InSimulation(mission, () => Goods(eGoods.STORED_WOOD_PLANKS))}");
                Require(error == null && count == 8 && sum * rate == count * basis * 1000,
                    error ?? "No complete workshop sequence.");
            }
            for (int i = 0; i < 350 && run.InSimulation(mission, () => Goods(eGoods.STORED_BOWS) == bows); i++)
                yield return run.WaitForTicks(mission, 10);
            run.InSimulation(mission, () =>
            {
                int consumed = wood - Goods(eGoods.STORED_WOOD_PLANKS);
                int delivered = Goods(eGoods.STORED_BOWS) - bows;
                log.LogInfo($"WORKRATE wood={consumed} bows={delivered}");
                Require(consumed >= 2 && delivered == 1, "Missing wood consumption or bow delivery.");
                return true;
            });
        }

        private static unsafe int WorkStep(int id, uint global, out int basis)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(id, out var b) && b != null &&
                b->r_GlobalId == global && b->r_CurrentHealth > 0, "Lost workshop.");
            basis = (int)b->N00012007;
            return b->r_TimeSpentInProductionTotal1 > 0 ? (int)b->r_TimeSpentInProductionTotal1 : -1;
        }
    }
}
