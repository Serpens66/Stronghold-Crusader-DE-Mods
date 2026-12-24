using System;
using System.Collections.Generic;
using System.IO;
using APIShared;
using APIShared.Automation;
using BepInEx;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        internal static IEnumerable<AutomationStep> CreateVanillaLoadSteps(Action<string> note)
        {
            var fixture = new LadderAcceptanceFixture(expectSlotless: false, note);
            yield return new AutomationStep("Pathfinding loads an existing Vanilla climber and preserves its order",
                TimeSpan.FromSeconds(120), fixture.LoadVanillaClimber);
        }

        private IEnumerable<AutomationWait> LoadVanillaClimber(AutomationRun run)
        {
            // Invoke-InGameTest stages this exact path for -SaveFixture and owns its cleanup.
            string path = Path.Combine(Paths.BepInExRootPath, "SerpAutomationRollback", "fixture.sav");
            Require(File.Exists(path), "the run requires a Vanilla mid-climb archive supplied through -SaveFixture");
            string hash = ReadSaveHash(path);
            var issuedOrders = new HashSet<int>();
            using var observer = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre)
                    issuedOrders.Add(args.TribeId);
            });
            foreach (var wait in run.LoadSave(path))
                yield return wait;
            foreach (var wait in PauseLoadedSave(run))
                yield return wait;

            var loaded = run.CurrentMission;
            var (slot, tribe, targetX, targetY, destination, binding, restored) = run.InSimulation(loaded, FindVanillaClimber);
            note($"VANILLA_CLIMB_RESTORE loadedSession={loaded.SessionId} actor={spearman} ladder={ladder} " +
                $"destination={targetX},{targetY} portals=1 {binding} sha256={hash} {restored}");

            foreach (var wait in run.SetPause(loaded, false))
                yield return wait;
            Observation arrival = default;
            yield return AutomationWait.Until("the restored Vanilla climber completes its original order with Pathfinding active", () =>
                run.InSimulation(loaded, () =>
                {
                    arrival = Read(spearman);
                    Require(arrival.Live && !issuedOrders.Contains(tribe) && ReadPortals().Length == 1 &&
                        DescribeNativeBinding(slot, ReadNativeLadderPortal(slot)) == binding,
                        $"Vanilla climber was lost, received a new order or changed native portal: {arrival}");
                    Require(!arrival.Climbing || arrival.Progress >= restored.Progress, $"Vanilla climb regressed: {arrival}");
                    return !arrival.Climbing && arrival.Region == crownRegion && arrival.Tile == destination;
                }));
            Require(arrival.Tick > restored.Tick && arrival.Height > restored.Height && ReadSaveHash(path) == hash,
                $"the Vanilla actor did not finish above its restored position from the supplied save: {arrival}");
            note($"VANILLA_CLIMB_ARRIVAL actor={spearman} ladder={ladder} destination={targetX},{targetY} " +
                $"newGroupOrders=0 portals=1 {binding} sha256={hash} {arrival}");
        }

        private unsafe (int Slot, int Tribe, int TargetX, int TargetY, int Destination, string Binding, Observation State)
            FindVanillaClimber()
        {
            owner = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            var portals = ReadPortals();
            Require(portals.Length == 1 && portals[0].Class == PathConnectionClass.LadderClimb,
                "expected the archive's single allocated native ladder portal");
            int slot = portals[0].Slot;
            var record = ReadNativeLadderPortal(slot);
            Require(record.r_OwnerOrAccessPlayerId == owner, "the native portal belongs to a different player");
            ladder = new Actor(record.r_UnitId, record.r_SubjectGlobalId);
            Require(SlotlessLadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry) &&
                geometry.Foot == record.r_EntryTileId && geometry.Crest == record.r_ExitTileId &&
                geometry.Owner == record.r_OwnerOrAccessPlayerId, "the restored native ladder does not match the live wall");

            var actors = new List<int>();
            Units.QueryUnits().Where((in GameUnit unit) => unit.r_UnitChimp == eChimps.CHIMP_TYPE_SPEARMAN &&
                unit.r_ControllableForPlayerId == owner && unit.r_AliveState == AliveState.IsAlive &&
                unit.r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb &&
                unit.r_SelectedConnectionRecordId == slot && unit.r_SelectedConnectionRecordGlobalId == record.r_RecordGlobalId)
                .ToIdList(actors);
            Require(actors.Count == 1, "the archive must contain one live spearman on the recorded native ladder");
            Require(UnitAccess.TryGetById(actors[0], out GameUnit* unit, out _) &&
                unit->r_GlobalId != 0 && unit->r_TribeId != 0, "the native climber or its tribe could not be resolved");
            spearman = new Actor(actors[0], unit->r_GlobalId);
            var state = Read(spearman);
            groundRegion = geometry.FootComponent;
            crownRegion = geometry.CrestComponent;
            int x = unit->r_TargetTilePositionX2, y = unit->r_TargetTilePositionY2;
            Require(Tiles.IsTileInsideMapBounds(x, y), "the native climber's original wall destination is out of bounds");
            int destination = Tile(x, y);
            Require(state.Live && state.Climbing && state.Progress > 0 && state.Tile == geometry.Foot &&
                state.Region == groundRegion && destination != geometry.Crest && Region(destination) == crownRegion,
                $"the archived actor has no active native climb toward its original wall destination: {state}");
            return (slot, unit->r_TribeId, x, y, destination, DescribeNativeBinding(slot, record), state);
        }

        private static unsafe PathConnectionRecord ReadNativeLadderPortal(int slot)
        {
            var records = Pathing.GetPathConnectionRecords();
            Require(slot >= GamePathingManagerAPI.FIRST_PATH_CONNECTION_RECORD_ID &&
                slot <= GamePathingManagerAPI.LAST_PATH_CONNECTION_RECORD_ID && slot < records.Length,
                $"invalid native ladder portal slot {slot}");
            ref var record = ref records[slot];
            Require(record.r_IsActive != 0 && record.r_IsEnabledOrOpen != 0 && record.r_ConnectionClass == PathConnectionClass.LadderClimb,
                $"native ladder portal {slot} is no longer active");
            return record;
        }

        private static string DescribeNativeBinding(int slot, PathConnectionRecord record) =>
            $"portal={slot}/{record.r_RecordGlobalId} subject={record.r_UnitId}/{record.r_SubjectGlobalId} " +
            $"foot={record.r_EntryTileId} crest={record.r_ExitTileId}";
    }
}
