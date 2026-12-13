using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Multiplayer;
using APIShared.Simulation;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static class PairedFastMovementSteps
    {
        private const int ActorOwner = 1;
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
        private static Fixture fixture;

        internal static void Register()
        {
            Runner.Register("FastMovement.Arm", Arm);
            Runner.Register("FastMovement.Ready", Ready);
            Runner.Register("FastMovement.Expect", Expect);
        }

        private static IEnumerable<Wait> Arm(Step step)
        {
            Runner.Require(fixture == null && UiAcceptancePlugin.Missions.Current == null,
                "arm the Fast movement fixture once before the mission");
            fixture = new Fixture(step.Int(0), Runner.Active.Role == "host");
            Runner.Require(MultiplayerResyncEvents.TryRegister(UiAcceptancePlugin.Guid, "fast-movement-seed",
                fixture.StartRepair, () => { }, out string reason, -200), reason);
            Runner.Require(MultiplayerResyncEvents.TryRegister(UiAcceptancePlugin.Guid, "fast-movement-result",
                () => { }, fixture.CompleteRepair, out reason, 200), reason);
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "fast-movement-fixture",
                fixture.Tick, out reason, 610), reason);
            fixture.Moves = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(fixture.ObserveMove);
            yield break;
        }

        private static IEnumerable<Wait> Ready(Step step)
        {
            Runner.Require(fixture != null, "Fast movement fixture was not armed");
            yield return new Until("identical live Fast movement actor", () => fixture.Prepared || fixture.Failure != null);
            Runner.Require(fixture.Failure == null, fixture.Failure);
            AcceptLog.Info("FAST_MOVEMENT_FIXTURE_READY " + fixture.Identity);
        }

        private static IEnumerable<Wait> Expect(Step step)
        {
            Runner.Require(fixture != null, "Fast movement fixture was not armed");
            yield return new Until("first native Fast move after real repair", () => fixture.Finished || fixture.Failure != null);
            Runner.Require(fixture.Failure == null, fixture.Failure);
            AcceptLog.Info($"FAST_MOVEMENT_REPAIR_PASS {fixture.Identity} completionTick={fixture.CompletionTick} " +
                $"dispatchTick={fixture.DispatchTick} moves={fixture.MoveCalls} queueReplaced=True staleOrderExecuted=False");
        }

        private sealed class Fixture
        {
            private readonly int setupTick;
            private readonly bool host;
            private long session;
            private object provider, oldQueue;
            private int actor, tribe, startX, startY, staleX, staleY, targetX, targetY;
            private uint actorGlobal, tribeGlobal;
            private bool repairStarted, repairCompleted;
            private volatile bool prepared, finished;
            private volatile string failure;

            internal IDisposable Moves;
            internal bool Prepared => prepared;
            internal bool Finished => finished;
            internal string Failure => failure;
            internal int CompletionTick, DispatchTick, MoveCalls;
            internal string Identity => $"actor={actor}/{actorGlobal} tribe={tribe}/{tribeGlobal} " +
                $"source={startX},{startY} stale={staleX},{staleY} target={targetX},{targetY}";

            internal Fixture(int setupTick, bool host)
            {
                Runner.Require(setupTick > 0, "Fast movement needs a positive fixture tick");
                this.setupTick = setupTick;
                this.host = host;
            }

            internal void Tick(int tick)
            {
                if (finished || failure != null || tick < setupTick) return;
                MissionContext mission = UiAcceptancePlugin.Missions.Current;
                if (mission?.Mode.IsRealMultiplayer != true) return;
                try
                {
                    RequireEngineGate();
                    Runner.Require(!mission.IsSave && mission.Mode.RealNetworkGameMembers == 2,
                        "Fast movement expects a fresh two-human multiplayer mission");
                    if (session == 0)
                    {
                        Runner.Require(tick == setupTick, "Fast movement missed its agreed actor setup tick");
                        session = mission.SessionId;
                        Prepare();
                    }
                    Runner.Require(mission.SessionId == session, "Fast movement test left its original mission");
                    if (!prepared)
                    {
                        prepared = ActorIsReady();
                        Runner.Require(prepared || tick - setupTick < 20, "Fast movement actor did not become ready");
                    }
                    if (!repairCompleted) return;
                    VerifyDispatch(tick);
                    finished = true;
                    Moves?.Dispose();
                }
                catch (Exception error) { RecordFailure(error); }
            }

            private unsafe void Prepare()
            {
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.GetPlayerKeepId(ActorOwner) > 0 && !players.IsAIPlayer(ActorOwner),
                    "Fast movement actor requires the human keep in slot 1");
                Type engineHost = GameSteps.FindType("Pathfinding.Engine.EngineHost");
                provider = engineHost?.GetField("runtime", Static)?.GetValue(null);
                Runner.Require(provider != null && (bool)Read(provider, "movementRepairRegistered"),
                    "Pathfinding did not register the movement repair provider");
                var keep = players.GetPlayerKeepPosition(ActorOwner);
                (startX, startY, staleX, staleY, targetX, targetY) = FindClearLane(keep.X, keep.Y);
                var tiles = GameTileManagerAPI.Instance;
                var tribes = GameTribeManagerAPI.Instance;
                actor = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(ActorOwner, ActorOwner,
                    startX, startY, tiles.GetTileHeight(tiles.GetTileId(startX, startY)), eChimps.CHIMP_TYPE_SPEARMAN));
                Runner.Require(UnitAccess.TryGetById(actor, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId != 0,
                    "Fast movement fixture actor was not created");
                actorGlobal = unit->r_GlobalId;
                int previous = unit->r_TribeId;
                tribe = checked((int)tribes.Create(ActorOwner, false));
                Runner.Require(tribe > 0 && (previous == 0 || tribes.UnassignUnit(previous, actor)) &&
                    tribes.AssignUnit(tribe, actor) && tribes.SetStance(tribe, TribeStance.Hold) &&
                    tribes.SetAttackNearestUnit(tribe, false), "Fast movement fixture could not create the one-unit tribe");
                Runner.Require(tribes.TryGetTribeById(tribe, out GameTribe* group) && group != null && group->r_GlobalId != 0,
                    "Fast movement fixture tribe is unavailable");
                tribeGlobal = group->r_GlobalId;
            }

            private static (int, int, int, int, int, int) FindClearLane(int keepX, int keepY)
            {
                var tiles = GameTileManagerAPI.Instance;
                for (int distance = 10; distance <= 24; distance++)
                    for (int dy = -distance; dy <= distance; dy++)
                        for (int dx = -distance; dx <= distance; dx++)
                        {
                            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != distance) continue;
                            int x = keepX + dx, y = keepY + dy;
                            if (!tiles.IsTileInsideMapBounds(x - 3, y) || !tiles.IsTileInsideMapBounds(x + 3, y)) continue;
                            if (IsClearLane(tiles, x, y)) return (x, y, x - 3, y, x + 3, y);
                        }
                throw new StepFailure("No connected empty seven-tile lane near the host keep.");
            }

            private static bool IsClearLane(GameTileManagerAPI tiles, int x, int y, int allowedOccupant = 0)
            {
                var regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                int center = tiles.GetTileId(x, y);
                if ((uint)center >= regions.Length || regions[center] <= 0) return false;
                int height = tiles.GetTileHeight(center);
                for (int dx = -3; dx <= 3; dx++)
                {
                    int tile = tiles.GetTileId(x + dx, y);
                    if ((uint)tile >= regions.Length || regions[tile] != regions[center] ||
                        tiles.GetTileHeight(tile) != height || tiles.GetTileBuildingId(tile) != 0 ||
                        tiles.GetStructureLayer()[tile] != 0 || tiles.GetOrganismLayer()[tile] != 0) return false;
                    int occupant = tiles.GetChimpLayer()[tile];
                    if (occupant != 0 && (dx != 0 || occupant != allowedOccupant)) return false;
                }
                return true;
            }

            private unsafe bool ActorIsReady() => UnitAccess.TryGetById(actor, out GameUnit* unit, out _) &&
                unit != null && UnitAccess.IsReallyAlive(unit) && unit->r_GlobalId == actorGlobal &&
                unit->r_ControllableForPlayerId == ActorOwner && unit->r_TribeId == tribe &&
                unit->r_CurrentTilePositionX == startX && unit->r_CurrentTilePositionY == startY;

            internal void StartRepair()
            {
                if (finished || failure != null) return;
                try
                {
                    RequireEngineGate();
                    Runner.Require(prepared && !repairStarted && ActorIsReady() &&
                        IsClearLane(GameTileManagerAPI.Instance, startX, startY, actor),
                        "repair began outside the stationary Fast movement fixture or its lane became obstructed");
                    Runner.Require(SimulationTickEvents.TryGetCurrentTick(out int tick), "native repair tick unavailable");
                    oldQueue = Read(provider, "fastCommands");
                    Runner.Require(Commands(oldQueue).Count == 0, "unrelated pending commands in the Fast movement fixture");
                    Enqueue(oldQueue, staleX, staleY, tick);
                    // The client has a real competing stale command. The host uses
                    // production queue supersession to leave exactly the new order.
                    if (host) Enqueue(oldQueue, targetX, targetY, tick);
                    RequireOnlyTarget(oldQueue, host ? targetX : staleX, host ? targetY : staleY);
                    repairStarted = true;
                }
                catch (Exception error) { RecordFailure(error); }
            }

            private void Enqueue(object queue, int x, int y, int tick)
            {
                Type identityType = queue.GetType().Assembly.GetType("Pathfinding.Engine.FastUnitIdentity", true);
                object identity = Activator.CreateInstance(identityType, Instance, null, new object[] { actor, actorGlobal }, null);
                Array members = Array.CreateInstance(identityType, 1);
                members.SetValue(identity, 0);
                var enqueue = queue.GetType().GetMethod("Enqueue", Instance);
                Runner.Require(enqueue != null && enqueue.Invoke(queue, new object[] {
                    ActorOwner, tribe, tribeGlobal, x, y, 0, (int)TribeMoveType.DefaultInSync, tick, members }) != null,
                    "production Fast movement queue rejected its fixture command");
            }

            internal void CompleteRepair()
            {
                if (finished || failure != null) return;
                try
                {
                    RequireEngineGate();
                    Runner.Require(repairStarted && !repairCompleted && ActorIsReady(),
                        "the native movement fixture did not survive repair");
                    object newQueue = Read(provider, "fastCommands");
                    Runner.Require(!ReferenceEquals(newQueue, oldQueue), "the repaired Fast queue did not publish a detached replacement");
                    RequireOnlyTarget(newQueue, targetX, targetY);
                    Runner.Require(SimulationTickEvents.TryGetCurrentTick(out CompletionTick), "repair completion tick unavailable");
                    repairCompleted = true;
                }
                catch (Exception error) { RecordFailure(error); }
            }

            internal void ObserveMove(TribeIssueOrderMoveHereEventArgs args)
            {
                if (!repairStarted || finished || failure != null || args.Phase != EventHookPhase.Post || args.TribeId != tribe) return;
                try
                {
                    RequireEngineGate();
                    Runner.Require(repairCompleted && args.TileX == targetX && args.TileY == targetY && args.ReturnValue == 1,
                        $"unexpected native Fast movement dispatch {args.TileX},{args.TileY}");
                    MoveCalls++;
                }
                catch (Exception error) { RecordFailure(error); }
            }

            private unsafe void VerifyDispatch(int tick)
            {
                Runner.Require(tick == unchecked(CompletionTick + 1), "did not observe the first simulation tick after repair");
                Runner.Require(MoveCalls == 1 && Commands(Read(provider, "fastCommands")).Count == 0,
                    "the repaired Fast movement command did not dispatch exactly once on the first tick");
                Runner.Require(UnitAccess.TryGetById(actor, out GameUnit* unit, out _) && unit != null &&
                    unit->r_GlobalId == actorGlobal && unit->r_TargetTilePositionX2 == targetX && unit->r_TargetTilePositionY2 == targetY,
                    "the native actor did not receive the host's target");
                DispatchTick = tick;
            }

            private static void RequireOnlyTarget(object queue, int x, int y)
            {
                IList commands = Commands(queue);
                Runner.Require(commands.Count == 1 && (int)Read(commands[0], "X") == x && (int)Read(commands[0], "Y") == y,
                    $"the Fast queue did not contain exactly the expected target {x},{y}");
            }

            private static IList Commands(object queue) =>
                (IList)queue.GetType().GetProperty("Commands", Instance).GetValue(queue);

            private static object Read(object instance, string name) =>
                instance.GetType().GetField(name, Instance).GetValue(instance);

            private static void RequireEngineGate() =>
                Runner.Require(Monitor.IsEntered(HuntSteps.Engine()), "Fast movement fixture ran outside the engine monitor");

            private void RecordFailure(Exception error) => failure = error.GetBaseException().Message;
        }
    }
}
