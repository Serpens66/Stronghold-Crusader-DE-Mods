using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using APIShared.Automation;
using APIShared.Buildings;
using BepInEx.Bootstrap;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;

namespace ConstructionCostsTest
{
    internal sealed partial class Fixture
    {
        private const int ConfiguredWellGold = 20;
        private const int CompetingWellGold = 27;
        private ConstructionCostValues defaultWell;

        private IEnumerable<AutomationStep> RegisteredBaseSteps()
        {
            yield return new AutomationStep("configure-building-costs", TimeSpan.FromSeconds(45), ConfigureRegisteredBase);
            yield return new AutomationStep("start-configured-skirmish", TimeSpan.FromSeconds(120), StartRegisteredBase);
            yield return new AutomationStep("registered-cost-display-and-payment", TimeSpan.FromSeconds(45), CheckRegisteredBase, true);
            yield return new AutomationStep("save-exit-and-reload-registered-costs", TimeSpan.FromSeconds(160), ReloadRegisteredBase);
            yield return new AutomationStep("disable-between-missions", TimeSpan.FromSeconds(160), DisableRegisteredBase);
        }

        private IEnumerable<AutomationWait> ConfigureRegisteredBase(AutomationRun run)
        {
            yield return AutomationWait.Until("ready menu before configuring BuildingCosts", MainMenuReady);
            Require(ConstructionCosts.TryGetDefault(well, out defaultWell, out string why), why);
            Require(defaultWell.Gold != ConfiguredWellGold, "Configured gold must differ from the well default.");

            var plugin = Chainloader.PluginInfos["BuildingCosts_Serp"].Instance;
            object settings = plugin.GetType().GetProperty("Settings").GetValue(plugin);
            string snapshot = "MAPPER_WELL=0,0,0,0," + ConfiguredWellGold;
            var type = settings.GetType();
            type.GetProperty("EnableMod").SetValue(settings, true);
            type.GetProperty("BuildingCosts").SetValue(settings, snapshot);
            type.GetProperty("HumanExtraBuildingCosts").SetValue(settings, string.Empty);
            Require((bool)type.GetProperty("EnableMod").GetValue(settings) &&
                (string)type.GetProperty("BuildingCosts").GetValue(settings) == snapshot,
                "BuildingCosts rejected the fixture's enabled state or complete base-cost snapshot.");
            var extrasByTarget = (Dictionary<eMappers, IReadOnlyDictionary<eGoods, int>>)
                type.GetMethod("ParseHumanExtraBuildingCosts").Invoke(settings, null);
            foreach (var row in extrasByTarget.Values)
                foreach (int amount in row.Values)
                    Require(amount == 0, "Fixture requires zero Human construction extras.");
            log($"registered-base setup defaultGold={defaultWell.Gold} configuredGold={ConfiguredWellGold}");
        }

        private IEnumerable<AutomationWait> StartRegisteredBase(AutomationRun run)
        {
            foreach (var wait in run.StartSkirmish("test AI.map", new[] { AILords.SK_RAT }, null, FixRegisteredBaseStartPositions))
                yield return wait;
            foreach (var wait in WaitForPlayableSkirmish(run)) yield return wait;
            var arrangement = MainViewModel.Instance.HUDIngameMenu.restartSkirmishMapInfo?.MPsetupData;
            Require(arrangement != null && arrangement.start_keep_location_order[0] == 0 &&
                arrangement.start_keep_location_order[1] == 1, "The fixture's two fixed start positions did not reach the match.");
        }

        private static void FixRegisteredBaseStartPositions()
        {
            var lobby = MainViewModel.Instance.FRONTMultiplayer;
            var field = typeof(FRONT_Multiplayer).GetField("MPsetupData", BindingFlags.Instance | BindingFlags.NonPublic);
            var publish = typeof(FRONT_Multiplayer).GetMethod("UpdateHostInfo", BindingFlags.Instance | BindingFlags.NonPublic);
            var setup = field?.GetValue(lobby) as EngineInterface.MultiplayerSetupData;
            var places = GameData.Instance.Keep_Locations;
            Require(setup?.start_keep_location_order?.Length >= 2 && publish != null &&
                places != null && places.GetLength(0) >= 2 && places[0, 0] >= 0 && places[1, 0] >= 0,
                "Fixed start positions are unavailable on the fixture map.");
            int[] order = setup.start_keep_location_order;
            for (int place = 0; place < order.Length; place++) order[place] = -10;
            order[0] = 0;
            order[1] = 1;
            publish.Invoke(lobby, new object[] { false });
        }

        private IEnumerable<AutomationWait> CheckRegisteredBase(AutomationRun run)
        {
            VerifyConfiguredWell(run, ConfiguredWellGold);
            Require(ConstructionCostModifiers.TryRegister(Plugin.Guid, "competing-well-base", out var contender,
                out string why, order: 100), why);
            Require(contender.TrySetCosts(new Dictionary<ConstructionCostTarget, IReadOnlyDictionary<eGoods, int>>
            {
                [ConstructionCostTarget.FromStructure(eStructs.STRUCT_WELL)] =
                    new Dictionary<eGoods, int> { [eGoods.STORED_GOLD] = CompetingWellGold }
            }, out why), why);
            try
            {
                Require(contender.TrySetEnabled(true, out why), why);
                VerifyConfiguredWell(run, CompetingWellGold);
            }
            finally
            {
                Require(contender.TrySetEnabled(false, out why), why);
            }
            foreach (var wait in CheckRegisteredWellDisplay(run, ConfiguredWellGold)) yield return wait;
            run.InSimulation(run.CurrentMission, () => {
                var players = GamePlayerManagerAPI.Instance;
                int player = players.GetLocalPlayerId();
                Require(player > 0 && !players.IsAIPlayer(player), "Paid placement requires an active Human.");
                FindKeep(player, out int homeX, out int homeY);
                players.AddPlayerGold(player, 1000);
                int before = players.GetGoodAmount(player, eGoods.STORED_GOLD);
                Require(before >= ConfiguredWellGold, "Fixture could not supply enough gold for the paid well.");
                Require(PlaceNear(player, eMappers.MAPPER_WELL, false, homeX, homeY, out int id, out uint global,
                    out int x, out int y) && global != 0 && MatchesBuilding(id, global, player),
                    "No legal paid well placement near the fixed player Keep.");
                int paid = before - players.GetGoodAmount(player, eGoods.STORED_GOLD);
                Require(paid == ConfiguredWellGold, $"Native paid placement charged {paid} gold.");
                log($"registered-base paid={paid} well={id}/{global} at={x},{y} session={run.CurrentMission.SessionId}");
                return true;
            });
        }

        private void VerifyConfiguredWell(AutomationRun run, int expectedGold)
        {
            var native = run.InSimulation(run.CurrentMission, () => {
                Require(ConstructionCosts.TryGetCurrent(well, out var current, out string why), why);
                return current;
            });
            Require(native.Gold == expectedGold && native.Wood == 0 && native.Stone == 0 &&
                native.Iron == 0 && native.Pitch == 0, $"Expected registered well cost of {expectedGold} gold.");
            Require(ConstructionCosts.TryGetDisplayCosts(well, out var display, out string reason), reason);
            Require(display.Gold == expectedGold && display.Wood == 0 && display.Stone == 0 &&
                display.Iron == 0 && display.Pitch == 0, $"Displayed well cost did not match {expectedGold} gold.");
        }

        private IEnumerable<AutomationWait> CheckRegisteredWellDisplay(AutomationRun run, int expectedGold)
        {
            VerifyConfiguredWell(run, expectedGold);
            var view = MainViewModel.Instance;
            var hud = view.HUDmain;
            var hover = typeof(HUD_Main).GetField("HoverStruct", BindingFlags.Instance | BindingFlags.NonPublic);
            var text = typeof(HUD_Main).GetField("HoverString", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var other = typeof(HUD_Main).GetField("OtherVisible", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Require(hud != null && hover != null && text != null && other != null, "Building tooltip runtime is unavailable.");
            object oldHover = hover.GetValue(hud), oldText = text.GetValue(hud), oldOther = other.GetValue(hud);
            try
            {
                for (int frame = 0; frame < 3; frame++)
                {
                    hover.SetValue(hud, (int)eStructs.STRUCT_WELL);
                    text.SetValue(hud, "Construction base-cost acceptance");
                    other.SetValue(hud, false);
                    hud.UpdateRollover();
                    yield return AutomationWait.NextFrame;
                }
                hud.UpdateRollover();
                Require(view.RolloverBuilding_TooltipVis && view.RollOverText_AmountReq1.Trim() == expectedGold.ToString() &&
                    view.RollOverText_GoodsImage1 != null, "Visible native well tooltip does not show the registered gold cost.");
                string evidence = Environment.GetEnvironmentVariable("SHCDE_CONSTRUCTION_COST_TEST_EVIDENCE");
                if (!string.IsNullOrEmpty(evidence))
                {
                    string screenshot = Path.Combine(evidence, run.CurrentMission.IsSave ? "well-reloaded.png" : "well-new.png");
                    ScreenCapture.CaptureScreenshot(screenshot);
                    yield return AutomationWait.Until("rendered well cost screenshot", () => File.Exists(screenshot));
                }
                log($"registered-base native-and-rollover gold={expectedGold} session={run.CurrentMission.SessionId}");
            }
            finally
            {
                hover.SetValue(hud, oldHover);
                text.SetValue(hud, oldText);
                other.SetValue(hud, oldOther);
                hud.UpdateRollover();
            }
        }

        private IEnumerable<AutomationWait> ReloadRegisteredBase(AutomationRun run)
        {
            long firstSession = run.CurrentMission.SessionId;
            foreach (var wait in SaveConstructionWorld(OwnedSavePath)) yield return wait;
            foreach (var wait in LeaveForMainMenu()) yield return wait;
            VerifyDefaultWell();
            foreach (var wait in run.LoadSave(OwnedSavePath)) yield return wait;
            foreach (var wait in WaitForPlayableSkirmish(run)) yield return wait;
            Require(run.CurrentMission.IsSave && run.CurrentMission.SessionId != firstSession,
                "Reload did not start a distinct saved mission.");
            foreach (var wait in CheckRegisteredWellDisplay(run, ConfiguredWellGold)) yield return wait;
        }

        private IEnumerable<AutomationWait> DisableRegisteredBase(AutomationRun run)
        {
            foreach (var wait in LeaveForMainMenu()) yield return wait;
            var plugin = Chainloader.PluginInfos["BuildingCosts_Serp"].Instance;
            object settings = plugin.GetType().GetProperty("Settings").GetValue(plugin);
            var enabled = settings.GetType().GetProperty("EnableMod");
            enabled.SetValue(settings, false);
            Require(!(bool)enabled.GetValue(settings), "BuildingCosts rejected deactivation between the missions.");
            VerifyDefaultWell();
            foreach (var wait in StartRegisteredBase(run)) yield return wait;
            run.InSimulation(run.CurrentMission, () => { VerifyDefaultWell(); return true; });
            Require(ConstructionCosts.TryGetDisplayCosts(well, out var display, out string reason), reason);
            Require(display.Equals(defaultWell), "Disabled mod left a stale cost in the native display path.");
            log($"registered-base disabled restored defaultGold={defaultWell.Gold} session={run.CurrentMission.SessionId}");
        }

        private void VerifyDefaultWell()
        {
            Require(ConstructionCosts.TryGetCurrent(well, out var native, out string why), why);
            Require(native.Equals(defaultWell), $"The old registered cost persisted. Expected default gold {defaultWell.Gold}, saw {native.Gold}.");
        }
    }
}
