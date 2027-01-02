using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Modifiers;
using APIShared.Recruitment;
using APIShared.Buildings;
using APIShared.Costs;
using APIShared.Goods;
using APIShared.Multiplayer;
using SHCDESE.Interop;
using APIShared.Simulation;

namespace InGameTestFramework
{
    // Private managed data only. Do not touch the native checksum, queues or world.
    internal static class ModDriftProbe
    {
        private static bool client, mixed;
        private static volatile int latest;
        private static int value = 42, starts, commits, completions, repairedAt, stage;
        private static volatile string failure;
        private static volatile bool done;
        private static ResyncRegistration admission;

        internal static void Install(bool isClient, bool includeNative)
        {
            client = isClient;
            mixed = includeNative;
            Runner.Register("Paired.NativeWindow", NativeWindow);
            Runner.Register("Paired.ModDrift", Verify);
            SHCDESE.API.LowLevel.CrusaderLibrary.Instance.LibraryLoaded += _ => Register();
        }

        private static readonly EffectKey Training = new EffectKey(FrameworkPlugin.Guid, "drift-training");
        private static readonly EffectKey Archer = GameEffects.Unit(eChimps.CHIMP_TYPE_ARCHER);
        private static readonly EffectKey Mill = GameEffects.Building(eStructs.STRUCT_MILL);
        private static int checkedRepairs;
        private static readonly CustomGoodsInventory Fabric = new CustomGoodsInventory();
        private static PurchaseGood cloth;
        private static readonly ConstructionCostTarget Well = ConstructionCostTarget.FromStructure(eStructs.STRUCT_WELL);

        private static void ConfigureCosts()
        {
            var owner = Fabric.ForOwner(FrameworkPlugin.Guid);
            if (!owner.TryRegister("cloth", 100, out var item, out string why) ||
                !PurchaseCosts.TryOffer(owner, item, "Test cloth", out cloth) ||
                !PurchaseCosts.TryRegister(FrameworkPlugin.Guid, true, price =>
                {
                    if (price.Building.Equals(Well))
                    {
                        price.Set(nameof(eGoods.STORED_GOLD), price.Player == 1 ? 12 : 31);
                        price.Set(cloth.Key, 4);
                    }
                }, out why) ||
                !PurchaseCosts.TryRegister(FrameworkPlugin.Guid, false, price =>
                {
                    if (price.Unit == eChimps.CHIMP_TYPE_ARCHER) price.Set(cloth.Key, 6);
                }, out why))
                failure = why ?? "Custom goods setup failed.";
        }

        private static readonly EffectContext BuyWood = new EffectContext(EffectAxis.Good,
            GameEffects.Good(eGoods.STORED_WOOD_PLANKS)).And(EffectAxis.Trade, EffectContext.Buy);

        private static readonly EffectTarget Engines = new EffectTarget(domain: EffectDomain.Unit, owner: 1,
            type: GameEffects.Unit(eChimps.CHIMP_TYPE_CATAPULT));

        private static bool SeedEffects()
        {
            var handle = GameEffects.Current.For(Training);
            var troops = new EffectTarget(domain: EffectDomain.Unit, type: Archer, owner: 1);
            return handle.TryBatch(draft =>
                draft.TryApply("well-cloth", EffectCatalog.ConstructionCost,
                    new EffectTarget(domain: EffectDomain.Building, owner: 1).WithContext(
                        new EffectContext(EffectAxis.Material, cloth.Effect)), client ? 0.75m : 0.5m) &&
                draft.TryApply("archer-cloth", EffectCatalog.RecruitmentGoods, troops, client ? 1m : 0.5m) &&
                draft.TryApply("price", EffectCatalog.RecruitmentGold, troops, client ? 0.75m : 0.5m) &&
                draft.TryApply("healer", EffectCatalog.HealingGiven,
                    new EffectTarget(domain: EffectDomain.Unit, type: GameEffects.Unit(eChimps.CHIMP_TYPE_BEDOUIN_HEALER),
                        owner: 2), client ? 1m : .5m) &&
                draft.TryApply("recovery", EffectCatalog.HealingReceived, troops, client ? 0m : 2m) &&
                draft.TryApply("ammo-price", EffectCatalog.SiegeAmmoCost, Engines, client ? 1.2m : .8m) &&
                draft.TryApply("ammo-yield", EffectCatalog.SiegeAmmoAmount, Engines, client ? .5m : 2m) &&
                draft.TryApply("trade", EffectCatalog.MarketPrice,
                    new EffectTarget(EffectSubject.Player(1)).WithContext(BuyWood), client ? .75m : .5m) &&
                draft.TryApply("march", EffectCatalog.MovementSpeed, troops, 1.5m) &&
                draft.TryApply("flour", EffectCatalog.Production,
                    new EffectTarget(domain: EffectDomain.Building, type: Mill, owner: 1)
                        .WithContext(new EffectContext(EffectAxis.Output, GameEffects.Good(eGoods.STORED_FLOUR))), 1.25m) &&
                draft.TryApply("tax", EffectCatalog.TaxIncome, new EffectTarget(EffectSubject.Player(1)), 1.25m)) &&
                RecruitmentGold.Quote(1, eChimps.CHIMP_TYPE_ARCHER) == (client ? 30 : 20) &&
                RecruitmentGold.Quote(2, eChimps.CHIMP_TYPE_ARCHER) == 44;
        }

        private static void CheckEffects()
        {
            var current = GameEffects.Current;
            if (current == null) return;
            var archer = new EffectSubject(EffectDomain.Unit, 1, 1, 1, Archer, 1);
            var healer = new EffectSubject(EffectDomain.Unit, 4, 4, 4, GameEffects.Unit(eChimps.CHIMP_TYPE_BEDOUIN_HEALER), 2);
            if (current.Evaluate(healer, EffectCatalog.HealingGiven, 10) != 5 ||
                current.Evaluate(archer, EffectCatalog.HealingReceived, 10) != 20)
                throw new InvalidOperationException("Healing effects were not repaired.");
            var catapult = GameEffects.Unit(eChimps.CHIMP_TYPE_CATAPULT);
            var engine = new EffectSubject(EffectDomain.Unit, 2, 2, 2, catapult, 1);
            var other = new EffectSubject(EffectDomain.Unit, 3, 3, 3, catapult, 2);
            if (current.Evaluate(engine, EffectCatalog.SiegeAmmoCost, 10) != 8 ||
                current.Evaluate(engine, EffectCatalog.SiegeAmmoAmount, 20) != 40 ||
                current.Evaluate(other, EffectCatalog.SiegeAmmoCost, 10) != 10 ||
                current.Evaluate(other, EffectCatalog.SiegeAmmoAmount, 20) != 20)
                throw new InvalidOperationException("Repaired siege packages differ.");
            var mill = new EffectSubject(EffectDomain.Building, 1, 1, 1, Mill, 1);
            if (RecruitmentGold.Quote(1, eChimps.CHIMP_TYPE_ARCHER) != 20 || RecruitmentGold.Quote(2, eChimps.CHIMP_TYPE_ARCHER) != 44 ||
                PurchaseCosts.Construction(1, Well).Get(cloth.Key) != 2 ||
                PurchaseCosts.Construction(2, Well).Get(cloth.Key) != 4 ||
                PurchaseCosts.Construction(1, Well).Get(nameof(eGoods.STORED_GOLD)) != 12 ||
                PurchaseCosts.Construction(2, Well).Get(nameof(eGoods.STORED_GOLD)) != 31 ||
                PurchaseCosts.RecruitmentGoods(1, eChimps.CHIMP_TYPE_ARCHER).Get(cloth.Key) != 3 ||
                PurchaseCosts.RecruitmentGoods(2, eChimps.CHIMP_TYPE_ARCHER).Get(cloth.Key) != 6 ||
                current.Evaluate(EffectSubject.Player(1), EffectCatalog.MarketPrice, 76, BuyWood) != 38 ||
                current.Evaluate(EffectSubject.Player(2), EffectCatalog.MarketPrice, 76, BuyWood) != 76 ||
                current.Evaluate(archer, EffectCatalog.MovementSpeed, 4) != 6 ||
                current.Evaluate(mill, EffectCatalog.Production, 4) != 4 ||
                current.Evaluate(mill, EffectCatalog.Production, 4,
                    new EffectContext(EffectAxis.Output, GameEffects.Good(eGoods.STORED_FLOUR))) != 5 ||
                current.Evaluate(EffectSubject.Player(1), EffectCatalog.TaxIncome, 4) != 5)
            { failure = "Gameplay effects differ after repair " + completions; return; }
            checkedRepairs = completions;
            AcceptLog.Info($"EFFECT_REPAIR confirmed={checkedRepairs} ammo=40/8 otherAmmo=20/10 healGiven=5 healReceived=20 price=20 other=44 speed=6 flour=5 unspecified=4 tax=5 wood=38 otherWood=76 well=12/31 cloth=2/4 archerCloth=3/6");
        }

        private static void Register()
        {
            if (!mixed)
            {
                ConfigureCosts();
                if (failure != null) return;
                foreach (var key in new[] { EffectCatalog.ConstructionCost, EffectCatalog.RecruitmentGoods, EffectCatalog.Production, EffectCatalog.MarketPrice, EffectCatalog.RecruitmentGold,
                    EffectCatalog.HealingGiven, EffectCatalog.HealingReceived,
                    EffectCatalog.SiegeAmmoCost, EffectCatalog.SiegeAmmoAmount,
                    EffectCatalog.MovementSpeed, EffectCatalog.TaxIncome })
                    if (!GameplayEffects.TryEnable(key, out string error)) { failure = error; return; }
                if (!RecruitmentGold.TryRegister(FrameworkPlugin.Guid,
                    (payer, carrier, variant, current) => carrier == eChimps.CHIMP_TYPE_ARCHER && variant == null
                        ? (payer == 1 ? 40 : 44) : current, out string why)) { failure = why; return; }
                if (!GameEffects.Catalog.TryRegisterEffect(Training)) { failure = "Training registration failed."; return; }
            }
            byte[] Capture() => BitConverter.GetBytes(value);
            int Prepare(ReadOnlyMemory<byte> data) => BitConverter.ToInt32(data.ToArray(), 0);
            void Start()
            {
                starts++;
                if (stage != 1 && stage != 4 || starts != completions + 1 ||
                    value != (client ? (stage == 1 ? 43 : 45) : 42)) failure = "unexpected repair start";
            }
            void Complete()
            {
                completions++;
                if (!client)
                {
                    // Host census in 0x27960, FBCB9319. The shared native service checks the
                    // build and binding. Sample under its monitor, never write game memory.
                    var native = typeof(MultiplayerResync).Assembly.GetType("APIShared.Networking.NativeChoreContext");
                    var manager = native?.GetMethod("TryGetManager", BindingFlags.Static | BindingFlags.NonPublic);
                    object[] args = { 0L };
                    if (manager?.Invoke(null, args) is true)
                    {
                        int flags = 0;
                        for (int i = 0; i < 14; i++)
                            if (Marshal.ReadByte(new IntPtr((long)args[0]), 0x14D34C + i) != 0) flags |= 1 << i;
                        AcceptLog.Info($"MOD_DRIFT census={flags}");
                        if ((flags != 0) != mixed) failure = "unexpected native category result";
                    }
                    else failure = "no native repair census";
                }
                if (value != 42 || commits != completions || starts != completions ||
                    !SimulationTickEvents.TryGetCurrentTick(out repairedAt)) failure = "incorrect publication";
                AcceptLog.Info($"MOD_DRIFT repaired={completions} tick={repairedAt} value={value}");
                stage = completions == 1 ? 2 : 5;
            }
            if (!MultiplayerResync.TryRegister(FrameworkPlugin.Guid, "test-drift", 1, 4, Capture,
                Prepare, v => { value = v; commits++; }, out admission, out string reason,
                started: Start, completed: Complete, checkpoint: Capture, automatic: true))
            { failure = reason; return; }
            // Cross the old record and packet limits and exceed Int32 in aggregate declarations.
            // Leave room for 63 real providers plus our token in the 1024-record manifest.
            // The paired gameplay layout alone currently registers 26 providers.
            for (int i = 0; i < (mixed ? 260 : 960); i++)
                if (!MultiplayerResync.TryRegister(FrameworkPlugin.Guid, "padding-" + i, 1, 16 * 1024 * 1024,
                    () => Array.Empty<byte>(), b => b.Length, n => { }, out reason,
                    checkpoint: () => Array.Empty<byte>(), automatic: true))
                { failure = reason; return; }
            if (!SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "test-mod-drift", Tick, out reason))
                failure = reason;
        }

        private static void Tick(int tick)
        {
            if (done || failure != null || FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer != true) return;
            latest = tick;
            if (tick < 450) return;
            if (!admission.CanSimulate) { failure = "no admission"; return; }
            int age = tick - repairedAt;
            if (!mixed && completions > checkedRepairs && age >= 4) CheckEffects();
            if (stage == 0)
            {
                if (!mixed && (GameEffects.Current == null || !SeedEffects())) { failure = "Effect setup failed."; return; }
                if (!client) CheckGuards();
                Change(1, 43, tick);
            }
            else if (mixed && stage == 2)
            {
                if (age >= 1050)
                {
                    if (starts != 1 || commits != 1 || completions != 1 || value != 42) failure = "mixed repair repeated";
                    AcceptLog.Info($"MOD_DRIFT mixed tick={tick} repairs={completions} value={value}");
                    done = true;
                }
            }
            else if (stage == 2 && age < 850 && value == 42 && client) Change(2, 44, tick);
            else if (stage == 2 && age >= 850) Change(3, 42, tick);
            else if (stage == 3 && age >= 1650)
            {
                if (checkedRepairs != 1 || (client && !GameEffects.Current.For(Training).TryBatch(b => b.TryRemove("price") && b.TryRemove("trade") &&
                    b.TryRemove("healer") && b.TryRemove("recovery") &&
                    b.TryRemove("ammo-price") && b.TryRemove("ammo-yield"))))
                { failure = "First effect repair or second divergence failed."; return; }
                Change(4, 45, tick);
            }
            else if (stage == 5 && age >= 1050)
            {
                if (checkedRepairs != 2 || starts != 2 || commits != 2 || completions != 2 || value != 42) failure = "unexpected final state";
                AcceptLog.Info($"MOD_DRIFT final tick={tick} repairs={completions} value={value}");
                done = true;
            }
            if (stage == 1 && tick > 1800 || stage == 4 && age > 3000) failure = "automatic repair missing at " + tick;
        }

        // Challenge the real admission predicates without altering Steam membership
        // or overwriting live commands. Only the queue state reader is simulated.
        private static void CheckGuards()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var assembly = typeof(MultiplayerResync).Assembly;
            var native = assembly.GetType("APIShared.Networking.NativeChoreContext");
            object[] args = { 0L };
            if (native?.GetMethod("TryGetManager", flags)?.Invoke(null, args) is not true)
            { failure = "manager unavailable"; return; }
            var matches = assembly.GetType("APIShared.Multiplayer.MultiplayerResyncDataNativeRuntime")
                .GetMethod("NativeRosterMatches", flags);
            bool Matches(int mask) => (bool)matches.Invoke(null, new object[] { args[0], mask });
            var queue = native.GetMethod("HasFreeQueueSlot", flags, null,
                new[] { typeof(long), typeof(Func<IntPtr,int>), typeof(Func<IntPtr,byte>) }, null);
            int visited = 0;
            Func<IntPtr, int> cursor = Marshal.ReadInt32;
            Func<IntPtr, byte> occupied = address => { visited++; return 1; };
            bool free = (bool)queue.Invoke(null, new object[] { args[0], cursor, occupied });
            if (!Matches(6) || Matches(2) || Matches(14) || free || visited != 500) failure = "guard check failed";
            else AcceptLog.Info("MOD_DRIFT guards roster=two rejectedMasks=2,14 simulatedFullQueue=500");
        }

        private static IEnumerable<Wait> NativeWindow(Step step)
        {
            yield return new Until("first managed mismatch before native sample", () => latest >= 680);
            Runner.Require(client && mixed && latest < 780, "missed mixed repair window");
        }

        private static void Change(int next, int nextValue, int tick)
        {
            stage = next;
            if (client) value = nextValue;
            AcceptLog.Info($"MOD_DRIFT stage={stage} tick={tick} value={value}");
        }

        private static IEnumerable<Wait> Verify(Step step)
        {
            yield return new Until("expected repair count and stable continuation", () => done || failure != null);
            Runner.Require(failure == null && done, failure ?? "no completion");
        }
    }
}
