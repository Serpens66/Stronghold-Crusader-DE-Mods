using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using APIShared;
using APIShared.Multiplayer;
using APIShared.Simulation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string StableLord = "DoNothing";
        private const string StableAiv = "DoNothing - Cyclades stable access fixture";
        private const string StableMap = "Cyclades.map";
        private const int StableX = 467, StableY = 437, StableSize = 6;
        private const int StableKeepX = 442, StableKeepY = 447, StableKeepSlot = 3;
        private const int StableFrame = 9, StableOffset = 6668, StableSelector = 100;
        private const int StableSampleTicks = 700;
        private const BindingFlags StablePrivate = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly StableObserver StableProbe = new StableObserver();

        internal static void RegisterStableAccessChecks()
        {
            Runner.Register("StableAccess.Setup", SetupStableFixture);
            Runner.Register("StableAccess.Armed", ArmStableFixture);
            Runner.Register("StableAccess.Verify", VerifyStableFixture);
            RegisterStableAccessClientProfileChecks();
        }

        private static IEnumerable<Wait> SetupStableFixture(Step step)
        {
            yield return new Until("two humans in the host's network lobby", () => LobbyReady() &&
                Lobby.currentLobby.isHost && !FRONT_Multiplayer.skirmishGame && HumanMembers() == 2);
            string profile = Path.GetDirectoryName(ConfigSettings.GetSavesPath().TrimEnd(Path.DirectorySeparatorChar));
            string lordFolder = Path.Combine(profile, "CustomLords", StableLord);
            VerifyStableFile(Path.Combine(lordFolder, StableLord + ".lordjson"), "E20D0BDA6B1AC9D97F9A1E2BDE3F26EAC6385C5D49F84BE92915E32152463348");
            VerifyStableFile(Path.Combine(lordFolder, StableLord + ".aivjson"), "733FCBA924438DC3142EAC8A0326376DE9DD422A0FE0EC2A2F8B7068574A5606");
            var header = (FileHeader)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby, "selectedMPHeader", BindingFlags.Instance);
            VerifyStableFile(header?.filePath, "DEE5414D79B251BE36CD0B511185177B30BE18891C51FB5BE5EBBF0E24166A56");

            var added = new Platform_Multiplayer.MPLobbyMember[1];
            foreach (Wait wait in AddCustomLord(Lobby, StableLord, rows => rows.Length == 1 && !rows[0].lord.workshop,
                "the tested local DoNothing lord is missing or ambiguous", "the stable fixture lord joined", added))
                yield return wait;
            int ai = StablePlayerId(added[0]);
            var info = Lobby.AIVs[ai - 1];
            Runner.Require(info != null && !info.builtIn && !info.community && !info.historical &&
                info.lordConfig != null && info.aivs.Count == 1, "expected one local AIC and AIV for the fixture lord");
            info.aivs = new List<CustomisationFileManager.CustomAIV> { CreateStableAiv(info.aivs[0]) };
            // Both MP peers decode this value as preferredAIVs[player - 1] = -1 - rotation.
            info.rotation = -1 - StableSelector;

            Lobby.ButtonClicked("Setup");
            yield return new Delay(250);
            var pending = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPTEMPsetupData", BindingFlags.Instance);
            if (pending.advopt_pre_build == 0) Lobby.ButtonClicked("Settings_PreBuild");
            Runner.Require(MainViewModel.Instance.Show_MPPeacetime, "peace time is unavailable in this lobby");
            FRONT_Multiplayer_Setup.Instance.RefMP_Settings_Peacetime_Slider.Value = 60;
            pending.advanced_skirmish_options = 1;
            pending.starting_gamespeed = 40;
            pending.autosave = 0;
            Lobby.ButtonClicked("ApplySettings");
            yield return new Delay(250);

            var setup = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby, "MPsetupData", BindingFlags.Instance);
            var humans = Lobby.currentLobby.members.FindAll(member => IsHuman(member) && !member.dummyToBeKicked);
            int host = StablePlayerId(humans.Single(member => member.IsSelf()));
            int client = StablePlayerId(humans.Single(member => !member.IsSelf()));
            Runner.Require(new[] { host, client, ai }.Distinct().Count() == 3 && GameData.Instance.Keep_Locations[StableKeepSlot, 0] >= 0,
                "the fixture lobby does not map two humans and the AI to distinct slots");
            int[] slots = setup.start_keep_location_order;
            for (int i = 0; i < slots.Length; ++i) slots[i] = -10;
            slots[0] = host - 1;
            slots[1] = client - 1;
            slots[StableKeepSlot] = ai - 1;
            var publish = typeof(FRONT_Multiplayer).GetMethod("UpdateHostInfo", StablePrivate, null, new[] { typeof(bool) }, null);
            Runner.Require(publish?.ReturnType == typeof(void), "Vanilla lobby publication is unavailable");
            publish.Invoke(Lobby, new object[] { false });
            Runner.Require(StableLobbySetup(out _, out string publicationIssue), "Cyclades publication: " + publicationIssue);
        }

        private static IEnumerable<Wait> ArmStableFixture(Step step)
        {
            bool enabled = step.Arg(0) == "on";
            int ai = 0;
            string previousIssue = null;
            yield return new Until("published Cyclades setup and matching stable AIV", () =>
            {
                if (StableLobbySetup(out ai, out string issue)) return true;
                if (issue != previousIssue)
                {
                    AcceptLog.Info("AI_STABLE_SETUP_WAIT " + issue);
                    previousIssue = issue;
                }
                return false;
            });
            StableProbe.Arm(ai, enabled);
        }

        private static IEnumerable<Wait> VerifyStableFixture(Step step)
        {
            yield return new Until("both the prebuilt attempt and the later simulation sample", () => StableProbe.Ready);
            StableProbe.Check();
        }

        private static int StablePlayerId(Platform_Multiplayer.MPLobbyMember member) =>
            Lobby.currentLobby.getThisPlayerFromSteamID(member.GetSteamID());

        private static bool StableLobbySetup(out int ai) => StableLobbySetup(out ai, out _);

        private static bool StableLobbySetup(out int ai, out string issue)
        {
            ai = 0;
            issue = "the network lobby is not visible yet";
            if (!LobbyReady()) return false;
            var room = Lobby.currentLobby;
            int humans = HumanMembers(), ais = room.CountAIPlayers();
            issue = $"roster humans={humans}, AI={ais}; expected two humans and one AI";
            if (humans != 2 || ais != 1) return false;
            // Vanilla publishes FileHeader.fileName, a basename without the .map suffix.
            string expectedMapName = Path.GetFileNameWithoutExtension(StableMap);
            issue = $"published map name '{room.mapFileName}', expected '{expectedMapName}'";
            if (!string.Equals(room.mapFileName, expectedMapName, StringComparison.OrdinalIgnoreCase)) return false;
            var member = room.members.SingleOrDefault(candidate => !IsHuman(candidate) && !candidate.dummyToBeKicked);
            issue = "the published AI did not resolve to a live lobby member";
            if (member == null) return false;
            ai = StablePlayerId(member);
            string[] encoded = { null, room.AIVDataPlayer2, room.AIVDataPlayer3, room.AIVDataPlayer4,
                room.AIVDataPlayer5, room.AIVDataPlayer6, room.AIVDataPlayer7, room.AIVDataPlayer8 };
            issue = $"no AIV payload for published AI player {ai}";
            if (ai < 2 || ai > encoded.Length || string.IsNullOrEmpty(encoded[ai - 1])) return false;
            var info = new FRONT_Multiplayer.MPAIVInfo();
            info.decode(encoded[ai - 1]);
            issue = $"decoded AI player {ai}: lord='{info.lordName}', rotation={info.rotation}, variants={info.aivs.Count}, " +
                $"firstAiv='{info.aivs.FirstOrDefault()?.AIVName}', hasAic={info.lordConfig != null}";
            if (info.lordName != StableLord || info.rotation != -1 - StableSelector || info.aivs.Count != 1 ||
                info.aivs[0].AIVName != StableAiv || info.lordConfig == null) return false;
            var aiv = info.aivs[0];
            var data = aiv.data;
            issue = $"published AIV for player {ai} has {data?.Length ?? 0} words and checksum {aiv.checksum:X16}; stall frame or checksum differs";
            if (data == null || data.Length < 4 || data[data.Length - 3] != (short)eMappers.MAPPER_STABLES ||
                data[data.Length - 2] != StableOffset || aiv.checksum != StableAivChecksum(data)) return false;
            var setup = new EngineInterface.MultiplayerSetupData();
            setup.FromString(room.settings);
            int keepSlotPlayer = setup.start_keep_location_order[StableKeepSlot];
            issue = $"published settings prebuild={setup.advopt_pre_build}, peacetime={setup.peacetime}, " +
                $"speed={setup.starting_gamespeed}, AI keep player index={keepSlotPlayer}, expected {ai - 1}";
            return setup.advopt_pre_build == 1 && setup.peacetime == 60 && setup.starting_gamespeed == 40 && keepSlotPlayer == ai - 1;
        }

        private static void VerifyStableFile(string path, string expected)
        {
            Runner.Require(File.Exists(path), "missing stable fixture asset: " + path);
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                Runner.Require(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") == expected,
                    "unexpected fixture asset checksum: " + path);
        }

        private static CustomisationFileManager.CustomAIV CreateStableAiv(CustomisationFileManager.CustomAIV original)
        {
            // The owned DoNothing AIV contains eight single-tile frames. Insert a ninth
            // before the misc section, at raw (68,66) = world (+25,-10) from its keep.
            short[] source = original.data;
            int count = 2 + source[1];
            int next = count + 1 + (StableFrame - 1) * 2;
            Runner.Require(source[count] == StableFrame - 1 && source.Length == next + 1 && source[next] == 0,
                "unexpected DoNothing AIV layout");
            var data = new short[source.Length + 2];
            Array.Copy(source, data, next);
            data[count] = StableFrame;
            data[next] = (short)eMappers.MAPPER_STABLES;
            data[next + 1] = StableOffset;
            data[next + 2] = source[next];
            return new CustomisationFileManager.CustomAIV
            {
                lordType = original.lordType,
                AIVName = StableAiv,
                data = data,
                checksum = StableAivChecksum(data)
            };
        }

        private static ulong StableAivChecksum(short[] data) =>
            ((ulong)EngineInterface.crc(Encoding.UTF8.GetBytes(StableAiv)) << 32) | EngineInterface.crc(data);

        private sealed unsafe class StableObserver : IAivBuildStepObserver
        {
            private bool registered;
            private Trial trial;
            internal bool Ready
            {
                get
                {
                    var active = Volatile.Read(ref trial);
                    return active != null && (Volatile.Read(ref active.Fault) != null || Volatile.Read(ref active.Sampled));
                }
            }

            internal void Arm(int player, bool enabled)
            {
                if (!registered)
                {
                    HuntSteps.Engine();
                    Runner.Require(ApiShared.ForMod(UiAcceptancePlugin.Guid).TryGetAivBuildStep(out var aiv, out var diagnostic), diagnostic?.Reason);
                    Runner.Require(aiv.TryRegisterObserver("cyclades-stable", this, out diagnostic), diagnostic?.Reason);
                    Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "cyclades-stable", Sample, out string reason), reason);
                    registered = true;
                }
                Volatile.Write(ref trial, new Trial(player, enabled));
                AcceptLog.Info($"AI_STABLE_ARMED enabled={enabled} ai={player} map={StableMap}");
            }

            internal void Check()
            {
                var active = Interlocked.Exchange(ref trial, null);
                Runner.Require(active.Fault == null, active.Fault);
                Runner.Require(active.Sampled, "the simulation sample was not captured");
            }

            public IAivBuildStepInvocation TryBegin(AivBuildStepContext context)
            {
                var active = Volatile.Read(ref trial);
                if (active == null || active.Attempted || active.Fault != null || context.FreeOrForced != 1 ||
                    context.RestrictedMode != 0 || context.FrameIndex != StableFrame || context.PlayerId != active.Player) return null;
                try { active.Begin(); return active; }
                catch (Exception error) { Volatile.Write(ref active.Fault, error.Message); return null; }
            }

            private void Sample(int tick)
            {
                var active = Volatile.Read(ref trial);
                var mission = UiAcceptancePlugin.Missions.Current;
                if (active == null || active.Sampled || active.Fault != null || mission == null ||
                    UiAcceptancePlugin.AnchorSession != mission.SessionId ||
                    !SimulationClock.TryGetElapsedTicks(Volatile.Read(ref UiAcceptancePlugin.AnchorTick), tick, out int elapsed) ||
                    elapsed != StableSampleTicks) return;
                try
                {
                    Runner.Require(mission.Mode.IsRealMultiplayer && !mission.IsSave &&
                        string.Equals(Path.GetFileName(mission.FilePath), StableMap, StringComparison.OrdinalIgnoreCase),
                        "the observed mission is not the fixed live multiplayer map");
                    lock (HuntSteps.Engine()) active.Sample(mission, tick);
                    Volatile.Write(ref active.Sampled, true);
                }
                catch (Exception error) { Volatile.Write(ref active.Fault, error.Message); }
            }
        }

        private static void RequireEmptyStableFootprint(GameTileManagerAPI tiles)
        {
            for (int y = StableY; y < StableY + StableSize; ++y)
                for (int x = StableX; x < StableX + StableSize; ++x)
                    Runner.Require(tiles.IsTileInsideMapBounds(x, y) && tiles.GetTileBuildingId(tiles.GetTileId(x, y)) == 0,
                        "the 6x6 stall footprint is occupied");
        }

        private static unsafe (int Keep, int Stall) ReadIsolatedStableComponents(int player, int tile)
        {
            var players = GamePlayerManagerAPI.Instance;
            Runner.Require(BuildingAccess.TryGetById(players.GetPlayerKeepId(player), out GameBuilding* keep, out _) &&
                keep->r_TilePositionXBegin == StableKeepX && keep->r_TilePositionYBegin == StableKeepY,
                "the AI keep does not match the fixed Cyclades slot");
            Runner.Require(players.TryGetPlayerResourcesById(player, out GamePlayerResources* resources) && resources != null,
                "the AI keep access tile is unavailable");
            var pathing = GamePathingManagerAPI.Instance;
            int keepComponent = pathing.GetPathComponentIdByTileId((int)resources->r_KeepTileId);
            int stableComponent = pathing.GetPathComponentIdByTileId(tile);
            Runner.Require(keepComponent > 0 && stableComponent > 0 && keepComponent != stableComponent,
                "the stall must be separated from its own keep during the AIV placement");
            foreach (ref PathConnectionRecord record in pathing.GetPathConnectionRecords())
                Runner.Require(record.r_IsActive == 0 || (record.r_PathComponentA != stableComponent &&
                    record.r_PathComponentB != stableComponent && record.r_PathComponentC != stableComponent),
                    "an open portal reaches the isolated stall component");
            return (keepComponent, stableComponent);
        }

        private static unsafe AivBuildStep ReadStableFrame(int player)
        {
            var aiv = GameAIVManagerAPI.Instance;
            Runner.Require(aiv.TryGetVillageSlotByPlayerId(player, out int village), "missing AIV village");
            Runner.Require(aiv.TryGetBuildStep(village, StableFrame, out AivBuildStep* frame) && frame != null, "missing stall AIV frame");
            return *frame;
        }

        private sealed unsafe class Trial : IAivBuildStepInvocation
        {
            internal readonly int Player;
            internal readonly bool Enabled;
            internal bool Attempted, Sampled;
            internal string Fault;
            private int tile, keepComponent, stableComponent, startupTick, result;
            private uint global;
            private string digest;

            internal Trial(int player, bool enabled) { Player = player; Enabled = enabled; }

            internal void Begin()
            {
                var tiles = GameTileManagerAPI.Instance;
                tile = tiles.GetTileId(StableX, StableY);
                var aiv = GameAIVManagerAPI.Instance;
                AivBuildStep frame = ReadStableFrame(Player);
                Runner.Require(aiv.TryGetVillageByPlayerId(Player, out AivVillageState* village) && village != null &&
                    village->SelectedVariantIndex == 0 && village->Rotation == AivRotation.South &&
                    frame.BuildingType == eMappers.MAPPER_STABLES && frame.MapTileIdOrBufferIndex == tile &&
                    frame.State == AivBuildStepState.Pending && frame.RebuildDelay == 0, "unexpected AIV startup frame or rotation");
                RequireEmptyStableFootprint(tiles);
                (keepComponent, stableComponent) = ReadIsolatedStableComponents(Player, tile);
                digest = ReadAgreement(Enabled);
                startupTick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
            }

            public void Complete(AivBuildStepCompletion completion)
            {
                try
                {
                    result = completion.VanillaResult;
                    AivBuildStep state = ReadStableFrame(Player);
                    Runner.Require(completion.VanillaCompleted, "the Vanilla stall build call did not complete");
                    if (result == 0 && state.RebuildDelay == 0 &&
                        (state.State == AivBuildStepState.Pending || state.State == AivBuildStepState.RetryPending)) return;
                    int id = GameTileManagerAPI.Instance.GetTileBuildingId(tile);
                    Runner.Require((result != 0) == Enabled, "unexpected Vanilla prebuild result");
                    if (Enabled)
                    {
                        Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* stable, out _) &&
                            state.State == AivBuildStepState.Built && stable->r_GlobalId != 0 &&
                            stable->r_PlayerIdOwner == Player && stable->r_BuildingType == eStructs.STRUCT_STABLES &&
                            stable->r_TilePositionXBegin == StableX && stable->r_TilePositionYBegin == StableY,
                            "neither the returned frame nor the built stall matched the fixture");
                        global = stable->r_GlobalId;
                    }
                    else Runner.Require(id == 0 && state.State == AivBuildStepState.RetryPending && state.RebuildDelay == 16,
                        "the disconnected stall was not rejected by the normal access check");
                    Volatile.Write(ref Attempted, true);
                    AcceptLog.Info($"AI_STABLE_PREBUILD enabled={Enabled} digest={digest} frame={StableFrame} tile={tile} result={result} global={global}");
                }
                catch (Exception error) { Volatile.Write(ref Fault, error.Message); }
            }

            internal void Sample(MissionContext mission, int tick)
            {
                Runner.Require(Volatile.Read(ref Attempted), "the free stall attempt was not observed");
                int id = GameTileManagerAPI.Instance.GetTileBuildingId(tile);
                if (Enabled)
                    Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* stable, out _) && stable->r_GlobalId == global &&
                        stable->r_AliveState == AliveState.IsAlive, "the original prebuilt stall did not survive the AI's simulation");
                else Runner.Require(id == 0, "a stall appeared on the isolated footprint after rejection");
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={mission.SessionId} tick={tick} label=cyclades-stable-{Enabled} " +
                    $"ai={Player} startupTick={startupTick} frame={StableFrame} tile={tile} keepPcl={keepComponent} stablePcl={stableComponent} " +
                    $"result={result} global={global} digest={digest}");
            }

            private static string ReadAgreement(bool enabled)
            {
                // There is no public receipt reader. This acceptance-only observation
                // checks the production decision at the actual startup frame without changing it.
                var agreement = GameSteps.Read(typeof(SimulationAgreement), null, "world", BindingFlags.Static);
                if (!enabled && agreement == null) return "vanilla-no-receipt";
                Runner.Require(agreement != null, "missing multiplayer simulation agreement");
                var type = agreement.GetType();
                var selection = GameSteps.Read(type, agreement, "AiBuildingAccess", BindingFlags.Instance);
                bool admitted = (bool)GameSteps.Read(type, agreement, "AiBuildingAccessEnabled", BindingFlags.Instance);
                Runner.Require(admitted == enabled && selection != null, "the admitted stall access mode does not match the host setting");
                var selectionType = selection.GetType();
                var low = (ulong)GameSteps.Read(selectionType, selection, "Low", BindingFlags.Instance);
                var high = (ulong)GameSteps.Read(selectionType, selection, "High", BindingFlags.Instance);
                string hash = (string)GameSteps.Read(selectionType, selection, "Digest", BindingFlags.Instance);
                Runner.Require(high == 0 && low == (enabled ? 1UL << (int)eStructs.STRUCT_STABLES : 0UL) &&
                    (hash != null) == enabled, "the admitted building-type list differs from the fixture's single stall exemption");
                return hash ?? "vanilla";
            }
        }
    }
}
