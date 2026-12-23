using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Units;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private sealed unsafe partial class AiWallRescueProbe
        {
            private const int SiegeMoveTick = 447;

            private void ObserveSiegeStep(int tick)
            {
                var unit = ReadActor();
                AcceptLog.Info($"AI_WALL_SIEGE_STEP tick={tick} unit={unitId}/{globalId} " +
                    $"current={unit->r_CurrentPositionTileId} next={unit->r_NextPositionTileId2} " +
                    $"flags={unit->r_PathPlanStateBitFlags} substep={unit->r_MovementSubstep}");
            }
            private const int SiegeSpawnTick = 120, SiegeOrderTick = SiegeSpawnTick + 12, SiegeMountedTick = 420;
            private const int RequiredCatapultCrew = 2;
            private const ushort MountedEngineerState = 5, MountedEngineerFlag = 1;
            private static readonly (int X, int Y)[] CrewPads =
            {
                (X - 2, Y - 1), (X - 2, Y + 1), (X + 2, Y - 1), (X + 2, Y + 1), (X - 1, Y), (X + 1, Y)
            };

            private sealed class WallEngineer
            {
                internal int Id, SpawnTile, OrderTribe, MountedTribe, MountTile, Seat;
                internal uint Global, Health, OrderTribeGlobal, MountedTribeGlobal;
            }

            private readonly List<WallEngineer> wallCrew = new List<WallEngineer>(RequiredCatapultCrew);
            private UnitRelocationPolicyRegistration crewRelocation;
            private bool crewMounted;

            private void ArmSiegeCrew()
            {
                Runner.Require(UnitRelocationService.TryRegisterPolicy(FrameworkPlugin.Guid, Registration + "-crew",
                    eChimps.CHIMP_TYPE_ENGINEER, ObserveCrewRelocation, out crewRelocation, out string why), why);
                crewRelocation.SetEnabled(true);
            }

            private bool ObserveCrewRelocation(UnitRelocationContext context)
            {
                if (!Volatile.Read(ref armed) || Done) return false;
                foreach (var member in wallCrew)
                    if (context.UnitId == member.Id && context.GlobalId == member.Global)
                        Volatile.Write(ref failure, $"the original engineer {member.Id}/{member.Global} received an independent relocation");
                return false;
            }

            private void SpawnSiegeCrew()
            {
                var tiles = GameTileManagerAPI.Instance;
                foreach (var pad in CrewPads)
                {
                    int tile = tiles.GetTileId(pad.X, pad.Y);
                    if (!tiles.IsValidTileId(tile) || !tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileUnitId(tile) != 0 ||
                        tiles.GetTileBuildingId(tile) != 0 || tiles.GetTileVegetationId(tile) != 0) continue;
                    var actor = SpawnNativeWallActor(eChimps.CHIMP_TYPE_ENGINEER, pad.X, pad.Y);
                    wallCrew.Add(new WallEngineer { Id = actor.Id, Global = actor.Global, Health = actor.Health,
                        SpawnTile = tile, OrderTribe = actor.Tribe, OrderTribeGlobal = actor.TribeGlobal });
                    if (wallCrew.Count == RequiredCatapultCrew) break;
                }
                Runner.Require(wallCrew.Count == RequiredCatapultCrew, "two adjacent ordinary engineer pads are unavailable");
            }

            private void AdvanceSiegeCrew(int tick)
            {
                if (tick == SiegeOrderTick)
                {
                    VerifyStanding(Tile, compareBaseline: false);
                    Runner.Require(ReadActor()->r_IsMannedByEngineer == 0, "the fixture catapult was already manned");
                    foreach (var member in wallCrew)
                    {
                        var engineer = ReadEngineer(member);
                        Runner.Require(engineer->r_TribeId == member.OrderTribe && TribeGlobal(member.OrderTribe) == member.OrderTribeGlobal &&
                            engineer->r_AIObjectiveState == 0,
                            $"engineer {member.Id}/{member.Global} is unavailable for its original manning command");
                        Runner.Require(GameTribeManagerAPI.Instance.ManSiegeEquipmentEx(member.OrderTribe, unitId, checked((int)globalId)),
                            $"the native manning command was rejected for engineer {member.Id}/{member.Global}");
                        AcceptLog.Info($"AI_WALL_SIEGE_MAN tick={tick} device={unitId}/{globalId} engineer={member.Id}/{member.Global} " +
                            $"tribe={member.OrderTribe}/{member.OrderTribeGlobal} spawnTile={member.SpawnTile}");
                    }
                }
                if (tick != SiegeMountedTick) return;

                VerifyStanding(Tile, compareBaseline: false);
                var machine = ReadActor();
                var tiles = GameTileManagerAPI.Instance;
                foreach (var member in wallCrew)
                {
                    if (machine->r_AssignedEngineer1 == member.Id && machine->r_AssignedEngineer1GlobalId == member.Global) member.Seat = 1;
                    else if (machine->r_AssignedEngineer2 == member.Id && machine->r_AssignedEngineer2GlobalId == member.Global) member.Seat = 2;
                    var engineer = ReadEngineer(member);
                    member.MountedTribe = engineer->r_TribeId;
                    member.MountedTribeGlobal = TribeGlobal(member.MountedTribe);
                    member.MountTile = tiles.GetTileId(engineer->r_CurrentTilePositionX, engineer->r_CurrentTilePositionY);
                }
                CheckMountedCrew(Tile);
                crewMounted = true;
                AcceptLog.Info($"AI_WALL_SIEGE_MOUNTED tick={tick} device={unitId}/{globalId} {CrewEvidence()}");
            }

            private void CheckSiegeSnapshot(object snapshot)
            {
                Runner.Require(crewMounted, "the native mount phase did not complete before the autonomous wall");
                CheckMountedCrew(Tile);
                int count = (int)GameSteps.Read(snapshot.GetType(), snapshot, "CrewCount", PrivateInstance);
                var seats = (uint[])GameSteps.Read(snapshot.GetType(), snapshot, "CrewIdentity", PrivateInstance);
                Runner.Require(count == RequiredCatapultCrew && seats?.Length == 8 && seats[4] == 0 && seats[6] == 0,
                    "the production wall snapshot did not capture exactly two occupied seats");
                foreach (var member in wallCrew)
                {
                    int index = (member.Seat - 1) * 2;
                    Runner.Require(seats[index] == member.Id && seats[index + 1] == member.Global,
                        "the production wall snapshot did not capture the same native crew");
                }
            }

            private void CheckMountedCrew(int machineTile)
            {
                var machine = ReadActor();
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(machine->r_IsMannedByEngineer == RequiredCatapultCrew && machine->r_AssignedEngineer3 == 0 &&
                    machine->r_AssignedEngineer4 == 0 && wallCrew[0].Seat + wallCrew[1].Seat == 3,
                    $"the catapult does not have the two original engineers: count={machine->r_IsMannedByEngineer} " +
                    $"seats={machine->r_AssignedEngineer1}/{machine->r_AssignedEngineer1GlobalId}," +
                    $"{machine->r_AssignedEngineer2}/{machine->r_AssignedEngineer2GlobalId}");
                foreach (var member in wallCrew)
                {
                    bool sameSeat = member.Seat == 1
                        ? machine->r_AssignedEngineer1 == member.Id && machine->r_AssignedEngineer1GlobalId == member.Global
                        : machine->r_AssignedEngineer2 == member.Id && machine->r_AssignedEngineer2GlobalId == member.Global;
                    var engineer = ReadEngineer(member);
                    // This SDK member maps to native +0x9B0, the mounted/hidden word for engineers.
                    Runner.Require(sameSeat && engineer->r_AIState == MountedEngineerState && engineer->r_AIObjectiveState == MountedEngineerFlag &&
                        engineer->r_TribeId == member.MountedTribe && TribeGlobal(member.MountedTribe) == member.MountedTribeGlobal,
                        $"the native mount identity changed for engineer {member.Id}/{member.Global}");
                    int current = tiles.GetTileId(engineer->r_CurrentTilePositionX, engineer->r_CurrentTilePositionY);
                    foreach (int tile in new[] { Tile, machineTile, member.SpawnTile, member.MountTile, current })
                        CheckCrewAbsent(tile, member);
                }
            }

            private static GameUnit* ReadEngineer(WallEngineer member)
            {
                Runner.Require(UnitAccess.TryGetById(member.Id, out GameUnit* engineer, out _) && UnitAccess.IsReallyAlive(engineer) &&
                    engineer->r_UnitChimp == eChimps.CHIMP_TYPE_ENGINEER && engineer->r_GlobalId == member.Global &&
                    engineer->r_ControllableForPlayerId == Owner && engineer->r_CurrentHealth == member.Health,
                    $"the original engineer {member.Id}/{member.Global} changed identity, owner or health");
                return engineer;
            }

            private static uint TribeGlobal(int tribeId)
            {
                if (tribeId == 0) return 0;
                Runner.Require(GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null,
                    "the engineer's native tribe is unavailable");
                return tribe->r_GlobalId;
            }

            private static void CheckCrewAbsent(int tile, WallEngineer member)
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(tiles.IsValidTileId(tile), "an observed crew tile is invalid");
                var seen = new HashSet<int>();
                for (int id = tiles.GetTileUnitId(tile); id != 0;)
                {
                    Runner.Require(id != member.Id, $"mounted engineer {member.Id}/{member.Global} remained linked on tile {tile}");
                    Runner.Require(UnitAccess.TryGetById(id, out GameUnit* entry, out _) && entry != null && seen.Add(id),
                        $"invalid unit chain on tile {tile}");
                    id = entry->r_InterestingTodo4MaybeRandomPathing;
                }
            }

            private string CrewEvidence() => string.Join(" ", wallCrew.ConvertAll(member =>
                $"engineer{member.Seat}={member.Id}/{member.Global}@{member.MountTile}:{member.Health}:{member.MountedTribe}/{member.MountedTribeGlobal}"));

            private void ReportSiege(int target)
            {
                CheckMountedCrew(target);
                string movement = moving ? $"substep={originalSubstep} reissueTick={reissueTick} reissues={reissueCalls} " : string.Empty;
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={EndTick} label={(moving ? "moving" : "standing")}-siege-wall-rescue " +
                    $"wallTick={WallTick} rescueTick={relocationTick} owner={Owner} frame={Frame} wallHeight={postHeight} " +
                    $"device={unitId}/{globalId} tribe={tribeId}/{tribeGlobal} hp={health} state={aiState} target=({targetX},{targetY}) " +
                    $"source={Tile} destination={target} sourceCount=0 destinationCount=1 rescues=1 crewRelocations=0 {movement}{CrewEvidence()}");
            }
        }
    }
}
