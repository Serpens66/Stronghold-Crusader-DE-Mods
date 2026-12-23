using System;
using System.Collections.Generic;
using System.Linq;
using APIShared.ModSettings;
using SHCDESE.API;
using Steamworks;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const string BugfixesSettings = "BugfixesAndQoL.BugfixesAndQoLPlugin::skirmishGameOptionsAccess.settings";
        private const string CompatibilityReport = "MultiplayerSafetyCompatibilityReportData";
        private const string ExpectedSafetyProtocol = "connection-recovery-v1";

        // The optional lobby modes inspect readiness or reproduce the lost join report before a load.
        private static IEnumerable<Wait> CheckCompatibilityReports(Step step)
        {
            string action = step.Arg(0, "save");
            bool dropHostReport = action == "drop-host";
            bool observeLobby = action == "observe" || dropHostReport;
            var mission = FrameworkPlugin.Missions.Current;
            IEnumerable<(int Slot, ulong SteamId)> humans;
            if (observeLobby)
            {
                Runner.Require(LobbyReady(), "compatibility report observation requires an active multiplayer lobby");
                var lobby = Lobby.currentLobby;
                humans = lobby.members.Where(m => m != null && !m.dummyToBeKicked && IsHuman(m))
                    .Select(m => (lobby.getThisPlayerFromSteamID(m.GetSteamID()), m.GetSteamID()));
            }
            else
            {
                Runner.Require(mission?.IsSave == true && mission.Mode.IsRealMultiplayer,
                    "compatibility report check requires a loaded multiplayer mission");
                humans = Platform_Multiplayer.Instance.gameMembers
                    .Where(m => m != null && !m.kicked && !m.skirmishAI)
                    .Select(m => (m.playerID, m.steamID));
            }

            var roster = humans.OrderBy(player => player.Slot).ToArray();
            Runner.Require(roster.Length == 2 && roster.All(player => player.SteamId != 0 &&
                    player.Slot >= 1 && player.Slot <= GamePlayerManagerAPI.MAX_PLAYERS) &&
                roster[0].Slot != roster[1].Slot && roster[0].SteamId != roster[1].SteamId,
                "the two distinct human slots could not be resolved");

            var settings = GameSteps.ResolveStatic(BugfixesSettings) as PresetLobbyModSettingsViewModel;
            Runner.Require(settings != null, "BugfixesAndQoL lobby settings are unavailable");
            var reports = settings.GetType().GetProperty(CompatibilityReport)?.GetValue(settings) as string[];
            Runner.Require(reports != null && reports.Length > roster[1].Slot,
                "BugfixesAndQoL compatibility report slots are unavailable");

            int[] slots = roster.Select(player => player.Slot).ToArray();
            if (dropHostReport)
            {
                var lobby = Lobby.currentLobby;
                Runner.Require(!lobby.isHost && Runner.Active.Role == "client", "only the test client can simulate a missing host report");
                ulong host = SteamMatchmaking.GetLobbyOwner(lobby.id).m_SteamID;
                int hostSlot = roster.Single(player => player.SteamId == host).Slot;
                reports[hostSlot] = null;
                Runner.Require(!settings.System_ArePerPlayerSettingsReady(slots, out string missing) &&
                    missing.Contains("Player " + hostSlot + " has not reported [MultiplayerSafetyCompatibilityReport]"),
                    "the prepared test did not expose the missing host report: " + missing);
                AcceptLog.Info("MP_COMPATIBILITY_REPORT_TEST_DROP hostSlot=" + hostSlot);
            }
            bool ready = settings.System_ArePerPlayerSettingsReady(slots, out string error);
            string values = string.Join(",", slots.Select(slot => $"{slot}:{reports[slot] ?? "missing"}"));
            string phase = observeLobby ? "lobby" : "save session=" + mission.SessionId;
            AcceptLog.Info($"MP_COMPATIBILITY_REPORTS phase={phase} ready={ready} reports=[{values}] reason={error}");
            if (!observeLobby)
            {
                Runner.Require(ready, "saved mission compatibility reports are not ready: " + error);
                Runner.Require(slots.All(slot => string.Equals(reports[slot], ExpectedSafetyProtocol, StringComparison.Ordinal)),
                    "saved mission compatibility report values differ: " + values);
            }
            yield break;
        }
    }
}
