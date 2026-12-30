using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Multiplayer;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    // ExtraFeatures and UnitLimit in real multiplayer: a dismount limited to one swordsman is pending on both peers, the client
    // loses its copy, and the native repair must cancel and refund the host's before it packs the world. Nothing may start
    // during the repair; afterwards both peers complete the same dismount.
    internal static unsafe class KnightRepairSteps
    {
        private const string Registration = "knight-repair";
        private const int Player = 1, Cost = 40, DelaySeconds = 2, SwordsmanLimit = 1;
        // MakeDesync at 1970: the checksum at tick 2000 opens the repair a few ticks later (see MoatRescueProbe).
        private const int SpawnTick = 1900, InjectTick = 1970, StartTick = 2001, DivergeTick = 2004, RestartTick = 2100, FinalTick = 2700;
        private static readonly (int Id, uint Global)[] Knights = new (int, uint)[2];
        private static MethodInfo triggerRepair;
        private static string fault, registrationFailure;
        private static bool active, passed, cancelled, repaired;
        private static int repairTick, goldBefore;
        private static object runtime;

        internal static void Install() => CrusaderLibrary.Instance.LibraryLoaded += RegisterBoundaries;

        internal static void Register()
        {
            Runner.Register("KnightRepair.HostSettings", _ => GameSteps.Do(SetHostSettings));
            Runner.Register("KnightRepair.Arm", _ => GameSteps.Do(Arm));
            Runner.Register("KnightRepair.Observe", Observe);
        }

        // ExtraFeatures registers with order 0, so -200 sees its state before the repair start and 200 after it.
        private static void RegisterBoundaries(CrusaderLibraryLoadContext context)
        {
            if (MultiplayerResyncEvents.TryRegister(FrameworkPlugin.Guid, "test-knight-before", () => Guarded(BeforeRepair), () => { },
                    out registrationFailure, order: -200))
                MultiplayerResyncEvents.TryRegister(FrameworkPlugin.Guid, "test-knight-after", () => Guarded(RepairStarted),
                    () => Guarded(RepairCompleted), out registrationFailure, order: 200);
        }

        private static object Settings(string guid)
        {
            Runner.Require(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(guid, out var info), guid + " is not installed");
            return Read(info.Instance, "Settings");
        }

        private static void Set(object model, string name, object value)
        {
            var property = model.GetType().GetProperty(name) ?? throw new StepFailure("no setting " + name);
            property.SetValue(model, value, null);
            Runner.Require(Equals(property.GetValue(model, null), value), name + " did not keep " + value);
        }

        private static void SetHostSettings()
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd, "settings change only outside missions");
            var extra = Settings("ExtraFeatures_Serp");
            Set(extra, "EnableMod", true);
            Set(extra, "EnableKnightDismount", true);
            Set(extra, "KnightTransformationGoldCost", Cost);
            Set(extra, "KnightTransformationDelaySeconds", DelaySeconds);
            var limits = Settings("UnitLimit_Serp");
            Set(limits, "EnableMod", true);
            Set(limits, "UnitLimits", "CHIMP_TYPE_SWORDSMAN=" + SwordsmanLimit);
        }

        private static void Arm()
        {
            Runner.Require(string.IsNullOrEmpty(registrationFailure) && MultiplayerResyncEvents.IsAvailable,
                "the repair observers were not registered: " + registrationFailure);
            triggerRepair = GameSteps.FindType("MakeDesync.Plugin")?.GetMethod("TryQueueAcceptance",
                BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string), typeof(int) }, null);
            Runner.Require(triggerRepair != null, "MakeDesync's repair trigger is unavailable");
            runtime = GameSteps.ResolveStatic("ExtraFeatures.KnightDismountRuntime::activeRuntime");
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, Registration, OnTick, out string reason), reason);
            Volatile.Write(ref active, true);
        }

        private static IEnumerable<Wait> Observe(Step step)
        {
            try { yield return new Until("the knight transformations around the native repair", () =>
                Volatile.Read(ref fault) != null || Volatile.Read(ref passed)); }
            finally { Volatile.Write(ref active, false); }
            Runner.Require(Volatile.Read(ref passed), Volatile.Read(ref fault) ?? "the knight probe was interrupted");
        }

        private static void Guarded(Action check)
        {
            if (!Volatile.Read(ref active) || Volatile.Read(ref fault) != null || passed) return;
            try { check(); }
            catch (Exception error) { Volatile.Write(ref fault, (error.GetBaseException()).Message); }
        }

        private static void OnTick(int tick) => Guarded(() =>
        {
            var mission = FrameworkPlugin.Missions.Current;
            if (tick == SpawnTick) Spawn(mission);
            if (tick == InjectTick && mission.IsHost == false)
                Runner.Require((bool)triggerRepair.Invoke(null, new object[] { "units", -1 }), "the client repair trigger refused");
            if (tick == StartTick)
            {
                Runner.Require(repairTick == 0, "the repair started before the dismount");
                goldBefore = Gold();
                StartDismounts();
                Runner.Require(Pending() == SwordsmanLimit && Gold() == goldBefore - Cost,
                    $"the limit must admit one paid dismount: pending={Pending()} gold={goldBefore}->{Gold()}");
            }
            if (tick == DivergeTick && mission.IsHost == false)
            {
                // Only the client drops its copy, unpaid: a divergence the repair has to settle.
                Cancel();
                Runner.Require(Pending() == 0 && repairTick == 0, "the client copy was not dropped before the repair");
            }
            if (tick == RestartTick)
            {
                Runner.Require(repaired, "no native repair completed");
                Runner.Require(Pending() == 0, "a transformation outlived the repair");
                StartDismounts();
                Runner.Require(Pending() == SwordsmanLimit, $"the dismount after the repair started {Pending()} times");
                Log(mission.SessionId, tick, "knight-restarted");
            }
            if (tick == FinalTick)
            {
                Runner.Require(Pending() == 0 && Count(eChimps.CHIMP_TYPE_SWORDSMAN) == 1 && Alive() == 1,
                    $"expected one dismounted knight: pending={Pending()} swordsmen={Count(eChimps.CHIMP_TYPE_SWORDSMAN)} knights={Alive()}");
                Log(mission.SessionId, tick, "knight-finished");
                Volatile.Write(ref passed, true);
            }
        });

        private static void Spawn(MissionContext mission)
        {
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && !GamePlayerManagerAPI.Instance.IsAIPlayer(Player),
                "the knights require the human host in real multiplayer");
            Runner.Require(Count(eChimps.CHIMP_TYPE_SWORDSMAN) == 0, "the player already has swordsmen");
            var tiles = GameTileManagerAPI.Instance;
            var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(Player);
            int made = 0;
            for (int radius = 8; radius < 30 && made < Knights.Length; radius++)
                for (int offset = -radius; offset <= radius && made < Knights.Length; offset += 3)
                {
                    int x = keep.X + offset, y = keep.Y + radius, tile = tiles.GetTileId(x, y);
                    if (tile <= 0 || !tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileBuildingId(tile) != 0) continue;
                    int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(Player, Player, x, y, tiles.GetTileHeight(tile),
                        eChimps.CHIMP_TYPE_KNIGHT));
                    Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit->r_GlobalId != 0, "a knight was not created");
                    Knights[made++] = (id, unit->r_GlobalId);
                }
            Runner.Require(made == Knights.Length, "no free ground for the knights near the keep");
            Runner.Require(GamePlayerManagerAPI.Instance.TryAddGood(Player, eGoods.STORED_GOLD, 10 * Cost), "the gold was not added");
        }

        private static void BeforeRepair()
        {
            Runner.Require(repairTick == 0 && SimulationTickEvents.TryGetCurrentTick(out repairTick) && repairTick > DivergeTick,
                $"the repair started at an unexpected tick {repairTick}");
            int expected = FrameworkPlugin.Missions.Current.IsHost == false ? 0 : SwordsmanLimit;
            Runner.Require(Pending() == expected, $"before the repair pending={Pending()}, expected {expected}");
            goldBefore = Gold();
        }

        private static void RepairStarted()
        {
            int refund = FrameworkPlugin.Missions.Current.IsHost == false ? 0 : Cost;
            Runner.Require(Pending() == 0 && Gold() == goldBefore + refund, $"not cancelled and refunded: pending={Pending()} gold={goldBefore}->{Gold()}");
            StartDismounts();
            Runner.Require(Pending() == 0, "a transformation started during the repair");
            cancelled = true;
        }

        private static void RepairCompleted()
        {
            Runner.Require(cancelled && Pending() == 0, "the repair completed without its start");
            repaired = true;
            Log(FrameworkPlugin.Missions.Current.SessionId, repairTick, "knight-repaired");
        }

        private static void Log(long session, int tick, string label) => AcceptLog.Info(
            $"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label={label} gold={Gold()} pending={Pending()} " +
            $"knights={Alive()} swordsmen={Count(eChimps.CHIMP_TYPE_SWORDSMAN)}");

        private static int Gold() => GamePlayerManagerAPI.Instance.GetPlayerGold(Player);
        private static int Pending() => ((IDictionary)Read(runtime, "pendingTransformations")).Count;

        private static int Alive()
        {
            int alive = 0;
            foreach (var (id, global) in Knights)
                if (UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit->r_GlobalId == global &&
                    unit->r_UnitChimp == eChimps.CHIMP_TYPE_KNIGHT && UnitAccess.IsReallyAlive(unit)) alive++;
            return alive;
        }

        private static int Count(eChimps type)
        {
            int count = 0;
            foreach (int id in UnitAccess.GetAllReallyAliveUnits())
                if (UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                    unit->r_ControllableForPlayerId == Player && unit->r_UnitChimp == type) count++;
            return count;
        }

        // What the transformation Chore runs on every peer.
        private static void StartDismounts()
        {
            // StartPendingBatch resolves the knight by its IDs and owner and reads the rest itself.
            var type = Method("CreateSnapshotFromUnit").ReturnType;
            var snapshots = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type));
            foreach (var (id, global) in Knights)
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit->r_GlobalId == global, "a test knight is gone");
                object snapshot = Activator.CreateInstance(type);
                type.GetField("UnitId").SetValue(snapshot, id);
                type.GetField("GlobalId").SetValue(snapshot, unchecked((int)global));
                type.GetField("OwnerPlayerId").SetValue(snapshot, Player);
                snapshots.Add(snapshot);
            }
            Method("StartPendingBatch").Invoke(runtime, new object[] { Player, 2, snapshots, false, "test" });
        }

        private static void Cancel() => Method("CancelAllPending").Invoke(runtime, new object[] { "test", false, false });

        private static MethodInfo Method(string name) => runtime.GetType().GetMethod(name,
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic) ?? throw new StepFailure("ExtraFeatures has no " + name);

        private static object Read(object owner, string member) => GameSteps.Read(owner.GetType(), owner, member, BindingFlags.Instance);
    }
}
