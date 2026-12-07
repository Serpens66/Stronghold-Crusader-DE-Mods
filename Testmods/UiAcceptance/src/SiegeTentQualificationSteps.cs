using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using BepInEx.Bootstrap;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const int SiegeTentWolf = (int)SHCDESE.Interop.AILords.SK_WOLF;
        private const int SiegeTentWolfSlot = 3;
        private const int HighStartingGoods = 3, MaximumAiStartAdvantage = 5;
        private static SiegeTentRoster siegeTentRoster;
        private static SiegeTentProbe siegeTentProbe;
        private static bool siegeTentTickRegistered;

        private static void RegisterSiegeTentQualification()
        {
            Runner.Register("SiegeTent.Setup", _ => SetupSiegeTentQualification());
            Runner.Register("SiegeTent.Arm", _ => ArmSiegeTentRoster());
            Runner.Register("SiegeTent.Observe", _ => ObserveSiegeTentQualification());
        }

        private static IEnumerable<Wait> SetupSiegeTentQualification()
        {
            yield return new Until("two humans in the host's network lobby", () => LobbyReady() &&
                Lobby.currentLobby.isHost && !FRONT_Multiplayer.skirmishGame && HumanMembers() == 2);
            var room = Lobby.currentLobby;
            Runner.Require(room.CountAIPlayers() == 0, "siege tent qualification expects an initially empty AI roster");
            Lobby.SkirmishAIAddClick(SiegeTentWolf.ToString(CultureInfo.InvariantCulture));
            yield return new Until("stock Wolf in the lobby", () => room.CountAIPlayers() == 1);

            var members = room.members.Where(member => !member.dummyToBeKicked).ToArray();
            var host = members.Single(member => IsHuman(member) && member.IsSelf());
            var client = members.Single(member => IsHuman(member) && !member.IsSelf());
            var wolf = members.Single(member => !IsHuman(member));
            if (room.getTeam(wolf) != room.getTeam(host))
            {
                Lobby.ButtonClicked("ShowTeams");
                try
                {
                    var order = GameSteps.Read(typeof(FRONT_Multiplayer), Lobby, "orderTeamMembers", BindingFlags.Instance)
                        as Platform_Multiplayer.MPLobbyMember[];
                    Runner.Require(order != null, "the Vanilla team picker did not expose its face order");
                    int wolfFace = Array.IndexOf(order, wolf);
                    int hostFace = Array.IndexOf(order, host);
                    Runner.Require(wolfFace >= 0 && hostFace >= 0, "Wolf or host is missing from the team picker");
                    Lobby.ButtonClicked("TeamFace" + (wolfFace + 1).ToString(CultureInfo.InvariantCulture));
                    Lobby.ButtonClicked("TeamFace" + (hostFace + 1).ToString(CultureInfo.InvariantCulture));
                }
                finally { MainViewModel.Instance.Show_SkirmishTeamsPanel = false; }
            }
            Runner.Require(room.getTeam(host) > 0 && room.getTeam(wolf) == room.getTeam(host) &&
                room.getTeam(client) != room.getTeam(host), "the host and Wolf must be allies against the client");

            Lobby.ButtonClicked("Setup");
            yield return new Delay(250);
            var draft = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPTEMPsetupData", BindingFlags.Instance);
            Runner.Require(draft != null && MainViewModel.Instance.Show_MPPeacetime, "Vanilla lobby setup is unavailable");
            if (draft.advopt_pre_build == 0) Lobby.ButtonClicked("Settings_PreBuild");
            Lobby.ButtonClicked("GameType3");
            Lobby.ButtonClicked("Fairness5");
            FRONT_Multiplayer_Setup.Instance.RefMP_Settings_Peacetime_Slider.Value = 0;
            FRONT_Multiplayer_Setup.Instance.RefMP_Settings_GameSpeed_Slider.Value = 16;
            Lobby.MP_Settings_GameSpeed_Slider_ValueChanged(null, null);
            draft.advanced_skirmish_options = 1;
            draft.autosave = 0;
            Lobby.ButtonClicked("ApplySettings");
            yield return new Delay(250);

            int hostId = room.getThisPlayerFromSteamID(host.GetSteamID());
            int clientId = room.getThisPlayerFromSteamID(client.GetSteamID());
            int wolfId = room.getThisPlayerFromSteamID(wolf.GetSteamID());
            Runner.Require(new[] { hostId, clientId, wolfId }.All(id => id >= 1 && id <= Lobby.AIVs.Length) &&
                new[] { hostId, clientId, wolfId }.Distinct().Count() == 3 && Lobby.AIVs[wolfId - 1]?.lordType == SiegeTentWolf,
                "expected two humans and the stock Wolf in distinct player slots");
            Lobby.AIVs[wolfId - 1].rotation = -101; // Existing Cyclades fixture: stock AIV, first variant and rotation.
            var setup = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPsetupData", BindingFlags.Instance);
            Runner.Require(HasSiegeTentStartingConditions(setup),
                "the confirmed lobby did not retain high starting goods, AI start advantage, prebuild, zero peace time and speed 80");
            int[] slots = setup.start_keep_location_order;
            var keeps = GameData.Instance.Keep_Locations;
            Runner.Require(new[] { 0, 1, SiegeTentWolfSlot }.All(slot => slot < slots.Length && keeps[slot, 0] >= 0),
                "Cyclades is missing a fixture keep position");
            for (int slot = 0; slot < slots.Length; ++slot) slots[slot] = -10;
            slots[0] = hostId - 1;
            slots[1] = clientId - 1;
            slots[SiegeTentWolfSlot] = wolfId - 1;
            typeof(FRONT_Multiplayer).GetMethod("UpdateHostInfo", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(Lobby, new object[] { false });
            AcceptLog.Info($"SIEGE_TENT_SETUP map=Cyclades host={hostId} client={clientId} wolf={wolfId} " +
                $"keeps=0,1,{SiegeTentWolfSlot} peace=0 speed=80 prebuild=1 goods={setup.starting_goods_level} " +
                $"fairness={setup.fairness} displayedAiGold={MainViewModel.Instance.MPGame_GoldComputer}");
        }

        private static bool HasSiegeTentStartingConditions(EngineInterface.MultiplayerSetupData setup) =>
            setup != null && setup.peacetime == 0 && setup.starting_gamespeed == 80 && setup.advopt_pre_build == 1 &&
            setup.advanced_skirmish_options == 1 && setup.starting_goods_level == HighStartingGoods &&
            setup.fairness == MaximumAiStartAdvantage;

        private static IEnumerable<Wait> ArmSiegeTentRoster()
        {
            siegeTentRoster = null;
            yield return new Until("published Cyclades siege tent roster", () =>
            {
                if (!LobbyReady() || HumanMembers() != 2 || Lobby.currentLobby.CountAIPlayers() != 1) return false;
                var room = Lobby.currentLobby;
                if (!string.Equals(room.mapFileName, "Cyclades", StringComparison.OrdinalIgnoreCase)) return false;
                var members = room.members.Where(member => !member.dummyToBeKicked).ToArray();
                var wolf = members.Single(member => !IsHuman(member));
                var humans = members.Where(IsHuman).ToArray();
                int team = room.getTeam(wolf);
                if (team <= 0 || humans.Count(member => room.getTeam(member) == team) != 1) return false;
                var ally = humans.Single(member => room.getTeam(member) == team);
                var enemy = humans.Single(member => room.getTeam(member) != team);
                if (ally.IsSelf() != (Runner.Active.Role == "host")) return false;

                int wolfId = room.getThisPlayerFromSteamID(wolf.GetSteamID());
                int allyId = room.getThisPlayerFromSteamID(ally.GetSteamID());
                int enemyId = room.getThisPlayerFromSteamID(enemy.GetSteamID());
                string[] payloads = { room.AIVDataPlayer2, room.AIVDataPlayer3, room.AIVDataPlayer4,
                    room.AIVDataPlayer5, room.AIVDataPlayer6, room.AIVDataPlayer7, room.AIVDataPlayer8 };
                if (wolfId < 2 || wolfId > payloads.Length + 1 || string.IsNullOrEmpty(payloads[wolfId - 2]) ||
                    allyId <= 0 || allyId > GamePlayerManagerAPI.MAX_PLAYERS || enemyId <= 0 || enemyId > GamePlayerManagerAPI.MAX_PLAYERS ||
                    new[] { wolfId, allyId, enemyId }.Distinct().Count() != 3 ||
                    string.IsNullOrEmpty(room.settings)) return false;
                var info = new FRONT_Multiplayer.MPAIVInfo();
                info.decode(payloads[wolfId - 2]);
                var setup = new EngineInterface.MultiplayerSetupData();
                setup.FromString(room.settings);
                var slots = setup.start_keep_location_order;
                if (!info.builtIn || info.lordType != SiegeTentWolf || info.rotation != -101 ||
                    !HasSiegeTentStartingConditions(setup) || slots == null || slots.Length <= SiegeTentWolfSlot ||
                    slots[0] != allyId - 1 || slots[1] != enemyId - 1 || slots[SiegeTentWolfSlot] != wolfId - 1) return false;
                siegeTentRoster = new SiegeTentRoster(wolfId, allyId, enemyId);
                return true;
            });
            AcceptLog.Info($"SIEGE_TENT_ROSTER_PUBLISHED role={Runner.Active.Role} wolf={siegeTentRoster.Wolf} " +
                $"host={siegeTentRoster.Ally} client={siegeTentRoster.Enemy} wolfType={SiegeTentWolf} prebuild=1 " +
                $"goods={HighStartingGoods} fairness={MaximumAiStartAdvantage}");
        }

        private static IEnumerable<Wait> ObserveSiegeTentQualification()
        {
            var mission = UiAcceptancePlugin.Missions.Current;
            bool host = Runner.Active.Role == "host";
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && !mission.IsSave && mission.IsHost == host,
                "the siege tent probe requires a fresh real multiplayer mission in the expected role");
            Runner.Require(Chainloader.PluginInfos.TryGetValue("fixes", out var fixes) &&
                fixes.Instance.GetType().Assembly.ManifestModule.ModuleVersionId == SiegeDirectionFixesModule &&
                fixes.Instance.Config.TryGetEntry<bool>("AIBuildDistancedSiegeTents", "Enabled", out var spacing) && spacing.Value,
                "the reviewed Fixes package with spaced siege tents must be active");
            Runner.Require(Chainloader.PluginInfos.TryGetValue(SiegeDirectionOwner, out var bugfixes), "BugfixesAndQoL is not loaded");
            var correction = bugfixes.Instance.GetType().Assembly.GetType(
                "BugfixesAndQoL.SiegeCrew.FixesSiegeTentDirectionCorrection", true);
            object active = ReadSiegeDirectionField(null, correction, "activeMultiplayer");
            AcceptLog.Info($"SIEGE_TENT_ARM role={Runner.Active.Role} session={mission.SessionId} correction={active}");
            if (!siegeTentTickRegistered)
            {
                Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "siege-tent-qualification",
                    tick => Volatile.Read(ref siegeTentProbe)?.OnTick(tick), out string reason), reason);
                siegeTentTickRegistered = true;
            }

            var roster = siegeTentRoster;
            siegeTentRoster = null;
            Runner.Require(roster != null, "capture the published siege tent roster before starting the game");
            var probe = new SiegeTentProbe(mission.SessionId, host, roster);
            try
            {
                using (BuildingR3EventHooks.OnBuildingSpawn.Observable.Subscribe(probe.OnBuildingSpawn))
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(probe.OnCrewOrder))
                {
                    Volatile.Write(ref siegeTentProbe, probe);
                    yield return new Until("native troop recruitment, siege tent construction and a crew order", probe.Observe);
                }
            }
            finally
            {
                Volatile.Write(ref siegeTentProbe, null);
                AcceptLog.Info("SIEGE_TENT_FINAL role=" + Runner.Active.Role + " " + probe.Summary);
            }
            Runner.Require(probe.Result != null, probe.Failure ?? "the siege tent observation ended without verified construction");
        }

        private sealed class SiegeTentRoster
        {
            internal readonly int Wolf, Ally, Enemy;
            internal SiegeTentRoster(int wolf, int ally, int enemy) { Wolf = wolf; Ally = ally; Enemy = enemy; }
        }

        private sealed unsafe class SiegeTentProbe
        {
            private readonly long session;
            private readonly bool host;
            private readonly SiegeTentRoster roster;
            private readonly Dictionary<int, uint> tents = new Dictionary<int, uint>();
            private int attacker, enemy, rosterStart = -1, firstTick = -1, lastTick, lastReport = -1000;
            private int siegeState = -1, crewBuilding, lastRequest = -2000;
            private uint soldiers, engineers;
            private bool sawRecruitment, sawSiege;
            private string result, failure, summary = "no simulation ticks observed";

            internal SiegeTentProbe(long session, bool host, SiegeTentRoster roster)
            { this.session = session; this.host = host; this.roster = roster; }
            internal string Result => Volatile.Read(ref result);
            internal string Failure => Volatile.Read(ref failure);
            internal string Summary => Volatile.Read(ref summary);

            internal void OnTick(int tick)
            {
                if (Result != null || Failure != null || UiAcceptancePlugin.Missions.Current?.SessionId != session) return;
                try
                {
                    var players = GamePlayerManagerAPI.Instance;
                    if (firstTick < 0)
                    {
                        if (rosterStart < 0) rosterStart = tick;
                        bool ready = HasLiveLord(players, roster.Wolf) && HasLiveLord(players, roster.Ally) &&
                            HasLiveLord(players, roster.Enemy) && players.TryGetPlayerResourcesById(roster.Wolf, out var wolf) &&
                            wolf->r_AILordMinusOne != 0;
                        if (ready || tick == rosterStart || tick - rosterStart >= 2000)
                        {
                            string slots = string.Join(" ", Enumerable.Range(1, GamePlayerManagerAPI.MAX_PLAYERS).Select(Slot));
                            string evidence = $"tick={tick} local={players.GetLocalPlayerId()} ready={ready} {slots}";
                            Volatile.Write(ref summary, evidence);
                            AcceptLog.Info("SIEGE_TENT_ROSTER_NATIVE " + evidence);
                        }
                        if (!ready)
                        {
                            if (tick - rosterStart >= 2000)
                                Volatile.Write(ref failure, "the published lords or the Wolf's AI config did not initialize; " + Summary);
                            return;
                        }

                        int team = players.GetPlayerTeam(roster.Wolf);
                        Runner.Require(players.GetPlayerTeam(roster.Ally) == team && players.GetPlayerTeam(roster.Enemy) != team &&
                            players.GetLocalPlayerId() == (host ? roster.Ally : roster.Enemy),
                            "the loaded teams or local role differ from the published siege roster; " + Summary);
                        enemy = roster.Enemy;
                        attacker = roster.Wolf;
                        firstTick = tick;

                        string Slot(int player)
                        {
                            if (!players.TryGetPlayerResourcesById(player, out var slotResources)) return $"p{player}=unavailable";
                            var ai = players.GetAILord(player);
                            return $"p{player}[ai={ai}/{(int)ai},aic={slotResources->r_AILordMinusOne}," +
                                $"lord={slotResources->r_LordUnitId}/{slotResources->r_LordUnitGlobalId},team={players.GetPlayerTeam(player)}]";
                        }
                    }
                    if (!players.TryGetPlayerResourcesById(attacker, out GamePlayerResources* resources)) return;
                    uint currentEngineers = resources->r_AICurrentSiegeEngineerCount;
                    uint total = resources->N00004015; // Native siege-role total includes the engineer count.
                    uint currentSoldiers = total >= currentEngineers ? total - currentEngineers : 0;
                    int state = checked((int)resources->r_AISiegeState);
                    int target = checked((int)resources->r_SiegeAttackTargetPlayerId);
                    sawRecruitment |= currentSoldiers > 0 && currentEngineers > 0;
                    sawSiege |= state >= 2 && state <= 6 && target == enemy;
                    string sample = $"tick={tick} wolf={attacker} target={target}/{enemy} soldiers={currentSoldiers} " +
                        $"engineers={currentEngineers} recruitment={resources->r_AICombatRecruitmentMode} state={state} " +
                        $"builtTents={tents.Count} crewBuilding={crewBuilding}";
                    Volatile.Write(ref summary, sample);
                    if (tick - lastReport >= 1000 || state != siegeState)
                    {
                        AcceptLog.Info("SIEGE_TENT_STATE " + sample);
                        ReportEconomy(tick, resources);
                        lastReport = tick;
                    }
                    Volatile.Write(ref soldiers, currentSoldiers);
                    Volatile.Write(ref engineers, currentEngineers);
                    Volatile.Write(ref siegeState, state);
                    Volatile.Write(ref lastTick, tick);

                    if (sawRecruitment && sawSiege && crewBuilding > 0 && tents.TryGetValue(crewBuilding, out uint global) &&
                        BuildingAccess.TryGetById(crewBuilding, out GameBuilding* tent, out _) && tent->r_GlobalId == global &&
                        tent->r_PlayerIdOwner == attacker && tent->r_AliveState == AliveState.IsAlive)
                        Volatile.Write(ref result, sample);
                    else if (tick - firstTick >= 60000)
                        Volatile.Write(ref failure, "native siege tent not qualified within 60000 map ticks; " + sample);
                }
                catch (Exception error) { Volatile.Write(ref failure, error.ToString()); }
            }

            private void ReportEconomy(int tick, GamePlayerResources* resources)
            {
                // Count current building records: a native "has had barracks" flag can outlive the building.
                int barracks = 0, guilds = 0, armouries = 0;
                foreach (ref readonly var building in GameBuildingManagerAPI.Instance.GetBuildingsAsSpan())
                {
                    if (building.r_PlayerIdOwner != attacker || building.r_AliveState != AliveState.IsAlive) continue;
                    switch (building.r_BuildingType)
                    {
                        case eStructs.STRUCT_BARRACKS_STONE:
                        case eStructs.STRUCT_BARRACKS_WOOD: ++barracks; break;
                        case eStructs.STRUCT_ENGINEERS_GUILD: ++guilds; break;
                        case eStructs.STRUCT_ARMOURY: ++armouries; break;
                    }
                }
                AcceptLog.Info($"SIEGE_TENT_ECONOMY tick={tick} wolf={attacker} gold={resources->r_TotalGoodsGold} " +
                    $"wood={resources->r_TotalGoodsWoodPlanks} stone={resources->r_TotalGoodsStoneBlocks} " +
                    $"weapons(bow/xbow/spear/pike/mace/sword/leather/metal)={resources->r_TotalGoodsBows}/" +
                    $"{resources->r_TotalGoodsCrossbows}/{resources->r_TotalGoodsSpears}/{resources->r_TotalGoodsPikes}/" +
                    $"{resources->r_TotalGoodsMaces}/{resources->r_TotalGoodsSwords}/{resources->r_TotalGoodsLeatherArmour}/" +
                    $"{resources->r_TotalGoodsMetalArmour} peasants={resources->r_ReadyPeasants}/{resources->r_TotalPeasants} " +
                    $"tracked={resources->r_TrackedBuildingCount} barracks={barracks} guilds={guilds} armouries={armouries}");
            }

            private static bool HasLiveLord(GamePlayerManagerAPI players, int player)
            {
                if (!players.TryGetPlayerResourcesById(player, out var resources) || resources->r_LordUnitGlobalId == 0 ||
                    resources->r_LordUnitId > int.MaxValue || !UnitAccess.TryGetById((int)resources->r_LordUnitId, out var lord, out _))
                    return false;
                return lord->r_GlobalId == resources->r_LordUnitGlobalId && UnitAccess.IsReallyAlive(lord);
            }

            internal bool Observe()
            {
                if (Result != null || Failure != null) return true;
                if (!host || Volatile.Read(ref siegeState) != 0 || Volatile.Read(ref soldiers) < 12 || Volatile.Read(ref engineers) < 2)
                    return false;
                int tick = Volatile.Read(ref lastTick);
                if (tick - lastRequest < 2000) return false;
                lastRequest = tick;
                // The client is the only enemy, so the Vanilla attack button is Attack0 (mode 1).
                EngineInterface.GameAction(Enums.GameActionCommand.Ally_Orders, 1, attacker, enemy);
                AcceptLog.Info($"SIEGE_TENT_ALLY_REQUEST tick={tick} wolf={attacker} enemy={enemy}");
                return false;
            }

            internal void OnBuildingSpawn(BuildingSpawnEventArgs args)
            {
                if (attacker == 0 || args.Phase != EventHookPhase.Post || args.PlayerId != attacker ||
                    args.ReturnValue <= 0 || args.ReturnValue > int.MaxValue || !IsTent(args.Building)) return;
                if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(attacker, out GamePlayerResources* resources) ||
                    resources->r_AISiegeState < 2 || resources->r_AISiegeState > 6 || resources->r_SiegeAttackTargetPlayerId != enemy) return;
                int id = (int)args.ReturnValue;
                if (!BuildingAccess.TryGetById(id, out GameBuilding* tent, out _) || tent->r_GlobalId == 0 ||
                    tent->r_PlayerIdOwner != attacker || !IsTent(tent->r_BuildingType)) return;
                tents[id] = tent->r_GlobalId;
                AcceptLog.Info($"SIEGE_TENT_BUILT tick={Tick()} wolf={attacker} id={id}/{tent->r_GlobalId} " +
                    $"type={args.Building} origin={args.TileX},{args.TileY}");
            }

            internal void OnCrewOrder(TribeIssueOrderWithTargetEventArgs args)
            {
                if (args.Phase != EventHookPhase.Post || args.AICommand != TribeAICommand.ManPitchCauldronOrBuildTent ||
                    !tents.TryGetValue(args.TargetValue1, out uint global) || unchecked((uint)args.TargetValue2) != global ||
                    !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                    tribe->r_PlayerIdOwner != attacker || tribe->r_GlobalId == 0) return;
                crewBuilding = args.TargetValue1;
                AcceptLog.Info($"SIEGE_TENT_CREW tick={Tick()} wolf={attacker} tribe={args.TribeId}/{tribe->r_GlobalId} " +
                    $"id={crewBuilding}/{global} result={args.ReturnValue}");
            }

            private static string Tick() => SimulationTickEvents.TryGetCurrentTick(out int tick) ? tick.ToString() : "unknown";

            private static bool IsTent(eStructs type) => type == eStructs.STRUCT_SIEGE_TENT ||
                type == eStructs.STRUCT_SIEGE_TENT_ARAB_BALLISTA || type == eStructs.STRUCT_SIEGE_TENT_CATAPULT ||
                type == eStructs.STRUCT_SIEGE_TENT_TREBUCHET || type == eStructs.STRUCT_SIEGE_TENT_SIEGE_TOWER ||
                type == eStructs.STRUCT_SIEGE_TENT_BATTERING_RAM || type == eStructs.STRUCT_SIEGE_TENT_PORTABLE_SHIELD;
        }
    }
}
