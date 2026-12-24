using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using APIShared.Automation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace AiBuildingAccessTest
{
    internal sealed partial class Fixture
    {
        private const string FreshLord = "DoNothing";
        private const string FreshLordSha = "E20D0BDA6B1AC9D97F9A1E2BDE3F26EAC6385C5D49F84BE92915E32152463348";
        private const string FreshAivSha = "733FCBA924438DC3142EAC8A0326376DE9DD422A0FE0EC2A2F8B7068574A5606";
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private static void VerifyFixtureFile(string path, string expectedSha)
        {
            Require(File.Exists(path), "Missing fixture asset: " + path);
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                Require(hash == expectedSha, "Unexpected fixture asset SHA-256: " + path + " " + hash);
            }
        }

        private static AutomationWait WaitForFreshGameplay(AutomationRun run) =>
            AutomationWait.Until("interactive fresh gameplay after briefing", () =>
            {
                if (run.CurrentMission == null || !MainViewModel.viewModelLoaded || Director.instance == null)
                    return false;
                var view = MainViewModel.Instance;
                if (view.Show_HUD_Briefing) view.ButtonBriefingResumeCommand.Execute(null);
                return Director.instance.SimRunning && !Director.instance.Paused && !view.Show_HUD_Briefing;
            });

        private unsafe void PrepareFreshFrame()
        {
            var aiv = GameAIVManagerAPI.Instance;
            if (!aiv.TryGetVillageByPlayerId(playerId, out AivVillageState* village) || village == null ||
                !aiv.TryGetVillageSlotByPlayerId(playerId, out int slot) || village->MaximumBuildStep < 0 ||
                village->MaximumBuildStep >= AivVillageState.BUILD_STEP_CAPACITY - 1)
                throw new InvalidOperationException("No spare native frame in the owned DoNothing AIV.");
            Require(village->SelectedVariantIndex == 0 && (int)village->Rotation == 0,
                "Unexpected native AIV selection or rotation in the fresh fixture.");
            frameIndex = village->MaximumBuildStep + 1;
            int tileId = GameTileManagerAPI.Instance.GetTileId(targetX, targetY);
            var frame = new AivBuildStep { BuildingType = eMappers.MAPPER_STABLES, State = AivBuildStepState.Pending,
                MapTileIdOrBufferIndex = tileId, TileCount = 1 };
            CheckFootprint(frame);
            ReadDisconnectedRoute(tileId, out int source, out int target);
            var players = GamePlayerManagerAPI.Instance;
            for (int i = 0; i < 4; ++i) players.TryAddGood(playerId, eGoods.STORED_WOOD_PLANKS, 25);
            Require(ReadPlanks() >= 20 && players.SetPlayerGold(playerId, GoldGrant) && players.GetPlayerGold(playerId) >= GoldGrant,
                "Could not fund the fresh stall frame.");
            if (!aiv.TryGetBuildStep(slot, frameIndex, out AivBuildStep* step) || step == null ||
                step->State != AivBuildStepState.Inactive)
                throw new InvalidOperationException("The proposed test frame is not empty.");
            *step = frame;
            village->UnlockedBuildStep = Math.Max(village->UnlockedBuildStep, frameIndex);
            village->MaximumBuildStep = frameIndex;
            Info($"FRESH_FRAME frame={frameIndex} tile={tileId} keepPcl={source} targetPcl={target} gold={GoldGrant} wood={ReadPlanks()}");
        }
    }
}
