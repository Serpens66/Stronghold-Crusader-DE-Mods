using APIShared;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Threading;

namespace InGameTestFramework
{
    internal static partial class AttackHereSteps
    {
        private static PairedAttackFixture pairedFixture;

        private static IEnumerable<Wait> ArmPairedFixture(Step step)
        {
            Runner.Require(FrameworkPlugin.Missions.Current == null && pairedFixture == null,
                "arm the attack fixture once before mission start");
            string profile = step.Arg(1, "client");
            Runner.Require(profile is "client" or "stop" or "host-control", "unknown paired Attack Here fixture profile");
            var fixture = new PairedAttackFixture(step.Int(0),
                profile == "host-control" ? MpHostPlayer : MpClientPlayer, profile == "stop");
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "paired-attack-here-fixture",
                fixture.Tick, out string reason, 900), reason);
            fixture.OrderSubscription = SubscribeMpOrders(fixture.Orders, fixture.Attacker, fixture.ObserveStop);
            pairedFixture = fixture;
            yield break;
        }

        private static IEnumerable<Wait> WaitPairedFixture(Step step)
        {
            Runner.Require(pairedFixture != null, "the native fixture has not been armed");
            yield return new Until("identical fixture published in the paired simulation", () => pairedFixture.Finished);
            Runner.Require(pairedFixture.Failure == null, pairedFixture.Failure);
            var (actor, building, wall) = pairedFixture.Identity;
            AcceptLog.Info($"ATTACK_HERE_PAIRED_FIXTURE tick={pairedFixture.StartTick} " +
                $"actor={actor} building={building} wall={wall}");
            foreach (var (slot, global, type) in pairedFixture.RemovedShooters)
                AcceptLog.Info($"ATTACK_HERE_MP_STOP_SHOOTER_REMOVED setupTick={pairedFixture.StartTick} " +
                    $"slot={slot} global={global} type={type}");
        }

        // The paired ladder test uses this same native tick boundary for local Extender creation
        // calls on both peers. No HUD operations run in this callback.
        private sealed class PairedAttackFixture
        {
            internal readonly int StartTick;
            internal readonly int Attacker;
            internal int InitialBuildingHealth { get; private set; }
            internal (int Slot, uint Global, eChimps Type)[] RemovedShooters { get; private set; } =
                Array.Empty<(int, uint, eChimps)>();
            internal readonly List<(TribeAICommand Command, int Target, uint Actor, int Tribe, int Tick)> Orders =
                new List<(TribeAICommand Command, int Target, uint Actor, int Tribe, int Tick)>();
            internal IDisposable OrderSubscription;
            internal (uint Actor, uint Building, int Wall) Identity;
            internal string Failure;
            private bool finished;
            private readonly bool quietStart;
            private long session;
            private int actorTile, buildingTile, wallTile, spawnedActor;
            private StopActorTrace stopTrace;

            internal bool Finished => Volatile.Read(ref finished);

            internal PairedAttackFixture(int startTick, int attacker, bool quietStart)
            {
                Runner.Require(startTick > 0, "the fixture needs a positive native start tick");
                StartTick = startTick;
                Attacker = attacker;
                this.quietStart = quietStart;
            }

            internal void Tick(int tick)
            {
                if (Finished)
                {
                    if (stopTrace != null && FrameworkPlugin.Missions.Current?.SessionId == session)
                        stopTrace.Sample(tick);
                    return;
                }
                if (tick < StartTick) return;
                var mission = FrameworkPlugin.Missions.Current;
                if (mission?.Mode.IsRealMultiplayer != true) return;
                try
                {
                    Runner.Require(!mission.IsSave && mission.Mode.RealNetworkGameMembers == 2,
                        "the fixture needs a fresh two-human multiplayer mission");
                    if (session == 0)
                    {
                        Runner.Require(tick == StartTick, "the fixture missed native map tick " + StartTick);
                        session = mission.SessionId;
                        Prepare();
                    }
                    Runner.Require(mission.SessionId == session, "the paired fixture left its original mission");
                    if (tick - StartTick < 20) return;
                    string rangeBlocker = quietStart ? StopRangeBlocker() : null;
                    if (tick - StartTick >= 120)
                        throw new StepFailure(rangeBlocker ?? "the fixture actor and targets were not ready in the original mission");
                    if (rangeBlocker != null ||
                        !TryReadMpFixture(GameTileManagerAPI.Instance, actorTile, buildingTile, wallTile, Attacker,
                            out int actor, out _, out int building, out uint actorGlobal, out uint buildingGlobal)) return;
                    Runner.Require(actor == spawnedActor, "a different unit occupies the fixture tile");
                    InitialBuildingHealth = ReadMpBuildingHealth(building, buildingGlobal);
                    Identity = (actorGlobal, buildingGlobal, wallTile);
                    Volatile.Write(ref finished, true);
                }
                catch (Exception error)
                {
                    Failure = error.Message;
                    OrderSubscription?.Dispose();
                    Volatile.Write(ref finished, true);
                }
            }

            internal void ObserveStop(uint actor, int tick)
            {
                if (Finished && stopTrace == null && actor == Identity.Actor &&
                    FrameworkPlugin.Missions.Current?.SessionId == session)
                    stopTrace = new StopActorTrace(spawnedActor, actor, tick);
            }

            internal StopActorTrace TakeStopTrace()
            {
                var trace = stopTrace;
                stopTrace = null;
                return trace;
            }

            private unsafe void Prepare()
            {
                lock (WorldActions.Engine())
                {
                    var players = GamePlayerManagerAPI.Instance;
                    Runner.Require(players.GetPlayerKeepId(MpHostPlayer) > 0 && players.GetPlayerKeepId(MpClientPlayer) > 0 &&
                        !players.IsAIPlayer(MpHostPlayer) && !players.IsAIPlayer(MpClientPlayer) &&
                        !players.IsPlayerAlliedTo(MpHostPlayer, MpClientPlayer), "expected two living hostile human players");
                    var keep = players.GetPlayerKeepPosition(MpHostPlayer);
                    int defender = Attacker == MpClientPlayer ? MpHostPlayer : MpClientPlayer;
                    var tiles = GameTileManagerAPI.Instance;
                    int x = keep.X + 21, y = keep.Y + 11;
                    Runner.Require(tiles.IsTileInsideMapBounds(x, y - 4) && tiles.IsTileInsideMapBounds(x + 9, y + 5),
                        "the attack test area is outside the map");
                    RequireClearFixtureArea(x, y, quietStart);
                    actorTile = tiles.GetTileId(x, y);
                    buildingTile = tiles.GetTileId(x + 6, y + 3);
                    wallTile = Attacker == MpClientPlayer ? tiles.GetTileId(x + 7, y - 3) : 0;
                    foreach (int tile in new[] { actorTile, buildingTile, wallTile })
                        if (tile != 0)
                            Runner.Require(tiles.GetChimpLayer()[tile] == 0 && tiles.GetStructureLayer()[tile] == 0 &&
                                tiles.GetOrganismLayer()[tile] == 0, "an attack fixture tile is occupied");

                    if (wallTile != 0)
                    {
                        if (players.GetGoodAmount(defender, eGoods.STORED_STONE_BLOCKS) == 0)
                            players.TryAddGood(defender, eGoods.STORED_STONE_BLOCKS, 25);
                        Runner.Require(players.GetGoodAmount(defender, eGoods.STORED_STONE_BLOCKS) > 0,
                            "the defender stockpile cannot hold wall material");
                    }
                    var buildings = GameBuildingManagerAPI.Instance;
                    buildings.CreatePrefab(defender, x + 6, y + 3, eMappers.MAPPER_HOVEL,
                        BuildingScales.GetScale(eMappers.MAPPER_HOVEL), WorldActions.AutomaticSpriteVariation, true, true);
                    if (wallTile != 0)
                        buildings.CreateWall(defender, x + 7, y - 3, x + 7, y - 3, eMappers.MAPPER_WALL);
                    spawnedActor = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(Attacker,
                        Attacker, x, y, tiles.GetTileHeight(actorTile), eChimps.CHIMP_TYPE_SPEARMAN));
                    GameUnit* unit = FindUnit(spawnedActor);
                    var tribes = GameTribeManagerAPI.Instance;
                    int previous = unit->r_TribeId;
                    int tribe = checked((int)tribes.Create(Attacker, false));
                    Runner.Require(tribe > 0 && (previous == 0 || tribes.UnassignUnit(previous, spawnedActor)) &&
                        tribes.AssignUnit(tribe, spawnedActor) && unit->r_TribeId == tribe &&
                        tribes.SetStance(tribe, TribeStance.Hold) && tribes.SetAttackNearestUnit(tribe, false),
                        "the spearman could not be isolated in a test tribe");
                    if (quietStart) RemoveStopShooters(defender);
                }
            }

            private unsafe void RemoveStopShooters(int defender)
            {
                // Starting armies and unit slots vary with the installed modpack.
                var shooters = FindStopShooters(defender);
                var units = GameUnitManagerAPI.Instance;
                foreach (var shooter in shooters)
                {
                    Runner.Require(UnitAccess.TryGetById(shooter.Slot, out GameUnit* unit, out _) &&
                        unit->r_GlobalId == shooter.Global && unit->r_UnitChimp == shooter.Type &&
                        unit->r_ControllableForPlayerId == defender && IsStopProjectileSource(unit->r_UnitChimp),
                        $"Stop fixture ranged defender changed at {shooter.Slot}/{shooter.Global}");
                    Runner.Require(APIShared.UnitAccess.TryGetById(units, shooter.Slot, out _, out _) &&
                        units.DeleteUnitSafe(shooter.Slot),
                        $"could not remove Stop fixture projectile source {shooter.Slot}/{shooter.Global}");
                }
                RemovedShooters = shooters.ToArray();
            }

            private static List<(int Slot, uint Global, eChimps Type)> FindStopShooters(int defender)
            {
                var shooters = new List<(int, uint, eChimps)>();
                var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                for (int spanIndex = 0; spanIndex < units.Length; spanIndex++)
                {
                    ref readonly GameUnit unit = ref units[spanIndex];
                    if (unit.r_ControllableForPlayerId != defender ||
                        !(UnitAccess.IsReallyAlive(in unit) || unit.r_AliveState == AliveState.NeedsInit) ||
                        !IsStopProjectileSource(unit.r_UnitChimp)) continue;
                    int slot = spanIndex + 1;
                    Runner.Require(unit.r_GlobalId != 0, $"Stop fixture ranged defender slot {slot} lacks a global identity");
                    shooters.Add((slot, unit.r_GlobalId, unit.r_UnitChimp));
                }
                return shooters;
            }

            private static bool IsStopProjectileSource(eChimps type) => type is
                eChimps.CHIMP_TYPE_ARCHER or eChimps.CHIMP_TYPE_ARCHER_debug or eChimps.CHIMP_TYPE_XBOWMAN or
                eChimps.CHIMP_TYPE_ARAB_BOW or eChimps.CHIMP_TYPE_ARAB_SLINGER or eChimps.CHIMP_TYPE_ARAB_HORSEMAN or
                eChimps.CHIMP_TYPE_ARAB_GRENADIER or eChimps.CHIMP_TYPE_BEDOUIN_AMBUSHER or
                eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER or eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL or
                eChimps.CHIMP_TYPE_CATAPULT or eChimps.CHIMP_TYPE_TREBUCHET or eChimps.CHIMP_TYPE_MANGONEL or
                eChimps.CHIMP_TYPE_BALLISTA or eChimps.CHIMP_TYPE_ARAB_BALLISTA;

            internal unsafe string StopRangeBlocker()
            {
                int defender = Attacker == MpClientPlayer ? MpHostPlayer : MpClientPlayer;
                foreach (var shooter in RemovedShooters)
                {
                    if (!UnitAccess.TryGetById(shooter.Slot, out GameUnit* unit, out var failure))
                        return $"Stop fixture could not read removed shooter slot {shooter.Slot}/{shooter.Global}: {failure}";
                    if (unit->r_GlobalId == shooter.Global && unit->r_AliveState != AliveState.None)
                        return $"Stop fixture shooter {shooter.Slot}/{shooter.Global} remains in state {unit->r_AliveState}";
                }
                var shooters = FindStopShooters(defender);
                if (shooters.Count != 0)
                    return $"Stop fixture has {shooters.Count} ranged defenders left, first " +
                        $"{shooters[0].Slot}/{shooters[0].Global} ({shooters[0].Type})";
                foreach (ref readonly GameProjectile projectile in GameProjectileManagerAPI.Instance.GetProjectilesAsSpan())
                {
                    if (projectile.r_AliveState is not (AliveState.NeedsInit or AliveState.IsAlive)) continue;
                    // The native projectile table also holds keep flags, world-economy
                    // indicators and placed braziers. Arrows lit by a brazier have their own records.
                    if (projectile.r_ProjectileType is ProjectileType.Flag3 or ProjectileType.EconomyIndicator1 or
                        ProjectileType.EconomyIndicator2 or ProjectileType.Brazier) continue;
                    bool fromDefender = (ushort)projectile.r_PlayerSourceId == defender;
                    if (!fromDefender)
                    {
                        foreach (var shooter in RemovedShooters)
                        {
                            if (projectile.r_SourceUnitId != shooter.Slot) continue;
                            fromDefender = true;
                            break;
                        }
                    }
                    if (fromDefender)
                        return $"Stop fixture has an active defender projectile type={projectile.r_ProjectileType} " +
                            $"sourceSlot={projectile.r_SourceUnitId} owner={projectile.r_PlayerSourceId} " +
                            $"sourcePlayerField={projectile.r_UnitPlayerSourceId} targetSlot={projectile.r_TargetUnidId}";
                }
                return null;
            }
        }
    }
}
