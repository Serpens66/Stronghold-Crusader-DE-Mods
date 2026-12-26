using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Modifiers;
using APIShared.Automation;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private static unsafe int OccupyGate(int player, int id, out EffectSubject gate)
        {
            var buildings = GameBuildingManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            Require(buildings.TryGetBuildingById(id, out var b) && b != null && b->r_CapturedByPlayerId == 0, "Invalid gate.");
            Require(GameEffects.TryGet(EffectDomain.Building, id, out gate) && gate.Owner != player && gate.Owner != 0, "Invalid builder.");
            for (int dx = 0; dx < b->r_OccupyTileGridSize; dx++)
                for (int dy = 0; dy < b->r_OccupyTileGridSize; dy++)
                {
                    int x = b->r_TilePositionXBegin + dx, y = b->r_TilePositionYBegin + dy;
                    int tile = tiles.GetTileId(x, y);
                    if (tiles.GetTileBuildingId(tile) != id || tiles.GetTileUnitId(tile) != 0 ||
                        (tiles.GetTilePropertyFlag(tile) & (TilePropertyFlag.IsWall | TilePropertyFlag.IsElevated)) == 0) continue;
                    Require(GameUnitManagerAPI.Instance.CreateUnitLocal(player, player, x, y, tiles.GetTileHeight(tile),
                        eChimps.CHIMP_TYPE_MACEMAN) > 0, "No gate attacker.");
                    return b->r_MaxHealth;
                }
            throw new InvalidOperationException("No free enemy gate roof on " + id);
        }

        private static unsafe bool Captured(EffectSubject gate, int player)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(gate.Id, out var b) && b != null &&
                b->r_GlobalId == gate.GlobalId && b->r_PlayerIdOwner == gate.Owner, "Gate changed identity or builder.");
            return b->r_CapturedByPlayerId == player;
        }

        private static IEnumerable<AutomationWait> CaptureGate(AutomationRun run, ManualLogSource log, bool shared)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int owner = run.InSimulation(mission, () =>
            {
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
                    if (p != player && GamePlayerManagerAPI.Instance.IsPlayerIdValid(p) && GamePlayerManagerAPI.Instance.IsAIPlayer(p))
                        return p;
                throw new InvalidOperationException("No enemy for gate.");
            });
            int created = run.InSimulation(mission, () =>
            {
                var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(owner);
                var buildings = GameBuildingManagerAPI.Instance;
                const eMappers mapper = eMappers.MAPPER_GATE_STONE1A;
                var ids = new List<int>();
                buildings.GetAllBuildings(ids, buildingType: eStructs.STRUCT_GATE_INNER);
                var existing = new HashSet<int>(ids);
                for (int radius = 16; radius < 50; radius += 2)
                    foreach (var direction in new[] { -1, 1 })
                    {
                        int x = door.X + radius * direction, y = door.Y;
                        if (!GameTileManagerAPI.Instance.IsTileInsideMapBounds(x, y)) continue;
                        buildings.CreatePrefab(owner, x, y, mapper, BuildingScales.GetScale(mapper), 0x0F, true);
                        ids.Clear();
                        buildings.GetAllBuildings(ids, buildingType: eStructs.STRUCT_GATE_INNER);
                        foreach (int candidate in ids) if (!existing.Contains(candidate)) return candidate;
                    }
                throw new InvalidOperationException("No gate site.");
            });
            yield return run.WaitForTicks(mission, 8);
            EffectSubject gate = default;
            int baseline = run.InSimulation(mission, () =>
            {
                int hp = OccupyGate(player, created, out gate);
                var handle = GameEffects.Current.For(A);
                Require(handle.TryApply("builder", EffectCatalog.MaximumHealth, new EffectTarget(domain: EffectDomain.Building,
                    owner: gate.Owner, categories: new[] { GameEffects.Gatehouses }), 0.5m), "Missing builder category.");
                Require(handle.TryApply("occupier", EffectCatalog.MaximumHealth, new EffectTarget(gate, owner: player), 2),
                    "Missing occupier rule.");
                return hp;
            });
            yield return run.WaitForTicks(mission, 5);
            yield return AutomationWait.Until("native gate capture", () => run.InSimulation(mission, () => Captured(gate, player)));
            int actual = run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Building, gate.Id, out var live) && live.Owner == gate.Owner &&
                    GameEffects.Current.GetActive(live).Length == 1, "Gate effects followed the occupier.");
                int hp = Well(gate.Id, gate.GlobalId);
                Require(hp * 2 == baseline, "Gate lost builder modifier " + hp + "/" + baseline);
                var handle = GameEffects.Current.For(A);
                Require(handle.TryRemove("builder") && handle.TryRemove("occupier"), "Gate expiry failed.");
                return hp;
            });
            yield return run.WaitForTicks(mission, 5);
            Require(run.InSimulation(mission, () => Captured(gate, player) && Well(gate.Id, gate.GlobalId) == baseline),
                "Gate HP did not recover during occupation.");
            log.LogInfo($"Gate {gate.Id} owner={gate.Owner} occupier={player} HP {baseline}/{actual}/{baseline}");
            int bridge = run.InSimulation(mission, () => PlaceBridge(gate));
            yield return run.WaitForTicks(mission, 8);
            run.InSimulation(mission, () => BridgeDamage(gate, bridge, player, log, shared));
        }

        private static unsafe int PlaceBridge(EffectSubject gate)
        {
            var api = GameBuildingManagerAPI.Instance;
            Require(api.TryGetBuildingById(gate.Id, out var b) && b != null && b->r_GlobalId == gate.GlobalId, "Missing gate.");
            var ids = new List<int>();
            api.GetAllBuildings(ids, buildingType: eStructs.STRUCT_DRAWBRIDGE);
            var prior = new HashSet<int>(ids);
            const eMappers mapper = eMappers.MAPPER_DRAWBRIDGE;
            int size = BuildingScales.GetScale(mapper);
            int x = b->r_TilePositionXBegin, y = b->r_TilePositionYBegin;
            var tiles = GameTileManagerAPI.Instance;
            int width = (int)b->r_OccupyTileGridSize;
            foreach (var corner in new[] { (x - size, y), (x + width, y), (x, y - size), (x, y + width) })
            {
                bool empty = true;
                for (int i = 0; i < size; i++)
                    for (int j = 0; j < size; j++)
                        if (!tiles.IsTileInsideMapBounds(corner.Item1 + i, corner.Item2 + j) ||
                            !tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(corner.Item1 + i, corner.Item2 + j))) empty = false;
                if (!empty) continue;
                // variation: this type may read the value as its direction, so the tested 0 stays.
                api.CreatePrefab(gate.Owner, corner.Item1, corner.Item2, mapper, size, 0, true, true);
                ids.Clear();
                api.GetAllBuildings(ids, buildingType: eStructs.STRUCT_DRAWBRIDGE);
                foreach (int candidate in ids) if (!prior.Contains(candidate)) return candidate;
            }
            throw new InvalidOperationException("No adjacent drawbridge. Size " + size);
        }

        private static unsafe bool BridgeDamage(EffectSubject gate, int bridge, int player, ManualLogSource log, bool shared)
        {
            var api = GameBuildingManagerAPI.Instance;
            Require(api.TryGetBuildingById(gate.Id, out var b) && b != null && b->r_GlobalId == gate.GlobalId, "Missing gate.");
            Require(api.TryGetBuildingById(bridge, out var d) && d != null && d->r_BuildingType == eStructs.STRUCT_DRAWBRIDGE &&
                d->r_AliveState == AliveState.IsAlive && d->r_PlayerIdOwner == gate.Owner, "No live bridge.");
            uint global = d->r_GlobalId;
            var handle = GameEffects.Current.For(A);
            Require(handle.TryApply("protect", EffectCatalog.Incoming, new EffectTarget(gate), 0), "Gate protection failed.");
            for (int attempt = 0; attempt < (shared ? 3 : 2); attempt++)
            {
                int hp = b->r_CurrentHealth;
                HitDecision direct = null;
                int contacts = 0;
                void Observe(HitDecision hit)
                {
                    if (hit.Attack.Kind == HitKind.BuildingDirect && hit.Target.Domain == EffectDomain.Building &&
                        hit.Target.Id == gate.Id && hit.Target.GlobalId == gate.GlobalId)
                    { direct = hit; ++contacts; }
                }
                // A collapse can report another victim before the direct call returns.
                DamageModifiers.Applied += Observe;
                try
                {
                    // The public Damage helper uses attack mode 0. Only mode 1 runs the drawbridge branch.
                    SHCDESE.Detours.BulkBuildingDetours.c_game_buildingtile_take_damage_hook_impl(
                        GameTileManagerAPI.Instance.GetTileManager(), (int)b->r_TileIdBegin, b->r_TilePositionXBegin,
                        b->r_TilePositionYBegin, attempt == 2 ? 30000 : 20, 0, player, 1, 0);
                }
                finally { DamageModifiers.Applied -= Observe; }
                bool present = d->r_GlobalId == global && d->r_AliveState == AliveState.IsAlive;
                int loss = hp - Math.Max(0, (int)b->r_CurrentHealth);
                log.LogInfo($"Bridge {bridge} gate={gate.Id} attempt={attempt} present={present} loss={loss} direct={direct?.Original} contacts={contacts} last={last?.Attack.Kind}");
                Require(contacts == 1 && direct.HealthLost == loss, "Missing gate hit.");
                if (attempt == 0)
                    Require(present && loss == 0 && direct.Prevented && handle.TryRemove("protect"), "Gate protection failed.");
                else if (attempt == 1)
                    Require(present == shared && loss > 0 && loss < hp, "Wrong bridge state on surviving gate.");
                else Require(!present && loss == hp, "Bridge survived lethal gate hit.");
            }
            return true;
        }
    }
}
