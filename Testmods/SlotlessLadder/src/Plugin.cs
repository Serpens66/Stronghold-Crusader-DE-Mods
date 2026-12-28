using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Automation;
using APIShared.Pathfinding;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API.LowLevel;

namespace SlotlessLadder
{
    [BepInPlugin(Guid, "Slotless Ladder Test", "0.1.0")]
    [BepInDependency("000shcdese", "2.15.0")]
    [BepInDependency("APIShared_Serp", "0.87.4")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "SlotlessLadder_Serp";
        private const string VanillaControl = "ladder-vanilla";
        private const string SlotlessAcceptance = "ladder-slotless";
        private const string CompareBoth = "ladder-compare";
        private const string PathfindingMixed = "ladder-pathfinding-mixed";
        private const string PathfindingSave = "ladder-pathfinding-save";
        private const string PathfindingSaveApproach = "ladder-pathfinding-save-approach";
        private const string VanillaSave = "ladder-vanilla-save";
        private const string PathfindingLoadVanilla = "ladder-pathfinding-load-vanilla";
        private const string PathfindingAttackUnit = "ladder-pathfinding-attack-unit";
        private const string PathfindingWaypointAttack = "ladder-pathfinding-waypoint-attack";
        private const string PathfindingAttackMoving = "ladder-pathfinding-attack-moving";
        private const string PathfindingAttackMovingGroup = "ladder-pathfinding-attack-moving-group";
        private const string PathfindingEditor = "ladder-pathfinding-editor";
        private const string PathfindingEditorSave = "ladder-pathfinding-editor-save";
        private const string PathfindingEditorPlay = "ladder-pathfinding-editor-play";
        private const string VanillaAttackMoving = "ladder-vanilla-attack-moving";
        private const string PathfindingAttackBuilding = "ladder-pathfinding-attack-building";
        private const string PathfindingAttackBuildingNative = "ladder-pathfinding-attack-building-native";
        private const string VanillaAiSiege = "ladder-vanilla-ai-siege";
        private const string PathfindingAiSiege = "ladder-pathfinding-ai-siege";
        private const string Lifecycle = "ladder-pathfinding-lifecycle";
        private const string Stress = "ladder-pathfinding-ai-stress";
        private const string VanillaChain = "ladder-vanilla-ai-chain";
        private const string PathfindingChain = "ladder-pathfinding-ai-chain";
        private const string VanillaDoor = "ladder-vanilla-ai-door";
        private const string PathfindingDoor = "ladder-pathfinding-ai-door";
        private const string VanillaPost = "ladder-vanilla-ai-post";
        private const string PathfindingPost = "ladder-pathfinding-ai-post";
        private const string VanillaGate = "ladder-vanilla-ai-gate";
        private const string VanillaAiSiegeCover = "ladder-vanilla-ai-siege-cover";
        private const string PathfindingGate = "ladder-pathfinding-ai-gate";
        private const string PathfindingAiSiegeCover = "ladder-pathfinding-ai-siege-cover";
        private static ManualLogSource log;
        private static CrusaderLibraryLoadContext nativeContext;
        private static SlotlessLadderRuntime candidate;
        private static PclReachabilityRegistration cursorRegistration;
        private static string cursorError;
        internal static LadderAcceptanceFixture.PairedMovement Paired { get; } = new LadderAcceptanceFixture.PairedMovement(Report);

        private void Awake()
        {
            log = Logger;
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(request))
                return;

            string[] lines = File.ReadAllLines(request);
            if (lines.Length != 2 ||
                (lines[1] != VanillaControl && lines[1] != SlotlessAcceptance && lines[1] != CompareBoth &&
                 lines[1] != PathfindingMixed && lines[1] != PathfindingSave && lines[1] != PathfindingSaveApproach &&
                 lines[1] != VanillaSave && lines[1] != PathfindingLoadVanilla && lines[1] != PathfindingAttackUnit &&
                 lines[1] != PathfindingWaypointAttack && lines[1] != PathfindingAttackBuilding && lines[1] != PathfindingAttackBuildingNative &&
                 lines[1] != PathfindingAttackMoving && lines[1] != PathfindingAttackMovingGroup &&
                 lines[1] != VanillaAttackMoving && lines[1] != PathfindingEditor && lines[1] != PathfindingEditorSave &&
                 lines[1] != PathfindingEditorPlay && lines[1] != VanillaAiSiege && lines[1] != PathfindingAiSiege &&
                 lines[1] != VanillaChain && lines[1] != PathfindingChain && lines[1] != Lifecycle && lines[1] != Stress &&
                 lines[1] != VanillaDoor && lines[1] != PathfindingDoor &&
                 lines[1] != VanillaPost && lines[1] != PathfindingPost &&
                 lines[1] != VanillaGate && lines[1] != PathfindingGate &&
                 lines[1] != VanillaAiSiegeCover && lines[1] != PathfindingAiSiegeCover) ||
                !System.Guid.TryParseExact(lines[0], "N", out var runId) || runId == System.Guid.Empty)
                return;

            string scenario = lines[1];
            if (scenario == SlotlessAcceptance || scenario == CompareBoth)
            {
                candidate = new SlotlessLadderRuntime(Report, ReportError);
                CrusaderLibrary.Instance.LibraryLoaded += context =>
                {
                    SlotlessLadderCursor.TryRegister(context, candidate, out cursorRegistration, out cursorError);
                    Volatile.Write(ref nativeContext, context);
                };
            }

            if (scenario == PathfindingWaypointAttack)
                CrusaderLibrary.Instance.LibraryLoaded += context => Volatile.Write(ref nativeContext, context);

            var api = ApiShared.ForMod(Guid);
            api.WhenReady(_ =>
            {
                if (!api.Ui.TryPost(() => Start(api, request, runId, scenario)))
                    log.LogError($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Slotless Ladder Test dispatch refused");
            });
        }

        private static void Start(ModApiClient api, string request, System.Guid runId, string scenario)
        {
            File.Delete(request);
            Report($"START id={runId:N} scenario={scenario}");
            if ((scenario == SlotlessAcceptance || scenario == CompareBoth) &&
                !TryStartCandidate(api, out string reason))
            {
                api.Automation.Start(runId, new[]
                {
                    new AutomationStep("initialize slotless ladder runtime", TimeSpan.FromSeconds(10),
                        _ => throw new InvalidOperationException(reason))
                }, log, quitWhenDone: true);
                return;
            }
            if (scenario == SlotlessAcceptance)
                candidate.EnableForNextMission();
            IEnumerable<AutomationStep> steps;
            if (scenario == PathfindingMixed)
                steps = PreparePathfindingSteps(PathfindingMixedSteps());
            else if (scenario == PathfindingSave || scenario == PathfindingSaveApproach)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateSaveSteps(Report, runId, ReturnToMenu,
                    saveOnApproach: scenario == PathfindingSaveApproach));
            else if (scenario == PathfindingLoadVanilla)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateVanillaLoadSteps(Report));
            else if (scenario == PathfindingAttackUnit)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateAttackUnitSteps(Report));
            else if (scenario == PathfindingWaypointAttack)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateWaypointAttackSteps(Report,
                    Volatile.Read(ref nativeContext)?.ModuleHandle ?? IntPtr.Zero));
            else if (scenario == PathfindingAttackMoving)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateMovingAttackSteps(Report, expectSlotless: true));
            else if (scenario == PathfindingAttackMovingGroup)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateMovingAttackGroupSteps(Report));
            else if (scenario == VanillaAttackMoving)
                steps = LadderAcceptanceFixture.CreateMovingAttackSteps(Report, expectSlotless: false);
            else if (scenario == Lifecycle)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateSteps(true, Report));
            else if (scenario == Stress)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateAiSiegeSteps(Report, true, true, stress: true));
            else if (scenario == VanillaChain || scenario == PathfindingChain)
            {
                steps = LadderAcceptanceFixture.CreateAiSiegeSteps(Report, scenario == PathfindingChain, true, chain: true);
                if (scenario == PathfindingChain) steps = PreparePathfindingSteps(steps);
            }
            else if (scenario == VanillaDoor || scenario == PathfindingDoor)
            {
                steps = LadderAcceptanceFixture.CreateAiSiegeSteps(Report, scenario == PathfindingDoor, true, post: true, door: true);
                if (scenario == PathfindingDoor) steps = PreparePathfindingSteps(steps);
            }
            else if (scenario == VanillaPost || scenario == PathfindingPost)
            {
                steps = LadderAcceptanceFixture.CreateAiSiegeSteps(Report, scenario == PathfindingPost, true, post: true);
                if (scenario == PathfindingPost) steps = PreparePathfindingSteps(steps);
            }
            else if (scenario == VanillaGate || scenario == PathfindingGate)
            {
                steps = LadderAcceptanceFixture.CreateAiSiegeSteps(Report, scenario == PathfindingGate, true, gated: true);
                if (scenario == PathfindingGate) steps = PreparePathfindingSteps(steps);
            }
            else if (scenario == VanillaAiSiege || scenario == VanillaAiSiegeCover)
                steps = LadderAcceptanceFixture.CreateAiSiegeSteps(Report, expectSlotless: false, withCover: scenario == VanillaAiSiegeCover);
            else if (scenario == PathfindingAiSiege || scenario == PathfindingAiSiegeCover)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateAiSiegeSteps(Report, expectSlotless: true,
                    withCover: scenario == PathfindingAiSiegeCover));
            else if (scenario == PathfindingEditor || scenario == PathfindingEditorSave || scenario == PathfindingEditorPlay)
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateEditorSteps(Report, runId,
                    saveDuringClimb: scenario != PathfindingEditor, ReturnToMenu, startAsSkirmish: scenario == PathfindingEditorPlay));
            else if (scenario == PathfindingAttackBuilding || scenario == PathfindingAttackBuildingNative)
            {
                bool slotless = scenario == PathfindingAttackBuilding;
                steps = PreparePathfindingSteps(LadderAcceptanceFixture.CreateAttackBuildingSteps(slotless, Report), slotless);
            }
            else if (scenario == VanillaSave)
                steps = LadderAcceptanceFixture.CreateVanillaSaveSteps(Report, runId);
            else if (scenario == CompareBoth)
                steps = CompareSteps();
            else
                steps = LadderAcceptanceFixture.CreateSteps(scenario == SlotlessAcceptance, Report);
            api.Automation.Start(runId, steps, log, quitWhenDone: true);
        }

        private static IEnumerable<AutomationStep> PreparePathfindingSteps(IEnumerable<AutomationStep> scenarioSteps,
            bool requireCandidate = true)
        {
            yield return new AutomationStep("Pathfinding candidate and skirmish settings", TimeSpan.FromSeconds(15), _ =>
            {
                var plugin = Type.GetType("Pathfinding.PathfindingPlugin, Pathfinding", throwOnError: true);
                var candidateType = plugin.Assembly.GetType("Pathfinding.UnitCommands.SlotlessLadderCandidate");
                bool active = candidateType?.GetProperty("Runtime", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) != null;
                if (active != requireCandidate)
                    throw new InvalidOperationException($"Unexpected Pathfinding ladder candidate activation: {active}.");
                var root = plugin.GetField("processRoot", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
                var settings = plugin.GetProperty("Settings")?.GetValue(root);
                if (settings == null)
                    throw new InvalidOperationException("Pathfinding did not expose its settings.");
                var settingsType = settings.GetType();
                settingsType.GetProperty("EnableMod").SetValue(settings, true);
                settingsType.GetProperty("EnableImprovedManualUnitCommands").SetValue(settings, true);
                settingsType.GetProperty("EnableFriendlyMoatTraversal").SetValue(settings, false);
                Report("PATHFINDING_SETTINGS EnableMod=True EnableImprovedManualUnitCommands=True EnableFriendlyMoatTraversal=False");
                return Array.Empty<AutomationWait>();
            });
            foreach (var step in scenarioSteps)
                yield return step;
        }

        private static IEnumerable<AutomationStep> PathfindingMixedSteps()
        {
            foreach (var step in LadderAcceptanceFixture.CreateMixedSteps(Report, knightLeads: false))
                yield return step;
            yield return new AutomationStep("return to menu for knight-led selection", TimeSpan.FromSeconds(30), ReturnToMenu);
            foreach (var step in LadderAcceptanceFixture.CreateMixedSteps(Report, knightLeads: true))
                yield return step;
            yield return new AutomationStep("return to menu for the spearman group", TimeSpan.FromSeconds(30), ReturnToMenu);
            foreach (var step in LadderAcceptanceFixture.CreateClimbingGroupSteps(Report))
                yield return step;
        }

        private static IEnumerable<AutomationStep> CompareSteps()
        {
            foreach (var step in LadderAcceptanceFixture.CreateSteps(false, info => Report("VANILLA " + info)))
                yield return step;
            yield return new AutomationStep("return to menu and enable candidate", TimeSpan.FromSeconds(30), SwitchMode);
            foreach (var step in LadderAcceptanceFixture.CreateSteps(true, info => Report("SLOTLESS " + info)))
                yield return step;
        }

        private static IEnumerable<AutomationWait> SwitchMode(AutomationRun run)
        {
            foreach (var wait in ReturnToMenu(run))
                yield return wait;
            candidate.EnableForNextMission();
        }

        private static IEnumerable<AutomationWait> ReturnToMenu(AutomationRun run)
        {
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.FrontEnd);
            yield return AutomationWait.Until("main menu ready for the next mission", () =>
                run.CurrentMission == null && MainViewModel.Instance.Show_Frontend_MainMenu);
        }

        private static bool TryStartCandidate(ModApiClient api, out string reason)
        {
            var context = Volatile.Read(ref nativeContext);
            if (context == null)
            {
                reason = "The Extender did not publish the native library.";
                return false;
            }

            if (cursorRegistration == null)
            {
                reason = cursorError ?? "The ladder cursor did not acquire the reachability broker.";
                return false;
            }
            // Pathfinding publishes the same native ladder hooks in every build; never install a second owner.
            if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("Pathfinding_Serp"))
            {
                reason = "Pathfinding owns the native ladder hooks; run the standalone ladder scenarios without Pathfinding.";
                return false;
            }
            if (!NativeLadderHooks.TryInstall(context, log, candidate, out var hooks, out reason) ||
                !candidate.Activate(api, hooks, out reason))
                return false;
            cursorRegistration.SetEnabled(true);
            return true;
        }

        private static void Report(string message) =>
            log.LogInfo($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] LADDER_ACCEPTANCE {message}");

        private static void ReportError(string message) =>
            log.LogError($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] LADDER_ACCEPTANCE {message}");
    }
}
