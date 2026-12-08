using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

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

namespace CommandFixture
{
    internal sealed class GamePathingManagerAPI
    {
        internal static readonly GamePathingManagerAPI Instance = new();
        internal readonly PathConnectionRecord[] Records = new PathConnectionRecord[4];
        internal Span<PathConnectionRecord> GetPathConnectionRecords() => Records;
        internal bool CanUnitTypeUsePathConnectionClass(eChimps type, PathConnectionClass connectionClass) => true;
    }

    public unsafe partial class UnitCommandPathRuntime
    {
        private int disallowedLadderTile = -1;
        private readonly LadderSettings settings = new();
        private sealed class LadderSettings { internal bool EnableLadderAttackPathfindingFix = true; }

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
                Check(CanProbeLadderAfterRejectedClimb(units + 1, 8012, ref ladderStarts) &&
                    CanProbeLadderAfterRejectedClimb(units + 1, 8012, ref ladderStarts) && macroChecks == 1,
                    "climb-only rejection preserves the live ladder witness with one macro check per source profile");
                ladderStarts = null;
                Check(!CanProbeLadderAfterRejectedClimb(units + 1, 8017, ref ladderStarts) && macroChecks == 2,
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

                records[1] = default;
                records[2].r_RecordGlobalId = 24;
                units[1].Digger = true;
                TraversalEnabled = true;
                Traversal = new MaintenanceProvider { WetPrefix = (x, y) => x == 15 && y == 10 };
                originalRegionPairReachability = (_, _, source, target, _) =>
                {
                    *(int*)(manager + 0xC0) = source == 5 && target == 6 ? 1 : 0;
                    return source == 5 && target == 6 ? 6 : 0;
                };
                int remaining = 0;
                bool refreshed = false;
                var destinationPlan = new PlanScope(1, 17, 10);
                legs.Clear();
                Check(TryFindWetLadderRoute(units + 1, 1, destinationPlan, 17, 10, ref remaining, ref refreshed) &&
                    destinationPlan.WetLadder is { Component: 5, Next: 6, Slot: 2, RecordIdentity: 24 } &&
                    destinationPlan.WetLadder.Prefix is { TargetX: 15, RouteStartX: 9, ExactRouteEndpoints: true } &&
                    legs.Contains("16/6 to 17/6"), "bounded wet prefix still binds the real start and ladder entrance with no field budget left");
                Check(TryFindWetLadderRoute(units + 1, 1, null, 17, 10, ref remaining, ref refreshed),
                    "the bounded wet cursor proof reaches the same far tile through the ladder");
                ManualCommandsEnabled = false;
                buildingWetLadderCursorSearch = new WetLadderCursorSearch { Remaining = 2 };
                Check(TryProbeBuildingCursorLadder(1, units + 1, 8008, 8017),
                    "the building cursor can qualify the wet attack with only moat traversal and ladder fixes enabled");
                ManualCommandsEnabled = true;
                completedMoatTiles.Add(8008);
                ushort dryRegion = pathRegionGrid[8008];
                pathRegionGrid[8008] = 0;
                buildingWetLadderCursorSearch = new WetLadderCursorSearch { Remaining = 2 };
                Check(TryProbeBuildingCursorLadder(1, units + 1, 8008, 8017),
                    "a cursor source on a completed moat can still reach the ladder from the live movement start");
                pathRegionGrid[8008] = dryRegion;
                completedMoatTiles.Remove(8008);
                buildingWetLadderCursorSearch = default;
                Check(MatchesWetLadderChoice(units + 1, destinationPlan.WetLadder), "the execution rechecks the exact ladder slot");
                records[2].r_RecordGlobalId++;
                Check(!MatchesWetLadderChoice(units + 1, destinationPlan.WetLadder), "a replacement portal does not inherit the staged prefix");
                Traversal.WetPrefix = (x, y) => false;
                Check(!TryFindWetLadderRoute(units + 1, 1, null, 17, 10, ref remaining, ref refreshed),
                    "a connected dry ladder is insufficient when the owner's wet prefix is blocked");
                Traversal.CursorWetPrefix = (x, y) => x == 15 && y == 10;
                var cursorSearch = new WetLadderCursorSearch { Remaining = 2 };
                Check(TryFindWetLadderRoute(units + 1, 1, null, 17, 10, ref remaining, ref refreshed, ref cursorSearch, out _) &&
                    cursorSearch.Remaining == 1, "the alternative exact reverse-field entrance uses the group's shared cursor budget");
                cursorSearch.Remaining = 0;
                Check(!TryFindWetLadderRoute(units + 1, 1, null, 17, 10, ref remaining, ref refreshed, ref cursorSearch, out bool budgetLimited) && budgetLimited,
                    "exhausting a cursor slice cannot invent an eligible route");

                int wetFieldProbes = 0;
                Traversal.CursorWetPrefix = (x, y) => ++wetFieldProbes == 2 && x == 15 && y == 10;
                cursorSearch = new WetLadderCursorSearch { Remaining = 1 };
                Check(!ProbeNativeCursorPath(1, 17, 10, true, ref cursorSearch) && cursorSearch.Remaining == 0 && wetFieldProbes == 1,
                    "the first cursor probe uses its last expansion without proving or rejecting the wet prefix");
                cursorSearch = new WetLadderCursorSearch { Remaining = 2 };
                Check(ProbeNativeCursorPath(1, 17, 10, true, ref cursorSearch) && wetFieldProbes == 2,
                    "fresh budget can finish the same unit and target in the same tick");
                cursorSearch.Remaining = 0;
                Check(ProbeNativeCursorPath(1, 17, 10, true, ref cursorSearch) && wetFieldProbes == 2,
                    "a proved wet route can still be reused without extra field work");

                fixtureTick++;
                Traversal.CursorWetPrefix = (_, _) => { wetFieldProbes++; return false; };
                cursorSearch = new WetLadderCursorSearch { Remaining = 2 };
                Check(!ProbeNativeCursorPath(1, 17, 10, true, ref cursorSearch) && cursorSearch.Remaining == 1,
                    "a completed negative field check leaves budget unused");
                Check(!ProbeNativeCursorPath(1, 17, 10, true, ref cursorSearch) && wetFieldProbes == 3,
                    "a completed negative answer can still be reused without extra field work");
                Traversal.WetPrefix = (x, y) => x == 15 && y == 10;
                TraversalEnabled = false;
                Check(!TryFindWetLadderRoute(units + 1, 1, destinationPlan, 17, 10, ref remaining, ref refreshed),
                    "turning off additional moat traversal removes the wet prefix");
                Console.WriteLine("PASS: native gate and ladder probe legs, multiple transitions, topology/identity guards and scratch restoration.");
            }
            finally
            {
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
