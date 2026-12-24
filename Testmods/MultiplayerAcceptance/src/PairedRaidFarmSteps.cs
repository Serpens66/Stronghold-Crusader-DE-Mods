using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private const int TunnelerBuildingAttackState = 107;
        private const int RaidFarmHalfWidth = 5;

        private static IEnumerable<Wait> RaidBuildFarm(Step step)
        {
            RequireRole(host: true);
            int owner = LocalPausePlayer();
            int ai = step.Int(0);
            var point = (X: step.Int(1), Y: step.Int(2));
            lock (Gate())
            {
                Runner.Require(owner == 1, "the farm fixture expects the host to own player slot 1");
                var keep = KeepPosition(owner);
                var enemy = KeepPosition(ai);
                int keepDistance = Math.Max(Math.Abs(keep.X - enemy.X), Math.Abs(keep.Y - enemy.Y));
                int farmDistance = Math.Max(Math.Abs(point.X - enemy.X), Math.Abs(point.Y - enemy.Y));
                Runner.Require(farmDistance < keepDistance, "the farm site must be closer to the AI than the host keep");
                RequireRaidFarmParcel(point);
                int wood = GamePlayerManagerAPI.Instance.GetGoodAmount(owner, eGoods.STORED_WOOD_PLANKS);
                int cost = GameBuildingManagerAPI.Instance.GetWoodCost(eStructs.STRUCT_APPLEFARM);
                Runner.Require(wood >= cost, "the host needs enough wood to build the apple farm");
                PlaceMapper(eMappers.MAPPER_APPLEFARM, point.X, point.Y, owner);
            }

            yield return new Until("a live host apple farm at the shared parcel anchor", () => LogBuiltRaidFarm(point, owner));
        }

        private static void RequireRaidFarmParcel((int X, int Y) point)
        {
            var tiles = GameTileManagerAPI.Instance;
            var organisms = tiles.GetOrganismLayer();
            int height = tiles.GetTileHeight(tiles.GetTileId(point.X, point.Y));
            for (int dy = -RaidFarmHalfWidth; dy < RaidFarmHalfWidth; dy++)
                for (int dx = -RaidFarmHalfWidth; dx < RaidFarmHalfWidth; dx++)
                {
                    int x = point.X + dx;
                    int y = point.Y + dy;
                    Runner.Require(tiles.IsTileInsideMapBounds(x, y), $"farm parcel is outside the map at ({x},{y})");
                    int id = tiles.GetTileId(x, y);
                    Runner.Require(tiles.GetTileHeight(id) == height && organisms[id] == 0 &&
                        tiles.GetTilePropertyFlag(id) == TilePropertyFlag.IsLand &&
                        tiles.GetTileType(id) == TileType.OasisGrass && tiles.IsTileWalkableAndUnoccupied(id),
                        $"the centred farm parcel needs clear, level oasis grass at ({x},{y})");
                }
        }

        private static unsafe bool LogBuiltRaidFarm((int X, int Y) point, int owner)
        {
            lock (Gate())
            {
                if (!TryReadRaidFarmAtParcel(point, owner, out int id, out var farm)) return false;
                AcceptLog.Info($"RAID_FARM_READY tile={point.X},{point.Y} anchor={farm->r_TilePositionXBegin}," +
                    $"{farm->r_TilePositionYBegin} building={id}/{farm->r_GlobalId} hp={farm->r_CurrentHealth}");
                return true;
            }
        }

        private static unsafe bool TryReadRaidFarmAtParcel((int X, int Y) point, int owner, out int id, out GameBuilding* farm)
        {
            // Vanilla subtracts half the parcel width from the click point. The 3-by-3 building occupies its corner.
            int x = point.X - RaidFarmHalfWidth;
            int y = point.Y - RaidFarmHalfWidth;
            var tiles = GameTileManagerAPI.Instance;
            id = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
            return TryReadRaidFarm(id, owner, out farm) && farm->r_AliveState == AliveState.IsAlive &&
                farm->r_TilePositionXBegin == x && farm->r_TilePositionYBegin == y;
        }

        private static IEnumerable<Wait> RaidFarmDamage(Step step)
        {
            int ai = step.Int(0);
            var point = (X: step.Int(1), Y: step.Int(2));
            string kind = step.Arg(3);
            Runner.Require(kind == "knight" || kind == "tunneler", "unknown farm attacker");
            var type = kind == "knight" ? eChimps.CHIMP_TYPE_KNIGHT : eChimps.CHIMP_TYPE_TUNNELER;
            var evidence = new FarmDamageEvidence(ai, point, type);
            using (BuildingR3EventHooks.OnBuildingTileTakeDamage.Observable.Subscribe(evidence.Observe))
            {
                yield return new Until("verified raid melee damage at the apple farm " + point, () => evidence.LogHit(kind));
            }
        }

        private static unsafe bool TryReadRaidFarm(int id, int owner, out GameBuilding* farm)
        {
            return BuildingAccess.TryGetById(id, out farm, out _) && farm != null && farm->r_GlobalId != 0 &&
                farm->r_PlayerIdOwner == owner && farm->r_BuildingType == eStructs.STRUCT_APPLEFARM;
        }

        private sealed class FarmDamageEvidence
        {
            private readonly int ai;
            private readonly (int X, int Y) point;
            private readonly eChimps type;
            private readonly Stack<Hit> pending = new Stack<Hit>();
            private string hit;

            internal FarmDamageEvidence(int ai, (int X, int Y) point, eChimps type)
            {
                this.ai = ai;
                this.point = point;
                this.type = type;
            }

            // Runs synchronously on the engine publisher thread. Read only and copy scalars from the pooled args.
            internal unsafe void Observe(BuildingTileTakeDamageEventArgs args)
            {
                if (args.PlayerIdSource != ai || Volatile.Read(ref hit) != null) return;
                if (args.Phase == EventHookPhase.Pre)
                {
                    pending.Push(ReadBefore(args));
                    return;
                }
                if (args.Phase != EventHookPhase.Post || pending.Count == 0) return;
                var before = pending.Pop();
                if (before == null || !TryReadRaidFarm(before.Building, 1, out var farm) ||
                    farm->r_GlobalId != before.BuildingGlobal || farm->r_CurrentHealth >= before.Health) return;

                Volatile.Write(ref hit, FormattableString.Invariant(
                    $"tick={before.Tick} ai={ai} tile={point.X},{point.Y} building={before.Building}/{before.BuildingGlobal} group={before.Group}/{before.GroupGlobal} slot={(int)before.Slot} hp={before.Health}->{farm->r_CurrentHealth}"));
            }

            private unsafe Hit ReadBefore(BuildingTileTakeDamageEventArgs args)
            {
                if (args.Damage <= 0 || !SimulationTickEvents.TryGetCurrentTick(out int tick)) return null;
                var tiles = GameTileManagerAPI.Instance;
                if (!TryReadRaidFarmAtParcel(point, 1, out int id, out var farm) ||
                    tiles.GetTileBuildingId(args.TileId) != id) return null;

                int group = 0;
                uint groupGlobal = 0;
                AITribeStorageRole16? slot = null;
                var units = GameUnitManagerAPI.Instance.GetUnitArray();
                int width = tiles.GetCurrentMapSize();
                for (int i = 0; i < units.Length; i++)
                {
                    var unit = units.GetValuePointer(i);
                    if (!UnitAccess.IsReallyAlive(unit) || unit->r_ControllableForPlayerId != ai) continue;
                    uint targetTile = unit->r_AI_ContextTargetBuildingTileId;
                    if (targetTile == 0 || targetTile >= (uint)(width * width) ||
                        tiles.GetTileBuildingId((int)targetTile) != id) continue;

                    int candidate = unit->r_TribeId;
                    if (unit->r_UnitChimp != type || (group != 0 && candidate != group)) return null;
                    if (type == eChimps.CHIMP_TYPE_TUNNELER && unit->r_AIState != TunnelerBuildingAttackState) continue;
                    slot = ObserveSteps.FindRaidSlot(ai, candidate, out groupGlobal);
                    if (!slot.HasValue || (type == eChimps.CHIMP_TYPE_TUNNELER && slot != AITribeStorageRole16.HarassmentCombat4))
                        return null;
                    group = candidate;
                }
                return slot.HasValue ? new Hit(tick, id, farm->r_GlobalId, farm->r_CurrentHealth, group, groupGlobal, slot.Value) : null;
            }

            internal bool LogHit(string kind)
            {
                string observed = Volatile.Read(ref hit);
                if (observed == null) return false;
                AcceptLog.Info("RAID_FARM_HIT attacker=" + kind + " " + observed);
                return true;
            }

            private sealed class Hit
            {
                internal Hit(int tick, int building, uint buildingGlobal, int health, int group, uint groupGlobal, AITribeStorageRole16 slot)
                {
                    Tick = tick;
                    Building = building;
                    BuildingGlobal = buildingGlobal;
                    Health = health;
                    Group = group;
                    GroupGlobal = groupGlobal;
                    Slot = slot;
                }

                internal readonly int Tick, Building, Health, Group;
                internal readonly uint BuildingGlobal, GroupGlobal;
                internal readonly AITribeStorageRole16 Slot;
            }
        }
    }
}
