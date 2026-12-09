using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Pathfinding;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static unsafe partial class HuntSteps
    {
        private static void RegisterGateSteps() => Runner.Register("Hunt.GateRoute", GateRoute);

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
                int built = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("gate open and routing policy published", () =>
                {
                    lock (Engine())
                        return Volatile.Read(ref UiAcceptancePlugin.Ticks) >= built + 25 &&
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
                        startTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    }
                    yield return new Until("Hunter gate result " + layout + "/" + target, () =>
                    {
                        lock (Engine())
                            return test.Check(fixture, Volatile.Read(ref UiAcceptancePlugin.Ticks) - startTick);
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
                var (site, mapper) = FindHunterGateSite(approach, test.Aligned);
                PathfindingHoverSteps.WithLadderBarrierBuildRange(() =>
                    PathfindingHoverSteps.PlaceLadderBarrierGate(fixture, site, test.Owner, mapper));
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

        private static ((int X, int Y) Site, eMappers Mapper) FindHunterGateSite((int X, int Y) approach, bool aligned)
        {
            var tiles = GameTileManagerAPI.Instance;
            // Keep the enclosure away from the hut and within Vanilla's prey-query range.
            for (int distance = 21; distance <= 32; distance++)
            foreach (var direction in new[] { (X: 1, Y: 0), (X: 0, Y: 1), (X: -1, Y: 0), (X: 0, Y: -1) })
            {
                // The two small-gate mappers select opposite passage axes.
                // Verify the live portal axis and native edges after placement.
                eMappers mapper = aligned && direction.X != 0 ? eMappers.MAPPER_GATE_STONE1B : eMappers.MAPPER_GATE_STONE1A;
                int half = aligned ? BuildingScales.GetScale(mapper) / 2 : 0;
                var point = (X: approach.X + distance * direction.X - half,
                    Y: approach.Y + distance * direction.Y - (direction.X == 0 ? 0 : half));
                if (aligned && !HasNativeCentreLine(GamePathingManagerAPI.Instance, approach,
                    (approach.X + (distance + half) * direction.X, approach.Y + (distance + half) * direction.Y), direction))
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
                if (flat) return (point, mapper);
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
            internal int Hunter, Owner;
            internal uint HunterGlobal;
            private int preyId, gateX, gateY, gateSize, attempts, paths, gatePaths, nextTraceTick;
            private uint preyGlobal;
            private bool gateMovement, movedOnApproach, reachedInterior, plannedIntoInterior;
            private bool enteredGateFromNearSide, crossedGate;
            private (int X, int Y) origin, planStart, interior, depthDirection, lastPosition;
            private string observationFailure;

            internal HunterGateObservation(string layout, string target, bool aligned)
            {
                this.layout = layout;
                this.target = target;
                Aligned = aligned;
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
                    Runner.Require(origin == fixture.Approach && IsChickenFixtureHunterIdle(Local()),
                        $"Hunter left the stationary start before the fixture was armed: {fixture.Approach} -> {origin}");
                    RequireOpenCentreLine(pathing);
                }
                SpawnPreyAt("deer", interior.X, interior.Y);
                preyId = deer[deer.Count - 1];
                if (target == "corpse") GameUnitManagerAPI.Instance.KillUnit(preyId);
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
                        if (planStart != origin)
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
                bool crosses = IsGateTile(tile);
                for (int i = 0; i < path.Length; i++)
                {
                    if (!path.TryGetDirection(i, out var direction) || (int)direction >= directions.Length)
                    {
                        observationFailure = "a hunting plan contained an unreadable direction";
                        return;
                    }
                    var delta = directions[(int)direction];
                    tile = (tile.X + delta.X, tile.Y + delta.Y);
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
                if (crosses) gatePaths++;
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
                        enteredGateFromNearSide = Depth(lastPosition) < -(gateSize / 2);
                    if (wasOnGate && !onGate)
                    {
                        if (enteredGateFromNearSide && !crossedGate &&
                            Depth(current) > gateSize / 2)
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

                if (layout == "blocked")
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
