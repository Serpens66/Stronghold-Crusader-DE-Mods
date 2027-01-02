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

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const int SiegeTentSaladinLobbyType = (int)SHCDESE.Interop.AILords.SK_SALADIN - 1;
        private const int SiegeTentAiKeepSlot = 3;
        private const int HighStartingGoods = 3, MaximumAiStartAdvantage = 5;
        private static SiegeTentRoster siegeTentRoster;
        private static SiegeTentProbe siegeTentProbe;
        private static bool siegeTentTickRegistered;

        private static void RegisterSiegeTentQualification()
        {
            Runner.Register("SiegeTent.Setup", _ => SetupSiegeTentQualification());
            Runner.Register("SiegeTent.Arm", _ => ArmSiegeTentRoster());
            Runner.Register("SiegeTent.Observe", ObserveSiegeTentQualification);
        }

        private static IEnumerable<Wait> SetupSiegeTentQualification()
        {
            yield return new Until("two humans in the host's network lobby", () => LobbyReady() &&
                Lobby.currentLobby.isHost && !FRONT_Multiplayer.skirmishGame && HumanMembers() == 2);
            var room = Lobby.currentLobby;
            Runner.Require(room.CountAIPlayers() == 0, "siege tent qualification expects an initially empty AI roster");
            Lobby.SkirmishAIAddClick(SiegeTentSaladinLobbyType.ToString(CultureInfo.InvariantCulture));
            yield return new Until("stock Saladin in the lobby", () => room.CountAIPlayers() == 1);

            var members = room.members.Where(member => !member.dummyToBeKicked).ToArray();
            var host = members.Single(member => IsHuman(member) && member.IsSelf());
            var client = members.Single(member => IsHuman(member) && !member.IsSelf());
            var ai = members.Single(member => !IsHuman(member));
            if (room.getTeam(ai) != room.getTeam(host))
            {
                Lobby.ButtonClicked("ShowTeams");
                try
                {
                    var order = GameSteps.Read(typeof(FRONT_Multiplayer), Lobby, "orderTeamMembers", BindingFlags.Instance)
                        as Platform_Multiplayer.MPLobbyMember[];
                    Runner.Require(order != null, "the Vanilla team picker did not expose its face order");
                    int aiFace = Array.IndexOf(order, ai);
                    int hostFace = Array.IndexOf(order, host);
                    Runner.Require(aiFace >= 0 && hostFace >= 0, "Saladin or host is missing from the team picker");
                    Lobby.ButtonClicked("TeamFace" + (aiFace + 1).ToString(CultureInfo.InvariantCulture));
                    Lobby.ButtonClicked("TeamFace" + (hostFace + 1).ToString(CultureInfo.InvariantCulture));
                }
                finally { MainViewModel.Instance.Show_SkirmishTeamsPanel = false; }
            }
            Runner.Require(room.getTeam(host) > 0 && room.getTeam(ai) == room.getTeam(host) &&
                room.getTeam(client) != room.getTeam(host), "the host and Saladin must be allies against the client");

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
            int aiId = room.getThisPlayerFromSteamID(ai.GetSteamID());
            Runner.Require(new[] { hostId, clientId, aiId }.All(id => id >= 1 && id <= Lobby.AIVs.Length) &&
                new[] { hostId, clientId, aiId }.Distinct().Count() == 3 && Lobby.AIVs[aiId - 1]?.lordType == SiegeTentSaladinLobbyType,
                "expected two humans and the stock Saladin in distinct player slots");
            Lobby.AIVs[aiId - 1].rotation = -101; // Existing Cyclades fixture: stock AIV, first variant and rotation.
            var setup = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPsetupData", BindingFlags.Instance);
            Runner.Require(HasSiegeTentStartingConditions(setup),
                "the confirmed lobby did not retain high starting goods, AI start advantage, prebuild, zero peace time and speed 80");
            int[] slots = setup.start_keep_location_order;
            var keeps = GameData.Instance.Keep_Locations;
            Runner.Require(new[] { 0, 1, SiegeTentAiKeepSlot }.All(slot => slot < slots.Length && keeps[slot, 0] >= 0),
                "Cyclades is missing a fixture keep position");
            for (int slot = 0; slot < slots.Length; ++slot) slots[slot] = -10;
            slots[0] = hostId - 1;
            slots[1] = clientId - 1;
            slots[SiegeTentAiKeepSlot] = aiId - 1;
            typeof(FRONT_Multiplayer).GetMethod("UpdateHostInfo", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(Lobby, new object[] { false });
            AcceptLog.Info($"SIEGE_TENT_SETUP map=Cyclades host={hostId} client={clientId} saladin={aiId} " +
                $"keeps=0,1,{SiegeTentAiKeepSlot} peace=0 speed=80 prebuild=1 goods={setup.starting_goods_level} " +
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
                var ai = members.Single(member => !IsHuman(member));
                var humans = members.Where(IsHuman).ToArray();
                int team = room.getTeam(ai);
                if (team <= 0 || humans.Count(member => room.getTeam(member) == team) != 1) return false;
                var ally = humans.Single(member => room.getTeam(member) == team);
                var enemy = humans.Single(member => room.getTeam(member) != team);
                if (ally.IsSelf() != (Runner.Active.Role == "host")) return false;

                int aiId = room.getThisPlayerFromSteamID(ai.GetSteamID());
                int allyId = room.getThisPlayerFromSteamID(ally.GetSteamID());
                int enemyId = room.getThisPlayerFromSteamID(enemy.GetSteamID());
                string[] payloads = { room.AIVDataPlayer2, room.AIVDataPlayer3, room.AIVDataPlayer4,
                    room.AIVDataPlayer5, room.AIVDataPlayer6, room.AIVDataPlayer7, room.AIVDataPlayer8 };
                if (aiId < 2 || aiId > payloads.Length + 1 || string.IsNullOrEmpty(payloads[aiId - 2]) ||
                    allyId <= 0 || allyId > GamePlayerManagerAPI.MAX_PLAYERS || enemyId <= 0 || enemyId > GamePlayerManagerAPI.MAX_PLAYERS ||
                    new[] { aiId, allyId, enemyId }.Distinct().Count() != 3 ||
                    string.IsNullOrEmpty(room.settings)) return false;
                var info = new FRONT_Multiplayer.MPAIVInfo();
                info.decode(payloads[aiId - 2]);
                var setup = new EngineInterface.MultiplayerSetupData();
                setup.FromString(room.settings);
                var slots = setup.start_keep_location_order;
                if (!info.builtIn || info.lordType != SiegeTentSaladinLobbyType || info.rotation != -101 ||
                    !HasSiegeTentStartingConditions(setup) || slots == null || slots.Length <= SiegeTentAiKeepSlot ||
                    slots[0] != allyId - 1 || slots[1] != enemyId - 1 || slots[SiegeTentAiKeepSlot] != aiId - 1) return false;
                siegeTentRoster = new SiegeTentRoster(aiId, allyId, enemyId);
                return true;
            });
            AcceptLog.Info($"SIEGE_TENT_ROSTER_PUBLISHED role={Runner.Active.Role} saladin={siegeTentRoster.Attacker} " +
                $"host={siegeTentRoster.Ally} client={siegeTentRoster.Enemy} lobbyLordType={SiegeTentSaladinLobbyType} prebuild=1 " +
                $"goods={HighStartingGoods} fairness={MaximumAiStartAdvantage}");
        }

        private static IEnumerable<Wait> ObserveSiegeTentQualification(Step step)
        {
            var mission = FrameworkPlugin.Missions.Current;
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
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "siege-tent-qualification",
                    tick => Volatile.Read(ref siegeTentProbe)?.OnTick(tick), out string reason), reason);
                siegeTentTickRegistered = true;
            }

            var roster = siegeTentRoster;
            siegeTentRoster = null;
            Runner.Require(roster != null, "capture the published siege tent roster before starting the game");
            bool captureCandidates = WantsSiegeTentCandidates(step);
            (int X, int Y)? forward = null;
            if (captureCandidates && step.Args.Length > 1)
            {
                Runner.Require(step.Args.Length == 3, "the siege candidate reference needs both forward coordinates");
                forward = (step.Int(1), step.Int(2));
            }
            var candidates = captureCandidates ? StartSiegeCandidateCapture(mission.SessionId, roster.Attacker, roster.Enemy) : null;
            var probe = new SiegeTentProbe(mission.SessionId, host, roster, candidates, forward);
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
                if (candidates != null) Interlocked.CompareExchange(ref siegeCandidateCapture, null, candidates);
                AcceptLog.Info("SIEGE_TENT_FINAL role=" + Runner.Active.Role + " " + probe.Summary);
            }
            Runner.Require(probe.Result != null, probe.Failure ?? "the siege tent observation ended without verified construction");
            if (candidates != null)
                Runner.Require(candidates.Failure == null && candidates.FirstBuildMatched,
                    candidates.Failure ?? "the first native siege tent did not match a captured accepted center in the same tick");
        }

        private sealed class SiegeTentRoster
        {
            internal readonly int Attacker, Ally, Enemy;
            internal SiegeTentRoster(int ai, int ally, int enemy) { Attacker = ai; Ally = ally; Enemy = enemy; }
        }

        private sealed unsafe class SiegeTentProbe
        {
            private const int GuildSetupTick = 256, GuildCheckTick = GuildSetupTick + 32;
            private readonly long session;
            private readonly bool host;
            private readonly SiegeTentRoster roster;
            private readonly SiegeCandidateCapture candidates;
            private readonly (int X, int Y)? forward;
            private readonly Dictionary<int, uint> tents = new Dictionary<int, uint>();
            private int attacker, enemy, rosterStart = -1, firstTick = -1, lastTick, lastReport = -1000;
            private int siegeState = -1, crewBuilding, lastRequest = -2000, guildId;
            private uint soldiers, engineers, guildGlobal;
            private bool sawRecruitment, sawSiege, guildVerified;
            private bool referenceAttempted, placingReference;
            private int referenceId;
            private uint referenceGlobal;
            private string result, failure, summary = "no simulation ticks observed";

            internal SiegeTentProbe(long session, bool host, SiegeTentRoster roster, SiegeCandidateCapture candidates,
                (int X, int Y)? forward)
            { this.session = session; this.host = host; this.roster = roster; this.candidates = candidates; this.forward = forward; }
            internal string Result => Volatile.Read(ref result);
            internal string Failure => Volatile.Read(ref failure);
            internal string Summary => Volatile.Read(ref summary);

            internal void OnTick(int tick)
            {
                if (Result != null || Failure != null || FrameworkPlugin.Missions.Current?.SessionId != session) return;
                try
                {
                    var players = GamePlayerManagerAPI.Instance;
                    if (firstTick < 0)
                    {
                        if (rosterStart < 0) rosterStart = tick;
                        bool ready = HasLiveLord(players, roster.Attacker) && HasLiveLord(players, roster.Ally) &&
                            HasLiveLord(players, roster.Enemy) && players.TryGetPlayerResourcesById(roster.Attacker, out var ai) &&
                            ai->r_AILordMinusOne != 0;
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
                                Volatile.Write(ref failure, "the published lords or Saladin's AI config did not initialize; " + Summary);
                            return;
                        }

                        Runner.Require((int)players.GetAILord(roster.Attacker) == (int)SHCDESE.Interop.AILords.SK_SALADIN,
                            "the native AI type differs from the published stock Saladin; " + Summary);
                        int team = players.GetPlayerTeam(roster.Attacker);
                        Runner.Require(players.GetPlayerTeam(roster.Ally) == team && players.GetPlayerTeam(roster.Enemy) != team &&
                            players.GetLocalPlayerId() == (host ? roster.Ally : roster.Enemy),
                            "the loaded teams or local role differ from the published siege roster; " + Summary);
                        enemy = roster.Enemy;
                        attacker = roster.Attacker;
                        firstTick = tick;
                        if (forward is { } point)
                        {
                            var tiles = GameTileManagerAPI.Instance;
                            Runner.Require(tiles.IsTileInsideMapBounds(point.X, point.Y), "the requested forward candidate is outside the map");
                            candidates.SetForwardTile(tiles.GetTileId(point.X, point.Y));
                        }

                        string Slot(int player)
                        {
                            if (!players.TryGetPlayerResourcesById(player, out var slotResources)) return $"p{player}=unavailable";
                            var ai = players.GetAILord(player);
                            return $"p{player}[ai={ai}/{(int)ai},aic={slotResources->r_AILordMinusOne}," +
                                $"lord={slotResources->r_LordUnitId}/{slotResources->r_LordUnitGlobalId},team={players.GetPlayerTeam(player)}]";
                        }
                    }
                    if (!players.TryGetPlayerResourcesById(attacker, out GamePlayerResources* resources)) return;
                    if (guildId == 0 && tick >= GuildSetupTick)
                    {
                        Runner.Require(tick == GuildSetupTick, "missed the synchronized engineer guild setup tick");
                        ProvisionGuild(resources);
                    }
                    if (!guildVerified && tick >= GuildCheckTick)
                    {
                        Runner.Require(guildId > 0 && resources->r_EngineersGuildId == guildId && TryGetGuild(guildId, out var guild) &&
                            guild->r_GlobalId == guildGlobal && guild->r_AliveState == AliveState.IsAlive,
                            $"Saladin's engineer guild registration did not match: expected={guildId}/{guildGlobal} native={resources->r_EngineersGuildId}");
                        guildVerified = true;
                        AcceptLog.Info($"SIEGE_TENT_GUILD_READY tick={tick} saladin={attacker} id={guildId}/{guildGlobal}");
                    }
                    uint currentEngineers = resources->r_AICurrentSiegeEngineerCount;
                    uint total = resources->N00004015; // Native siege-role total includes the engineer count.
                    uint currentSoldiers = total >= currentEngineers ? total - currentEngineers : 0;
                    int state = checked((int)resources->r_AISiegeState);
                    int target = checked((int)resources->r_SiegeAttackTargetPlayerId);
                    if (forward.HasValue && !referenceAttempted && guildVerified && state == 2 && target == enemy && currentEngineers >= 2)
                    {
                        referenceAttempted = true;
                        ProvisionReferenceTent(tick, forward.Value);
                    }
                    sawRecruitment |= currentSoldiers > 0 && currentEngineers > 0;
                    sawSiege |= state >= 2 && state <= 6 && target == enemy;
                    string sample = $"tick={tick} saladin={attacker} target={target}/{enemy} soldiers={currentSoldiers} " +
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

                    if (guildVerified && sawRecruitment && sawSiege && crewBuilding > 0 && tents.TryGetValue(crewBuilding, out uint global) &&
                        BuildingAccess.TryGetById(crewBuilding, out GameBuilding* tent, out _) && tent->r_GlobalId == global &&
                        tent->r_PlayerIdOwner == attacker && tent->r_AliveState == AliveState.IsAlive)
                        Volatile.Write(ref result, sample);
                    else if (tick - firstTick >= 60000)
                        Volatile.Write(ref failure, "native siege tent not qualified within 60000 map ticks; " + sample);
                }
                catch (Exception error) { Volatile.Write(ref failure, error.ToString()); }
            }

            private void ProvisionGuild(GamePlayerResources* resources)
            {
                const eMappers mapper = eMappers.MAPPER_ENGINEERS_GUILD;
                if (TryGetGuild(checked((int)resources->r_EngineersGuildId), out var existing))
                {
                    guildId = (int)resources->r_EngineersGuildId;
                    guildGlobal = existing->r_GlobalId;
                    return;
                }

                int scale = BuildingScales.GetScale(mapper);
                var tiles = GameTileManagerAPI.Instance;
                var buildings = GameBuildingManagerAPI.Instance;
                int doorX = (int)resources->r_KeepDoorTilePositionX, doorY = (int)resources->r_KeepDoorTilePositionY;
                Runner.Require(scale > 0 && resources->r_KeepDoorId != 0 && tiles.IsTileInsideMapBounds(doorX, doorY),
                    "the guild fixture has no valid Saladin keep door or building scale");
                int anchors = 0, calls = 0, spawnPosts = 0, postId = 0;
                long lastNativeReturn = 0;
                using (BuildingR3EventHooks.OnBuildingSpawn.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.PlayerId != attacker || args.Building != eStructs.STRUCT_ENGINEERS_GUILD) return;
                    ++spawnPosts;
                    if (args.ReturnValue > 0 && args.ReturnValue <= int.MaxValue) postId = (int)args.ReturnValue;
                }))
                {
                    // Visit identical square rings. The native placement path checks the full footprint and access.
                    for (int radius = 6; radius <= 48 && guildId == 0; radius += 2)
                    for (int dy = -radius; dy <= radius && guildId == 0; dy += 2)
                    for (int dx = -radius; dx <= radius && guildId == 0; dx += 2)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;
                        ++anchors;
                        int x = doorX + dx, y = doorY + dy;
                        if (!tiles.IsTileInsideMapBounds(x, y) || !tiles.IsTileInsideMapBounds(x + scale - 1, y + scale - 1)) continue;
                        int tile = tiles.GetTileId(x, y);
                        if (!tiles.IsValidTileId(tile) || !tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileUnitId(tile) != 0) continue;
                        postId = 0;
                        ++calls;
                        // This is the ordinary engineer guild placement used by AiSiegeCrewTest.
                        // variation: value of the original guild placement in AiSiegeCrewTest; 0x0F was never tested here.
                        lastNativeReturn = buildings.CreatePrefab(attacker, x, y, mapper, scale, -1, bIsFree: true);
                        int registered = checked((int)resources->r_EngineersGuildId);
                        if (TryGetGuild(registered, out _)) guildId = registered;
                        else if (TryGetGuild(postId, out _)) guildId = postId;
                        else
                        {
                            int occupied = tiles.GetTileBuildingId(tile);
                            if (TryGetGuild(occupied, out _)) guildId = occupied;
                        }
                    }
                }
                string search = $"tick={GuildSetupTick} saladin={attacker} door={doorX},{doorY} anchors={anchors} " +
                    $"nativeCalls={calls} spawnPosts={spawnPosts} lastNativeReturn={lastNativeReturn} nativeGuild={resources->r_EngineersGuildId} id={guildId}";
                AcceptLog.Info("SIEGE_TENT_GUILD_SEARCH " + search);
                Runner.Require(TryGetGuild(guildId, out var planted), "no valid engineer guild placement near Saladin's keep; " + search);
                guildGlobal = planted->r_GlobalId;
                AcceptLog.Info($"SIEGE_TENT_GUILD_PLACED tick={GuildSetupTick} saladin={attacker} id={guildId}/{guildGlobal} " +
                    $"origin={planted->r_TilePositionXBegin},{planted->r_TilePositionYBegin}");
            }

            private bool TryGetGuild(int id, out GameBuilding* guild) => BuildingAccess.TryGetById(id, out guild, out _) &&
                guild->r_BuildingType == eStructs.STRUCT_ENGINEERS_GUILD && guild->r_PlayerIdOwner == attacker && guild->r_GlobalId != 0 &&
                (guild->r_AliveState == AliveState.NeedsInit || guild->r_AliveState == AliveState.IsAlive);

            private void ProvisionReferenceTent(int tick, (int X, int Y) point)
            {
                const eMappers mapper = eMappers.MAPPER_CATAPULT;
                var tiles = GameTileManagerAPI.Instance;
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.TryGetPlayerResourcesById(enemy, out var target), "the enemy keep record is unavailable");
                int targetX = (int)target->r_KeepDoorTilePositionX, targetY = (int)target->r_KeepDoorTilePositionY;
                int towardsX = targetX - point.X, towardsY = targetY - point.Y;
                Runner.Require(tiles.IsTileInsideMapBounds(targetX, targetY) && (targetX | targetY) != 0 &&
                    (towardsX | towardsY) != 0, "the enemy keep and requested forward candidate must be distinct map locations");
                bool alongX = Math.Abs(towardsX) >= Math.Abs(towardsY);
                int away = -Math.Sign(alongX ? towardsX : towardsY);
                int scale = BuildingScales.GetScale(mapper);
                Runner.Require(scale == 3, "the reference mapper must use the reviewed three-by-three footprint");
                // Five tiles separate the reference's 3×3 from the 5×5 around every tested footprint tile.
                // Eight is the Fixes reference radius. Keep the principal-axis positions first within each ring.
                var offsets = from distance in new[] { 7, 6, 8, 5 }
                              let axisX = alongX ? away * distance : 0
                              let axisY = alongX ? 0 : away * distance
                              from offset in
                                  (from x in Enumerable.Range(-distance, 2 * distance + 1)
                                   from y in Enumerable.Range(-distance, 2 * distance + 1)
                                   where Math.Max(Math.Abs(x), Math.Abs(y)) == distance
                                   orderby Math.Abs(x - axisX) + Math.Abs(y - axisY), x, y
                                   select (X: x, Y: y))
                              select offset;
                int examined = 0, directionEligible = 0, footprintFree = 0, nativeRejected = 0, unconfirmed = 0;
                string Counts() => $"examined={examined} directionEligible={directionEligible} footprintFree={footprintFree} " +
                    $"nativeRejected={nativeRejected} unconfirmed={unconfirmed}";
                foreach (var offset in offsets)
                {
                    ++examined;
                    int x = point.X + offset.X, y = point.Y + offset.Y;
                    int dx = targetX - x, dy = targetY - y;
                    int max = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    if (max < 4 || (point.X - x) * dx + (point.Y - y) * dy <= max) continue;
                    ++directionEligible;
                    if (!ReferenceFootprintFree(tiles, x, y)) continue;
                    ++footprintFree;
                    int originX = x - 1, originY = y - 1;
                    int reportedId = 0;
                    placingReference = true;
                    try
                    {
                        using (BuildingR3EventHooks.OnBuildingSpawn.Observable.Subscribe(args =>
                        {
                            if (args.Phase == EventHookPhase.Post && args.PlayerId == attacker &&
                                args.Building == eStructs.STRUCT_SIEGE_TENT_CATAPULT && args.TileX == originX && args.TileY == originY &&
                                args.ReturnValue > 0 && args.ReturnValue <= int.MaxValue) reportedId = (int)args.ReturnValue;
                        }))
                            // variation: value of the original guild placement in AiSiegeCrewTest; 0x0F was never tested here.
                            GameBuildingManagerAPI.Instance.CreatePrefab(attacker, originX, originY, mapper, scale, -1, bIsFree: true);
                    }
                    finally { placingReference = false; }
                    int occupied = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
                    if (occupied == 0 && reportedId == 0)
                    {
                        ++nativeRejected;
                        continue;
                    }
                    if (reportedId == 0) reportedId = occupied;
                    if (occupied != reportedId || !BuildingAccess.TryGetById(reportedId, out var tent, out _) ||
                        tent->r_PlayerIdOwner != attacker || tent->r_BuildingType != eStructs.STRUCT_SIEGE_TENT_CATAPULT ||
                        tent->r_TilePositionXBegin != originX || tent->r_TilePositionYBegin != originY || tent->r_GlobalId == 0)
                    {
                        ++unconfirmed;
                        continue;
                    }
                    referenceId = reportedId;
                    referenceGlobal = tent->r_GlobalId;
                    AcceptLog.Info($"SIEGE_TENT_REFERENCE tick={tick} saladin={attacker} id={referenceId}/{referenceGlobal} " +
                        $"origin={originX},{originY} center={x},{y} enemy={enemy}@{targetX},{targetY} forward={point.X},{point.Y} {Counts()}");
                    return;
                }
                AcceptLog.Info($"SIEGE_TENT_REFERENCE_UNAVAILABLE tick={tick} enemy={enemy}@{targetX},{targetY} " +
                    $"forward={point.X},{point.Y} {Counts()} reason=no-confirmed-placement");
            }

            private static bool ReferenceFootprintFree(GameTileManagerAPI tiles, int x, int y)
            {
                for (int dy = -1; dy <= 1; ++dy)
                for (int dx = -1; dx <= 1; ++dx)
                {
                    if (!tiles.IsTileInsideMapBounds(x + dx, y + dy)) return false;
                    int tile = tiles.GetTileId(x + dx, y + dy);
                    if (!tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileUnitId(tile) != 0) return false;
                }
                return true;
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
                AcceptLog.Info($"SIEGE_TENT_ECONOMY tick={tick} saladin={attacker} gold={resources->r_TotalGoodsGold} " +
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
                AcceptLog.Info($"SIEGE_TENT_ALLY_REQUEST tick={tick} saladin={attacker} enemy={enemy}");
                return false;
            }

            internal void OnBuildingSpawn(BuildingSpawnEventArgs args)
            {
                if (attacker == 0 || placingReference || args.Phase != EventHookPhase.Post || args.PlayerId != attacker ||
                    args.ReturnValue <= 0 || args.ReturnValue > int.MaxValue || !IsTent(args.Building)) return;
                if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(attacker, out GamePlayerResources* resources) ||
                    resources->r_AISiegeState < 2 || resources->r_AISiegeState > 6 || resources->r_SiegeAttackTargetPlayerId != enemy) return;
                int id = (int)args.ReturnValue;
                if (!BuildingAccess.TryGetById(id, out GameBuilding* tent, out _) || tent->r_GlobalId == 0 ||
                    tent->r_PlayerIdOwner != attacker || !IsTent(tent->r_BuildingType) ||
                    (id == referenceId && tent->r_GlobalId == referenceGlobal)) return;
                tents[id] = tent->r_GlobalId;
                bool referenceLive = referenceId != 0 && BuildingAccess.TryGetById(referenceId, out var reference, out _) &&
                    reference->r_GlobalId == referenceGlobal && reference->r_AliveState == AliveState.IsAlive;
                candidates?.RecordFirstBuild(id, tent->r_GlobalId, tent->r_TilePositionXBegin, tent->r_TilePositionYBegin, referenceLive);
                AcceptLog.Info($"SIEGE_TENT_BUILT tick={Tick()} saladin={attacker} id={id}/{tent->r_GlobalId} " +
                    $"type={args.Building} origin={args.TileX},{args.TileY}");
            }

            internal void OnCrewOrder(TribeIssueOrderWithTargetEventArgs args)
            {
                if (args.Phase != EventHookPhase.Post || args.AICommand != TribeAICommand.ManPitchCauldronOrBuildTent ||
                    !tents.TryGetValue(args.TargetValue1, out uint global) || unchecked((uint)args.TargetValue2) != global ||
                    !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                    tribe->r_PlayerIdOwner != attacker || tribe->r_GlobalId == 0) return;
                crewBuilding = args.TargetValue1;
                AcceptLog.Info($"SIEGE_TENT_CREW tick={Tick()} saladin={attacker} tribe={args.TribeId}/{tribe->r_GlobalId} " +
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
