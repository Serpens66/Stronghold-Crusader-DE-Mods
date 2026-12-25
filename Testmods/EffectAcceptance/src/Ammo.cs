using System;
using System.Reflection;
using CrusaderDE;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Automation;
using APIShared.Modifiers;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ReloadStone(int player, int target);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte CommandKey(int command);

        private static void SeedAmmo(EffectHandle handle, int player)
        {
            var target = new EffectTarget(domain: EffectDomain.Unit, owner: player, type: GameEffects.Unit(eChimps.CHIMP_TYPE_CATAPULT));
            Require(handle.TryApply("discount", EffectCatalog.SiegeAmmoCost, target, .8m) &&
                handle.TryApply("double", EffectCatalog.SiegeAmmoAmount, target, 2m), "Ammo seed.");
        }

        private static IEnumerable<AutomationWait> TestAmmo(AutomationRun run)
        {
            var mission = run.CurrentMission;
            int id = run.InSimulation(mission, () => Spawn(saved.Owner, 0, eChimps.CHIMP_TYPE_CATAPULT));
            int second = run.InSimulation(mission, () => Spawn(saved.Owner, 10, eChimps.CHIMP_TYPE_TREBUCHET));
            int ai = run.InSimulation(mission, () =>
            {
                var players = GamePlayerManagerAPI.Instance;
                for (int i = 1; i <= GamePlayerManagerAPI.MAX_PLAYERS; i++)
                    if (players.IsPlayerIdValid(i) && players.IsAIPlayer(i))
                        return Spawn(i, -10, eChimps.CHIMP_TYPE_CATAPULT);
                throw new InvalidOperationException("No AI for stone demand.");
            });
            yield return run.WaitForTicks(mission, 5);
            Require(run.InSimulation(mission, () => CheckAmmo(id, second, ai)), "Ammo failure.");
            Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(new List<int> { id }), "Select catapult.");
            yield return run.WaitForTicks(mission, 8);
            Require(LocalSelectionAPI.TryCapture(saved.Owner, out var selected) && selected.Count == 1 &&
                selected[0].UnitId == id, "Selection did not settle.");
            var view = MainViewModel.Instance;
            void Invoke(string method, object parameter)
            {
                var member = typeof(MainViewModel).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic |
                    BindingFlags.Public, null, new[] { typeof(object) }, null);
                Require(member != null, "Missing " + method);
                member.Invoke(view, new[] { parameter });
            }
            foreach (bool keyboard in new[] { false, true })
            {
                foreach (int stock in new[] { 7, 8 })
                {
                    Require(run.InSimulation(mission, () => PrepareInput(id, stock)), "Input setup.");
                    Invoke("ButtonTroopPanelMouseEnter", "UnitReload");
                    var numbers = System.Text.RegularExpressions.Regex.Matches(view.TroopsPanelRollover ?? "", "[0-9]+");
                    Require(numbers.Count >= 2 && numbers[0].Value == "40" && numbers[1].Value == "8",
                        "Unexpected reload tooltip " + view.TroopsPanelRollover);
                    if (keyboard)
                        Require(run.InSimulation(mission, () =>
                            Marshal.GetDelegateForFunctionPointer<CommandKey>(image + 0x8BD60)(0x123) != 0), "Key command not consumed.");
                    else Invoke("ButtonUnitRechargeRock", null);
                    yield return run.WaitForTicks(mission, 12);
                    Require(run.InSimulation(mission, () => VerifyInput(id, stock)),
                        "Reload admission failed keyboard=" + keyboard + " stock=" + stock);
                }
            }
        }

        private static unsafe bool PrepareInput(int id, int stock)
        {
            if (!UnitAccess.TryGetById(id, out var engine, out _) || engine->r_ControllableForPlayerId != saved.Owner) return false;
            engine->r_StoneAmmoLeft = engine->r_StoneAmmoStacksLeft = 0;
            var api = GamePlayerManagerAPI.Instance;
            const eGoods stone = eGoods.STORED_STONE_BLOCKS;
            int delta = stock - api.GetGoodAmount(saved.Owner, stone);
            if (delta > 0) api.TryAddGood(saved.Owner, stone, delta);
            if (delta < 0) api.RemoveGood(saved.Owner, stone, -delta);
            return api.GetGoodAmount(saved.Owner, stone) == stock;
        }

        private static unsafe bool VerifyInput(int id, int stock)
        {
            Require(UnitAccess.TryGetById(id, out var engine, out _), "Input engine missing.");
            int after = GamePlayerManagerAPI.Instance.GetGoodAmount(saved.Owner, eGoods.STORED_STONE_BLOCKS);
            int ammo = engine->r_StoneAmmoLeft | engine->r_StoneAmmoStacksLeft << 8;
            Require(after == (stock == 7 ? 7 : 0) && ammo == (stock == 7 ? 0 : 40),
                $"Input stock={stock} after={after} ammo={ammo}");
            return true;
        }

        private static unsafe bool CheckAmmo(int id, int second, int ai)
        {
            int p = saved.Owner;
            var players = GamePlayerManagerAPI.Instance;
            var tribes = GameTribeManagerAPI.Instance;
            const eGoods stone = eGoods.STORED_STONE_BLOCKS;
            int Stock() => players.GetGoodAmount(p, stone);
            void Set(int count)
            {
                int delta = count - Stock();
                if (delta > 0) Require(players.TryAddGood(p, stone, delta), "Add stone.");
                if (delta < 0) players.RemoveGood(p, stone, -delta);
                Require(Stock() == count, "Stone setup " + count);
            }
            foreach (int site in new[] { 0xD55B0, 0xD5710, 0x820E6, 0x8C41B })
                Require(Marshal.ReadInt16(image + site) == 0x25FF, "Missing ammo hook.");
            var single = Marshal.GetDelegateForFunctionPointer<ReloadStone>(image + 0xD5710);
            var group = Marshal.GetDelegateForFunctionPointer<ReloadStone>(image + 0xD55B0);
            Require(UnitAccess.TryGetById(id, out var u, out _) && UnitAccess.IsReallyAlive(u), "Missing engine.");
            Require(UnitAccess.TryGetById(second, out var v, out _) && UnitAccess.IsReallyAlive(v), "Missing trebuchet.");
            Require(SiegeAmmo.TryQuote(p, id, 10, 20, out int cost, out int amount) && cost == 8 && amount == 40 &&
                !SiegeAmmo.TryQuote(p == 1 ? 2 : 1, id, 10, 20, out _, out _), "Quote/owner.");
            int tribe = checked((int)tribes.Create(p, false));
            Require(id < second && tribes.AssignUnit(tribe, id) && tribes.AssignUnit(tribe, second), "Group setup.");
            u->r_StoneAmmoLeft = u->r_StoneAmmoStacksLeft = v->r_StoneAmmoLeft = v->r_StoneAmmoStacksLeft = 0;
            int wood = players.GetGoodAmount(p, Ware);
            Set(0);
            single(p, id);
            Require(Stock() == 0 && u->r_StoneAmmoLeft == 0, "Empty stock.");
            Set(9);
            single(p, id);
            single(p, id);
            Require(Stock() == 1 && u->r_StoneAmmoLeft == 40 && players.GetGoodAmount(p, Ware) == wood, "Single debit.");
            Set(10);
            u->r_StoneAmmoLeft = 0;
            group(p, tribe);
            Require(Stock() == 0 && u->r_StoneAmmoLeft == 40 && v->r_StoneAmmoLeft == 4, "Mixed partial group.");
            var handle = GameEffects.Current.For(A);
            Require(GameEffects.TryGet(EffectDomain.Unit, ai, out var actor) &&
                handle.TryApply("ai", EffectCatalog.SiegeAmmoCost, new EffectTarget(actor), 1.2m), "AI actor.");
            Require(players.TryGetPlayerResourcesById(actor.Owner, out var ledger) && ledger != null, "AI resources.");
            int supply = players.GetGoodAmount(actor.Owner, stone);
            if (supply > 0) players.RemoveGood(actor.Owner, stone, supply);
            Require(players.GetGoodAmount(actor.Owner, stone) == 0, "AI stock setup.");
            ledger->r_AIPendingMarketPurchaseAmountStoneBlocks = 0;
            int observed = 0;
            void Observe(int player, int slot, int price, bool automatic)
            {
                if (player == actor.Owner && slot == ai && !automatic) observed = price;
            }
            SiegeAmmo.RequestingStone += Observe;
            try { single(actor.Owner, ai); }
            finally { SiegeAmmo.RequestingStone -= Observe; }
            Require(observed == 12 && ledger->r_AIPendingMarketPurchaseAmountStoneBlocks == 12,
                "AI missing-stock demand " + observed + "/" + ledger->r_AIPendingMarketPurchaseAmountStoneBlocks);
            Require(handle.TryRemove("ai"), "Remove AI effect.");
            Require(handle.TryUpdate("discount", 0m), "Free package.");
            single(p, id);
            Require(Stock() == 0 && u->r_StoneAmmoLeft == 80, "Zero cost.");
            Require(handle.TryRemove("double") && handle.TryRemove("discount"), "Remove effects.");
            Set(10);
            single(p, id);
            Require(Stock() == 0 && u->r_StoneAmmoLeft == 100, "Vanilla replay.");
            SeedAmmo(handle, p);
            return true;
        }
    }
}
