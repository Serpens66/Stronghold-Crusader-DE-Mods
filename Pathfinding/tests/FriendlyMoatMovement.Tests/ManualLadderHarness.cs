using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared.Pathfinding;
using Pathfinding.UnitCommands;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Pathfinding.UnitCommands;

namespace SHCDESE.Interop.Enums
{
    internal enum PathConnectionClass { LadderClimb = 1, GatehouseBig = 3, GatehouseSmall = 4, Connection6 = 6 }
    internal enum PathConnectionQueryMode { ExcludeLadderClimb, IncludeAll, LadderClimbOnly }
}

namespace SHCDESE.Interop
{
    internal struct GameBuilding
    {
        internal CommandFixture.AliveState r_AliveState;
        internal uint r_GlobalId;
    }

    internal struct PathConnectionRecord
    {
        internal int r_IsActive, r_UnitId, r_IsEnabledOrOpen, r_RegisteredUnitCount, r_OwnerOrAccessPlayerId;
        internal int r_EntryTileId, r_EntryTilePositionX, r_EntryTilePositionY;
        internal int r_ExitTileId, r_ExitTilePositionX, r_ExitTilePositionY, r_PathComponentA, r_PathComponentB;
        internal int r_PathComponentC, r_BuildingId;
        internal uint r_SubjectGlobalId, r_RecordGlobalId;
        internal PathConnectionClass r_ConnectionClass;
    }
}

namespace APIShared
{
    internal static unsafe class BuildingAccess
    {
        internal static GameBuilding* Gate;
        internal static bool TryGetById(int id, out GameBuilding* building, out int unused)
        {
            unused = 0;
            building = id == 12 ? Gate : null;
            return building != null;
        }
    }
}

namespace APIShared.Pathfinding
{
    internal static class UnitPathTraits
    {
        internal static eChimps GetEffectivePathfindingType(uint globalId, int carrier) => (eChimps)carrier;
        internal static bool CanTypeUseConnection(eChimps type, PathConnectionClass connectionClass) => true;
        internal static bool CanUnitUseConnection(uint globalId, int carrier, PathConnectionClass connectionClass) => true;
    }
}

namespace CommandFixture
{
    internal sealed class GamePathingManagerAPI
    {
        internal static readonly GamePathingManagerAPI Instance = new();
        internal readonly PathConnectionRecord[] Records = new PathConnectionRecord[4];
        internal Span<PathConnectionRecord> GetPathConnectionRecords() => Records;
    }

    public unsafe partial class UnitCommandPathRuntime
    {
        private int disallowedLadderTile = -1;
        private readonly LadderSettings settings = new();
        private sealed class LadderSettings { }

        private bool IsMovementSurfaceAllowed(int profile, int tile) => tile != disallowedLadderTile;

        private void LadderTests()
        {
            GameUnit* units = (GameUnit*)NativeMemory.AllocZeroed(4 * (nuint)sizeof(GameUnit));
            byte* allocation = (byte*)NativeMemory.AllocZeroed(NativeProbeManagerBytes + 0x18);
            byte* manager = allocation + 0x18;
            nativeProbeGrid = (byte*)NativeMemory.AllocZeroed(NativeProbeGridBytes);
            nativeProbeRectangle = (byte*)NativeMemory.AllocZeroed(0x20);
            var records = GamePathingManagerAPI.Instance.Records;
            int previousCapacity = APIShared.UnitAccess.UnitCapacity;
            try
            {
                APIShared.UnitAccess.Units = units;
                APIShared.UnitAccess.UnitCapacity = 4;
                nativeUnitManager = (byte*)units;
                nativePathManager = (IntPtr)manager;
                *(int*)manager = 3;
                for (int id = 1; id <= 3; id++)
                    units[id].r_GlobalId = (uint)(100 + id);
                units[2].r_AIState = units[3].r_AIState = NativeInstalledLadderState;
                units[1].r_ControllableForPlayerId = 1;
                units[1].r_PathConnectionMode = (ushort)PathConnectionQueryMode.IncludeAll;
                units[1].r_CurrentTilePositionX = 8;
                units[1].r_CurrentTilePositionY = 10;
                units[1].r_CurrentPositionTileId = 8008;
                units[1].r_NextTilePositionX2 = 9;
                units[1].r_NextTilePositionY2 = 10;
                units[1].r_MovementSubstep = 7;
                pathRegionGrid[8008] = pathRegionGrid[8009] = pathRegionGrid[8010] = 4;
                pathRegionGrid[8011] = pathRegionGrid[8012] = pathRegionGrid[8013] = pathRegionGrid[8015] = 5;
                pathRegionGrid[8016] = pathRegionGrid[8017] = 6;
                records[1] = MakeRecord(2, 10, 11, 4, 5);
                records[2] = MakeRecord(3, 15, 16, 5, 6);

                var actorBefore = new ReadOnlySpan<byte>(units + 1, sizeof(GameUnit)).ToArray();
                bool blockedEntry = false, blockedExit = false, gateDryLeg = false;
                int firstStart = 0;
                int crossComponentCalls = 0;
                var legs = new List<string>();
                originalCentralMovementPlan = (ptr, id, x, y) =>
                {
                    GameUnit* actor = units + id;
                    int source = pathRegionGrid[actor->r_CurrentPositionTileId];
                    int target = pathRegionGrid[y * 800 + x];
                    legs.Add($"{actor->r_CurrentTilePositionX}/{source} to {x}/{target}");
                    if (source == target)
                        return blockedEntry && x == 10 || blockedExit && x == 12 ? 0 : 1;

                    bool gateFirst = source == 4 && records[1].r_ConnectionClass == PathConnectionClass.GatehouseSmall;
                    if (gateFirst && x == 11) return gateDryLeg ? 1 : 0;

                    crossComponentCalls++;
                    if (source == 4) firstStart = actor->r_CurrentTilePositionX;
                    // Simulate 18E1E0: E2610/DF720 choose a ladder approach, then the dry
                    // F4930 call to the original destination returns failure across PCLs.
                    int next = source == 4 ? 5 : 6;
                    if (source < 6)
                    {
                        ObserveFinalRegionPairReachability(new APIShared.Pathfinding.PclReachabilityResult((IntPtr)manager,
                            1, source, target, actor->r_PathConnectionMode, next, next));
                        *(int*)(manager + 0x18) = source == 4 ? gateFirst ? 11 : 10 : 15;
                        *(int*)(manager + 0x1C) = 10;
                        *(int*)(manager + 0xC0) = 1;
                    }
                    return 0;
                };

                Check(ProbeNativeManualPath(1, 12, 10, out bool usedLadder) && usedLadder && firstStart == 8,
                    "single foot soldier can prove a portal route from its cursor start");
                legs.Clear();
                Check(ProbeNativeManualPath(1, 17, 10, out usedLadder, fromMovementStart: true) && usedLadder,
                    $"ordered movement accepts both ladder transitions: {string.Join(", ", legs)}");
                Check(firstStart == 9, $"ordered movement checks the live next step (observed X={firstStart})");
                Check(new ReadOnlySpan<byte>(units + 1, sizeof(GameUnit)).SequenceEqual(actorBefore) &&
                    *(int*)(manager + 0x18) == 0 && *(int*)(manager + 0x1C) == 0 && *(int*)(manager + 0xC0) == 0 &&
                    records[1].r_RegisteredUnitCount == 0 && records[2].r_RegisteredUnitCount == 0,
                    "the ladder proof restores actor and builder state and reserves no portal slot");

                originalRegionPairReachability = (_, _, _, _, _) => 5;
                fixtureTick++;
                Check(TryProbeBuildingCursorLadder(1, units + 1, 8008, 8012),
                    "the building cursor accepts a route via the native ladder to the exact approach tile");
                records[1].r_RegisteredUnitCount = 49;
                Check(TryProbeBuildingCursorLadder(1, units + 1, 8008, 8012),
                    "the last free ladder participant slot can qualify the building cursor");
                records[1].r_RegisteredUnitCount = 50;
                Check(!TryProbeBuildingCursorLadder(1, units + 1, 8008, 8012),
                    "filling the last slot in the same tick invalidates the previously positive ladder answer");
                records[1].r_RegisteredUnitCount = 49;
                Check(TryProbeBuildingCursorLadder(1, units + 1, 8008, 8012),
                    "freeing the same slot in the same tick invalidates the negative answer");
                records[1].r_RegisteredUnitCount = 0;
                records[1].r_IsEnabledOrOpen = 0;
                records[2].r_IsEnabledOrOpen = 0;
                Check(!TryProbeBuildingCursorLadder(1, units + 1, 8008, 8012),
                    "without a live ladder the building cursor cannot reuse its earlier witness");
                records[1].r_IsEnabledOrOpen = 1;
                records[2].r_IsEnabledOrOpen = 1;

                blockedEntry = true;
                Check(!ProbeNativeManualPath(1, 12, 10), "ladder without a traversable first tile leg is excluded");
                blockedEntry = false;
                blockedExit = true;
                Check(!ProbeNativeManualPath(1, 12, 10), "ladder without a legal dry route from the far exit is excluded");
                blockedExit = false;
                disallowedLadderTile = 8011;
                Check(!ProbeNativeManualPath(1, 12, 10), "ladder does not bypass the actor's entry surface policy");
                disallowedLadderTile = -1;

                records[1].r_OwnerOrAccessPlayerId = 2;
                Check(ProbeNativeManualPath(1, 12, 10), "allied currently selected ladder is usable");
                records[1].r_OwnerOrAccessPlayerId = 3;
                Check(!ProbeNativeManualPath(1, 12, 10), "enemy ladder does not become an authorized transition");
                records[1].r_OwnerOrAccessPlayerId = 1;
                records[1].r_IsEnabledOrOpen = 0;
                Check(!ProbeNativeManualPath(1, 12, 10), "removed portal is excluded immediately");
                records[1].r_IsEnabledOrOpen = 1;
                units[2].r_AIState = 0;
                Check(!ProbeNativeManualPath(1, 12, 10), "ladder whose installed state ended is excluded before portal refresh");
                units[2].r_AIState = NativeInstalledLadderState;
                records[1].r_SubjectGlobalId--;
                Check(!ProbeNativeManualPath(1, 12, 10), "a reused ladder slot does not authorize an old route");
                records[1].r_SubjectGlobalId++;
                records[1].r_RegisteredUnitCount = 50;
                Check(!ProbeNativeManualPath(1, 12, 10), "full portal does not produce a false executable witness");
                records[2] = MakeRecord(3, 10, 13, 4, 5);
                disallowedLadderTile = 8013;
                Check(!ProbeNativeManualPath(1, 12, 10), "shared approaches honor the portal that native load ranking selects");
                records[2].r_RegisteredUnitCount = 1;
                records[1].r_RegisteredUnitCount = 1;
                Check(ProbeNativeManualPath(1, 12, 10), "shared approach ties use the first portal, as DF720 does");

                int macroChecks = 0;
                originalRegionPairReachability = (_, _, _, target, _) => { macroChecks++; return target == 5 ? 5 : 0; };
                Dictionary<(int Source, int Mode), bool> ladderStarts = null;
                Check(CanProbeLadderAfterRejectedClimb(1, units + 1, 8012, ref ladderStarts) &&
                    CanProbeLadderAfterRejectedClimb(1, units + 1, 8012, ref ladderStarts) && macroChecks == 1,
                    "climb-only rejection preserves the live ladder witness with one macro check per source profile");
                ladderStarts = null;
                Check(!CanProbeLadderAfterRejectedClimb(1, units + 1, 8017, ref ladderStarts) && macroChecks == 2,
                    "irrelevant ladder does not enable full probes for an unrelated target");

                int callsBefore = crossComponentCalls;
                units[1].r_PathConnectionMode = (ushort)PathConnectionQueryMode.ExcludeLadderClimb;
                Check(!ProbeNativeManualPath(1, 12, 10) && crossComponentCalls == callsBefore + 1,
                    "a non-climbing movement profile never stages a ladder probe");

                units[1].r_PathConnectionMode = (ushort)PathConnectionQueryMode.IncludeAll;
                records[1] = MakeRecord(2, 10, 11, 4, 5);
                records[1].r_ConnectionClass = PathConnectionClass.GatehouseSmall;
                records[1].r_PathComponentC = 7;
                records[1].r_BuildingId = 12;
                records[2] = MakeRecord(3, 15, 16, 5, 6);
                GameBuilding gate = new() { r_AliveState = AliveState.IsAlive, r_GlobalId = records[1].r_SubjectGlobalId };
                APIShared.BuildingAccess.Gate = &gate;
                gateDryLeg = true;
                legs.Clear();
                Check(ProbeNativeManualPath(1, 17, 10, out usedLadder) && usedLadder &&
                    legs.Contains("8/4 to 11/5") && legs.Contains("11/5 to 15/5"),
                    $"mandatory gate must cross to its far endpoint before the ladder: {string.Join(", ", legs)}");
                gateDryLeg = false;
                Check(!ProbeNativeManualPath(1, 17, 10), "a closed directional dry gate leg cannot qualify the ladder");
                gateDryLeg = true;
                gate.r_GlobalId++;
                Check(!ProbeNativeManualPath(1, 17, 10), "a stale gate record cannot qualify the ladder");
                gate.r_GlobalId--;
                records[1].r_RegisteredUnitCount = 50;
                Check(!ProbeNativeManualPath(1, 17, 10), "a full gate portal cannot qualify the ladder");

                // Turn the first cross-PCL leg into a supplemental ground arc. Native
                // DF720's simulated coordinates cannot be used to guess the later ladder.
                records[1] = default;
                records[2].r_RecordGlobalId = 24;
                var nativePlan = originalCentralMovementPlan;
                bool bridgePassable = true;
                bool suffixPassable = true;
                originalCentralMovementPlan = (ptr, id, x, y) =>
                {
                    if (units[id].r_CurrentPositionTileId is 8008 or 8009 && x == 15 && y == 10)
                    {
                        legs.Add("bridge dry prefix to 15/5");
                        return bridgePassable ? 1 : 0;
                    }
                    if (units[id].r_CurrentPositionTileId == 8016 && x == 17 && y == 10 && !suffixPassable) return 0;
                    return nativePlan(ptr, id, x, y);
                };
                originalRegionPairReachability = (_, _, _, _, _) => 0;
                GroundPortals.Mixed = (player, source, target, actor) =>
                    player == 1 && source == 4 && target == 6 && actor == 1;
                GroundPortalMixedLadders.Selection = (actor, source, target) =>
                    actor == 1 && source == 4 && target == 6
                        ? new GroundPortalLadderSelection(2, 24, 103, true, 8015, 8016, 5, 6)
                        : null;
                ladderStarts = null;
                units[2].r_PathConnectionMode = (ushort)PathConnectionQueryMode.IncludeAll;
                units[2].r_CurrentPositionTileId = 8008;
                units[2].r_ControllableForPlayerId = 1;
                Check(!CanProbeLadderAfterRejectedClimb(2, units + 2, 8017, ref ladderStarts) &&
                    CanProbeLadderAfterRejectedClimb(1, units + 1, 8017, ref ladderStarts),
                    "a region-only cursor rejection cannot suppress the next actor's mixed ladder");
                legs.Clear();
                Check(ProbeNativeManualPath(1, 17, 10, out usedLadder) && usedLadder &&
                    legs.Contains("bridge dry prefix to 15/5") && legs.Contains("16/6 to 17/6"),
                    "mixed proof walks the bridge to the selected ladder, then approaches the exact destination");
                fixtureTick++;
                Check(TryProbeBuildingCursorLadder(1, units + 1, 8008, 8017),
                    "the building prefilter allows a supplemental route to the exact probe");
                bridgePassable = false;
                Check(!TryProbeBuildingCursorLadder(1, units + 1, 8008, 8017),
                    "a supplemental macro route cannot substitute for its blocked dry prefix or reuse a positive answer");
                bridgePassable = true;
                suffixPassable = false;
                Check(!ProbeNativeManualPath(1, 17, 10), "the selected mixed ladder does not bypass a blocked suffix");
                suffixPassable = true;
                units[1].r_PathConnectionMode = (ushort)PathConnectionQueryMode.LadderClimbOnly;
                Check(!ProbeNativeManualPath(1, 17, 10), "bridge-plus-ladder witness cannot broaden the native ladder-only mode");
                units[1].r_PathConnectionMode = (ushort)PathConnectionQueryMode.IncludeAll;
                records[2].r_RecordGlobalId++;
                Check(!ProbeNativeManualPath(1, 17, 10), "stale selected witness cannot authorize a reused ladder record");
                records[2].r_RecordGlobalId--;
                records[2].r_RegisteredUnitCount = 50;
                Check(!ProbeNativeManualPath(1, 17, 10), "the selected mixed ladder still requires a vacant participant slot");
                records[2].r_RegisteredUnitCount = 0;
                var mixedBatch = new ManualRegionAdmissionBatch();
                try
                {
                    mixedBatch.Reset(1);
                    mixedBatch.Add(2, 102, 4, (int)PathConnectionQueryMode.IncludeAll, true, true);
                    mixedBatch.Add(1, 101, 4, (int)PathConnectionQueryMode.IncludeAll, true, true);
                    mixedBatch.Evaluate(1, 6, (_, _, _, _) => 0,
                        checkDryLadder: member => ProbeMixedDryLadderMember(member, 8017, 17, 10));
                    Check(mixedBatch.Queries == 1 && mixedBatch.Reachable == 1 && mixedBatch.Excluded == 1 &&
                        mixedBatch.Members[0].Decision == ManualRegionAdmission.Excluded &&
                        mixedBatch.Members[1].Decision == ManualRegionAdmission.Reachable,
                        "one shared native rejection retains actor-specific mixed admission");
                }
                finally { Marshal.FreeHGlobal(mixedBatch.NativeState); }
                GroundPortals.Mixed = null;
                GroundPortalMixedLadders.Selection = null;
                Check(new ReadOnlySpan<byte>(units + 1, sizeof(GameUnit)).SequenceEqual(actorBefore) &&
                    *(int*)(manager + 0x18) == 0 && *(int*)(manager + 0x1C) == 0 && *(int*)(manager + 0xC0) == 0 &&
                    records[2].r_RegisteredUnitCount == 0,
                    "mixed ladder proof restores the complete actor and scratch without reserving a participant");
                originalCentralMovementPlan = nativePlan;

                // WEG-05 route graph rule (ClassifyMemberRoute): the field names the first stage; this rule
                // binds the ladder by DF720's ranking with the command's load and never stores chain state.
                records[1] = records[2] = default;
                APIShared.BuildingAccess.Gate = null;
                units[1].Digger = true;
                TraversalEnabled = true;
                var slotless = new SlotlessLadderRuntime();
                slotless.Ladders.Add(new SlotlessLadderRuntime.Ladder { Id = 2, EntryTile = 8010, ExitTile = 8011, EntryComponent = 4, ExitComponent = 5 });
                SlotlessLadderCandidate.Runtime = slotless;
                PlanScope wetStage = null;
                // Script: from the start the route's first stage ends at ladder 2 (8010 -> 8011); with portals
                // excluded by load or without ladder edges no route exists in this graph.
                Traversal = new MaintenanceProvider { Graph = (x, y, moat, portals) => portals == 1
                    ? (ManualRegionAdmission.Reachable, new ManualRouteStage { Ladder = true, LadderId = 2, EntryX = 10, EntryY = 10,
                        ExitX = 11, ExitY = 10, StagePlan = wetStage })
                    : (ManualRegionAdmission.Excluded, default) };
                int graphBudget = 100;
                bool graphRefreshed = false;
                // ladder -> moat (crest -> island) and every other order: only the first stage is bound here.
                Check(ClassifyMemberRoute(units + 1, 1, 1, 30, 10, false, false, ref graphBudget, ref graphRefreshed, null,
                        out PlanScope moatPlan, out SlotlessLadderApproach approach) == ManualRegionAdmission.Reachable &&
                    moatPlan == null && approach is { EntryTile: 8010, ExitTile: 8011, TargetX: 30, TargetY: 10, Stage: null },
                    "a dry first stage binds the ladder approach and keeps the final target for the landing replan");
                wetStage = new PlanScope(1, 10, 10);
                Check(ClassifyMemberRoute(units + 1, 1, 1, 30, 10, false, false, ref graphBudget, ref graphRefreshed, null,
                        out _, out approach) == ManualRegionAdmission.Reachable && ReferenceEquals(approach.Stage, wetStage),
                    "a wet first stage rides on the approach (moat -> ladder)");
                wetStage = null;
                // Cursor = click: the local UI asks the same rule (no load, no simulation writes).
                Check(ClassifyMemberRoute(units + 1, 1, 1, 30, 10, true, false, ref graphBudget, ref graphRefreshed, null,
                        out _, out SlotlessLadderApproach cursorApproach) == ManualRegionAdmission.Reachable &&
                    cursorApproach.EntryTile == 8010, "the cursor witness takes the click's first stage");
                LadderGroundCursorTests(units, () => wetStage = new PlanScope(1, 10, 10));
                wetStage = null;
                // G15: DF720 ranking with the earlier members of the same command (equal distances).
                slotless.Ladders.Add(new SlotlessLadderRuntime.Ladder { Id = 3, EntryTile = 8008, ExitTile = 8011, EntryComponent = 4, ExitComponent = 5 });
                var load = new RouteLadderLoad();
                var chosen = new List<int>();
                for (int member = 0; member < 3; member++)
                {
                    Check(ClassifyMemberRoute(units + 1, 1, 1, 30, 10, false, false, ref graphBudget, ref graphRefreshed, load,
                        out _, out approach) == ManualRegionAdmission.Reachable, "every member of the pair finds a ladder");
                    chosen.Add(approach.Ladder.Id);
                }
                Check(string.Join(",", chosen) == "2,3,2", "members spread like DF720: distance + 8 x load, ties to the lower id: " + string.Join(",", chosen));
                // Capacity 50 limits active reservations, never the reachability of a full pair.
                slotless.Ladders.RemoveAt(1);
                slotless.Ladders[0].Participants = 49;
                load = new RouteLadderLoad();
                Check(ClassifyMemberRoute(units + 1, 1, 1, 30, 10, false, false, ref graphBudget, ref graphRefreshed, load,
                    out _, out _) == ManualRegionAdmission.Reachable, "the last free participant slot is usable");
                Check(ClassifyMemberRoute(units + 1, 1, 1, 30, 10, false, false, ref graphBudget, ref graphRefreshed, load,
                    out _, out approach) == ManualRegionAdmission.Reachable && approach?.Ladder.Id == 2 && !load.Full.Contains(2),
                    "a member keeps the route when a ladder filled by the command must wait for capacity");
                // Building attack cursor (Serie 14 g17-building / g14): with every ladder slotless there is no
                // enabled native ladder; that native-portal precondition must not close the route graph stage.
                fixtureTick++;
                buildingRouteGraphChecks = 4;
                foreach (ushort mode in new[] { (ushort)PathConnectionQueryMode.IncludeAll, (ushort)PathConnectionQueryMode.ExcludeLadderClimb })
                {
                    units[1].r_PathConnectionMode = mode;
                    Check(TryProbeBuildingCursorLadder(1, units + 1, 8008, 8012),
                        "the building cursor asks the route graph without native ladders, in any route mode: " + mode);
                }
                ManualCommandsEnabled = false;
                Check(TryProbeBuildingCursorLadder(1, units + 1, 8008, 8012),
                    "ladder stages are a base capability, also without the improved manual commands (12.12.2026)");
                ManualCommandsEnabled = true;
                buildingRouteGraphChecks = 0;
                Check(!TryProbeBuildingCursorLadder(1, units + 1, 8008, 8012), "outside a cursor decision the graph is not asked");
                units[1].r_PathConnectionMode = (ushort)PathConnectionQueryMode.IncludeAll;
                // Without ladder edges (no installed ladder, or a class/owner the graph filters) the portal class is 0.
                slotless.Ladders.Clear();
                Check(ClassifyMemberRoute(units + 1, 1, 1, 30, 10, false, false, ref graphBudget, ref graphRefreshed, null,
                    out _, out approach) == ManualRegionAdmission.Excluded && approach == null,
                    "a unit without a usable ladder edge gets no ladder route");
                units[1].Digger = false;
                TraversalEnabled = false;
                int queries = Traversal.GraphQueries;
                Check(ClassifyMemberRoute(units + 1, 1, 1, 30, 10, false, false, ref graphBudget, ref graphRefreshed, null,
                    out _, out _) == ManualRegionAdmission.Unknown && Traversal.GraphQueries == queries,
                    "a member that may neither cross a moat nor climb a ladder asks no graph");
                SlotlessLadderCandidate.Runtime = null;                *(int*)manager = 3;
                TraversalEnabled = false;
                Console.WriteLine("PASS: native gate and ladder probe legs, multiple transitions, topology/identity guards and scratch restoration.");
            }
            finally
            {
                GroundPortals.Mixed = null;
                GroundPortalMixedLadders.Selection = null;
                Array.Clear(records);
                APIShared.BuildingAccess.Gate = null;
                APIShared.UnitAccess.UnitCapacity = previousCapacity;
                APIShared.UnitAccess.Units = null;
                NativeMemory.Free(nativeProbeRectangle);
                NativeMemory.Free(nativeProbeGrid);
                NativeMemory.Free(allocation);
                NativeMemory.Free(units);
            }
        }

        // Run 038 (b-moat-ladder-moat, b-descent): without the improved manual commands the ground cursor asked only
        // the moat topology, which has no ladder edge, while the click (traversal-only admission, group leader query,
        // member replan) takes the route graph's first stage to a slotless ladder. The ground cursor must offer what
        // that click executes, and nothing else: no moat-only widening, no wall target, no change with the member rule.
        private void LadderGroundCursorTests(GameUnit* units, Action useWetStage)
        {
            byte* availability = (byte*)NativeMemory.Alloc(800 * 800);
            uint* flags = (uint*)NativeMemory.AllocZeroed(800 * 800 * sizeof(uint));
            var graph = Traversal.Graph;
            ushort commandable = units[1].N000000DB;
            try
            {
                movementTargetAvailability = availability; tileFlags = flags;
                new Span<byte>(availability, 800 * 800).Fill(1);
                pathRegionGrid[8030] = 6;
                units[1].N000000DB = 1;
                var ground = new AttackCursorPairScope { TargetX = 30, TargetY = 10 };
                ManualCommandsEnabled = false;
                Traversal.CursorMoatWitness = false;
                int traversalQueries = Traversal.CursorTraversalQueries;
                // crest -> ladder -> moat -> island: dry first stage to the ladder entry.
                Check(TryQualifyCapturedGroupCursorRoute(ground, new[] { 1 }, "ladder", out AttackCursorPairScope bound,
                        out CursorGroupRouteSummary group) && group.AllowFallback && bound.UnitId == 1 && bound.GroupCursorAuthorized &&
                    bound.GroupSelectionSignature == "ladder" && Traversal.CursorTraversalQueries == traversalQueries + 1,
                    "without the member rule a ground route over a slotless ladder offers Move after the moat witness found none");
                // moat -> ladder -> moat: a wet first stage to the ladder entry.
                useWetStage();
                Check(TryQualifyCapturedGroupCursorRoute(ground, new[] { 1 }, "ladder", out bound, out group) && group.AllowFallback &&
                    bound.UnitId == 1, "a wet first stage to the ladder offers Move as well");
                // The moat witness keeps its own answer; the ladder graph is asked only when it found nothing.
                Traversal.CursorMoatWitness = true;
                int graphQueries = Traversal.GraphQueries;
                Check(TryQualifyCapturedGroupCursorRoute(ground, new[] { 1 }, "moat", out bound, out group) && group.AllowFallback &&
                    Traversal.GraphQueries == graphQueries, "a moat-only witness is kept and asks no ladder graph");
                Traversal.CursorMoatWitness = false;
                // A moat-only route of the graph stays with the moat witness (no widening of moat routes).
                Traversal.Graph = (x, y, moat, portals) => (ManualRegionAdmission.Reachable, default);
                Check(TryQualifyCapturedGroupCursorRoute(ground, new[] { 1 }, "moat-only", out bound, out group) && !group.AllowFallback &&
                    bound == null, "only a first stage that ends at a ladder is witnessed here");
                Traversal.Graph = graph;
                // Wall targets and other interactions keep SlotlessLadderMoveCursor and its Vanilla exception.
                var wall = new AttackCursorPairScope { TargetX = 30, TargetY = 10, OrdinaryGroundMove = false };
                Check(TryQualifyCapturedGroupCursorRoute(wall, new[] { 1 }, "wall", out bound, out group) && !group.AllowFallback,
                    "no ladder ground witness outside an ordinary ground move");
                // Members that cannot be commanded by the native group move give no witness.
                units[1].N000000DB = 0;
                Check(TryQualifyCapturedGroupCursorRoute(ground, new[] { 1 }, "gate", out bound, out group) && !group.AllowFallback,
                    "a member the native group move never admits gives no witness");
                units[1].N000000DB = 1;
                // With the member rule the click admission's own witness decides; the ladder ground witness stays out.
                ManualCommandsEnabled = true;
                graphQueries = Traversal.GraphQueries;
                Check(!TryQualifyLadderGroundWitness(ground, new[] { 1 }, "rule", ref bound, ref group) && Traversal.GraphQueries == graphQueries,
                    "the ladder ground witness is inactive with the improved manual commands");
            }
            finally
            {
                Traversal.Graph = graph; Traversal.CursorMoatWitness = false; ManualCommandsEnabled = true;
                pathRegionGrid[8030] = 0; units[1].N000000DB = commandable;
                movementTargetAvailability = null; tileFlags = null;
                NativeMemory.Free(flags); NativeMemory.Free(availability);
            }
        }

        private static PathConnectionRecord MakeRecord(int id, int near, int far, int a, int b) => new()
        {
            r_IsActive = 1, r_ConnectionClass = PathConnectionClass.LadderClimb, r_IsEnabledOrOpen = 1,
            r_UnitId = id, r_SubjectGlobalId = (uint)(100 + id), r_OwnerOrAccessPlayerId = 1,
            r_EntryTileId = 8000 + near, r_EntryTilePositionX = near, r_EntryTilePositionY = 10,
            r_ExitTileId = 8000 + far, r_ExitTilePositionX = far, r_ExitTilePositionY = 10,
            r_PathComponentA = a, r_PathComponentB = b
        };
    }
}
