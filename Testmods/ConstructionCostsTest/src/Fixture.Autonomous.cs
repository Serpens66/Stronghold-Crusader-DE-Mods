using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Automation;
using APIShared.Buildings;
using APIShared.Costs;
using APIShared.Economy;
using APIShared.Goods;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace ConstructionCostsTest
{
    internal sealed partial class Fixture
    {
        private bool Control => scenario == "costs-autonomous-control";
        private bool Unknown => scenario == "costs-ai-unknown";
        private bool Notices => Unknown || scenario == "costs-ai-no-offer";
        private string MissingKey => PurchaseCosts.KeyOf(new CustomGoodId(Plugin.Guid, "absent"));
        private int requests;
        private int builtHouses;
        private const eGoods Rare = eGoods.STORED_METAL_ARMOUR;
        private int profile, quoteGold, marketPrice, paid, startStep, lastStep, following;
        private bool production, homes, gate, empty;
        private int walls, endStep, limit;
        private IEnumerable<AutomationWait> ConfigureRat(AutomationRun run)
        {
            yield return AutomationWait.Until("ready menu", MainMenuReady);
            stock = new CustomGoodsInventory().ForOwner(Plugin.Guid);
            Require(stock.TryRegister("cloth", 100, out clothId, out var why), why);
            cloth = PurchaseCosts.Find(PurchaseCosts.KeyOf(clothId));
            Require(cloth != null && (Notices || AiProcurement.TryOffer(clothId, _ => 4)), "Missing cloth offer");
            var rules = new List<string>();
            foreach (var m in new[] { eMappers.MAPPER_HOVEL, eMappers.MAPPER_POLETURNER, eMappers.MAPPER_FLETCHER })
            {
                rules.Add($"A,{m},{Rare},1");
                // The first hovel triggers one severity. Later workshops use the other.
                bool missing = Notices && ((m == eMappers.MAPPER_HOVEL) == Unknown);
                rules.Add($"A,{m},{Uri.EscapeDataString(missing ? MissingKey : cloth.Key)},2");
            }
            var plugin = Chainloader.PluginInfos["BuildingCosts_Serp"].Instance;
            object settings = plugin.GetType().GetProperty("Settings").GetValue(plugin);
            settings.GetType().GetProperty("EnableMod").SetValue(settings, true);
            settings.GetType().GetProperty("PlayerCosts").SetValue(settings, Control ? string.Empty : string.Join(";", rules));
            Require(MarketPriceEvents.TryRegister(Plugin.Guid, "autonomous", null, args =>
            {
                if (args.PlayerId != ai || args.Good != (int)Rare || args.Amount != 1 ||
                    args.Direction != MarketPriceDirection.Buy) return;
                requests++;
                empty = GamePlayerManagerAPI.Instance.GetGoodAmount(ai, Rare) == 0 && cloth.Available(ai) == 0;
                quoteGold = GamePlayerManagerAPI.Instance.GetPlayerGold(ai);
                marketPrice = args.Result;
            }, out why), why);
            var rat = new SkirmishAiSlot(AILords.SK_RAT)
            {
                Placement = new SkirmishSlotPlacement(1, 2),
                Aivs = new[] { new SkirmishAiv(8) }, AivRotationDegrees = 0
            };
            var setup = new SkirmishStartOptions("4spielerkarte.map", new[] { rat })
            {
                Human = new SkirmishSlotPlacement(0, 1), PrebuiltCastles = false,
                GameSpeed = 80, StartingGoods = SkirmishStartingGoods.Medium,
                PeaceTimeMinutes = 0, AutosaveMinutes = 0, AutoTrade = false, ExtremeTroops = false
            };
            foreach (var wait in run.StartSkirmish(setup)) yield return wait;
            foreach (var wait in WaitForPlayableSkirmish(run)) yield return wait;
        }

        private unsafe int RatStep()
        {
            var aiv = GameAIVManagerAPI.Instance;
            Require(aiv.TryGetVillageSlotByPlayerId(ai, out int slot), "No Rat slot");
            Require(aiv.TryGetVillageBySlot(slot, out var v), "No Rat village");
            if (profile == 0)
            {
                int market = 0, smith = 0, yards = 0, houses = 0, pole = 0, bow = 0;
                for (int i = 0; i <= v->MaximumBuildStep; i++)
                {
                    if (!aiv.TryGetBuildStep(slot, i, out var item)) continue;
                    switch (item->BuildingType)
                    {
                        case eMappers.MAPPER_TRADEPOST: market++; break;
                        case eMappers.MAPPER_STORES: yards++; break;
                        case eMappers.MAPPER_ARMOURER: smith++; break;
                        case eMappers.MAPPER_HOVEL: houses++; break;
                        case eMappers.MAPPER_POLETURNER: pole++; break;
                        case eMappers.MAPPER_FLETCHER: bow++; break;
                    }
                }
                log($"RAT AIV index={v->SelectedVariantIndex} steps={v->MaximumBuildStep} market={market} stores={yards} armourer={smith} hovel={houses} pole={pole} bow={bow}");
                Require(market == 1 && yards == 0 && smith == 0 && houses == 3 && pole == 2 && bow == 2, "Unexpected Rat8 plan");
            }
            return v->UnlockedBuildStep;
        }

        private unsafe bool Progress(int sample)
        {
            var aiv = GameAIVManagerAPI.Instance;
            Require(aiv.TryGetVillageSlotByPlayerId(ai, out int slot), "No Rat slot");
            Require(aiv.TryGetVillageBySlot(slot, out var v), "No Rat village");
            endStep = v->UnlockedBuildStep;
            limit = v->MaximumBuildStep;
            builtHouses = 0;
            gate = false;
            walls = 0;
            for (int i = 0; i <= limit; i++)
            {
                if (!aiv.TryGetBuildStep(slot, i, out var item) || item->State != AivBuildStepState.Built) continue;
                if (item->BuildingType == eMappers.MAPPER_HOVEL) builtHouses++;
                if (item->BuildingType == eMappers.MAPPER_WALL) walls++;
                if (item->BuildingType == eMappers.MAPPER_GATE_STONE1A) gate = true;
            }
            if (sample % 4 == 0 || endStep >= limit)
                log($"RAT step={endStep}/{limit} paid={paid} follow={following} gate={gate} wallSteps={walls} pads={Pads()} gold={GamePlayerManagerAPI.Instance.GetPlayerGold(ai)}");
            return gate && walls > 0 && endStep >= limit && (Control || (homes && production && paid >= 3));
        }

        private unsafe int Pads()
        {
            int n = 0;
            foreach (ref GameBuilding b in GameBuildingManagerAPI.Instance.GetBuildingsAsSpan())
                if (b.r_PlayerIdOwner == ai && b.r_BuildingType == eStructs.STRUCT_GOODS_YARD &&
                    b.r_AliveState == AliveState.IsAlive) n++;
            return n;
        }

        private unsafe bool SetupEconomy()
        {
            var players = GamePlayerManagerAPI.Instance;
            ai = 2;
            Require(AiProcurement.Enabled && players.IsAIPlayer(ai) && players.GetAILord(ai) == Enums.AILords.SK_RAT, "Missing Rat or procurement");
            startStep = RatStep();
            Require(players.TryGetPlayerResourcesById(ai, out var r) && r != null, "No Rat resources");
            var profiles = GameAIManagerAPI.Instance.GetAICArray();
            long addr = ConstructionImage().ToInt64() + 0x404C950 + ((long)r->r_AILordMinusOne - 1) * 0x5E4;
            long delta = addr - profiles.GetArrayAddress().ToInt64();
            profile = (int)(delta / sizeof(InternalAIC));
            Require(sizeof(InternalAIC) == 0x5E4 && delta % sizeof(InternalAIC) == 0 && profile > 0 &&
                profile < profiles.Length && Enum.IsDefined(typeof(Enums.AILords), profile), $"Invalid AIC slot {profile}");
            var data = profiles.GetValue(profile);
            Require(data.sell_all15 == (int)Rare, $"Expected Rat to sell all metal armour, got {data.sell_all15}");
            var check = PurchaseCosts.Construction(ai, ConstructionCostTarget.FromMapper(eMappers.MAPPER_HOVEL));
            Require(check.Get(Rare.ToString()) == (Control ? 0 : 1) && check.Get(Unknown ? MissingKey : cloth.Key) == (Control ? 0 : 2), "BuildingCosts profile not active");
            log($"RAT start={startStep} pads={Pads()} AIC={profile} sellAll={data.sell_all15} gold={players.GetPlayerGold(ai)} armour={players.GetGoodAmount(ai,Rare)} cloth={cloth.Available(ai)}");
            return true;
        }

        private unsafe void RatSpawn(int id)
        {
            if (!BuildingAccess.TryGetById(id, out var b, out _)) return;
            var p = GamePlayerManagerAPI.Instance;
            int gold = p.GetPlayerGold(ai), step = RatStep();
            var type = b->r_BuildingType;
            if (paid > 0 && step > lastStep) following++;
            if (marketPrice > 0 || type == eStructs.STRUCT_TRADEPOST || type == eStructs.STRUCT_HOVEL)
                log($"RAT spawn={type} id={id} step={step} quote={marketPrice} before={quoteGold} gold={gold} pads={Pads()} armour={p.GetGoodAmount(ai,Rare)} cloth={cloth.Available(ai)}");
            if (marketPrice <= 0) return;
            bool house = type == eStructs.STRUCT_HOVEL;
            bool workshop = type == eStructs.STRUCT_POLETURNERS_WORKSHOP || type == eStructs.STRUCT_FLETCHERS_WORKSHOP;
            if (empty && (house || workshop) && quoteGold - gold == marketPrice + 8 &&
                p.GetGoodAmount(ai,Rare) == 0 && cloth.Available(ai) == 0 && Pads() > 0 && Pads() <= 4 &&
                GameAIManagerAPI.Instance.GetAICArray().GetValue(profile).sell_all15 == (int)Rare)
            {
                homes |= house;
                production |= workshop;
                paid++;
                lastStep = step;
            }
            marketPrice = 0;
        }

        private sealed class ProcurementLog : ILogListener
        {
            internal int Count;
            internal LogLevel Level;
            internal string Text;
            public void LogEvent(object sender, LogEventArgs args)
            {
                if (args.Data is string text && text.Contains("feature=ai-procurement;"))
                {
                    Level = args.Level;
                    Text = text;
                    Count++;
                }
            }
            public void Dispose() => Logger.Listeners.Remove(this);
        }

        private IEnumerable<AutomationWait> CheckNotices(AutomationRun run)
        {
            run.InSimulation(run.CurrentMission, SetupEconomy);
            using (var probe = new ProcurementLog())
            {
                Logger.Listeners.Add(probe);
                foreach (var wait in run.SetPause(run.CurrentMission, false)) yield return wait;
                Director.instance.SetEngineFrameRate(200);
                yield return run.WaitForTicks(run.CurrentMission, 2500);
                foreach (var wait in run.SetPause(run.CurrentMission, true)) yield return wait;
                log($"RAT notices={probe.Count} level={probe.Level} quotes={requests}");
                Require(requests >= 3 && probe.Count == 1 && probe.Level == (Unknown ? LogLevel.Error : LogLevel.Warning) &&
                    probe.Text.Contains($"player={ai} ") && probe.Text.Contains("STRUCT_HOVEL") &&
                    probe.Text.Contains("good=" + (Unknown ? MissingKey : cloth.Key)) && probe.Text.Contains("missing=2"),
                    "Expected exactly one diagnostic for repeated AI attempts");
            }
        }

        private IEnumerable<AutomationWait> Autonomous(AutomationRun run)
        {
            run.InSimulation(run.CurrentMission, SetupEconomy);
            using (BuildingR3EventHooks.OnBuildingSpawn.Observable.Subscribe(args =>
            {
                if (args.PlayerId == ai && args.Phase == EventHookPhase.Post && args.ReturnValue > 0)
                    RatSpawn((int)args.ReturnValue);
            }))
            {
                foreach (var wait in run.SetPause(run.CurrentMission, false)) yield return wait;
                Director.instance.SetEngineFrameRate(200);
                for (int i = 0; i < 30; i++)
                {
                    yield return run.WaitForTicks(run.CurrentMission, 500);
                    if (run.InSimulation(run.CurrentMission, () => Progress(i))) break;
                }
                foreach (var wait in run.SetPause(run.CurrentMission, true)) yield return wait;
                log($"RAT completed control={Control} builtHouses={builtHouses} paid={paid} homes={homes} workshops={production} following={following} lastPaymentStep={lastStep} progress={endStep}/{limit} gate={gate} wallSteps={walls}");
                Require(gate && walls > 0 && endStep >= limit && endStep > startStep, "No castle progress");
                Require(Control ? paid == 0 : homes && production && paid >= 3 && following > 0 && lastStep > startStep,
                    "Unexpected autonomous payments");
            }
        }
    }
}
