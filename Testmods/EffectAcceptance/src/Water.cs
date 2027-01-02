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
        private static IEnumerable<AutomationWait> CheckWater(AutomationRun run, ManualLogSource log)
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
                    for (int dx = -5; dx <= 15; dx += 5)
                    {
                        int x = door.X + dx, y = door.Y + dy;
                        if (run.InSimulation(mission, () => Free(x, y)) &&
                            run.TrySpawnBuilding(mission, player, x, y, mapper, 0x0F, out int id, out global)) return id;
                    }
                throw new System.InvalidOperationException("Cannot place " + mapper);
            }
            int pot = Place(eMappers.MAPPER_WATERPOT, out uint potGlobal);
            GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(pot);
            bool Staffed()
            {
                var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                for (int i = 0; i < units.Length; i++)
                    if (units[i].r_AliveState == AliveState.IsAlive && units[i].r_UnitChimp == eChimps.CHIMP_TYPE_FIREMAN &&
                        units[i].r_ControllableForPlayerId == player && units[i].r_LinkedProductionBuildingId == pot &&
                        units[i].r_LinkedProductionBuildingGlobalId == potGlobal &&
                        (units[i].r_AIState == 1 || units[i].r_AIState == 2)) return true;
                return false;
            }
            yield return run.WaitForTicks(mission, 24);
            foreach (int expected in new[] { 4000, 2000 })
            {
                for (int i = 0; i < 80 && !run.InSimulation(mission, Staffed); i++)
                    yield return run.WaitForTicks(mission, 5);
                Require(run.InSimulation(mission, Staffed), "Water pot has no available fireman.");
                int house = Place(eMappers.MAPPER_WOODSMAN, out uint global);
                GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(house);
                yield return run.WaitForTicks(mission, 12);
                string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    System.IO.Path.GetFileNameWithoutExtension(path) + "-water-" + expected + ".png");
                Require(run.TryCaptureScreenshot(file, out string why), why);
                yield return AutomationWait.Until("water screenshot", () => System.IO.File.Exists(file));
                yield return AutomationWait.NextFrame;
                log.LogInfo("WATER_IMAGE " + file);
                run.InSimulation(mission, () =>
                {
                    Require(GameEffects.TryGet(EffectDomain.Building, pot, out var source) &&
                        source.GlobalId == potGlobal && source.Owner == player, "Missing pot.");
                    Require(GameEffects.TryGet(EffectDomain.Building, house, out var target) &&
                        target.GlobalId == global && target.Owner == player &&
                        GameEffects.Current.TryInspect(target, EffectCatalog.FireProtection, out var info) &&
                        info.Calculated == expected, "Wrong protection before throw.");
                    ClearConstructionTimer(house, global);
                    Require(WaterTimer(house, global) == 0, "House not ready.");
                    GameBuildingManagerAPI.Instance.SetOnFireTicks(house, 1);
                    Require(WaterTimer(house, global) == -1, "House did not ignite.");
                    return true;
                });
                int timer = -1;
                for (int i = 0; i < 250 && timer < 0; i++)
                {
                    yield return run.WaitForTicks(mission, 3);
                    timer = run.InSimulation(mission, () => WaterTimer(house, global));
                }
                log.LogInfo($"WATER house={house} expected={expected} observed={timer}");
                Require(timer <= expected && timer > expected - 50, "Unexpected water cooldown " + timer);
                if (expected == 4000)
                {
                    run.InSimulation(mission, () =>
                    {
                        int before = WaterTimer(house, global);
                        Require(GameEffects.Current.For(A).TryRemove("water") && before > 2000 &&
                            WaterTimer(house, global) == before, "Removal changed an existing timer.");
                        return true;
                    });
                    yield return run.WaitForTicks(mission, 5);
                    Require(run.InSimulation(mission, () => WaterTimer(house, global) < timer &&
                        WaterTimer(house, global) > 2000), "Cooldown no longer ticking.");
                }
            }
        }

        private static unsafe void ClearConstructionTimer(int id, uint global)
        {
            // B4BF9 initializes new buildings to 400 or 2000. Isolate the later water throw.
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(id, out var b) && b != null &&
                b->r_GlobalId == global && b->r_OnFireTicks == 0 && b->p_CooldownTimer <= 2000, "Invalid new house.");
            b->p_CooldownTimer = 0;
        }

        private static unsafe int WaterTimer(int id, uint global)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(id, out var b) && b != null &&
                b->r_GlobalId == global && b->r_CurrentHealth > 0, "Lost burning house.");
            return b->r_OnFireTicks != 0 ? -1 : b->p_CooldownTimer;
        }
    }
}
