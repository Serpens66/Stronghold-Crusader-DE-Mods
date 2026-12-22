using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using APIShared;
using APIShared.Automation;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace AutomationProbeAcceptance
{
    [BepInPlugin(Guid, "Automation Probe Acceptance", "0.1.1")]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.79.2")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "AutomationProbeAcceptance_Serp";
        private const string Scenario = "skirmish-and-spectator";
        private const string Map = "test AI.map";
        private static ManualLogSource log;

        private void Awake()
        {
            log = Logger;
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(request)) return;
            var lines = File.ReadAllLines(request);
            if (lines.Length != 2 || (lines[1] != Scenario && lines[1] != Scenario + "-merged") ||
                !System.Guid.TryParseExact(lines[0], "N", out var id) || id == System.Guid.Empty) return;
            File.Delete(request);
            var api = ApiShared.ForMod(Guid);
            api.WhenReady(_ =>
            {
                if (!api.Ui.TryPost(() => Start(api, id, lines[1] != Scenario))) Note("Unity dispatch refused");
            });
        }

        private static void Start(ModApiClient api, System.Guid id, bool merged)
        {
            string evidence = Environment.GetEnvironmentVariable("SHCDE_PR142_PNG_DIR");
            Require(!string.IsNullOrEmpty(evidence) && Path.IsPathRooted(evidence) && Directory.Exists(evidence),
                "Run evidence directory missing.");
            var failures = new List<string>();
            api.Automation.Start(id, new[]
            {
                new AutomationStep("normal Skirmish via typed setup", TimeSpan.FromSeconds(90), run => StartMatch(run, false)),
                new AutomationStep("normal mission, sprites and PNG", TimeSpan.FromSeconds(55), run => Check(run, false, evidence, id, failures, merged), missionBound: true),
                new AutomationStep("return to main menu", TimeSpan.FromSeconds(25), ReturnToMenu),
                new AutomationStep("DoNothing vs Saladin via typed spectator setup", TimeSpan.FromSeconds(90), run => StartMatch(run, true)),
                new AutomationStep("spectator mission, sprites and PNG", TimeSpan.FromSeconds(55), run => Check(run, true, evidence, id, failures, merged), missionBound: true),
                new AutomationStep("check both graphics results", TimeSpan.FromSeconds(5), _ => CheckResults(failures))
            }, log, result => Note("finished " + result.Status + " " + result.Detail), quitWhenDone: true);
        }

        private static IEnumerable<AutomationWait> StartMatch(AutomationRun run, bool spectator)
        {
            string customDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", "Firefly Studios", "Stronghold Crusader Definitive Edition", "CustomLords", "DoNothing");
            var first = new SkirmishAiSlot(AILords.SK_SALADIN)
            {
                Placement = new SkirmishSlotPlacement(startPosition: 1, team: 2),
                Aivs = new[] { new SkirmishAiv(variant: 2) },
                AivRotationDegrees = 0
            };
            var passive = new SkirmishAiSlot("DoNothing")
            {
                Placement = new SkirmishSlotPlacement(startPosition: 0, team: 1),
                Aivs = new[] { new SkirmishAiv(Path.Combine(customDir, "DoNothing.aivjson")) },
                Aic = Path.Combine(customDir, "DoNothing.lordjson"),
                AivRotationDegrees = 0
            };
            if (spectator)
                Require(File.Exists(passive.Aivs.Single().NameOrPath) && File.Exists(passive.Aic), "Install the supplied DoNothing fixture.");
            int configured = 0;
            var options = new SkirmishStartOptions(Map, spectator ? new[] { passive, first } : new[] { first })
            {
                Spectator = spectator,
                Human = spectator ? null : new SkirmishSlotPlacement(startPosition: 0, team: 1),
                PeaceTimeMinutes = spectator ? 2 : 0,
                GameSpeed = 40,
                StartingGoods = SkirmishStartingGoods.Medium,
                PrebuiltCastles = false,
                AutoTrade = false,
                AutosaveMinutes = 0,
                BeforeLaunch = () => configured++
            };
            foreach (var wait in run.StartSkirmish(options)) yield return wait;
            Require(configured == 1, "Expected one beforeLaunch call.");
        }

        private static void VerifySetup(AutomationRun run, MissionContext mission, bool spectator)
        {
            var restart = MainViewModel.Instance.HUDIngameMenu.restartSkirmishMapInfo;
            var setup = restart?.MPsetupData;
            Require(setup != null && setup.start_keep_location_order[0] == 0 && setup.start_keep_location_order[1] == 1 &&
                setup.starting_gamespeed == 40 && setup.autosave == 0 && setup.advopt_pre_build == 0 &&
                setup.peacetime == (spectator ? 2 : 0) && setup.allow_autotrading == 0 &&
                setup.starting_goods_level == (int)SkirmishStartingGoods.Medium, "Vanilla restart setup differs from the request.");
            Require(setup.preferredAIVs[1] == 101 && (!spectator || setup.preferredAIVs[0] == 100),
                "The fixed designs and rotation did not reach the engine setup.");
            Require(Director.instance.EngineFrameRate == 40, "Live engine speed differs from the request.");
            string native = run.InSimulation(mission, () => VerifyNativeAi(spectator));
            Note("validated teams, keep positions, rules, fixed AIV selectors and " + native);
        }

        private static unsafe string VerifyNativeAi(bool spectator)
        {
            var players = GamePlayerManagerAPI.Instance;
            Require(!players.IsPlayerAlliedTo(1, 2) && players.IsAIPlayer(2) &&
                players.IsAIPlayer(1) == spectator, "Unexpected native player teams or AI roster.");
            short[] expected = AIVLoader.getAIVData((int)AILords.SK_SALADIN - 1, 1);
            CheckImportedAiv(1, 1, expected);
            if (!spectator) return "native Saladin AIV";
            var catalog = CustomisationFileManager.Instance.getLordAIVList(-1, "DoNothing");
            Require(GameAIVManagerAPI.Instance.GetImportedAIVVariantCount(0) == 1, "Expected one custom AIV.");
            CheckImportedAiv(0, 0, catalog.Single().data);
            Require(players.TryGetPlayerResourcesById(1, out GamePlayerResources* resources) && resources != null,
                "Custom AI player resources unavailable.");
            int nativeLord = (int)resources->r_AILordMinusOne;
            var aics = GameAIManagerAPI.Instance.GetAICArray();
            Require(nativeLord > 0 && nativeLord <= aics.Length, "Custom AI native profile unavailable.");
            var aic = aics.GetValuePointer(nativeLord - 1);
            Require(aic != null && aic->min_tax == 3 && aic->max_tax == 3 && aic->vlow_popularity == 4000,
                "DoNothing AIC fields did not reach the native profile.");
            return "native Saladin and DoNothing AIVs plus DoNothing AIC";
        }

        private static unsafe void CheckImportedAiv(int bank, int index, short[] expected)
        {
            var aiv = GameAIVManagerAPI.Instance;
            Require(aiv.TryGetImportedAIVVariant(bank, index, out short* imported) && imported != null &&
                new ReadOnlySpan<short>(imported, expected.Length).SequenceEqual(expected),
                "The native AIV bank does not contain the requested candidate at bank " + bank + ".");
        }

        private static IEnumerable<AutomationWait> Check(AutomationRun run, bool spectator, string evidence,
            System.Guid id, List<string> failures, bool merged)
        {
            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            var state = GameData.Instance.lastGameState;
            Require(state != null && (state.spectatorMode != 0) == spectator, "Fresh PlayState spectator bit differs.");
            Note($"fresh PlayState session={mission.SessionId} spectator={state.spectatorMode} local={mission.LocalPlayerId}");
            if (MainViewModel.Instance.Show_HUD_Briefing)
                MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("briefing closed", () => !MainViewModel.Instance.Show_HUD_Briefing);
            foreach (var wait in run.SetPause(mission, false)) yield return wait;
            yield return run.WaitForTicks(mission, 60);
            Note($"native ticks advanced by at least 60 session={mission.SessionId}");
            VerifySetup(run, mission, spectator);

            var keep = run.InSimulation(mission, () => GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(1));
            var candidates = run.InSimulation(mission, AliveOwnedUnits)
                .OrderBy(unit => Math.Abs(unit.X - keep.X) + Math.Abs(unit.Y - keep.Y)).ToArray();
            Require(candidates.Length > 0, "No units in native roster.");
            Note($"keep=({keep.X},{keep.Y}) native units: {string.Join(", ", candidates.Take(8).Select(unit => $"{unit.Id}/{unit.Type}@({unit.X},{unit.Y})"))}");
            Require(keep.X > 0 && keep.Y > 0 && CameraControls2D.instance != null, "Start keep or camera unavailable.");
            var camera = CameraControls2D.instance;
            if (camera.isMapLocked()) camera.toggleMapLocked();
            camera.AllowMove = false;
            var target = candidates[0];
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
            yield return run.WaitForTicks(mission, 75);
            var center = GamePlayerManagerAPI.Instance.GetScreenCenterTilePosition();
            Note($"camera target=({target.X},{target.Y}) center=({center.X:F1},{center.Y:F1})");

            string label = spectator ? "spectator" : "normal";
            string path = Path.Combine(evidence, id.ToString("N") + "-" + label + ".png");
            if (run.TryCaptureScreenshot(path, out var refusal))
            {
                for (int frame = 0; frame < 180 && (!File.Exists(path) || new FileInfo(path).Length == 0); frame++)
                    yield return AutomationWait.NextFrame;
                if (File.Exists(path) && new FileInfo(path).Length > 0)
                {
                    yield return AutomationWait.NextFrame;
                    Require(!run.TryCaptureScreenshot(path, out var exists) && !string.IsNullOrEmpty(exists),
                        "Screenshot helper should refuse an existing file.");
                    Note("PNG " + path + " bytes=" + new FileInfo(path).Length);
                }
                else failures.Add(label + " PNG was not produced.");
            }
            else failures.Add(label + " screenshot request refused: " + refusal);

            int drawnUnit = 0;
            DrawnSpriteInfo unit = null;
            string firstRefusal = null;
            for (int frame = 0; frame < 90 && unit == null; frame++)
            {
                foreach (var candidate in candidates)
                {
                    if (!run.TryGetDrawnUnitSprite(candidate.Id, out var body, out var unitRefusal))
                    {
                        if (firstRefusal == null) firstRefusal = unitRefusal;
                        continue;
                    }
                    Require(body.Layer == DrawnSpriteLayer.UnitBody,
                        $"Unexpected layer {body.Layer} for unit {candidate.Id}.");
                    if (!body.IsVanilla)
                    {
                        Require(body.File == -1 && body.Image == -1,
                            $"Non-Vanilla unit {candidate.Id} returned GM={body.File}/{body.Image}.");
                        if (firstRefusal == null)
                        {
                            firstRefusal = $"Non-Vanilla unit {candidate.Id} sprite={body.SpriteName} texture={body.TextureName}";
                            Note(firstRefusal);
                        }
                    }
                    else Require(body.File >= 0 && body.Image >= 0,
                        $"Invalid unit {candidate.Id} GM={body.File}/{body.Image}.");
                    // The original scenario requires a GM sprite. The opt-in merged test
                    // requires the mod's color page and rejects unrelated replacements.
                    bool colorPage = body.TextureName.StartsWith("BugfixesAndQoL_SpritePage", StringComparison.Ordinal)
                        && int.TryParse(body.TextureName.Substring("BugfixesAndQoL_SpritePage".Length), out int page)
                        && page >= 0;
                    if (merged ? body.IsVanilla || !colorPage : !body.IsVanilla) continue;
                    unit = body;
                    drawnUnit = candidate.Id;
                    break;
                }
                if (unit == null) yield return AutomationWait.NextFrame;
            }
            if (unit == null)
            {
                var renderers = typeof(GameMap).GetField("chimps", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(GameMap.instance) as System.Collections.IDictionary;
                string keys = renderers == null ? "unavailable" : string.Join(",", renderers.Keys.Cast<int>().Take(12));
                failures.Add(label + (merged ? " has no merged unit body." : " has no drawn native unit body.") + " First refusal: " + firstRefusal + ". Sample renderer IDs: " + keys);
            }
            else
            {
                Note($"unit id={drawnUnit} sprite={unit.SpriteName} texture={unit.TextureName} GM={unit.File}/{unit.Image}");
            }
            Require(!run.TryGetDrawnUnitSprite(0, out _, out var missingUnit) && !string.IsNullOrEmpty(missingUnit),
                "Unit ID zero should be refused.");

            DrawnSpriteInfo tile = null;
            int tileX = 0, tileY = 0;
            string lastTileRefusal = null;
            for (int dy = -4; dy <= 4 && tile == null; dy++)
            for (int dx = -4; dx <= 4 && tile == null; dx++)
            {
                tileX = target.X + dx;
                tileY = target.Y + dy;
                if (run.TryGetDrawnTileSprite(tileX, tileY, out var result, out lastTileRefusal) && result.IsVanilla)
                    tile = result;
            }
            if (tile == null) failures.Add(label + " has no Vanilla tile around the camera target: " + lastTileRefusal);
            else
            {
                Require(tile.Layer == DrawnSpriteLayer.Tile && tile.File >= 0 && tile.Image >= 0,
                    $"Invalid tile ({tileX},{tileY}) GM={tile.File}/{tile.Image}.");
                Note($"tile=({tileX},{tileY}) sprite={tile.SpriteName} texture={tile.TextureName} GM={tile.File}/{tile.Image}");
            }
            Require(!run.TryGetDrawnTileSprite(-1, -1, out _, out var missingTile) && !string.IsNullOrEmpty(missingTile),
                "Out-of-map query should be refused.");

            camera.AllowMove = true;
            if (!camera.isMapLocked()) camera.toggleMapLocked();
        }

        private static IEnumerable<AutomationWait> CheckResults(List<string> failures)
        {
            Require(failures.Count == 0, string.Join(" | ", failures));
            yield break;
        }

        private static (int Id, int X, int Y, eChimps Type)[] AliveOwnedUnits()
        {
            var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            var ids = new List<(int, int, int, eChimps)>();
            for (int spanIndex = 0; spanIndex < units.Length; spanIndex++)
            {
                ref var unit = ref units[spanIndex];
                if (unit.r_AliveState == AliveState.IsAlive && unit.r_GlobalId != 0 &&
                    unit.r_ControllableForPlayerId > 0 && unit.r_ControllableForPlayerId <= 2)
                    ids.Add((spanIndex + 1, unit.r_CurrentTilePositionX, unit.r_CurrentTilePositionY, unit.r_UnitChimp));
            }
            return ids.ToArray();
        }

        private static IEnumerable<AutomationWait> ReturnToMenu(AutomationRun run)
        {
            var view = MainViewModel.Instance;
            view.HUDIngameMenu.restartSkirmishMapInfo = null;
            view.HUDmain.InGameOptions(null, null);
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonIngameMenuCommand.Execute("6");
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonConfirmationCommand.Execute("1");
            yield return AutomationWait.Until("main menu following normal skirmish", () => run.CurrentMission == null &&
                FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static void Note(string text) => log.LogInfo($"[{DateTime.Now:HH:mm:ss.fff}] PR142 {text}");
    }
}
