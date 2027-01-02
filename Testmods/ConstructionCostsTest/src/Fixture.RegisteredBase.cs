using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using APIShared.Automation;
using APIShared.Costs;
using APIShared.Goods;
using APIShared.Buildings;
using APIShared.Buildings.Variants;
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
        private BuildingVariant variantWell;
        private PurchaseGood cloth;
        private CustomGoodId clothId;
        private CustomGoodsClient stock;

        private IEnumerable<AutomationStep> RegisteredBaseSteps()
        {
            yield return new AutomationStep("configure-building-costs", TimeSpan.FromSeconds(45), ConfigureRegisteredBase);
            yield return new AutomationStep("start-configured-skirmish", TimeSpan.FromSeconds(120), StartRegisteredBase);
            yield return new AutomationStep("registered-cost-display-and-payment", TimeSpan.FromSeconds(45), CheckRegisteredBase, true);
            yield return new AutomationStep("save-exit-and-reload-registered-costs", TimeSpan.FromSeconds(160), ReloadRegisteredBase);
            yield return new AutomationStep("refund-reloaded-profile", TimeSpan.FromSeconds(45), RefundProfile, true);
            yield return new AutomationStep("ai-tower-purchases", TimeSpan.FromSeconds(60), AiTowers, true);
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
            Require(BuildingVariants.TryRegister(new BuildingVariantRegistration(Plugin.Guid, "test-well", eStructs.STRUCT_WELL),
                out variantWell, out why), why);
            stock = new CustomGoodsInventory().ForOwner(Plugin.Guid);
            Require(stock.TryRegister("cloth", 100, out clothId, out why), why);
            cloth = PurchaseCosts.Find(PurchaseCosts.KeyOf(clothId));
            Require(cloth != null && AiProcurement.TryOffer(clothId, _ => 4), "Missing cloth or offer.");
            type.GetProperty("PlayerCosts").SetValue(settings, "H,MAPPER_WELL,STORED_GOLD,10;A,MAPPER_WELL,STORED_GOLD,33;H,MAPPER_WELL," +
                Uri.EscapeDataString(cloth.Key) + ",3;H," + variantWell.Order.Key + ",STORED_GOLD,7;H," +
                variantWell.Order.Key + "," + Uri.EscapeDataString(cloth.Key) + ",1" +
                ";A,MAPPER_MANGONEL,STORED_GOLD,17;A,MAPPER_MANGONEL," + Uri.EscapeDataString(cloth.Key) + ",2" +
                ";A,MAPPER_BALLISTA,STORED_GOLD,63;A,MAPPER_BALLISTA,STORED_FLOUR,3;A,MAPPER_BALLISTA," + Uri.EscapeDataString(cloth.Key) + ",2");
            var changes = type.GetProperty("HumanExtraBuildingCosts");
            changes.SetValue(settings, "MAPPER_WELL=STORED_GOLD:2");
            string migrated = (string)changes.GetValue(settings);
            Require(migrated == "v2|H,MAPPER_WELL,STORED_GOLD,2", "Legacy building charge not migrated.");
            var targets = (System.Collections.IList)type.GetProperty("HumanCostEntries").GetValue(settings);
            int selected = -1;
            for (int i = 0; i < targets.Count; i++)
                if ((string)targets[i].GetType().GetProperty("Key").GetValue(targets[i]) == "MAPPER_WELL") selected = i;
            Require(selected >= 0, "Missing price target.");
            type.GetProperty("ProfileIndex").SetValue(settings, selected);
            foreach (object cell in (System.Collections.IEnumerable)type.GetProperty("ProfileCells").GetValue(settings))
                if ((string)cell.GetType().GetProperty("AI").GetValue(cell) == "33")
                    cell.GetType().GetProperty("AIChange").SetValue(cell, "-2");
            Require(((string)changes.GetValue(settings)).Contains("A," + "MAPPER_WELL" + ",STORED_GOLD,-2"),
                "AI adjustment was not saved through the price editor.");
            Require((bool)type.GetProperty("EnableMod").GetValue(settings) &&
                (string)type.GetProperty("BuildingCosts").GetValue(settings) == snapshot,
                "BuildingCosts rejected the fixture's enabled state or complete base-cost snapshot.");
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
                Require(PurchaseCosts.Construction(player, well).Get(nameof(eGoods.STORED_GOLD)) == 12,
                    "Human quote mismatch.");
                Require(stock.Apply(1, new[] { new GoodsChange(clothId, player, 3) }) == GoodsTransactionStatus.Applied,
                    "Could not fund cloth.");
                players.AddPlayerGold(player, 1000);
                int before = players.GetGoodAmount(player, eGoods.STORED_GOLD);
                Require(before >= ConfiguredWellGold, "Fixture could not supply enough gold for the paid well.");
                Require(PlaceNear(player, eMappers.MAPPER_WELL, false, homeX, homeY, out int id, out uint global,
                    out int x, out int y) && global != 0 && MatchesBuilding(id, global, player),
                    "No legal paid well placement near the fixed player Keep.");
                int paid = before - players.GetGoodAmount(player, eGoods.STORED_GOLD);
                Require(cloth.Available(player) == 0, "Paid construction did not consume cloth exactly once.");
                Require(paid == 12, $"Native paid placement charged {paid} gold.");
                owner = player; wellId = id; wellGlobal = global; wellX = x; wellY = y;
                int after = players.GetGoodAmount(player, eGoods.STORED_GOLD);
                Require(!PlaceNear(player, eMappers.MAPPER_WELL, false, homeX, homeY, out _, out _, out _, out _) &&
                    players.GetGoodAmount(player, eGoods.STORED_GOLD) == after, "Missing cloth did not prevent the second purchase.");
                for (int slot = 1; slot <= GamePlayerManagerAPI.MAX_PLAYERS; slot++)
                    if (players.IsAIPlayer(slot) && TryFindKeep(slot, out _, out _)) { ai = slot; break; }
                Require(ai > 0, "AI keep unavailable.");
                FindKeep(ai, out int ax, out int ay);
                players.AddPlayerGold(ai, 1000);
                int aiBefore = players.GetGoodAmount(ai, eGoods.STORED_GOLD);
                Require(PlaceNear(ai, eMappers.MAPPER_WELL, false, ax, ay, out _, out _, out _, out _) &&
                    aiBefore - players.GetGoodAmount(ai, eGoods.STORED_GOLD) == 31, "AI price did not apply.");
                Require(stock.Apply(stock.LastAcceptedSequence + 1, new[] { new GoodsChange(clothId, player, 1) }) ==
                    GoodsTransactionStatus.Applied, "Missing variant cloth.");
                Require(APIShared.VariantOrders.TryPurchase(variantWell.Order, player, quote =>
                {
                    Require(quote.ExtraCosts.Count == 0, "Variant extras were unexpectedly quoted.");
                    int wallet = players.GetPlayerGold(player);
                    Require(PlaceNear(player, eMappers.MAPPER_WELL, false, homeX, homeY, out int slot, out uint generation,
                        out _, out _), "No legal variant location.");
                    Require(wallet - players.GetPlayerGold(player) == 7 && cloth.Available(player) == 0,
                        "Variant used the original building profile.");
                    var result = BuildingVariants.TryMark(variantWell, slot, generation);
                    Require(result.IsMarked, "Variant marking failed: " + result.Status);
                    return true;
                }), "Variant order refused.");
                log($"registered-base variant=7/1 AI=31 cloth=3 refused=1 paid={paid} well={id}/{global} at={x},{y} session={run.CurrentMission.SessionId}");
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
            Require(display.Gold == (expectedGold == ConfiguredWellGold || expectedGold == CompetingWellGold ? 12 : expectedGold) && display.Wood == 0 && display.Stone == 0 &&
                display.Iron == 0 && display.Pitch == 0, $"Displayed well cost did not match {expectedGold} gold.");
        }

        private IEnumerable<AutomationWait> CheckRegisteredWellDisplay(AutomationRun run, int expectedGold)
        {
            VerifyConfiguredWell(run, expectedGold);
            if (expectedGold == ConfiguredWellGold) expectedGold = 12;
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
                var anchors = (System.Collections.IEnumerable)typeof(APIShared.Presentation.TooltipAnchor)
                    .GetField("live", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                string rendered = string.Empty;
                foreach (var host in anchors)
                {
                    var anchor = (Noesis.TextBlock)host.GetType().GetField("Anchor",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(host);
                    if (!anchor.IsVisible || APIShared.Presentation.TooltipAnchor.GetAnchor(anchor) != "BuildingDetailed") continue;
                    foreach (var part in anchor.Inlines)
                        if (part is Noesis.Run piece) rendered += piece.Text;
                }
                log($"registered-base visible materials={rendered}");
                Require(rendered.Contains("3 cloth"), "Mod good missing in the detailed well cost line.");
                string evidence = Environment.GetEnvironmentVariable("SHCDE_CONSTRUCTION_COST_TEST_EVIDENCE");
                if (!string.IsNullOrEmpty(evidence))
                {
                    string screenshot = Path.Combine(evidence, run.CurrentMission.IsSave ? "well-reloaded.png" : "well-new.png");
                    ScreenCapture.CaptureScreenshot(screenshot);
                    yield return AutomationWait.Until("rendered well cost screenshot", () => File.Exists(screenshot));
                }
                log($"registered-base personal rollover gold={expectedGold} session={run.CurrentMission.SessionId}");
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

        private IEnumerable<AutomationWait> RefundProfile(AutomationRun run)
        {
            paidWellExtra = 0;
            foreach (var wait in Refund(run)) yield return wait;
            Require(run.InSimulation(run.CurrentMission, () => cloth.Available(owner) == 3 * RefundPercent(well) / 100),
                "Restored receipt refunded the wrong amount of cloth.");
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
