using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Buildings;
using APIShared.Costs;
using APIShared.Goods;
using APIShared.Economy;
using APIShared.Modifiers;
using APIShared.Recruitment;
using APIShared.Simulation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static class PurchaseProbe
    {
        private const int Payer = 1;
        private const eChimps Unit = eChimps.CHIMP_TYPE_ARAB_SLINGER;
        private static readonly EffectKey Training = new EffectKey(FrameworkPlugin.Guid, "test-purchases");
        private static readonly CustomGoodsClient Stock = new CustomGoodsInventory().ForOwner(FrameworkPlugin.Guid);
        private static CustomGoodId item;
        private static PurchaseGood cloth, wax;
        private static NativeStockpileGood pads;
        private static bool host;
        private static volatile string failure;
        private static volatile int stage;
        private static int completedAt, previousGold, previousIncoming, stableTicks;
        private static unsafe int Incoming()
        {
            Runner.Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(Payer, out var r) && r != null,
                "Missing payer resources.");
            return unchecked((int)r->r_incomingGold);
        }
        private static int SlingerCount()
        {
            var ids = new List<int>();
            GameUnitManagerAPI.Instance.GetAllUnits(ids, unitType: Unit);
            return ids.Count;
        }
        private static int beforeUnits, wellX, wellY, purchaseTick;

        internal static void Install(bool isHost)
        {
            host = isHost;
            Runner.Register("Purchases.Configure", Configure);
            Runner.Register("Purchases.Check", Check);
            SHCDESE.API.LowLevel.CrusaderLibrary.Instance.LibraryLoaded += _ =>
            {
                if (!ApiShared.ForMod(FrameworkPlugin.Guid).NativeStorage.TryRegisterStockpileGood("wax",
                    new NativeStockpileGoodOptions { StackSize = 4, Look = NativeStockpileLook.EmptyPad }, out pads, out string why) ||
                    (wax = PurchaseCosts.Find(PurchaseCosts.KeyOf(new CustomGoodId(FrameworkPlugin.Guid, "wax")))) == null ||
                    !Stock.TryRegister("cloth", 100, out item, out why) ||
                    (cloth = PurchaseCosts.Find(PurchaseCosts.KeyOf(item))) == null ||
                    !GameplayEffects.TryEnable(EffectCatalog.RecruitmentGold, out why) ||
                    !GameplayEffects.TryEnable(EffectCatalog.ConstructionCost, out why) ||
                    !GameEffects.Catalog.TryRegisterEffect(Training) ||
                    !SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "test-purchases", Tick, out why))
                    failure = why ?? "Failed to activate purchase test";
            };
        }

        private static IEnumerable<Wait> Configure(Step step)
        {
            Runner.Require(failure == null && cloth != null, failure ?? "No cloth");
            string key = Uri.EscapeDataString(cloth.Key);
            void Set(string mod, string target, int gold, int amount)
            {
                var plugin = BepInEx.Bootstrap.Chainloader.PluginInfos[mod + "_Serp"].Instance;
                object settings = plugin.GetType().GetProperty("Settings").GetValue(plugin);
                var type = settings.GetType();
                type.GetProperty("EnableMod").SetValue(settings, true);
                bool unit = mod == "UnitCosts";
                string legacy = unit ? target + "=-4" + string.Concat(System.Linq.Enumerable.Repeat(",0", 21))
                    : target + "=STORED_GOLD:2";
                var changes = type.GetProperty("HumanExtra" + mod);
                changes.SetValue(settings, legacy);
                Runner.Require(((string)changes.GetValue(settings)).StartsWith("v2|H," + target + ",STORED_GOLD,"),
                    "Legacy cost migration failed for " + mod);
                type.GetProperty("PlayerCosts").SetValue(settings,
                    $"H,{target},STORED_GOLD,{gold};H,{target},{key},{amount};H,{target},{Uri.EscapeDataString(wax.Key)},3");
            }
            Set("BuildingCosts", "MAPPER_WELL", 10, 6);
            Set("UnitCosts", Unit.ToString(), 20, 2);
            yield break;
        }

        // Both peers perform the same paid placement on the same simulation tick.
        // Only the host sends the ordinary troop command through the game queue.
        private static void Tick(int tick)
        {
            if (failure != null || stage == 3 || FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer != true) return;
            try
            {
                // MP grants starting gold over many ticks. Establish a quiet wallet
                // before sending the queued order and keep the exact debit assertion.
                if (stage == 0)
                {
                    int current = GamePlayerManagerAPI.Instance.GetPlayerGold(Payer);
                    stableTicks = current == previousGold && Incoming() == 0 ? stableTicks + 1 : 0;
                    previousGold = current;
                    if (tick < 1600 || stableTicks < 40)
                    {
                        if (tick % 800 == 0) AcceptLog.Info($"PURCHASE waiting tick={tick} wallet={current} incoming={Incoming()}");
                        return;
                    }
                    beforeUnits = SlingerCount();
                    var effects = GameEffects.Current.For(Training);
                    Runner.Require(effects.TryApply("discount", EffectCatalog.RecruitmentGold,
                        new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.Unit(Unit), owner: Payer), 0.5m) &&
                        effects.TryApply("cloth", EffectCatalog.ConstructionCost,
                        new EffectTarget(domain: EffectDomain.Building, owner: Payer).WithContext(
                            new EffectContext(EffectAxis.Material, cloth.Effect)), 0.5m), "Price effects");
                    Runner.Require(Stock.Apply(1, new[] { new GoodsChange(item, Payer, 5) }) == GoodsTransactionStatus.Applied,
                        "Cloth funding");
                    // Starting materials can occupy every pad in this MP preset.
                    foreach (var material in new[] { eGoods.STORED_WOOD_PLANKS, eGoods.STORED_STONE_BLOCKS, eGoods.STORED_PITCH_RAW })
                    {
                        var inventory = GamePlayerManagerAPI.Instance;
                        int amount = inventory.GetGoodAmount(Payer, material);
                        if (amount > 0) inventory.RemoveGood(Payer, material, amount);
                    }
                    Runner.Require(pads.TryGetLastSequence(out long seq, out string reason) &&
                        pads.TryExchangePlayer(Payer, seq + 1, 6, 0, out var status, out reason) && status == GoodsTransactionStatus.Applied,
                        "Two-pad payment setup: " + reason);
                    var players = GamePlayerManagerAPI.Instance;
                    players.AddPlayerGold(Payer, 1000);
                    var pos = players.GetPlayerKeepDoorPosition(Payer);
                    var price = PurchaseCosts.Construction(Payer, ConstructionCostTarget.FromStructure(eStructs.STRUCT_WELL));
                    Runner.Require(price.Get(cloth.Key) == 3 && price.Get(nameof(eGoods.STORED_GOLD)) == 12 &&
                        RecruitmentGold.Quote(Payer, Unit) == 8 && PurchaseCosts.RecruitmentGoods(Payer, Unit).Get(cloth.Key) == 2,
                        "Profile or modifier mismatch");
                    int before = players.GetPlayerGold(Payer);
                    const eMappers mapper = eMappers.MAPPER_WELL;
                    for (int dy = 8; dy <= 32 && cloth.Available(Payer) == 5; dy += 4)
                    for (int dx = -24; dx <= 24 && cloth.Available(Payer) == 5; dx += 4)
                    {
                        if (!GameTileManagerAPI.Instance.IsTileInsideMapBounds(pos.X + dx, pos.Y + dy)) continue;
                        wellX = pos.X + dx;
                        wellY = pos.Y + dy;
                        GameBuildingManagerAPI.Instance.CreatePrefab(Payer, wellX, wellY, mapper,
                            BuildingScales.GetScale(mapper), WorldActions.AutomaticSpriteVariation, false);
                    }
                    Runner.Require(wax.Available(Payer) == 3 && cloth.Available(Payer) == 2 && before - players.GetPlayerGold(Payer) == 12, "Well payment");
                    AcceptLog.Info($"PURCHASE well=12 cloth=3 wax=3 balance=2 tick={tick}");
                    previousGold = players.GetPlayerGold(Payer);
                    purchaseTick = tick;
                    stage = 1;
                }
                if (stage == 1 && cloth.Available(Payer) == 0)
                {
                    int delta = previousGold - GamePlayerManagerAPI.Instance.GetPlayerGold(Payer);
                    int transfer = previousIncoming - Incoming();
                    AcceptLog.Info($"PURCHASE walletDelta={delta} pendingDelta={transfer}");
                    int paid = delta + transfer;
                    Runner.Require(wax.Available(Payer) == 0 && paid == 8, "Unexpected synchronized Slinger gold delta " + paid);
                    completedAt = tick;
                    stage = 2;
                    AcceptLog.Info($"PURCHASE slinger=8 cloth=2 wax=3 balance=0 tick={tick}");
                }
                if (stage == 1)
                {
                    if (tick >= purchaseTick + 600)
                    {
                        var price = PurchaseCosts.RecruitmentGoods(Payer, Unit);
                        pads.TryGetLastSequence(out long last, out string why);
                        throw new StepFailure($"Missing synchronized debit after 600 ticks. max={price.Maximum()} " +
                            $"wax={wax.Available(Payer)}/{price.Get(wax.Key)} cloth={cloth.Available(Payer)}/{price.Get(cloth.Key)} " +
                            $"sequence={last} slingers={SlingerCount() - beforeUnits} {why}");
                    }
                    previousGold = GamePlayerManagerAPI.Instance.GetPlayerGold(Payer);
                    previousIncoming = Incoming();
                }
                // A pending recruit remains a peasant until the transition.
                if (stage == 2 && tick >= completedAt + 420 && SlingerCount() == beforeUnits + 1)
                {
                    stage = 3;
                }
            }
            catch (Exception ex) { failure = ex.ToString(); }
        }

        private static IEnumerable<Wait> Check(Step step)
        {
            yield return new Until("well purchase", () => stage >= 1 || failure != null);
            Runner.Require(failure == null, failure);
            if (host)
            {
                var quote = PurchaseCosts.RecruitmentGoods(Payer, Unit);
                Runner.Require(quote.Maximum() == 1, "The host must be able to afford exactly one Slinger.");
                EngineInterface.GameAction(Enums.GameActionCommand.MakeTroop, 1, (int)Unit, 0);
                AcceptLog.Info("PURCHASE queued slinger");
            }
            yield return new Until("synchronized recruitment", () => stage == 3 || failure != null);
            Runner.Require(failure == null, failure);
            // DeleteBuilding queues an order. Only the owner submits it on Unity.
            if (host) EngineInterface.DeleteBuilding(wellX + 1, wellY + 1, Payer, true, 1);
            yield return new Until("synchronized well refund", () =>
            {
                lock (PairedResyncSteps.EngineGateForTest())
                {
                    if (cloth.Available(Payer) == 0 && wax.Available(Payer) == 0) return false;
                    Runner.Require(wax.Available(Payer) == 1 && cloth.Available(Payer) == 1,
                        $"Refund mismatch wax={wax.Available(Payer)} cloth={cloth.Available(Payer)}");
                    AcceptLog.Info("PURCHASE refund cloth=1 wax=1");
                    return true;
                }
            });
        }
    }
}
