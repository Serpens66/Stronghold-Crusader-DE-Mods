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
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)]
        private delegate void CollapseCall(IntPtr manager, int building, int percent);

        private static Action checkOccupant;
        private static IEnumerable<AutomationWait> Collapse(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            uint global = 0;
            int building = run.InSimulation(mission, () => PlacePit(player, GameTileManagerAPI.Instance.GetCurrentMapSize() / 2 + 24, out global));
            yield return run.WaitForTicks(mission, 5);
            int unit = run.InSimulation(mission, () => SpawnOverPit(player, building, global));
            yield return run.WaitForTicks(mission, 6);
            string error = "No occupancy tick";
            run.InSimulation(mission, () =>
            {
                var tiles = GameTileManagerAPI.Instance;
                int tile = tiles.GetTileId(pitX, pitY);
                checkOccupant = () =>
                {
                    if (tiles.GetTileUnitId(tile) != unit) return;
                    checkOccupant = null;
                    try { VerifyCollapse(building, global, unit, log); error = null; }
                    catch (Exception ex) { error = ex.ToString(); }
                };
                GameUnitManagerAPI.Instance.MoveToTile(unit, pitX + 1, pitY);
                return true;
            });
            yield return run.WaitForTicks(mission, 100);
            run.InSimulation(mission, () => { checkOccupant = null; Require(error == null, error); return true; });
        }

        // Exercise the common footprint damage function used by both destruction paths.
        // A friendly single-tile pit provides an occupied walkable footprint without its own damage.
        private static unsafe void VerifyCollapse(int building, uint global, int unit, ManualLogSource log)
        {
            var manager = image + 0x64CCBB0;
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(building, out var b) && b != null && b->r_GlobalId == global &&
                (IntPtr)b == manager + 0x5C + building * sizeof(GameBuilding) && b->r_OccupyTileGridSize == 1, "Changed footprint.");
            Require(unit > 0 && GameTileManagerAPI.Instance.GetTileUnitId(GameTileManagerAPI.Instance.GetTileId(pitX, pitY)) == unit, "Unit not on footprint.");
            Require(GameEffects.TryGet(EffectDomain.Unit, unit, out var subject), "Unit not ready.");
            int hp = Maximum(unit, subject);
            var entry = image + 0xC1B40;
            var bytes = new byte[16];
            System.Runtime.InteropServices.Marshal.Copy(entry, bytes, 0, bytes.Length);
            Require(BitConverter.ToString(bytes) == "48-89-5C-24-08-48-89-6C-24-18-48-89-74-24-20-57", "Changed collapse entry.");
            var call = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<CollapseCall>(entry);
            var handle = GameEffects.Current.For(A);
            Require(handle.TryApply("collapse", EffectCatalog.Incoming, new EffectTarget(subject), 0), "No collapse guard.");
            last = null;
            call(manager, building, 25);
            Require(last?.Attack.Kind == HitKind.Collapse && last.Target.Id == unit && last.HealthLost == 0 &&
                Maximum(unit, subject) == hp, "Protected collapse.");
            Require(handle.TryRemove("collapse"), "Guard stuck.");
            last = null;
            call(manager, building, 25);
            Require(last?.Attack.Kind == HitKind.Collapse && last.Target.Id == unit && last.HealthLost == hp / 4, "Bad collapse loss.");
            log.LogInfo("Collapse id=" + unit + " loss=" + last.HealthLost);
        }

        private static HitDecision pitContact;
        private static int pitTarget, pitX, pitY;
        private static IEnumerable<AutomationWait> Pit(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int enemy = run.InSimulation(mission, () =>
            {
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
                    if (p != player && GamePlayerManagerAPI.Instance.IsPlayerIdValid(p) && GamePlayerManagerAPI.Instance.IsAIPlayer(p))
                        return p;
                throw new InvalidOperationException("Missing AI.");
            });
            int lane = 0;
            foreach (int loss in new[] { 9000, 4500, 18000, 0 })
            {
                int center = run.InSimulation(mission, () => GameTileManagerAPI.Instance.GetCurrentMapSize() / 2);
                uint global = 0;
                int building = 0;
                run.InSimulation(mission, () =>
                {
                    // A survivor can keep walking east. Do not put the next pit on its route.
                    // Create and check the new pit and victim in one simulation action.
                    building = PlacePit(player, center, out global, lane++);
                    if (loss == 18000) Require(GameEffects.Current.For(A).TryRemove("pit-guard") &&
                        GameEffects.Current.For(A).TryRemove("pit-infantry"), "Pit specialization removal.");
                    if (loss == 0) Require(GameEffects.Current.For(B).TryApply("trap", EffectCatalog.DamageFor(HitKind.Trap, false),
                        new EffectTarget(owner: enemy, type: GameEffects.Unit(eChimps.CHIMP_TYPE_SWORDSMAN))
                            .WithContext(new EffectContext(EffectAxis.Opponent, GameEffects.Building(eStructs.STRUCT_KILLING_PIT))),
                        0), "Missing trap guard.");
                    pitContact = null;
                    pitTarget = SpawnOverPit(enemy, building, global);
                    return true;
                });
                yield return run.WaitForTicks(mission, 5);
                if (loss == 4500) run.InSimulation(mission, () => MarkTimed(pitTarget));
                run.InSimulation(mission, () => { GameUnitManagerAPI.Instance.MoveToTile(pitTarget, pitX + 1, pitY); return true; });
                yield return run.WaitForTicks(mission, 100);
                run.InSimulation(mission, () =>
                {
                    VerifyPit(building, global, player, loss, log);
                    if (loss == 0) Require(GameEffects.Current.For(B).TryRemove("trap"), "Guard removal failed.");
                    return true;
                });
            }
        }

        private static unsafe int PlacePit(int player, int center, out uint global, int lane = -1)
        {
            var t = GameTileManagerAPI.Instance;
            var m = GameBuildingManagerAPI.Instance;
            var type = eMappers.MAPPER_KILLING_PIT;
            int start = center - 13 + (lane < 0 ? 0 : lane * 6);
            int end = lane < 0 ? center + 13 : start + 3;
            for (int y = start; y < end; y += 2)
                for (int x = center; x < center + 12; x += 2)
                {
                    if (!t.IsTileInsideMapBounds(x, y)) continue;
                    int tile = t.GetTileId(x, y);
                    if (t.GetTileUnitId(tile) != 0 || !t.IsTileWalkableAndUnoccupied(tile) || t.GetTileBuildingId(tile) != 0 ||
                    !t.IsTileWalkableAndUnoccupied(t.GetTileId(x - 1, y)) || !t.IsTileWalkableAndUnoccupied(t.GetTileId(x + 1, y))) continue;
                    // variation: a killing pit has no building picture; 0x0F was never tested for it.
                    m.CreatePrefab(player, x, y, type, BuildingScales.GetScale(type), 0, true, true);
                    int id = t.GetTileBuildingId(tile);
                    if (id > 0 && m.TryGetBuildingById(id, out var b) && b != null && b->r_PlayerIdOwner == player &&
                        b->r_BuildingType == eStructs.STRUCT_KILLING_PIT && b->r_GlobalId != 0)
                    { global = b->r_GlobalId; return id; }
                }
            throw new InvalidOperationException("No pit on free tiles.");
        }

        private static unsafe int SpawnOverPit(int player, int id, uint global)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(id, out var b) && b != null && b->r_GlobalId == global &&
                b->r_BuildingType == eStructs.STRUCT_KILLING_PIT && b->N00001758 == 0, $"Invalid pit id={id} expected={global}, actual={(b == null ? 0 : b->r_GlobalId)} consumed={(b == null ? 0 : b->N00001758)}");
            var t = GameTileManagerAPI.Instance;
            int x = b->r_TilePositionXBegin, y = b->r_TilePositionYBegin;
            int tile = t.GetTileId(x, y);
            Require(t.GetTileBuildingId(tile) == id, "Wrong pit tile.");
            pitX = x; pitY = y;
            int victim = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(player, player, x - 1, y, t.GetTileHeight(t.GetTileId(x - 1, y)), eChimps.CHIMP_TYPE_SWORDSMAN));
            Require(victim > 0, "Missing victim.");
            return victim;
        }
        private static unsafe void VerifyPit(int id, uint global, int player, int loss, ManualLogSource log)
        {
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(pitTarget, out var u) && u != null, "Missing trap victim.");
            bool consumed = !GameBuildingManagerAPI.Instance.TryGetBuildingById(id, out var b) || b == null || b->r_GlobalId != global || b->N00001758 != 0;
            log.LogInfo($"Pit id={id} tile={GameTileManagerAPI.Instance.GetTileId(pitX, pitY)} current={u->r_CurrentPositionTileId} victim={pitTarget} consumed={consumed} hp={u->r_CurrentHealth} source={pitContact?.Attack.Source?.Id} loss={pitContact?.HealthLost}");
            Require(consumed && u->r_CurrentHealth == 25000 - loss && pitContact?.Target.Id == pitTarget &&
                pitContact.Attack.Source?.Owner == player && pitContact.Attack.Source?.GlobalId == global && pitContact.Attack.Source?.Id == id && pitContact.HealthLost == loss, "Invalid trap contact.");
        }
    }
}
