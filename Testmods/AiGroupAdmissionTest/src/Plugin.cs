using System;
using System.IO;
using APIShared;
using BepInEx;
using BepInEx.Logging;

namespace AiGroupAdmissionTest
{
    // Explicit-request-only acceptance of AI group admission (APIShared AiMilitary). Without a
    // matching run request the plugin stays inert. The run is rooted by APIShared's durable
    // automation and the static Plugin.active field; there is no Update, coroutine or teardown path.
    [BepInPlugin(Guid, "AI Group Admission Test", "0.1.1")]
    [BepInDependency("000shcdese", "2.14.3")]
    [BepInDependency("APIShared_Serp", "0.79.6")]
    [BepInDependency("Spectator_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "AiGroupAdmissionTest_Serp";
        private static ManualLogSource log;
        private static Fixture active;
        private static bool initialized;

        private void Awake()
        {
            if (initialized) return;
            initialized = true; log = Logger;
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(request)) return;
            var lines = File.ReadAllLines(request);
            if (lines.Length < 2 || !(Fixture.Owns(lines[1]) || lines[1] == Fixture.OriginalScenario)) return;
            if (!System.Guid.TryParseExact(lines[0], "N", out var runId) || runId == System.Guid.Empty)
            { Stamp("invalid owned request; not consumed"); return; }
            bool siege = lines[1] == Fixture.SiegeScenario || lines[1] == Fixture.SiegeLordScenario;
            bool wall = lines[1] == Fixture.EngageWallControlScenario || lines[1] == Fixture.EngageWallFixedScenario ||
                lines[1] == Fixture.EngageWallPhaseFourScenario;
            bool fixedEngage = lines[1] == Fixture.EngageFixedScenario || lines[1] == Fixture.EngageFixedSaveScenario;
            bool engage = lines[1] == Fixture.EngageScenario || lines[1] == Fixture.EngageMeleeScenario ||
                lines[1] == Fixture.EngageBlockedScenario || lines[1] == Fixture.EngagePersistentScenario || fixedEngage ||
                lines[1] == Fixture.RaidMigrationScenario;
#if ENGAGE_MELEE_OBSERVATION
            if (lines[1] == Fixture.EngageWallControlScenario)
                SHCDESE.API.LowLevel.CrusaderLibrary.Instance.LibraryLoaded += context =>
                    EngageUnitSelectorProbe.Install(context, log, () => active);
            if (engage)
                SHCDESE.API.LowLevel.CrusaderLibrary.Instance.LibraryLoaded += context =>
                {
                    RegisterMeleeObserver();
                    if (lines[1] != Fixture.RaidMigrationScenario && !fixedEngage)
                        EngageChoreOrigin.Install(context, log, () => active);
                };
#endif
            string map = siege
                ? Config.Bind("Fixture", "SiegeMap", "test AI overbuild eachother.map", "Existing local Skirmish map with at least two AI starts (ai-siege).").Value
                : Config.Bind("Fixture", "Map", "test AI.map", "Existing local Skirmish map with one AI start.").Value;
            int speed = Config.Bind("Fixture", "GameSpeed", 250, "Engine frame rate used during the run.").Value;
            var api = ApiShared.ForMod(Guid);
            api.WhenReady(_ => {
                if (!api.Ui.TryPost(() => {
                    active = new Fixture(map, speed, runId, Stamp) { KillTargetLord = lines[1] == Fixture.SiegeLordScenario,
                        OriginalSave = Config.Bind("Fixture", "OriginalSave", "test_diagonal.sav", "Original local save for original-save scenario (read only).").Value };
                    if (wall)
                    {
                        active.WallControls = true;
                        active.WallPhaseFourOnly = lines[1] == Fixture.EngageWallPhaseFourScenario;
                        active.WallControlsFixed = lines[1] == Fixture.EngageWallFixedScenario || active.WallPhaseFourOnly;
#if ENGAGE_MELEE_OBSERVATION
                        active.RegisterEngageObservers();
#endif
                    }
                    if (engage)
                    {
                        active.EngageFixtureDirectory = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "fixtures");
                        active.EngageMeleeControl = lines[1] == Fixture.EngageMeleeScenario;
                        active.EngageFixedControl = fixedEngage;
                        active.EngageFixedSaveControl = lines[1] == Fixture.EngageFixedSaveScenario;
                        active.EngagePersistentControl = lines[1] == Fixture.EngagePersistentScenario || active.EngageFixedControl;
                        active.EngageBlockedControl = lines[1] == Fixture.EngageBlockedScenario || active.EngagePersistentControl;
                        active.RaidMigrationControl = lines[1] == Fixture.RaidMigrationScenario;
#if ENGAGE_MELEE_OBSERVATION
                        if (!active.RaidMigrationControl) active.RegisterEngageObservers();
#else
                        if (lines[1] == Fixture.EngageScenario) active.RegisterEngageObservers();
#endif
                    }
                    File.Delete(request);
                    api.Automation.Start(runId, lines[1] == Fixture.OriginalScenario ? active.OriginalSteps() :
                        wall ? active.EngageWallSteps() : engage ? active.EngageSteps() : siege ? active.SiegeSteps() : active.Steps(), log,
                        result => {
                            active.StopEngageObservation();
                            Stamp("finished status=" + result.Status + " step=" + result.Step + " detail=" + result.Detail);
                        }, quitWhenDone: true);
                })) Stamp("Unity dispatch unavailable; request not consumed");
            });
        }

        private static void Stamp(string text) => log.LogInfo("[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] AI_GROUP_ACCEPT " + text);

#if ENGAGE_MELEE_OBSERVATION
        private static void RegisterMeleeObserver()
        {
            bool registered = APIShared.Units.AiMilitary.MeleeAttackPointEvents.TryRegister(Guid,
                Fixture.EngageScenario, tribeId => active?.WantsEngageMeleeObservation(tribeId) ?? false,
                result => active?.ObserveEngageMelee(result), out string reason);
            if (!registered) Stamp("ENGAGE_MELEE_UNAVAILABLE " + reason);
        }
#endif
    }
}
