using System;
using System.IO;
using System.Threading;
using APIShared;
using APIShared.Automation;
using BepInEx;
using BepInEx.Logging;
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
        private static ManualLogSource log;
        private static CrusaderLibraryLoadContext nativeContext;
        private static SlotlessLadderRuntime candidate;

        private void Awake()
        {
            log = Logger;
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(request))
                return;

            string[] lines = File.ReadAllLines(request);
            if (lines.Length != 2 || (lines[1] != VanillaControl && lines[1] != SlotlessAcceptance) ||
                !System.Guid.TryParseExact(lines[0], "N", out var runId) || runId == System.Guid.Empty)
                return;

            bool expectSlotless = lines[1] == SlotlessAcceptance;
            if (expectSlotless)
                CrusaderLibrary.Instance.LibraryLoaded += context => Volatile.Write(ref nativeContext, context);

            var api = ApiShared.ForMod(Guid);
            api.WhenReady(_ =>
            {
                if (!api.Ui.TryPost(() => Start(api, request, runId, expectSlotless)))
                    log.LogError($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] Slotless Ladder Test dispatch refused");
            });
        }

        private static void Start(ModApiClient api, string request, System.Guid runId, bool expectSlotless)
        {
            File.Delete(request);
            Report($"START id={runId:N} expectSlotless={expectSlotless}");
            if (expectSlotless && !TryStartCandidate(api, out string reason))
            {
                api.Automation.Start(runId, new[]
                {
                    new AutomationStep("initialize slotless ladder runtime", TimeSpan.FromSeconds(10),
                        _ => throw new InvalidOperationException(reason))
                }, log, quitWhenDone: true);
                return;
            }
            api.Automation.Start(runId, LadderAcceptanceFixture.CreateSteps(expectSlotless, Report), log,
                quitWhenDone: true);
        }

        private static bool TryStartCandidate(ModApiClient api, out string reason)
        {
            var context = Volatile.Read(ref nativeContext);
            if (context == null)
            {
                reason = "The Extender did not publish the native library.";
                return false;
            }

            var runtime = new SlotlessLadderRuntime(Report, ReportError);
            if (!NativeLadderHooks.TryInstall(context, log, runtime, out var hooks, out reason) ||
                !runtime.Activate(api, hooks, out reason))
                return false;
            candidate = runtime;
            return true;
        }

        private static void Report(string message) =>
            log.LogInfo($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] LADDER_ACCEPTANCE {message}");

        private static void ReportError(string message) =>
            log.LogError($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] LADDER_ACCEPTANCE {message}");
    }
}
