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
        private static IEnumerable<AutomationWait> Area(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int enemy = run.InSimulation(mission, () =>
            {
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
                    if (p != player && GamePlayerManagerAPI.Instance.IsPlayerIdValid(p) && GamePlayerManagerAPI.Instance.IsAIPlayer(p)) return p;
                throw new InvalidOperationException("Missing AI.");
            });
            int center = run.InSimulation(mission, () => GameTileManagerAPI.Instance.GetCurrentMapSize() / 2);
            int id = 0;
            uint global = 0;
            for (int y = center - 12; y <= center + 12 && id == 0; y += 3)
                for (int x = center - 12; x <= center + 12 && id == 0; x += 3)
                    if (!run.TrySpawnBuilding(mission, player, x, y, eMappers.MAPPER_WELL, 0, out id, out global)) id = 0;
            Require(id > 0, "No impact target.");
            int shooter = run.InSimulation(mission, () => Spawn(enemy, 23, eChimps.CHIMP_TYPE_ARCHER));
            yield return run.WaitForTicks(mission, 5);
            List<HitDecision> contacts = new List<HitDecision>();
            Action<HitDecision> collect = h => { if (h.Target.Domain == EffectDomain.Building && h.Target.GlobalId == global) contacts.Add(h); };
            foreach (bool protect in new[] { true, false })
            {
                run.InSimulation(mission, () =>
                {
                    contacts.Clear();
                    DamageModifiers.Applied += collect;
                    Require(GameEffects.TryGet(EffectDomain.Building, id, out var subject), "Missing area subject.");
                    if (protect) Require(GameEffects.Current.For(B).TryApply("area", EffectCatalog.Incoming, new EffectTarget(subject), 0), "Missing area guard.");
                    ShootBuilding(shooter, enemy, id);
                    return true;
                });
                yield return run.WaitForTicks(mission, 160);
                run.InSimulation(mission, () =>
                {
                    DamageModifiers.Applied -= collect;
                    int count = 0, total = 0;
                    foreach (var h in contacts)
                        if (h.Attack.Kind == HitKind.BuildingArea) { count++; total += h.HealthLost ?? 0; }
                    log.LogInfo($"Verified area target={id} protect={protect} contacts={contacts.Count} area={count} loss={total}");
                    Require(count > 0 && (protect ? total == 0 : total > 0), "No confirmed area contact.");
                    if (protect) Require(GameEffects.Current.For(B).TryRemove("area"), "Area guard stuck.");
                    return true;
                });
            }
        }

        private static unsafe void ShootBuilding(int shooter, int enemy, int building)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(building, out var b) && b != null, "Missing target.");
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(shooter, out var u) && u != null, "Missing attacker.");
            int x = b->r_TilePositionXBegin * 8 + (int)b->r_OccupyTileGridSize * 4;
            int y = b->r_TilePositionYBegin * 8 + (int)b->r_OccupyTileGridSize * 4;
            int z = GameTileManagerAPI.Instance.GetTileHeight((int)b->r_TileIdBegin);
            long slot = GameProjectileManagerAPI.Instance.CreateProjectile(shooter, enemy, u->r_CurrentWorldPositionX,
                u->r_CurrentWorldPositionY, u->r_HeightElevation, x, y, z, ProjectileType.CatapultRocks, 0);
            Require(slot > 0, "Failed to fire catapult.");
        }

        [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)]
        private delegate void VolleyCall(IntPtr manager, int tile, int radius, int player, int damage, byte mode);

        private static IEnumerable<AutomationWait> Extreme(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int enemy = run.InSimulation(mission, () =>
            {
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
                    if (p != player && GamePlayerManagerAPI.Instance.IsPlayerIdValid(p) && GamePlayerManagerAPI.Instance.IsAIPlayer(p)) return p;
                throw new InvalidOperationException("Missing AI.");
            });
            int first = run.InSimulation(mission, () => Spawn(player, 0, eChimps.CHIMP_TYPE_SWORDSMAN));
            int second = run.InSimulation(mission, () => Spawn(player, 0, eChimps.CHIMP_TYPE_SWORDSMAN));
            yield return run.WaitForTicks(mission, 6);
            run.InSimulation(mission, () => { VerifyExtreme(first, second, enemy, log); return true; });
        }

        private static unsafe void VerifyExtreme(int first, int second, int enemy, ManualLogSource log)
        {
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(first, out var a) && a != null, "Missing first target.");
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(second, out var b) && b != null, "Missing second target.");
            Require(GameEffects.TryGet(EffectDomain.Unit, first, out var subject), "Missing first identity.");
            int tile = (int)a->r_CurrentPositionTileId;
            Require(tile > 0 && GameTileManagerAPI.Instance.GetTileUnitId(tile) == first &&
                Math.Abs(a->r_CurrentWorldPositionX - b->r_CurrentWorldPositionX) <= 24 &&
                Math.Abs(a->r_CurrentWorldPositionY - b->r_CurrentWorldPositionY) <= 24, "Extreme targets separated.");
            var entry = image + 0xDD6C0;
            var bytes = new byte[16];
            System.Runtime.InteropServices.Marshal.Copy(entry, bytes, 0, bytes.Length);
            Require(BitConverter.ToString(bytes) == "44-89-4C-24-20-44-89-44-24-18-48-89-4C-24-08-53", "Changed Extreme entry.");
            var volley = System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<VolleyCall>(entry);
            var handle = GameEffects.Current.For(A);
            Require(handle.TryApply("extreme", EffectCatalog.Incoming, new EffectTarget(subject), 0), "Missing Extreme guard.");
            int contacts = 0;
            Action<HitDecision> collect = h => { if (h.Attack.Kind == HitKind.Extreme && (h.Target.Id == first || h.Target.Id == second)) contacts++; };
            DamageModifiers.Applied += collect;
            try
            {
                // Both native activation signatures at CD7CF and CD7F6. The second target always takes the ordinary loss.
                volley(image + 0x60AD660, tile, 6, enemy, 6000, 1);
                Require(a->r_CurrentHealth == 25000 && b->r_CurrentHealth == 19000 && contacts == 2, "Extreme shield or follow-up target failed.");
                Require(handle.TryUpdate("extreme", 0.5m), "Missing Extreme reduction.");
                volley(image + 0x60AD660, tile, 9, enemy, 18000, 0);
                Require(a->r_CurrentHealth == 16000 && b->r_CurrentHealth == 1000 && contacts == 4, "Wrong Extreme scaling.");
                Require(handle.TryRemove("extreme"), "Extreme guard stuck.");
                log.LogInfo("Verified Extreme 6000/18000 with separate targets.");
            }
            finally { DamageModifiers.Applied -= collect; }
        }

        private static IEnumerable<AutomationWait> Blaze(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int center = run.InSimulation(mission, () => GameTileManagerAPI.Instance.GetCurrentMapSize() / 2);
            int id = 0;
            uint global = 0;
            for (int y = center - 12; y <= center + 12 && id == 0; y += 4)
                for (int x = center - 12; x <= center + 12 && id == 0; x += 4)
                    if (!run.TrySpawnBuilding(mission, player, x, y, eMappers.MAPPER_HOVEL, 0, out id, out global)) id = 0;
            Require(id > 0, "No hovel for fire.");
            yield return run.WaitForTicks(mission, 6);
            int contacts = 0, loss = 0;
            Action<HitDecision> collect = h =>
            {
                if (h.Target.Domain == EffectDomain.Building && h.Target.GlobalId == global)
                { contacts++; loss += h.HealthLost ?? 0; }
            };
            foreach (bool protect in new[] { true, false })
            {
                int hp = run.InSimulation(mission, () =>
                {
                    contacts = loss = 0;
                    Require(GameEffects.TryGet(EffectDomain.Building, id, out var subject), "Missing hovel.");
                    if (protect) Require(GameEffects.Current.For(B).TryApply("blaze", EffectCatalog.Incoming, new EffectTarget(subject), 0), "Missing fire guard.");
                    DamageModifiers.Applied += collect;
                    GameBuildingManagerAPI.Instance.SetOnFireTicks(id, 1);
                    return BodyHp(id, global);
                });
                yield return run.WaitForTicks(mission, 65);
                run.InSimulation(mission, () =>
                {
                    DamageModifiers.Applied -= collect;
                    int ticks = GameBuildingManagerAPI.Instance.GetOnFireTicks(id);
                    GameBuildingManagerAPI.Instance.SetOnFireTicks(id, 0);
                    int delta = hp - BodyHp(id, global);
                    log.LogInfo($"Building fire ticks={ticks} protect={protect} contacts={contacts} loss={loss} delta={delta}");
                    Require(ticks > 1 && contacts > 0 && loss == delta && (protect ? loss == 0 : loss > 0), "Building fire mismatch.");
                    if (protect) Require(GameEffects.Current.For(B).TryRemove("blaze"), "Building fire guard stuck.");
                    return true;
                });
            }
        }

        private static unsafe int LightCamp(EffectSubject camp, bool protect)
        {
            var api = GameBuildingManagerAPI.Instance;
            Require(api.TryGetBuildingById(camp.Id, out var b) && b != null && b->r_GlobalId == camp.GlobalId &&
                b->r_MaxHealth == 500 && b->r_CurrentHealth == 500, "Unexpected camp HP " + BodyHp(camp.Id, camp.GlobalId));
            // C628B loads the reset boundary. C65D8 subtracts one before the comparison.
            b->r_CurrentHealth = 490;
            if (protect) Require(GameEffects.Current.For(A).TryApply("camp", EffectCatalog.Incoming,
                new EffectTarget(camp), 0), "No camp protection.");
            api.SetOnFireTicks(camp.Id, 1);
            return b->r_CurrentHealth;
        }

        private static IEnumerable<AutomationWait> CampFire(AutomationRun run, ManualLogSource log, bool hpOnly = false, bool parade = false)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            if (parade)
            {
                run.InSimulation(mission, () =>
                {
                    var api = GameBuildingManagerAPI.Instance;
                    int center = GameTileManagerAPI.Instance.GetCurrentMapSize() / 2;
                    var mapper = eMappers.MAPPER_BARRACKS_STONE;
                    api.CreatePrefab(player, center, center, mapper, BuildingScales.GetScale(mapper), 0x0F, true, true);
                    var barracks = new List<int>();
                    api.GetAllBuildings(barracks, buildingType: eStructs.STRUCT_BARRACKS_STONE);
                    log.LogInfo("Barracks count " + barracks.Count);
                    return true;
                });
                yield return run.WaitForTicks(mission, 12);
            }
            var camp = run.InSimulation(mission, () =>
            {
                var ids = new List<int>();
                GameBuildingManagerAPI.Instance.GetAllBuildings(ids, buildingType: parade ? eStructs.STRUCT_PARADEGROUND_MISS : eStructs.STRUCT_CAMPGROUND);
                foreach (int candidate in ids)
                    if (GameEffects.TryGet(EffectDomain.Building, candidate, out var subject) && subject.Owner == player)
                        return subject;
                throw new InvalidOperationException("No local camp among " + ids.Count);
            });
            foreach (bool protect in hpOnly ? Array.Empty<bool>() : new[] { true, false })
            {
                int hits = 0, loss = 0;
                Action<HitDecision> observe = hit =>
                {
                    if (hit.Target.Domain != EffectDomain.Building || hit.Target.GlobalId != camp.GlobalId ||
                        hit.Attack.Kind != HitKind.Fire) return;
                    hits++; loss += hit.HealthLost ?? 0;
                };
                run.InSimulation(mission, () =>
                {
                    DamageModifiers.Applied += observe;
                    return LightCamp(camp, protect);
                });
                yield return run.WaitForTicks(mission, 26);
                run.InSimulation(mission, () =>
                {
                    DamageModifiers.Applied -= observe;
                    var api = GameBuildingManagerAPI.Instance;
                    int ticks = api.GetOnFireTicks(camp.Id);
                    int hp = BodyHp(camp.Id, camp.GlobalId);
                    log.LogInfo($"Camp fire protect={protect} hits={hits} loss={loss} hp={hp} ticks={ticks}");
                    Require(hits > 0 && (protect ? loss == 0 && hp == 490 && ticks > 1 : loss == 1 && hp == 500 && ticks == 0),
                        "Camp fire reset mismatch.");
                    if (protect)
                    {
                        Require(GameEffects.Current.For(A).TryRemove("camp"), "Camp guard stuck.");
                        api.SetOnFireTicks(camp.Id, 0);
                        ResetCamp(camp);
                    }
                    return true;
                });
            }
            run.InSimulation(mission, () => GameEffects.Current.For(A).TryApply("half", EffectCatalog.MaximumHealth,
                new EffectTarget(camp), 0.5m));
            yield return run.WaitForTicks(mission, 5);
            run.InSimulation(mission, () =>
            {
                Require(CampMaximum(camp) == 250 && BodyHp(camp.Id, camp.GlobalId) == 250, "Camp not scaled.");
                GameBuildingManagerAPI.Instance.SetOnFireTicks(camp.Id, 1);
                return true;
            });
            yield return run.WaitForTicks(mission, 26);
            run.InSimulation(mission, () =>
            {
                int hp = BodyHp(camp.Id, camp.GlobalId), max = CampMaximum(camp);
                log.LogInfo($"Reduced camp HP {hp}/{max}");
                Require(hp >= 245 && hp < max && max == 250, "Wrong scaled fire decrement.");
                return true;
            });
            yield return run.WaitForTicks(mission, 120);
            run.InSimulation(mission, () =>
            {
                Require(BodyHp(camp.Id, camp.GlobalId) == 250 && CampMaximum(camp) == 250 &&
                    GameBuildingManagerAPI.Instance.GetOnFireTicks(camp.Id) == 0, "Scaled campfire failed to reset.");
                log.LogInfo($"Camp reset 250/250 hpOnly={hpOnly}");
                Require(GameEffects.Current.For(A).TryRemove("half"), "Camp expiry failed.");
                return true;
            });
            yield return run.WaitForTicks(mission, 4);
            Require(run.InSimulation(mission, () => BodyHp(camp.Id, camp.GlobalId) == 500 && CampMaximum(camp) == 500),
                "Original camp HP did not recover.");
        }

        private static unsafe int CampMaximum(EffectSubject camp)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(camp.Id, out var b) && b != null &&
                b->r_GlobalId == camp.GlobalId, "Lost camp.");
            return b->r_MaxHealth;
        }

        private static unsafe void ResetCamp(EffectSubject camp)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(camp.Id, out var b) && b != null &&
                b->r_GlobalId == camp.GlobalId, "Lost camp.");
            b->r_CurrentHealth = 500;
        }

        private static unsafe int BodyHp(int id, uint global)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(id, out var b) && b != null && b->r_GlobalId == global, "Lost fire target.");
            return b->r_CurrentHealth;
        }
    }
}
