using ExtendedData;
using ExtendedData.Core;
using APIShared.Internal;
using CrusaderDE;

internal static class TrailSetupTests
{
    internal static void Sources()
    {
        MovedSources();
        var state = new TrailSettingsSourceState();
        var authored = ModSettingsJson.ParseObject("{\"schemaVersion\":3,\"mods\":{\"mod\":{\"playerSettings\":[\"personal\"],\"overrides\":{\"fixed\":17,\"sequence\":[1,2]}}}}");
        string original = ModSettingsJson.Serialize(authored);
        int result = state.Activate(authored, "coop:package:fingerprint:1:1", () =>
        {
            Check(!state.IsAvailable, "source published before activation completed");
            authored.Mods["mod"].Overrides["fixed"] = 99;
            return 42;
        });
        Check(result == 42 && state.IsAvailable && state.ContextId == "coop:package:fingerprint:1:1", "successful source missing");
        Check(ModSettingsJson.Serialize(state.Capture()) == original, "live draft changed reset rules");
        var disabled = new Dictionary<string, byte[]> { ["EnableMod"] = new byte[] { 0 }, ["personal"] = new byte[] { 5 }, ["fixed"] = new byte[] { 7 } };
        var resolved = new Dictionary<string, byte[]> { ["EnableMod"] = new byte[] { 1 }, ["personal"] = new byte[] { 23 }, ["fixed"] = new byte[] { 17 }, ["LocalOption"] = new byte[] { 99 } };
        for (int pass = 0; pass < 3; pass++)
        {
            var trailReset = TrailSettingsSourceState.ComposeResetSnapshot(disabled, resolved, state.Capture().Mods["mod"]);
            Check(trailReset["EnableMod"][0] == 0 && trailReset["personal"][0] == 23 && trailReset["fixed"][0] == 17,
                "Trail reset did not combine the disabled baseline with original explicit rules");
            Check(!trailReset.ContainsKey("LocalOption"), "Trail reset captured a personal option");
            trailReset["personal"][0] = 200;
            Check(resolved["personal"][0] == 23 && disabled["personal"][0] == 5 && resolved["EnableMod"][0] == 1,
                "Repeated Trail reset changed its sources or full mod defaults");
            Check(ModSettingsJson.Serialize(state.Capture()) == original, "Trail reset changed the authored rules");
        }
        ((System.Collections.IList)authored.Mods["mod"].Overrides["sequence"])[0] = 88L;
        Check(ModSettingsJson.Serialize(state.Capture()) == original, "authored sequence aliases the reset source");
        var reset = state.Capture();
        ((System.Collections.IList)reset.Mods["mod"].Overrides["sequence"])[1] = 89L;
        reset.Mods["mod"].PlayerSettings[0] = "edited";
        reset.Mods["mod"].Overrides.Clear();
        Check(ModSettingsJson.Serialize(state.Capture()) == original, "reset result aliases the authored source");
        state.Set(ModSettingsDefinition.CreateModDefaults(), "coop:package:fingerprint:1:2");
        Check(state.IsAvailable && state.Capture().Mods.Count == 0 && state.ContextId.EndsWith(":1:2"), "empty valid mission lost its source or identity");
        try { state.Activate<bool>(authored, "failed", () => throw new InvalidOperationException("activation failed")); }
        catch (InvalidOperationException) { }
        Check(!state.IsAvailable && state.ContextId == "", "failed switch retained an old source");
        state.Set(authored, "restored");
        var invalid = new ModSettingsDefinition { SchemaVersion = -1 };
        bool applied = false;
        try { state.Activate(invalid, "invalid", () => applied = true); }
        catch (InvalidDataException) { }
        Check(!applied && !state.IsAvailable, "invalid document was applied or retained the previous source");
        state.Set(authored, "restored");
        state.Clear();
        Check(!state.IsAvailable && state.Capture() == null && state.ContextId == "", "exit retained a mission source");
        state.Set(null, "trail-without-sidecar");
        Check(!state.IsAvailable, "a missing sidecar became a Trail reset source");
    }

    private static void MovedSources()
    {
        const string oldId = "ExtendedData.Tests.Previous", newId = "ExtendedData.Tests.Current";
        APIShared.ModSettings.ModSettingsMigration.RegisterModMove(newId, "source-reset",
            new APIShared.ModSettings.ModSettingsModMove(oldId, newId,
                new[] { new APIShared.ModSettings.ModSettingMove("Moved", "Moved", typeof(bool)) },
                new[] { new APIShared.ModSettings.ModSettingMove("EnableMod", "EnableMod", typeof(bool)) },
                new Dictionary<string, object> { ["NewFeature"] = false }));
        var source = new ModSettingsDefinition
        {
            Mods = new Dictionary<string, ModSettingsEntry>
            {
                [oldId] = new ModSettingsEntry
                {
                    PlayerSettings = new[] { "Moved" },
                    Overrides = new Dictionary<string, object> { ["EnableMod"] = true, ["Unmoved"] = 17 }
                }
            }
        };
        string before = ModSettingsJson.Serialize(source);
        var migrated = MissionSettingsMigration.Migrate(source);
        Check(migrated.Mods[newId].PlayerSettings.SequenceEqual(new[] { "Moved" }) &&
            (bool)migrated.Mods[newId].Overrides["EnableMod"] && !(bool)migrated.Mods[newId].Overrides["NewFeature"],
            "moved source lost Player/activation rules or enabled a new feature");
        Check(!migrated.Mods[oldId].PlayerSettings.Contains("Moved") &&
            Convert.ToInt32(migrated.Mods[oldId].Overrides["Unmoved"]) == 17 && ModSettingsJson.Serialize(source) == before,
            "migration changed the input or discarded unmoved author rules");
        Check(ModSettingsJson.Serialize(MissionSettingsMigration.Migrate(migrated)) == ModSettingsJson.Serialize(migrated),
            "repeated migration changed an effective document");
        var state = new TrailSettingsSourceState();
        state.Activate(source, "old-trail", () =>
        {
            source.Mods[oldId].Overrides["EnableMod"] = false;
            return true;
        });
        var reset = state.Capture();
        Check((bool)reset.Mods[newId].Overrides["EnableMod"] && reset.Mods[newId].PlayerSettings.Contains("Moved"),
            "reset source was copied before migration or captured later live edits");
        reset.Mods[newId].PlayerSettings[0] = "Changed";
        reset.Mods[newId].Overrides["EnableMod"] = false;
        Check(state.Capture().Mods[newId].PlayerSettings.Contains("Moved") &&
            (bool)state.Capture().Mods[newId].Overrides["EnableMod"], "migrated reset copies share mutable data");
        source.Mods[newId] = new ModSettingsEntry();
        var explicitTarget = MissionSettingsMigration.Migrate(source);
        Check(explicitTarget.Mods.ContainsKey(newId) && explicitTarget.Mods[newId].Overrides.Count == 0 &&
            explicitTarget.Mods[newId].PlayerSettings.Length == 0, "an explicit empty new owner lost priority");
        bool applied = false;
        source.Mods.Remove(newId);
        source.Mods[oldId].PlayerSettings = Array.Empty<string>();
        source.Mods[oldId].Overrides["Moved"] = "not a boolean";
        try
        {
            state.Activate(source, "invalid-trail", () => { applied = true; return true; });
            throw new Exception("invalid moved author value was accepted");
        }
        catch (InvalidDataException)
        {
            Check(!applied && !state.IsAvailable, "failed migration applied settings or retained the previous reset source");
        }
    }

    internal static void Presentation()
    {
        // The real production adapter runs against game-boundary doubles. This checks
        // the transition refresh and its outputs, not Vanilla's team algorithm or Noesis rendering.
        foreach (bool host in new[] { true, false })
        foreach (bool panelActive in new[] { true, false })
        foreach (int[] shields in new[] { new[] { 1, 1, 2, 2 }, new[] { 1, 1, -1, 2, 2 }, new[] { -1 } })
        {
            var setup = new EngineInterface.MultiplayerSetupData { advanced_skirmish_options = 1, HasAdvancedOption = true, StartingGold = 777, StartingSpeed = 47 };
            var header = new FileHeader { Title = "Current map", Briefing = "Map briefing", Size = 400 };
            var lobby = new FRONT_Multiplayer(setup, header, host, shields);
            lobby.panelActive = panelActive;
            FRONT_Multiplayer.skirmishGame = false;
            MainViewModel.Instance = new MainViewModel { StandaloneMissionText = "Custom mission description", Show_SkirmishTeamsPanel = false };
            CoopTrailSetupPresentation.Refresh(lobby, preserveMissionText: true);
            Check(lobby.Members.Select(member => member.teamShield).SequenceEqual(shields), "lobby shields stayed stale");
            Check(lobby.RadarShields.SequenceEqual(shields), "radar was refreshed before team shields");
            Check(MainViewModel.Instance.Show_MPPeacetime, "online Customize did not reveal Peace Time");
            Check(MainViewModel.Instance.StartingGold == 777 && MainViewModel.Instance.Show_SkirmishAdvancedEnabled,
                "setup indicators stayed stale on host or client");
            Check(MainViewModel.Instance.StandaloneMissionTitle == header.Title && MainViewModel.Instance.MapSize == 400 &&
                MainViewModel.Instance.StandaloneMissionText == "Custom mission description", "map details or custom text lost");
            Check(!MainViewModel.Instance.Show_SkirmishTeamsPanel && lobby.TeamRefreshes == (host ? 1 : 0),
                "refresh opened the team panel or normalized client teams");
            Check(lobby.MappingsUpdated == host, "client remapped host-owned players");
            Check(setup.StartingSpeed == 47 && lobby.panelActive == panelActive, "presentation changed game speed or input activation");
            CoopTrailSetupPresentation.Refresh(lobby, preserveMissionText: true);
            Check(lobby.RadarShields.SequenceEqual(shields), "repeated refresh changed team presentation");
            setup.advanced_skirmish_options = 0;
            CoopTrailSetupPresentation.Refresh(lobby);
            Check(!MainViewModel.Instance.Show_SkirmishAdvancedEnabled && MainViewModel.Instance.StandaloneMissionText == "Map briefing",
                "inactive advanced options or ordinary map briefing stayed stale");
        }
        FRONT_Multiplayer.skirmishGame = true;
        var local = new FRONT_Multiplayer(new EngineInterface.MultiplayerSetupData(), new FileHeader(), true, new[] { 1, 1 });
        CoopTrailSetupPresentation.Refresh(local);
        Check(!MainViewModel.Instance.Show_MPPeacetime, "online visibility leaked into local Coop");
        FRONT_Multiplayer.skirmishGame = false;

        ClientPresentationAfterVanillaUpdate();

        var missingMap = new FRONT_Multiplayer(new EngineInterface.MultiplayerSetupData(), null, true, Array.Empty<int>());
        try { CoopTrailSetupPresentation.Refresh(missingMap); throw new Exception("missing map accepted"); }
        catch (InvalidOperationException) { Check(missingMap.TeamRefreshes == 0, "invalid setup partially refreshed"); }
        var failing = new FRONT_Multiplayer(new EngineInterface.MultiplayerSetupData(), new FileHeader(), true, new[] { 1, 1 });
        failing.ThrowOnSetupSettings = true;
        try { CoopTrailSetupPresentation.Refresh(failing); throw new Exception("injected refresh failure was swallowed"); }
        catch (System.Reflection.TargetInvocationException) { Check(failing.panelActive, "refresh failure left input disabled"); }
    }

    private static void ClientPresentationAfterVanillaUpdate()
    {
        var setup = new EngineInterface.MultiplayerSetupData { PeaceTime = 15, LocalBarracks = 0 };
        var map = new FileHeader { fileName = "trail-map", crc = 0xF0000001, Briefing = "Map briefing" };
        var lobby = new FRONT_Multiplayer(setup, map, false, new[] { 1, 1, 1, 1 });
        var room = lobby.currentLobby;
        var view = new MainViewModel
        {
            Show_MultiplayerSetup = true, Show_MPGameCreation = true, Show_MPSettings = true,
            StandaloneMissionText = map.Briefing
        };
        var presentation = new CoopClientLobbyPresentation(room, map, "Trail description");
        Check(presentation.IsCurrent(lobby, view, map), "active client setup was not recognized");
        room.settings = "15,1";
        room.mapFileName = map.fileName;
        room.crc = "1";
        lobby.Members[1].Slot = 0;
        presentation.Refresh(lobby, view);
        Check(lobby.RadarRefreshes == 0, "incomplete client slots generated team shields");
        Check(lobby.ImportedSettings == "15,0" && !lobby.ImportedAsHost,
            "client dialog did not use Vanilla's locally filtered restrictions");
        Check(view.StandaloneMissionText == map.Briefing, "description overwrote a different map revision");

        lobby.Members[1].Slot = 2;
        lobby.Members[2].Team = lobby.Members[3].Team = 2;
        setup.PeaceTime = 20;
        room.settings = "20,1";
        room.crc = unchecked((int)map.crc).ToString(System.Globalization.CultureInfo.InvariantCulture);
        view.Show_MPRetrieveMapPanel = true;
        presentation.Refresh(lobby, view);
        Check(lobby.RadarShields.SequenceEqual(new[] { 1, 1, 2, 2 }) && lobby.RadarRefreshes == 1,
            "late host team metadata did not update lobby and radar shields");
        Check(lobby.Members.Select(member => member.Team).SequenceEqual(new[] { 1, 1, 2, 2 }) &&
            lobby.TeamRefreshes == 0, "client changed host-owned team assignments");
        Check(lobby.ImportedSettings == "20,0" && lobby.SettingsImports == 2, "open dialog missed a Peace Time-only update");
        Check(view.StandaloneMissionText == map.Briefing, "description replaced the map retrieval state");

        view.Show_MPRetrieveMapPanel = false;
        presentation.Refresh(lobby, view);
        Check(view.StandaloneMissionText == "Trail description", "map confirmation lost the trail description");
        Check(lobby.RadarRefreshes == 1 && lobby.SettingsImports == 2, "unchanged state re-imported settings or redrew radar");
        Check(!presentation.IsCurrent(lobby, view, new FileHeader()), "replacement mission inherited the previous presentation");
        lobby.currentLobby = new Platform_Multiplayer.MPLobby();
        Check(!presentation.IsCurrent(lobby, view, map), "replacement lobby inherited the previous presentation");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}

// Names and signatures model the reflection boundary inspected in the installed game.
public sealed class FileHeader { public string Title, Briefing, fileName; public int Size; public uint crc; }
public static class Platform_Multiplayer
{
    public readonly record struct SteamId(ulong m_SteamID);

    public sealed class MPLobby
    {
        public bool isHost;
        public bool coopTrailGame;
        public int coopTrailID;
        public string settings, crc, mapFileName;
        public readonly List<MPLobbyMember> members = new();
        public int getThisPlayerFromSteamID(ulong id) => members.Single(member => member.id.m_SteamID == id).Slot;
        public int getTeam(MPLobbyMember member) => member.Team;
    }

    public sealed class MPLobbyMember
    {
        public SteamId id;
        public int teamShield = -1, Team, Slot, ExpectedShield;
        public bool dummyToBeKicked;
    }
}
public static class EngineInterface
{
    public struct AILordConfigTransferData { public int opponent_type; }
    public sealed class MultiplayerSetupData
    {
        public int advanced_skirmish_options, StartingGold, StartingSpeed;
        public int PeaceTime, LocalBarracks;
        public bool HasAdvancedOption;
        public bool advancedSkirmishOptionsEnabled() => HasAdvancedOption;
        public override string ToString() => $"{PeaceTime},{LocalBarracks}";
    }
}
namespace CrusaderDE
{
    public sealed class MainViewModel
    {
        public static MainViewModel Instance = new();
        public string StandaloneMissionText, StandaloneMissionTitle;
        public bool Show_SkirmishAdvancedEnabled, Show_SkirmishTeamsPanel;
        public bool Show_MPPeacetime, Show_MultiplayerSetup, Show_MPGameCreation, Show_MPSettings, Show_MPRetrieveMapPanel;
        public int StartingGold, MapSize;
    }
    public sealed partial class FRONT_Multiplayer
    {
        private readonly EngineInterface.MultiplayerSetupData MPsetupData;
        private readonly FileHeader selectedMPHeader;
        private readonly bool isHost;
        public static bool skirmishGame;
        public Platform_Multiplayer.MPLobby currentLobby;
        public readonly Platform_Multiplayer.MPLobbyMember[] Members;
        public int[] RadarShields;
        public int TeamRefreshes, RadarRefreshes, SettingsImports;
        public string ImportedSettings;
        public bool ImportedAsHost;
        public bool MappingsUpdated;
        public bool panelActive = true, ThrowOnSetupSettings;
        public FRONT_Multiplayer(EngineInterface.MultiplayerSetupData setup, FileHeader header, bool host, int[] shields)
        {
            MPsetupData = setup;
            selectedMPHeader = header;
            isHost = host;
            Members = shields.Select((shield, index) => new Platform_Multiplayer.MPLobbyMember
            {
                ExpectedShield = shield, Team = shield < 0 ? 8 : shield, Slot = index + 1,
                id = new Platform_Multiplayer.SteamId((ulong)index + 1)
            }).ToArray();
            currentLobby = new Platform_Multiplayer.MPLobby { isHost = host };
            currentLobby.members.AddRange(Members);
        }
        private bool updateSteamIDMappings() { MappingsUpdated = isHost; return isHost; }
        private void SetupSkirmishModeSettings()
        {
            if (ThrowOnSetupSettings) throw new InvalidOperationException("injected setup projection failure");
            MainViewModel.Instance.StartingGold = MPsetupData.StartingGold;
            // A boundary double of Vanilla's ValueChanged callback, including its panelActive gate.
            if (panelActive) MPsetupData.StartingSpeed = 0;
        }
        private void PopulateMapDetailsPanel(FileHeader header)
        {
            MainViewModel.Instance.StandaloneMissionText = header.Briefing;
            MainViewModel.Instance.StandaloneMissionTitle = header.Title;
            MainViewModel.Instance.MapSize = header.Size;
        }
        private void PopulateTeamsPanel()
        {
            TeamRefreshes++;
            foreach (var member in Members) member.teamShield = member.ExpectedShield;
        }
        private void UpdateRadarShieldPositions()
        {
            RadarRefreshes++;
            RadarShields = Members.Select(member => member.teamShield).ToArray();
        }
        private void ImportSettings(string settings, bool isHost)
        {
            SettingsImports++;
            ImportedSettings = settings;
            ImportedAsHost = isHost;
        }
    }
}
