using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Automation;
using APIShared.ModSettings;
using APIShared.Savegames;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace AiBuildingAccessTest
{
    [BepInPlugin(Guid, "AI Building Access Test", "0.1.0")]
    [BepInDependency("000shcdese", "2.14.4")]
    [BepInDependency("APIShared_Serp", "0.82.0")]
    [BepInDependency(MainMod)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "AiBuildingAccessTest_Serp";
        internal const string MainMod = "BugfixesAndQoL_Serp";
        private static Fixture[] active;

        private void Awake()
        {
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(request)) return;
            string[] lines = File.ReadAllLines(request);
            if (lines.Length < 2 || !Fixture.Owns(lines[1])) return;
            if (!System.Guid.TryParseExact(lines[0], "N", out Guid runId) || runId == System.Guid.Empty) return;

            ManualLogSource log = Logger;
            var api = ApiShared.ForMod(Guid);
            api.WhenReady(_ =>
            {
                if (!api.Ui.TryPost(() =>
                {
                    if (active != null) return;
                    string[] scenarios = Fixture.Expand(lines[1]);
                    active = scenarios.Select(scenario => new Fixture(scenario, log)).ToArray();
                    var steps = active.SelectMany((fixture, index) => fixture.Steps(api, index < active.Length - 1));
                    File.Delete(request);
                    api.Automation.Start(runId, steps, log, result =>
                    {
                        foreach (Fixture fixture in active) fixture.Stop();
                        log.LogInfo($"[{DateTime.Now:HH:mm:ss.fff}] AI_STABLE_TEST suite={lines[1]} " +
                            $"status={result.Status} step={result.Step} detail={result.Detail}");
                    }, quitWhenDone: true);
                }))
                    log.LogError($"[{DateTime.Now:HH:mm:ss.fff}] AI_STABLE_TEST Unity dispatch unavailable.");
            });
        }
    }

    internal sealed partial class Fixture : IAivBuildStepObserver
    {
        private const string StableSetting = "AllowAiStablesWithoutAccess";
        private const string DemolitionSetting = "InaccessibleAIBuildingDemolitionProtection";
        private int playerId = 4;
        private int frameIndex = 235;
        private int targetX = 294;
        private int targetY = 253;
        private int keepX = 272;
        private int keepY = 267;
        private const int StableSize = 6;
        private const int GoldGrant = 30000;
        private const int ProductionSampleTicks = 700;
        private readonly string scenario;
        private readonly bool enabled;
        private readonly bool fresh;
        private readonly bool prebuilt;
        private readonly ManualLogSource log;
        private int armed;
        private Attempt result;

        internal static bool Owns(string scenario) => scenario == "godfrey-on" || scenario == "godfrey-off" ||
            scenario == "fresh-on" || scenario == "fresh-off" || scenario == "prebuilt-on" || scenario == "prebuilt-off" ||
            scenario == "godfrey-all" || scenario == "fresh-all" || scenario == "stable-access-all" || scenario == "prebuilt-all" ||
            scenario == "stable-access-extended";

        internal static string[] Expand(string scenario)
        {
            switch (scenario)
            {
                case "godfrey-all": return new[] { "godfrey-off", "godfrey-on" };
                case "fresh-all": return new[] { "fresh-off", "fresh-on" };
                case "stable-access-all": return new[] { "godfrey-off", "godfrey-on", "fresh-off", "fresh-on" };
                case "prebuilt-all": return new[] { "prebuilt-off", "prebuilt-on" };
                case "stable-access-extended": return new[] { "godfrey-off", "godfrey-on", "fresh-off", "fresh-on", "prebuilt-off", "prebuilt-on" };
                default: return new[] { scenario };
            }
        }

        internal Fixture(string scenario, ManualLogSource log)
        {
            this.scenario = scenario;
            enabled = scenario.EndsWith("-on", StringComparison.Ordinal);
            fresh = scenario.StartsWith("fresh-", StringComparison.Ordinal);
            prebuilt = scenario.StartsWith("prebuilt-", StringComparison.Ordinal);
            this.log = log;
        }

        internal IEnumerable<AutomationStep> Steps(ModApiClient api, bool returnToMenu)
        {
            yield return new AutomationStep(scenario + "-start", TimeSpan.FromSeconds(110), run => Load(api, run));
            yield return new AutomationStep(scenario + "-attempt", TimeSpan.FromSeconds(enabled ? 170 : 110),
                prebuilt ? VerifyPrebuilt : Rebuild, missionBound: true);
            if (returnToMenu)
                yield return new AutomationStep(scenario + "-retire", TimeSpan.FromSeconds(40), ReturnToMenu);
        }

        private static IEnumerable<AutomationWait> ReturnToMenu(AutomationRun run)
        {
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.FrontEnd);
            yield return AutomationWait.Until("main menu and retired test mission", () =>
                run.CurrentMission == null && MainViewModel.viewModelLoaded &&
                FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu);
        }

        private IEnumerable<AutomationWait> Load(ModApiClient api, AutomationRun run)
        {
            Require(api.TryGetAivBuildStep(out IAivBuildStepCapability observer, out var diagnostic), diagnostic?.Reason);
            Require(observer.TryRegisterObserver(scenario, this, out diagnostic), diagnostic?.Reason);
            yield return AutomationWait.Until("editable host settings in the menu", () =>
                run.CurrentMission == null && ModSettingsApplication.Endpoints.TryGetValue(Plugin.MainMod, out var model)
                && model.CanEditHostSettings);

            var settings = ModSettingsApplication.Endpoints[Plugin.MainMod];
            settings.System_LoadModDefaults();
            Require(ReadSetting<bool>(settings, StableSetting), "The stable setting must default on.");
            WriteSetting(settings, "EnableMod", true);
            WriteSetting(settings, "EnableLocalAutosave", false);
            WriteSetting(settings, StableSetting, enabled);
            // The new stall policy must protect the stable even under the Vanilla demolition mode.
            WriteSetting(settings, DemolitionSetting, 0);
            if (prebuilt || fresh)
            {
                foreach (AutomationWait wait in StartCyclades(run)) yield return wait;
                CheckSettings(settings);
                yield break;
            }
            string fixture = Path.Combine(Paths.BepInExRootPath, "SerpAutomationRollback", "fixture.sav");
            Require(File.Exists(fixture), "The hidden runner must supply the original Godfrey save via -SaveFixture.");
            Require(SavegameModSettings.GetLoadChoiceState(fixture) != SavegameLoadChoiceState.SavedOnly,
                "The fixture must allow the explicitly selected current settings.");
            SavegameModSettings.PrepareLoad(fixture, true);
            foreach (AutomationWait wait in run.LoadSave(fixture)) yield return wait;
            Require(run.CurrentMission.IsSave && !run.CurrentMission.Mode.IsRealMultiplayer,
                "Expected a local saved mission.");
            CheckSettings(settings);
        }

        private void CheckSettings(object settings)
        {
            Require(ReadSetting<bool>(settings, "EnableMod") && ReadSetting<bool>(settings, StableSetting) == enabled &&
                ReadSetting<int>(settings, DemolitionSetting) == 0, "Loaded settings did not match the test case.");
            Info("SETTINGS enabled=" + enabled + " demolition=vanilla");
        }

        private IEnumerable<AutomationWait> Rebuild(AutomationRun run)
        {
            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            if (fresh)
            {
                yield return WaitForFreshGameplay(run);
                yield return run.WaitForTicks(mission, 80);
            }
            foreach (AutomationWait wait in run.SetPause(mission, true)) yield return wait;
            run.InSimulation(mission, () =>
            {
                if (fresh) PrepareFreshFrame();
                else PrepareFixture();
                Volatile.Write(ref armed, 1);
                return true;
            });
            foreach (AutomationWait wait in run.SetPause(mission, false)) yield return wait;
            yield return AutomationWait.Until("native placement attempt for the funded but disconnected stall frame",
                () => Volatile.Read(ref result) != null);
            Attempt attempt = Volatile.Read(ref result);
            Require(attempt.Error == null, attempt.Error);
            Require(attempt.Succeeded == enabled, "Unexpected rebuild result: " + attempt);
            Info("REBUILD enabled=" + enabled + " " + attempt);
            foreach (AutomationWait wait in VerifySurvivalAndProduction(run, attempt)) yield return wait;
            Info("VERDICT enabled=" + enabled + " frame=" + frameIndex + " buildingGlobal=" + attempt.BuildingGlobal);
        }

        private unsafe void PrepareFixture()
        {
            Require(GamePlayerManagerAPI.Instance.IsAIPlayer(playerId), "Save player 4 is not an AI lord.");
            var aiv = GameAIVManagerAPI.Instance;
            Require(aiv.TryGetVillageByPlayerId(playerId, out AivVillageState* village) && village != null &&
                village->UnlockedBuildStep >= frameIndex && village->MaximumBuildStep >= frameIndex,
                "The expected Godfrey AIV frame is not unlocked.");
            AivBuildStep step = ReadFrame();
            Require(step.State == AivBuildStepState.RetryPending, "The original stall is not waiting to retry.");
            int tileId = CheckFootprint(step);
            ReadDisconnectedRoute(tileId, out int source, out int target);
            var players = GamePlayerManagerAPI.Instance;
            Require(players.SetPlayerGold(playerId, GoldGrant) && players.GetPlayerGold(playerId) >= GoldGrant,
                "Could not fund the owned test world.");
            Require(ReadPlanks() >= 20, "Godfrey lacks construction wood.");
            Info($"FIXTURE frame={frameIndex} tile={tileId} keepPcl={source} targetPcl={target} portals=0 gold={GoldGrant} wood={ReadPlanks()} delay={step.RebuildDelay}");
        }

        private unsafe AivBuildStep ReadFrame()
        {
            var aiv = GameAIVManagerAPI.Instance;
            if (!aiv.TryGetVillageSlotByPlayerId(playerId, out int slot) ||
                !aiv.TryGetBuildStep(slot, frameIndex, out AivBuildStep* step) || step == null ||
                step->BuildingType != eMappers.MAPPER_STABLES)
                throw new InvalidOperationException("The selected Godfrey AIV stall frame was not found.");
            return *step;
        }

        private int CheckFootprint(AivBuildStep step)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int y = targetY; y < targetY + StableSize; ++y)
                for (int x = targetX; x < targetX + StableSize; ++x)
                    if (!tiles.IsTileInsideMapBounds(x, y) || tiles.GetTileBuildingId(tiles.GetTileId(x, y)) != 0)
                        throw new InvalidOperationException("Stall footprint is not an empty 6x6 area.");
            int tileId = tiles.GetTileId(targetX, targetY);
            Require(step.MapTileIdOrBufferIndex == tileId, "AIV stall anchor did not match the save fixture.");
            return tileId;
        }

        private unsafe void ReadDisconnectedRoute(int tileId, out int source, out int target)
        {
            source = fresh || prebuilt ? ReadCycladesKeepComponent() : ReadKeepComponent();
            target = GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(tileId);
            Require(IsDisconnectedComponent(source, target), "The stall lacks a separate active path region without a portal.");
        }

        private unsafe int ReadKeepComponent()
        {
            if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(playerId, out GamePlayerResources* resources)
                || resources == null || resources->r_KeepTilePositionX != keepX || resources->r_KeepTilePositionY != keepY)
                throw new InvalidOperationException("The saved Godfrey keep could not be verified.");
            return GamePathingManagerAPI.Instance.GetPathComponentIdByTileId((int)resources->r_KeepTileId);
        }

        private static bool IsDisconnectedComponent(int source, int target)
        {
            if (source <= 0 || target <= 0 || source == target) return false;
            foreach (ref PathConnectionRecord record in GamePathingManagerAPI.Instance.GetPathConnectionRecords())
                if (record.r_IsActive != 0 && (record.r_PathComponentA == target ||
                    record.r_PathComponentB == target || record.r_PathComponentC == target)) return false;
            return true;
        }

        private int[] FindAdjacentOpenTiles(int targetComponent)
        {
            var tiles = GameTileManagerAPI.Instance;
            var pathing = GamePathingManagerAPI.Instance;
            var adjacent = new List<int>();
            for (int y = targetY - 1; y <= targetY + StableSize; ++y)
                for (int x = targetX - 1; x <= targetX + StableSize; ++x)
                    if ((x == targetX - 1 || x == targetX + StableSize || y == targetY - 1 || y == targetY + StableSize) &&
                        tiles.IsTileInsideMapBounds(x, y))
                    {
                        int id = tiles.GetTileId(x, y);
                        if (tiles.IsTileWalkableAndUnoccupied(id) && pathing.GetPathComponentIdByTileId(id) == targetComponent)
                            adjacent.Add(id);
                    }
            Require(adjacent.Count > 0, "The disconnected stable footprint has no adjacent path tile for the post-build check.");
            return adjacent.ToArray();
        }

        private unsafe uint ReadPlanks()
        {
            if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(playerId, out GamePlayerResources* resources)
                || resources == null)
                throw new InvalidOperationException("Could not read Godfrey's wood stock.");
            return resources->r_TotalGoodsWoodPlanks;
        }

        IAivBuildStepInvocation IAivBuildStepObserver.TryBegin(AivBuildStepContext context)
        {
            if (prebuilt) return TryBeginPrebuilt(context);
            if (Volatile.Read(ref armed) == 0 || context.PlayerId != playerId || context.FrameIndex != frameIndex ||
                context.RestrictedMode != 0 || context.FreeOrForced != 0)
                return null;

            try
            {
                AivBuildStep step = ReadFrame();
                if (step.State != (fresh ? AivBuildStepState.Pending : AivBuildStepState.RetryPending) ||
                    step.RebuildDelay != 0) return null;
                int tile = CheckFootprint(step);
                int gold = GamePlayerManagerAPI.Instance.GetPlayerGold(playerId);
                uint wood = ReadPlanks();
                Require(gold >= 400 && wood >= 20, "The natural retry is no longer funded.");
                ReadDisconnectedRoute(tile, out int source, out int target);
                return new Attempt(this, tile, source, target, gold, wood);
            }
            catch (Exception ex)
            {
                Finish(new Attempt(this, 0, 0, 0, 0, 0) { Error = ex.Message });
                return null;
            }
        }

        private sealed class Attempt : IAivBuildStepInvocation
        {
            private readonly Fixture owner;
            internal readonly int Tile, Source, Target, Gold;
            internal readonly uint Wood;
            internal readonly int[] AdjacentOpenTiles;
            internal bool Succeeded;
            internal uint BuildingGlobal;
            internal byte InitialHorseStock;
            internal short InitialHorseRecharge;
            internal string Error;
            private int resultCode;
            private AivBuildStepState state;
            private byte delay;

            internal Attempt(Fixture owner, int tile, int source, int target, int gold, uint wood)
            {
                this.owner = owner;
                Tile = tile;
                Source = source;
                Target = target;
                Gold = gold;
                Wood = wood;
                if (owner.enabled && (owner.fresh || owner.prebuilt) && target > 0)
                    AdjacentOpenTiles = owner.FindAdjacentOpenTiles(target);
            }

            public unsafe void Complete(AivBuildStepCompletion completion)
            {
                try
                {
                    resultCode = completion.VanillaResult;
                    Require(completion.VanillaCompleted, "Vanilla AIV frame did not return normally.");
                    AivBuildStep next = owner.ReadFrame();
                    state = next.State;
                    delay = next.RebuildDelay;
                    if ((state == AivBuildStepState.RetryPending || state == AivBuildStepState.Pending) &&
                        delay == 0 && resultCode == 0)
                        return; // A prior admission check still blocked this frame before access or placement.
                    int buildingId = GameTileManagerAPI.Instance.GetTileBuildingId(Tile);
                    if (resultCode != 0)
                    {
                        Require(BuildingAccess.TryGetById(buildingId, out GameBuilding* b, out _) &&
                            b->r_PlayerIdOwner == owner.playerId && b->r_BuildingType == eStructs.STRUCT_STABLES &&
                            b->r_TilePositionXBegin == owner.targetX && b->r_TilePositionYBegin == owner.targetY &&
                            b->r_GlobalId != 0 && state == AivBuildStepState.Built,
                            "Successful AIV frame did not create an identified stable at the original anchor.");
                        Succeeded = true;
                        BuildingGlobal = b->r_GlobalId;
                        InitialHorseStock = b->r_TotalHorses;
                        InitialHorseRecharge = b->r_HorseRechargeTimer;
                    }
                    else Require(buildingId == 0 && state == AivBuildStepState.RetryPending && delay == 16,
                        "Failed AIV frame did not retain the missing stall and reset its retry delay.");
                }
                catch (Exception ex) { Error = ex.Message; }
                owner.Finish(this);
            }

            public override string ToString() =>
                $"tile={Tile} keepPcl={Source} targetPcl={Target} gold={Gold} wood={Wood} result={resultCode} state={state} delay={delay} buildingGlobal={BuildingGlobal}";
        }

        private void Finish(Attempt attempt)
        {
            Interlocked.CompareExchange(ref result, attempt, null);
            Stop();
        }

        private IEnumerable<AutomationWait> VerifySurvivalAndProduction(AutomationRun run, Attempt attempt)
        {
            var mission = run.CurrentMission;
            if (enabled) yield return run.WaitForTicks(mission, ProductionSampleTicks);
            foreach (AutomationWait wait in run.SetPause(mission, true)) yield return wait;
            bool produced = run.InSimulation(mission, () => CheckSurvivingStable(attempt));
            if (!enabled || produced) yield break;

            foreach (AutomationWait wait in run.SetPause(mission, false)) yield return wait;
            yield return run.WaitForTicks(mission, ProductionSampleTicks);
            foreach (AutomationWait wait in run.SetPause(mission, true)) yield return wait;
            Require(run.InSimulation(mission, () => CheckSurvivingStable(attempt)),
                "The surviving stable did not add to its initial horse stock within the native tick budget.");
        }

        private unsafe bool CheckSurvivingStable(Attempt attempt)
        {
            int id = GameTileManagerAPI.Instance.GetTileBuildingId(attempt.Tile);
            if (!enabled)
            {
                Require(id == 0, "A stable appeared after the disabled case failed access.");
                return false;
            }
            Require(BuildingAccess.TryGetById(id, out GameBuilding* b, out _) &&
                b->r_GlobalId == attempt.BuildingGlobal && b->r_AliveState == AliveState.IsAlive,
                "The rebuilt stable was removed or did not become alive.");
            string pathEvidence = $"keepPclAtPlacement={attempt.Source} targetPclAtPlacement={attempt.Target}";
            if (fresh || prebuilt)
            {
                int source = ReadCycladesKeepComponent();
                var tiles = GameTileManagerAPI.Instance;
                var pathing = GamePathingManagerAPI.Instance;
                int target = 0;
                foreach (int tile in attempt.AdjacentOpenTiles)
                {
                    int component = pathing.GetPathComponentIdByTileId(tile);
                    if (tiles.IsTileWalkableAndUnoccupied(tile) && IsDisconnectedComponent(source, component))
                    {
                        target = component;
                        break;
                    }
                }
                Require(target > 0, "No verified adjacent path tile is still in a disconnected region after construction.");
                pathEvidence = $"keepPcl={source} targetPcl={target}";
            }
            // Idle horses are stored on the stable. Unit links represent horses assigned to recruited riders.
            bool produced = b->r_TotalHorses > attempt.InitialHorseStock;
            Info($"HORSE_STOCK buildingGlobal={attempt.BuildingGlobal} {pathEvidence} " +
                $"initial={attempt.InitialHorseStock}/{attempt.InitialHorseRecharge} current={b->r_TotalHorses}/{b->r_HorseRechargeTimer} " +
                $"used={b->r_UsedHorses} produced={produced}");
            return produced;
        }

        private static PropertyInfo Setting(object model, string name, Type type)
        {
            PropertyInfo info = model.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (info == null || info.PropertyType != type || !info.CanRead || !info.CanWrite)
                throw new InvalidOperationException("Missing public test setting: " + name);
            return info;
        }

        private static T ReadSetting<T>(object model, string name) =>
            (T)Setting(model, name, typeof(T)).GetValue(model, null);

        private static void WriteSetting<T>(object model, string name, T value)
        {
            Setting(model, name, typeof(T)).SetValue(model, value, null);
            Require(EqualityComparer<T>.Default.Equals(ReadSetting<T>(model, name), value), "Setting rejected: " + name);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message ?? "AI stable test precondition failed.");
        }

        internal void Stop() => Volatile.Write(ref armed, 0);
        internal void Info(string text) => log.LogInfo($"[{DateTime.Now:HH:mm:ss.fff}] AI_STABLE_TEST scenario={scenario} {text}");
    }
}
