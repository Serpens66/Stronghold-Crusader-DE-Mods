using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using APIShared;
using APIShared.Automation;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;

namespace AutoTradeTest
{
    [BepInPlugin(Guid, "AutoTrade Test", "0.1.0")]
    [BepInDependency("000shcdese", "2.15.0")]
    [BepInDependency("APIShared_Serp", "0.81.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "AutoTradeTest_Serp";
        private const string Scenario = "autotrade";
        private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        private const int PlayerManagerRva = 0x366C210;
        private const int EnabledOffset = 0x22D9B5;
        private const int BuyOffset = 0x22DA96;
        private const int SellOffset = 0x22DC58;

        private void Awake()
        {
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!TryReadRequest(request, out var runId)) return;

            var api = ApiShared.ForMod(Guid);
            var log = Logger;
            string map = Config.Bind("Fixture", "Map", "test AI.map", "Local two-player Skirmish map.").Value;
            api.WhenReady(_ => api.Ui.TryPost(() =>
            {
                if (!TryReadRequest(request, out var current) || current != runId) return;
                File.Delete(request);
                api.Automation.Start(runId, new[]
                {
                    new AutomationStep("local-autotrade-skirmish", TimeSpan.FromSeconds(150), run => Start(run, map)),
                    new AutomationStep("player-specific-autotrade", TimeSpan.FromSeconds(35), run => Check(run, log), true)
                }, log, quitWhenDone: true);
            }));
        }

        private static bool TryReadRequest(string request, out System.Guid runId)
        {
            runId = System.Guid.Empty;
            if (!File.Exists(request)) return false;
            string[] lines = File.ReadAllLines(request);
            return lines.Length == 2 && lines[1] == Scenario &&
                System.Guid.TryParseExact(lines[0], "N", out runId) && runId != System.Guid.Empty;
        }

        private static IEnumerable<AutomationWait> Start(AutomationRun run, string map)
        {
            foreach (var wait in run.StartSkirmish(map, new[] { AILords.SK_RAT }))
                yield return wait;
            var mission = run.CurrentMission;
            Require(mission.Mode.IsSingleplayerSkirmish, "AutoTrade fixture needs a local singleplayer Skirmish.");
            yield return run.WaitForPlayState(mission);
            if (MainViewModel.Instance.Show_HUD_Briefing)
                MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("briefing closed", () => !MainViewModel.Instance.Show_HUD_Briefing);
            foreach (var wait in run.SetPause(mission, false)) yield return wait;
            yield return run.WaitForTicks(mission, 8);
        }

        private static IEnumerable<AutomationWait> Check(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            var players = GamePlayerManagerAPI.Instance;
            IntPtr manager = VerifyNativeContract(players);
            int player = PlayerPerspectiveAPI.GetControlledPlayerId();
            run.InSimulation(mission, () =>
            {
                Require(players.IsPlayerIdValid(player) && !players.IsAIPlayer(player),
                    $"The fixture needs a controlled local human. Controlled={player}, native={players.GetLocalPlayerId()}.");
                return true;
            });

            // Hops is immediately after wood in eGoods. An enabled Hops sentinel catches a two-byte Wood flag write.
            const eGoods wood = eGoods.STORED_WOOD_PLANKS, adjacent = eGoods.STORED_RAW_HOPS;
            run.InSimulation(mission, () =>
            {
                Require(players.SetAutoTrade(player, wood, false, 7, 41), "Wood fixture setup failed.");
                Require(players.SetAutoTrade(player, adjacent, true, 3, 19), "Hops sentinel setup failed.");
                Require(Read(manager, player, wood) == (0, 7, 41) && Read(manager, player, adjacent) == (1, 3, 19),
                    "The Wood and Hops fixture states did not reach the native settings.");
                Require(players.SetAutoTrade(player, wood, true, 20, 200), "Player-specific Wood setter failed.");
                return true;
            });

            yield return run.WaitForTicks(mission, 8);
            var result = run.InSimulation(mission, () =>
                (Wood: Read(manager, player, wood), Hops: Read(manager, player, adjacent)));
            Require(result.Wood == (1, 20, 200) && result.Hops == (1, 3, 19),
                $"Unexpected AutoTrade state for player {player}: Wood {result.Wood}, Hops {result.Hops}.");
            log.LogInfo($"[{DateTime.Now:HH:mm:ss.fff}] AUTOTRADE_ACCEPT player={player} wood={result.Wood} hops={result.Hops}");
        }

        private static IntPtr VerifyNativeContract(GamePlayerManagerAPI players)
        {
            using (var process = Process.GetCurrentProcess())
            {
                var module = process.Modules.Cast<ProcessModule>().Single(m =>
                    string.Equals(m.ModuleName, "CrusaderDE.dll", StringComparison.OrdinalIgnoreCase));
                using (var stream = File.OpenRead(module.FileName))
                using (var sha = SHA256.Create())
                {
                    string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
                    Require(hash == NativeHash, $"AutoTrade table audit does not match the loaded game DLL ({hash}).");
                }

                var address = players.GetPlayerManager();
                int tableSlots = (GamePlayerManagerAPI.MAX_PLAYERS + 1) * (int)eGoods.Count;
                int thresholdBytes = tableSlots * sizeof(ushort);
                int tableEnd = PlayerManagerRva + SellOffset + thresholdBytes;
                Require(address != IntPtr.Zero && address == IntPtr.Add(module.BaseAddress, PlayerManagerRva) &&
                    BuyOffset - EnabledOffset == tableSlots && SellOffset - BuyOffset == thresholdBytes &&
                    tableEnd <= module.ModuleMemorySize, "The AutoTrade tables are outside the verified player manager image.");
                return address;
            }
        }

        private static (int Enabled, int Buy, int Sell) Read(IntPtr manager, int player, eGoods good)
        {
            int index = player * (int)eGoods.Count + (int)good;
            return (Marshal.ReadByte(manager, EnabledOffset + index),
                unchecked((ushort)Marshal.ReadInt16(manager, BuyOffset + index * sizeof(ushort))),
                unchecked((ushort)Marshal.ReadInt16(manager, SellOffset + index * sizeof(ushort))));
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
