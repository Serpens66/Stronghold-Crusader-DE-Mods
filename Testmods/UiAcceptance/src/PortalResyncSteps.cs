using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using APIShared.Multiplayer;
using APIShared.Simulation;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private static bool portalClient;
        private static int portalOwner, portalStarts, portalCompletions, portalCompletedAt;
        private static volatile string portalError;
        private static volatile bool portalDone;
        private static byte[] portalOriginal;
        private static object portalPrevious;

        private static object PortalRuntime => GameSteps.ResolveStatic(
            "BugfixesAndQoL.BugfixesAndQoLRuntime::processAIPreplacedBuildingFixRuntime");

        internal static void RegisterPortalScenario(bool client)
        {
            portalClient = client;
            Runner.Register("Economy.ArmRepair", ArmPortalRepair);
            Runner.Register("Economy.VerifyRepair", VerifyPortalRepair);
        }

        private static IEnumerable<Wait> ArmPortalRepair(Step step)
        {
            Runner.Require(GameSteps.MenuReady() && MultiplayerResyncEvents.IsAvailable, "requires menu and repair service");
            Runner.Require(MultiplayerResyncEvents.TryRegister(UiAcceptancePlugin.Guid, "test-portal-repair",
                () => portalStarts++, () =>
                {
                    portalCompletions++;
                    if (!SimulationTickEvents.TryGetCurrentTick(out portalCompletedAt)) portalError = "missing repair tick";
                }, out string reason, order: 200), reason);
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "test-portal-check", PortalTick, out reason), reason);
            yield break;
        }

        private static void PortalTick(int tick)
        {
            if (portalDone || portalError != null || UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer != true) return;
            try
            {
                if (tick == 1200)
                {
                    object rt = PortalRuntime;
                    portalOriginal = InspectEconomy(out _, out bool active);
                    Runner.Require(active && portalOriginal[4] == 3, "no active portal in private fixture");
                    var players = (IDictionary)Member(rt, "players");
                    portalOwner = players.Keys.Cast<int>().Single(id => Member(players[id], "EconomyFixState").ToString() == "ActivePortal");
                    var walls = (IDictionary)Member(rt, "wallBaselines");
                    portalPrevious = walls;
                    Runner.Require(((HashSet<int>)Member(walls[portalOwner], "LostWallTiles")).Count == 0 &&
                        ((HashSet<int>)Member(rt, "economyFixEligiblePlayers")).Contains(portalOwner), "portal is not intact and active");
                    // Change only a serialized, pending inspection. With no lost tiles it cannot certify a breach.
                    var dirty = (HashSet<int>)Member(rt, "dirtyBreachPlayers");
                    bool before = dirty.Contains(portalOwner);
                    if (portalClient && !dirty.Add(portalOwner)) dirty.Remove(portalOwner);
                    AcceptLog.Info($"PORTAL_DRIFT tick={tick} player={portalOwner} initial={before} now={dirty.Contains(portalOwner)}");
                }
                if (tick > 2800 && portalCompletions == 0) throw new StepFailure("no economy resync");
                if (portalCompletions == 0 || tick < portalCompletedAt + 1400) return;
                var restored = InspectEconomy(out string delays, out bool eligible);
                var runtime = PortalRuntime;
                bool rebound = !ReferenceEquals(portalPrevious, Member(runtime, "wallBaselines"));
                AcceptLog.Info($"PORTAL_RESTORED tick={tick} completed={portalCompletedAt} starts={portalStarts} commits={portalCompletions} rebound={rebound} equal={restored.SequenceEqual(portalOriginal)} values={delays}");
                Runner.Require(portalStarts == 1 && portalCompletions == 1 && portalCompletedAt > 1200 &&
                    eligible && (!portalClient || rebound) && restored.SequenceEqual(portalOriginal) &&
                    ((HashSet<int>)Member(runtime, "economyFixEligiblePlayers")).Contains(portalOwner),
                    "portal state was not fully repaired and reactivated");
                portalDone = true;
            }
            catch (Exception ex) { portalError = ex.ToString(); }
        }

        private static IEnumerable<Wait> VerifyPortalRepair(Step step)
        {
            yield return new Until("active portal repaired", () => portalError != null || portalDone);
            Runner.Require(portalDone && portalError == null, portalError ?? "missing portal repair");
        }
    }
}
