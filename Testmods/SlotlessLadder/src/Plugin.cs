using System;
using System.Collections.Generic;
using System.IO;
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
        private static ManualLogSource log;
        private static CrusaderLibraryLoadContext nativeContext;
        private static SlotlessLadderRuntime candidate;
        private static PclReachabilityRegistration cursorRegistration;
        private static string cursorError;

        private void Awake()
        {
            log = Logger;
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(request))
                return;

            string[] lines = File.ReadAllLines(request);
            if (lines.Length != 2 ||
                (lines[1] != VanillaControl && lines[1] != SlotlessAcceptance && lines[1] != CompareBoth) ||
                !System.Guid.TryParseExact(lines[0], "N", out var runId) || runId == System.Guid.Empty)
                return;

            string scenario = lines[1];
            if (scenario != VanillaControl)
            {
                candidate = new SlotlessLadderRuntime(Report, ReportError);
                CrusaderLibrary.Instance.LibraryLoaded += context =>
                {
                    SlotlessLadderCursor.TryRegister(context, candidate, out cursorRegistration, out cursorError);
                    Volatile.Write(ref nativeContext, context);
                };
            }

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
            if (scenario != VanillaControl && !TryStartCandidate(api, out string reason))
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
            var steps = scenario == CompareBoth ? CompareSteps()
                : LadderAcceptanceFixture.CreateSteps(scenario == SlotlessAcceptance, Report);
            api.Automation.Start(runId, steps, log, quitWhenDone: true);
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
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.FrontEnd);
            yield return AutomationWait.Until("ready main menu after the vanilla control", () =>
                run.CurrentMission == null && MainViewModel.Instance.Show_Frontend_MainMenu);
            candidate.EnableForNextMission();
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
