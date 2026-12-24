using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using APIShared.Automation;
using BepInEx.Bootstrap;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;

namespace AiSiegeCrewTest
{
    internal sealed class SiegeDirectionFixture
    {
        private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int FindSite(IntPtr pathing, int maxDepth, int fromX, int fromY, int tribe, int metric, int owner);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);

        private readonly string map;
        private readonly bool expectCorrection;
        private readonly Action<string> log;

        internal SiegeDirectionFixture(string map, string scenario, Action<string> log)
        {
            this.map = map;
            expectCorrection = scenario == "siege-direction-fixed";
            this.log = log;
        }

        internal static bool Owns(string scenario) => scenario == "siege-direction-control" || scenario == "siege-direction-fixed";

        internal IEnumerable<AutomationStep> Steps()
        {
            yield return new AutomationStep("siege-direction-skirmish", TimeSpan.FromSeconds(150), Start);
            yield return new AutomationStep("siege-direction-native-search", TimeSpan.FromSeconds(75), Search, true);
        }

        private IEnumerable<AutomationWait> Start(AutomationRun run)
        {
            var plugin = Chainloader.PluginInfos["BugfixesAndQoL_Serp"].Instance;
            object settings = plugin.GetType().GetProperty("Settings").GetValue(plugin);
            settings.GetType().GetProperty("EnableMod").SetValue(settings, expectCorrection);

            var rat = new SkirmishAiSlot(AILords.SK_RAT)
            {
                Placement = new SkirmishSlotPlacement(1, 2),
                Aivs = new[] { new SkirmishAiv(1) },
                AivRotationDegrees = 0
            };
            var setup = new SkirmishStartOptions(map, new[] { rat })
            {
                Human = new SkirmishSlotPlacement(0, 1),
                PrebuiltCastles = false,
                GameSpeed = 30
            };
            foreach (var wait in run.StartSkirmish(setup)) yield return wait;
        }

        private IEnumerable<AutomationWait> Search(AutomationRun run)
        {
            yield return run.WaitForPlayState(run.CurrentMission);
            if (MainViewModel.Instance.Show_HUD_Briefing)
                MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("briefing closed", () => !MainViewModel.Instance.Show_HUD_Briefing);
            foreach (var wait in run.SetPause(run.CurrentMission, true)) yield return wait;
            run.InSimulation(run.CurrentMission, () => { AssertCandidates(run); return 0; });
        }

        private unsafe void AssertCandidates(AutomationRun run)
        {
            string path = Path.Combine(BepInEx.Paths.GameRootPath,
                "Stronghold Crusader Definitive Edition_Data", "Plugins", "x86_64", "CrusaderDE.dll");
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create())
                Require(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == NativeHash, "Unknown native image.");
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            Require(image != IntPtr.Zero, "No native image was loaded.");
            byte opcode = Marshal.ReadByte(image, 0xEA9F7);
            Require(opcode == 0xE9 || (opcode == 0xFF && Marshal.ReadByte(image, 0xEA9F8) == 0x25),
                "The candidate validator does not have the Fixes inline entry.");
            var find = Marshal.GetDelegateForFunctionPointer<FindSite>(IntPtr.Add(image, 0xEA760));
            var players = GamePlayerManagerAPI.Instance;
            int targetId = players.GetLocalPlayerId();
            int aiId = 0;
            for (int id = 1; id <= 8; id++)
                if (players.IsAIPlayer(id)) { Require(aiId == 0, "Expected one AI lord."); aiId = id; }
            Require(aiId != 0 && aiId != targetId, "Expected distinct AI and human players.");
            Require(players.TryGetPlayerResourcesById(aiId, out GamePlayerResources* ai) && ai != null,
                "The AI's resource record is unavailable.");
            Require(players.TryGetPlayerResourcesById(targetId, out GamePlayerResources* target) && target != null,
                "The target's resource record is unavailable.");
            int aiX = (int)ai->r_KeepDoorTilePositionX, aiY = (int)ai->r_KeepDoorTilePositionY;
            int enemyX = (int)target->r_KeepDoorTilePositionX, enemyY = (int)target->r_KeepDoorTilePositionY;
            var tiles = GameTileManagerAPI.Instance;
            Require(tiles.IsTileInsideMapBounds(aiX, aiY) && tiles.IsTileInsideMapBounds(enemyX, enemyY) &&
                    Math.Max(Math.Abs(enemyX - aiX), Math.Abs(enemyY - aiY)) >= 40,
                "The fixture requires two initialized and separated keeps.");
            IntPtr pathing = GamePathingManagerAPI.Instance.GetPathfindingContextView().Address;
            Require(pathing == IntPtr.Add(image, 0x60AD660), "The search context differs from Vanilla's caller.");

            var targetBefore = ai->r_SiegeAttackTargetPlayerId;
            try
            {
                ai->r_SiegeAttackTargetPlayerId = 0;
                for (int offset = 24; offset <= 64; offset += 8)
                {
                    int dx = enemyX - aiX, dy = enemyY - aiY;
                    int scale = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    int sourceX = aiX + offset * dx / scale, sourceY = aiY + offset * dy / scale;
                    if (!tiles.IsTileInsideMapBounds(sourceX, sourceY)) continue;
                    const int depth = 7;
                    int initial = find(pathing, depth, sourceX, sourceY, 0, 0, aiId);
                    if (initial == 0) continue;
                    var point = tiles.GetTileVectorFromId(initial);
                    int tentX = point.X - 7 * dx / scale, tentY = point.Y - 7 * dy / scale;
                    if (!EmptyTentFootprint(tiles, tentX, tentY) || !IsForward(point.X, point.Y, tentX, tentY, enemyX, enemyY))
                        continue;
                    Require(run.TrySpawnBuilding(run.CurrentMission, aiId, tentX - 1, tentY - 1,
                        eMappers.MAPPER_CATAPULT, -1, out int building, out uint global), "The verified tent footprint rejected creation.");
                    int withoutTarget = find(pathing, depth, sourceX, sourceY, 0, 0, aiId);
                    Require(withoutTarget == initial, "The 5x5 spacing check changed the fixture candidate.");

                    ai->r_SiegeAttackTargetPlayerId = (uint)aiId;
                    Require(find(pathing, depth, sourceX, sourceY, 0, 0, aiId) == initial,
                        "Same-player target changed the search.");
                    ai->r_SiegeAttackTargetPlayerId = (uint)targetId;
                    int withTarget = find(pathing, depth, sourceX, sourceY, 0, 0, aiId);
                    var actual = withTarget == 0 ? default : tiles.GetTileVectorFromId(withTarget);
                    log($"SIEGE_DIRECTION owner={aiId} enemy={targetId}@{enemyX},{enemyY} source={sourceX},{sourceY} " +
                        $"tent={building}/{global}@{tentX},{tentY} forward={initial}@{point.X},{point.Y} " +
                        $"selected={withTarget}@{actual.X},{actual.Y} expectedCorrection={expectCorrection}");
                    if (!expectCorrection)
                        Require(withTarget == initial, "Control did not accept the forward candidate.");
                    else
                        Require(withTarget != initial && (withTarget == 0 || !IsForward(actual.X, actual.Y, tentX, tentY, enemyX, enemyY)),
                            "Corrected search accepted a forward candidate next to the existing tent.");
                    return;
                }
                throw new InvalidOperationException("No unoccupied eligible tent fixture found along the keep-to-keep line.");
            }
            finally { ai->r_SiegeAttackTargetPlayerId = targetBefore; }
        }

        private static bool EmptyTentFootprint(GameTileManagerAPI tiles, int centerX, int centerY)
        {
            for (int y = centerY - 1; y <= centerY + 1; ++y)
            for (int x = centerX - 1; x <= centerX + 1; ++x)
            {
                if (!tiles.IsTileInsideMapBounds(x, y)) return false;
                int id = tiles.GetTileId(x, y);
                if (!tiles.IsTileWalkableAndUnoccupied(id) || tiles.GetChimpLayer()[id] != 0) return false;
            }
            return true;
        }

        private static bool IsForward(int x, int y, int tentX, int tentY, int enemyX, int enemyY)
        {
            int dx = enemyX - tentX, dy = enemyY - tentY;
            return Math.Abs(x - tentX) <= 8 && Math.Abs(y - tentY) <= 8 &&
                (x - tentX) * dx + (y - tentY) * dy > Math.Max(Math.Abs(dx), Math.Abs(dy));
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
