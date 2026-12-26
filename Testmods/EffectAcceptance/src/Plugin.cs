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
    public sealed partial class Plugin : BaseUnityPlugin
    {
        public const string Guid = "EffectAcceptance_Serp";
        private const string Scenario = "effects";
        private void Awake()
        {
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!TryReadRequest(request, out var runId, out var scenario)) return;

            var api = ApiShared.ForMod(Guid);
            var log = Logger;
            string map = Config.Bind("Fixture", "Map", "test AI.map", "Local two-player Skirmish map.").Value;
            CrusaderLibrary.Instance.LibraryLoaded += context =>
            {
                image = context.ModuleHandle;
                // Keep the isolated price test independent. This combination must install the
                // fire damage adapter that previously failed with the consumer already present.
                if (scenario == "gate-bridge")
                {
                    foreach (var value in new[] { EffectCatalog.DamageFor(HitKind.Fire, false),
                        EffectCatalog.TaxIncome, EffectCatalog.MovementSpeed, EffectCatalog.RecruitmentGold,
                        EffectCatalog.Production, EffectCatalog.MarketPrice, EffectCatalog.SiegeAmmoCost,
                        EffectCatalog.SiegeAmmoAmount, EffectCatalog.HealingGiven, EffectCatalog.HealingReceived,
                        EffectCatalog.MaximumShieldHealth, EffectCatalog.RangedAttackCycleInterval,
                        EffectCatalog.RangedReloadFrameInterval, EffectCatalog.RangedAimFrameInterval,
                        EffectCatalog.RangedAttackFrameInterval, EffectCatalog.MeleeAttackRate, EffectCatalog.DetectionRange,
                        EffectCatalog.RangedAccuracy, EffectCatalog.GroundAimScatter, EffectCatalog.RunSpeedBonus,
                        EffectCatalog.FireSpread, EffectCatalog.FireProtection, EffectCatalog.DiseaseDuration })
                        if (!GameplayEffects.TryEnable(value, out failure))
                        { failure = value + " unavailable: " + failure; return; }
                    log.LogInfo("Gate compatibility adapters enabled.");
                }
                if (scenario == "workrate" &&
                    (!GameplayEffects.TryEnable(EffectCatalog.ProductionSpeed, out failure) ||
                     !APIShared.Simulation.SimulationTickEvents.TryRegister(Guid, "workrate",
                         tick => intervalTick?.Invoke(tick), out failure, 900))) return;
                if (scenario == "disease" && !GameplayEffects.TryEnable(EffectCatalog.DiseaseDuration, out failure)) return;
                if (scenario == "water" && !GameplayEffects.TryEnable(EffectCatalog.FireProtection, out failure)) return;
                if (scenario == "spread" && !GameplayEffects.TryEnable(EffectCatalog.FireSpread, out failure)) return;
                if (scenario == "run" &&
                    (!GameplayEffects.TryEnable(EffectCatalog.RunSpeedBonus, out failure) ||
                     !api.UnitIdentities.TryRegisterVariant("charger", (int)eChimps.CHIMP_TYPE_KNIGHT,
                         out timedVariant, out failure) ||
                     !APIShared.Simulation.SimulationTickEvents.TryRegister(Guid, "run",
                         tick => intervalTick?.Invoke(tick), out failure, 900))) return;
                if (scenario == "aim" &&
                    (!GameplayEffects.TryEnable(EffectCatalog.RangedAccuracy, out failure) ||
                     !GameplayEffects.TryEnable(EffectCatalog.GroundAimScatter, out failure) ||
                     !api.UnitIdentities.TryRegisterVariant("marksman", (int)eChimps.CHIMP_TYPE_ARCHER,
                         out timedVariant, out failure))) return;
                if (scenario == "detection" &&
                    (!GameplayEffects.TryEnable(EffectCatalog.DetectionRange, out failure) ||
                     !api.UnitIdentities.TryRegisterVariant("scout", (int)eChimps.CHIMP_TYPE_SWORDSMAN,
                         out timedVariant, out failure) ||
                     !APIShared.Simulation.SimulationTickEvents.TryRegister(Guid, "detection",
                         tick => intervalTick?.Invoke(tick), out failure, 900))) return;
                if (scenario == "melee" &&
                    (!GameplayEffects.TryEnable(EffectCatalog.MeleeAttackRate, out failure) ||
                     !api.UnitIdentities.TryRegisterVariant("melee-sword", (int)eChimps.CHIMP_TYPE_SWORDSMAN,
                         out timedVariant, out failure) ||
                     !APIShared.Simulation.SimulationTickEvents.TryRegister(Guid, "melee-rate",
                         tick => intervalTick?.Invoke(tick), out failure, 900))) return;
                if (scenario == "cycle" &&
                    (!GameplayEffects.TryEnable(EffectCatalog.RangedAttackCycleInterval, out failure) ||
                     !GameplayEffects.TryEnable(EffectCatalog.RangedReloadFrameInterval, out failure) ||
                     !GameplayEffects.TryEnable(EffectCatalog.RangedAimFrameInterval, out failure))) return;
                if ((scenario == "interval" || scenario == "cycle") &&
                    (!GameplayEffects.TryEnable(EffectCatalog.RangedAttackFrameInterval, out failure) ||
                     !api.UnitIdentities.TryRegisterVariant(scenario == "cycle" ? "cycle-xbow" : "timed-archer",
                         (int)(scenario == "cycle" ? eChimps.CHIMP_TYPE_XBOWMAN : eChimps.CHIMP_TYPE_ARCHER), out timedVariant, out failure) ||
                     !APIShared.Simulation.SimulationTickEvents.TryRegister(Guid, "frame-interval",
                         tick => intervalTick?.Invoke(tick), out failure, 900))) return;
                if (scenario == "shield" && !GameplayEffects.TryEnable(EffectCatalog.MaximumShieldHealth, out failure)) return;
                if (scenario == "healing" && (!GameplayEffects.TryEnable(EffectCatalog.HealingGiven, out failure) ||
                    !GameplayEffects.TryEnable(EffectCatalog.HealingReceived, out failure))) return;
                if (scenario == "ammo" && (!GameplayEffects.TryEnable(EffectCatalog.SiegeAmmoCost, out failure) ||
                    !GameplayEffects.TryEnable(EffectCatalog.SiegeAmmoAmount, out failure))) return;
                if (scenario == "market" && !EnableMarket()) return;
                if (scenario == "foundations" && !GameplayEffects.TryEnable(EffectCatalog.Production, out failure)) return;
                if (scenario == "prices") RegisterPrices(api.UnitIdentities);
                if (scenario == "values" || scenario == "prices")
                {
                    foreach (var value in new[] { EffectCatalog.TaxIncome, EffectCatalog.MovementSpeed,
                        EffectCatalog.RecruitmentGold, EffectCatalog.Production })
                        if (!GameplayEffects.TryEnable(value, out failure))
                        { failure = value + " unavailable: " + failure; return; }
                }
                // The price scenario also runs with BugfixesAndQoL. It needs no damage hooks.
                if (scenario == "prices")
                {
                    if (!GameEffects.Catalog.TryRegisterEffect(A) || !GameEffects.Catalog.TryRegisterEffect(B))
                        failure = "Price definition registration failed.";
                    return;
                }
                if (scenario == "values" && !GameplayEffects.TryEnable(EffectCatalog.DamageFor(HitKind.Fire, false), out failure)) return;
                if (scenario == "trap" &&
                    (!GameplayEffects.TryEnable(EffectCatalog.DamageFor(HitKind.Trap, true), out failure) ||
                     !GameplayEffects.TryEnable(EffectCatalog.DamageFor(HitKind.Trap, false), out failure) ||
                     !api.UnitIdentities.TryRegisterVariant("pit-guard", (int)eChimps.CHIMP_TYPE_SWORDSMAN,
                         out timedVariant, out failure) ||
                     !APIShared.Simulation.SimulationTickEvents.TryRegister(Guid, "occupied-pit",
                         tick => checkOccupant?.Invoke(), out failure, 900))) return;
                if ((scenario == "control" || scenario == "endurance") && !InstallTimer()) return;
                if (scenario == "absent" || scenario == "baseline" || scenario == "control") return;
                if (scenario == "camp-only")
                {
                    if (!GameEffects.Catalog.TryRegisterEffect(A)) failure = "HP-only provider failed.";
                    return;
                }
                if (scenario == "return")
                    GameEffects.Ready += session => session.SuspendedRestored += entry =>
                    {
                        if (entry.Definition.Equals(A)) { restored = entry; notifications++; }
                    };
                if (!DamageModifiers.TryRegister(A, context => context.Target.Id == rescueTarget &&
                    context.Target.Domain == EffectDomain.Unit && context.Attack.Kind == HitKind.Melee
                    ? new HitRule(A, rescue: true)
                    : context.Target.Id == heavyTarget && context.Attack.Kind == HitKind.Projectile
                        ? new HitRule(A, rescue: true) : null, hit =>
                        {
                            if (hit.Attack.Kind == HitKind.Melee) spent++; else heavySpent++;
                        }, out failure)) return;
                if (!GameEffects.Catalog.TryRegisterEffect(A) || !GameEffects.Catalog.TryRegisterEffect(B))
                    failure = "Definition registration failed.";
                DamageModifiers.Applied += hit => { last = hit; if (hit.Attack.Kind == HitKind.Trap && hit.Target.Id == pitTarget) pitContact = hit; };
            };
            api.WhenReady(_ => api.Ui.TryPost(() =>
            {
                if (!TryReadRequest(request, out var current, out var confirmedScenario) || current != runId || confirmedScenario != scenario) return;
                File.Delete(request);
                api.Automation.Start(runId, Steps(scenario, map, runId, log), log, quitWhenDone: true);
            }));
        }

        private static readonly HashSet<string> Scenarios = new HashSet<string>(StringComparer.Ordinal)
        {
            Scenario,"workrate","disease","water","spread","run","aim","detection","melee","cycle","interval","shield","healing","ammo","market","foundations","prices","values","editor","absent","return","area","blaze","flight","endurance","control","atomic","camp-only","providers","gate","gate-bridge","tower","extreme","trap","cara","baseline","perf"
        };

        private static bool TryReadRequest(string request, out System.Guid runId, out string scenario)
        {
            scenario = null;
            runId = System.Guid.Empty;
            if (!File.Exists(request)) return false;
            string[] lines = File.ReadAllLines(request);
            if (lines.Length != 2 || !Scenarios.Contains(lines[1])) return false;
            scenario = lines[1];
            return System.Guid.TryParseExact(lines[0], "N", out runId) && runId != System.Guid.Empty;
        }

        private static AutomationStep[] Steps(string scenario, string map, System.Guid runId, ManualLogSource log)
        {
            var steps = new List<AutomationStep>();
            if (scenario != "editor" && scenario != "absent" && scenario != "return")
            {
                bool tower = scenario == "tower";
                steps.Add(new AutomationStep("start-" + scenario, TimeSpan.FromSeconds(150),
                    run => Start(run, tower ? "test_pathfinding.map" : map, tower, scenario == "disease")));
            }
            var timeout = TimeSpan.FromSeconds(55);
            switch (scenario)
            {
                case "editor":
                    steps.Add(new AutomationStep("editor-effects", TimeSpan.FromSeconds(110), run => Editor(run, map)));
                    break;
                case "absent":
                case "return":
                    steps.Add(new AutomationStep("restore-provider", TimeSpan.FromSeconds(110), run => RestoreProvider(run, runId, scenario == "return", log)));
                    break;
                case "baseline":
                case "perf":
                    steps.Add(new AutomationStep("measure", timeout, run => Measure(run, log, scenario == "baseline"), true));
                    break;
                case "area":
                    steps.Add(new AutomationStep("area", timeout, run => Area(run, log), true));
                    break;
                case "camp-only":
                    steps.Add(new AutomationStep("camp-only", timeout, run => CampFire(run, log, true), true));
                    break;
                case "blaze":
                    steps.Add(new AutomationStep("blaze", timeout, run => Blaze(run, log), true));
                    steps.Add(new AutomationStep("camp", timeout, run => CampFire(run, log), true));
                    steps.Add(new AutomationStep("parade", timeout, run => CampFire(run, log, parade: true), true));
                    break;
                case "providers":
                    steps.Add(new AutomationStep("providers", TimeSpan.FromSeconds(150), run => Providers(run, log), true));
                    break;
                case "gate-bridge":
                case "gate":
                    steps.Add(new AutomationStep("gate", timeout, run => CaptureGate(run, log, scenario == "gate-bridge"), true));
                    break;
                case "tower":
                    steps.Add(new AutomationStep("tower", TimeSpan.FromSeconds(145), run => Tower(run, log), true));
                    break;
                case "extreme":
                    steps.Add(new AutomationStep("extreme", timeout, run => Extreme(run, log), true));
                    break;
                case "trap":
                    steps.Add(new AutomationStep("save-trap", timeout, run => Save(run, runId, trap: true), true));
                    steps.Add(new AutomationStep("load-trap", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("trap", timeout, run => Pit(run, log), true));
                    steps.Add(new AutomationStep("collapse", timeout, run => Collapse(run, log), true));
                    break;
                case "cara":
                    steps.Add(new AutomationStep("variants", timeout, run => Cara(run, log), true));
                    break;
                case "control":
                case "endurance":
                    steps.Add(new AutomationStep("tick-cost", TimeSpan.FromSeconds(240),
                        run => Endurance(run, log, scenario == "control"), true));
                    break;
                case "flight":
                    steps.Add(new AutomationStep("aim", timeout, run => Save(run, runId, true), true));
                    steps.Add(new AutomationStep("landing", TimeSpan.FromSeconds(110), run => Reload(run, log)));
                    break;
                case "atomic":
                    steps.Add(new AutomationStep("save-atomic", timeout, run => Save(run, runId, fraction: true), true));
                    steps.Add(new AutomationStep("reject-oversize", timeout, run => Overflow(run, log), true));
                    steps.Add(new AutomationStep("reload-atomic", TimeSpan.FromSeconds(100), Reload));
                    steps.Add(new AutomationStep("reload-older-state", TimeSpan.FromSeconds(100), Reload));
                    break;
                case "prices":
                    steps.Add(new AutomationStep("save-prices", timeout, run => Save(run, runId, values: true), true));
                    steps.Add(new AutomationStep("load-prices", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("prices", TimeSpan.FromSeconds(150), run => Prices(run, log), true));
                    break;
                case "workrate":
                    steps.Add(new AutomationStep("save-workrate", timeout, run => Save(run, runId, workrate: true), true));
                    steps.Add(new AutomationStep("load-workrate", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("workrate", TimeSpan.FromSeconds(270), run => CheckWorkRate(run, log), true));
                    break;
                case "disease":
                    steps.Add(new AutomationStep("save-disease", timeout, run => Save(run, runId, disease: true), true));
                    steps.Add(new AutomationStep("load-disease", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("disease", timeout, run => CheckDisease(run, log), true));
                    break;
                case "water":
                    steps.Add(new AutomationStep("save-water", timeout, run => Save(run, runId, water: true), true));
                    steps.Add(new AutomationStep("load-water", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("water", timeout, run => CheckWater(run, log), true));
                    break;
                case "spread":
                    steps.Add(new AutomationStep("save-spread", timeout, run => Save(run, runId, spread: true), true));
                    steps.Add(new AutomationStep("load-spread", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("spread", timeout, run => CheckSpread(run, log), true));
                    break;
                case "run":
                    steps.Add(new AutomationStep("save-run", timeout, run => Save(run, runId, runBonus: true), true));
                    steps.Add(new AutomationStep("load-run", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("run", timeout, run => CheckRun(run, log), true));
                    break;
                case "aim":
                    steps.Add(new AutomationStep("save-aim", timeout, run => Save(run, runId, aim: true), true));
                    steps.Add(new AutomationStep("load-aim", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("aim", timeout, run => CheckAim(run, log), true));
                    break;
                case "detection":
                    steps.Add(new AutomationStep("save-detection", timeout, run => Save(run, runId, detection: true), true));
                    steps.Add(new AutomationStep("load-detection", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("detection", timeout, run => Detection(run, log), true));
                    break;
                case "melee":
                    steps.Add(new AutomationStep("save-melee", timeout, run => Save(run, runId, melee: true), true));
                    steps.Add(new AutomationStep("load-melee", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("melee", timeout, run => MeleeRate(run, log), true));
                    break;
                case "cycle":
                    steps.Add(new AutomationStep("save-cycle", timeout, run => Save(run, runId, cycle: true), true));
                    steps.Add(new AutomationStep("load-cycle", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("cycle", TimeSpan.FromSeconds(150), run => Cycle(run, log), true));
                    break;
                case "interval":
                    steps.Add(new AutomationStep("save-interval", timeout, run => Save(run, runId, interval: true), true));
                    steps.Add(new AutomationStep("load-interval", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("interval", TimeSpan.FromSeconds(110), run => Interval(run, log), true));
                    break;
                case "shield":
                    steps.Add(new AutomationStep("save-shield", timeout, run => Save(run, runId, shield: true), true));
                    steps.Add(new AutomationStep("load-shield", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("shield", TimeSpan.FromSeconds(110), run => Shield(run, log), true));
                    break;
                case "healing":
                    steps.Add(new AutomationStep("save-healing", timeout, run => Save(run, runId, healing: true), true));
                    steps.Add(new AutomationStep("load-healing", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("healing", TimeSpan.FromSeconds(110), run => Healing(run, log), true));
                    break;
                case "ammo":
                    steps.Add(new AutomationStep("save-ammo", timeout, run => Save(run, runId, ammo: true), true));
                    steps.Add(new AutomationStep("load-ammo", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("ammo", timeout, TestAmmo, true));
                    break;
                case "market":
                    steps.Add(new AutomationStep("save-market", timeout, run => Save(run, runId, market: true), true));
                    steps.Add(new AutomationStep("load-market", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("market", timeout, run => TestMarket(run, log), true));
                    break;
                case "foundations":
                    steps.Add(new AutomationStep("save-group", timeout, run => Save(run, runId, foundations: true), true));
                    steps.Add(new AutomationStep("restore-group", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("inspect-group", timeout, run => Foundations(run, log), true));
                    break;
                case "values":
                    steps.Add(new AutomationStep("save-values", timeout, run => Save(run, runId, values: true), true));
                    steps.Add(new AutomationStep("load-values", TimeSpan.FromSeconds(110), Reload));
                    steps.Add(new AutomationStep("settle-values", TimeSpan.FromSeconds(150), run => Values(run, log), true));
                    steps.Add(new AutomationStep("recruit-discount", timeout, run => Buy(run, log), true));
                    break;
                case Scenario:
                    steps.Add(new AutomationStep("save-active-effect", timeout, run => Save(run, runId), true));
                    steps.Add(new AutomationStep("reload-effect", TimeSpan.FromSeconds(100), Reload));
                    steps.Add(new AutomationStep("building-effects", timeout, Building, true));
                    steps.Add(new AutomationStep("player-specific-effects", timeout, run => Check(run, log), true));
                    break;
                default: throw new InvalidOperationException("Unknown effect scenario.");
            }
            return steps.ToArray();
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

        private static IEnumerable<AutomationWait> Start(AutomationRun run, string map, bool tower = false, bool disease = false)
        {
            PrepareFire();
            var rat = new SkirmishAiSlot(AILords.SK_RAT) { Placement = new SkirmishSlotPlacement(tower ? 0 : 1) };
            var options = new SkirmishStartOptions(map, new[] { rat })
            {
                Human = new SkirmishSlotPlacement(tower ? 2 : 0),
                GameSpeed = 50,
                BeforeLaunch = disease ? (Action)ConfigureDisease : priceVariant == null ? null : (Action)ConfigurePrices,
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
        private static readonly EffectKey A = new EffectKey(Guid, "first"), B = new EffectKey(Guid, "second");
        private static string failure;
        private static HitDecision last;
        private static int rescueTarget, spent, heavyTarget, heavySpent;
        private static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        private static unsafe int Maximum(int id, EffectSubject expected)
        {
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(id, out var unit) && unit != null &&
                unit->r_GlobalId == expected.GlobalId && unit->r_CurrentHealth == unit->r_MaxHealth, "Swordsman changed or wounded.");
            return checked((int)unit->r_MaxHealth);
        }
    }
}
