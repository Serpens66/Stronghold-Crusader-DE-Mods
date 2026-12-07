using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static unsafe partial class GateAutomationSteps
    {
        private const int GateHost = 1;
        private const string PairedGateLabel = "paired";
        private const eMappers GateMapper = eMappers.MAPPER_GATE_STONE1A;
        private const eStructs GateType = eStructs.STRUCT_GATE_INNER;
        private static int pairedGateFixtureTick, pairedGateFixtureId;
        private static uint pairedGateGlobal;
        private static long pairedGateSession;
        private static (int X, int Y) pairedGateSite;
        private static string pairedGateFailure;

        private static void RegisterPaired()
        {
            Runner.Register("Gate.ArmPaired", ArmPairedGate);
            Runner.Register("Gate.ObservePaired", ObservePairedGate);
            Runner.Register("Gate.SelectPaired", SelectPairedGate);
            Runner.Register("Gate.ExpectPairedManual", ExpectPairedManual);
        }

        private static IEnumerable<Wait> ArmPairedGate(Step step)
        {
            Runner.Require(UiAcceptancePlugin.Missions.Current == null && (Runner.Active.Role == "host" || Runner.Active.Role == "client"),
                "the paired gate fixture must arm before the mission");
            pairedGateFixtureTick = step.Int(0);
            Runner.Require(pairedGateFixtureTick > 0, "the paired gate requires a positive fixture tick");
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "gate-mp-fixture", BuildPairedGate, out string reason, 900), reason);
            AcceptLog.Info("GATE_PAIRED_ARMED fixtureTick=" + pairedGateFixtureTick);
            yield break;
        }

        private static void BuildPairedGate(int tick)
        {
            var mission = UiAcceptancePlugin.Missions.Current;
            if (tick != pairedGateFixtureTick || pairedGateFixtureId != 0 || pairedGateFailure != null ||
                mission?.Mode.IsRealMultiplayer != true) return;
            try
            {
                Runner.Require(mission.IsHost != true || mission.LocalPlayerId == GateHost, "the fixture host must occupy player slot 1");
                Runner.Require(GamePlayerManagerAPI.Instance.GetPlayerKeepId(GateHost) > 0, "the host keep is unavailable for synchronized gate placement");
                Runner.Require(GatesOf(GateHost, GateType).Count == 0, "the fresh fixture already has a host stone gate");
                // Both peers use the same SP fixture with ordinary native ground rules, independent of camera or input.
                int id = PlaceGate(GateHost, GateMapper, GateType, 12);
                var matching = GatesOf(GateHost, GateType);
                Runner.Require(matching.Count == 1 && matching[0] == id, "the synchronized fixture registered more than one host gate");
                if (!BuildingAccess.TryGetById(id, out GameBuilding* gate, out var failure))
                    throw new StepFailure("the synchronized stone gate allocation is unavailable: " + failure);
                Runner.Require(gate->r_GlobalId != 0, "the synchronized stone gate has no global identity");
                pairedGateGlobal = gate->r_GlobalId;
                pairedGateSite = (gate->r_TilePositionXBegin, gate->r_TilePositionYBegin);
                pairedGateSession = mission.SessionId;
                Volatile.Write(ref pairedGateFixtureId, id);
                AcceptLog.Info($"GATE_PAIRED_BUILT tick={tick} owner={GateHost} slot={id} global={pairedGateGlobal} tile={pairedGateSite} mapper={GateMapper}");
            }
            catch (Exception error) { Volatile.Write(ref pairedGateFailure, error.ToString()); }
        }

        private static IEnumerable<Wait> ObservePairedGate(Step step)
        {
            var mission = UiAcceptancePlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true, "the gate observation requires real multiplayer");
            Runner.Require(pairedGateFixtureTick > 0, "Gate.ArmPaired did not run before the mission");
            int id = 0;
            (int X, int Y) site = default;
            yield return new Until("one live host stone gate with the synchronized fixture identity", () =>
                TryObservePairedGate(out id, out site));
            Runner.Require(pairedGateSession == mission.SessionId, "the synchronized stone gate belongs to another mission");
            gates[PairedGateLabel] = id;
            AcceptLog.Info($"GATE_PAIRED_ID tick={pairedGateFixtureTick} owner={GateHost} slot={id} global={pairedGateGlobal} tile={site}");
        }

        private static bool TryObservePairedGate(out int id, out (int X, int Y) site)
        {
            id = 0;
            site = default;
            lock (HuntSteps.Engine())
            {
                string failure = Volatile.Read(ref pairedGateFailure);
                if (failure != null) throw new StepFailure("synchronized gate fixture failed: " + failure);
                int fixtureId = Volatile.Read(ref pairedGateFixtureId);
                if (fixtureId <= 0) return false;
                var candidates = GatesOf(GateHost, GateType);
                Runner.Require(candidates.Count == 1 && candidates[0] == fixtureId, "the synchronized gate's registered slot changed");
                if (!BuildingAccess.TryGetById(fixtureId, out GameBuilding* gate, out _) || gate->r_AliveState != AliveState.IsAlive)
                    return false;
                Runner.Require(gate->r_GlobalId == pairedGateGlobal, "the synchronized gate's global identity changed");
                site = (gate->r_TilePositionXBegin, gate->r_TilePositionYBegin);
                Runner.Require(site == pairedGateSite, "the synchronized gate's registered tile changed");
                id = fixtureId;
                return true;
            }
        }

        private static IEnumerable<Wait> SelectPairedGate(Step step)
        {
            var mission = UiAcceptancePlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && mission.IsHost == true &&
                mission.LocalPlayerId == GateHost && mission.SessionId == pairedGateSession,
                "the host must select its synchronized gate in the fixture mission");
            int id = Gate(PairedGateLabel);
            SelectGateInVanilla(id);
            yield return new Until("Vanilla building panel showing synchronized gate " + id, () =>
                GameData.Instance?.lastGameState?.in_structure == id && MainViewModel.Instance.Show_HUD_Building);
            AcceptLog.Info($"GATE_PAIRED_SELECTED owner={GateHost} slot={id} global={pairedGateGlobal}");
        }

        private static void SelectGateInVanilla(int id)
        {
            lock (HuntSteps.Engine())
            {
                Runner.Require(TryObservePairedGate(out int observed, out _) && observed == id,
                    "the host no longer has the single registered gate");
                if (!BuildingAccess.TryGetById(id, out GameBuilding* gate, out var failure))
                    throw new StepFailure("the paired gate is unavailable for selection: " + failure);
                Runner.Require(gate->r_CapturedByPlayerId == 0, "Vanilla blocks selection of the captured paired gate");
                // Same local building-selection path as Vanilla's hotkeys. The only matching building is the fixture gate.
                EngineInterface.GameAction(Enums.GameActionCommand.SelectBuildingType, (int)GateType, -1);
            }
        }

        private static IEnumerable<Wait> ExpectPairedManual(Step step)
        {
            bool manual = bool.Parse(step.Arg(0));
            int id = Gate(PairedGateLabel);
            Runner.Require(UiAcceptancePlugin.Missions.Current?.SessionId == pairedGateSession, "the gate fixture belongs to an earlier mission");
            int timer = 0;
            yield return new Until(manual ? "the synchronized gate is manual" : "the synchronized gate is automatic", () =>
                TryReadPairedGateTimer(id, out timer) && (manual ? timer == -1 : timer >= 0));
            AcceptLog.Info($"GATE_PAIRED_STATE owner={GateHost} slot={id} global={pairedGateGlobal} manual={manual} timer={timer}");
        }

        private static bool TryReadPairedGateTimer(int id, out int timer)
        {
            timer = 0;
            lock (HuntSteps.Engine())
            {
                if (!BuildingAccess.TryGetById(id, out GameBuilding* gate, out _) || gate->r_AliveState != AliveState.IsAlive ||
                    gate->r_BuildingType != GateType || gate->r_PlayerIdOwner != GateHost || gate->r_GlobalId != pairedGateGlobal)
                    return false;
                timer = gate->r_GateDoNotCloseForTicks;
                return true;
            }
        }
    }
}
