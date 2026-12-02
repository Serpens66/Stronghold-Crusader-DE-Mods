using System;
using System.Collections;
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
using ListView = Noesis.ListView;

namespace WallDiagnose
{
    internal static class Acceptance
    {
        private const string Scenario = "prebuilt-wall-owner";
        private const string Map = "4spielerkarte.map";
        private const int Rat = (int)AILords.SK_RAT - 1;

        internal static void TryStart(ModApiClient api, ManualLogSource log)
        {
            string path = Path.Combine(Paths.ConfigPath, "SerpAutomation", Plugin.Guid + ".run");
            if (!File.Exists(path)) return;
            string[] request = File.ReadAllLines(path);
            if (request.Length != 2 || request[1] != Scenario ||
                !Guid.TryParseExact(request[0], "N", out var runId)) return;
            File.Delete(path);
            api.Automation.Start(runId, Steps(log), log, quitWhenDone: true);
        }

        private static IEnumerable<AutomationStep> Steps(ManualLogSource log)
        {
            yield return new AutomationStep("snake-prebuilt", TimeSpan.FromSeconds(110),
                run => Play(run, log, AILords.SK_SNAKE, true));
            yield return new AutomationStep("leave-snake-prebuilt", TimeSpan.FromSeconds(40), Leave);
            yield return new AutomationStep("snake-control", TimeSpan.FromSeconds(110),
                run => Play(run, log, AILords.SK_SNAKE, false));
            yield return new AutomationStep("leave-snake-control", TimeSpan.FromSeconds(40), Leave);
            yield return new AutomationStep("wolf-prebuilt", TimeSpan.FromSeconds(110),
                run => Play(run, log, AILords.SK_WOLF, true));
            yield return new AutomationStep("leave-wolf", TimeSpan.FromSeconds(40), Leave);
            yield return new AutomationStep("saladin-prebuilt", TimeSpan.FromSeconds(110),
                run => Play(run, log, AILords.SK_SALADIN, true));
        }

        private static IEnumerable<AutomationWait> Play(AutomationRun run, ManualLogSource log, AILords target, bool prebuilt)
        {
            yield return AutomationWait.Until("main menu", MenuReady);
            MainViewModel.Instance.ButtonMainMenuFunction("Custom");
            yield return AutomationWait.Until("map list", () =>
                MainViewModel.Instance.FRONTMultiplayer?.currentLobby != null &&
                MainViewModel.Instance.FRONTMultiplayer.FindName("MapList") is ListView list && list.ItemsSource != null);

            var lobby = MainViewModel.Instance.FRONTMultiplayer;
            var maps = (ListView)lobby.FindName("MapList");
            maps.SelectedItem = ((IEnumerable)maps.ItemsSource).OfType<FileRow>()
                .Single(row => string.Equals(Path.GetFileName(row.fileHeader?.filePath), Map, StringComparison.OrdinalIgnoreCase));
            lobby.ButtonClicked("EnableSpectatorMode");
            Require(FRONT_Multiplayer.spectatorMode, "Vanilla spectator mode was not enabled.");
            int targetLord = (int)target - 1;
            lobby.SkirmishAIAddClick(targetLord.ToString());
            yield return AutomationWait.Until(target + " in lobby", () => HasLord(lobby, targetLord));
            lobby.SkirmishAIAddClick(Rat.ToString());
            yield return AutomationWait.Until("Rat in lobby", () => HasLord(lobby, Rat));
            var members = lobby.currentLobby.members.Where(m => m.SkirmishMember && !m.SkirmishHumanMember).ToArray();
            Require(members.Length == 2, "Expected exactly two AI players.");
            foreach (var member in members)
            {
                int slot = lobby.currentLobby.getThisPlayerFromSteamID(member.id.m_SteamID);
                int lord = member.GetLordType();
                Require((lord == targetLord && slot == 1) || (lord == Rat && slot == 2), "Unexpected native player assignment.");
                var aiv = lobby.AIVs[slot - 1];
                aiv.builtIn = aiv.community = aiv.historical = false;
                aiv.builtInLord = true;
                aiv.rotation = 0;
                aiv.aivs.Clear();
                short[] data = AIVLoader.getAIVData(lord, 0);
                Require(data != null && data.Length != 0, "Built-in AIV 0 unavailable.");
                aiv.aivs.Add(new CustomisationFileManager.CustomAIV { lordType = lord, AIVName = "Built-in variant 0", data = data });
            }

            // Vanilla's setup field is private in the shipping assembly.
            var field = typeof(FRONT_Multiplayer).GetField("MPsetupData", BindingFlags.Instance | BindingFlags.NonPublic);
            var setup = field?.GetValue(lobby) as EngineInterface.MultiplayerSetupData;
            Require(setup != null, "Vanilla skirmish setup is unavailable.");
            int[,] locations = GameData.Instance.Keep_Locations;
            int[] sites = Enumerable.Range(0, setup.start_keep_location_order.Length)
                .Where(i => locations[i, 0] >= 0).Take(2).ToArray();
            Require(sites.Length == 2, "The fixture must have two valid start sites.");
            for (int i = 0; i < setup.start_keep_location_order.Length; i++)
                setup.start_keep_location_order[i] = -10;
            setup.start_keep_location_order[sites[0]] = 0;
            setup.start_keep_location_order[sites[1]] = 1;
            setup.advopt_pre_build = prebuilt ? 1 : 0;
            setup.advanced_skirmish_options = 1;
            setup.peacetime = 0;
            setup.starting_gamespeed = 40;
            setup.autosave = 0;
            setup.starting_goods_level = 1;
            setup.fairness = 1;
            log.LogInfo($"[{DateTime.Now:HH:mm:ss.fff}] WALL_DIAGNOSE FIXTURE prebuilt={prebuilt} map={Map} " +
                $"slot1={target} slot2=SK_RAT sites={sites[0]},{sites[1]} aiv=0 rotation=0");

            lobby.ButtonClicked("Play");
            yield return AutomationWait.Until("new skirmish ready", () => run.CurrentMission != null);
            var mission = run.CurrentMission;
            Require(Path.GetFileName(mission.FilePath) == Map, "Unexpected live map.");
            yield return run.WaitForPlayState(mission);
            yield return AutomationWait.Until("Vanilla skirmish briefing", () => MainViewModel.Instance.Show_HUD_Briefing);
            MainViewModel.Instance.ButtonBriefingResume(null);
            yield return AutomationWait.Until("spectator simulation unpaused", () =>
                !MainViewModel.Instance.Show_HUD_Briefing && !Director.instance.Paused &&
                (GameData.Instance.lastGameState?.spectatorMode ?? 0) != 0);
            log.LogInfo($"[{DateTime.Now:HH:mm:ss.fff}] WALL_DIAGNOSE FIXTURE_ACTIVE session={mission.SessionId} slot1={target}");
            yield return run.WaitForTicks(mission, 110);
        }

        private static IEnumerable<AutomationWait> Leave(AutomationRun run)
        {
            MainViewModel.Instance.InitNewScene(Enums.SceneIDS.FrontEnd);
            yield return AutomationWait.Until("main menu after first variant", () => run.CurrentMission == null && MenuReady());
        }

        private static bool HasLord(FRONT_Multiplayer lobby, int lord) =>
            lobby.currentLobby.members.Any(m => m.SkirmishMember && !m.SkirmishHumanMember && m.GetLordType() == lord);

        private static bool MenuReady() => MainViewModel.viewModelLoaded &&
            FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu &&
            !MainViewModel.Instance.Show_IntroSequence && Director.instance != null && EditorDirector.instance != null;

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
