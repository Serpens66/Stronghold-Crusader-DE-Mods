using static InGameTestFramework.WorldActions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using APIShared;
using APIShared.Pathfinding;
using BepInEx.Bootstrap;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static unsafe partial class HuntSteps
    {
        private const string NaturalGateSave = "test_gates_around.sav";
        private const string NaturalGateSaveHash = "E0CC715B25CA66AEDD129A372678C884616660A4E95A3BFA2EDBB4B9344AFF62";
        private const int NaturalLordId = 65;
        private const uint NaturalLordGlobal = 2413753;
        private static readonly (int X, int Y) NaturalHut = (183, 390);
        private static readonly (int X, int Y) NaturalGateNear = (206, 364);
        private static readonly (int X, int Y) NaturalGateFar = (212, 364);

        private static void RegisterGateSteps()
        {
            Runner.Register("Hunt.GateRoute", GateRoute);
            Runner.Register("Hunt.LoadNaturalGateSave", LoadNaturalGateSave);
            Runner.Register("Hunt.NaturalGateRoute", NaturalGateRoute);
        }

        private static IEnumerable<Wait> LoadNaturalGateSave(Step step)
        {
            string path = Path.Combine(ConfigSettings.GetSavesPath(), NaturalGateSave);
            Runner.Require(File.Exists(path), "missing original " + NaturalGateSave);
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                Runner.Require(hash == NaturalGateSaveHash, "unexpected " + NaturalGateSave + " SHA-256: " + hash);
                AcceptLog.Info("HUNT_NATURAL_SAVE sha256=" + hash);
            }
            return GameSteps.LoadSave(new Step { Id = step.Id, Do = step.Do, Args = new[] { path } });
        }

        private static IEnumerable<Wait> NaturalGateRoute(Step step)
        {
            const int player = 1, gateOwner = 6;
            string protectionMode = step.Arg(0, "");
            Runner.Require(protectionMode == "" || protectionMode == "protect-lord",
                "unknown natural hunting protection mode: " + protectionMode);
            bool protectLord = protectionMode == "protect-lord";
            string recruitmentMode = step.Arg(1, "");
            bool traceRecruitment = recruitmentMode == "trace-recruitment";
            bool protectApproach = recruitmentMode == "protect-approach";
            Runner.Require(recruitmentMode == "" || traceRecruitment || (protectApproach && protectLord),
                "unknown recruitment mode or missing Lord protection: " + recruitmentMode);
            long session = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            using var protection = protectLord ? BeginNaturalLordProtection(session) : null;
            var fixture = new PathfindingHoverSteps.LadderBarrierFixture
            {
                Gate = 149,
                GateGlobal = 2413565,
                GateDepthDirection = (1, 0),
                Start = (218, 364)
            };
            var test = new HunterGateObservation("disabled", "live", aligned: true, natural: true, requireAtWorkAccess: protectApproach)
                { Owner = gateOwner };
            int hutId;
            uint hutGlobal;
            NaturalHunterRecruitmentTrace recruitmentTrace;
            lock (Engine())
            {
                (hutId, hutGlobal) = BuildNaturalHut(fixture, player);
                recruitmentTrace = traceRecruitment ? new NaturalHunterRecruitmentTrace(hutId, hutGlobal, session) : null;
            }
            using var trace = recruitmentTrace;

            int nextRecruitTrace = Volatile.Read(ref FrameworkPlugin.Ticks);
            using (var approachProtection = protectApproach ? new NaturalHunterApproachProtection(session, hutId, hutGlobal) : null)
            {
                yield return new Until($"a normally assigned Hunter from hut {hutId}/{hutGlobal} stands idle", () =>
                {
                    lock (Engine())
                    {
                        if (protectLord) RequireNaturalLord(session);
                        approachProtection?.RequireReady();
                        return FindNaturalHunter(fixture, test, player, hutId, hutGlobal, ref nextRecruitTrace, trace, approachProtection);
                    }
                });
            }

            if (protectApproach)
                AcceptLog.Info($"HUNT_APPROACH_READY worker={test.Hunter}/{test.HunterGlobal} tile={fixture.Approach}");

            if (traceRecruitment)
            {
                AcceptLog.Info($"HUNT_RECRUIT_IDLE_ACCEPTED hut={hutId}/{hutGlobal} worker={test.Hunter}/{test.HunterGlobal} tile={fixture.Approach}");
                yield break;
            }

            using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(test.ObserveRoute))
            using (UnitR3EventHooks.OnUnitMovement.Observable.Subscribe(test.ObserveMovement))
            {
                int startTick;
                lock (Engine())
                {
                    RequireNaturalGate(fixture);
                    Runner.Require(fixture.Approach.X <= NaturalGateNear.X,
                        $"the recruited Hunter is on the wrong side of the gate: {fixture.Approach}");
                    test.Arm(fixture, bypass: true);
                    startTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                }
                yield return new Until("natural hunt published a gate route and crossed its open axis", () =>
                {
                    lock (Engine())
                    {
                        uint lordHealth = protectLord ? RequireNaturalLord(session) : 0;
                        RequireNaturalGate(fixture);
                        int ticks = Volatile.Read(ref FrameworkPlugin.Ticks) - startTick;
                        if (test.Check(fixture, ticks))
                        {
                            if (protectLord)
                                AcceptLog.Info($"HUNT_NATURAL_LORD stage=crossing session={session} lord={NaturalLordId}/{NaturalLordGlobal} hp={lordHealth}");
                            return true;
                        }
                        Runner.Require(ticks < 7000, "AUS did not produce both a hunting gate route and an observed crossing in 7000 ticks");
                        return false;
                    }
                });
            }
        }

        private static IDisposable BeginNaturalLordProtection(long session)
        {
            const string protectionGuid = "HumanUnitInvulnerability_Serp";
            lock (Engine())
            {
                uint health = RequireNaturalLord(session);
                // Unity destroys the native plugin component after startup; the CLR instance still exposes the static API.
                Runner.Require(Chainloader.PluginInfos.TryGetValue(protectionGuid, out var plugin) &&
                    !ReferenceEquals(plugin.Instance, null), "single-actor Lord protection package is missing");
                var method = plugin.Instance.GetType().GetMethod("BeginActorProtection",
                    new[] { typeof(long), typeof(int), typeof(uint) });
                Runner.Require(method != null && method.IsStatic && method.ReturnType == typeof(IDisposable),
                    "the protection package has no single-actor lease API");
                var begin = (Func<long, int, uint, IDisposable>)Delegate.CreateDelegate(
                    typeof(Func<long, int, uint, IDisposable>), method);
                IDisposable protection = begin(session, NaturalLordId, NaturalLordGlobal);
                Runner.Require(protection != null, "the protection package did not grant a single-actor lease");
                AcceptLog.Info($"HUNT_NATURAL_LORD stage=armed session={session} lord={NaturalLordId}/{NaturalLordGlobal} hp={health}");
                return protection;
            }
        }

        private static uint RequireNaturalLord(long session)
        {
            Runner.Require(session > 0 && Interlocked.Read(ref FrameworkPlugin.StartedSession) == session &&
                Interlocked.Read(ref FrameworkPlugin.EndedSession) != session &&
                FrameworkPlugin.LastContext.IsSave && !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer,
                "the local save session for Lord protection ended or changed");
            bool hasLord = UnitAccess.TryGetById(NaturalLordId, out GameUnit* lord, out _);
            Runner.Require(hasLord && Local() == 1 && GamePlayerManagerAPI.Instance.GetLordUnitId(1) == NaturalLordId &&
                lord->r_GlobalId == NaturalLordGlobal && lord->r_UnitChimp == eChimps.CHIMP_TYPE_LORD &&
                lord->r_ControllableForPlayerId == 1 && UnitAccess.IsReallyAlive(lord) && lord->r_CurrentHealth > 0,
                $"the protected human Lord {NaturalLordId}/{NaturalLordGlobal} is no longer alive in the loaded save");
            return lord->r_CurrentHealth;
        }

        private static (int HutId, uint HutGlobal) BuildNaturalHut(PathfindingHoverSteps.LadderBarrierFixture fixture, int player)
        {
            var tiles = GameTileManagerAPI.Instance;
            var mapper = eMappers.MAPPER_HUNTER;
            Runner.Require(Local() == player && FindHunter(player) == null,
                "the loaded save must start as player 1 without a Hunter");
            RequireNaturalGate(fixture);
            int scale = BuildingScales.GetScale(mapper);
            for (int y = NaturalHut.Y; y < NaturalHut.Y + scale; y++)
            for (int x = NaturalHut.X; x < NaturalHut.X + scale; x++)
            {
                Runner.Require(tiles.IsTileInsideMapBounds(x, y), $"hut footprint outside the map at ({x},{y})");
                int tile = tiles.GetTileId(x, y);
                Runner.Require(tiles.IsTileWalkableAndUnoccupied(tile) &&
                    tiles.GetTileBuildingId(tile) == 0 && tiles.GetTileVegetationId(tile) == 0 &&
                    tiles.GetTilePropertyFlag(tile) == TilePropertyFlag.IsLand && tiles.GetTileHeight(tile) == 80,
                    $"hut footprint no longer clear, flat land at ({x},{y})");
            }

            long nativeResult = GameBuildingManagerAPI.Instance.CreatePrefab(player, NaturalHut.X, NaturalHut.Y,
                mapper, scale, AutomaticSpriteVariation, bIsFree: false, bypassPlacementRules: false);
            int hutId = tiles.GetTileBuildingId(tiles.GetTileId(NaturalHut.X, NaturalHut.Y));
            Runner.Require(BuildingAccess.TryGetById(hutId, out GameBuilding* hut, out _) &&
                hut->r_GlobalId != 0 && hut->r_PlayerIdOwner == player && hut->r_BuildingType == eStructs.STRUCT_HUNTERS_HUT &&
                hut->r_TilePositionXBegin == NaturalHut.X && hut->r_TilePositionYBegin == NaturalHut.Y,
                $"native paid placement did not create a Hunter's hut at {NaturalHut} (return={nativeResult})");
            uint hutGlobal = hut->r_GlobalId;
            AcceptLog.Info($"HUNT_NATURAL_HUT id={hutId}/{hutGlobal} at={NaturalHut}");
            return (hutId, hutGlobal);
        }

        private static bool FindNaturalHunter(PathfindingHoverSteps.LadderBarrierFixture fixture, HunterGateObservation test,
            int player, int hutId, uint hutGlobal, ref int nextTrace, NaturalHunterRecruitmentTrace trace,
            NaturalHunterApproachProtection approachProtection)
        {
            RequireNaturalGate(fixture);
            Runner.Require(BuildingAccess.TryGetById(hutId, out GameBuilding* hut, out _) &&
                hut->r_GlobalId == hutGlobal && hut->r_AliveState != AliveState.None,
                "the newly built Hunter's hut disappeared before recruitment");
            int workerId = hut->r_WorkerId_1;
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            if (tick >= nextTrace)
            {
                nextTrace = tick + 400;
                AcceptLog.Info($"HUNT_NATURAL_RECRUIT tick={tick} hut={hutId}/{hutGlobal} worker={workerId}");
            }
            if (!UnitAccess.TryGetById(workerId, out GameUnit* worker, out _) ||
                !UnitAccess.IsReallyAlive(worker) || worker->r_UnitChimp != eChimps.CHIMP_TYPE_HUNTER ||
                worker->r_ControllableForPlayerId != player || worker->r_LinkedProductionBuildingGlobalId != hutGlobal)
                return false;
            if (approachProtection != null && !approachProtection.Arrived(workerId, worker->r_GlobalId))
                return false;
            bool originalIdle = approachProtection == null ? IsChickenFixtureHunterIdle(player) : IsHunterStationaryAtWorkAccess(worker);
            trace?.ObserveIdleProbe(workerId, worker, player, originalIdle);
            if (!originalIdle)
                return false;
            test.Hunter = workerId;
            test.HunterGlobal = worker->r_GlobalId;
            fixture.Approach = (worker->r_CurrentTilePositionX, worker->r_CurrentTilePositionY);
            return true;
        }

        private static void RequireNaturalGate(PathfindingHoverSteps.LadderBarrierFixture fixture)
        {
            Runner.Require(EnemyGatePathPolicyBridge.Current?.HasPublishedMask != true,
                "a gate routing mask is active in the AUS mission");
            Runner.Require(BuildingAccess.TryGetById(fixture.Gate, out GameBuilding* gate, out _) &&
                gate->r_AliveState == AliveState.IsAlive && gate->r_GlobalId == fixture.GateGlobal &&
                gate->r_PlayerIdOwner == 6 && gate->r_CapturedByPlayerId == 0 &&
                gate->r_TilePositionXBegin == 207 && gate->r_TilePositionYBegin == 362 &&
                gate->r_OccupyTileGridSize == 5 && !GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(1, 6),
                "saved gate 149 is no longer the same uncaptured hostile gate");
            Runner.Require(OpenFixtureGate(fixture) &&
                HasNativeCentreLine(GamePathingManagerAPI.Instance, NaturalGateNear, NaturalGateFar, fixture.GateDepthDirection),
                "saved hostile gate 149 or its centre line is closed");
        }

        private static IEnumerable<Wait> GateRoute(Step step)
        {
            string layout = step.Arg(0), target = step.Arg(1);
            Runner.Require(layout == "blocked" || layout == "detour" || layout == "own" || layout == "disabled",
                "unknown hunting gate layout: " + layout);
            Runner.Require(target == "live" || target == "corpse", "unknown hunting gate target: " + target);
            bool bypass = layout == "detour" || layout == "disabled";
            bool aligned = step.Arg(2, "") == "aligned";
            Runner.Require(!aligned || (bypass && target == "live"), "the aligned comparison uses live prey and a detour");
            if (aligned)
                yield return new Until("Hunter stationary after returning to the hut", () =>
                {
                    lock (Engine()) return IsChickenFixtureHunterIdle(Local());
                });

            var test = new HunterGateObservation(layout, target, aligned);
            PathfindingHoverSteps.LadderBarrierFixture fixture = PrepareHunterGate(test, layout == "own");

            // Keep only this fixture gate physically open while the policy decides who may route through it.
            using (BuildingR3EventHooks.OnGatehouseQuery.Observable.Subscribe(args => KeepFixtureGateOpen(args, fixture)))
            {
                yield return new Until("small gatehouse portal initialized",
                    () => PathfindingHoverSteps.LadderBarrierGateGeometryReady(fixture));
                lock (Engine())
                {
                    PathfindingHoverSteps.WithLadderBarrierBuildRange(() =>
                        PathfindingHoverSteps.BuildLadderBarrierGateEnclosure(fixture, test.Owner, bypass));
                    Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                }
                int built = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("gate open and routing policy published", () =>
                {
                    lock (Engine())
                        return Volatile.Read(ref FrameworkPlugin.Ticks) >= built + 25 &&
                            OpenFixtureGate(fixture) &&
                            (layout == "disabled" || EnemyGatePathPolicyBridge.Current?.HasPublishedMask == true);
                });

                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(test.ObserveRoute))
                using (UnitR3EventHooks.OnUnitMovement.Observable.Subscribe(test.ObserveMovement))
                {
                    int startTick;
                    lock (Engine())
                    {
                        test.Arm(fixture, bypass);
                        startTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    }
                    yield return new Until("Hunter gate result " + layout + "/" + target, () =>
                    {
                        lock (Engine())
                            return test.Check(fixture, Volatile.Read(ref FrameworkPlugin.Ticks) - startTick);
                    });
                }
            }
        }

        private static PathfindingHoverSteps.LadderBarrierFixture PrepareHunterGate(HunterGateObservation test, bool own)
        {
            lock (Engine())
            {
                ClearOtherAnimals(all: true);
                var hunter = FindHunter(Local());
                Runner.Require(hunter != null, "no local Hunter");
                test.Hunter = checked((int)(hunter - GameUnitManagerAPI.Instance.GetUnitArray()._array) + 1);
                test.HunterGlobal = hunter->r_GlobalId;
                test.Owner = own ? Local() : GateOpponent();
                var approach = (X: (int)hunter->r_CurrentTilePositionX, Y: (int)hunter->r_CurrentTilePositionY);
                var fixture = new PathfindingHoverSteps.LadderBarrierFixture { Approach = approach };
                var site = FindHunterGateSite(approach, test.Aligned);
                PathfindingHoverSteps.WithLadderBarrierBuildRange(() =>
                    PathfindingHoverSteps.PlaceLadderBarrierGate(fixture, site, test.Owner));
                return fixture;
            }
        }

        private static void KeepFixtureGateOpen(GatehouseQueryEventArgs args, PathfindingHoverSteps.LadderBarrierFixture fixture)
        {
            if (args.BuildingId == fixture.Gate &&
                BuildingAccess.TryGetById(fixture.Gate, out GameBuilding* gate, out _) &&
                gate != null && gate->r_GlobalId == fixture.GateGlobal)
                args.ShouldClose = false;
        }

        private static int GateOpponent()
        {
            var players = GamePlayerManagerAPI.Instance;
            for (int id = 1; id <= GamePlayerManagerAPI.MAX_PLAYERS; id++)
                if (id != Local() && players.GetLordUnitId(id) > 0)
                    return id;
            throw new StepFailure("no opposing lord for the gate fixture");
        }

        private static (int X, int Y) FindHunterGateSite((int X, int Y) approach, bool aligned)
        {
            var tiles = GameTileManagerAPI.Instance;
            // Keep the enclosure away from the hut and within Vanilla's prey-query range.
            for (int distance = 21; distance <= 32; distance++)
            foreach (var direction in new[] { (X: 1, Y: 0), (X: 0, Y: 1), (X: -1, Y: 0), (X: 0, Y: -1) })
            {
                // This prefab has the north/south corridor confirmed by both test runs.
                if (aligned && direction.X != 0) continue;
                int half = aligned ? BuildingScales.GetScale(eMappers.MAPPER_GATE_STONE1A) / 2 : 0;
                var point = (X: approach.X + distance * direction.X - half, Y: approach.Y + distance * direction.Y);
                if (aligned && !HasNativeCentreLine(GamePathingManagerAPI.Instance, approach,
                    (approach.X, point.Y + half), direction))
                    continue;
                if (!tiles.IsTileInsideMapBounds(point.X, point.Y)) continue;
                int height = tiles.GetTileHeight(tiles.GetTileId(point.X, point.Y));
                bool flat = true;
                for (int y = point.Y - 11; y <= point.Y + 11 && flat; y++)
                for (int x = point.X - 11; x <= point.X + 11 && flat; x++)
                {
                    if (!tiles.IsTileInsideMapBounds(x, y)) { flat = false; continue; }
                    int tile = tiles.GetTileId(x, y);
                    flat = tiles.IsTileWalkableAndUnoccupied(tile) &&
                        tiles.GetTileBuildingId(tile) == 0 && tiles.GetTileVegetationId(tile) == 0 &&
                        tiles.GetTileHeight(tile) == height && tiles.GetTilePropertyFlag(tile) == TilePropertyFlag.IsLand;
                }
                if (flat) return point;
            }
            throw new StepFailure("no clear level site for the hunting gate enclosure");
        }

        private static bool HasNativeCentreLine(GamePathingManagerAPI pathing,
            (int X, int Y) start, (int X, int Y) target, (int X, int Y) direction)
        {
            PackedPathDirection edge = direction.X > 0 ? PackedPathDirection.East :
                direction.X < 0 ? PackedPathDirection.West :
                direction.Y > 0 ? PackedPathDirection.South : PackedPathDirection.North;
            for (var point = start; point != target; point = (point.X + direction.X, point.Y + direction.Y))
                if (!pathing.HasPathEdge(point.X, point.Y, edge)) return false;
            return true;
        }

        private static bool OpenFixtureGate(PathfindingHoverSteps.LadderBarrierFixture fixture) =>
            BuildingAccess.TryGetById(fixture.Gate, out GameBuilding* gate, out _) &&
            gate != null && gate->r_GlobalId == fixture.GateGlobal &&
            (gate->r_GateState | gate->r_GateState2 << 8) != 2 &&
            GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByBuildingId(fixture.Gate, out PathConnectionRecord* portal) &&
            portal != null && portal->r_SubjectGlobalId == fixture.GateGlobal && portal->r_IsEnabledOrOpen != 0;

        private sealed class HunterGateObservation
        {
            private static readonly (int X, int Y)[] directions =
            {
                (0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)
            };

            private readonly string layout, target;
            internal bool Aligned { get; }
            private readonly bool natural, requireAtWorkAccess;
            internal int Hunter, Owner;
            internal uint HunterGlobal;
            private int preyId, gateX, gateY, gateSize, attempts, paths, gatePaths, nextTraceTick;
            private uint preyGlobal;
            private bool gateMovement, movedOnApproach, reachedInterior, plannedIntoInterior;
            private bool enteredGateFromNearSide, crossedGate;
            private (int X, int Y) origin, planStart, interior, depthDirection, lastPosition;
            private string observationFailure;

            internal HunterGateObservation(string layout, string target, bool aligned, bool natural = false, bool requireAtWorkAccess = false)
            {
                this.layout = layout;
                this.target = target;
                Aligned = aligned;
                this.natural = natural;
                this.requireAtWorkAccess = requireAtWorkAccess;
            }

            internal void Arm(PathfindingHoverSteps.LadderBarrierFixture fixture, bool bypass)
            {
                Runner.Require(BuildingAccess.TryGetById(fixture.Gate, out GameBuilding* gate, out _) &&
                    gate->r_GlobalId == fixture.GateGlobal && gate->r_PlayerIdOwner == Owner &&
                    (gate->r_CapturedByPlayerId == 0 || gate->r_CapturedByPlayerId == Owner) && OpenFixtureGate(fixture), "fixture gate identity/open/ownership mismatch");
                gateX = gate->r_TilePositionXBegin;
                gateY = gate->r_TilePositionYBegin;
                gateSize = checked((int)gate->r_OccupyTileGridSize);
                interior = fixture.Start;
                depthDirection = fixture.GateDepthDirection;
                Runner.Require(TryReadHunter(out GameUnit* hunter), "Hunter disappeared during gate setup");
                origin = (hunter->r_CurrentTilePositionX, hunter->r_CurrentTilePositionY);
                var tiles = GameTileManagerAPI.Instance;
                var pathing = GamePathingManagerAPI.Instance;
                int outside = pathing.GetPathComponentId(origin.X, origin.Y);
                int inside = pathing.GetPathComponentId(interior.X, interior.Y);
                int distance = Math.Max(Math.Abs(origin.X - interior.X), Math.Abs(origin.Y - interior.Y));
                Runner.Require(outside > 0 && inside > 0 && (outside == inside) == bypass &&
                    !IsInside(origin) && distance > 8 && distance < 54 &&
                    tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(interior.X, interior.Y)),
                    $"fixture topology mismatch: outside={origin}/{outside} inside={interior}/{inside} bypass={bypass} distance={distance}");
                lastPosition = origin;
                if (Aligned)
                {
                    bool stationary = requireAtWorkAccess ? IsHunterStationaryAtWorkAccess(hunter) : IsChickenFixtureHunterIdle(Local());
                    Runner.Require(origin == fixture.Approach && stationary,
                        $"Hunter left the stationary start before the fixture was armed: {fixture.Approach} -> {origin}");
                    if (!natural) RequireOpenCentreLine(pathing);
                }
                SpawnPreyAt("deer", interior.X, interior.Y);
                preyId = deer[deer.Count - 1];
                if (target == "corpse")
                    Runner.Require(TryKillUnit(preyId), "the hunting gate prey fixture disappeared before it could be killed");
                Runner.Require(UnitAccess.TryGetById(preyId, out GameUnit* prey, out _) &&
                    prey->r_GlobalId != 0 && (*(ushort*)((byte*)prey + CorpseOffset) != 0) == (target == "corpse"),
                    "hunting gate prey fixture did not spawn in the requested state");
                preyGlobal = prey->r_GlobalId;
                AcceptLog.Info($"HUNT_GATE_FIXTURE layout={layout} target={target} gate={fixture.Gate}/{fixture.GateGlobal} " +
                    $"owner={Owner} hunter={Hunter}/{HunterGlobal}@{origin}/{outside} prey={preyId}/{preyGlobal}@{interior}/{inside}");
            }

            private void RequireOpenCentreLine(GamePathingManagerAPI pathing)
            {
                int dx = interior.X - origin.X, dy = interior.Y - origin.Y;
                Runner.Require(!GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(Local(), Owner) &&
                    Math.Abs(depthDirection.X) + Math.Abs(depthDirection.Y) == 1 &&
                    (Math.Sign(dx), Math.Sign(dy)) == depthDirection &&
                    IsGateTile((interior.X - 6 * depthDirection.X, interior.Y - 6 * depthDirection.Y)),
                    $"the hostile gate must lie directly between Hunter {origin} and prey {interior}");
                Runner.Require(HasNativeCentreLine(pathing, origin, interior, depthDirection),
                    $"the native direct path from Hunter {origin} to prey {interior} is physically closed");
                AcceptLog.Info($"HUNT_GATE_CENTRE_LINE layout={layout} start={origin} target={interior}");
            }

            internal void ObserveRoute(UnitMoveHereEventArgs args)
            {
                if (preyGlobal == 0 || args.UnitId != Hunter || !TryReadHunter(out GameUnit* hunter) ||
                    !TargetsFixture(hunter) || (hunter->r_AIState != 1 && hunter->r_AIState != 0 && hunter->r_AIState != 0xB))
                    return;

                if (args.Phase == EventHookPhase.Pre)
                {
                    planStart = hunter->r_PathPlanStateBitFlags == 0 && hunter->r_MovementSubstep == 8
                        ? (hunter->r_CurrentTilePositionX, hunter->r_CurrentTilePositionY)
                        : (hunter->r_NextTilePositionX2, hunter->r_NextTilePositionY2);
                    if (Aligned && attempts == 0)
                    {
                        if (natural)
                        {
                            var pathing = GamePathingManagerAPI.Instance;
                            int startRegion = pathing.GetPathComponentId(planStart.X, planStart.Y);
                            int preyRegion = pathing.GetPathComponentId(interior.X, interior.Y);
                            int requestRegion = pathing.GetPathComponentId(args.TileX, args.TileY);
                            if (planStart.X > NaturalGateNear.X || startRegion == 0 || startRegion != preyRegion || startRegion != requestRegion)
                                observationFailure = $"first natural hunt left the fixture: start={planStart}/{startRegion} prey={interior}/{preyRegion} request=({args.TileX},{args.TileY})/{requestRegion}";
                        }
                        else if (planStart != origin)
                            observationFailure = $"Hunter first hunted from {planStart} instead of the aligned start {origin}";
                        AcceptLog.Info($"HUNT_GATE_FIRST_MOVE layout={layout} start={planStart} requested=({args.TileX},{args.TileY})");
                    }
                    attempts++;
                    return;
                }
                if (args.Phase != EventHookPhase.Post || args.ReturnValue <= 0 || hunter->r_PathPlanLength == 0)
                    return;

                if (!GamePathingManagerAPI.Instance.TryGetUnitPathPlanView(Hunter, out GameUnitPathPlanView path) ||
                    path.CurrentIndex != 0)
                {
                    observationFailure = "a successful hunting MoveHere had no readable new plan";
                    return;
                }

                var tile = planStart;
                bool crosses = IsGateTile(tile), entersAxis = false, exitsAxis = false;
                for (int i = 0; i < path.Length; i++)
                {
                    if (!path.TryGetDirection(i, out var direction) || (int)direction >= directions.Length)
                    {
                        observationFailure = "a hunting plan contained an unreadable direction";
                        return;
                    }
                    var delta = directions[(int)direction];
                    var next = (X: tile.X + delta.X, Y: tile.Y + delta.Y);
                    if (natural)
                    {
                        entersAxis |= tile == NaturalGateNear && next == (NaturalGateNear.X + 1, NaturalGateNear.Y);
                        exitsAxis |= entersAxis && tile == (NaturalGateFar.X - 1, NaturalGateFar.Y) && next == NaturalGateFar;
                    }
                    tile = next;
                    crosses |= IsGateTile(tile);
                }
                // Compare with MoveHere's effective endpoint, which may be one portal leg.
                if (tile != ((int)hunter->r_TargetTilePositionX, (int)hunter->r_TargetTilePositionY))
                {
                    observationFailure = $"decoded route end {tile} disagreed with the effective endpoint";
                    return;
                }
                plannedIntoInterior |= IsInside(tile);
                paths++;
                if (natural)
                    AcceptLog.Info($"HUNT_NATURAL_ROUTE hunter={Hunter}/{HunterGlobal} prey={preyId}/{preyGlobal} start={planStart} end={tile} steps={path.Length} entersAxis={entersAxis} exitsAxis={exitsAxis}");
                if (natural ? exitsAxis : crosses) gatePaths++;
            }

            internal void ObserveMovement(UnitMovementEventArgs args)
            {
                if (preyGlobal == 0 || args.UnitId != Hunter || args.Phase != EventHookPhase.Post ||
                    !TryReadHunter(out GameUnit* hunter)) return;
                var current = (X: (int)hunter->r_CurrentTilePositionX, Y: (int)hunter->r_CurrentTilePositionY);
                bool huntingTarget = TargetsFixture(hunter);
                if (Aligned) ObserveAlignedCrossing(current, huntingTarget);
                if (IsGateTile(current) && (!Aligned || huntingTarget) && !gateMovement)
                {
                    if (Aligned) AcceptLog.Info($"HUNT_GATE_POSITION layout={layout} hunter={Hunter}/{HunterGlobal} stage=gate tile={current}");
                    gateMovement = true;
                }
                if (huntingTarget)
                {
                    movedOnApproach |= paths > 0 && current != origin;
                    if (IsInside(current) && !reachedInterior)
                    {
                        if (Aligned) AcceptLog.Info($"HUNT_GATE_POSITION layout={layout} hunter={Hunter}/{HunterGlobal} stage=far-side tile={current}");
                        reachedInterior = true;
                    }
                }
            }

            private void ObserveAlignedCrossing((int X, int Y) current, bool huntingTarget)
            {
                if (current == lastPosition) return;

                if (!huntingTarget)
                    enteredGateFromNearSide = false;
                else
                {
                    bool wasOnGate = IsGateTile(lastPosition);
                    bool onGate = IsGateTile(current);
                    int Depth((int X, int Y) tile) =>
                        (tile.X - gateX - gateSize / 2) * depthDirection.X +
                        (tile.Y - gateY - gateSize / 2) * depthDirection.Y;
                    if (!wasOnGate && onGate)
                        enteredGateFromNearSide = natural
                            ? lastPosition == NaturalGateNear && current == (NaturalGateNear.X + 1, NaturalGateNear.Y)
                            : Depth(lastPosition) < -(gateSize / 2);
                    if (wasOnGate && !onGate)
                    {
                        if (enteredGateFromNearSide && !crossedGate &&
                            (natural ? lastPosition == (NaturalGateFar.X - 1, NaturalGateFar.Y) && current == NaturalGateFar
                                     : Depth(current) > gateSize / 2))
                        {
                            crossedGate = true;
                            AcceptLog.Info($"HUNT_GATE_POSITION layout={layout} hunter={Hunter}/{HunterGlobal} stage=gate-exit tile={current}");
                        }
                        enteredGateFromNearSide = false;
                    }
                }
                lastPosition = current;
            }

            internal bool Check(PathfindingHoverSteps.LadderBarrierFixture fixture, int ticks)
            {
                Runner.Require(observationFailure == null, observationFailure);
                Runner.Require(TryReadHunter(out GameUnit* hunter), "Hunter fixture disappeared");
                if (ticks >= nextTraceTick)
                {
                    nextTraceTick = ticks + 200;
                    AcceptLog.Info($"HUNT_GATE_PROGRESS layout={layout} target={target} ticks={ticks} " +
                        $"hunter=({hunter->r_CurrentTilePositionX},{hunter->r_CurrentTilePositionY}) state={hunter->r_AIState} " +
                        $"currentTarget={*(ushort*)((byte*)hunter + HunterTargetIdOffset)} path={hunter->r_CurrentPathPlanIndex}/{hunter->r_PathPlanLength} " +
                        $"attempts={attempts} paths={paths} gatePaths={gatePaths} moved={movedOnApproach} throughGate={gateMovement} " +
                        $"plannedIntoInterior={plannedIntoInterior} interior={reachedInterior}");
                }
                Runner.Require(OpenFixtureGate(fixture), "test gate physically closed during the observation");
                bool forbid = layout == "blocked" || layout == "detour";
                if (forbid)
                    Runner.Require(gatePaths == 0 && !gateMovement,
                        $"Hunter used hostile gate: published={gatePaths} moved={gateMovement}");

                if (natural)
                {
                    if (gatePaths == 0 || !crossedGate) return false;
                }
                else if (layout == "blocked")
                {
                    Runner.Require(!reachedInterior, "Hunter entered the sealed hostile enclosure");
                    Runner.Require(UnitAccess.TryGetById(preyId, out GameUnit* prey, out _) && prey->r_GlobalId == preyGlobal &&
                        prey->r_AIState != FadingCorpseState && IsInside((prey->r_CurrentTilePositionX, prey->r_CurrentTilePositionY)) &&
                        (*(ushort*)((byte*)prey + CorpseOffset) != 0) == (target == "corpse"),
                        "the blocked target changed or vanished during the observation window");
                    if (ticks < 300) return false;
                }
                else if (paths == 0 || !movedOnApproach || (!plannedIntoInterior && !reachedInterior) ||
                    ((Aligned || target == "corpse") && !reachedInterior) ||
                    (!forbid && (gatePaths == 0 || (Aligned && !crossedGate) || (target == "corpse" && !gateMovement)))) return false;

                AcceptLog.Info($"HUNT_GATE_PASS layout={layout} target={target} ticks={ticks} attempts={attempts} " +
                    $"paths={paths} gatePaths={gatePaths} gateMovement={gateMovement} crossedGate={crossedGate} interior={reachedInterior}");
                return true;
            }

            private bool IsGateTile((int X, int Y) tile) =>
                tile.X >= gateX && tile.X < gateX + gateSize && tile.Y >= gateY && tile.Y < gateY + gateSize;

            private bool IsInside((int X, int Y) tile)
            {
                int x = tile.X - interior.X, y = tile.Y - interior.Y;
                int depth = x * depthDirection.X + y * depthDirection.Y;
                int side = -x * depthDirection.Y + y * depthDirection.X;
                return depth >= -3 && depth <= 2 && Math.Abs(side) <= 5;
            }

            private bool TargetsFixture(GameUnit* hunter) =>
                *(ushort*)((byte*)hunter + HunterTargetIdOffset) == preyId &&
                *(uint*)((byte*)hunter + HunterTargetGlobalOffset) == preyGlobal;

            private bool TryReadHunter(out GameUnit* hunter) =>
                UnitAccess.TryGetById(Hunter, out hunter, out _) && hunter->r_GlobalId == HunterGlobal &&
                UnitAccess.IsReallyAlive(hunter);
        }
    }
}
