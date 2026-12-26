using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using APIShared.Automation;
using APIShared.Modifiers;
using BepInEx.Logging;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop.Enums;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private static IEnumerable<AutomationWait> CheckSpread(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int player = saved.Owner;
            int other = run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, archer, out var ai) &&
                    ai.Owner > 0 && ai.Owner != player, "Missing control owner.");
                return ai.Owner;
            });
            var key = EffectCatalog.FireSpread;
            // Each initial ignition is a real Extender spawn. Only the child attempts
            // from this slot are counted, regardless of unrelated fires on the map.
            for (int phase = 0; phase < 4; phase++)
            {
                int owner = phase == 1 ? other : player;
                int scale = phase == 0 ? 0 : phase == 2 ? 500 : 1000;
                run.InSimulation(mission, () =>
                {
                    var session = GameEffects.Current;
                    if (phase == 2) Require(session.For(A).TryUpdate("rain", .25m) &&
                        session.For(B).TryApply("wind", key, new EffectTarget(owner: player), 2m), "Spread overlap failed.");
                    if (phase == 3) Require(session.For(B).TryRemove("wind") && session.For(A).TryRemove("rain"),
                        "Spread removal failed.");
                    Require(session.TryInspect(EffectSubject.Player(owner), key, out var inspected) &&
                        inspected.Calculated == scale, "Wrong spread scale " + scale);
                    return true;
                });
                yield return run.WaitForTicks(mission, 3);

                int slot = 0, calls = 0, spawned = 0, wrong = 0, direction = 0;
                uint global = 0;
                using (ProjectileR3EventHooks.OnSpawnFire.Observable.Subscribe(e =>
                {
                    if (slot == 0 || Marshal.ReadInt32(image + 0x8F8C30) != slot) return;
                    if (e.Phase == EventHookPhase.Pre)
                    {
                        calls++;
                        int draw = Marshal.ReadInt16(image + 0x856A6D2) & 0x7FFF;
                        if (e.SourcePlayerId != owner || e.SpreadRadius != 1 ||
                            (draw >> 6) >= (scale * 512 + 500) / 1000) wrong++;
                    }
                    else if (e.Phase == EventHookPhase.Post && e.ReturnValue > 0) spawned++;
                }))
                {
                    run.InSimulation(mission, () =>
                    {
                        slot = Ignite(owner, phase, out global);
                        return true;
                    });
                    for (int i = 0; i < 80 && direction < 4; i++)
                    {
                        yield return run.WaitForTicks(mission, 3);
                        direction = run.InSimulation(mission, () => FireDirection(slot, global, owner));
                    }
                }
                string result = $"SPREAD player={owner} scale={scale} directions={direction} calls={calls} spawned={spawned} wrong={wrong}";
                log.LogInfo(result);
                Require(direction == 4 && wrong == 0 && calls <= 4 &&
                    (scale != 0 || (calls == 0 && spawned == 0)) &&
                    (scale != 1000 || (calls == 4 && spawned > 0)), result);
            }
        }

        private static unsafe int FireDirection(int slot, uint global, int owner)
        {
            Require(GameProjectileManagerAPI.Instance.TryGetProjectileById(slot, out var fire) && fire != null &&
                fire->r_GlobalId == global && fire->r_ProjectileType == ProjectileType.StaticFire &&
                (ushort)fire->r_PlayerSourceId == owner && (IntPtr)fire == image + 0x2F7A680 + slot * 0xE8,
                "Lost fire or changed identity.");
            return *(ushort*)((byte*)fire + 0xCC);
        }

        private static unsafe int Ignite(int owner, int phase, out uint global)
        {
            var spawn = typeof(GameUnitManagerAPI).Assembly.GetType("SHCDESE.Detours.BulkProjectileDetours", true)
                .GetMethod("c_game_spawn_fire_internal_hook_impl", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int) }, null);
            Require(spawn != null && spawn.ReturnType == typeof(int), "Fire entry changed.");
            var tiles = GameTileManagerAPI.Instance;
            int center = tiles.GetCurrentMapSize() / 2;
            int left = center - 23 + phase * 14;
            for (int y = center + 9; y <= center + 35; y++)
            for (int x = left; x < left + 6; x++)
            {
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int height = tiles.GetTileHeight(tiles.GetTileId(x, y));
                bool clear = true;
                for (int j = y - 3; j <= y + 3 && clear; j++)
                for (int i = x - 3; i <= x + 3; i++)
                {
                    if (!tiles.IsTileInsideMapBounds(i, j)) { clear = false; break; }
                    int tile = tiles.GetTileId(i, j);
                    if (tiles.GetTileBuildingId(tile) != 0 || !tiles.IsTileWalkableAndUnoccupied(tile) ||
                        tiles.GetTileHeight(tile) != height) { clear = false; break; }
                }
                if (!clear) continue;
                int id = (int)spawn.Invoke(null, new object[] { owner, x * 8 + 4, y * 8 + 4, height, 2, 0 });
                Require(id > 0, "Primary ignition rejected.");
                Require(GameProjectileManagerAPI.Instance.TryGetProjectileById(id, out var record) && record != null,
                    "No fire record.");
                global = record->r_GlobalId;
                Require(FireDirection(id, global, owner) == 0 && *(short*)((byte*)record + 0xCA) == 2,
                    "Invalid initial strength or direction.");
                return id;
            }
            throw new InvalidOperationException("No clear fire site in lane " + phase);
        }
    }
}
