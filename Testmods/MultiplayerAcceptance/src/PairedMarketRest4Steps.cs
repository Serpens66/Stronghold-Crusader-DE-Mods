using System;
using System.Collections.Generic;
using System.Reflection;
using APIShared;
using APIShared.Economy;
using APIShared.Networking;
using APIShared.Simulation;
using CrusaderDE;
using MessagePack;
using MessagePack.Formatters;
using R3;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private const eGoods MarketFixtureGood = eGoods.STORED_SPEARS;
        private const eChimps MarketFixtureUnit = eChimps.CHIMP_TYPE_SPEARMAN;
        private const int CreateDonorArmoury = 3;
        private const int SourceRvaMask = (1 << 30) - 1;
        private static StableAuthenticatedChoreChannel<MarketRest4Budget> marketBudget;
        private static FieldInfo marketRequests;
        private static IDisposable marketTransitionSubscription;
        private static long marketSession, marketDonorSetupSession;
        private static int marketBuyer, marketDonor, marketStage, marketGiftAmount, marketRecruit, marketBuyTick;
        private static int marketRecruitmentBudget;
        private static string marketFailure;
        private static MarketRow marketPartial;

        internal static void ConfigureMarketRest4Startup()
        {
            CrusaderLibrary.Instance.LibraryLoaded += _ =>
            {
                marketRequests = GameSteps.FindType("BugfixesAndQoL.AI.Market.MarketPendingDemandFix")?.GetField(
                    "requests", BindingFlags.NonPublic | BindingFlags.Static);
                Runner.Require(marketRequests != null && AiMarketEvents.CheckIntegrity(), "the integrated market observers are unavailable");
                var network = ApiShared.ForMod(FrameworkPlugin.Guid).Network;
                marketBudget = network.RegisterStableAuthenticatedChore("market-rest4-budget", 1, ApplyMarketBudget,
                    new AuthenticatedChoreChannelOptions<MarketRest4Budget>
                    {
                        // Stable Chores count the encoded owner and route together with the stage byte.
                        MaximumPayloadBytes = 64,
                        IsEnabled = () => FrameworkPlugin.Missions?.Current?.Mode.IsRealMultiplayer == true,
                        ValidatePayload = value => value != null && (value.Stage == 1 || value.Stage == 2 || value.Stage == CreateDonorArmoury),
                        ValidateReceive = value => IsMarketFixtureDonor(value.SenderPlayerId, MarketFixtureBuyer())
                    });
                Runner.Require(AllyTransferEvents.TryRegister(FrameworkPlugin.Guid, "market-rest4-gift", null, ObserveMarketFixtureGift, out string reason), reason);
                Runner.Require(AiMarketEvents.TryRegister(FrameworkPlugin.Guid, "market-rest4-purchase", BeginMarketFixtureTrade,
                    EndMarketFixtureTrade, out var trade, out reason, 100, error => marketFailure = error.Message), reason);
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "market-rest4-budget",
                    ObserveMarketFixtureTick, out reason), reason);
                trade.SetEnabled(true);
                marketTransitionSubscription = UnitR3EventHooks.OnUnitTransition.Observable.Subscribe(ObserveMarketFixtureRecruit);
            };
        }

        private static void RegisterMarketRest4()
        {
            Runner.Register("Paired.MarketRest4VerifyAi", step => VerifyMarketFixtureProfile());
            Runner.Register("Paired.MarketRest4Donor", PrepareMarketFixtureDonor);
            Runner.Register("Paired.MarketRest4Budget", SubmitMarketBudget);
            Runner.Register("Paired.MarketRest4Gift", SendMarketFixtureGift);
            Runner.Register("Paired.MarketRest4Partial", ExpectMarketFixturePartial);
            Runner.Register("Paired.MarketRest4Bought", ExpectMarketFixtureBuy);
        }

        private static IEnumerable<Wait> VerifyMarketFixtureProfile()
        {
            yield return new Until("the bound Rest4 lord and payload", () =>
                CheckTradingProfile(MainViewModel.Instance.FRONTMultiplayer, requireHostCheckpoint: false));
        }

        private static IEnumerable<Wait> PrepareMarketFixtureDonor(Step step)
        {
            RequireRole(host: true);
            int donor = 0;
            int before = System.Threading.Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("a simulation tick and the donor's native enqueue identity", () =>
            {
                lock (Gate())
                {
                    donor = FrameworkPlugin.Missions.Current?.LocalPlayerId ?? 0;
                    return System.Threading.Volatile.Read(ref FrameworkPlugin.Ticks) > before && donor > 0 &&
                        PlayerPerspectiveAPI.GetControlledPlayerId() == donor && PlayerPerspectiveAPI.GetRawNativeViewPlayerId() == donor;
                }
            });
            Runner.Require(marketBudget?.IsAvailable == true, "authenticated market fixture budget channel unavailable");
            var result = marketBudget.Send(new MarketRest4Budget { Stage = CreateDonorArmoury });
            Runner.Require(result.Submitted, result.Reason);
            yield return new Until("live armoury for the fixture donor", () =>
            {
                lock (Gate())
                {
                    RequireMarketFixtureHealthy();
                    return marketDonorSetupSession == FrameworkPlugin.Missions.Current.SessionId &&
                        HasMarketFixtureBuilding(donor, eStructs.STRUCT_ARMOURY);
                }
            });
        }

        private static IEnumerable<Wait> SubmitMarketBudget(Step step)
        {
            int stage = step.Int(0);
            Runner.Require(stage == 1 || stage == 2, "unsupported market fixture stage");
            if (Runner.Active.Role == "host")
            {
                Runner.Require(marketBudget?.IsAvailable == true, "authenticated market fixture budget channel unavailable");
                if (stage == 1)
                    yield return new Until("trading AI owns a market, barracks and armoury", () =>
                    {
                        lock (Gate())
                        {
                            int buyer = MarketFixtureBuyer();
                            return buyer > 0 && HasMarketFixtureBuilding(buyer, eStructs.STRUCT_TRADEPOST) &&
                                HasMarketFixtureBuilding(buyer, eStructs.STRUCT_BARRACKS_STONE) &&
                                HasMarketFixtureBuilding(buyer, eStructs.STRUCT_ARMOURY);
                        }
                    });
                var result = marketBudget.Send(new MarketRest4Budget { Stage = stage });
                Runner.Require(result.Submitted, result.Reason);
            }
            yield return new Until("authenticated market fixture budget applied", () =>
            {
                lock (Gate()) { RequireMarketFixtureHealthy(); return marketStage >= stage; }
            });
        }

        private static void ApplyMarketBudget(AuthenticatedChoreMessage<MarketRest4Budget> request)
        {
            try
            {
                Runner.Require(System.Threading.Monitor.IsEntered(Gate()), "fixture Chore lacks the engine monitor");
                int sender = request.SenderPlayerId, buyer = MarketFixtureBuyer(), stage = request.Packet.Stage;
                var players = GamePlayerManagerAPI.Instance;
                long session = FrameworkPlugin.Missions.Current.SessionId;
                if (stage == CreateDonorArmoury)
                {
                    if (marketDonorSetupSession == session) return;
                    if (!HasMarketFixtureBuilding(sender, eStructs.STRUCT_ARMOURY))
                    {
                        const eMappers mapper = eMappers.MAPPER_ARMOURY;
                        int scale = BuildingScales.GetScale(mapper);
                        var pad = FindPadMatching(KeepPosition(sender), tile =>
                            IsClearPad((tile.X + scale / 2, tile.Y + scale / 2), false));
                        Runner.Require(pad.HasValue, "no checked home plot for the donor armoury");
                        GameBuildingManagerAPI.Instance.CreatePrefab(sender, pad.Value.X, pad.Value.Y,
                            mapper, scale, WorldActions.AutomaticSpriteVariation, bIsFree: true);
                        var tiles = GameTileManagerAPI.Instance;
                        int armoury = tiles.GetTileBuildingId(tiles.GetTileId(pad.Value.X, pad.Value.Y));
                        Runner.Require(armoury > 0, "native placement did not register the donor armoury on its plot");
                    }
                    marketDonorSetupSession = session;
                    return;
                }
                if (marketSession == session && marketStage >= stage) return;
                int buyPrice = players.GetTradeBasePrice(MarketFixtureGood).BuyPrice / 5;
                Runner.Require(buyPrice > 0, "spear unit price is unavailable");
                if (stage == 1)
                {
                    int recruitCost = GameUnitManagerAPI.Instance.GetUnitGoldCost(MarketFixtureUnit);
                    Runner.Require(recruitCost > 0 && recruitCost < 4 * buyPrice &&
                        marketDonorSetupSession == session && HasMarketFixtureBuilding(sender, eStructs.STRUCT_ARMOURY),
                        "gold gap or physical donor store precondition failed");
                    int stock = players.GetGoodAmount(buyer, MarketFixtureGood);
                    if (stock > 0) players.RemoveGood(buyer, MarketFixtureGood, stock);
                    Runner.Require(players.GetGoodAmount(buyer, MarketFixtureGood) == 0, "could not establish empty AI spear stock");
                    if (players.GetGoodAmount(sender, MarketFixtureGood) == 0)
                        Runner.Require(players.TryAddGood(sender, MarketFixtureGood, 1), "physical donor spear could not be staged");
                    Runner.Require(players.SetPlayerGold(buyer, recruitCost), "the checked low recruit-only budget could not be set");
                    LimitMarketRecruitmentBudget(players, buyer, recruitCost);
                    marketSession = session;
                    marketRecruitmentBudget = recruitCost;
                    marketBuyer = buyer; marketDonor = sender;
                    marketGiftAmount = marketRecruit = marketBuyTick = 0;
                    marketPartial = default;
                }
                else
                {
                    var state = ReadMarketFixtureRow(buyer);
                    Runner.Require(marketSession == session && marketStage == 1 && marketPartial.IsPartial &&
                        state.MatchesPartial(marketPartial), "funding requires the same partial order that existed before repair");
                    // The native chooser may service other valid pending goods first.
                    Runner.Require(players.SetPlayerGold(buyer, Math.Max(10000, checked(4 * buyPrice))),
                        "could not fund the four original remaining spears");
                }
                marketStage = stage;
            }
            catch (Exception error) { marketFailure = error.Message; }
        }

        private static void ObserveMarketFixtureTick(int tick)
        {
            if (marketStage != 1 || marketFailure != null || FrameworkPlugin.Missions.Current?.SessionId != marketSession) return;
            try
            {
                Runner.Require(System.Threading.Monitor.IsEntered(Gate()), "fixture budget tick lacks the engine monitor");
                LimitMarketRecruitmentBudget(GamePlayerManagerAPI.Instance, marketBuyer, marketRecruitmentBudget);
            }
            catch (Exception error) { marketFailure = error.Message; }
        }

        private static unsafe void LimitMarketRecruitmentBudget(GamePlayerManagerAPI players, int buyer, int maximumGold)
        {
            // A one-time SetPlayerGold leaves the native incoming balance and later income intact.
            Runner.Require(players.TryGetPlayerResourcesById(buyer, out GamePlayerResources* resources) && resources != null,
                "the fixture buyer's gold state is unavailable");
            int incoming = unchecked((int)resources->r_incomingGold);
            if (incoming > 0) players.SubtractIncomingGood(buyer, eGoods.STORED_GOLD, incoming);
            if (players.GetPlayerGold(buyer) > maximumGold)
                Runner.Require(players.SetPlayerGold(buyer, maximumGold), "could not retain the fixture recruitment budget");
        }

        private static IEnumerable<Wait> SendMarketFixtureGift(Step step)
        {
            RequireRole(host: true);
            yield return new Until("native five-spear recruitment request", () =>
            {
                lock (Gate())
                {
                    RequireMarketFixtureHealthy();
                    return ReadMarketFixtureRow(marketBuyer).IsNew;
                }
            });
            lock (Gate())
            {
                Runner.Require(ReadMarketFixtureRow(marketBuyer).IsNew &&
                    GamePlayerManagerAPI.Instance.GetGoodAmount(marketDonor, MarketFixtureGood) > 0, "native five-spear request or donor stock changed");
                EngineInterface.GameAction(Enums.GameActionCommand.Ally_SendGoods, marketBuyer, (int)MarketFixtureGood, 1);
            }
        }

        private static IEnumerable<Wait> ExpectMarketFixturePartial(Step step)
        {
            yield return new Until("one real gift was consumed by recruitment with four spears outstanding", () =>
            {
                lock (Gate())
                {
                    RequireMarketFixtureHealthy();
                    if (marketGiftAmount != 1 || !MarketFixtureRecruitExists()) return false;
                    var state = ReadMarketFixtureRow(marketBuyer);
                    if (!state.IsPartial) return false;
                    RequireWorkshopTrade();
                    marketPartial = state;
                    AcceptLog.Info($"PAIRED_MARKET_REST4 player={marketBuyer} good={(int)MarketFixtureGood} source={state.Source:X} unit={marketRecruit} package=5 remaining=4 credit=1 stock=0");
                    return true;
                }
            });
        }

        private static unsafe bool MarketFixtureRecruitExists() => marketRecruit > 0 &&
            UnitAccess.TryGetById(marketRecruit, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
            unit->r_UnitChimp == MarketFixtureUnit && unit->r_ControllableForPlayerId == marketBuyer;

        private static IEnumerable<Wait> ExpectMarketFixtureBuy(Step step)
        {
            yield return new Until("native market bought exactly the original four outstanding spears", () =>
            {
                lock (Gate()) { RequireMarketFixtureHealthy(); return marketBuyTick != 0; }
            });
            RequireWorkshopTrade();
            AcceptLog.Info($"PAIRED_MARKET_REST4_PURCHASED player={marketBuyer} good={(int)MarketFixtureGood} quantity=4 tick={marketBuyTick}");
        }

        private static void RequireWorkshopTrade()
        {
            var owner = marketRequests.DeclaringType;
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            Runner.Require(owner.GetField("workshopTrade", flags)?.GetValue(null) is true &&
                owner.GetProperty("CorrectionActive", flags)?.GetValue(null) is true,
                "workshop trade was not admitted on this peer");
            AcceptLog.Info("WORKSHOP_TRADE_ACTIVE");
        }

        private static void ObserveMarketFixtureGift(AllyTransferPostEventArgs args)
        {
            if (marketStage != 1 || args.GoodId != (int)MarketFixtureGood || args.Result.SenderPlayerId != marketDonor ||
                args.Result.RecipientPlayerId != marketBuyer) return;
            var result = args.Result;
            if (result.RequestedAmount == 1 && result.SenderDebit == 1 && result.RecipientCredit == 1) marketGiftAmount = 1;
            else marketFailure = "the ordinary ally gift failed to debit and credit one spear";
        }

        private static void ObserveMarketFixtureRecruit(UnitTransitionEventArgs args)
        {
            if (marketStage != 1 || marketGiftAmount != 1 || args.Phase != EventHookPhase.Pre ||
                args.Source != UnitTransitionSource.EuropeanBarracks || args.PlayerOwnerId != marketBuyer ||
                args.NextUnitType != MarketFixtureUnit) return;
            if (GamePlayerManagerAPI.Instance.GetGoodAmount(marketBuyer, MarketFixtureGood) == 1) marketRecruit = args.UnitId;
        }

        private static long BeginMarketFixtureTrade(AiMarketContext context)
        {
            if (marketStage == 0 || marketBuyTick != 0 || context.PlayerId != marketBuyer || context.GoodIndex != (int)MarketFixtureGood) return 0;
            if (marketStage == 1 && marketGiftAmount == 1 && context.Operation == AiMarketOperation.Sell) return -1;
            if (context.Operation != AiMarketOperation.Buy) return 0;
            int goldBefore = GamePlayerManagerAPI.Instance.GetPlayerGold(marketBuyer);
            if (marketStage != 2 || context.SignedAmount != 4 || !ReadMarketFixtureRow(marketBuyer).MatchesPartial(marketPartial))
            {
                int source = (int)MarketField(ReadMarketFixtureRequest(marketBuyer), "SourceRva");
                // Preserve both pre-call values in the observer token, separate from -1 (sale).
                return long.MinValue | ((long)(source & SourceRvaMask) << 32) | unchecked((uint)goldBefore);
            }
            return (long)goldBefore + 1;
        }

        private static void EndMarketFixtureTrade(AiMarketContext context, long token, bool completed, int result)
        {
            if (!completed || token == 0) return;
            if (token == -1 && GamePlayerManagerAPI.Instance.GetGoodAmount(marketBuyer, MarketFixtureGood) == 0 && marketRecruit == 0)
                marketFailure = "a native sale consumed the gift before recruitment";
            if (token < -1 && result != 0)
            {
                var players = GamePlayerManagerAPI.Instance;
                int source = unchecked((int)(token >> 32)) & SourceRvaMask;
                marketFailure = $"the native market bought spears outside the confirmed four-unit continuation " +
                    $"(stage={marketStage}, quantity={context.SignedAmount}, goldBefore={unchecked((int)token)}, " +
                    $"goldAfter={players.GetPlayerGold(marketBuyer)}, " +
                    $"stock={players.GetGoodAmount(marketBuyer, MarketFixtureGood)}, trackedSourceAtBuy=0x{source:X}, " +
                    $"gift={marketGiftAmount}, recruit={marketRecruit})";
            }
            if (token > 0 && result != 0)
            {
                var players = GamePlayerManagerAPI.Instance;
                int price = players.GetTradeBasePrice(MarketFixtureGood).BuyPrice / 5;
                if (players.GetGoodAmount(marketBuyer, MarketFixtureGood) != 4 || token - 1 - players.GetPlayerGold(marketBuyer) != 4 * (long)price)
                    marketFailure = "the reported four-spear purchase did not deliver the goods and debit the quoted gold";
                else if (SimulationTickEvents.TryGetCurrentTick(out int tick)) marketBuyTick = tick;
                else marketFailure = "native four-spear purchase had no current map tick";
            }
        }

        private static void RequireMarketFixtureHealthy() => Runner.Require(marketFailure == null, marketFailure);

        private static int MarketFixtureBuyer()
        {
            var players = GamePlayerManagerAPI.Instance;
            int buyer = 0;
            for (int id = 1; id <= GamePlayerManagerAPI.MAX_PLAYERS; id++)
                if (players.IsAIPlayer(id)) { if (buyer != 0) return 0; buyer = id; }
            return buyer;
        }

        private static bool IsMarketFixtureDonor(int donor, int buyer)
        {
            var context = FrameworkPlugin.Missions?.Current;
            var players = GamePlayerManagerAPI.Instance;
            return context?.Mode.IsRealMultiplayer == true && context.Mode.RealNetworkGameMembers == 2 && buyer > 0 &&
                donor > 0 && donor != buyer && !players.IsAIPlayer(donor) && players.GetPlayerTeam(donor) > 0 &&
                players.GetPlayerTeam(donor) == players.GetPlayerTeam(buyer);
        }

        private static bool HasMarketFixtureBuilding(int player, eStructs type)
        {
            foreach (var building in GameBuildingManagerAPI.Instance.GetBuildingsAsSpan())
                if (building.r_PlayerIdOwner == player && building.r_BuildingType == type &&
                    building.r_AliveState == AliveState.IsAlive && building.r_CurrentHealth > 0) return true;
            return false;
        }

        private static unsafe MarketRow ReadMarketFixtureRow(int player)
        {
            if (player <= 0 || !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* resources) || resources == null)
                return default;
            int good = (int)MarketFixtureGood;
            object request = ReadMarketFixtureRequest(player);
            object target = MarketField(request, "Target");
            int source = (int)MarketField(request, "SourceRva");
            if (source != 0x403A7 && source != 0x40597 && source != 0x40D3C && source != 0x40D62) return default;
            if (!(bool)MarketField(target, "Active") || (int)MarketField(target, "OriginalPackage") != 5 ||
                (int)MarketField(request, "SourceStock") != 0 || (int)MarketField(request, "GoalAmount") != 5 ||
                (long)MarketField(target, "PolicyToken") != 5) return default;
            int pending = ((int*)&resources->r_AIPendingMarketPurchaseAmountNull)[good];
            if ((int)MarketField(target, "ExpectedPending") != pending) return default;
            return new MarketRow(source, (int)MarketField(request, "PolicySourceRva"), (int)MarketField(target, "AicId"),
                pending, (int)MarketField(target, "Credited"), GamePlayerManagerAPI.Instance.GetGoodAmount(player, MarketFixtureGood));
        }

        private static object ReadMarketFixtureRequest(int player) =>
            ((Array)marketRequests.GetValue(null)).GetValue(player * (int)eGoods.Count + (int)MarketFixtureGood);

        private static object MarketField(object target, string name) =>
            target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target);

        private readonly struct MarketRow
        {
            private readonly int policy, aic, pending, credit, stock;
            internal MarketRow(int source, int policy, int aic, int pending, int credit, int stock)
            { Source = source; this.policy = policy; this.aic = aic; this.pending = pending; this.credit = credit; this.stock = stock; }
            internal int Source { get; }
            internal bool IsNew => Source != 0 && aic > 0 && pending == 5 && credit == 0 && stock == 0;
            internal bool IsPartial => Source != 0 && aic > 0 && pending == 4 && credit == 1 && stock == 0;
            internal bool MatchesPartial(MarketRow other) => IsPartial && other.IsPartial && Source == other.Source && policy == other.policy && aic == other.aic;
        }
    }

    [MessagePackFormatter(typeof(MarketRest4BudgetFormatter))]
    internal sealed class MarketRest4Budget { internal int Stage; }

    internal sealed class MarketRest4BudgetFormatter : IMessagePackFormatter<MarketRest4Budget>
    {
        public MarketRest4BudgetFormatter() { }
        public void Serialize(ref MessagePackWriter writer, MarketRest4Budget packet, MessagePackSerializerOptions options) => writer.Write(packet.Stage);
        public MarketRest4Budget Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options) => new MarketRest4Budget { Stage = reader.ReadInt32() };
    }
}
