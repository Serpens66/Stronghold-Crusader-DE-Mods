using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Costs;
using APIShared.Goods;
using APIShared.Automation;
using APIShared.Modifiers;
using APIShared.Recruitment;
using APIShared.Units;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private const eChimps Slinger = eChimps.CHIMP_TYPE_ARAB_SLINGER;
        private static UnitVariantRegistration priceVariant;
        private static VariantOrder priceOrder;
        private static PurchaseGood cloth;
        private static CustomGoodsClient stock;
        private static CustomGoodId fabric;

        private static void RegisterPrices(UnitIdentityClient identities)
        {
            stock = new CustomGoodsInventory().ForOwner(Guid);
            Require(stock.TryRegister("cloth", 100, out fabric, out string whyGoods), whyGoods);
            cloth = PurchaseCosts.Find(PurchaseCosts.KeyOf(fabric));
            Require(cloth != null && AiProcurement.TryOffer(fabric, _ => 5), "Cloth or offer unavailable.");
            Require(GameplayEffects.TryEnable(EffectCatalog.RecruitmentGoods, out whyGoods), whyGoods);
            Require(identities.TryRegisterVariant("paid", (int)Slinger, out priceVariant, out string why), why);
            Require(priceVariant.TrySetValues(new UnitVariantValues { RecruitGold = 20 }, out why), why);
            Require(UnitCatalog.TryFind(Guid, "paid", out var entry), "Missing registered Slinger.");
            priceOrder = entry.Order;
        }

        // Configure the real production view model in the isolated local lobby.
        private static void ConfigurePrices()
        {
            Require(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("UnitCosts_Serp", out var plugin),
                "Include UnitCosts in the prices layout.");
            var settings = plugin.Instance.GetType().GetProperty("Settings").GetValue(plugin.Instance);
            var type = settings.GetType();
            type.GetProperty("EnableMod").SetValue(settings, true);
            type.GetProperty("UnitCosts").SetValue(settings, Slinger + "=16,0;" + eChimps.CHIMP_TYPE_ARCHER + "=14,1");
            string key = Uri.EscapeDataString(cloth.Key);
            type.GetProperty("PlayerCosts").SetValue(settings, "H," + Slinger + "," + key + ",2;H," +
                Uri.EscapeDataString(priceOrder.Key) + "," + key + ",8;A," + Uri.EscapeDataString(priceOrder.Key) + "," + key + ",6;A," + Slinger + ",STORED_GOLD,20");
            string tail = string.Concat(System.Linq.Enumerable.Repeat(",0", 21));
            const string field = "HumanExtraUnitCosts";
            string legacy = Slinger + "=-4" + tail + ";" + priceOrder.Key + "=4" + tail +
                ";" + eChimps.CHIMP_TYPE_ARCHER + "=6" + tail + ";uv.absent.sample=9" + tail;
            var input = new Dictionary<string, byte[]> { [field] = MessagePack.MessagePackSerializer.Serialize(legacy) };
            Dictionary<string, byte[]> ConvertSnapshot(Dictionary<string, byte[]> source) =>
                (Dictionary<string, byte[]>)type.GetMethod("System_MigrateStoredSnapshot").Invoke(settings, new object[] { source });
            var once = ConvertSnapshot(input);
            var twice = ConvertSnapshot(once);
            var changes = type.GetProperty(field);
            changes.SetValue(settings, legacy);
            string migrated = (string)changes.GetValue(settings);
            Require(MessagePack.MessagePackSerializer.Deserialize<string>(input[field]) == legacy &&
                MessagePack.MessagePackSerializer.Deserialize<string>(once[field]) == migrated &&
                MessagePack.MessagePackSerializer.Deserialize<string>(twice[field]) == migrated &&
                migrated.Contains("H,uv.absent.sample,STORED_GOLD,9"), "Snapshot migration changed the source or lost an absent variant.");
            Require(migrated.StartsWith("v2|") && migrated.Contains("H," + Slinger + ",STORED_GOLD,-4"),
                "Old unit discount was not migrated.");
            var targets = (System.Collections.IList)type.GetProperty("ExtraCostEntries").GetValue(settings);
            int selected = -1;
            for (int i = 0; i < targets.Count; i++)
                if ((string)targets[i].GetType().GetProperty("Key").GetValue(targets[i]) == Slinger.ToString()) selected = i;
            Require(selected >= 0, "Missing price target.");
            type.GetProperty("ProfileIndex").SetValue(settings, selected);
            foreach (object cell in (System.Collections.IEnumerable)type.GetProperty("ProfileCells").GetValue(settings))
                if ((string)cell.GetType().GetProperty("AI").GetValue(cell) == "20")
                    cell.GetType().GetProperty("AIChange").SetValue(cell, "-1");
            Require(((string)changes.GetValue(settings)).Contains("A," + Slinger.ToString() + ",STORED_GOLD,-1"),
                "AI adjustment was not saved through the price editor.");
        }

        private static void CheckQuotes(int player, int normal, int variant)
        {
            int a = RecruitmentGold.Quote(player, Slinger);
            int b = RecruitmentGold.Quote(player, Slinger, priceOrder);
            Require(a == normal && b == variant, $"Slinger prices {a}/{b}, expected {normal}/{variant}.");
        }

        private static void SavePrices(EffectHandle handle, int player)
        {
            CheckQuotes(player, 12, 24);
            int ai = player == 1 ? 2 : 1;
            Require(GamePlayerManagerAPI.Instance.IsAIPlayer(ai), "Missing AI payer.");
            CheckQuotes(ai, 19, 20);
            var target = new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.UnitVariant(Guid, "paid"), owner: player);
            Require(handle.TryApply("cloth", EffectCatalog.RecruitmentGoods, target, 0.5m), "Missing cloth discount.");
            Require(handle.TryApply("ai-cloth", EffectCatalog.RecruitmentGoods,
                new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.UnitVariant(Guid, "paid"), owner: ai),
                0.5m), "Missing AI cloth discount.");
            Require(handle.TryApply("premium", EffectCatalog.RecruitmentGold, target, 1.5m), "Missing premium.");
            CheckQuotes(player, 12, 36);
            CheckQuotes(ai, 19, 20);
        }

        // Seed the managed PlayState for a single GUI pass. No system input or native menu changes.
        private static void CheckHud(int price, ManualLogSource log, AutomationRun run = null)
        {
            var view = MainViewModel.Instance;
            var state = GameData.Instance.lastGameState;
            int mode = state.app_mode, sub = state.app_sub_mode, gold = state.resources[(int)eGoods.STORED_GOLD];
            var available = state.merc_troop_types_available[2];
            var peasants = state.peasants_available_for_troops;
            int oldAmount = view.lastTroopsAmountToMake, oldMax = view.lastTroopsAmountToMakeMax,
                oldFive = view.lastTroopsAmountToMakex5;
            var anchor = view.HUDBuildingPanel.RefArabTroopCostsText;
            var hidden = new System.Collections.Generic.Stack<(Noesis.FrameworkElement Element, Noesis.Visibility Previous)>();
            var hover = view.lastTroopBuildOver;
            var chimp = view.lastTroopBuildChimp;
            try
            {
                state.app_mode = 16;
                state.app_sub_mode = 44;
                state.merc_troop_types_available[2] = 1;
                state.peasants_available_for_troops = 10;
                // On the last pass cloth alone caps the order at three despite ample gold.
                bool limitedByCloth = cloth != null && cloth.Available(saved.Owner) == 6;
                state.resources[(int)eGoods.STORED_GOLD] = price * (limitedByCloth ? 8 : 3);
                // This fixture has no selected mercenary post. Expose only its actual
                // XAML ancestor chain for the GUI pass, restoring all changed values.
                for (Noesis.FrameworkElement element = anchor; element != null; element = element.Parent as Noesis.FrameworkElement)
                    if (element.Visibility != Noesis.Visibility.Visible)
                    {
                        hidden.Push((element, element.Visibility));
                        element.Visibility = Noesis.Visibility.Visible;
                    }
                anchor.UpdateLayout();
                view.ButtonEnterCreateTroop("ArabSlinger");
                FatControler.instance.NoesisGUIUpdateChecksInGame();
                var button = view.HUDBuildingPanel.RefRecruitArabSlingerButton;
                if (cloth != null)
                {
                    string text = string.Empty;
                    foreach (var inline in anchor.Inlines)
                        if (inline is Noesis.Run part) text += part.Text;
                    log.LogInfo($"Recruitment anchor={APIShared.Presentation.TooltipAnchor.GetAnchor(anchor)} loaded={anchor.IsLoaded} visible={anchor.IsVisible} text={text}");
                    Require(text.Contains("cloth"), "Mod good missing in ArabTroopCostsText.");
                }
                log.LogInfo($"Slinger HUD={view.TroopCostText} max={view.lastTroopsAmountToMakeMax} enabled={button.IsEnabled}");
                Require(view.TroopCostText.Trim() == price.ToString() && view.lastTroopsAmountToMakeMax == 3 && button.IsEnabled,
                    "HUD price, Ctrl maximum or button mismatch.");
                state.resources[(int)eGoods.STORED_GOLD] = price - 1;
                FatControler.instance.NoesisGUIUpdateChecksInGame();
                Require(!button.IsEnabled, "Underfunded button enabled.");
                if (limitedByCloth && run != null)
                {
                    GoodsReservation hold = null;
                    Require(run.InSimulation(run.CurrentMission, () => stock.Reserve(stock.LastAcceptedSequence + 1,
                        new[] { new GoodsChange(fabric, saved.Owner, -6) }, out hold) == GoodsTransactionStatus.Reserved),
                        "Could not hold the remaining cloth.");
                    try
                    {
                        state.resources[(int)eGoods.STORED_GOLD] = price * 8;
                        FatControler.instance.NoesisGUIUpdateChecksInGame();
                        Require(!button.IsEnabled && view.lastTroopsAmountToMakeMax == 0,
                            "Button or maximum ignored unavailable cloth.");
                    }
                    finally { run.InSimulation(run.CurrentMission, () => hold.Release()); }
                }
            }
            finally
            {
                while (hidden.Count != 0)
                {
                    var previous = hidden.Pop();
                    previous.Element.Visibility = previous.Previous;
                }
                state.app_mode = mode; state.app_sub_mode = sub; state.resources[(int)eGoods.STORED_GOLD] = gold;
                state.merc_troop_types_available[2] = available; state.peasants_available_for_troops = peasants;
                view.lastTroopsAmountToMake = oldAmount;
                view.lastTroopsAmountToMakeMax = oldMax;
                view.lastTroopsAmountToMakex5 = oldFive;
                view.lastTroopBuildOver = hover; view.lastTroopBuildChimp = chimp;
            }
        }

        private static unsafe bool PurchaseVariant(ManualLogSource log)
        {
            int player = saved.Owner;
            var players = GamePlayerManagerAPI.Instance;
            CheckQuotes(player, 12, 36);
            Require(stock.Apply(stock.LastAcceptedSequence + 1, new[] { new GoodsChange(fabric, player, 12) }) ==
                GoodsTransactionStatus.Applied, "Cloth deposit failed.");
            var material = PurchaseCosts.RecruitmentGoods(player, Slinger, priceOrder);
            Require(material.Get(cloth.Key) == 4 && material.Maximum() == 3, "Variant cloth factor lost across save.");
            Require(RecruitmentGold.Quote(player, eChimps.CHIMP_TYPE_ARCHER) == 20,
                "European base price or human surcharge lost.");
            CheckPrice(eChimps.CHIMP_TYPE_ARCHER, 20, log);
            Require(VariantOrders.TryQuote(priceOrder, player, out var legacy) &&
                legacy.ExtraCosts[eGoods.STORED_GOLD] == 4, "Legacy extra lost.");
            return VariantOrders.TryPurchaseRecruitment(priceOrder, player, quote =>
            {
                Require(!quote.ExtraCosts.ContainsKey(eGoods.STORED_GOLD), "Gold quoted twice.");
                CheckPrice(Slinger, 36, log);
                Require(players.TryGetPlayerResourcesById(player, out var r) && r != null, "Missing payer.");
                var buy = Marshal.GetDelegateForFunctionPointer<RecruitGold>(image + 0x1819D0);
                int id = buy(image + 0x67E8400, (int)Slinger, (int)r->r_KeepId, player, 0);
                Require(id > 0 && players.GetPlayerGold(player) == 0, "Variant debit failed.");
                Require(cloth.Available(player) == 8, "Variant cloth debit failed.");
                Require(GameUnitManagerAPI.Instance.TryGetUnitById(id, out var unit) && unit != null, "Lost recruit.");
                Require(priceVariant.TryMark(id, unit->r_GlobalId, out var why), why);
                return true;
            });
        }

        private static unsafe bool HasAiMarket(int ai) =>
            GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(ai, out var r) && r != null && r->r_TradePostId != 0;

        private static unsafe bool RecruitAiVariant(int ai, ManualLogSource log)
        {
            var players = GamePlayerManagerAPI.Instance;
            Require(AiProcurement.Enabled && HasAiMarket(ai), "Need BugfixesAndQoL procurement and a market.");
            Require(PurchaseCosts.RecruitmentGoods(ai, Slinger, priceOrder).Get(cloth.Key) == 3 &&
                PurchaseCosts.RecruitmentGoods(ai, Slinger).Get(cloth.Key) == 0 &&
                cloth.Available(ai) == 0 && RecruitmentGold.Quote(ai, Slinger, priceOrder) == 20,
                "Invalid AI quote before purchase");
            return VariantOrders.TryPurchaseRecruitment(priceOrder, ai, quote =>
            {
                Require(players.TryGetPlayerResourcesById(ai, out var r) && r != null, "Missing AI payer.");
                int keep = (int)r->r_KeepId;
                var buy = Marshal.GetDelegateForFunctionPointer<RecruitGold>(image + 0x1819D0);
                Require(players.SetPlayerGold(ai, 35), "AI funds");
                buy(image + 0x67E8400, (int)Slinger, keep, ai, 1);
                Require(players.GetPlayerGold(ai) == 35 && cloth.Available(ai) == 0, "AI dry run traded.");
                int id = buy(image + 0x67E8400, (int)Slinger, keep, ai, 0);
                log.LogInfo($"AI_SUPPLY variant recruit={id} gold={players.GetPlayerGold(ai)} cloth={cloth.Available(ai)}");
                Require(id > 0 && players.GetPlayerGold(ai) == 0 && cloth.Available(ai) == 0,
                    "Expected 20 gold plus 3 cloth at 5 gold.");
                Require(GameUnitManagerAPI.Instance.TryGetUnitById(id, out var u) && u != null, "Missing AI recruit");
                Require(priceVariant.TryMark(id, u->r_GlobalId, out var why), why);
                return true;
            });
        }

        private static IEnumerable<AutomationWait> Prices(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            // Let the first month's grants finish before checking exact balances.
            // Values removes its own training factors but leaves the variant premium intact.
            foreach (var wait in Values(run, log)) yield return wait;
            yield return AutomationWait.Until("available variant peasant", () => run.InSimulation(mission, CanRecruit));
            Require(run.InSimulation(mission, () => PurchaseVariant(log)), "Variant purchase rejected.");
            foreach (var wait in Buy(run, log)) yield return wait;
            CheckQuotes(saved.Owner, 12, 36);
            Require(cloth.Available(saved.Owner) == 6, "Queued cloth debit failed.");
            log.LogInfo("Purchase goods: 12 - 4 variant - 2 original = 6 cloth.");
            CheckHud(12, log, run);
            int ai = saved.Owner == 1 ? 2 : 1;
            if (!run.InSimulation(mission, () => HasAiMarket(ai)))
            {
                var door = run.InSimulation(mission, () => GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(ai));
                int id = 0;
                for (int dy = 8; dy <= 30 && id == 0; dy += 4)
                for (int dx = -24; dx <= 24 && id == 0; dx += 4)
                    if (!run.TrySpawnBuilding(mission, ai, door.X + dx, door.Y + dy, eMappers.MAPPER_TRADEPOST, 0,
                            out id, out _)) id = 0;
                Require(id > 0, "AI market placement");
                yield return run.WaitForTicks(mission, 8);
            }
            yield return AutomationWait.Until("AI peasant", () => run.InSimulation(mission, () => CanRecruitFor(ai)));
            Require(run.InSimulation(mission, () => RecruitAiVariant(ai, log)), "AI recruitment rejected.");
        }
    }
}
