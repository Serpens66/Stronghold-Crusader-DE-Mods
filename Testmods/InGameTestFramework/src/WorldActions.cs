using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared;
using CrusaderDE;
using RedBird.Core.Memory;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    public static unsafe class WorldActions
    {
        // Sixth CreatePrefab argument: 0x0F lets the game pick the sprites, 0 tears the picture of the building apart.
        // Tests.ps1 validate rejects other literals without a "variation:" comment that gives the reason.
        public const int AutomaticSpriteVariation = 0x0F;
        private static object engine;
        public static object Engine()
        {
            if (engine != null) return engine;
            FieldInfo field = typeof(EngineInterface).GetField("threadLock", BindingFlags.NonPublic | BindingFlags.Static);
            Runner.Require(field != null, "native monitor contract changed");
            return engine = field.GetValue(null);
        }

        public static int Local()
        {
            int local = PlayerPerspectiveAPI.GetControlledPlayerId();
            Runner.Require(local >= 1, "needs a participating local player");
            return local;
        }

        public static bool TryFindBuilding(int owner, eStructs type, out int x, out int y)
        {
            x = y = 0;
            SimpleNativeArray<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
            for (int index = 0; index < buildings.Length; index++)
            {
                GameBuilding* building = buildings.GetValuePointer(index);
                if (building->r_AliveState == AliveState.None || building->r_BuildingType != type || building->r_PlayerIdOwner != owner)
                    continue;
                x = building->r_TilePositionXBegin;
                y = building->r_TilePositionYBegin;
                return true;
            }
            return false;
        }

        public static void PlaceBuildings(int local)
        {
            // From the keep door, not the wandering lord, so the same start place gives the same layout in every run.
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(local);
            int x = door.X, y = door.Y;
            // Not every start has a granary; chickens and the Hunter's delivery both need one.
            if (!TryFindBuilding(local, eStructs.STRUCT_GRANARY, out int gx, out int gy))
                Runner.Require(Place(local, x, y, eMappers.MAPPER_GRANARY, eStructs.STRUCT_GRANARY, 8, out gx, out gy), "no free granary site");
            Runner.Require(Place(local, gx, gy, eMappers.MAPPER_HUNTER, eStructs.STRUCT_HUNTERS_HUT, 10, out _, out _), "no free Hunter's Hut site");
        }

        public static int CountBuildings(int owner, eStructs type)
        {
            int count = 0;
            SimpleNativeArray<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
            for (int index = 0; index < buildings.Length; index++)
            {
                GameBuilding* building = buildings.GetValuePointer(index);
                if (building->r_AliveState != AliveState.None && building->r_BuildingType == type && building->r_PlayerIdOwner == owner)
                    count++;
            }
            return count;
        }

        public static bool Place(int local, int x, int y, eMappers mapper, eStructs type, int firstRadius, out int placedX, out int placedY, bool bypassGroundRules = false)
        {
            placedX = x;
            placedY = y;
            int scale = BuildingScales.GetScale(mapper);
            int before = CountBuildings(local, type);
            for (int radius = firstRadius; radius < firstRadius + 40; radius += 2)
            {
                foreach ((int dx, int dy) in new[] { (radius, 0), (-radius, 0), (0, radius), (0, -radius), (radius, radius), (-radius, -radius), (radius, -radius), (-radius, radius) })
                {
                    // The return value is a native status residue, not proof: a rejected site can return non-zero.
                    GameBuildingManagerAPI.Instance.CreatePrefab(local, x + dx, y + dy, mapper, scale, AutomaticSpriteVariation, true, bypassGroundRules);
                    if (CountBuildings(local, type) == before)
                        continue;
                    placedX = x + dx;
                    placedY = y + dy;
                    AcceptLog.Info("HUNT_PLACED " + mapper + " at=" + (x + dx) + "," + (y + dy));
                    return true;
                }
            }
            return false;
        }

        public static bool TryKillUnit(int unitId)
        {
            if (APIShared.UnitAccess.TryGetById(unitId, out GameUnit* _, out _))
                GameUnitManagerAPI.Instance.KillUnit(unitId);
            else
                return false;
            return true;
        }

    }
}
