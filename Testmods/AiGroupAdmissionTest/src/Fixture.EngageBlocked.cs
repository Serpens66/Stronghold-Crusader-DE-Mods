#if ENGAGE_MELEE_OBSERVATION
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Buildings;
using APIShared.Pathfinding;
using APIShared.Simulation;
using APIShared.Units;
using APIShared.Units.AiMilitary;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace AiGroupAdmissionTest
{
    internal sealed partial class Fixture
    {
        private const int BlockedTarget = 1639;
        private const uint BlockedTargetGlobal = 1394150;
        private const int BlockedPreparationTick = 121907, BlockedOriginalProducerTick = 121908;
        private const int TileValidationStatus = 0x204E6E4, TileValidationReason = 0x204E704;
        private const int PersistentGateX = 280, PersistentGateY = 350, PersistentGateSize = 5;

        // The four search bands enclose the audited melee-search area of the copied save.
        // Read live occupancy and vegetation, which can differ from the serialized map.
        private static readonly (int X, int Y)[] BlockedCorners = {
            (263,352), (303,352), (303,397), (263,397), (263,352)
        };
        private static readonly (int X, int Y)[] Cardinal = { (1,0), (0,1), (-1,0), (0,-1) };

        private readonly List<int> blockedMembers = new List<int>();
        private uint blockedGeneration;
        private int blockedVictim, blockedFailureTick;
        private volatile int blockedReplacementTick;
        private int persistentGateId, persistentAlternate, persistentStandX, persistentStandY;
        private uint persistentGateGlobal, persistentAlternateGlobal;
        private bool persistentGateVerified;
        private volatile int persistentReuseTick;
        private (int CacheId, uint CacheGlobal, uint LiveGlobal, AliveState Alive, int Health, int Fire) blockedLastState;
        private volatile bool blockedWorldReady;
        private string blockedWorldFailure;

        private void PrepareBlockedAtTick(int tick)
        {
            try
            {
                Require(tick < BlockedOriginalProducerTick, "Missed the fixture's pre-selection simulation tick.");
                Require(TryReadEngageGroup(out var group, out int phase, out int victim, out _) && phase == 6 &&
                    group.BuildingId == 0, "The phase 6 selector already ran or changed before contour setup.");
                PrepareBlockedTerrain(group, victim);
                Require(PathComponentRefresh.TryRefresh(force: true, out bool rebuilt, out string reason) && rebuilt, reason);
                CheckBlockedWorld();
                Require(blockedWorldReady, "The refreshed topology did not publish a new fixture generation.");
            }
            catch (Exception error)
            {
                blockedWorldFailure = error.Message;
                blockedWorldReady = true;
            }
        }

        private unsafe void PrepareBlockedTerrain(EngageGroup group, int victim)
        {
            Require(TryReadBlockedTarget(victim, out _), "The ranked farm does not match the prepared save.");
            Require(GameTribeManagerAPI.Instance.GetUnits(group.Id, blockedMembers) && blockedMembers.Count == 3,
                "Missing the three controlled blocked-fixture swordsmen.");
            foreach (int id in blockedMembers)
                Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                    unit->r_CurrentTilePositionX > 338,
                    "A controlled swordsman is not outside the fixture contour.");

            var tiles = GameTileManagerAPI.Instance;
            var pathing = GamePathingManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            var contour = FindBlockedContour(tiles);
            var cells = new HashSet<(int X, int Y)>();
            int maxLine = 0;
            for (int line = 1; line < contour.Count; line++)
            {
                var a = contour[line - 1];
                var b = contour[line];
                int length = Math.Max(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                maxLine = Math.Max(maxLine, length + 1);
                for (int distance = 0; distance <= length; distance++)
                    cells.Add((a.X + Math.Sign(b.X - a.X) * distance,
                        a.Y + Math.Sign(b.Y - a.Y) * distance));
            }
            blockedVictim = victim;
            var keep = players.GetPlayerKeepPosition(victim);
            Require(players.GetPlayerKeepId(victim) != 0, "The fixture builder has no current Keep.");
            var range = buildings.KeepProximityOverride;
            int priorRange = range.GetValue();
            int defaultRange = buildings.GetKeepProximityRange(tiles.GetCurrentMapSize());
            int maxKeepDistance = 0;
            foreach (var cell in cells)
                maxKeepDistance = Math.Max(maxKeepDistance,
                    Math.Max(Math.Abs(cell.X - (int)keep.X), Math.Abs(cell.Y - (int)keep.Y)));

            Require(EnemyProximityPolicies.QueryDiagnostic.State == NativeCapabilityState.Available,
                "The shared enemy-unit range predicate is unavailable.");
            int placementThread = Environment.CurrentManagedThreadId;
            int queries = 0;
            bool placing = false;
            Require(EnemyProximityPolicies.TryRegister(Plugin.Guid, EngageBlockedScenario, EnemyProximityPhase.Override,
                query => {
                    if (!placing || Environment.CurrentManagedThreadId != placementThread || query.PlayerId != victim ||
                        !cells.Contains((query.TileX, query.TileY))) return EnemyProximityDecision.None;
                    queries++;
                    return new EnemyProximityDecision(civilianRadius: 0, militaryRadius: 0);
                }, out EnemyProximityRegistration proximity, out string reason), reason);

            int stone = players.GetGoodAmount(victim, eGoods.STORED_STONE_BLOCKS);
            if (stone < maxLine) players.TryAddGood(victim, eGoods.STORED_STONE_BLOCKS, maxLine - stone);
            Require(players.GetGoodAmount(victim, eGoods.STORED_STONE_BLOCKS) >= maxLine,
                "Fixture builder has insufficient native Stone quota.");
            float lowCost = buildings.GetLowWallCostMultiplier(), highCost = buildings.GetHighWallCostMultiplier();
            if (EngagePersistentControl)
                for (int y = PersistentGateY; y < PersistentGateY + PersistentGateSize; y++)
                    for (int x = PersistentGateX; x < PersistentGateX + PersistentGateSize; x++) cells.Add((x, y));
            try
            {
                range.SetValue(500);
                Require(range.GetValue() == 500, "Could not set the fixture-only Keep range.");
                buildings.SetLowWallCostMultiplier(0f);
                buildings.SetHighWallCostMultiplier(0f);
                placing = true;
                proximity.SetEnabled(true);
                if (EngagePersistentControl) PlacePersistentGate(buildings, tiles, victim, contour);
                void PlaceWall((int X, int Y) a, (int X, int Y) b)
                {
                    buildings.CreateWall(victim, a.X, a.Y, b.X, b.Y, eMappers.MAPPER_WALL);
                    var tileManager = tiles.GetTileManager();
                    Require(Marshal.ReadInt32(tileManager, TileValidationStatus) == 0,
                        "Native wall validator rejected line " + a + ".." + b + " reason=" +
                        Marshal.ReadInt32(tileManager, TileValidationReason) + " priorRange=" + priorRange +
                        " defaultRange=" + defaultRange + " scopedQueries=" + queries);
                }
                for (int line = 1; line < contour.Count; line++)
                {
                    var a = contour[line - 1];
                    var b = contour[line];
                    if (line == 1 && EngagePersistentControl)
                    {
                        PlaceWall(a, (PersistentGateX - 1, a.Y));
                        PlaceWall((PersistentGateX + PersistentGateSize, a.Y), b);
                    }
                    else PlaceWall(a, b);
                }
            }
            finally
            {
                placing = false;
                proximity.SetEnabled(false);
                range.SetValue(priorRange);
                buildings.SetLowWallCostMultiplier(lowCost);
                buildings.SetHighWallCostMultiplier(highCost);
            }
            Require(range.GetValue() == priorRange && !proximity.IsEnabled &&
                buildings.GetLowWallCostMultiplier() == lowCost && buildings.GetHighWallCostMultiplier() == highCost,
                "Fixture-only wall settings were not restored.");
            Require(queries > 0 && EnemyProximityPolicies.QueryDiagnostic.State == NativeCapabilityState.Available,
                "No scoped native enemy-proximity query was applied.");
            Span<byte> owners = tiles.GetWallOwnerLayer();
            foreach (var cell in cells)
            {
                int tile = tiles.GetTileId(cell.X, cell.Y);
                if (EngagePersistentControl && IsInPersistentGate(cell.X, cell.Y))
                {
                    Require(tiles.GetTileBuildingId(tile) == persistentGateId, "Missing gate footprint at " + cell);
                    continue;
                }
                Require((tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) != 0 &&
                    (owners[tile] & 7) + 1 == victim, "Native wall is missing or has the wrong owner at " + cell);
            }
            blockedGeneration = pathing.GetComponentGeneration();
            int gateCells = EngagePersistentControl ? PersistentGateSize * PersistentGateSize : 0;
            EmitEngage("BLOCKED_WALLS wallCells=" + (cells.Count - gateCells) + " gateCells=" + gateCells +
                " owner=" + victim + " keep=" + keep + " maxKeepDistance=" + maxKeepDistance +
                " priorRange=" + priorRange + " defaultRange=" + defaultRange + " scopedQueries=" + queries);
        }

        private static bool IsInPersistentGate(int x, int y) =>
            x >= PersistentGateX && x < PersistentGateX + PersistentGateSize &&
            y >= PersistentGateY && y < PersistentGateY + PersistentGateSize;

        private unsafe void PlacePersistentGate(GameBuildingManagerAPI buildings, GameTileManagerAPI tiles, int victim,
            List<(int X, int Y)> contour)
        {
            var a = contour[0];
            var b = contour[1];
            Require(a.Y == b.Y && a.Y == PersistentGateY + 2 && a.X < PersistentGateX &&
                b.X >= PersistentGateX + PersistentGateSize, "The north wall moved outside the prepared gate aperture.");
            for (int y = PersistentGateY; y < PersistentGateY + PersistentGateSize; y++)
                for (int x = PersistentGateX; x < PersistentGateX + PersistentGateSize; x++)
                {
                    int tile = tiles.GetTileId(x, y);
                    Require(tiles.GetTilePropertyFlag(tile) == TilePropertyFlag.Free && tiles.GetTileBuildingId(tile) == 0 &&
                        tiles.GetTileUnitId(tile) == 0 && tiles.GetTileVegetationId(tile) == 0,
                        "The prepared gate footprint is occupied at " + x + "," + y);
                }

            int observed = 0;
            int placementThread = Environment.CurrentManagedThreadId;
            using (BuildingR3EventHooks.OnBuildingSpawn.Observable.Subscribe(args => {
                if (Environment.CurrentManagedThreadId == placementThread && args.Phase == EventHookPhase.Post &&
                    args.PlayerId == victim && args.Building == eStructs.STRUCT_GATE_INNER &&
                    args.TileX == PersistentGateX && args.TileY == PersistentGateY && args.ReturnValue > 0 &&
                    args.ReturnValue <= int.MaxValue)
                { observed++; persistentGateId = (int)args.ReturnValue; }
            }))
                // variation: this type may read the value as its direction, so the tested 0 stays.
                buildings.CreatePrefab(victim, PersistentGateX, PersistentGateY, eMappers.MAPPER_GATE_INNER,
                    BuildingScales.GetScale(eMappers.MAPPER_GATE_INNER), 0, bIsFree: true);
            Require(observed == 1, "Expected exactly one native gate spawn.");
            Require(BuildingAccess.TryGetById(buildings, persistentGateId, out GameBuilding* gate, out _) &&
                gate->r_PlayerIdOwner == victim && gate->r_BuildingType == eStructs.STRUCT_GATE_INNER,
                "The victim's gate at the prepared wall opening did not spawn.");
            persistentGateGlobal = gate->r_GlobalId;
            EmitEngage("PERSISTENT_GATE id=" + persistentGateId + "/" + persistentGateGlobal + " owner=" + victim);
        }

        private static List<(int X, int Y)> FindBlockedContour(GameTileManagerAPI tiles)
        {
            bool Admitted(int side, (int X, int Y) point)
            {
                if (point.X < 227 || point.X > 338 || point.Y < 335 || point.Y > 430 ||
                    (side == 0 && point.Y > 363) || (side == 1 && point.X < 300) ||
                    (side == 2 && point.Y < 393) || (side == 3 && point.X > 268) ||
                    !tiles.IsTileInsideMapBounds(point.X, point.Y)) return false;
                int tile = tiles.GetTileId(point.X, point.Y);
                TilePropertyFlag flags = tiles.GetTilePropertyFlag(tile);
                return flags == TilePropertyFlag.Free && tiles.GetTileBuildingId(tile) == 0 &&
                    tiles.GetTileUnitId(tile) == 0 && tiles.GetTileVegetationId(tile) == 0;
            }

            var contour = new List<(int X, int Y)> { BlockedCorners[0] };
            for (int side = 0; side < 4; side++)
            {
                var start = BlockedCorners[side];
                var end = BlockedCorners[side + 1];
                Require(Admitted(side, start) && Admitted(side, end), "Blocked contour corner is occupied on side " + side);
                var links = new Dictionary<(int X, int Y), (int X, int Y)> { [start] = start };
                var work = new Queue<(int X, int Y)>();
                work.Enqueue(start);
                while (work.Count != 0 && !links.ContainsKey(end))
                {
                    var point = work.Dequeue();
                    foreach (var offset in Cardinal)
                    {
                        var next = (point.X + offset.X, point.Y + offset.Y);
                        if (links.ContainsKey(next) || !Admitted(side, next)) continue;
                        links.Add(next, point);
                        work.Enqueue(next);
                    }
                }
                Require(links.ContainsKey(end), "No legal live wall line through terrain strip " + side);
                var steps = new List<(int X, int Y)> { end };
                for (var point = links[end]; point != start; point = links[point]) steps.Add(point);
                steps.Reverse();
                for (int index = 0; index < steps.Count - 1; index++)
                {
                    var current = steps[index];
                    var previous = index == 0 ? start : steps[index - 1];
                    var next = steps[index + 1];
                    if (next.X - current.X != current.X - previous.X || next.Y - current.Y != current.Y - previous.Y)
                        contour.Add(current);
                }
                contour.Add(end);
            }
            return contour;
        }

        private unsafe void CheckBlockedWorld()
        {
            var pathing = GamePathingManagerAPI.Instance;
            uint generation = pathing.GetComponentGeneration();
            if (generation == blockedGeneration) return;
            try
            {
                Require(TryReadEngageGroup(out var group, out int phase, out int victim, out _) && phase == 6 &&
                    victim == blockedVictim && group.BuildingId == 0 && TryReadBlockedTarget(victim, out _),
                    "The original rank already ran or the intended target changed before the new path generation.");
                Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(victim, out GamePlayerResources* resources) &&
                    resources != null && resources->r_TrackedBuildingCount <= 100, "Victim native candidate list is unavailable.");

                var tiles = GameTileManagerAPI.Instance;
                var buildings = GameBuildingManagerAPI.Instance;
                ushort sourceComponent = 0;
                foreach (int id in blockedMembers)
                {
                    Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit->r_TribeId == group.Id,
                        "Controlled melee membership changed after native wall construction.");
                    Require(pathing.TryGetPathComponentId(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY, out ushort component) &&
                        component != 0, "A controlled swordsman has no path component.");
                    Require(sourceComponent == 0 || component == sourceComponent, "The melee group was split between path components.");
                    sourceComponent = component;
                }

                bool Reachable(int x, int y) => pathing.TryGetPathComponentId(x, y, out ushort destination) && destination != 0 &&
                    pathing.ArePathComponentsConnected(engageOwner, sourceComponent, destination);
                for (int y = 365; y <= 393; y++)
                    for (int x = 270; x <= 298; x++)
                        Require(!Reachable(x, y), "An original melee search tile remains reachable at " + x + "," + y);

                bool foundTarget = false;
                int alternate = 0, standX = 0, standY = 0;
                uint alternateGlobal = 0;
                for (int index = 0; index < resources->r_TrackedBuildingCount; index++)
                {
                    int id = resources->r_BuildingIds[index];
                    if (id == BlockedTarget) { foundTarget = true; continue; }
                    if (alternate != 0 || !BuildingAccess.TryGetById(buildings, id, out GameBuilding* candidate, out _) ||
                        candidate->r_PlayerIdOwner != victim || candidate->r_AliveState != AliveState.IsAlive ||
                        candidate->r_BuildingType != eStructs.STRUCT_APPLEFARM ||
                        candidate->r_OccupyTileGridSize != 3 || candidate->r_OnFireTicks != 0) continue;
                    int x = candidate->r_TilePositionXBegin, y = candidate->r_TilePositionYBegin;
                    for (int dx = 0; dx < 3; dx++)
                    {
                        var positions = new[] { (x + dx, y - 1), (x + dx, y + 3), (x - 1, y + dx), (x + 3, y + dx) };
                        foreach (var cell in positions)
                        {
                            if (!tiles.IsTileInsideMapBounds(cell.Item1, cell.Item2)) continue;
                            int tile = tiles.GetTileId(cell.Item1, cell.Item2);
                            if (!tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileUnitId(tile) != 0 ||
                                !Reachable(cell.Item1, cell.Item2)) continue;
                            alternate = id;
                            alternateGlobal = candidate->r_GlobalId;
                            standX = cell.Item1;
                            standY = cell.Item2;
                            break;
                        }
                        if (alternate != 0) break;
                    }
                }
                Require(foundTarget && alternate != 0, "Expected original target and an accessible same-type candidate in the native list.");
                persistentAlternate = alternate;
                persistentAlternateGlobal = alternateGlobal;
                persistentStandX = standX;
                persistentStandY = standY;
                EmitEngage("BLOCKED_VALIDATED generation=" + blockedGeneration + "->" + generation +
                    " source=" + sourceComponent + " alternate=" + alternate + "/" + alternateGlobal +
                    " stand=" + standX + "," + standY);
            }
            catch (Exception error) { blockedWorldFailure = error.Message; }
            finally { blockedWorldReady = true; }
        }

        private unsafe bool CheckPersistentGateAccess(bool report = true)
        {
            persistentGateVerified = false;
            if (!blockedWorldReady || blockedWorldFailure != null) return false;
            var pathing = GamePathingManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            if (!TryReadEngageGroup(out var group, out int phase, out _, out _) || phase != 6 ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(group.Id, out GameTribe* tribe) || tribe == null ||
                !UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* leader, out _) ||
                !BuildingAccess.TryGetById(buildings, persistentGateId, out GameBuilding* gate, out _) ||
                gate->r_GlobalId != persistentGateGlobal || gate->r_PlayerIdOwner != blockedVictim ||
                !pathing.TryGetPathConnectionRecordByBuildingId(persistentGateId, out PathConnectionRecord* portal) || portal == null ||
                portal->r_SubjectGlobalId != persistentGateGlobal || portal->r_OwnerOrAccessPlayerId != blockedVictim ||
                portal->r_EntryTilePositionX != portal->r_ExitTilePositionX ||
                !pathing.TryGetPathComponentId(286, 380, out ushort farm) || farm == 0 ||
                !pathing.TryGetPathComponentId(leader->r_CurrentTilePositionX, leader->r_CurrentTilePositionY, out ushort outside) || outside == 0)
                return false;
            bool ownerRoute = pathing.ArePathComponentsConnected(blockedVictim, outside, farm);
            bool attackerRoute = pathing.ArePathComponentsConnected(engageOwner, outside, farm);
            bool alternateRoute = pathing.TryGetPathComponentId(persistentStandX, persistentStandY, out ushort stand) &&
                pathing.ArePathComponentsConnected(engageOwner, outside, stand) &&
                BuildingAccess.TryGetById(buildings, persistentAlternate, out GameBuilding* alternate, out _) &&
                alternate->r_GlobalId == persistentAlternateGlobal && alternate->r_AliveState == AliveState.IsAlive;
            if (report)
                EmitEngage("PERSISTENT_GATE_ACCESS open=" + portal->r_IsEnabledOrOpen + " regions=" +
                    outside + "/" + farm + " owner=" + ownerRoute + " attacker=" + attackerRoute + " alternate=" + alternateRoute);
            persistentGateVerified = ownerRoute && !attackerRoute && alternateRoute;
            return persistentGateVerified;
        }

        internal unsafe void RecordPersistentCacheUse(int building, uint global)
        {
            if (!EngagePersistentControl || !persistentGateVerified || blockedFailureTick == 0 || persistentReuseTick != 0 ||
                building != BlockedTarget || global != BlockedTargetGlobal ||
                !SimulationTickEvents.TryGetCurrentTick(out int tick) || tick <= blockedFailureTick ||
                !CheckPersistentGateAccess(report: false) || !TryReadBlockedTarget(blockedVictim, out _)) return;
            persistentReuseTick = tick;
            EmitEngage("PERSISTENT_LIVE_CACHE_REUSE afterTicks=" + (tick - blockedFailureTick) + " target=" + building + "/" + global +
                " originalFarm=" + DescribeBlockedFarm());
        }

        private static unsafe bool TryReadBlockedTarget(int owner, out GameBuilding* building) =>
            BuildingAccess.TryGetById(GameBuildingManagerAPI.Instance, BlockedTarget, out building, out _) &&
            building->r_GlobalId == BlockedTargetGlobal && building->r_PlayerIdOwner == owner &&
            building->r_AliveState == AliveState.IsAlive && building->r_OnFireTicks == 0 &&
            building->r_BuildingType == eStructs.STRUCT_APPLEFARM && building->r_OccupyTileGridSize == 3 &&
            building->r_TilePositionXBegin == 283 && building->r_TilePositionYBegin == 378;

        private unsafe void RecordBlockedOutcome(MeleeAttackPointObservation result, EngageGroup group)
        {
            if (!blockedWorldReady || blockedWorldFailure != null || group.BuildingId != result.BuildingId ||
                group.BuildingGlobal != result.BuildingGlobalId ||
                (EngageFixedControl && (!persistentGateVerified || !TryReadBlockedTarget(blockedVictim, out _))) ||
                !SimulationTickEvents.TryGetCurrentTick(out int tick)) return;
            if (blockedFailureTick == 0)
            {
                if (result.Result == MeleeAttackPointResult.NoAttackPoint && result.BuildingId == BlockedTarget &&
                    result.BuildingGlobalId == BlockedTargetGlobal && TryReadBlockedTarget(blockedVictim, out _))
                    blockedFailureTick = tick;
                return;
            }
            if (blockedReplacementTick == 0 && result.Result == MeleeAttackPointResult.AttackPoint &&
                result.BuildingId != BlockedTarget &&
                BuildingAccess.TryGetById(GameBuildingManagerAPI.Instance, result.BuildingId, out GameBuilding* replacement, out _) &&
                replacement->r_GlobalId == result.BuildingGlobalId && replacement->r_PlayerIdOwner == blockedVictim &&
                replacement->r_AliveState == AliveState.IsAlive)
            {
                EmitEngage("BLOCKED_NATIVE_REPLACEMENT afterTicks=" + (tick - blockedFailureTick) +
                    " target=" + result.BuildingId + "/" + result.BuildingGlobalId + " originalFarm=" + DescribeBlockedFarm());
                blockedReplacementTick = tick;
            }
        }

        private unsafe void TraceBlockedCache()
        {
            if (!TryReadEngageGroup(out var group, out int phase, out int victim, out uint attempt) ||
                !BuildingAccess.TryGetById(GameBuildingManagerAPI.Instance, BlockedTarget, out GameBuilding* building, out _)) return;
            var state = (group.BuildingId, group.BuildingGlobal, building->r_GlobalId, building->r_AliveState,
                (int)building->r_CurrentHealth, (int)building->r_OnFireTicks);
            if (state.Equals(blockedLastState)) return;
            blockedLastState = state;
            EmitEngage("BLOCKED_CACHE group=" + group + " phase=" + phase + " victim=" + victim + " attempt=" + attempt +
                " target=" + state.BuildingId + "/" + state.BuildingGlobal + " originalFarm=" + DescribeBlockedFarm());
        }

        private static unsafe string DescribeBlockedFarm() =>
            BuildingAccess.TryGetById(GameBuildingManagerAPI.Instance, BlockedTarget, out GameBuilding* building, out _)
                ? building->r_GlobalId + "/" + building->r_AliveState + "/hp=" + building->r_CurrentHealth + "/fire=" + building->r_OnFireTicks
                : "unavailable";
    }
}
#endif
