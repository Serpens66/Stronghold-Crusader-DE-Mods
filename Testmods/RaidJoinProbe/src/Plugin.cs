using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.IO;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Automation;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace RaidJoinProbe
{
    [BepInPlugin(Guid, "Raid Join Probe", "0.1.0")]
    [BepInDependency("APIShared_Serp", "0.87.0")]

    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "RaidJoinProbe_Serp";
        private const string Scenario = "raid-recruitment";

        private void Awake()
        {
            string path = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(path)) return;
            string[] lines = File.ReadAllLines(path);
            if (lines.Length != 2 || (lines[1] != Scenario && lines[1] != "raid-civil" && lines[1] != "raid-load" && lines[1] != "raid-legacy" && lines[1] != "raid-stress" && lines[1] != "raid-reservations") || !System.Guid.TryParseExact(lines[0], "N", out var id)) return;
            File.Delete(path);
            var log = Logger;
            var api = ApiShared.ForMod(Guid);
            api.WhenReady(_ =>
            {
                var test = new Fixture(log, id, lines[1]);

                api.Ui.TryPost(() => api.Automation.Start(id, test.Steps(), log, quitWhenDone: true));
            });
        }
    }

    internal sealed class Fixture
    {
        private readonly ManualLogSource log;
        private int owner, outpost, target, tickBase, joiner, group;
        private uint uid;
        private volatile string error;
        private volatile bool done;

        private IntPtr m;
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int Hire(IntPtr m,int type,int post,int owner,int test);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void Join(IntPtr m,int unit);
        private readonly string screenshot;
        internal Fixture(ManualLogSource log, System.Guid id, string scenario)
        {
            this.log = log;
            this.scenario = scenario;
            screenshot = Path.Combine(Path.GetTempPath(), "raid-" + id.ToString("N") + ".png");
        }

        internal IEnumerable<AutomationStep> Steps()
        {
            yield return new AutomationStep("start fixed Saladin skirmish", TimeSpan.FromSeconds(110), Start);
            yield return new AutomationStep("prepare raid", TimeSpan.FromSeconds(60), Prepare, missionBound: true);
            if (scenario == "raid-civil")
                yield return new AutomationStep("load civilian role remnants", TimeSpan.FromSeconds(110), run => RoundTrip(run, 115));
            if (scenario == "raid-reservations")
                yield return new AutomationStep("save and load reservations", TimeSpan.FromSeconds(110), run => RoundTrip(run, 10));
            if (scenario == "raid-load" || scenario == "raid-legacy")
            {
                yield return new AutomationStep("save and load training", TimeSpan.FromSeconds(110), run => RoundTrip(run, 78));
                if (scenario == "raid-load") yield return new AutomationStep("save and load conversion", TimeSpan.FromSeconds(110), run => RoundTrip(run, 102));
            }
            yield return new AutomationStep("observe recruit", TimeSpan.FromSeconds(260), Observe, missionBound: true);
            yield return new AutomationStep("leave test world", TimeSpan.FromSeconds(30), ReturnToMenu);
        }

        private IEnumerable<AutomationWait> Start(AutomationRun run)
        {
            using (var process = Process.GetCurrentProcess())
                foreach (ProcessModule module in process.Modules)
                    if (string.Equals(module.ModuleName, "CrusaderDE.dll", StringComparison.OrdinalIgnoreCase))
                    {
                        using (var hash = SHA256.Create())
                        using (var file = File.OpenRead(module.FileName))
                            Require(BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "") ==
                                "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2", "Unsupported CrusaderDE.dll");
                        m = module.BaseAddress;
                        break;
                    }
            Require(m != IntPtr.Zero, "Native module unavailable");
            var ai = new SkirmishAiSlot(AILords.SK_SALADIN)
            {
                Placement = new SkirmishSlotPlacement(1, 2),
                Aivs = new[] { new SkirmishAiv(variant: 2) },
                AivRotationDegrees = 0
            };
            var lords = new List<SkirmishAiSlot> { ai };
            if (scenario == "raid-stress")
            {
                lords.Add(new SkirmishAiSlot(AILords.SK_SULTAN) { Placement = new SkirmishSlotPlacement(2, 3),
                    Aivs = new[] { new SkirmishAiv(variant: 1) }, AivRotationDegrees = 0 });
                lords.Add(new SkirmishAiSlot(AILords.SK_WOLF) { Placement = new SkirmishSlotPlacement(3, 4),
                    Aivs = new[] { new SkirmishAiv(variant: 1) }, AivRotationDegrees = 0 });
            }
            return run.StartSkirmish(new SkirmishStartOptions("4spielerkarte.map", lords.ToArray())
            {
                Human = new SkirmishSlotPlacement(0, 1),
                PeaceTimeMinutes = 0, GameSpeed = 80, StartingGoods = SkirmishStartingGoods.Medium,
                AutosaveMinutes = 0, PrebuiltCastles = false, AutoTrade = false, ExtremeTroops = false
            });
        }

        private IEnumerable<AutomationWait> Prepare(AutomationRun run)
        {

            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            yield return AutomationWait.Until("briefing visible", () => MainViewModel.Instance.Show_HUD_Briefing);
            MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("briefing closed", () => !MainViewModel.Instance.Show_HUD_Briefing);
            yield return run.WaitForTicks(mission, 10);
            Director.instance.SetPausedState(true);
            var location = run.InSimulation(mission, FindOpponentKeep);
            outpost = PlaceOutpost(run, location.Item1, location.Item2, eMappers.MAPPER_OUTPOST_BEDOUIN);
            if (scenario == "raid-civil")
            {
                hut = PlaceOutpost(run,location.Item1,location.Item2,eMappers.MAPPER_WOODSMAN);
                second = PlaceOutpost(run,location.Item1,location.Item2,eMappers.MAPPER_WOODSMAN);
                third = PlaceOutpost(run,location.Item1,location.Item2,eMappers.MAPPER_WOODSMAN);
                armoury = PlaceOutpost(run, location.Item1, location.Item2, eMappers.MAPPER_ARMOURY);
                barracks = PlaceOutpost(run, location.Item1, location.Item2, eMappers.MAPPER_BARRACKS_STONE);
            }
            arab = PlaceOutpost(run, location.Item1, location.Item2, eMappers.MAPPER_OUTPOST_ARAB);
            guild = PlaceOutpost(run, location.Item1, location.Item2, eMappers.MAPPER_ENGINEERS_GUILD);
            if (scenario == "raid-reservations")
                tunnelGuild = PlaceOutpost(run, location.Item1, location.Item2, eMappers.MAPPER_TUNNELERS_GUILD);
            Require(run.InSimulation(mission, () =>
            {
                SpawnPeasants(location.Item1, location.Item2);
                return GamePlayerManagerAPI.Instance.SetPlayerGold(owner, 10000);
            }),
                "Could not fund the fixture.");
            Note($"fixture player={owner} outpost={outpost} bedouin");
            var door = run.InSimulation(mission, () => GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(1));
            for (int y = 8; y < 32 && target == 0; y += 3)
                for (int x = -24; x <= 24 && target == 0; x += 3)
                    if (GameTileManagerAPI.Instance.IsTileInsideMapBounds((int)door.X + x, (int)door.Y + y) &&
                        run.TrySpawnBuilding(mission, 1, (int)door.X + x, (int)door.Y + y,
                            eMappers.MAPPER_WOODSMAN, 0, out int id, out _)) target = id;
            if (scenario == "raid-stress")
            {
                // Test order inheritance separately from surviving the entire
                // approach to a defended keep. Place the replacement on the
                // route from Saladin, away from both starting garrisons.
                int mx = location.Item1 + ((int)door.X - location.Item1) / 3;
                int my = location.Item2 + ((int)door.Y - location.Item2) / 3;
                for (int dy = -9; dy <= 9 && alternate == 0; dy += 3)
                    for (int dx = -9; dx <= 9 && alternate == 0; dx += 3)
                    {
                        int x = mx + dx, y = my + dy;
                        if (Math.Max(Math.Abs(x - location.Item1), Math.Abs(y - location.Item2)) < 45 ||
                            Math.Max(Math.Abs(x - (int)door.X), Math.Abs(y - (int)door.Y)) < 60 ||
                            !GameTileManagerAPI.Instance.IsTileInsideMapBounds(x, y)) continue;
                        if (!run.TrySpawnBuilding(mission, 1, x, y, eMappers.MAPPER_WOODSMAN, 0,
                            out int replacement, out _)) continue;
                        alternate = replacement;
                        Note($"replacement={alternate} at={x},{y} origin={location.Item1},{location.Item2} defender={door.X},{door.Y}");
                    }
                Require(alternate > 0 && alternate != target, "replacement hut");
                Require(run.InSimulation(mission, () =>
                {
                    var players = GamePlayerManagerAPI.Instance;
                    return players.GetAILord(3) == Enums.AILords.SK_SULTAN && players.GetAILord(4) == Enums.AILords.SK_WOLF &&
                        players.SetPlayerGold(3, 100000) && players.SetPlayerGold(4, 100000);
                }), "missing lord profiles");
            }
            Require(target > 0 && owner == 2, "Required woodcutter or AI missing");
            Require(APIShared.Simulation.SimulationTickEvents.TryRegister(Plugin.Guid, "track", Tick, out string reason), reason);
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(
                new System.Numerics.Vector2(location.Item1, location.Item2 + 5));
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(400));
            Note("layout=" + screenshot);
            Require(run.TryCaptureScreenshot(screenshot, out string refusal), refusal);
            yield return AutomationWait.Until("layout captured", () => File.Exists(screenshot));
            Director.instance.SetEngineFrameRate(scenario == "raid-civil" || scenario == "raid-load" || scenario == "raid-legacy" || scenario == "raid-reservations" ? 8 : 250);
            Director.instance.SetPausedState(false);
        }

        private unsafe Tuple<int, int> FindOpponentKeep()
        {
            var players = GamePlayerManagerAPI.Instance;
            for (int player = 1; player <= GamePlayerManagerAPI.MAX_PLAYERS; player++)
                if (players.IsAIPlayer(player) && players.GetAILord(player) == Enums.AILords.SK_SALADIN)
                {
                    Require(owner == 0, "The fixture must contain one Saladin.");
                    owner = player;
                }
            Require(owner != 0, "The fixture AI is missing.");
            Require(players.TryGetPlayerResourcesById(owner, out var resources) && resources->r_TunnelersGuildId == 0,
                "The fixture AI has a Tunneler's Guild.");
            Require(BuildingAccess.TryGetById(players.GetPlayerKeepId(owner), out var keep, out _) &&
                keep->r_PlayerIdOwner == owner, "The fixture AI has no live keep.");
            return Tuple.Create((int)keep->r_TilePositionXBegin, (int)keep->r_TilePositionYBegin);
        }

        private int PlaceOutpost(AutomationRun run, int x, int y, eMappers type)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int dy = 8; dy <= 32; dy += 4)
                for (int dx = -24; dx <= 24; dx += 4)
                    if (tiles.IsTileInsideMapBounds(x + dx, y + dy) &&
                        run.TrySpawnBuilding(run.CurrentMission, owner, x + dx, y + dy, type,
                            0, out int id, out _))
                        return id;
            throw new InvalidOperationException("No legal Arabian outpost site near the fixture keep.");
        }

        private void SpawnPeasants(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            int requested = scenario == "raid-reservations" ? 26 : 20;
            int spawned = 0;
            for (int dy = 4; dy <= 24 && spawned < requested; dy += 2)
                for (int dx = -12; dx <= 12 && spawned < requested; dx += 2)
                {
                    if (!tiles.IsTileInsideMapBounds(x + dx, y + dy)) continue;
                    int tile = tiles.GetTileId(x + dx, y + dy);
                    if (!tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetChimpLayer()[tile] != 0) continue;
                    long id = GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, x + dx, y + dy,
                        tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_PEASANT);
                    if (id > 0) spawned++;
                }
            Require(spawned == requested, $"Expected {requested} disposable fixture peasants; spawned {spawned}.");
        }

        private int arab, guild, tunnelGuild;
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Resolve(IntPtr manager, int owner, int storage);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Assign(IntPtr manager, int unit, int group);
        private static readonly int[] roles = { 1, 4, 5, 18, 6, 7, 10, 22, 22, 16, 17, 19, 20, 11, 12, 13, 14, 15 };
        private readonly int[] recruits = new int[roles.Length], groups = new int[roles.Length];
        private readonly int[] storage = new int[roles.Length];

        private unsafe int StoredPosition(GameUnit* unit)
        {
            Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(owner, out var r), "resources");
            for (int k = 0; k < 300; k++)
                if (unit->r_TribeId != 0 && r->r_AITribeIdsByStorageRole[k] == unit->r_TribeId &&
                    r->r_AITribeGlobalIdsByStorageRole[k] == unit->N000000AF) return k;
            return -1;
        }

        private readonly uint[] globals = new uint[roles.Length];
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate void JoinSiege(IntPtr manager,int unit,int role);

        private unsafe int Create(int role)
        {
            bool slave = role == 5 || role == 11;
            bool engineer = role == 10 || role == 22;
            var type = engineer ? eChimps.CHIMP_TYPE_ENGINEER : slave ? eChimps.CHIMP_TYPE_ARAB_SLAVE :
                role == 12 ? eChimps.CHIMP_TYPE_ARAB_ASSASIN :
                role == 13 ? eChimps.CHIMP_TYPE_ARAB_HORSEMAN :
                role == 14 ? eChimps.CHIMP_TYPE_LADDERMAN :
                role == 15 ? eChimps.CHIMP_TYPE_TUNNELER : eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER;
            int slot = Marshal.GetDelegateForFunctionPointer<Hire>(m + 0x1819D0)(m + 0x67E8400,
                (int)type, engineer || role == 14 ? guild : role == 15 ? tunnelGuild :
                slave || role == 12 || role == 13 ? arab : outpost, owner, 0);
            Require(slot > 0, $"hire role={role}");
            Require(UnitAccess.TryGetById(GameUnitManagerAPI.Instance, slot, out var u, out _) &&
                u->r_AIState == 109 && u->r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT, "transition");
            if (role == 2 && scenario == "raid-legacy" && ageNow == 70)
            {
                // Simulate an older save with membership published before graduation.
                Marshal.GetDelegateForFunctionPointer<Assign>(m + 0x11D370)(m + 0x7CC6720, slot, group);
                u->r_AITribeRole = 2;
                Require(u->r_TribeId == group, "legacy membership");
            }
            else if (role == 6 || role == 7 || role == 22)
            {
                // Reproduce the ordering of 403DF / 405CF and 2EEBF. The engineer
                // controller writes role 22 only after assigning the member.
                int storage = role == 22 ? 165 : role == 6 ? 166 : 167;
                if (role != 22) u->r_AITribeRole = (ushort)role;
                int destination = Marshal.GetDelegateForFunctionPointer<Resolve>(m + 0x2BF10)(m + 0x404C950, owner, storage);
                Require(destination > 0 && destination < 4500, "missing native storage group");
                Marshal.GetDelegateForFunctionPointer<Assign>(m + 0x11D370)(m + 0x7CC6720, slot, destination);
                if (role == 22) u->r_AITribeRole = 22;
            }
            else if (role >= 10)
                Marshal.GetDelegateForFunctionPointer<JoinSiege>(m + 0x294B0)(m + 0x404C950, slot, role);
            else
                Marshal.GetDelegateForFunctionPointer<Join>(m + (role == 1 ? 0x291F0 : role == 4 ? 0x29430 :
                    role == 5 ? 0x29360 : 0x292F0))(m + 0x404C950, slot);
            Require(u->r_AITribeRole == role, "classifier");
            return slot;
        }

        private unsafe void CheckReservations(int age)
        {
            bool all = scenario == "raid-reservations";
            for (int i = 0; i < (all ? roles.Length : roles.Length - 5); i++)
            {
                if (age == 0) recruits[i] = Create(roles[i]);
                Require(UnitAccess.TryGetById(GameUnitManagerAPI.Instance, recruits[i], out var u, out _), "missing recruit");
                if (age == 0) { globals[i] = u->r_GlobalId; groups[i] = u->r_TribeId; }
                if (scenario == "raid-reservations")
                {
                    // Vanilla may retire the entire group at load. Its AI position
                    // and the identity of the recruit, not a recycled ID, must survive.
                    if (age == 0) storage[i] = StoredPosition(u);
                    Note($"slot age={age} role={roles[i]} id={recruits[i]} previous={storage[i]} current={StoredPosition(u)} group={u->r_TribeId}/{u->N000000AF}");
                    Require(storage[i] >= 0 && StoredPosition(u) == storage[i], "lost slot for role " + roles[i]);
                    if (age == 25) groups[i] = u->r_TribeId;
                }
                Require(GameTribeManagerAPI.Instance.TryGetTribeById(groups[i], out var tribe) &&
                    tribe->r_AliveState == AliveState.IsAlive && tribe->r_GlobalId == u->N000000AF &&
                    tribe->r_PlayerIdOwner == owner, "missing reservation");
                Note($"age={age} role={roles[i]} id={recruits[i]} type={u->r_UnitChimp} state={u->r_AIState} group={u->r_TribeId} n={tribe->r_UnitsInGroup}");
                Require(globals[i] == u->r_GlobalId && groups[i] == u->r_TribeId && groups[i] > 0 &&
                    u->r_AITribeRole == roles[i] && tribe->r_UnitsInGroup > 0, "reservation changed");
                Require(age < 34 ? u->r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT && u->r_SelectionAllowed == 0 :
                    u->r_UnitChimp == u->r_TransformIntoUnitOfType && u->r_SelectionAllowed != 0, "training phase");
            }
            byte* row = (byte*)m + owner * 0x583c;
            int defense = *(int*)(row + 0x379DEB8), siege = *(int*)(row + 0x379DEC0);
            int guards = *(int*)(row + 0x379E70C) + *(int*)(row + 0x379E714);
            int engineers = *(int*)(row + 0x379D978);
            Note($"age={age} defense={defense} siege={siege} guards={guards} siegeEngineers={engineers}");
            int ready = age < 34 ? 0 : 1;
            Require(defense == 2 * ready && siege == (all ? 11 : 6) * ready && guards == 2 * ready &&
                engineers == ready, "unexpected defense, guard or siege quota");
            if (all)
                for (int role = 11; role <= 15; role++)
                    Require(((int*)(row + 0x379D97C))[role-11] == ready, "specialist quota " + role);
            Require(groups[7] == groups[8] && GameTribeManagerAPI.Instance.TryGetTribeById(groups[7], out var crew) &&
                crew->r_UnitsInGroup == 2, "engineer reservations");
        }
        private readonly int[] riders = new int[3];

        private unsafe void Tick(int tick)
        {
            if (changing || done || error != null) return;
            try
            {
                var units = GameUnitManagerAPI.Instance;
                var tribes = GameTribeManagerAPI.Instance;
                byte* row = (byte*)m + owner * 0x583C;
                if (tickBase == 0)
                {
                    int eligible = 0;
                    foreach (ref var a in units.GetUnitsAsSpan())
                        if (a.r_ControllableForPlayerId == owner && a.r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT &&
                            a.r_AliveState == AliveState.IsAlive && a.r_TransformIntoUnitOfType == 0 &&
                            a.r_AIState != 4 && a.r_AIState != 5 && a.r_AIState != 109 &&
                            a.r_AIState != 110 && a.r_AIState != 106) eligible++;
                    if (eligible < (scenario == "raid-reservations" ? roles.Length + riders.Length : 18)) return;
                    tickBase = tick;
                }
                if (scenario == "raid-civil")
                {
                    ageNow = tick - tickBase;
                    CheckCivil(ageNow);
                    return;
                }
                if(tickBase==tick)
                {
                    for (int i = 0; i < riders.Length; i++) riders[i] = Create(2);
                    group = *(short*)(row + 0x379F7D8);
                    Require(group > 0, "missing raid slot");
                }
                int age = tick - tickBase;
                // The UI can observe play several ticks later, after graduation.
                if (verifyPaid)
                {
                    var current = Training();
                    int gold = GamePlayerManagerAPI.Instance.GetPlayerGold(owner);
                    Note($"paid load {savedTraining} -> {current} gold={savedGold}->{gold}");
                    Require(age == ageNow + 1 && savedTraining == current && savedGold == gold,
                        "paid order changed before first loaded update");
                    verifyPaid = false;
                }
                ageNow = age;
                if (age == 0 || age == 25 || age == 40) CheckReservations(age);
                if (age == 40 && scenario == "raid-reservations")
                {
                    group = *(short*)(row + 0x379F7D8);
                    Require(tribes.TryGetTribeById(group, out var raid) && raid->r_UnitsInGroup == 3 &&
                        *(int*)(row + 0x379DEBC) == 3, "reloaded raid count");
                }
                if (age == 25 || age == 40)
                    foreach (int id in riders)
                    {
                        Require(UnitAccess.TryGetById(units, id, out var r, out _), "missing seed rider");
                        Note($"age={age} rider={id} role={r->r_AITribeRole} group={r->r_TribeId} leader={r->r_TribeLeaderUnitId}");
                        Require(r->r_AITribeRole == 2 && (age == 25 ? !IsRaidMember(owner, r->r_TribeId, r->N000000AF) :
                            r->r_TribeId == group && IsRaidMember(owner, r->r_TribeId, r->N000000AF) &&
                            r->r_UnitChimp == eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER),
                            "lost raid role or membership");
                    }
                if (scenario == "raid-reservations" && age >= 40) { done = true; return; }
                if (scenario == "raid-stress")
                {
                    MonitorArmy(age);
                    if (age > 115 && reached) return;
                }
                if (age < 70) return;
                Require(tribes.TryGetTribeById(group, out var g), "missing raid");
                if (age == 70)
                {
                    Require(g->r_UnitsInGroup == 3 && group == *(short*)(row + 0x379F7D8), "seed raid");
                    int gold = GamePlayerManagerAPI.Instance.GetPlayerGold(owner);
                    joiner = Create(2);
                    if (scenario == "raid-load")
                    {
                        int remaining = GamePlayerManagerAPI.Instance.GetPlayerGold(owner);
                        Note($"purchase gold={gold}->{remaining}");
                        Require(remaining < gold, "no payment for test recruit");
                    }
                    Require(UnitAccess.TryGetById(units, joiner, out var recruit, out _), "missing recruit");
                    uid = recruit->r_GlobalId;
                    Require(BuildingAccess.TryGetById(target, out var hut, out _) && hut->r_PlayerIdOwner == 1, "hut");
                    // Issue one attack during training. Never reissue it from the test.
                    *(int*)(row + 0x379E6DC) = 100;
                    Require(tribes.AttackBuildingEx(group, target, (int)hut->r_GlobalId), "attack");
                }
                if (!UnitAccess.TryGetById(units, joiner, out var u, out _) || u->r_GlobalId != uid)
                    throw new InvalidOperationException($"lost identity age={age} slot={joiner}/{uid} last={lastObserved}");
                if (age >= 105 && (age % 100 == 0 || lastHealth != u->r_CurrentHealth || u->r_AIState == 107))
                {
                    lastHealth = u->r_CurrentHealth;
                    lastObserved = $"age={age} at={u->r_CurrentTilePositionX},{u->r_CurrentTilePositionY} hp={lastHealth} state={u->r_AIState} group={u->r_TribeId} target={g->N00000580 >> 16}";
                    Note("tracking " + lastObserved);
                }
                int count = *(int*)(row + 0x379DEBC);
                if (age == 70 || age == 78 || age == 79 || age == 100 || (age >= 102 && age <= 105) || age == 115 || u->r_AIState == 107)
                    Note($"age={age} id={joiner}/{uid} type={u->r_UnitChimp} state={u->r_AIState} role={u->r_AITribeRole} " +
                         $"life={u->r_AliveState} timer={u->r_TimeSinceDeathTicker} tribe={u->r_TribeId}/{u->N000000AF} leader={u->r_TribeLeaderUnitId} quota={count} n={g->r_UnitsInGroup} target={target}");
                if (age == 100 && scenario != "raid-legacy")
                    Require(u->r_AIState == 109 && u->r_TribeId != group && count == 3 && g->r_UnitsInGroup == 3, "training phase");
                if (age == 105 || age == 115)
                    Require(u->r_UnitChimp == eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER && u->r_TribeId == group &&
                        u->r_AIState == 101 && count == 4 && g->r_UnitsInGroup == 4, "inherited order");
                if (age > 115 && u->r_AIState == 107 && u->r_TribeId == group && (g->N00000580 >> 16) == target)
                {
                    reached = true;
                    if (scenario != "raid-stress") done = true;
                }
                Require(age < 2400, "late rider failed to reach attack state");
            }
            catch (Exception e) { error = e.ToString(); }
        }

        private readonly Dictionary<uint, int> seenTraining = new Dictionary<uint, int>();
        private readonly int[] trained = new int[5], observed = new int[5];
        private readonly Dictionary<uint, int> ready = new Dictionary<uint, int>();
        private uint casualty, lostPost;
        private int victim, alternate, completedRaids;

        // State 109 also converts peasants into workers. A stale role alone
        // does not establish a military hire. Cover the recruitable troops here.
        private static bool IsTroop(eChimps type) =>
            type >= eChimps.CHIMP_TYPE_ARCHER && type <= eChimps.CHIMP_TYPE_KNIGHT ||
            type == eChimps.CHIMP_TYPE_MONK || type == eChimps.CHIMP_TYPE_ENGINEER ||
            type == eChimps.CHIMP_TYPE_LADDERMAN || type == eChimps.CHIMP_TYPE_TUNNELER ||
            type >= eChimps.CHIMP_TYPE_ARAB_BOW && type <= eChimps.CHIMP_TYPE_ARAB_GRENADIER ||
            type >= eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER && type <= eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER;

        private readonly Dictionary<uint, eChimps> expectedTypes = new Dictionary<uint, eChimps>();
        private readonly Dictionary<uint, int> firstSeen = new Dictionary<uint, int>();

        private static unsafe bool IsRaidMember(int owner, ushort group, uint global)
        {
            var tribes = GameTribeManagerAPI.Instance;
            if (group == 0 || !tribes.TryGetTribeById(group, out GameTribe* t) || t == null ||
                t->r_AliveState != AliveState.IsAlive || t->r_PlayerIdOwner != owner || t->r_GlobalId != global) return false;
            for (var slot = AITribeStorageRole16.HarassmentCombat0; slot <= AITribeStorageRole16.HarassmentCombat5; slot++)
                if (tribes.TryGetAITribeStorageRole(owner, slot, out ushort id, out uint key) &&
                    id == group && key == global) return true;
            return false;
        }

        private int hut, second, third, armoury, barracks, european;
        private uint europeanGlobal;
        private readonly uint[] workerGlobals = new uint[3];
        private bool legacyPrepared;
        private readonly int[] workers = new int[3];
        private readonly uint[] paid = new uint[14];
        private int[] team = new int[14];
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void AddJob(IntPtr m,int building,int unit,int index);
        private unsafe GameUnit* CivilUnit(int id)
        {
            Require(UnitAccess.TryGetById(id, out var u, out _) && u->r_ControllableForPlayerId==owner,"missing fixture unit");
            return u;
        }
        private unsafe int Size(int g)
        {
            Require(GameTribeManagerAPI.Instance.TryGetTribeById(g,out var tr)&&tr->r_PlayerIdOwner==owner&&tr->r_AliveState==AliveState.IsAlive,"missing group "+g);
            return tr->r_UnitsInGroup;
        }
        private unsafe void CheckCivil(int age)
        {
            var p=GamePlayerManagerAPI.Instance;
            var t=GameTribeManagerAPI.Instance;
            byte* row=(byte*)m+owner*0x583C;
            var door=p.GetPlayerKeepDoorPosition(1);
            if(age==0)
            {
                for(int i=0;i<team.Length;i++)
                {
                    int role=i==0?17:i==1?6:i==2?7:i==3?16:18;
                    int gold=p.GetPlayerGold(owner);
                    int id=Marshal.GetDelegateForFunctionPointer<Hire>(m+0x1819D0)(m+0x67E8400,(int)eChimps.CHIMP_TYPE_ARAB_BOW,arab,owner,0);
                    Require(id>0,"hire "+i);
                    team[i]=id;
                    var u=CivilUnit(id);
                    paid[i]=u->r_GlobalId;
                    Require(u->r_AIState==109,"training expected");
                    if(role==6||role==7)
                    {
                        u->r_AITribeRole=(ushort)role;
                        int g=Marshal.GetDelegateForFunctionPointer<Resolve>(m+0x2BF10)(m+0x404C950,owner,role==6?166:167);
                        Marshal.GetDelegateForFunctionPointer<Assign>(m+0x11D370)(m+0x7CC6720,id,g);
                    }
                    else Marshal.GetDelegateForFunctionPointer<JoinSiege>(m+0x294B0)(m+0x404C950,id,role);
                    Note($"paid id={id}/{u->r_GlobalId} role={role} state={u->r_AIState} group={u->r_TribeId} gold={gold}->{p.GetPlayerGold(owner)}");
                }
            }
            if(age==3)
            {
                for(int i=0;i<3;i++)
                {
                    var u=CivilUnit(team[i]);
                    int pre=u->r_AIState;
                    bool moved=t.MoveTo(u->r_TribeId,(int)door.X,(int)door.Y);
                    Require(u->r_AIState==109 && u->r_TimeSinceDeathTicker==3,"group interrupted training");
                    Note($"move role={u->r_AITribeRole} id={team[i]} before={pre} after={u->r_AIState} resume={u->r_ResumeAIState} move={moved} timer={u->r_TimeSinceDeathTicker}");
                }
            }
            if(age==4)
            {
                Require(*(int*)(row+0x379E6D4)==14,"training quota after group move");
                int index=0;
                foreach(int h in new[]{hut,second,third})
                {
                    Require(BuildingAccess.TryGetById(h,out var b,out _) && b->r_AliveState==AliveState.IsAlive &&
                        b->r_PlayerIdOwner==owner && b->r_BuildingType==eStructs.STRUCT_WOODCUTTERS_HUT &&
                        *(short*)((byte*)m+0x64CCBB0+h*0x32C+0x1FA)==0,"need a vacant wood hut");
                    // Isolate the hiring boundary even if the group guard already worked.
                    var interrupted=CivilUnit(team[index]);
                    interrupted->r_AIState=101;
                    int id=Marshal.GetDelegateForFunctionPointer<Hire>(m+0x190B30)(m+0x67E8400,(int)eChimps.CHIMP_TYPE_WOODCUTTER,h,owner,0);
                    Require(id>0 && Array.IndexOf(team,id)<0 && interrupted->r_AIState==109,"worker stole a paid slot");
                    workers[index++]=id;
                    Marshal.GetDelegateForFunctionPointer<AddJob>(m+0xB62D0)(m+0x64CCBB0,h,id,0);
                    Note($"worker={id} trainee={interrupted->r_GlobalId}");
                }
                var first=CivilUnit(team[0]);
                first->r_AIState=101;
                int next=Marshal.GetDelegateForFunctionPointer<Hire>(m+0x1819D0)(m+0x67E8400,(int)eChimps.CHIMP_TYPE_ARAB_BOW,arab,owner,0);
                Require(next>0 && Array.IndexOf(team,next)<0 && Array.IndexOf(workers,next)<0 && first->r_AIState==109,"second military purchase reused a trainee");
            }
            if (age == 5)
            {
                // Check the European buyer even if this AI has no bow stock.
                // A failed purchase must also leave every paid reservation intact.
                int[] states = {0, 101, 103, 120, 122};
                for (int i = 0; i < states.Length; i++)
                    CivilUnit(team[i])->r_AIState = (ushort)states[i];
                int eu = Marshal.GetDelegateForFunctionPointer<Hire>(m + 0x190CA0)(
                    m + 0x67E8400, (int)eChimps.CHIMP_TYPE_ARCHER, 0, owner, 0);
                Require(eu == 0 || (Array.IndexOf(team, eu) < 0 && Array.IndexOf(workers, eu) < 0), "European double purchase");
                for (int i = 0; i < states.Length; i++)
                {
                    var protectedUnit = CivilUnit(team[i]);
                    Require(protectedUnit->r_AIState == 109 && protectedUnit->r_TimeSinceDeathTicker == age &&
                        protectedUnit->r_TransformIntoUnitOfType == eChimps.CHIMP_TYPE_ARAB_BOW, "unprotected order " + states[i]);
                }
                Note($"European buyer={eu} protectedStates={string.Join(",", states)}");
            }
            if (age >= 10 && age <= 28 && european == 0 &&
                BuildingAccess.TryGetById(armoury, out var store, out _) && store->r_AliveState == AliveState.IsAlive &&
                BuildingAccess.TryGetById(barracks, out var quarters, out _) && quarters->r_AliveState == AliveState.IsAlive)
            {
                if (p.GetGoodAmount(owner, eGoods.STORED_BOWS) < 1)
                    p.TryAddGood(owner, eGoods.STORED_BOWS, 2);
                int bows = (int)p.GetGoodAmount(owner, eGoods.STORED_BOWS);
                if (bows > 0)
                {
                    var first = CivilUnit(team[0]);
                    first->r_AIState = 101;
                    int gold = p.GetPlayerGold(owner);
                    european = Marshal.GetDelegateForFunctionPointer<Hire>(m + 0x190CA0)(
                        m + 0x67E8400, (int)eChimps.CHIMP_TYPE_ARCHER, 0, owner, 0);
                    Require(european > 0 && Array.IndexOf(team, european)<0 && Array.IndexOf(workers, european)<0 &&
                        first->r_AIState == 109 && p.GetGoodAmount(owner, eGoods.STORED_BOWS)==bows-1 &&
                        p.GetPlayerGold(owner)<gold, "positive European purchase");
                    var archer = CivilUnit(european);
                    europeanGlobal = archer->r_GlobalId;
                    Require(archer->r_AIState == 109 && archer->r_TransformIntoUnitOfType == eChimps.CHIMP_TYPE_ARCHER,
                        "European training");
                    Marshal.GetDelegateForFunctionPointer<Join>(m + 0x291F0)(m + 0x404C950, european);
                    Require(t.MoveTo(archer->r_TribeId, (int)door.X, (int)door.Y) && archer->r_AIState == 109,
                        "European order guard");
                    Note($"European paid id={european}/{europeanGlobal} age={age} bows={bows}->{bows-1} gold={gold}->{p.GetPlayerGold(owner)}");
                }
            }
            if (age == 70)
            {
                Require(european > 0, "European fixture needs a live bow storage");
                var archer = CivilUnit(european);
                Require(archer->r_GlobalId == europeanGlobal && archer->r_SelectionAllowed != 0 &&
                    archer->r_UnitChimp == eChimps.CHIMP_TYPE_ARCHER, "European conversion");
                Note("European ready=" + europeanGlobal);
            }
            if(age==40)
            {
                for(int i=0;i<team.Length;i++)
                {
                    var soldier=CivilUnit(team[i]);
                    Require(soldier->r_GlobalId==paid[i] && soldier->r_SelectionAllowed!=0 &&
                        soldier->r_UnitChimp==eChimps.CHIMP_TYPE_ARAB_BOW,"lost paid troop "+i);
                }
                Require(*(int*)(row+0x379D994)==1 && *(int*)(row+0x379E70C)==1 &&
                    *(int*)(row+0x379E714)==1,"ready quotas");
                Note("protected paid=14 cover=1 guard6=1 guard7=1");
            }
            if(age==111)
            {
                for(int i=0;i<workers.Length;i++)
                {
                    var worker=CivilUnit(workers[i]);
                    Require(worker->r_UnitChimp==eChimps.CHIMP_TYPE_WOODCUTTER && worker->r_TribeId==0 && worker->r_SelectionAllowed==0,"worker");
                    worker->r_AITribeRole=(ushort)(i==0?17:i+5);
                }
                for(int i=4;i<14;i++) CivilUnit(team[i])->r_AITribeRole=(ushort)(i<11?6:7);
            }
            if(age==113)
            {
                foreach(int i in new[]{1,2})
                {
                    var worker=CivilUnit(workers[i]);
                    int g=Marshal.GetDelegateForFunctionPointer<Resolve>(m+0x2BF10)(m+0x404C950,owner,165+i);
                    int count=*(int*)(row+(i==1?0x379E70C:0x379E714));
                    Require(Size(g)<count-(i==1?5:1),"need real refill deficit");
                    Marshal.GetDelegateForFunctionPointer<Join>(m+(i==1?0x3E070:0x3D840))(m+0x404C950,owner);
                    Note($"refill role={5+i} count={count} size={Size(g)} worker={worker->r_TribeId} roleAfter={worker->r_AITribeRole}");
                    Require(Size(g)==count && worker->r_TribeId==0 && worker->r_AITribeRole==0,"civilian in guard");
                }
                Require(*(int*)(row+0x379D994)==1,"worker inflated cover");
            }
            if (age >= 135 && legacyPrepared)
            {
                for (int i=0; i<workers.Length; i++)
                {
                    var w = CivilUnit(workers[i]);
                    Require(w->r_GlobalId==workerGlobals[i] && w->r_UnitChimp==eChimps.CHIMP_TYPE_WOODCUTTER &&
                        w->r_AITribeRole==0 && w->r_TribeId==0 && w->r_SelectionAllowed==0, "legacy worker "+i);
                }
                Note("legacy workers clean=3");
                done=true;
            }
        }
        private unsafe void MonitorArmy(int age)
        {
            if (age == 71)
            {
                victim = Create(2);
                Require(UnitAccess.TryGetById(victim, out var u, out _), "second trainee");
                casualty = u->r_GlobalId;
                Require(BuildingAccess.TryGetById(outpost, out var b, out _), "recruitment building");
                lostPost = b->r_GlobalId;
            }
            if (age == 78)
            {
                Require(UnitAccess.TryGetById(victim, out var u, out _) && u->r_GlobalId == casualty &&
                    u->r_AIState == 109 && GameUnitManagerAPI.Instance.DeleteUnitSafe(victim), "remove training unit");
                Require(GameBuildingManagerAPI.Instance.DeleteBuildingSafe(outpost), "remove recruitment post");
                Require(BuildingAccess.TryGetById(alternate, out var b, out _) &&
                    GameTribeManagerAPI.Instance.AttackBuildingEx(group, alternate, (int)b->r_GlobalId), "superseding order");
                target = alternate;
                Note($"casualty={casualty} removedPost={lostPost} newTarget={target}");
            }
            if (age == 115)
            {
                Require(!UnitAccess.TryGetById(victim, out var u, out _) || u->r_GlobalId != casualty ||
                    !UnitAccess.IsReallyAlive(u), "casualty still present");
                Require(!BuildingAccess.TryGetById(outpost, out var b, out _) || b->r_GlobalId != lostPost ||
                    b->r_AliveState != AliveState.IsAlive, "post still present");
            }
            // A group order can overwrite 109 in the very tick of the purchase.
            foreach (ref var unit in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
            {
                int player = unit.r_ControllableForPlayerId;
                if (player < 2 || player > 4 || unit.r_AliveState != AliveState.IsAlive) continue;
                if (unit.r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT && unit.N0000026E == 1 &&
                    unit.UnknownRelevant2_2 == 1 && IsTroop(unit.r_TransformIntoUnitOfType) && unit.r_AIState == 101)
                    throw new InvalidOperationException($"unprotected order age={age} id={unit.r_GlobalId} role={unit.r_AITribeRole}");
                if (seenTraining.ContainsKey(unit.r_GlobalId) && unit.r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT &&
                    unit.r_AIState == 109 && unit.r_TransformIntoUnitOfType != expectedTypes[unit.r_GlobalId])
                    throw new InvalidOperationException($"training target overwritten age={age} id={unit.r_GlobalId}");
                if (unit.r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT && unit.r_AIState == 109 && unit.r_AITribeRole > 0 &&
                    unit.r_AITribeRole <= 22 && unit.r_TransformIntoUnitOfType != 0 && !seenTraining.ContainsKey(unit.r_GlobalId))
                {
                    if (!IsTroop(unit.r_TransformIntoUnitOfType))
                    {
                        if (unit.r_TimeSinceDeathTicker < 8)
                            Note($"civilian age={age} id={unit.r_GlobalId} role={unit.r_AITribeRole} target={unit.r_TransformIntoUnitOfType} selectable={unit.r_SelectionAllowed}");
                        continue;
                    }
                    expectedTypes[unit.r_GlobalId] = unit.r_TransformIntoUnitOfType;
                    seenTraining.Add(unit.r_GlobalId, player);
                    firstSeen[unit.r_GlobalId] = age;
                    observed[player]++;
                }
                else if (unit.r_SelectionAllowed != 0 && unit.r_UnitChimp != eChimps.CHIMP_TYPE_PEASANT &&
                    seenTraining.TryGetValue(unit.r_GlobalId, out var source))
                {
                    Require(player == source, "owner changed");
                    Require(unit.r_UnitChimp == expectedTypes[unit.r_GlobalId], "unexpected graduate " + unit.r_GlobalId);
                    if (unit.r_AITribeRole == 2 && !IsRaidMember(player, unit.r_TribeId, unit.N000000AF))
                    {
                        if (!ready.TryGetValue(unit.r_GlobalId, out int since)) ready.Add(unit.r_GlobalId, age);
                        else Require(age - since < 16, $"raid orphan {unit.r_GlobalId} at {age}");
                        continue;
                    }
                    if (unit.r_AITribeRole == 2) completedRaids++;
                    trained[player]++;
                    seenTraining.Remove(unit.r_GlobalId);
                    ready.Remove(unit.r_GlobalId);
                }
            }
            if (age % 4000 == 0)
                Note($"long age={age} observed={string.Join(",", observed)} converted={string.Join(",", trained)} raids={completedRaids}");
            if (age == 24000)
            {
                foreach (var pending in seenTraining)
                {
                    bool found = false;
                    foreach (ref var u in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
                    {
                        if (u.r_GlobalId != pending.Key) continue;
                        found = true;
                        int elapsed = age - firstSeen[pending.Key];
                        Note($"remaining id={pending.Key} expected={expectedTypes[pending.Key]} age={elapsed} owner={pending.Value} life={u.r_AliveState} type={u.r_UnitChimp} state={u.r_AIState} role={u.r_AITribeRole} group={u.r_TribeId} selectable={u.r_SelectionAllowed}");
                        Require(u.r_AliveState != AliveState.IsAlive || elapsed < 64,
                            "stalled recruit " + pending.Key);
                        break;
                    }
                    if (!found) Note($"removed id={pending.Key} owner={pending.Value} start={firstSeen[pending.Key]}");
                }
                Require(trained[2] >= 16 && trained[3] > 0 && trained[4] > 0 && completedRaids >= 4, "insufficient AI activity");
                Require(reached, "no attack on replacement target");
                done = true;
            }
        }

        private long lastHealth = -1;
        private string lastObserved;
        private bool reached;
        private readonly string scenario;
        private volatile int ageNow;
        private volatile bool changing;

        private volatile bool verifyPaid;
        private string savedTraining;
        private int savedGold;
        private unsafe string Training()
        {
            Require(UnitAccess.TryGetById(GameUnitManagerAPI.Instance, joiner, out var u, out _) &&
                u->r_GlobalId == uid && u->r_ControllableForPlayerId == owner && u->r_AITribeRole == 2 &&
                u->r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT && u->r_TribeId != group &&
                u->r_TransformIntoUnitOfType == eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER, "lost paid order");
            if (u->r_AliveState == AliveState.IsAlive)
                Require(u->r_AIState == 109 && u->r_TimeSinceDeathTicker > 0 && u->N0000026E == 1 &&
                    u->UnknownRelevant2_2 == 1 && u->r_IsKilledByProjectile == 0 && u->r_SelectionAllowed == 0,
                    "invalid training flags");
            return $"{uid}/{u->r_AliveState}/{u->r_AIState}/{u->r_TimeSinceDeathTicker}/" +
                $"{u->N0000026E}/{u->UnknownRelevant2_2}/{u->r_IsKilledByProjectile}/{u->r_SelectionAllowed}";
        }

        private unsafe bool CheckPhase(int expected)
        {
            if (expected == 115)
            {
                for (int i=0; i<workers.Length; i++)
                {
                    var w = CivilUnit(workers[i]);
                    Require(w->r_UnitChimp == eChimps.CHIMP_TYPE_WOODCUTTER && w->r_TribeId==0,"legacy prerequisite");
                    workerGlobals[i] = w->r_GlobalId;
                    if (i == 0)
                    {
                        // Construct the legacy physical membership before assigning
                        // its stale role, so this is not a guard-refill test.
                        w->r_AITribeRole = 0;
                        int oldGroup = CivilUnit(team[0])->r_TribeId;
                        Require(oldGroup > 0 && GameTribeManagerAPI.Instance.AssignUnit(oldGroup, workers[i]) &&
                            w->r_TribeId == oldGroup, "legacy group prerequisite");
                        Note($"legacy attached={workers[i]} group={oldGroup}");
                    }
                    w->r_AITribeRole = (ushort)(i==0 ? 17 : i+5);
                }
                legacyPrepared = true;
                return true;
            }
            if (expected == 10)
            {
                CheckReservations(ageNow);
                return ageNow < 25;
            }
            Require(UnitAccess.TryGetById(GameUnitManagerAPI.Instance, joiner, out var u, out _) &&
                u->r_GlobalId == uid && u->r_AITribeRole == 2, "lost recruit identity");
            Require(GameTribeManagerAPI.Instance.TryGetTribeById(group, out var g), "lost raid");
            if (scenario == "raid-load")
            {
                savedTraining = Training();
                savedGold = GamePlayerManagerAPI.Instance.GetPlayerGold(owner);
            }
            Note($"archive age={ageNow} id={uid} life={u->r_AliveState} type={u->r_UnitChimp} state={u->r_AIState} group={u->r_TribeId} count={g->r_UnitsInGroup}");
            return u->r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT &&
                (expected == 102 ? u->r_AliveState == AliveState.Unknown : u->r_AIState == 109);
        }

        private IEnumerable<AutomationWait> RoundTrip(AutomationRun run, int at)
        {
            var mission = run.CurrentMission;
            yield return AutomationWait.Until("requested training phase", () => ageNow >= at || error != null);
            Require(error == null, error);
            Director.instance.SetPausedState(true);
            yield return AutomationWait.Until("safe save", () => Director.instance.SafeToSave());
            Director.instance.FinishedSaving();
            Require(run.InSimulation(mission, () => CheckPhase(at)), "missed requested phase " + at);
            string path = Path.Combine(ConfigSettings.GetSavesPath(), "SerpAcceptance-" + System.Guid.NewGuid().ToString("N") + ".sav");
            Require(!File.Exists(path), "save path occupied");
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int x = -1, y = -1;
            GameMap.instance.getRotationCentre(ref x, ref y);
            Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, x, y, false, false, false), "save failed");
            Note("saved " + path);
            changing = true;
            foreach (var wait in ReturnToMenu(run)) yield return wait;
            verifyPaid = scenario == "raid-load";
            changing = false;
            foreach (var wait in run.LoadSave(path)) yield return wait;
            var loaded = run.CurrentMission;
            Require(loaded.IsSave && loaded.SessionId != mission.SessionId, "missing new session");
            yield return run.WaitForPlayState(loaded);
            if (scenario == "raid-load")
            {
                yield return AutomationWait.Until("first loaded training tick", () => !verifyPaid || error != null);
                Require(error == null, error);
            }
            Note($"loaded age={ageNow} session={loaded.SessionId}");
            File.Delete(path);
            Director.instance.SetEngineFrameRate(at == 115 || at == 102 || scenario == "raid-legacy" || scenario == "raid-reservations" ? 250 : 8);
            Director.instance.SetPausedState(false);
        }

        private IEnumerable<AutomationWait> Observe(AutomationRun run)
        {
            yield return AutomationWait.Until("track recruit", () => done || error != null);
            Require(error == null, error);
        }

        private static IEnumerable<AutomationWait> ReturnToMenu(AutomationRun run)
        {
            var view = MainViewModel.Instance;
            view.HUDIngameMenu.restartSkirmishMapInfo = null;
            view.HUDmain.InGameOptions(null, null);
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonIngameMenuCommand.Execute("6");
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonConfirmationCommand.Execute("1");
            yield return AutomationWait.Until("main menu", () => run.CurrentMission == null &&
                FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu);
        }

        private void Note(string message) => log.LogInfo($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] JOINPROBE {message}");

        private static void Require(bool expected, string message)
        {
            if (!expected) throw new InvalidOperationException(message);
        }
    }
}
