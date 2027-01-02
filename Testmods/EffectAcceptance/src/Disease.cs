using System;
using System.Collections.Generic;
using APIShared.Automation;
using APIShared.Modifiers;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private static Func<int, bool> exemptCloud;

        private static void ConfigureDisease()
        {
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("ExtraFeatures_Serp", out var plugin)) return;
            var instance = plugin.Instance;
            var settings = instance.GetType().GetProperty("Settings").GetValue(instance);
            settings.GetType().GetProperty("EnableMod").SetValue(settings, true);
            settings.GetType().GetProperty("PlagueDurationMultiplier").SetValue(settings, 2.0);
            exemptCloud = (Func<int, bool>)Delegate.CreateDelegate(typeof(Func<int, bool>), instance,
                "TryRegisterVanillaFlagDisease");
        }

        private sealed class Cloud
        {
            internal int Slot, Owner, Threshold;
            internal uint Global;

            internal unsafe GameProjectile* Get()
            {
                Require(GameProjectileManagerAPI.Instance.TryGetProjectileById(Slot, out var p) && p != null &&
                    p->r_GlobalId == Global && p->r_ProjectileType == ProjectileType.Disease &&
                    (ushort)p->r_PlayerSourceId == Owner && (IntPtr)p == image + 0x2F7A680 + Slot * 0xE8,
                    "Disease identity changed.");
                return p;
            }

            internal unsafe void SetAge(int ticks)
            {
                byte* p = (byte*)Get();
                int phase = *(ushort*)(p + 0x28);
                Require(phase >= 8 && phase <= 15, "Not in the active loop: " + phase);
                *(short*)(p + 0xD0) = checked((short)ticks);
            }

            internal unsafe void Check(bool fade, ManualLogSource log)
            {
                byte* p = (byte*)Get();
                int phase = *(ushort*)(p + 0x28), age = *(short*)(p + 0xD0);
                log.LogInfo($"DISEASE slot={Slot} player={Owner} threshold={Threshold} age={age} phase={phase}");
                Require(fade ? age >= Threshold && phase >= 1017 && phase <= 1023 :
                    age < Threshold && phase >= 8 && phase <= 15, "Unexpected disease transition.");
            }
        }

        private static unsafe Cloud SpawnCloud(int index, int owner, int threshold)
        {
            var tiles = GameTileManagerAPI.Instance;
            int center = tiles.GetCurrentMapSize() / 2;
            int x = center - 24 + index * 10, y = center + 25;
            Require(tiles.IsTileInsideMapBounds(x, y), "Cloud outside map.");
            var manager = GameProjectileManagerAPI.Instance;
            int slot = checked((int)manager.CreateProjectile(0, owner, x * 8, y * 8,
                tiles.GetTileHeight(tiles.GetTileId(x, y)), 0, 0, 0, ProjectileType.Disease, 0));
            Require(manager.TryGetProjectileById(slot, out var p) && slot > 0 && p != null &&
                p->r_GlobalId != 0, "Missing disease slot.");
            return new Cloud { Slot = slot, Owner = owner, Threshold = threshold, Global = p->r_GlobalId };
        }

        private static IEnumerable<AutomationWait> CheckDisease(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int owner = saved.Owner, basis = exemptCloud == null ? 800 : 1600;
            var clouds = new List<Cloud>();
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, archer, out var other) &&
                    other.Owner > 0 && other.Owner != owner, "No control owner.");
                Require(GameEffects.Current.TryInspect(EffectSubject.Player(owner), EffectCatalog.DiseaseDuration,
                    out var actual) && actual.Calculated == basis / 4, "Permanent duration or saved factor differs.");
                clouds.Add(SpawnCloud(0, owner, basis / 4));
                clouds.Add(SpawnCloud(1, other.Owner, basis));
                clouds.Add(SpawnCloud(2, 0, basis));
                if (exemptCloud != null)
                {
                    var flag = SpawnCloud(3, owner, 800);
                    Require(exemptCloud(flag.Slot), "Cannot register flag exception.");
                    clouds.Add(flag);
                }
                return true;
            });
            yield return run.WaitForTicks(mission, 48);
            // Skip long waits by positioning only the native age. All phase changes
            // and lifetime comparisons are performed by the real type-22 update.
            run.InSimulation(mission, () =>
            {
                foreach (var cloud in clouds) cloud.SetAge(cloud.Threshold - 18);
                return true;
            });
            yield return run.WaitForTicks(mission, 7);
            run.InSimulation(mission, () =>
            {
                foreach (var cloud in clouds) cloud.Check(false, log);
                return true;
            });
            yield return run.WaitForTicks(mission, 20);
            run.InSimulation(mission, () =>
            {
                foreach (var cloud in clouds) cloud.Check(true, log);
                Require(GameEffects.Current.For(A).TryRemove("disease") &&
                    GameEffects.Current.TryInspect(EffectSubject.Player(owner), EffectCatalog.DiseaseDuration,
                        out var normal) && normal.Calculated == basis, "Permanent duration not restored.");
                return true;
            });
        }
    }
}
