using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Economy;
using APIShared.Buildings;
using APIShared.Costs;
using APIShared.Modifiers;
using CrusaderDE;
using APIShared.Goods;
using APIShared.Multiplayer;
using APIShared.Networking;
using APIShared.Simulation;
using MessagePack;
using MessagePack.Formatters;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static class PairedPooledWorkshopSteps
    {
        private const int Owner = 1, StableTicks = 100, IngredientCost = 2, SpareIron = 1;
        private const int InitialIron = IngredientCost + SpareIron;
        private const eGoods Iron = eGoods.STORED_IRON_INGOTS, Template = eGoods.STORED_METAL_ARMOUR;
        private const eStructs WorkshopType = eStructs.STRUCT_ARMOURERS_WORKSHOP, ArmoryType = eStructs.STRUCT_ARMOURY;
        private const string RecipeId = "paired-pooled-armour";

        private static NativeStorageClient storage;
        private static NativeStoredGood output;
        private static NativeStockpileGood wax, filler;
        private static readonly CustomGoodId Supply = new CustomGoodId(FrameworkPlugin.Guid, "paired-wax");
        private static readonly EffectKey SupplyEffect = new EffectKey(FrameworkPlugin.Guid, "paired-purchase");
        private static int buyer, paidWell;
        private static uint paidGlobal;
        private static NativeStockpileSector first, second;
        private static volatile int driftRequest, driftDone;
        private const int WaxQuantity = 7;
        private static WeaponProductionRegistration recipe;
        private static StableAuthenticatedChoreChannel<PooledWorkshopCommand> channel;
        private static FieldInfo storageState, workerRows, buildingRows;
        private static object storageOwner, priorStorage, priorWorkers, priorBuildings;
        private static readonly List<int> candidates = new List<int>();
        private static string workshopPlacement, armoryPlacement;
        private static volatile string failure;
        private static long session, sequenceBefore, deliveredSequence;
        private static int workshop, armory, worker, starts, completions, repairTick, deliveredTick, loadedTick, suppliedIron, finalIron;
        private static uint workshopGlobal, armoryGlobal, workerGlobal;
        private static bool cargoConfirmed, restored, finished;

        internal static void Install()
        {
            Runner.Register("PooledWorkshop.Build", Build);
            Runner.Register("PooledWorkshop.Drift", Drift);
            Runner.Register("PooledWorkshop.Issue", Issue);
            Runner.Register("PooledWorkshop.ExpectRestored", ExpectRestored);
            Runner.Register("PooledWorkshop.OpenArmory", OpenArmory);
            Runner.Register("PooledWorkshop.ExpectDelivery", ExpectDelivery);
            Runner.Register("PooledWorkshop.ExpectRestoredDelivery", ExpectDelivery);
            CrusaderLibrary.Instance.LibraryLoaded += _ => Guard(Register);
        }

        private static void Register()
        {
            var api = ApiShared.ForMod(FrameworkPlugin.Guid);
            storage = api.NativeStorage;
            Runner.Require(storage.TryRegisterGood(RecipeId, NativeStoragePool.Armory, out output, out string reason), reason);
            Runner.Require(storage.TryRegisterStockpileGood("paired-wax", new NativeStockpileGoodOptions
                { StackSize = 4, Look = NativeStockpileLook.EmptyPad }, out wax, out reason), reason);
            Runner.Require(storage.TryRegisterStockpileGood("paired-filler", new NativeStockpileGoodOptions
                { StackSize = 4, Look = NativeStockpileLook.EmptyPad }, out filler, out reason), reason);
            Runner.Require(AiProcurement.TryOffer(Supply, _ => 6), "AI offer");
            Runner.Require(GameplayEffects.TryEnable(EffectCatalog.ConstructionCost, out reason) &&
                GameplayEffects.TryEnable(EffectCatalog.MarketPrice, out reason) &&
                GameEffects.Catalog.TryRegisterEffect(SupplyEffect), reason ?? "AI cost effects");
            Runner.Require(PurchaseCosts.TryRegister(FrameworkPlugin.Guid, true, price =>
            {
                if (paidWell != 0 || price.Player != buyer || !price.IsAI || !price.Building.Equals(ConstructionCostTarget.FromStructure(eStructs.STRUCT_WELL))) return;
                price.Set(nameof(eGoods.STORED_GOLD), 11);
                price.Set(nameof(eGoods.STORED_IRON_INGOTS), 2);
                price.Set(PurchaseCosts.KeyOf(Supply), 4);
            }, out reason), reason);
            var definition = new WeaponProductionOptionDefinition(WorkshopType, Template, Template,
                "Paired test armour", baseAmount: 1, workTicks: 30).WithIngredientAmount(IngredientCost).WithStoredOutput(output);
            Runner.Require(WeaponProduction.TryRegister(FrameworkPlugin.Guid, RecipeId, definition, out recipe, out reason), reason);
            BindRepairObservation();
            channel = api.Network.RegisterStableAuthenticatedChore("pooled-workshop-fixture", 1,
                command => Guard(() => Apply(command.Packet.Stage)), new AuthenticatedChoreChannelOptions<PooledWorkshopCommand>
                {
                    MaximumPayloadBytes = 64,
                    IsEnabled = () => FrameworkPlugin.Missions?.Current?.Mode.IsRealMultiplayer == true,
                    ValidatePayload = command => command != null && command.Stage >= Stage.Workshop && command.Stage <= Stage.Armory,
                    ValidateReceive = command => command.SenderPlayerId == Owner
                });
            Runner.Require(MultiplayerResyncEvents.TryRegister(FrameworkPlugin.Guid, "pooled-workshop-fixture",
                () => Guard(StartRepair), () => Guard(CompleteRepair), out reason, order: 200), reason);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "pooled-workshop-fixture",
                tick => Guard(() => ObserveDelivery(tick)), out reason), reason);
        }

        private static IEnumerable<Wait> Build(Step step)
        {
            Check();
            if (IsHost) Send(Stage.Workshop);
            yield return WaitForBuilding(WorkshopType);
        }

        private static IEnumerable<Wait> Issue(Step step)
        {
            Check();
            if (IsHost)
            {
                var result = WeaponProduction.RequestSelection(workshop, workshopGlobal, recipe.Option.Id);
                Runner.Require(result.Submitted, result.Reason);
                yield return new Until("custom recipe selected", () =>
                {
                    lock (PairedResyncSteps.EngineGateForTest()) { Check(); return HasCustomSelection(); }
                });
                Send(Stage.Iron);
                yield return new Until("the selected recipe issued paid cargo", () =>
                {
                    lock (PairedResyncSteps.EngineGateForTest())
                    {
                        Check();
                        if (suppliedIron != InitialIron || !FindIssuedWorker()) return false;
                        AssertCustody();
                        return true;
                    }
                });
                Send(Stage.ConfirmCargo);
            }
            yield return new Until("paid cargo and unused spare iron awaiting an armory", () =>
            {
                lock (PairedResyncSteps.EngineGateForTest())
                {
                    Check();
                    if (!cargoConfirmed) return false;
                    AssertCustody();
                    return true;
                }
            });
            AcceptLog.Info($"PAIRED_POOLED_CARGO {Identity()} suppliedIron={suppliedIron} ingredientCost={IngredientCost} " +
                $"spareIron={SpareIron} cargo=1 stock=0 sequence={sequenceBefore}");
        }

        private static IEnumerable<Wait> ExpectRestored(Step step)
        {
            yield return new Until("the exact paid cargo in the new loaded MP mission", () =>
            {
                lock (PairedResyncSteps.EngineGateForTest())
                {
                    Check();
                    var mission = FrameworkPlugin.Missions.Current;
                    if (mission?.IsSave != true || mission.SessionId == session ||
                        Interlocked.Read(ref FrameworkPlugin.AnchorSession) != mission.SessionId ||
                        !HasCargo(worker, workerGlobal)) return false;
                    Runner.Require(mission.Mode.IsRealMultiplayer && mission.Mode.RealNetworkGameMembers == 2 &&
                        starts == 0 && completions == 0 && cargoConfirmed, "expected an independent saved two-human world");
                    AssertCustody();
                    CheckWax("reloaded");
                    loadedTick = FrameworkPlugin.AnchorTick;
                    session = mission.SessionId;
                    restored = true;
                    return true;
                }
            });
            AcceptLog.Info($"PAIRED_POOLED_RESTORED {Identity()} tick={loadedTick} iron={SpareIron} cargo=1 stock=0");
        }

        private static IEnumerable<Wait> OpenArmory(Step step)
        {
            bool afterSave = step.Arg(0, "") == "saved";
            yield return new Until("paid cargo verified after repair or reload", () =>
            {
                lock (PairedResyncSteps.EngineGateForTest())
                {
                    Check();
                    return afterSave ? restored : completions == 2;
                }
            });
            if (!afterSave)
                AcceptLog.Info($"PAIRED_POOLED_REPAIR {Identity()} tick={repairTick} starts=2 completions=2 iron={SpareIron} " +
                    "cargo=1 stock=0 storageReplaced=True workersReplaced=True buildingsReplaced=True");
            if (IsHost) Send(Stage.Armory);
            yield return WaitForBuilding(ArmoryType);
        }

        private static Until WaitForBuilding(eStructs type)
        {
            bool logged = false;
            return new Until("live building for the pooled fixture: " + type, () =>
            {
                string placement;
                bool live;
                lock (PairedResyncSteps.EngineGateForTest())
                {
                    Check();
                    bool isWorkshop = type == WorkshopType;
                    placement = isWorkshop ? workshopPlacement : armoryPlacement;
                    int slot = isWorkshop ? workshop : armory;
                    uint global = isWorkshop ? workshopGlobal : armoryGlobal;
                    live = slot > 0 && IsBuilding(slot, global, type);
                }
                if (!logged && placement != null)
                {
                    AcceptLog.Info(placement);
                    logged = true;
                }
                return live;
            });
        }

        private static IEnumerable<Wait> ExpectDelivery(Step step)
        {
            yield return new Until("exactly one private delivery and no repeated ingredient debit", () =>
            {
                lock (PairedResyncSteps.EngineGateForTest()) { Check(); return finished; }
            });
            AcceptLog.Info($"PAIRED_POOLED_DELIVERY {Identity()} armory={armory}/{armoryGlobal} tick={deliveredTick} " +
                $"delta=1 stock=1 cargo=0 ironBefore={SpareIron} ironAfter={finalIron} template=0 " +
                $"sequence={deliveredSequence} stableTicks={StableTicks}");
        }

        private static bool IsHost => Runner.Active.Role == "host";
        private static int Stock(eGoods good) => GamePlayerManagerAPI.Instance.GetGoodAmount(Owner, good);

        private static int PrivateStock()
        {
            Runner.Require(output.TryGetStock(Owner, out var balance, out string reason), reason);
            return balance.Quantity;
        }

        private static bool HasCustomSelection() =>
            WeaponProduction.TryGetSelection(workshop, workshopGlobal, out var selection) &&
            selection.Next != null && selection.Next.Id.Equals(recipe.Option.Id);

        private static void Send(Stage stage)
        {
            Runner.Require(FrameworkPlugin.Missions.Current?.LocalPlayerId == Owner &&
                FrameworkPlugin.Missions.Current.IsHost == true && channel?.IsAvailable == true,
                "the authenticated workshop fixture requires the native host slot");
            var result = channel.Send(new PooledWorkshopCommand { Stage = stage });
            Runner.Require(result.Submitted, result.Reason);
        }

        private static void Apply(Stage stage)
        {
            Check();
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(Monitor.IsEntered(PairedResyncSteps.EngineGateForTest()) && mission != null &&
                mission.Mode.IsRealMultiplayer && mission.Mode.RealNetworkGameMembers == 2,
                "expected the authenticated Chore in a two-human world");
            if (stage == Stage.Workshop)
            {
                Runner.Require(!mission.IsSave && session == 0 &&
                    FindBuilding(WorkshopType, out _) == 0 && FindBuilding(ArmoryType, out _) == 0,
                    "the host must start a fresh mission without a workshop or armory");
                Runner.Require(recipe.Status == WeaponProductionRegistrationStatus.Admitted,
                    "pooled recipe was not admitted: " + recipe.Diagnostic);
                session = mission.SessionId;
                var players = GamePlayerManagerAPI.Instance;
                int iron = Stock(Iron);
                if (iron > 0) players.RemoveGood(Owner, Iron, iron);
                Runner.Require(Stock(Iron) == 0 && Stock(Template) == 0 && PrivateStock() == 0,
                    "could not establish empty iron and armory inventories");
                PrepareBuyer();
                workshopPlacement = Place(eMappers.MAPPER_ARMOURER, WorkshopType, out workshop, out workshopGlobal);
                return;
            }
            Runner.Require(session == mission.SessionId, "the workshop fixture changed worlds");
            if (stage == Stage.Iron)
            {
                Runner.Require(suppliedIron == 0 && HasCustomSelection() && Stock(Iron) == 0 && FindBuilding(ArmoryType, out _) == 0,
                    "ingredient setup requires the selected recipe and no armory");
                BuyWell();
                Runner.Require(output.TryGetLastSequence(out sequenceBefore, out string reason), reason);
                bool added = GamePlayerManagerAPI.Instance.TryAddGood(Owner, Iron, InitialIron);
                suppliedIron = Stock(Iron);
                Runner.Require(added && suppliedIron == InitialIron,
                    $"native iron supply failed (requested={InitialIron} accepted={added} observed={suppliedIron})");
                return;
            }
            if (stage == Stage.ConfirmCargo)
            {
                Runner.Require(suppliedIron == InitialIron && !cargoConfirmed && FindIssuedWorker(),
                    $"issued cargo missing at confirmation (suppliedIron={suppliedIron} observedIron={Stock(Iron)})");
                AssertCustody();
                // Starting materials can occupy every pad in this MP preset.
                foreach (var material in new[] { eGoods.STORED_WOOD_PLANKS, eGoods.STORED_STONE_BLOCKS, eGoods.STORED_PITCH_RAW })
                {
                    var inventory = GamePlayerManagerAPI.Instance;
                    int amount = inventory.GetGoodAmount(Owner, material);
                    if (amount > 0) inventory.RemoveGood(Owner, material, amount);
                }
                Runner.Require(wax.TryGetFreeSpace(Owner, out int room, out string why) && room >= WaxQuantity,
                    "Need two empty stockpile sectors: " + room + " " + why);
                // Other purchases (including automatic AI construction) can share the
                // provider between the two authenticated commands. Never reuse an earlier ID.
                long priorSequence = sequenceBefore;
                Runner.Require(wax.TryGetLastSequence(out sequenceBefore, out why), why);
                AcceptLog.Info($"AI_SUPPLY provider sequence {priorSequence} -> {sequenceBefore}");
                Runner.Require(wax.TryExchangePlayer(Owner, sequenceBefore + 1, WaxQuantity, 0, out var status, out why) &&
                    status == GoodsTransactionStatus.Applied, "Stockpile admission: " + status + " at " + (sequenceBefore + 1) + " " + why);
                sequenceBefore++;
                Runner.Require(wax.TryFindWithdrawSector(Owner, 4, null, null, out first, out why), why);
                var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                for (int index = 0; index < buildings.Length; index++)
                {
                    ref readonly var b = ref buildings[index];
                    if (b.r_PlayerIdOwner != Owner || b.r_BuildingType != eStructs.STRUCT_GOODS_YARD) continue;
                    if (storage.TryObserveStockpileSector(index + 1, out var pad, out _) && pad.PlayerId == Owner &&
                        pad.IsClaimedBy(wax) && pad.BuildingId != first.BuildingId) { second = pad; break; }
                }
                CheckWax("issued");
                cargoConfirmed = true;
                return;
            }
            Runner.Require((completions == 2 || restored) && armory == 0,
                "destination must be created once after Chore 67 or the verified reload");
            AssertCustody();
            Runner.Require(output.TryGetLastSequence(out long sequence, out string problem) && sequence == sequenceBefore,
                problem ?? "storage sequence changed while the cargo was held");
            CheckWax("before-delivery");
            Runner.Require(wax.TryExchangePlayer(Owner, sequenceBefore, WaxQuantity, 0, out var replay, out problem) &&
                replay == GoodsTransactionStatus.AlreadyApplied, "Stockpile replay changed the loaded quantity. " + problem);
            armoryPlacement = Place(eMappers.MAPPER_ARMOURY, ArmoryType, out armory, out armoryGlobal);
        }

        private static unsafe void PrepareBuyer()
        {
            Runner.Require(AiProcurement.Enabled, "Enable BugfixesAndQoL AI procurement on both peers.");
            var api = GamePlayerManagerAPI.Instance;
            for (int i = 1; i <= GamePlayerManagerAPI.MAX_PLAYERS; ++i)
                if (api.IsAIPlayer(i) && api.TryGetPlayerResourcesById(i, out var r) && r != null && r->r_KeepId > 0)
                { buyer = i; break; }
            Runner.Require(buyer > 0, "AI buyer not found");
            var door = api.GetPlayerKeepDoorPosition(buyer);
            Runner.Require(api.TryGetPlayerResourcesById(buyer, out var player) && player != null &&
                (player->r_TradePostId != 0 || WorldActions.Place(buyer, door.X, door.Y, eMappers.MAPPER_TRADEPOST,
                    eStructs.STRUCT_TRADEPOST, 12, out _, out _)), "Missing AI tradepost");
        }

        private static unsafe void BuyWell()
        {
            var api = GamePlayerManagerAPI.Instance;
            foreach (var g in new[] { eGoods.STORED_WOOD_PLANKS, eGoods.STORED_STONE_BLOCKS, Iron, eGoods.STORED_PITCH_RAW })
            {
                int n = api.GetGoodAmount(buyer, g);
                if (n > 0) api.RemoveGood(buyer, g, n);
            }
            // Block all stockpile pads during the synchronous build, then remove only our filler.
            Runner.Require(filler.TryGetFreeSpace(buyer, out int room, out string why) && room > 0, "AI stockpile " + why);
            Runner.Require(filler.TryGetLastSequence(out long prior, out why) &&
                filler.TryExchangePlayer(buyer, prior + 1, room, 0, out var status, out why) &&
                status == GoodsTransactionStatus.Applied, "AI fill " + why);
            Runner.Require(wax.TryGetFreeSpace(buyer, out int space, out why) && space == 0, "AI storage not full " + why);
            Runner.Require(wax.TryGetLastSequence(out long locked, out why), why);
            int ironCost = 2 * (api.GetTradeBasePrice(Iron).BuyPrice / 5);
            Runner.Require(ironCost > 0 && api.GetGoodAmount(buyer, Iron) == 0, "AI iron setup");
            var item = PurchaseCosts.Find(PurchaseCosts.KeyOf(Supply));
            var handle = GameEffects.Current.For(SupplyEffect);
            Runner.Require(handle.TryApply("wax-cost", EffectCatalog.ConstructionCost,
                new EffectTarget(domain: EffectDomain.Building, owner: buyer).WithContext(
                    new EffectContext(EffectAxis.Material, item.Effect)), 0.5m), "AI material buff");
            Runner.Require(handle.TryApply("wax-buy", EffectCatalog.MarketPrice,
                new EffectTarget(EffectSubject.Player(buyer)).WithContext(
                    new EffectContext(EffectAxis.Good, item.Effect).And(EffectAxis.Trade, EffectContext.Buy)), 0.5m), "AI price buff");
            var origin = PairedResyncSteps.KeepPosition(buyer);
            var pad = PairedResyncSteps.FindPadMatching(origin, tile => PairedResyncSteps.IsClearPad(tile, grass: false));
            Runner.Require(pad.HasValue && item.Available(buyer) == 0, "AI well pad or balance");
            int before = api.GetPlayerGold(buyer);
            Runner.Require(before >= 17 + ironCost, "AI buyer gold");
            const eMappers mapper = eMappers.MAPPER_WELL;
            GameBuildingManagerAPI.Instance.CreatePrefab(buyer, pad.Value.X, pad.Value.Y, mapper,
                BuildingScales.GetScale(mapper), WorldActions.AutomaticSpriteVariation, false);
            var tiles = GameTileManagerAPI.Instance;
            paidWell = tiles.GetTileBuildingId(tiles.GetTileId(pad.Value.X, pad.Value.Y));
            Runner.Require(BuildingAccess.TryGetById(paidWell, out var b, out _) && b->r_BuildingType == eStructs.STRUCT_WELL &&
                b->r_PlayerIdOwner == buyer && b->r_GlobalId != 0, $"No AI well, id={paidWell} gold={before-api.GetPlayerGold(buyer)} wax={item.Available(buyer)}");
            paidGlobal = b->r_GlobalId;
            Runner.Require(before - api.GetPlayerGold(buyer) == 17 + ironCost && item.Available(buyer) == 0 &&
                api.GetGoodAmount(buyer, Iron) == 0 && wax.TryGetLastSequence(out long after, out why) && after == locked,
                $"AI well payment delta={before-api.GetPlayerGold(buyer)} wax={item.Available(buyer)}");
            Runner.Require(filler.TryGetLastSequence(out long current, out why) && current == prior + 1 &&
                filler.TryExchangePlayer(buyer, current + 1, -room, 0, out status, out why) &&
                status == GoodsTransactionStatus.Applied, "AI unfill " + why);
            AcceptLog.Info($"AI_SUPPLY player={buyer} well={paidWell}/{paidGlobal} cost=11 wax=2 price=3 iron={ironCost} paid={17 + ironCost} free=0 sequence={locked} unchanged");
        }

        private static unsafe string Place(eMappers mapper, eStructs type, out int id, out uint global)
        {
            var origin = PairedResyncSteps.KeepPosition(Owner);
            var pad = PairedResyncSteps.FindPadMatching(origin, tile =>
                // Give the porter a natural return trip after delivery so the spare iron
                // can still be checked in the stockpile through the observation window.
                (type != ArmoryType || Math.Max(Math.Abs(tile.X - origin.X), Math.Abs(tile.Y - origin.Y)) >= 60) &&
                PairedResyncSteps.IsClearPad(tile, grass: false));
            Runner.Require(pad.HasValue, "no verified free placement pad for " + type);
            GameBuildingManagerAPI.Instance.CreatePrefab(Owner, pad.Value.X, pad.Value.Y, mapper,
                BuildingScales.GetScale(mapper), WorldActions.AutomaticSpriteVariation, bIsFree: true);
            id = FindBuilding(type, out global);
            if (id <= 0 || global == 0 || !BuildingAccess.TryGetById(id, out GameBuilding* placed, out _) ||
                placed->r_GlobalId != global || placed->r_PlayerIdOwner != Owner || placed->r_BuildingType != type)
                throw new StepFailure($"native placement did not create {type} at {pad.Value.X},{pad.Value.Y} (slot={id} gid={global})");
            string tick = SimulationTickEvents.TryGetCurrentTick(out int currentTick) ? currentTick.ToString() : "unknown";
            return $"PAIRED_POOLED_PLACED type={type} slot={id} gid={global} life={placed->r_AliveState} " +
                $"health={placed->r_CurrentHealth} pad={pad.Value.X},{pad.Value.Y} tick={tick}";
        }

        private static int FindBuilding(eStructs type, out uint global)
        {
            global = 0;
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int index = 0; index < buildings.Length; index++)
            {
                ref readonly var building = ref buildings[index];
                if (building.r_PlayerIdOwner != Owner || building.r_BuildingType != type ||
                    (building.r_AliveState != AliveState.IsAlive && building.r_AliveState != AliveState.NeedsInit)) continue;
                global = building.r_GlobalId;
                return index + 1; // The Extender span starts with game slot 1.
            }
            return 0;
        }

        private static unsafe bool IsBuilding(int id, uint global, eStructs type) =>
            BuildingAccess.TryGetById(id, out GameBuilding* building, out _) && building->r_GlobalId == global &&
            building->r_PlayerIdOwner == Owner && building->r_BuildingType == type &&
            building->r_AliveState == AliveState.IsAlive && building->r_CurrentHealth > 0;

        private static unsafe bool FindIssuedWorker()
        {
            if (worker > 0) return true;
            candidates.Clear();
            GameUnitManagerAPI.Instance.GetAllUnits(candidates, AliveState.IsAlive, eChimps.CHIMP_TYPE_ARMOURER);
            foreach (int candidate in candidates)
            {
                if (!UnitAccess.TryGetById(candidate, out GameUnit* unit, out _) ||
                    unit->r_ControllableForPlayerId != Owner || unit->r_CarryGoodAmount != 1 ||
                    !HasCargo(candidate, unit->r_GlobalId)) continue;
                worker = candidate;
                workerGlobal = unit->r_GlobalId;
                return true;
            }
            return false;
        }

        private static bool HasCargo(int id, uint global) =>
            WeaponProduction.TryGetWorkerBatch(id, global, out var batch) &&
            batch.Phase == WeaponProductionBatchPhase.Cargo && batch.HomeBuildingId == workshop &&
            batch.HomeBuildingGlobalId == workshopGlobal && batch.Option.Id.Equals(recipe.Option.Id);

        private static unsafe int Carry()
        {
            Runner.Require(UnitAccess.TryGetById(worker, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                unit->r_GlobalId == workerGlobal && unit->r_ControllableForPlayerId == Owner,
                "the exact workshop porter no longer exists");
            return unit->r_CarryGoodAmount;
        }

        private static void AssertCustody()
        {
            int iron = Stock(Iron);
            Runner.Require(suppliedIron == InitialIron && iron == SpareIron,
                $"unexpected iron after issuing the cargo (suppliedIron={suppliedIron} expectedIron={SpareIron} observedIron={iron})");
            Runner.Require(FindBuilding(ArmoryType, out _) == 0 && HasCargo(worker, workerGlobal) &&
                Carry() == 1 && Stock(Template) == 0 && PrivateStock() == 0,
                "the paid cargo or empty destination changed");
        }

        private static unsafe void CheckWax(string phase)
        {
            Runner.Require(BuildingAccess.TryGetById(paidWell, out var well, out _) && well->r_GlobalId == paidGlobal &&
                well->r_PlayerIdOwner == buyer && well->r_BuildingType == eStructs.STRUCT_WELL &&
                wax.TryGetStock(buyer, out var remaining, out _) && remaining.Quantity == 0, "AI purchase lost at " + phase);
            AcceptLog.Info("AI_SUPPLY verified " + phase);
            Runner.Require(wax.TryGetStock(Owner, out var balance, out string why) && balance.Quantity == WaxQuantity,
                $"Expected {WaxQuantity} wax at {phase}, got {balance.Quantity}. {why}");
            foreach (var original in new[] { first, second })
            {
                Runner.Require(storage.TryObserveStockpileSector(original.BuildingId, out var pad, out why) &&
                    pad.GlobalId == original.GlobalId && pad.PlayerId == Owner && pad.IsClaimedBy(wax) &&
                    pad.ClaimedQuantity == (original.BuildingId == first.BuildingId ? 4 : 3),
                    $"Invalid {phase} wax pad {original.BuildingId} quantity={pad.ClaimedQuantity}. {why}");
            }
            Runner.Require(first.BuildingId != second.BuildingId, "Expected two separate wax pads");
            AcceptLog.Info($"WAX {phase} pads={first.BuildingId}/{first.GlobalId},{second.BuildingId}/{second.GlobalId} total={balance.Quantity}");
        }

        private static IEnumerable<Wait> Drift(Step step)
        {
            Runner.Require(!IsHost && cargoConfirmed && starts == completions, "Unexpected stockpile drift request");
            int next = completions + 1;
            driftRequest = next;
            yield return new Until("client-only stockpile change", () => { Check(); return driftDone == next; });
        }

        private static void StartRepair()
        {
            Runner.Require(cargoConfirmed && worker > 0 && starts == completions && starts < 2 &&
                SimulationTickEvents.TryGetCurrentTick(out repairTick), "unexpected Chore 54 before the agreed cargo");
            AssertCustody();
            priorStorage = storageState.GetValue(storageOwner);
            priorWorkers = workerRows.GetValue(null);
            priorBuildings = buildingRows.GetValue(null);
            Runner.Require(priorStorage != null && priorWorkers != null && priorBuildings != null,
                "the live workshop and storage publications are missing before repair");
            starts++;
        }

        private static void CompleteRepair()
        {
            Runner.Require(starts == completions + 1 &&
                SimulationTickEvents.TryGetCurrentTick(out int tick) && tick == repairTick,
                "unexpected Chore 67 or map time advanced during repair");
            AssertCustody();
            Runner.Require(Replaced(storageState, storageOwner, priorStorage) &&
                Replaced(workerRows, null, priorWorkers) && Replaced(buildingRows, null, priorBuildings),
                "Chore 67 did not release a replacement storage state and workshop dictionaries together");
            priorStorage = priorWorkers = priorBuildings = null;
            completions++;
            CheckWax("resync-" + completions);
        }

        private static void ObserveDelivery(int tick)
        {
            if (driftRequest > driftDone)
            {
                // Simulate divergent client occupancy and journal, just before MakeDesync.
                int remove = driftRequest == 1 ? 7 : 4;
                Runner.Require(wax.TryExchangePlayer(Owner, sequenceBefore + 1, -remove, 0, out var status, out string why) &&
                    status == GoodsTransactionStatus.Applied && wax.TryGetStock(Owner, out var waxStock, out why) &&
                    waxStock.Quantity == WaxQuantity - remove, "Could not create stockpile drift: " + why);
                AcceptLog.Info($"WAX client drift={driftRequest} remaining={WaxQuantity - remove}");
                driftDone = driftRequest;
            }
            if (armory == 0 || finished || !IsBuilding(armory, armoryGlobal, ArmoryType)) return;
            int iron = Stock(Iron);
            int template = Stock(Template);
            Runner.Require(iron == SpareIron && template == 0,
                $"delivery changed the expected balances (suppliedIron={suppliedIron} expectedIron={SpareIron} observedIron={iron} template={template})");
            int stock = PrivateStock();
            if (stock == 0 && deliveredTick == 0)
            {
                Runner.Require(Carry() == 1 && HasCargo(worker, workerGlobal),
                    "the porter lost its paid cargo without a private delivery");
                return;
            }
            Runner.Require(stock == 1 && (deliveredTick != 0 || Carry() == 0) && !HasCargo(worker, workerGlobal),
                "delivery must credit exactly one private item and retire the issued cargo");
            Runner.Require(storage.TryObserve(armory, out var destination, out string reason) &&
                destination.PlayerId == Owner && destination.GlobalId == armoryGlobal &&
                output.TryGetQuantity(destination, out int quantity, out reason) && quantity == 1,
                "delivery did not reach the exact armory: " + reason);
            Runner.Require(output.TryGetLastSequence(out long sequence, out reason) && sequence == sequenceBefore + 1,
                "expected exactly one accepted private delivery: " + reason);
            if (deliveredTick == 0)
            {
                deliveredTick = tick;
                deliveredSequence = sequence;
            }
            finalIron = iron;
            finished = tick - deliveredTick >= StableTicks;
        }

        private static void BindRepairObservation()
        {
            const BindingFlags staticFields = BindingFlags.Static | BindingFlags.NonPublic;
            var assembly = typeof(WeaponProduction).Assembly;
            var storageType = assembly.GetType("APIShared.Economy.NativeStorageRuntime", throwOnError: true);
            var workshopType = assembly.GetType("APIShared.Economy.WeaponProductionRuntime", throwOnError: true);
            storageOwner = storageType.GetField("Instance", staticFields)?.GetValue(null);
            storageState = storageType.GetField("state", BindingFlags.Instance | BindingFlags.NonPublic);
            workerRows = workshopType.GetField("workers", staticFields);
            buildingRows = workshopType.GetField("buildings", staticFields);
            Runner.Require(storageOwner != null && storageState != null && workerRows != null && buildingRows != null,
                "the private production publication diagnostics are unavailable");
        }

        private static bool Replaced(FieldInfo field, object owner, object previous)
        {
            object current = field.GetValue(owner);
            return current != null && !ReferenceEquals(current, previous);
        }

        private static string Identity() => $"player={Owner} workshop={workshop}/{workshopGlobal} worker={worker}/{workerGlobal}";
        private static void Check() => Runner.Require(failure == null, failure);

        private static void Guard(Action action)
        {
            if (failure != null) return;
            try { action(); }
            catch (Exception error) { failure = error.Message; }
        }

        internal enum Stage { Workshop = 1, Iron, ConfirmCargo, Armory }
    }

    [MessagePackFormatter(typeof(PooledWorkshopCommandFormatter))]
    internal sealed class PooledWorkshopCommand { internal PairedPooledWorkshopSteps.Stage Stage; }

    internal sealed class PooledWorkshopCommandFormatter : IMessagePackFormatter<PooledWorkshopCommand>
    {
        public PooledWorkshopCommandFormatter() { }
        public void Serialize(ref MessagePackWriter writer, PooledWorkshopCommand value, MessagePackSerializerOptions options) =>
            writer.Write((int)value.Stage);
        public PooledWorkshopCommand Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) =>
            new PooledWorkshopCommand { Stage = (PairedPooledWorkshopSteps.Stage)reader.ReadInt32() };
    }
}
