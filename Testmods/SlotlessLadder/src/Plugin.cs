using System;
using System.IO;
using APIShared;
using BepInEx;
using BepInEx.Logging;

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
            api.Automation.Start(runId, LadderAcceptanceFixture.CreateSteps(expectSlotless, Report), log,
                quitWhenDone: true);
        }

        private static void Report(string message) =>
            log.LogInfo($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] LADDER_ACCEPTANCE {message}");
    }
}
