using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Units;
using APIShared.WorldMutations;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Extensions;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const int MountedKeepOwner = 3;

        private sealed unsafe class MountedKeepTrial
        {
            // Finish the autonomous wall case before a fallback Keep2 can update the AI's KeepDoor reference.
            private const int SetupTick = 520, RoofTick = SetupTick + 64, FinalTick = RoofTick + 8;
            private const uint ObstructedCampExit = 0x5A5015B1;
            private readonly string phase;
            private readonly bool ground, mounted;
            private long session, generation;
            private int keep, camp, rotation, roofX, roofY, roof, exit, spawn, rider, tribe;
            private uint keepGlobal, campGlobal, riderGlobal, riderHealth, tribeGlobal;
            private string fault;
            private bool passed;
            private ulong selectedCall;

            internal MountedKeepTrial(string phase) { this.phase = phase; ground = phase != "ground"; mounted = phase != "mounted" && phase != "setting-off"; }
            internal bool Done => Volatile.Read(ref fault) != null || Volatile.Read(ref passed);
            internal void Check() => Runner.Require(Volatile.Read(ref passed), Volatile.Read(ref fault) ?? "the mounted Keep trial was interrupted");

            internal void OnTick(int tick)
            {
                if (Done) return;
                try
                {
                    if (tick == SetupTick) Setup();
                    if (tick == RoofTick) PlaceOnRoof();
                    if (tick == FinalTick) Verify();
                }
                catch (Exception error) { Volatile.Write(ref fault, $"mounted Keep tick {tick}: {error.Message}"); }
            }

            private void Setup()
            {
                session = CheckMountedKeepAdmission(phase, ground, mounted);
                Runner.Require(GamePlayerManagerAPI.Instance.IsAIPlayer(MountedKeepOwner) &&
                    WorldMutationEvents.TryGetCurrentWorld(out long actualSession, out generation) && actualSession == session,
                    "the mounted Keep fixture lost its fixed AI and simulation world");
                selectedCall = VerifyMountedKeepDispatch(mounted);
                var tiles = GameTileManagerAPI.Instance;
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.TryGetPlayerResourcesById(MountedKeepOwner, out GamePlayerResources* resources) && resources != null,
                    "the AI owner's normal camp reference is unavailable");
                int existingKeep = players.GetPlayerKeepId(MountedKeepOwner);
                int existingCamp = checked((int)resources->r_KeepDoorId);
                if (!TryReadRoof(existingKeep, existingCamp))
                {
                    CreateKeep2(resources);
                    Runner.Require(TryReadRoof(keep, camp), "native Keep2 placement did not supply an elevated roof and free rotated camp exit");
                }

                var exitPoint = tiles.GetTileVectorFromId(exit);
                for (int dy = 6; dy <= 14 && rider == 0; dy++)
                for (int dx = -10; dx <= 10 && rider == 0; dx++)
                {
                    int x = exitPoint.X + dx, y = exitPoint.Y + dy;
                    if (!FreeGround(x, y)) continue;
                    spawn = tiles.GetTileId(x, y);
                    rider = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(MountedKeepOwner, MountedKeepOwner, x, y,
                        tiles.GetTileHeight(spawn), eChimps.CHIMP_TYPE_KNIGHT));
                }
                Runner.Require(UnitAccess.TryGetById(rider, out GameUnit* spawned, out _) && spawned != null && rider > 0,
                    "the native Large-profile Knight was not spawned");
                var tribes = GameTribeManagerAPI.Instance;
                if (spawned->r_TribeId > 0) tribes.UnassignUnit(spawned->r_TribeId, rider);
                tribe = checked((int)tribes.Create(MountedKeepOwner));
                Runner.Require(tribe > 0 && tribes.AssignUnit(tribe, rider), "the Knight did not receive its own native tribe");
                Runner.Require(tribes.TryGetTribeById(tribe, out GameTribe* assigned) && assigned != null &&
                    assigned->r_GlobalId != 0 && spawned->r_GlobalId != 0,
                    "the original Knight and native tribe need living identifiers");
                riderGlobal = spawned->r_GlobalId;
                tribeGlobal = assigned->r_GlobalId;
            }

            private bool TryReadRoof(int keepCandidate, int campCandidate)
            {
                if (!BuildingAccess.TryGetById(keepCandidate, out GameBuilding* k, out _) || k == null || k->r_PlayerIdOwner != MountedKeepOwner ||
                    (k->r_BuildingType != eStructs.STRUCT_KEEP_TWO && k->r_BuildingType != eStructs.STRUCT_KEEP_THREE) ||
                    !BuildingAccess.TryGetById(campCandidate, out GameBuilding* c, out _) || c == null ||
                    c->r_BuildingType != eStructs.STRUCT_CAMPGROUND || c->r_PlayerIdOwner != MountedKeepOwner) return false;
                int angle = c->N00012042_2;
                if (angle != 0 && angle != 2 && angle != 4 && angle != 6) return false;
                var tiles = GameTileManagerAPI.Instance;
                int x = c->r_TilePositionXBegin + (angle == 2 ? 1 : angle == 6 ? 5 : 3);
                int y = c->r_TilePositionYBegin + (angle == 0 ? 1 : angle == 4 ? 5 : 3);
                if (!tiles.IsTileInsideMapBounds(x, y)) return false;
                int exitCandidate = tiles.GetTileId(x, y);
                if ((tiles.GetTilePropertyFlag(exitCandidate) & (TilePropertyFlag)ObstructedCampExit) != 0 || tiles.GetTileUnitId(exitCandidate) != 0) return false;
                int rx = k->r_TilePositionXBegin + 2, ry = k->r_TilePositionYBegin + 2;
                int roofCandidate = tiles.GetTileId(rx, ry);
                if (tiles.GetTileBuildingId(roofCandidate) != keepCandidate || !tiles.HasTilePropertyFlag(roofCandidate, TilePropertyFlag.IsElevated) ||
                    tiles.GetTileUnitId(roofCandidate) != 0 || k->r_GlobalId == 0 || c->r_GlobalId == 0) return false;
                keep = keepCandidate; camp = campCandidate; roof = roofCandidate; roofX = rx; roofY = ry; exit = exitCandidate;
                keepGlobal = k->r_GlobalId; campGlobal = c->r_GlobalId; rotation = angle;
                return true;
            }

            private void CreateKeep2(GamePlayerResources* owner)
            {
                const eMappers mapper = eMappers.MAPPER_KEEP2;
                int width = BuildingScales.GetScale(mapper);
                int centerX = (int)owner->r_KeepDoorTilePositionX, centerY = (int)owner->r_KeepDoorTilePositionY;
                int anchorX = -1, anchorY = -1;
                for (int dy = 20; dy <= 48 && anchorX < 0; dy++)
                for (int dx = -36; dx <= 36 && anchorX < 0; dx++)
                {
                    int x = centerX + dx, y = centerY + dy;
                    bool clear = true;
                    for (int yy = y - 2; yy < y + width + 10 && clear; yy++)
                    for (int xx = x - 2; xx < x + width + 3 && clear; xx++) clear = FreeGround(xx, yy);
                    if (clear) { anchorX = x; anchorY = y; }
                }
                Runner.Require(anchorX >= 0, "no clear Keep2 and camp site near the fixed AI's original keep");
                using (BuildingR3EventHooks.OnBuildingSpawn.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.PlayerId != MountedKeepOwner || args.ReturnValue <= 0) return;
                    if (args.Building == mapper.ConvertToEStructs()) keep = checked((int)args.ReturnValue);
                    if (args.Building == eStructs.STRUCT_CAMPGROUND) camp = checked((int)args.ReturnValue);
                // variation: this type may read the value as its direction, so the tested 0 stays.
                })) GameBuildingManagerAPI.Instance.CreatePrefab(MountedKeepOwner, anchorX, anchorY, mapper, width, 0, true, true);
                Runner.Require(keep > 0 && camp > 0 && owner->r_KeepDoorId == (uint)camp,
                    "normal Keep2 construction did not publish the expected camp reference");
            }

            private static bool FreeGround(int x, int y)
            {
                var tiles = GameTileManagerAPI.Instance;
                if (!tiles.IsTileInsideMapBounds(x, y)) return false;
                int tile = tiles.GetTileId(x, y);
                return tiles.IsTileWalkableAndUnoccupied(tile) && tiles.GetTileBuildingId(tile) == 0 && tiles.GetTileUnitId(tile) == 0 &&
                    tiles.GetTileVegetationId(tile) == 0 && (tiles.GetTilePropertyFlag(tile) & (TilePropertyFlag)ObstructedCampExit) == 0;
            }

            private void PlaceOnRoof()
            {
                VerifyWorld();
                Runner.Require(TryReadRoof(keep, camp), "the staged roof and rotated camp exit are no longer free");
                GameUnit* unit = ReadRider();
                spawn = (int)unit->r_CurrentPositionTileId;
                riderHealth = unit->r_CurrentHealth;
                Runner.Require(GamePathingManagerAPI.Instance.GetUnitTypePathfindingProfile(unit->r_UnitChimp) == PathfindingProfile.Large &&
                    unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == 8 && unit->N0000010A == 0,
                    "the original Large-profile Knight is not standing at an ordinary boundary");
                var request = new UnitRelocationRequest(session, generation, rider, riderGlobal, eChimps.CHIMP_TYPE_KNIGHT, MountedKeepOwner, roofX, roofY);
                Runner.Require(UnitRelocationService.TryRelocate(FrameworkPlugin.Guid, request, out var result, out string why) &&
                    result.Status == UnitRelocationStatus.VerifiedRelocated, "the fixture could not stage the original Knight on the real roof: " + why);
                unit = ReadRider();
                Runner.Require(unit->r_CurrentPositionTileId == roof && unit->r_CurrentHealth == riderHealth && Occurrences(roof) == 1 &&
                    Occurrences(spawn) == 0 && Occurrences(exit) == 0, "the native relocation did not establish the exact initial roof occupancy");
                AcceptLog.Info($"MOUNTED_KEEP_ROOF phase={phase} rider={rider}/{riderGlobal} keep={keep}/{keepGlobal} " +
                    $"camp={camp}/{campGlobal} rotation={rotation} roof={roof} exit={exit} selectedCall={selectedCall:X}");
            }

            private void Verify()
            {
                VerifyWorld();
                Runner.Require(VerifyMountedKeepDispatch(mounted) == selectedCall, "the mounted handler's dispatch target changed during the fixture");
                var unit = ReadRider();
                int destination = mounted ? exit : roof;
                int roofLinks = Occurrences(roof), exitLinks = Occurrences(exit);
                Runner.Require(unit->r_CurrentPositionTileId == destination && unit->r_NextPositionTileId2 == exit && unit->r_CurrentHealth == riderHealth &&
                    roofLinks == (mounted ? 0 : 1) && exitLinks == (mounted ? 1 : 0) && Occurrences(spawn) == 0,
                    $"the mounted branch did not preserve the original Knight at the expected location: current={unit->r_CurrentPositionTileId} " +
                    $"next={unit->r_NextPositionTileId2} roof={roof}/{roofLinks} exit={exit}/{exitLinks} mounted={mounted}");
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={FinalTick} label=mounted-keep-{phase} ground={ground} mounted={mounted} " +
                    $"call={selectedCall:X} keep={keep}/{keepGlobal} camp={camp}/{campGlobal} rotation={rotation} " +
                    $"rider={rider}/{riderGlobal} tribe={tribe}/{tribeGlobal} hp={riderHealth} roof={roof} exit={exit} current={destination} " +
                    $"roofLinks={roofLinks} exitLinks={exitLinks}");
                Volatile.Write(ref passed, true);
            }

            private void VerifyWorld()
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(WorldMutationEvents.TryGetCurrentWorld(out long current, out long world) && current == session && world == generation &&
                    BuildingAccess.TryGetById(keep, out GameBuilding* k, out _) && k != null && k->r_GlobalId == keepGlobal && k->r_AliveState == AliveState.IsAlive &&
                    BuildingAccess.TryGetById(camp, out GameBuilding* c, out _) && c != null && c->r_GlobalId == campGlobal && c->r_AliveState == AliveState.IsAlive &&
                    c->N00012042_2 == rotation && GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(MountedKeepOwner,
                        out GamePlayerResources* owner) && owner != null && owner->r_KeepDoorId == (uint)camp &&
                    tiles.GetTileBuildingId(roof) == keep && tiles.HasTilePropertyFlag(roof, TilePropertyFlag.IsElevated) &&
                    (tiles.GetTilePropertyFlag(exit) & (TilePropertyFlag)ObstructedCampExit) == 0,
                    "the original native Keep, rotated camp exit or player reference changed in the trial world");
            }

            private GameUnit* ReadRider()
            {
                Runner.Require(UnitAccess.TryGetById(rider, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    unit->r_GlobalId == riderGlobal && unit->r_UnitChimp == eChimps.CHIMP_TYPE_KNIGHT && unit->r_ControllableForPlayerId == MountedKeepOwner &&
                    unit->r_TribeId == tribe && GameTribeManagerAPI.Instance.TryGetTribeById(tribe, out GameTribe* group) &&
                    group != null && group->r_GlobalId == tribeGlobal,
                    "the Knight's original identity, type, owner or tribe changed");
                return unit;
            }

            private int Occurrences(int tile)
            {
                var seen = new HashSet<int>();
                for (int id = GameTileManagerAPI.Instance.GetTileUnitId(tile); id != 0;)
                {
                    Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && seen.Add(id),
                        $"invalid or cyclic unit chain at tile {tile}");
                    id = unit->r_InterestingTodo4MaybeRandomPathing;
                }
                return seen.Contains(rider) ? 1 : 0;
            }
        }
    }
}
