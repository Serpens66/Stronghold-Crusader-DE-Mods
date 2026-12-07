using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Economy;
using APIShared.GameModes;
using APIShared.Simulation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private static ulong firstCoopLobby;
        private static long firstCoopSession;
        private static int coopVictoryTick;
        private static bool coopEliminated;
        private static string coopEliminationError;

        private static void RegisterCoopContinuation()
        {
            Runner.Register("Coop.ArmContinuation", ArmCoopContinuation);
            Runner.Register("Coop.ContinueAfterWin", ContinueAfterCoopWin);
            Runner.Register("Coop.StartSelectedMission", StartSelectedCoopMission);
            Runner.Register("Coop.ExpectContinuedMission", ExpectContinuedCoopMission);
        }

        private static IEnumerable<Wait> ArmCoopContinuation(Step step)
        {
            Runner.Require(LobbyReady() && FRONT_Multiplayer.coopGame && HumanMembers() == 2,
                "the Coop victory fixture requires the original lobby with exactly two humans");
            firstCoopLobby = Lobby.currentLobby.id.m_SteamID;
            coopVictoryTick = step.Int(0);
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "coop-continuation", ObserveCoopVictoryTick,
                out string diagnostic), diagnostic);
            yield break;
        }

        private static unsafe void ObserveCoopVictoryTick(int tick)
        {
            if (tick != coopVictoryTick || Volatile.Read(ref coopEliminated) || coopEliminationError != null) return;
            try
            {
                var mission = UiAcceptancePlugin.Missions.Current;
                Runner.Require(mission?.Mode.Kind == GameModeKind.CoopTrail && mission.Mode.IsRealMultiplayer &&
                    mission.Mode.CustomizedMissionId == 1 && mission.Mode.RealNetworkGameMembers == 2,
                    "the victory fixture is outside the expected two-player first mission");
                var members = Platform_Multiplayer.Instance.gameMembers.Where(member => member != null && !member.kicked).ToArray();
                var humans = members.Where(member => !member.skirmishAI).Select(member => member.playerID).ToArray();
                var enemies = members.Where(member => member.skirmishAI).Select(member => member.playerID).OrderBy(id => id).ToArray();
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(humans.Length == 2 && enemies.Length == 6 && humans.Concat(enemies).Distinct().Count() == 8,
                    "the selected trail does not contain two humans and six distinct AI opponents");
                int team = players.GetPlayerTeam(humans[0]);
                Runner.Require(team > 0 && players.GetPlayerTeam(humans[1]) == team &&
                    enemies.All(id => players.IsAIPlayer(id) && players.GetPlayerTeam(id) > 0 && players.GetPlayerTeam(id) != team),
                    "the fixture would affect a non-hostile lord");
                var targets = new List<(int Player, int Unit, uint Global)>();
                foreach (int enemy in enemies)
                {
                    int lord = players.GetLordUnitId(enemy);
                    if (!UnitAccess.TryGetById(lord, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit) ||
                        unit->r_GlobalId == 0 || unit->r_ControllableForPlayerId != enemy)
                        throw new StepFailure("a hostile lord was not alive at the fixture tick");
                    targets.Add((enemy, lord, unit->r_GlobalId));
                }
                firstCoopSession = mission.SessionId;
                foreach (var target in targets)
                {
                    if (APIShared.UnitAccess.TryGetById(target.Unit, out _, out _))
                        GameUnitManagerAPI.Instance.KillUnit(target.Unit);
                    else throw new StepFailure("a verified opponent lord disappeared during the fixture");
                }
                AcceptLog.Info($"COOP_CONTINUATION_FIXTURE session={firstCoopSession} tick={tick} enemies=" +
                    string.Join(",", targets.Select(target => $"{target.Player}/{target.Unit}/{target.Global}")));
                Volatile.Write(ref coopEliminated, true);
            }
            catch (Exception error) { Volatile.Write(ref coopEliminationError, error.Message); }
        }

        private static IEnumerable<Wait> ContinueAfterCoopWin(Step step)
        {
            yield return new Until("synchronized hostile lord elimination", () => Volatile.Read(ref coopEliminated) || Volatile.Read(ref coopEliminationError) != null);
            Runner.Require(coopEliminationError == null, coopEliminationError);
            var view = MainViewModel.Instance;
            yield return new Until("the ordinary multiplayer victory statistics", () => view.Show_HUD_MissionOver && view.HUDMissionOver != null);
            Runner.Require((bool)GameSteps.Read(typeof(HUD_MissionOver), view.HUDMissionOver, "Victory", BindingFlags.Instance),
                "the native Coop result was not victory for this peer");
            AcceptLog.Info($"COOP_CONTINUATION_VICTORY session={firstCoopSession} lobby={firstCoopLobby}");
            view.HUDMissionOver.ButtonClicked("Continue");
            int expected = step.Int(0);
            bool host = Runner.Active.Role == "host";
            yield return new Until("new native Coop lobby with both humans and the automatically selected mission", () =>
                FRONT_Multiplayer.coopGame && Lobby?.currentLobby?.isHost == host &&
                Lobby.currentLobby.id.m_SteamID != firstCoopLobby && HumanMembers() == 2 &&
                Lobby.currentLobby.coopSelectedMission == expected);
            AcceptLog.Info($"COOP_CONTINUATION_SELECTED lobby={Lobby.currentLobby.id.m_SteamID} mission={expected}");
        }

        private static IEnumerable<Wait> StartSelectedCoopMission(Step step)
        {
            var lobby = Lobby.currentLobby;
            int mission = step.Int(0);
            Runner.Require(FRONT_Multiplayer.coopGame && lobby?.isHost == true && HumanMembers() == 2 &&
                lobby.id.m_SteamID != firstCoopLobby && lobby.coopSelectedMission == mission,
                "the ordinary Coop Start requires the automatically selected follow-on mission");
            var runtime = GameSteps.ResolveStatic("ExtendedData.ExtendedDataPlugin::runtime");
            var settings = GameSteps.ResolveStatic(ExtendedDataSettingsPath);
            var expectedStatus = runtime.GetType().GetMethod("ExpectedReadyStatus", BindingFlags.Instance | BindingFlags.NonPublic);
            Runner.Require(expectedStatus?.ReturnType == typeof(string), "the ExtendedData readiness contract differs");
            var clock = Stopwatch.StartNew();
            long nextSample = 0;
            string previous = null;
            yield return new Until("both unchanged follow-on slots publish the same mission and Lord-data readiness", () =>
            {
                if (clock.ElapsedMilliseconds < nextSample) return false;
                nextSample = clock.ElapsedMilliseconds + 500;
                Runner.Require(ReferenceEquals(Lobby.currentLobby, lobby) && lobby.coopSelectedMission == mission && HumanMembers() == 2,
                    "the automatically selected Coop lobby changed while awaiting its ordinary readiness");
                var ids = lobby.members.Where(member => member != null && !member.dummyToBeKicked && IsHuman(member))
                    .Select(member => lobby.getThisPlayerFromSteamID(member.GetSteamID())).OrderBy(id => id).ToArray();
                string[] reports = (string[])GameSteps.Read(settings.GetType(), settings, "CoopPackageStatusData", BindingFlags.Instance);
                string expected = (string)expectedStatus.Invoke(runtime, null);
                string production = WorkerProductionModifiers.Status.PeerReadinessCode;
                bool resolved = ids.Length == 2 && ids.Distinct().Count() == 2 && ids.All(id => id > 0 && id < reports.Length);
                string received = resolved ? string.Join(",", ids.Select(id => reports[id])) : "unresolved";
                string status = $"mission={mission} expected={expected} reports={received} production={production}";
                if (status != previous) AcceptLog.Info("COOP_CONTINUATION_READINESS " + status);
                previous = status;
                return resolved && expected.StartsWith("OK|", StringComparison.Ordinal) &&
                    ids.All(id => string.Equals(reports[id], expected, StringComparison.Ordinal)) && string.IsNullOrEmpty(production);
            });
            Lobby.ButtonClicked("COOP_START");
        }

        private static IEnumerable<Wait> ExpectContinuedCoopMission(Step step)
        {
            yield return new Until("a new native Coop mission after the ordinary continuation", () => GameSteps.InMission(firstCoopSession));
            GameSteps.sessionTicks = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            foreach (var wait in ExpectExtendedDataCoopMission(step)) yield return wait;
        }
    }
}
