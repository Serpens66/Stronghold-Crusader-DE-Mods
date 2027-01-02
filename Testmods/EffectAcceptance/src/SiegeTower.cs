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
        // Geometry from PathfindingTestMap.SiegeTower. Rebuild the deployment so that the
        // engine assigns both ends of the live link instead of trusting editor object IDs.
        private static unsafe void PrepareTowerSite(int owner)
        {
            var buildings = GameBuildingManagerAPI.Instance;
            var ids = new List<int>();
            buildings.GetAllBuildings(ids, buildingType: eStructs.STRUCT_SIEGE_TOWER);
            Require(ids.Count == 1 && buildings.TryGetBuildingById(ids[0], out var b) && b != null &&
                b->r_PlayerIdOwner != owner, "Unexpected map tower layout.");
            buildings.DeleteBuildingSafe(ids[0]);
            var units = GameUnitManagerAPI.Instance;
            ids.Clear();
            units.GetAllUnits(ids);
            foreach (int id in ids)
            {
                if (!units.TryGetUnitById(id, out var u) || u == null || u->r_ControllableForPlayerId == owner ||
                    u->r_ControllableForPlayerId == 0 || u->r_UnitChimp == eChimps.CHIMP_TYPE_LORD) continue;
                int x = u->r_CurrentWorldPositionX / 8, y = u->r_CurrentWorldPositionY / 8;
                if (Math.Abs(x - 376) <= 12 && Math.Abs(y - 398) <= 12) units.DeleteUnitSafe(id);
            }
        }
        private static int At(int owner, int x, int y, eChimps type)
        {
            var t = GameTileManagerAPI.Instance;
            Require(t.IsTileInsideMapBounds(x, y), "Tower site outside map.");
            int tile = t.GetTileId(x, y);
            Require(t.IsTileWalkableAndUnoccupied(tile), "Occupied siege position " + x + "," + y);
            return checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, x, y, t.GetTileHeight(tile), type));
        }
        private static unsafe int Tribe(int player, int id)
        {
            var tribes = GameTribeManagerAPI.Instance;
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(id, out var u) && u != null && u->r_ControllableForPlayerId == player, "Bad tower actor.");
            if (u->r_TribeId != 0) return u->r_TribeId;
            int tribe = checked((int)tribes.Create(player));
            Require(tribe > 0 && tribes.AssignUnit(tribe, id) && u->r_TribeId == tribe, "Tribe rejected.");
            return tribe;
        }
        private static unsafe bool Mounted(int[] crew)
        {
            foreach (int id in crew)
                if (!GameUnitManagerAPI.Instance.TryGetUnitById(id, out var u) || u == null || u->r_AIState != 5) return false;
            return true;
        }
        private static unsafe string DescribeTower(int tower, int[] crew)
        {
            var result = "";
            foreach (int id in new[] { tower, crew[0], crew[1], crew[2], crew[3] })
                if (GameUnitManagerAPI.Instance.TryGetUnitById(id, out var u) && u != null)
                    result += $" {id}@{u->r_CurrentWorldPositionX / 8},{u->r_CurrentWorldPositionY / 8} state={u->r_AIState} link={u->r_LinkedProductionBuildingId}/{u->r_LinkedProductionBuildingGlobalId}";
            var ids = new List<int>();
            GameBuildingManagerAPI.Instance.GetAllBuildings(ids, buildingType: eStructs.STRUCT_SIEGE_TOWER);
            return result + " structures=" + string.Join(",", ids);
        }

        private static unsafe bool Linked(int id, uint global)
        {
            return GameUnitManagerAPI.Instance.TryGetUnitById(id, out var u) && u != null &&
                u->r_GlobalId == global && u->r_LinkedProductionBuildingId > 0 &&
                GameBuildingManagerAPI.Instance.TryGetBuildingById(u->r_LinkedProductionBuildingId, out var b) &&
                b != null && b->r_AliveState == AliveState.IsAlive && b->r_BuildingType == eStructs.STRUCT_SIEGE_TOWER;
        }
        private static unsafe int TowerPair(out int unitHp, out int proxyHp)
        {
            var ids = new List<int>();
            GameBuildingManagerAPI.Instance.GetAllBuildings(ids, buildingType: eStructs.STRUCT_SIEGE_TOWER);
            Require(ids.Count == 1, "Expected a single deployed siege tower, found " + ids.Count);
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(ids[0], out var b) && b != null &&
                b->r_BuildingType == eStructs.STRUCT_SIEGE_TOWER, "No deployment.");
            int unit = b->N00001757;
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(unit, out var u) && u != null &&
                u->r_UnitChimp == eChimps.CHIMP_TYPE_SIEGE_TOWER && u->r_GlobalId == b->N000017CB &&
                u->r_LinkedProductionBuildingId == ids[0] && (u->r_LinkedProductionBuildingGlobalId == 0 || u->r_LinkedProductionBuildingGlobalId == b->r_GlobalId),
                $"Unlinked tower unit={unit}/{b->N000017CB}, proxy={ids[0]}/{b->r_GlobalId}, unitGlobal={(u == null ? 0 : u->r_GlobalId)}");
            unitHp = (int)u->r_MaxHealth;
            proxyHp = b->r_MaxHealth;
            Require(unitHp > 0 && proxyHp > 0 && (long)unitHp * proxyHp <= int.MaxValue, "Invalid tower maxima.");
            return unit;
        }

        private static IEnumerable<AutomationWait> Tower(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            run.InSimulation(mission, () => { PrepareTowerSite(player); return true; });
            yield return run.WaitForTicks(mission, 50);
            int tower = run.InSimulation(mission, () => At(player, 376, 398, eChimps.CHIMP_TYPE_SIEGE_TOWER));
            var crew = run.InSimulation(mission, () => new[]{
                At(player,375,395,eChimps.CHIMP_TYPE_ENGINEER),At(player,376,395,eChimps.CHIMP_TYPE_ENGINEER),
                At(player,375,401,eChimps.CHIMP_TYPE_ENGINEER),At(player,376,401,eChimps.CHIMP_TYPE_ENGINEER)});
            yield return run.WaitForTicks(mission, 8);
            uint global = run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, tower, out var identity), "Mobile tower missing.");
                foreach (int id in crew)
                    Require(GameTribeManagerAPI.Instance.ManSiegeEquipmentEx(Tribe(player, id), tower, unchecked((int)identity.GlobalId)), "Mount rejected.");
                return identity.GlobalId;
            });
            for (int i = 0; i < 15 && !run.InSimulation(mission, () => Mounted(crew)); i++)
                yield return run.WaitForTicks(mission, 100);
            Require(run.InSimulation(mission, () => Mounted(crew)), "Crew failed to mount: " + run.InSimulation(mission, () => DescribeTower(tower, crew)));
            run.InSimulation(mission, () =>
            {
                var tiles = GameTileManagerAPI.Instance;
                int wall = tiles.GetTileId(380, 398);
                Require((tiles.GetTilePropertyFlag(wall) & TilePropertyFlag.IsWall) != 0, "Missing target wall.");
                Require(GameTribeManagerAPI.Instance.AttackWall(Tribe(player, tower), wall), "Attack rejected.");
                return true;
            });
            for (int i = 0; i < 20 && !run.InSimulation(mission, () => Linked(tower, global)); i++)
            {
                if (i % 5 == 0) log.LogInfo("Deployment " + run.InSimulation(mission, () => DescribeTower(tower, crew)));
                yield return run.WaitForTicks(mission, 150);
            }
            Require(run.InSimulation(mission, () => Linked(tower, global)), "Deployment failed: " + run.InSimulation(mission, () => DescribeTower(tower, crew)));
            yield return run.WaitForTicks(mission, 25);
            int hp = 0, proxy = 0;
            int unit = run.InSimulation(mission, () =>
            {
                int id = TowerPair(out hp, out proxy);
                Require(GameEffects.TryGet(EffectDomain.Unit, id, out var subject), "Missing deployed tower identity.");
                Require(GameEffects.Current.For(A).TryApply("tower", EffectCatalog.MaximumHealth, new EffectTarget(subject), 0.5m), "Tower effect rejected.");
                return id;
            });
            yield return run.WaitForTicks(mission, 6);
            run.InSimulation(mission, () =>
            {
                Require(TowerPair(out int reduced, out int linked) == unit && reduced == (hp + 1) / 2 && linked == (proxy + 1) / 2,
                    $"Tower projection {hp}/{proxy} -> {reduced}/{linked}");
                Require(GameEffects.Current.For(A).TryRemove("tower"), "Tower effect removal.");
                return true;
            });
            yield return run.WaitForTicks(mission, 6);
            run.InSimulation(mission, () =>
            {
                Require(TowerPair(out int full, out int linked) == unit && full == hp && linked == proxy, "Tower failed to restore.");
                log.LogInfo($"Verified siege tower unit={unit} maximum={hp} proxy={proxy}");
                return true;
            });
        }
    }
}
