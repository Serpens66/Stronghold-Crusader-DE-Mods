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
    [BepInPlugin(Guid, "Effect Test", "0.1.0")]
    [BepInDependency("000shcdese", "2.15.0")]
    [BepInDependency("APIShared_Serp", "0.102.6")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "EffectAcceptance_Serp";
        private const string Scenario = "effects";
        private void Awake()
        {
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!TryReadRequest(request, out var runId, out var editor)) return;

            var api = ApiShared.ForMod(Guid);
            var log = Logger;
            string map = Config.Bind("Fixture", "Map", "test AI.map", "Local two-player Skirmish map.").Value;
            CrusaderLibrary.Instance.LibraryLoaded += _ =>
            {
                if (!DamageModifiers.TryRegister(A, context => context.Target.Id == rescueTarget &&
                    context.Target.Domain == EffectDomain.Unit && context.Attack.Kind == HitKind.Melee
                    ? new HitRule(A, factor: 1000000m, rescue: true)
                    : context.Target.Id == heavyTarget && context.Attack.Kind == HitKind.Projectile
                        ? new HitRule(A, rescue: true) : null, hit =>
                        {
                            if (hit.Attack.Kind == HitKind.Melee) spent++; else heavySpent++;
                        }, out failure)) return;
                if (!GameEffects.Catalog.TryRegisterEffect(A) || !GameEffects.Catalog.TryRegisterEffect(B))
                    failure = "Definition registration failed.";
                DamageModifiers.Applied += hit => last = hit;
            };
            api.WhenReady(_ => api.Ui.TryPost(() =>
            {
                if (!TryReadRequest(request, out var current, out var repeatEditor) || current != runId || repeatEditor != editor) return;
                File.Delete(request);
                api.Automation.Start(runId, editor ? new[] {
                    new AutomationStep("editor-effects",TimeSpan.FromSeconds(110),run=>Editor(run,map))
                } : new[]
                {
                    new AutomationStep("local-effects-skirmish", TimeSpan.FromSeconds(150), run => Start(run, map)),
                    new AutomationStep("save-active-effect",TimeSpan.FromSeconds(45),run=>Save(run,runId),true),
                    new AutomationStep("reload-effect",TimeSpan.FromSeconds(100),Reload),
                    new AutomationStep("building-effects",TimeSpan.FromSeconds(35),Building,true),
                    new AutomationStep("player-specific-effects", TimeSpan.FromSeconds(35), run => Check(run, log), true)
                }, log, quitWhenDone: true);
            }));
        }

        private static bool TryReadRequest(string request, out System.Guid runId, out bool editor)
        {
            editor = false;
            runId = System.Guid.Empty;
            if (!File.Exists(request)) return false;
            string[] lines = File.ReadAllLines(request);
            editor = lines.Length == 2 && lines[1] == "editor";
            return lines.Length == 2 && (editor || lines[1] == Scenario) &&
                System.Guid.TryParseExact(lines[0], "N", out runId) && runId != System.Guid.Empty;
        }

        private static IEnumerable<AutomationWait> Editor(AutomationRun run, string map)
        {
            yield return AutomationWait.Until("main menu", () => run.CurrentMission == null &&
                MainViewModel.viewModelLoaded && FatControler.currentScene == Enums.SceneIDS.FrontEnd &&
                MainViewModel.Instance.Show_Frontend_MainMenu && !MainViewModel.Instance.Show_IntroSequence);
            Require(string.IsNullOrEmpty(failure), failure);
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", "Firefly Studios", "Stronghold Crusader Definitive Edition", "Maps", Path.GetFileName(map));
            Require(File.Exists(file), "No local editor map.");
            var header = MapFileManager.Instance.GetFileInfoFromFileName(file, file, 0, true);
            Require(header != null && header.isMapEditable(), "Editor needs editable map.");
            GameData.Instance.SetMissionTextFromHeader(header);
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.MapEditor);
            Director.instance.SetPausedState(false);
            Require(EditorDirector.instance.loadMapIntoEditor(header.filePath, header.standAlone_filename), "Map load failed.");
            yield return AutomationWait.Until("editor", () => run.CurrentMission?.Mode.IsMapEditor == true);
            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            Require(string.Equals(Path.GetFullPath(mission.FilePath), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase),
                "Wrong editor map.");
            MainViewModel.Instance.MEMode = 1;
            var monitor = typeof(EngineInterface).GetField("threadLock", System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Static)?.GetValue(null);
            Require(monitor != null, "Missing engine monitor.");
            int id, baseline;
            EffectSubject subject;
            lock (monitor) id = Spawn(1, 0, eChimps.CHIMP_TYPE_SWORDSMAN);
            yield return run.WaitForTicks(mission, 6);
            lock (monitor)
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, id, out subject), "No editor subject.");
                baseline = Maximum(id, subject);
                Require(GameEffects.Current.For(A).TryApply("editor", EffectCatalog.MaximumHealth, new EffectTarget(subject), 2), "Editor buff failed.");
            }
            yield return run.WaitForTicks(mission, 3);
            lock (monitor)
            {
                Require(Maximum(id, subject) == baseline * 2, "Wrong editor maximum.");
                Require(GameEffects.Current.For(A).TryRemove("editor"), "Editor expiry failed.");
            }
            yield return run.WaitForTicks(mission, 3);
            lock (monitor) Require(Maximum(id, subject) == baseline, "Wrong editor baseline.");
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.FrontEnd);
            yield return AutomationWait.Until("left editor", () => run.CurrentMission == null && GameEffects.Current == null);
        }

        private static IEnumerable<AutomationWait> Start(AutomationRun run, string map)
        {
            var rat = new SkirmishAiSlot(AILords.SK_RAT) { Placement = new SkirmishSlotPlacement(1) };
            var options = new SkirmishStartOptions(map, new[] { rat })
            {
                Human = new SkirmishSlotPlacement(0),
                GameSpeed = 50,
                AutosaveMinutes = 0
            };
            foreach (var wait in run.StartSkirmish(options))
                yield return wait;
            var mission = run.CurrentMission;
            Require(mission.Mode.IsSingleplayerSkirmish, "Effect fixture needs a local singleplayer Skirmish.");
            yield return run.WaitForPlayState(mission);
            if (MainViewModel.Instance.Show_HUD_Briefing)
                MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("briefing closed", () => !MainViewModel.Instance.Show_HUD_Briefing);
            foreach (var wait in run.SetPause(mission, false)) yield return wait;
            yield return run.WaitForTicks(mission, 60);
        }

        private static int Spawn(int owner, int offset, eChimps type)
        {
            var tiles = GameTileManagerAPI.Instance;
            int center = tiles.GetCurrentMapSize() / 2;
            for (int y = center - 12; y <= center + 12; y++)
                for (int x = center + offset; x < center + offset + 12; x++)
                {
                    if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                    int tile = tiles.GetTileId(x, y);
                    if (!tiles.IsTileWalkableAndUnoccupied(tile)) continue;
                    int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, x, y, tiles.GetTileHeight(tile), type));
                    if (id > 0) return id;
                }
            throw new InvalidOperationException("No valid spawn for player " + owner);
        }
        private static string path;
        private static int original;
        private static EffectSubject saved;
        private static EffectHandle previous;
        private static IEnumerable<AutomationWait> Save(AutomationRun run, System.Guid id)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int fixture = run.InSimulation(mission, () => Spawn(player, -30, eChimps.CHIMP_TYPE_SWORDSMAN));
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                int swordsman = fixture;
                Require(GameEffects.TryGet(EffectDomain.Unit, swordsman, out saved), "Missing swordsman " + swordsman + " for player " + player);
                original = Maximum(swordsman, saved);
                previous = GameEffects.Current.For(A);
                Require(previous.TryApply("save", EffectCatalog.MaximumHealth, new EffectTarget(saved), 2,
                    state: new byte[] { 52 }), "Failed to apply before save.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            yield return AutomationWait.Until("safe save", () => Director.instance.SafeToSave());
            Require(run.InSimulation(mission, () => Maximum(saved.Id, saved)) == original * 2, "Wrong maximum before save.");
            path = Path.GetFullPath(Path.Combine(ConfigSettings.GetSavesPath(), "SerpAcceptance-" + id.ToString("N") + ".sav"));
            Require(!File.Exists(path), "Save path occupied.");
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int x = -1, y = -1;
            GameMap.instance.getRotationCentre(ref x, ref y);
            Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, x, y, false, false, false), "Save failed.");
        }
        private static IEnumerable<AutomationWait> Reload(AutomationRun run)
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
                Require(!previous.TryRemove("save"), "Old session handle accepted.");
                var handle = GameEffects.Current.For(A);
                Require(Maximum(saved.Id, saved) == original * 2 && handle.GetState("save")?[0] == 52 &&
                    handle.TryRemove("save"), "Failed to restore active effect once.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            Require(run.InSimulation(mission, () => Maximum(saved.Id, saved)) == original, "Restored baseline changed.");
        }

        private static readonly EffectKey A = new EffectKey(Guid, "first"), B = new EffectKey(Guid, "second");
        private static string failure;
        private static HitDecision last;
        private static int rescueTarget, spent, heavyTarget, heavySpent;
        private static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        private static IEnumerable<AutomationWait> Check(AutomationRun run, ManualLogSource log)
        {
            Require(string.IsNullOrEmpty(failure), failure);
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int id = 0, baseline = 0;
            EffectSubject swordsman = default;
            int attacker = run.InSimulation(mission, () =>
            {
                for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
                    if (p != player && GamePlayerManagerAPI.Instance.IsPlayerIdValid(p) && GamePlayerManagerAPI.Instance.IsAIPlayer(p))
                        return Spawn(p, 30, eChimps.CHIMP_TYPE_ARCHER);
                throw new InvalidOperationException("Missing AI.");
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                var group = new EffectTarget(domain: EffectDomain.Unit, owner: player,
                    type: GameEffects.Unit(eChimps.CHIMP_TYPE_SWORDSMAN), categories: new[] { GameEffects.HeavyArmor });
                Require(GameEffects.Current.For(A).TryApply("before-spawn", EffectCatalog.MaximumHealth, group, 2),
                    "Failed to activate group.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            heavyTarget = run.InSimulation(mission, () => Spawn(player, -12, eChimps.CHIMP_TYPE_SWORDSMAN));
            int demolisher = run.InSimulation(mission, () => Spawn(player, -19, eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER));
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Unit, heavyTarget, out var newcomer) &&
                    Maximum(heavyTarget, newcomer) == original * 2 && Maximum(saved.Id, saved) == original * 2 &&
                    GameEffects.Current.GetActive(newcomer).Length == 1, "Group missed existing or newly spawned swordsman.");
                Require(GameEffects.TryGet(EffectDomain.Unit, attacker, out var archer) &&
                    GameEffects.Current.GetActive(archer).Length == 0, "Group leaked to AI archer.");
                Require(GameEffects.Current.For(A).TryRemove("before-spawn"), "Failed to end group.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            for (int step = 0; step < 4; step++)
            {
                run.InSimulation(mission, () =>
                {
                    var session = GameEffects.Current ?? throw new InvalidOperationException("No effect session.");
                    if (step == 0)
                    {
                        id = saved.Id;
                        Require(GameEffects.TryGet(EffectDomain.Unit, id, out swordsman) && swordsman.Owner == player, "Local swordsman missing.");
                        baseline = Maximum(id, swordsman);
                        Require(baseline > 100 && baseline < 1000000, "Unexpected HP fixture.");
                    }
                    int expected = baseline * (step == 1 ? 6 : step == 2 ? 3 : 1);
                    int observed = Maximum(id, swordsman);
                    Require(observed == expected, $"Stage {step} expected {expected}, observed {observed}");
                    var a = session.For(A); var b = session.For(B);
                    if (step == 0)
                    {
                        Require(a.TryApply("one", EffectCatalog.MaximumHealth, new EffectTarget(swordsman), 2), "First effect");
                        Require(b.TryApply("two", EffectCatalog.MaximumHealth, new EffectTarget(swordsman), 3), "Second effect");
                    }
                    if (step == 1) Require(a.TryRemove("one"), "Remove first");
                    if (step == 2) Require(b.TryRemove("two"), "Remove second");
                    if (step == 3)
                    {
                        Require(a.TryApply("immune", EffectCatalog.Incoming, new EffectTarget(swordsman), 0), "Block damage");
                        Require(attacker > 0 && attacker != id, "AI shooter missing.");
                        last = null;
                        GameUnitManagerAPI.Instance.DamageUnitMelee(attacker, id, 20);
                        Require(last != null && last.Target.GlobalId == swordsman.GlobalId && last.Attack.Source?.Id == attacker &&
                            last.Prevented && last.HealthLost == 0, "Blocked native melee was not confirmed.");
                        Require(a.TryRemove("immune"), "Remove block");
                        last = null;
                        GameUnitManagerAPI.Instance.DamageUnitMelee(attacker, id, 20);
                        Require(last != null && last.Target.GlobalId == swordsman.GlobalId && last.HealthLost > 0 &&
                            last.HealthLost == last.Original, "Unmodified native hit missing.");
                        int? ordinary = last.HealthLost;
                        last = null;
                        Arrow(session, attacker, id);
                        SpecialHits(session, attacker, id, demolisher, log);
                        last = null;
                        rescueTarget = id;
                        GameUnitManagerAPI.Instance.DamageUnitMelee(attacker, id, 20);
                        rescueTarget = 0;
                        Require(spent == 1 && last != null && last.Rescue != null && last.HealthLost == last.CurrentHealth - 1,
                            "One confirmed rescue must leave one HP and debit exactly once.");
                        log.LogInfo($"Verified HP {baseline}, native loss {ordinary}, rescue cost {spent}.");
                    }
                    return true;
                });
                yield return run.WaitForTicks(mission, 3);
            }
        }

        private static IEnumerable<AutomationWait> Building(AutomationRun run)
        {
            var mission = run.CurrentMission;
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            int center = run.InSimulation(mission, () => GameTileManagerAPI.Instance.GetCurrentMapSize() / 2);
            int id = 0;
            uint global = 0;
            for (int y = center - 12; y <= center + 12 && id == 0; y += 3)
                for (int x = center - 12; x <= center + 12 && id == 0; x += 3)
                {
                    if (!run.InSimulation(mission, () => GameTileManagerAPI.Instance.IsTileInsideMapBounds(x, y))) continue;
                    if (!run.TrySpawnBuilding(mission, player, x, y, eMappers.MAPPER_WELL, 0, out id, out global)) id = 0;
                }
            Require(id != 0 && global != 0, "No well in fixture.");
            yield return run.WaitForTicks(mission, 5);
            int baseline = 0;
            var subject = default(EffectSubject);
            run.InSimulation(mission, () =>
            {
                Require(GameEffects.TryGet(EffectDomain.Building, id, out subject) && subject.GlobalId == global &&
                    subject.Owner == player, "Well identity missing.");
                baseline = Well(id, global);
                Require(baseline > 20 && baseline < 16000, "Unexpected well HP " + baseline);
                Require(GameEffects.Current.For(A).TryApply("well", EffectCatalog.MaximumHealth, new EffectTarget(subject), 2), "Well buff failed.");
                return true;
            });
            yield return run.WaitForTicks(mission, 4);
            run.InSimulation(mission, () =>
            {
                Require(Well(id, global) == baseline * 2, "Wrong well HP after buff.");
                var handle = GameEffects.Current.For(A);
                Require(handle.TryApply("barrier", EffectCatalog.Incoming, new EffectTarget(subject), 0), "Barrier failed.");
                last = null;
                GameBuildingManagerAPI.Instance.Damage(id, 20);
                Require(last != null && last.Target.GlobalId == global && last.Prevented && last.HealthLost == 0, "Well barrier failed.");
                Require(handle.TryRemove("barrier"), "Barrier removal failed.");
                last = null;
                GameBuildingManagerAPI.Instance.Damage(id, 20);
                Require(last != null && last.HealthLost == 20, "Well damage failed.");
                Require(handle.TryRemove("well"), "Well removal failed.");
                return true;
            });
            yield return run.WaitForTicks(mission, 3);
            Require(run.InSimulation(mission, () => Well(id, global, 10)) == baseline, "Well HP after damage and expiry.");
        }
        private static unsafe int Well(int id, uint global, int injury = 0)
        {
            Require(GameBuildingManagerAPI.Instance.TryGetBuildingById(id, out var b) && b != null &&
                b->r_GlobalId == global && b->r_CurrentHealth == b->r_MaxHealth - injury, "Well injury mismatch.");
            return b->r_MaxHealth;
        }

        private static unsafe void SpecialHits(EffectSession session, int attacker, int id, int demolisher, ManualLogSource log)
        {
            Require(GameEffects.TryGet(EffectDomain.Unit, id, out var subject), "Victim lost.");
            Require(GameEffects.TryGet(EffectDomain.Unit, attacker, out var shooter), "Shooter lost.");
            var units = GameUnitManagerAPI.Instance;
            Require(units.TryGetUnitById(attacker, out var u) && u != null, "Attacker not found.");
            Require(units.TryGetUnitById(demolisher, out var shield) && shield != null && shield->r_DemolisherShieldHealth > 0,
                "No demolisher shield.");
            Require(GameEffects.TryGet(EffectDomain.Unit, demolisher, out var defender), "No defender identity.");
            var handle = session.For(B);
            Require(handle.TryApply("protect", EffectCatalog.Incoming, new EffectTarget(subject), 0), "Missing prevention.");
            var manager = GameProjectileManagerAPI.Instance;
            foreach (var type in new[] { ProjectileType.ArcherArrow, ProjectileType.Disease, ProjectileType.CatapultRocks })
            {
                int slot = checked((int)manager.CreateProjectile(attacker, shooter.Owner, u->r_CurrentWorldPositionX,
                    u->r_CurrentWorldPositionY, u->r_HeightElevation, u->r_CurrentWorldPositionX + 64,
                    u->r_CurrentWorldPositionY, u->r_HeightElevation, type, 0));
                Require(slot > 0 && manager.IsValid(slot), "No projectile for " + type);
                try
                {
                    last = null;
                    if (type == ProjectileType.ArcherArrow)
                    {
                        var body = shield->r_CurrentHealth;
                        int old = shield->r_DemolisherShieldHealth;
                        Require(handle.TryApply("shield", EffectCatalog.Incoming, new EffectTarget(defender), 0), "Shield protection failed.");
                        units.DamageUnitRanged(demolisher, slot, 20);
                        Require(shield->r_DemolisherShieldHealth == old && shield->r_CurrentHealth == body && last?.ShieldLost == 0 && last.HealthLost == 0, "Protected shield changed.");
                        Require(handle.TryRemove("shield"), "Shield removal failed.");
                        units.DamageUnitRanged(demolisher, slot, 20);
                        Require(shield->r_DemolisherShieldHealth < old && shield->r_CurrentHealth == body && last?.ShieldLost == old - shield->r_DemolisherShieldHealth && last.HealthLost == 0, "Shield absorption failed.");
                        log.LogInfo("Verified separate shield loss " + (old - shield->r_DemolisherShieldHealth));
                    }
                    else
                    {
                        units.DamageUnitRanged(id, slot, 0);
                        Require(last != null && last.Target.Id == id && last.Prevented && last.HealthLost == 0,
                            "Missing prevented body contact for " + type);
                        log.LogInfo("Verified prevention of " + type + " baseline=" + last.Original);
                        if (type == ProjectileType.CatapultRocks)
                        {
                            Require(GameEffects.TryGet(EffectDomain.Unit, heavyTarget, out var heavy), "Missing heavy target.");
                            int hp = Maximum(heavyTarget, heavy);
                            Require(hp > 20000 && heavySpent == 0, "Heavy rescue fixture must exceed the kill threshold.");
                            last = null;
                            units.DamageUnitRanged(heavyTarget, slot, 0);
                            Require(last != null && last.Target.Id == heavyTarget && last.HealthLost == hp - 1 &&
                                last.Rescue != null && heavySpent == 1, "Heavy rescue failed.");
                            log.LogInfo("Verified heavy rescue hp=" + hp + " loss=" + last.HealthLost + " cost=" + heavySpent);
                            heavyTarget = 0;
                        }
                    }
                }
                finally { manager.DeleteProjectileSafe(slot); }
            }
            Require(handle.TryRemove("protect"), "Failed to remove special protection.");
        }

        private static unsafe void Arrow(EffectSession session, int attacker, int victim)
        {
            Require(GameEffects.TryGet(EffectDomain.Unit, attacker, out var shooter), "No shooter.");
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(attacker, out var u) && u != null, "Invalid shooter slot.");
            var handle = session.For(A);
            Require(handle.TryApply("launch", EffectCatalog.Outgoing, new EffectTarget(shooter), 2), "Launch factor missing.");
            var manager = GameProjectileManagerAPI.Instance;
            int slot = checked((int)manager.CreateProjectile(attacker, shooter.Owner, u->r_CurrentWorldPositionX,
                u->r_CurrentWorldPositionY, u->r_HeightElevation, u->r_CurrentWorldPositionX + 64,
                u->r_CurrentWorldPositionY, u->r_HeightElevation, ProjectileType.ArcherArrow, 0));
            Require(slot >= 25 && manager.IsValid(slot), "No identifiable projectile.");
            try
            {
                Require(handle.TryRemove("launch"), "Remove launch factor");
                last = null;
                GameUnitManagerAPI.Instance.DamageUnitRanged(victim, slot, 20);
                Require(last != null && last.Attack.Kind == HitKind.Projectile && last.Attack.Source?.Id == attacker &&
                    last.Target.Id == victim && last.HealthLost == last.Original * 2, "Arrow lost its launch factor or victim identity.");
            }
            finally { manager.DeleteProjectileSafe(slot); }
        }

        private static unsafe int Maximum(int id, EffectSubject expected)
        {
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(id, out var unit) && unit != null &&
                unit->r_GlobalId == expected.GlobalId && unit->r_CurrentHealth == unit->r_MaxHealth, "Swordsman changed or wounded.");
            return checked((int)unit->r_MaxHealth);
        }
    }
}
