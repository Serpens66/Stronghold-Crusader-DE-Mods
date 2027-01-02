using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using APIShared;
using APIShared.Automation;
using R3;
using SHCDESE.EventAPI;
using APIShared.Modifiers;
using APIShared.Pathfinding;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace EffectAcceptance
{
    public sealed partial class Plugin
    {
        private static void ApplyValues(EffectHandle handle, EffectSubject soldier)
        {
            if (priceVariant != null) SavePrices(handle, soldier.Owner);
            var group = new EffectTarget(domain: EffectDomain.Unit, owner: soldier.Owner, type: soldier.Type);
            Require(handle.TryApply("tax", EffectCatalog.TaxIncome, new EffectTarget(EffectSubject.Player(soldier.Owner)), 1.5m) &&
                handle.TryApply("gold", EffectCatalog.RecruitmentGold, group, 0.5m) &&
                handle.TryApply("speed", EffectCatalog.MovementSpeed, new EffectTarget(soldier), 2m) &&
                handle.TryApply("batch", EffectCatalog.Production, new EffectTarget(domain: EffectDomain.Building, owner: soldier.Owner), 1.25m) &&
                (priceVariant != null || handle.TryApply("fire", EffectCatalog.DamageFor(HitKind.Fire, false), group, 0.5m)), "Value registration failed.");
        }

        private static EffectSubject Home(int player)
        {
            var ids = new List<int>();
            GameBuildingManagerAPI.Instance.GetAllBuildings(ids, AliveState.IsAlive);
            foreach (int id in ids)
                if (GameEffects.TryGet(EffectDomain.Building, id, out var home) && home.Owner == player)
                    return home;
            throw new System.InvalidOperationException("No live owned HP subject among " + ids.Count + " buildings.");
        }

        private static int sampled, credited, income;

        private static unsafe int SeedMonth()
        {
            var session = GameEffects.Current;
            Require(GameEffects.TryGet(EffectDomain.Unit, saved.Id, out var unit) && unit.GlobalId == saved.GlobalId &&
                session.RecruitmentPrice(unit.Owner, unit.Type, 40) == 20 &&
                UnitPathTraits.GetEffectiveMovementDelay(unit.Id, unit.GlobalId, 3) == 1, "Saved speed or gold lost.");
            Require(priceVariant != null || session.ResolveHit(session.CaptureAttack(null, HitKind.Fire), unit, 10, 100, 100).Damage == 5,
                "Saved fire resistance lost.");
            Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(unit.Owner, out var r) && r != null &&
                r->r_KeepId > 0 && r->r_KeepDoorId > 0, "Ineligible tax player.");
            var home = Home(unit.Owner);
            int output = session.Evaluate(home, EffectCatalog.Production, 4);
            Require(output == 5, "Restored building factor lost for " + home.Type + " output=" + output);
            // The test map is disposable. Seed a mixed-history month, then wait for the real scheduler.
            GamePlayerManagerAPI.Instance.SetTaxesMode(unit.Owner, TaxesMode.None);
            r->r_NextIncomeProgressAccumulator = 100;
            r->r_NextExpenditureBribeAccumulator = 0;
            return r->r_TotalGoodsGold;
        }

        // Exercise the installed yield wrapper in isolation. No building placement, worker AI
        // or actual delivery is implied by this temporary link to an existing owned structure.
        private static unsafe void CheckBatch(GamePlayerResources* r, ManualLogSource log)
        {
            var home = Home(saved.Owner);
            log.LogInfo("Batch test home " + home.Type + " id=" + home.Id);
            int id = Spawn(saved.Owner, 12, eChimps.CHIMP_TYPE_WOODCUTTER);
            Require(GameUnitManagerAPI.Instance.TryGetUnitById(id, out var worker) && worker != null &&
                worker->r_UnitChimp == eChimps.CHIMP_TYPE_WOODCUTTER && worker->r_GlobalId != 0, "Invalid worker.");
            var oldId = worker->r_LinkedProductionBuildingId;
            var oldGlobal = worker->r_LinkedProductionBuildingGlobalId;
            var oldProductivity = r->r_ProductivityPercentage;
            try
            {
                r->r_ProductivityPercentage = 100;
                worker->r_LinkedProductionBuildingId = checked((ushort)home.Id);
                worker->r_LinkedProductionBuildingGlobalId = home.GlobalId;
                long total = 0;
                for (int i = 0; i < 4; i++)
                    total += SHCDESE.Detours.BulkUnitDetours.c_game_unit_calculate_worker_good_yield_hook_impl(id, 1, 0);
                log.LogInfo("Four installed 1.25 batches produced " + total);
                Require(total == 5, "Incorrect accumulated yield.");
            }
            finally
            {
                worker->r_LinkedProductionBuildingId = oldId;
                worker->r_LinkedProductionBuildingGlobalId = oldGlobal;
                r->r_ProductivityPercentage = oldProductivity;
            }
        }

        private static unsafe bool Settled(int before, ManualLogSource log)
        {
            Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(saved.Owner, out var r) && r != null,
                "Missing test wallet.");
            if (r->r_NextIncomeProgressAccumulator != 0) return false;
            log.LogInfo($"Tax base={r->r_NextIncomeGoldAmount} income={income} at booking={sampled}->{credited} month={before}->{r->r_TotalGoodsGold}");
            Require(r->r_NextIncomeGoldAmount == 10 && income == 15 && credited == sampled + 15, "Incorrect tax credit.");
            var session = GameEffects.Current;
            CheckBatch(r, log);
            foreach (string id in priceVariant == null ? new[] { "gold", "tax", "batch", "fire", "speed" } : new[] { "gold", "tax", "batch", "speed" })
                Require(session.For(A).TryRemove(id), "Failed removal: " + id);
            Require(session.RecruitmentPrice(saved.Owner, saved.Type, 40) == 40 &&
                UnitPathTraits.GetEffectiveMovementDelay(saved.Id, saved.GlobalId, 3) == 3, "Permanent baseline lost.");
            return true;
        }

        private static bool CanRecruit() => CanRecruitFor(saved.Owner);
        private static unsafe bool CanRecruitFor(int owner)
        {
            var ids = new List<int>();
            GameUnitManagerAPI.Instance.GetAllUnits(ids, unitType: eChimps.CHIMP_TYPE_PEASANT);
            foreach (int id in ids)
            {
                if (!GameUnitManagerAPI.Instance.TryGetUnitById(id, out var u) || !UnitAccess.IsReallyAlive(u) ||
                    u->r_ControllableForPlayerId != owner) continue;
                int state = u->r_AIState;
                if (state != 4 && state != 5 && state != 106 && state != 109 && state != 110) return true;
            }
            return false;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int RecruitGold(IntPtr units, int type, int building, int player, int checkOnly);

        // Start checked the image hash. Verify the untouched instruction after the entry detour.
        private static unsafe void CheckPrice(eChimps type, int price, ManualLogSource log)
        {
            var players = GamePlayerManagerAPI.Instance;
            int owner = saved.Owner;
            Require(players.TryGetPlayerResourcesById(owner, out var r) && r != null && r->r_KeepId > 0, "Missing destination.");
            int destination = checked((int)r->r_KeepId);
            bool european = type == eChimps.CHIMP_TYPE_ARCHER;
            var address = image + (european ? 0x190CA0 : 0x1819D0);
            Require(Marshal.ReadByte(address) == 0xFF && Marshal.ReadByte(address, 1) == 0x25 &&
                Marshal.ReadInt32(address, european ? 6 : 10) == (european ? 0x55415441 : 0x24748948), "Unexpected recruitment detour.");
            var recruit = Marshal.GetDelegateForFunctionPointer<RecruitGold>(address);
            var units = image + 0x67E8400;
            Require(players.SetPlayerGold(owner, price - 1) &&
                recruit(units, (int)type, destination, owner, 1) == 0 && Marshal.ReadInt32(units, 0x650) == 1 &&
                players.GetPlayerGold(owner) == price - 1, "Underfunded check did not refuse cleanly.");
            Require(players.SetPlayerGold(owner, price), "Wallet reset failed.");
            int allowed = recruit(units, (int)type, destination, owner, 1);
            log.LogInfo($"{type} price={price} check={allowed} reason={Marshal.ReadInt32(units, 0x650)}");
            Require(allowed > 0 && players.GetPlayerGold(owner) == price, "Discounted check failed.");
        }

        private static IEnumerable<AutomationWait> Buy(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            const eChimps type = eChimps.CHIMP_TYPE_ARAB_SLINGER;
            var players = GamePlayerManagerAPI.Instance;
            yield return AutomationWait.Until("eligible peasant", () => run.InSimulation(mission, CanRecruit));
            int admitted = 0;
            using (UnitR3EventHooks.OnUnitTransition.Observable.Subscribe(e =>
            {
                if (e.Phase == EventHookPhase.Pre && e.PlayerOwnerId == saved.Owner && e.NextUnitType == type)
                    System.Threading.Interlocked.Increment(ref admitted);
            }))
            {
                int price = run.InSimulation(mission, () =>
                {
                    int full = APIShared.Recruitment.RecruitmentGold.Quote(saved.Owner, type);
                    Require(full > 0 && full % 2 == 0, "Invalid permanent Slinger price.");
                    var group = new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.Unit(type), owner: saved.Owner);
                    Require(GameEffects.Current.For(A).TryApply("half", EffectCatalog.RecruitmentGold, group, 0.5m),
                        "Slinger discount rejected.");
                    CheckPrice(type, full / 2, log);
                    return full / 2;
                });
                CheckHud(price, log);
                EngineInterface.GameAction(Enums.GameActionCommand.MakeTroop, 1, (int)type, 0);
                yield return run.WaitForTicks(mission, 40);
                run.InSimulation(mission, () =>
                {
                    int remaining = players.GetPlayerGold(saved.Owner);
                    log.LogInfo($"Slinger price={price} remaining={remaining} admitted={admitted}");
                    Require(admitted == 1 && remaining == 0, "Discounted recruitment did not settle once.");
                    Require(GameEffects.Current.For(A).TryRemove("half"), "Price cleanup failed.");
                    return true;
                });
            }
        }

        // Exercise the same participant callbacks as automatic MP repair on a single
        // live simulation. Capturing before deliberate divergence proves replacement.
        private static int RepairValues()
        {
            var runtime = typeof(GameEffects).Assembly.GetType("APIShared.Health.HealthRuntime", true);
            object Call(string method, params object[] args) =>
                runtime.GetMethod(method, System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Static).Invoke(null, args);
            var originalSession = GameEffects.Current;
            byte[] data = (byte[])Call("CaptureWorld");
            Require(data.Length > 0 && originalSession.For(A).TryRemove("gold") &&
                originalSession.RecruitmentPrice(saved.Owner, saved.Type, 40) == 40, "Failed to create divergent quote.");
            object replacement = Call("DecodeWorld", data, true);
            Call("CommitWorld", replacement);
            Call("AfterRepair");
            Require(GameEffects.Current == null, "Repaired state published before refresh.");
            return data.Length;
        }

        private static IEnumerable<AutomationWait> Values(AutomationRun run, ManualLogSource log)
        {
            var mission = run.CurrentMission;
            int bytes = run.InSimulation(mission, RepairValues);
            yield return run.WaitForTicks(mission, 3);
            Require(run.InSimulation(mission, () => GameEffects.Current != null &&
                GameEffects.Current.RecruitmentPrice(saved.Owner, saved.Type, 40) == 20), "Strict repair lost the discount.");
            log.LogInfo("Local effect resync participant restored divergent quote, bytes=" + bytes);
            // Starting gold is still arriving during the first month. Sample immediately
            // before the addition and at the following donation instruction (before debit).
            using (PlayerR3EventHooks.OnPlayerTaxIncome.Observable.Subscribe(e =>
            {
                if (e.PlayerId != saved.Owner || e.Phase != EventHookPhase.Pre) return;
                sampled = GamePlayerManagerAPI.Instance.GetPlayerGold(saved.Owner);
                income = e.Income;
            }))
            using (PlayerR3EventHooks.OnPlayerTaxExpenditure.Observable.Subscribe(e =>
            {
                if (e.PlayerId == saved.Owner && e.Phase == EventHookPhase.Pre)
                    credited = GamePlayerManagerAPI.Instance.GetPlayerGold(saved.Owner);
            }))
            {
                int before = run.InSimulation(mission, SeedMonth);
                for (int i = 0; i < 50; i++)
                {
                    yield return run.WaitForTicks(mission, 20);
                    if (run.InSimulation(mission, () => Settled(before, log))) yield break;
                }
            }
            Require(false, "Calendar did not settle.");
        }
    }
}
