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
        private static string path;
        private static int original;
        private static EffectSubject saved;
        private static EffectHandle previous;
        private static int arrow, archer;
        private static uint serial;
        private static int originalArcher;
        private static bool lowHealth;

        private static unsafe void CheckArcher(int maximum)
        {
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(archer, out var u) && u != null &&
                u->r_CurrentHealth == 1 && u->r_MaxHealth == maximum, "Lost the saved 1 HP fraction.");
        }

        private static unsafe void InjureArcher()
        {
            Require(GameEffects.TryGet(EffectDomain.Unit, archer, out var owner), "Untracked archer.");
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(archer, out var u) && u != null, "Missing archer.");
            originalArcher = (int)u->r_MaxHealth;
            u->r_CurrentHealth = 1;
            Require(previous.TryApply("fraction", EffectCatalog.MaximumHealth, new EffectTarget(owner), 0.5m),
                "No health fraction.");
        }

        private static unsafe uint ArrowSerial()
        {
            var manager = GameProjectileManagerAPI.Instance;
            Require(manager.TryGetProjectileById(arrow, out var p) && p != null && p->r_GlobalId != 0 &&
                p->r_ProjectileType == ProjectileType.ArcherArrow && manager.IsValid(arrow), "Arrow not in flight.");
            return p->r_GlobalId;
        }

        private static unsafe bool TraceFlight(ManualLogSource log)
        {
            var manager = GameProjectileManagerAPI.Instance;
            if (manager.IsValid(arrow) && manager.TryGetProjectileById(arrow, out var p) && p != null &&
                p->r_GlobalId == serial && GameUnitManagerAPI.Instance.TryGetUnitById(saved.Id, out var v) && v != null)
                log.LogInfo($"Trajectory {p->r_SourceWorldTileX},{p->r_SourceWorldTileY},{p->r_SourceElevation} to {p->r_TargetWorldTileX},{p->r_TargetWorldTileY},{p->r_TargetElevation} vs {v->r_CurrentWorldPositionX},{v->r_CurrentWorldPositionY},{v->r_HeightElevation}");
            return true;
        }

        private static unsafe bool CheckSavedArrow()
        {
            Require(ArrowSerial() == serial, "Saved arrow slot reused.");
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(saved.Id, out var u) && u != null, "Missing victim.");
            Require(GameProjectileManagerAPI.Instance.TryGetProjectileById(arrow, out var p) && p != null, "Missing arrow.");
            var health = u->r_CurrentHealth;
            try
            {
                // Native 192B2C rejects contact above the victim. Bring the saved arrow to impact height.
                p->r_SourceElevation = u->r_HeightElevation;
                HitArrow(arrow, archer, saved.Id, 0);
                Require(health - u->r_CurrentHealth == last.HealthLost, "Shot did not reach the body.");
                return true;
            }
            finally { u->r_CurrentHealth = health; }
        }
        private static IEnumerable<AutomationWait> Save(AutomationRun run, System.Guid id, bool aimed = false, bool fraction = false, bool values = false, bool foundations = false, bool market = false, bool ammo = false, bool healing = false, bool shield = false, bool interval = false, bool cycle = false, bool melee = false, bool detection = false, bool aim = false, bool runBonus = false, bool trap = false, bool spread = false, bool water = false, bool disease = false, bool workrate = false)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            archer = run.InSimulation(mission, () =>
            {
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
                    if (p != player && GamePlayerManagerAPI.Instance.IsPlayerIdValid(p) && GamePlayerManagerAPI.Instance.IsAIPlayer(p))
                        return Spawn(p, aimed ? -15 : 26, eChimps.CHIMP_TYPE_ARCHER);
                throw new InvalidOperationException("Missing AI.");
            });
            if (shield) carrier = run.InSimulation(mission, () => Spawn(player, -19, eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER));
            int fixture = run.InSimulation(mission, () => Spawn(player, -30, eChimps.CHIMP_TYPE_SWORDSMAN));
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                int swordsman = fixture;
                Require(GameEffects.TryGet(EffectDomain.Unit, swordsman, out saved), "Missing swordsman " + swordsman + " for player " + player);
                original = Maximum(swordsman, saved);
                previous = GameEffects.Current.For(A);
                if (values) ApplyValues(previous, saved);
                if (foundations) SeedGroup(previous);
                if (workrate) Require(previous.TryApply("fast", EffectCatalog.ProductionSpeed,
                    new EffectTarget(owner: player, domain: EffectDomain.Building,
                        type: GameEffects.Building(eStructs.STRUCT_FLETCHERS_WORKSHOP)), 2m), "Save work rate.");
                if (disease) Require(previous.TryApply("disease", EffectCatalog.DiseaseDuration,
                    new EffectTarget(EffectSubject.Player(player)), .25m), "Save disease duration.");
                if (water) Require(previous.TryApply("water", EffectCatalog.FireProtection,
                    new EffectTarget(owner: player, domain: EffectDomain.Building,
                        type: GameEffects.Building(eStructs.STRUCT_WOODCUTTERS_HUT)), 2m), "Save water protection.");
                if (spread) Require(previous.TryApply("rain", EffectCatalog.FireSpread,
                    new EffectTarget(EffectSubject.Player(player)), 0m), "Save fire spread.");
                if (trap)
                {
                    var value = EffectCatalog.DamageFor(HitKind.Trap, true);
                    var pits = new EffectTarget(domain: EffectDomain.Building, owner: player,
                        type: GameEffects.Building(eStructs.STRUCT_KILLING_PIT));
                    Require(previous.TryApply("pit-infantry", value,
                        pits.WithContext(new EffectContext(EffectAxis.Opponent, EffectCategories.Infantry, true)), .5m) &&
                        previous.TryApply("pit-guard", value, pits.WithContext(new EffectContext(EffectAxis.Opponent,
                            GameEffects.UnitVariant(Guid, "pit-guard"))), .25m), "Save pit specialization.");
                }
                if (runBonus) Require(previous.TryApply("charge", EffectCatalog.RunSpeedBonus,
                    new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.UnitVariant(Guid, "charger"),
                        owner: player), 2m), "Save running rule.");
                if (aim)
                {
                    var marksman = new EffectTarget(domain: EffectDomain.Unit,
                        type: GameEffects.UnitVariant(Guid, "marksman"), owner: player);
                    Require(previous.TryApply("precision", EffectCatalog.RangedAccuracy, marksman, 15m) &&
                        previous.TryApply("steady", EffectCatalog.GroundAimScatter, marksman, 0m), "Save aim rules.");
                }
                if (detection) Require(previous.TryApply("scouting", EffectCatalog.DetectionRange,
                    new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.UnitVariant(Guid, "scout"),
                        owner: player), 4m), "Save detection rule.");
                if (melee) Require(previous.TryApply("haste", EffectCatalog.MeleeAttackRate,
                    new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.UnitVariant(Guid, "melee-sword"),
                        owner: player), 1.5m), "Save melee rule.");
                if (cycle) Require(previous.TryApply("cycle", EffectCatalog.RangedAttackCycleInterval,
                    new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.UnitVariant(Guid, "cycle-xbow"),
                        owner: player), 2m), "Save variant cycle.");
                if (interval) Require(previous.TryApply("draw", EffectCatalog.RangedAttackFrameInterval,
                    new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.UnitVariant(Guid, "timed-archer"),
                        owner: player), 2m), "Save variant interval.");
                if (shield) SeedShield();
                if (ammo) SeedAmmo(previous, player);
                if (healing) Require(previous.TryApply("giver", EffectCatalog.HealingGiven,
                    new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.Unit(eChimps.CHIMP_TYPE_BEDOUIN_HEALER),
                        owner: player), .5m), "Save healer rule.");
                if (market) SeedMarket(previous, saved.Owner);
                lowHealth = fraction;
                if (fraction) InjureArcher();
                Require(previous.TryApply("save", EffectCatalog.MaximumHealth, new EffectTarget(saved), 2,
                    state: new byte[] { 52 }), "Failed to apply before save.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            yield return AutomationWait.Until("safe save", () => Director.instance.SafeToSave());
            Require(run.InSimulation(mission, () => Maximum(saved.Id, saved)) == original * 2, "Wrong maximum before save.");
            serial = run.InSimulation(mission, () =>
            {
                if (shield) CheckShield(20000, 15001);
                if (fraction) CheckArcher(originalArcher / 2);
                // Prices run without the combat hooks. The values and flight scenarios still test projectile persistence.
                if (priceVariant != null) return 0u;
                arrow = LaunchArrow(GameEffects.Current, archer, 1024, aimed ? saved.Id : 0);
                return ArrowSerial();
            });
            WriteSave(id);
        }

        private static void WriteSave(System.Guid id)
        {
            path = Path.GetFullPath(Path.Combine(ConfigSettings.GetSavesPath(), "SerpAcceptance-" + id.ToString("N") + ".sav"));
            Require(!File.Exists(path), "Save path occupied.");
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int x = -1, y = -1;
            GameMap.instance.getRotationCentre(ref x, ref y);
            Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, x, y, false, false, false), "Save failed.");
        }
        // Only overwrite the fresh, runner-owned save created in the preceding step.
        private static IEnumerable<AutomationWait> Overflow(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            byte[] originalFile = File.ReadAllBytes(path);
            Require(originalFile.Length > 0, "Empty control save.");
            run.InSimulation(mission, () =>
            {
                var chunk = new byte[1024 * 1024];
                for (int i = 0; i < 7; i++)
                    Require(previous.TryApply("large" + i, EffectCatalog.Outgoing, new EffectTarget(saved), 1,
                        state: chunk), "Unable to exceed archive capacity.");
                return true;
            });
            yield return AutomationWait.Until("safe repeat save", () => Director.instance.SafeToSave());
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int x = -1, y = -1;
            GameMap.instance.getRotationCentre(ref x, ref y);
            bool accepted = EngineInterface.SaveSaveGame(path, screen.x, screen.y, x, y, false, false, false);
            run.InSimulation(mission, () =>
            {
                for (int i = 0; i < 7; i++) Require(previous.TryRemove("large" + i), "Oversize cleanup failed.");
                return true;
            });
            bool unchanged = File.Exists(path) && System.Linq.Enumerable.SequenceEqual(originalFile, File.ReadAllBytes(path));
            log.LogInfo($"Oversize save accepted={accepted} unchanged={unchanged} bytes={originalFile.Length}");
            Require(!accepted && unchanged, "Oversize save replaced the last good file or reported success.");
        }

        private static EffectInstance restored;
        private static int notifications;

        // Copy the preceding runner's archived save to obj/TestPackage/EffectAcceptance_Serp/provider.sav.
        // Run effects, absent (twice), then return, each in a fresh game process.
        private static IEnumerable<AutomationWait> RestoreProvider(AutomationRun run, System.Guid id, bool returning, ManualLogSource log)
        {
            var input = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "provider.sav");
            Require(File.Exists(input), "Missing provider.sav from previous acceptance run.");
            foreach (var wait in run.LoadSave(input)) yield return wait;
            var mission = run.CurrentMission;
            Require(mission.IsSave && mission.Mode.IsSingleplayerSkirmish, "Wrong save mode.");
            yield return run.WaitForPlayState(mission);
            foreach (var wait in run.SetPause(mission, false)) yield return wait;
            yield return run.WaitForTicks(mission, 25);
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            var subject = run.InSimulation(mission, () =>
            {
                var ids = new List<int>();
                GameUnitManagerAPI.Instance.GetAllUnits(ids, unitType: eChimps.CHIMP_TYPE_SWORDSMAN);
                var found = new List<EffectSubject>();
                foreach (int unit in ids)
                    if (GameEffects.TryGet(EffectDomain.Unit, unit, out var s) && s.Owner == player) found.Add(s);
                Require(found.Count == 1, "Expected one local swordsman, found " + found.Count);
                var target = found[0];
                Require(Maximum(target.Id, target) == 25000 && GameEffects.Current.GetActive(target).Length == 0,
                    "Unconfirmed effect was applied.");
                if (returning)
                {
                    var handle = GameEffects.Current.For(A);
                    var entries = handle.GetSuspended();
                    Require(notifications == 1 && entries.Length == 1 && entries[0] == restored && restored.InactiveTicks >= 25 &&
                        handle.GetState("save")?[0] == 52, "Invalid restored provider, events=" + notifications + " ticks=" + restored?.InactiveTicks);
                    Require(handle.TryResume(restored) && !handle.TryResume(restored), "Expected exactly one successful resume.");
                    log.LogInfo("Verified provider return ticks=" + restored.InactiveTicks);
                }
                return target;
            });
            if (!returning)
            {
                yield return AutomationWait.Until("safe save", () => Director.instance.SafeToSave());
                WriteSave(id);
                yield break;
            }
            yield return run.WaitForTicks(mission, 4);
            Require(run.InSimulation(mission, () => Maximum(subject.Id, subject) == 50000 &&
                GameEffects.Current.For(A).TryRemove("save")), "Resumed HP missing.");
            yield return run.WaitForTicks(mission, 4);
            Require(run.InSimulation(mission, () => Maximum(subject.Id, subject) == 25000 && notifications == 1), "Baseline drift.");
        }

        private static IEnumerable<AutomationWait> Reload(AutomationRun run) => Reload(run, null);

        private static IEnumerable<AutomationWait> Reload(AutomationRun run, ManualLogSource flightLog)
        {
            var view = MainViewModel.Instance;
            view.HUDIngameMenu.restartSkirmishMapInfo = null;
            view.HUDmain.InGameOptions(null, null);
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonIngameMenuCommand.Execute("6");
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonConfirmationCommand.Execute("1");
            yield return AutomationWait.Until("main menu", () => run.CurrentMission == null &&
                FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu);
            foreach (var wait in run.LoadSave(path)) yield return wait;
            var mission = run.CurrentMission;
            Require(mission.IsSave, "Expected saved mission.");
            yield return run.WaitForPlayState(mission);
            foreach (var wait in run.SetPause(mission, false)) yield return wait;
            yield return run.WaitForTicks(mission, 5);
            run.InSimulation(mission, () =>
            {
                if (lowHealth)
                {
                    CheckArcher(originalArcher / 2);
                    Require(GameEffects.Current.For(A).TryRemove("fraction"), "Missing saved fraction.");
                }
                Require(!previous.TryRemove("save"), "Old session handle accepted.");
                var handle = GameEffects.Current.For(A);
                Require(Maximum(saved.Id, saved) == original * 2 && handle.GetState("save")?[0] == 52 &&
                    handle.TryRemove("save"), "Failed to restore active effect once.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            Require(run.InSimulation(mission, () => Maximum(saved.Id, saved)) == original, "Restored baseline changed.");
            if (lowHealth) run.InSimulation(mission, () => { CheckArcher(originalArcher); return true; });
            if (flightLog == null)
            {
                if (priceVariant == null) run.InSimulation(mission, CheckSavedArrow);
                yield break;
            }
            HitDecision landing = null;
            Action<HitDecision> collect = hit =>
            {
                if (hit.Attack.Kind == HitKind.Projectile)
                    flightLog.LogInfo($"Arrow victim={hit.Target.Id} source={hit.Attack.Source?.Id} loss={hit.HealthLost}");
                if (hit.Target.GlobalId == saved.GlobalId && hit.Attack.Source?.Id == archer &&
                    hit.Attack.Kind == HitKind.Projectile) landing = hit;
            };
            run.InSimulation(mission, () =>
            {
                Require(ArrowSerial() == serial, "Aimed arrow lost before landing.");
                DamageModifiers.Applied += collect;
                return true;
            });
            try
            {
                for (int i = 0; i < 40; i++)
                {
                    if (run.InSimulation(mission, () => landing != null)) break;
                    run.InSimulation(mission, () => TraceFlight(flightLog));
                    yield return run.WaitForTicks(mission, 3);
                }
            }
            finally { DamageModifiers.Applied -= collect; }
            run.InSimulation(mission, () =>
            {
                flightLog.LogInfo($"Natural landing original={landing?.Original} loss={landing?.HealthLost} slot={arrow}");
                Require(landing != null && landing.Original > 0 && landing.HealthLost == landing.Original * 2,
                    "No natural double-damage impact.");
                return true;
            });
        }
    }
}
