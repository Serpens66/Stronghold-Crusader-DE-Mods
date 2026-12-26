using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared.Automation;
using APIShared.Goods;
using APIShared.Costs;
using APIShared.Buildings;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace ConstructionCostsTest
{
    internal sealed partial class Fixture
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void BuyDevice(IntPtr policy, int player);

        private IEnumerable<AutomationWait> AiTowers(AutomationRun run)
        {
            run.InSimulation(run.CurrentMission, () => {
                FindKeep(ai, out int ax, out int ay);
                Require(AiProcurement.Enabled, "Enable BugfixesAndQoL AI procurement in the test layout.");
                Require(HasPost() || PlaceNear(ai, eMappers.MAPPER_TRADEPOST, true, ax, ay, out _, out _, out _, out _),
                    "Missing AI tradepost.");
                Require(PlaceNear(ai, eMappers.MAPPER_ENGINEERS_GUILD, true, ax, ay, out _, out _, out _, out _),
                    "Missing AI engineers guild.");
                return true;
            });
            foreach (var mapper in new[] { eMappers.MAPPER_MANGONEL, eMappers.MAPPER_BALLISTA })
            {
                int id = 0, x = 0, y = 0;
                uint generation = 0;
                run.InSimulation(run.CurrentMission, () => {
                    FindKeep(ai, out int ax, out int ay);
                    Require(GamePlayerManagerAPI.Instance.IsAIPlayer(ai) &&
                        PlaceNear(ai, eMappers.MAPPER_TOWER4, true, ax, ay, out id, out generation, out x, out y),
                        "No legal AI tower.");
                    return true;
                });
                foreach (var wait in run.SetPause(run.CurrentMission, false)) yield return wait;
                yield return run.WaitForTicks(run.CurrentMission, 8);
                foreach (var wait in run.SetPause(run.CurrentMission, true)) yield return wait;
                run.InSimulation(run.CurrentMission, () => {
                    Require(MatchesBuilding(id, generation, ai), "AI tower vanished.");
                    int center = BuildingScales.GetScale(eMappers.MAPPER_TOWER4) / 2;
                    CheckAiDevice(mapper, id, x + center, y + center);
                    return true;
                });
            }
        }

        private unsafe bool HasPost() => GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(ai, out var r) &&
            r != null && r->r_TradePostId != 0;

        // Native AI dispatcher call 2AEE4. Isolate one AIV target and use zero
        // credit and delay. The routine itself creates the unit and pays for it.
        private unsafe void CheckAiDevice(eMappers mapper, int tower, int x, int y)
        {
            IntPtr image = ConstructionImage();
            var signature = new byte[16];
            Marshal.Copy(image + 0x29B40, signature, 0, signature.Length);
            Require(BitConverter.ToString(signature) == "89-54-24-10-4C-8B-DC-49-89-4B-08-55-41-56-48-81", "AI entry changed.");
            var buy = Marshal.GetDelegateForFunctionPointer<BuyDevice>(image + 0x29B40);
            var p = image + checked(ai * 0x583C);
            int guild = Marshal.ReadInt32(p, 0x379AFCC);
            Require(guild > 0 && APIShared.BuildingAccess.TryGetById(guild, out var building, out _) &&
                building->r_PlayerIdOwner == ai && building->r_BuildingType == eStructs.STRUCT_ENGINEERS_GUILD,
                $"Missing registered engineers guild slot={guild}.");
            int lord = Marshal.ReadInt32(p, 0x379D0D0);
            int tile = checked(Marshal.ReadInt32(image, 0x402FF2C + 12 * y) + x);
            int active = Marshal.ReadInt32(p, 0x379E744);
            Require(lord > 0 && lord <= 256 && tile > 0 && tile < 1024 * 1024, $"Invalid lord={lord} tile={tile}.");
            int actualTower = Marshal.ReadInt16(image, 0x4B6AA50 + 2 * tile);
            int row = Marshal.ReadInt16(image, 0x3AAE2A4 + 2 * tile);
            log($"AI lord={lord} plan={active} tile={tile} tower={actualTower}/{tower} row={row}/{y}");
            Require(actualTower == tower && row == y, "AI tower or tile lookup mismatch.");
            int index = mapper == eMappers.MAPPER_MANGONEL ? 0 : 1;
            int price = index == 0 ? 17 : 63;
            var quote = PurchaseCosts.Construction(ai, ConstructionCostTarget.FromStructure(index == 0 ?
                eStructs.STRUCT_MANGONEL : eStructs.STRUCT_BALLISTA));
            Require(quote.Get(nameof(eGoods.STORED_GOLD)) == price && quote.Get(cloth.Key) == 2,
                $"Incorrect quote gold={quote.Get(nameof(eGoods.STORED_GOLD))} cloth={quote.Get(cloth.Key)}.");
            var counts = p + 0x379EC5C + 2 * sizeof(int);
            var target = p + 0x379E7AC + (index + 2) * 40;
            var slot = p + 0x379E45C + index * 100;
            var oldCounts = new int[4];
            var oldSlot = new int[5];
            Marshal.Copy(counts, oldCounts, 0, 4);
            Marshal.Copy(slot, oldSlot, 0, 5);
            int oldTile = Marshal.ReadInt32(target);
            var players = GamePlayerManagerAPI.Instance;
            int before = players.GetPlayerGold(ai);
            try
            {
                // The Rat may not have activated a tower plan yet. Enable only
                // for this synchronous single-target plan, before its entry guard.
                Marshal.WriteInt32(p, 0x379E744, 1);
                Marshal.Copy(new int[4], 0, counts, 4);
                Marshal.WriteInt32(counts, index * 4, 1);
                Marshal.WriteInt32(target, tile);
                Marshal.Copy(new int[5], 0, slot, 5);
                fixed (byte* policy = new byte[lord * 0x5E4])
                {
                    Require(cloth.Available(ai) == 0 && players.SetPlayerGold(ai, price), "AI setup failed.");
                    buy((IntPtr)policy, ai);
                    Require(Marshal.ReadInt32(slot) == 0 && players.GetPlayerGold(ai) == price, "AI bought without cloth.");
                    const eGoods ware = eGoods.STORED_FLOUR;
                    Require(players.TryGetPlayerResourcesById(ai, out var r) && r != null, "Missing AI.");
                    int flourCost = 0;
                    uint* pending = &r->r_AIPendingMarketPurchaseAmountNull + (int)ware;
                    uint saved = *pending;
                    try
                    {
                        if (index == 1)
                        {
                            int prior = players.GetGoodAmount(ai, ware);
                            if (prior > 0) players.RemoveGood(ai, ware, prior);
                            Require(players.GetGoodAmount(ai, ware) == 0, "Flour setup.");
                            flourCost = 3 * (players.GetTradeBasePrice(ware).BuyPrice / 5);
                            Require(flourCost > 0, "Missing flour price.");
                            *pending = 0;
                        }
                        int total = price + 8 + flourCost;
                        Require(players.SetPlayerGold(ai, total - 1), "AI budget setup.");
                        buy((IntPtr)policy, ai);
                        Require(Marshal.ReadInt32(slot) == 0 && players.GetPlayerGold(ai) == total - 1 && cloth.Available(ai) == 0 &&
                            (index != 1 || (*pending == 0 && players.GetGoodAmount(ai, ware) == 0)),
                            "AI charged or ordered below combined price.");
                        Require(players.SetPlayerGold(ai, total), "AI funding failed.");
                        if (index == 1)
                        {
                            // Abort a prepared transaction through the real settlement path.
                            // The native AI target entry below then performs a successful purchase.
                            var payment = typeof(PurchaseCosts).Assembly.GetType("APIShared.Costs.PurchasePayment", true);
                            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                            var hold = Activator.CreateInstance(payment, flags, null, new object[] { quote }, null);
                            Require((bool)payment.GetMethod("Reserve", flags).Invoke(hold, null) &&
                                players.GetPlayerGold(ai) == price && cloth.Available(ai) == 0 &&
                                players.GetGoodAmount(ai, ware) == 0 && *pending == 0, "Reservation touched storage or pending.");
                            var cancel = payment.GetMethod("Finish", flags);
                            cancel.Invoke(hold, new object[] { false });
                            cancel.Invoke(hold, new object[] { false });
                            Require(players.GetPlayerGold(ai) == total && players.GetGoodAmount(ai, ware) == 0 &&
                                cloth.Available(ai) == 0 && *pending == 0, "Cancelled trade retained goods or gold.");
                            *pending = 1;
                        }
                        buy((IntPtr)policy, ai);
                        if (index == 1)
                        {
                            Require(*pending == 1 && players.GetGoodAmount(ai, ware) == 0, "Touched independent order or storage.");
                            log($"PROCUREMENT direct flourCost={flourCost} pending={*pending} stock=0 cancel=restored");
                        }
                    }
                    finally { if (index == 1) *pending = saved; }
                }
                int unit = Marshal.ReadInt32(slot);
                log($"AI {mapper} price={price} goldLeft={players.GetPlayerGold(ai)} clothLeft={cloth.Available(ai)} unit={unit} attempts={Marshal.ReadInt32(slot, 8)}");
                var expected = index == 0 ? eChimps.CHIMP_TYPE_MANGONEL : eChimps.CHIMP_TYPE_BALLISTA;
                Require(unit > 0 && MatchesUnit(unit, unchecked((uint)Marshal.ReadInt32(slot, 4)), ai) &&
                    APIShared.UnitAccess.TryGetById(unit, out var created, out _) && created->r_UnitChimp == expected &&
                    players.GetPlayerGold(ai) == 0 && cloth.Available(ai) == 0, "AI weapon purchase failed.");
            }
            finally
            {
                Marshal.WriteInt32(p, 0x379E744, active);
                Marshal.Copy(oldSlot, 0, slot, 5);
                Marshal.WriteInt32(target, oldTile);
                Marshal.Copy(oldCounts, 0, counts, 4);
                players.SetPlayerGold(ai, before);
            }
        }
    }
}
