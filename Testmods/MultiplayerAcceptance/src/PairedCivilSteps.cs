using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Buildings;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private static CivilBattle civil;

        private static IEnumerable<Wait> ArmCivil(Step step)
        {
            civil = new CivilBattle();
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "civil-before",
                civil.Before, out string why, 440), why);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "civil-after",
                civil.After, out why, 460), why);
            yield break;
        }

        private static IEnumerable<Wait> ViewCivil(Step step)
        {
            yield return new Until("civil fixture", () => civil.Done || civil.Error != null);
            Runner.Require(civil.Error == null, civil.Error ?? "");
            GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(civil.Winner);
            yield return new Delay(800);
        }

        private static IEnumerable<Wait> VerifyCivil(Step step)
        {
            Runner.Require(civil.Done && civil.Error == null, civil.Error ?? "civil repair missing");
            yield break;
        }

        private sealed unsafe class CivilBattle
        {
            private const int Ai = 3, Due = 900;
            private readonly CastleBattle world = new CastleBattle("near");
            private readonly Dictionary<int, short> unchanged = new Dictionary<int, short>();
            private readonly Dictionary<eStructs,int> prices = new Dictionary<eStructs,int>();
            private GamePlayerManagerAPI Players => GamePlayerManagerAPI.Instance;
            internal int Winner;
            internal volatile bool Done;
            internal volatile string Error;
            private int wood, cost, burning, tie, enemy, threatened, tower, expensive;

            private GameBuilding* Get(int id)
            {
                Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* b, out var why), "building " + id + " " + why);
                Runner.Require(b->r_PlayerIdOwner == Ai && b->r_AliveState == AliveState.IsAlive,
                    $"building {id} owner={b->r_PlayerIdOwner} alive={b->r_AliveState}");
                return b;
            }

            private void Damage(int id, int divisor)
            {
                var b = Get(id);
                b->r_CurrentHealth = (short)(b->r_MaxHealth / divisor);
                Runner.Require(b->r_CurrentHealth > 0, "health " + id);
                unchanged.Add(id, b->r_CurrentHealth);
            }

            private static void SetGold(eStructs type, int amount)
            {
                Runner.Require(ConstructionCosts.TrySetCurrent(ConstructionCostTarget.FromStructure(type),
                    eGoods.STORED_GOLD, amount, out string why), why);
            }

            private ConstructionCostValues Price(eStructs type, int gold)
            {
                Runner.Require(ConstructionCosts.TryGetCurrent(ConstructionCostTarget.FromStructure(type),
                    out var row, out string why), why);
                prices.Add(type, row.Gold);
                SetGold(type, gold);
                return row;
            }

            internal void Before(int tick)
            {
                if (Error != null || (tick != Due - 5 && tick != Due)) return;
                try
                {
                    if (tick == Due - 5)
                    {
                        Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer && Players.IsAIPlayer(Ai)
                            && !Players.IsPlayerAlliedTo(1,Ai), "expected opposing AI");
                        Runner.Require(Players.TryGetPlayerResourcesById(Ai, out GamePlayerResources* r), "resources");
                        int x = 0, y = 0;
                        for (int radius = 40; radius <= 135 && x == 0; radius += 2)
                        for (int dx = -radius; dx <= radius && x == 0; dx += 2)
                        for (int dy = -radius; dy <= radius && x == 0; dy += Math.Abs(dx) == radius ? 2 : 2*radius)
                        {
                            int tx = (int)r->r_KeepTilePositionX+dx, ty = (int)r->r_KeepTilePositionY+dy;
                            if (world.Clear(tx,ty)) { x=tx; y=ty; }
                        }
                        Runner.Require(x != 0, "flat site");
                        threatened = world.Place(x-11,y,eMappers.MAPPER_BAKER);
                        enemy = world.Spawn(1,x-13,y,eChimps.CHIMP_TYPE_XBOWMAN);
                        tower = world.Place(x+1,y+7,eMappers.MAPPER_TOWER3);
                        burning = world.Place(x+9,y+7,eMappers.MAPPER_MILL);
                        expensive = world.Place(x+1,y,eMappers.MAPPER_HOVEL);
                        Winner = world.Place(x+6,y,eMappers.MAPPER_BAKER);
                        tie = world.Place(x+11,y,eMappers.MAPPER_BAKER);
                        return;
                    }
                    Runner.Require(UnitAccess.TryGetById(enemy,out GameUnit* u,out _) && UnitAccess.IsReallyAlive(u) &&
                        u->r_ControllableForPlayerId == 1 && threatened < Winner, "enemy or slot order");
                    Damage(threatened,2);
                    Damage(tower,5);
                    Damage(burning,5);
                    Get(burning)->r_OnFireTicks = 1;
                    Damage(expensive,4);
                    Damage(Winner,2);
                    unchanged.Remove(Winner);
                    Damage(tie,2);
                    Runner.Require(Winner < tie && Get(Winner)->r_BuildingType == eStructs.STRUCT_BAKERS_WORKSHOP,
                        "tie order or bakery type");
                    Price(eStructs.STRUCT_HOVEL, 100);
                    var row = Price(eStructs.STRUCT_BAKERS_WORKSHOP, 10);
                    cost = Math.Max(1, row.Wood / 2);
                    Runner.Require(row.Wood > 0 && Get(Winner)->r_MaxHealth % 2 == 0, "half bakery");
                    Players.AddPlayerGold(Ai, 2005 - Players.GetPlayerGold(Ai));
                    wood = Players.GetGoodAmount(Ai,eGoods.STORED_WOOD_PLANKS);
                    if (wood < cost)
                    {
                        Players.TryAddGood(Ai,eGoods.STORED_WOOD_PLANKS,cost);
                        wood = Players.GetGoodAmount(Ai,eGoods.STORED_WOOD_PLANKS);
                    }
                    Runner.Require(wood >= cost && Players.GetPlayerGold(Ai) == 2005, "stock");
                    AcceptLog.Info($"CIVIL_ARM t={tick} winner={Winner} wood={wood} cost={cost} gold=2005");
                }
                catch (Exception ex) { Error = ex.ToString(); AcceptLog.Info("CIVIL_FAILURE " + ex); }
            }

            internal void After(int tick)
            {
                if (tick != Due) return;
                try
                {
                    foreach (var price in prices) SetGold(price.Key,price.Value);
                    if (burning > 0) Get(burning)->r_OnFireTicks = 0;
                    if (Error != null) return;
                    int gold = Players.GetPlayerGold(Ai);
                    int debit = wood - Players.GetGoodAmount(Ai,eGoods.STORED_WOOD_PLANKS);
                    var b = Get(Winner);
                    AcceptLog.Info($"CIVIL_RESULT t={tick} hp={b->r_CurrentHealth}/{b->r_MaxHealth} gold={gold} woodDebit={debit}");
                    foreach (var item in unchanged)
                        Runner.Require(Get(item.Key)->r_CurrentHealth == item.Value, "wrong target " + item.Key);
                    Runner.Require(b->r_CurrentHealth == b->r_MaxHealth && gold == 2000 && debit == cost, "repair or debit");
                    AcceptLog.Info("CIVIL_DONE five exclusions verified");
                    Done = true;
                }
                catch (Exception ex) { Error = ex.ToString(); AcceptLog.Info("CIVIL_FAILURE " + ex); }
            }
        }
    }
}
