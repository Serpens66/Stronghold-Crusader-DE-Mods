using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Multiplayer;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static unsafe partial class GateAutomationSteps
    {
        private const string CaptureFeature = "BugfixesAndQoL_Serp/gatehouse-living-capture-v1";
        private static int captureBaseTick, captureAttacker, captureDefender, captureFinished;
        private static int captureGate, captureUnit, defendingUnit;
        private static (int X, int Y) defenderTile;
        private static string captureError;
        private static bool captureFallback, expectFixesFallback, captureRepair;
        private static ResyncState<long> repairProbe;
        private static int repairStarts, repairCompletions, firstRepairedTick = -1;
        private static uint lastCapturedGateGlobal;
        private static long captureSession;
        private static Type fixesCompatibility;

        internal static void RegisterCapture()
        {
            Runner.Register("GateCapture.Arm", ArmCapture);
            Runner.Register("GateCapture.Expect", ExpectCapture);
            Runner.Register("GateCapture.ExpectReload", ExpectReload);
        }

        private static IEnumerable<Wait> ArmCapture(Step step)
        {
            captureBaseTick = step.Int(0);
            captureAttacker = step.Int(1);
            captureDefender = captureAttacker == 1 ? 2 : 1;
            captureFallback = step.Arg(2, "") == "fallback";
            expectFixesFallback = step.Arg(3, "") == "fixes-fallback";
            captureRepair = step.Arg(4, "") == "repair";
            Runner.Require(UiAcceptancePlugin.Missions.Current == null && captureBaseTick > 0 &&
                (captureAttacker == 1 || captureAttacker == 2), "arm capture in the lobby with two human slots");
            var registrations = (IEnumerable)GameSteps.Read(typeof(SimulationAgreement), null, "Features", BindingFlags.Static);
            object entry = null, fixes = null;
            foreach (object candidate in registrations)
            {
                string key = (string)GameSteps.Read(candidate.GetType(), candidate, "Key", BindingFlags.Instance);
                if (key == CaptureFeature) entry = candidate;
                if (key == "BugfixesAndQoL_Serp/fixes-siege-capture-v1") fixes = candidate;
            }
            Runner.Require(entry != null, "gatehouse start agreement is missing");
            var readiness = entry.GetType().GetField("Ready", BindingFlags.Instance | BindingFlags.NonPublic);
            Runner.Require(readiness?.GetValue(entry) is Func<bool> test && test(), "production capture hook must be intact");
            if (expectFixesFallback)
            {
                fixesCompatibility = GameSteps.FindType("BugfixesAndQoL.FixesCompatibility.FixesSiegeCaptureAgreement");
                Runner.Require(fixes != null && fixesCompatibility != null, "missing Fixes compatibility agreement");
                var fixesReady = (Func<bool>)GameSteps.Read(fixes.GetType(), fixes, "Ready", BindingFlags.Instance);
                Runner.Require(fixesReady() == (Runner.Active.Role == "host"),
                    "only the host must have started with the active Fixes siege capture hooks");
            }
            if (captureFallback && Runner.Active.Role == "client")
                readiness.SetValue(entry, (Func<bool>)(() => false));
            if (captureRepair)
            {
                repairProbe = ResyncState.Counter(19);
                Runner.Require(MultiplayerResync.TryRegister(UiAcceptancePlugin.Guid, "gate-capture-probe", 1,
                    repairProbe, out _, out string repairReason), repairReason);
                Runner.Require(MultiplayerResync.TryRegisterRebuild(UiAcceptancePlugin.Guid, "gate-capture-observe",
                    () => repairStarts++, () => repairCompletions++, out repairReason), repairReason);
            }
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "gate-capture-fixture", CaptureTick,
                out string reason, 900), reason);
            yield break;
        }

        private static void CaptureTick(int tick)
        {
            if (Volatile.Read(ref captureError) != null || Volatile.Read(ref captureFinished) != 0 ||
                UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer != true) return;
            int elapsed = tick - captureBaseTick;
            if (elapsed < 0) return;
            int test = elapsed / 60;
            int age = elapsed % 60;
            try
            {
                if (elapsed >= 180)
                {
                    if (captureRepair) ObserveRepairedGate(tick, elapsed == 180);
                    else Volatile.Write(ref captureFinished, 1);
                    return;
                }
                if (age == 0)
                {
                    if (expectFixesFallback) VerifyFixesFallback();
                    var players = GamePlayerManagerAPI.Instance;
                    Runner.Require(!players.IsAIPlayer(captureAttacker) && !players.IsAIPlayer(captureDefender) &&
                        !players.IsPlayerAlliedTo(captureAttacker, captureDefender), "opposing human players are required");
                    captureGate = PlaceGate(captureDefender, GateMapper, GateType, 15);
                    captureUnit = defendingUnit = 0;
                    return;
                }
                if (age == 12 && test != 0)
                {
                    defenderTile = FreeRoofTile(captureGate);
                    defendingUnit = PathfindingHoverSteps.SpawnGateCaptureActor(captureDefender, defenderTile, captureGate);
                }
                if (age == 16 && defendingUnit != 0)
                    PathfindingHoverSteps.HoldGateCaptureActor(captureDefender, defendingUnit);
                if (age == 20)
                    captureUnit = PathfindingHoverSteps.SpawnGateCaptureActor(captureAttacker, FreeRoofTile(captureGate), captureGate);
                if (age == 23) PathfindingHoverSteps.HoldGateCaptureActor(captureAttacker, captureUnit);
                if (age < 24 || age > 42) return;

                Runner.Require(BuildingAccess.TryGetById(captureGate, out GameBuilding* gate, out _) &&
                    gate->r_PlayerIdOwner == captureDefender, "capture gate identity changed");
                Runner.Require(UnitAccess.TryGetById(captureUnit, out GameUnit* attacker, out _) &&
                    UnitAccess.IsReallyAlive(attacker) && attacker->r_SelectionAllowed != 0 &&
                    GameTileManagerAPI.Instance.GetTileBuildingId((int)attacker->r_CurrentPositionTileId) == captureGate,
                    "the live attacker must remain eligible on the gatehouse");
                if (age == 24 && test == 2)
                {
                    if (APIShared.UnitAccess.TryGetById(defendingUnit, out _, out _))
                        GameUnitManagerAPI.Instance.KillUnit(defendingUnit);
                    else
                        throw new StepFailure("The test defender disappeared before the dead-defender case.");
                }

                if (test != 0)
                {
                    var tiles = GameTileManagerAPI.Instance;
                    Runner.Require(tiles.GetTileUnitId(tiles.GetTileId(defenderTile.X, defenderTile.Y)) == defendingUnit &&
                        UnitAccess.TryGetById(defendingUnit, out GameUnit* defender, out _) &&
                        defender->r_SelectionAllowed != 0 && UnitAccess.IsReallyAlive(defender) == (test == 1),
                        "the expected living or dead defender must still be a native capture candidate");
                }
                if (age != 34 && age != 39 && age != 42) return;
                bool shouldCapture = test == 0 || test == 2 && !captureFallback;
                Runner.Require(gate->r_CapturedByPlayerId == (shouldCapture ? captureAttacker : 0),
                    $"capture case {test} at tick {tick}: expected capture={shouldCapture}, got player {gate->r_CapturedByPlayerId}");
                if (test == 2)
                {
                    lastCapturedGateGlobal = gate->r_GlobalId;
                    captureSession = UiAcceptancePlugin.Missions.Current.SessionId;
                }
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={UiAcceptancePlugin.Missions.Current.SessionId} " +
                    $"tick={tick} label=gate-capture-{test} gate={captureGate}/{gate->r_GlobalId} " +
                    $"owner={gate->r_PlayerIdOwner} capturer={gate->r_CapturedByPlayerId} state={gate->r_GateState}");
            }
            catch (Exception error) { Volatile.Write(ref captureError, error.Message); }
        }

        private static void ObserveRepairedGate(int tick, bool start)
        {
            if (start && Runner.Active.Role == "client") repairProbe.Value = 23;
            if (repairCompletions == 0) return;
            Runner.Require(repairStarts == 1 && repairCompletions == 1 && repairProbe.Value == 19,
                "expected one completed APIShared repair with the host's probe value");
            if (firstRepairedTick < 0) firstRepairedTick = tick;
            int after = tick - firstRepairedTick;
            if (after != 0 && after != 200 && after != 400) return;
            GameBuilding* gate = VerifyCapturedGate();
            AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={UiAcceptancePlugin.Missions.Current.SessionId} " +
                $"tick={tick} label=captured-gate-after-repair gate={captureGate}/{gate->r_GlobalId} " +
                $"owner={gate->r_PlayerIdOwner} capturer={gate->r_CapturedByPlayerId} state={gate->r_GateState}");
            if (after == 400) Volatile.Write(ref captureFinished, 1);
        }

        private static IEnumerable<Wait> ExpectReload(Step step)
        {
            var mission = UiAcceptancePlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && captureSession != 0 &&
                mission.SessionId != captureSession, "the captured gate must be checked in a new multiplayer session");
            lock (HuntSteps.Engine()) VerifyCapturedGate();
            return Array.Empty<Wait>();
        }

        private static GameBuilding* VerifyCapturedGate()
        {
            Runner.Require(BuildingAccess.TryGetById(captureGate, out GameBuilding* gate, out _) &&
                gate->r_GlobalId == lastCapturedGateGlobal && gate->r_PlayerIdOwner == captureDefender &&
                gate->r_CapturedByPlayerId == (captureFallback ? 0 : captureAttacker),
                "the world must retain the observed gate capture state");
            var runtimeType = GameSteps.FindType("BugfixesAndQoL.BugfixesAndQoLRuntime");
            var runtime = GameSteps.Read(runtimeType, null, "processGatehouseLivingCaptureRuntime", BindingFlags.Static);
            Runner.Require((int)GameSteps.Read(runtime.GetType(), runtime, "active", BindingFlags.Instance) ==
                (captureFallback ? 0 : 1), "the agreed capture filter mode must be active");
            return gate;
        }

        private static void VerifyFixesFallback()
        {
            var flags = GameSteps.Read(fixesCompatibility, null, "flags", BindingFlags.Static) as RedBird.Core.Memory.NativeFlagArray;
            int suppressed = (int)GameSteps.Read(fixesCompatibility, null, "suppressed", BindingFlags.Static);
            if (Runner.Active.Role == "client")
            {
                Runner.Require(flags == null && suppressed == 0, "client started without Fixes search hooks");
                return;
            }
            Runner.Require(suppressed == 1 && flags != null, "host must hold the common Fixes fallback");
            for (int i = 0; i < flags.Length; i++)
                Runner.Require(!flags[i], "Fixes republished an active native siege search flag after admission");
        }

        internal static (int X, int Y) FreeRoofTile(int gateId)
        {
            GateTile(gateId, out int x, out int y);
            var tiles = GameTileManagerAPI.Instance;
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    int tile = tiles.GetTileId(x + dx, y + dy);
                    if (tiles.GetTileBuildingId(tile) == gateId && tiles.GetTileUnitId(tile) == 0 &&
                        (tiles.GetTilePropertyFlag(tile) & (TilePropertyFlag.IsWall | TilePropertyFlag.IsElevated)) != 0)
                        return (x + dx, y + dy);
                }
            throw new StepFailure("no free gatehouse roof tile");
        }

        private static IEnumerable<Wait> ExpectCapture(Step step)
        {
            yield return new Until("all three paired capture cases", () =>
            {
                string error = Volatile.Read(ref captureError);
                Runner.Require(error == null, error);
                return Volatile.Read(ref captureFinished) != 0;
            });
        }
    }

    internal static partial class PathfindingHoverSteps
    {
        internal static int SpawnGateCaptureActor(int player, (int X, int Y) tile, int gate) =>
            SpawnRegressionActor(player, tile, eChimps.CHIMP_TYPE_MACEMAN, onBuilding: gate);

        internal static void HoldGateCaptureActor(int player, int actor) =>
            ReqTribe(player, new[] { actor }, hold: true);
    }
}
