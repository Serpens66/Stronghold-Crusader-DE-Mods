using APIShared;
using HarmonyLib;
using R3;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace InGameTestFramework
{
    internal sealed class PathfindingShiftOrders : IDisposable
    {
        [ThreadStatic] private static bool shiftForInsertion;
        internal (int X, int Y)[] InitialTiles { get; private set; }
        private readonly IDisposable subscription, unitSubscription;
        private readonly int[] units;
        private readonly (int X, int Y)[] destinations;
        private readonly List<((int X, int Y) Target, (int X, int Y)[] Starts, bool Vetoed)> issued =
            new List<((int X, int Y), (int X, int Y)[], bool)>();
        private ((int X, int Y) Target, (int X, int Y)[] Starts)? nativeFirstMove;
        private IDictionary cohorts;
        private bool submitted;
        private object queueRuntime;
        private FieldInfo internalDispatch;
        private PropertyInfo nativeMoveSource;
        private bool traceNativeMoves;

        internal bool IsShiftQueueMove
        {
            get
            {
                Runner.Require(nativeMoveSource?.PropertyType == typeof(string), "waypoint origin is unavailable");
                return (string)nativeMoveSource.GetValue(null) == "shift-queue";
            }
        }

        internal PathfindingShiftOrders(int[] units, params (int X, int Y)[] destinations)
        {
            this.units = units;
            this.destinations = destinations;
            subscription = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(Observe);
            unitSubscription = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(ObserveUnit);
        }


        internal IEnumerable<Wait> SelectAndEnqueue(int owner, bool viaMouse = false, bool traceNativeMoves = false)
        {
            int selectionTick = Volatile.Read(ref FrameworkPlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(units.ToList()), "waypoint selection refused");
            yield return new Until("the complete waypoint selection is published", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= selectionTick + 4 &&
                LocalSelectionAPI.TryCapture(owner, out var selection) && selection.Count == units.Length &&
                Enumerable.Range(0, selection.Count).All(index => units.Contains(selection[index].UnitId)));
            int tribe;
            lock (WorldActions.Engine())
            {
                InitialTiles = units.Select(Tile).ToArray();
                queueRuntime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processExtendedShiftCommandQueueRuntime");
                Runner.Require(queueRuntime != null, "the native Shift queue is not active");
                nativeMoveSource = queueRuntime.GetType().Assembly.GetType("Pathfinding.UnitCommands.FormationMoveSupport")
                    ?.GetProperty("Source", BindingFlags.Static | BindingFlags.NonPublic);
                cohorts = AccessTools.Field(queueRuntime.GetType(), "cohorts")?.GetValue(queueRuntime) as IDictionary;
                Runner.Require(cohorts != null && cohorts.Count == 0, "waypoint fixture requires an empty queue");
                tribe = ReadTribe(units[0]);
                Runner.Require(tribe > 0 && units.All(id => ReadTribe(id) == tribe),
                    "queued actors were not grouped in the selected native tribe");
            }
            if (viaMouse)
            {
                internalDispatch = AccessTools.Field(queueRuntime.GetType(), "internalDispatch");
                Runner.Require(internalDispatch?.FieldType == typeof(bool), "waypoint origin marker is unavailable");
                this.traceNativeMoves = traceNativeMoves;
                submitted = true;
                try
                {
                    foreach (var target in destinations)
                    {
                        GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
                        InputSteps.HoverMapTile(target.X, target.Y);
                        int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until($"the waypoint hover is published at {target}", () =>
                        {
                            lock (WorldActions.Engine()) return Volatile.Read(ref FrameworkPlugin.Ticks) >= hoverTick + 3 &&
                                PathfindingHoverSteps.CursorMatchesTile(target);
                        });
                        var feedback = PathfindingHoverSteps.ReadCursorFeedback();
                        AcceptLog.Info($"PATHFINDING_SHIFT_HOVER target={target} feedback={feedback}");
                        Runner.Require(feedback is (0x6B, 0, 1, 0) or (0x6B, 0x20, 9, 0) or (0xAC, 181, 1, -1),
                            $"waypoint {target} has no movement cursor: {feedback}");
                        foreach (var wait in InputSteps.ClickTile(target.X, target.Y, !ConfigSettings.Settings_SH1RTSControls, shift: true))
                            yield return wait;
                    }
                }
                finally { InputSteps.ClearMapHover(); }
                AcceptLog.Info($"PATHFINDING_SHIFT_ENQUEUE tribe={tribe} selected={units.Length} input=mouse targets={string.Join(", ", destinations)}");
                yield break;
            }
            lock (WorldActions.Engine())
            {
                var director = EditorDirector.instance;
                Runner.Require(director != null, "the native map input context is missing");
                bool previousShift = director.shiftPressed;
                director.shiftPressed = true;
                shiftForInsertion = true;
                try
                {
                    foreach (var target in destinations)
                        Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe, target.X, target.Y,
                            tribeMoveType: TribeMoveType.DefaultInSync), $"Shift insertion rejected {target}");
                }
                finally
                {
                    shiftForInsertion = false;
                    director.shiftPressed = previousShift;
                }
                submitted = true;
                Runner.Require(cohorts.Count == 1 && issued.Count == 0,
                    "the three moves must wait in a single queue for the simulation tick");
                AcceptLog.Info($"PATHFINDING_SHIFT_ENQUEUE tribe={tribe} selected={units.Length} targets={string.Join(", ", destinations)}");
            }
        }

        private void Observe(TribeIssueOrderMoveHereEventArgs args)
        {
            if (!submitted || shiftForInsertion || !destinations.Contains((args.TileX, args.TileY)))
                return;
            bool fromQueue = internalDispatch == null || (bool)internalDispatch.GetValue(queueRuntime);
            int fixtureTribe = ReadTribe(units[0]);
            if (traceNativeMoves && units.Any(id => ReadTribe(id) == args.TribeId))
                AcceptLog.Info($"PATHFINDING_SHIFT_RAW phase={args.Phase} tribe={args.TribeId} target=({args.TileX},{args.TileY}) " +
                    $"source={nativeMoveSource?.GetValue(null) ?? "unknown"} internal={fromQueue} patrol={args.IsPatrolPath} " +
                    $"new={args.IsNewOrder} mode={args.MoveType} veto={args.SkipOriginalFunction} result={args.ReturnValue} " +
                    $"shift={EditorDirector.instance?.shiftPressed} cohorts={cohorts.Count}");
            if (fixtureTribe != args.TribeId) return;
            var target = (args.TileX, args.TileY);
            if (fromQueue)
            {
                if (args.Phase == EventHookPhase.Pre)
                    RecordDispatch(target, units.Select(Tile).ToArray(), fromQueue, args.SkipOriginalFunction);
                return;
            }

            // Older builds can execute the first click immediately. A native Pre can also
            // be intercepted to enqueue it; only the corresponding Post proves execution.
            if (issued.Count != 0) return;
            if (args.Phase == EventHookPhase.Pre)
                nativeFirstMove = (target, units.Select(Tile).ToArray());
            else if (args.Phase == EventHookPhase.Post && nativeFirstMove is { } first && first.Target == target)
            {
                nativeFirstMove = null;
                RecordDispatch(target, first.Starts, fromQueue, args.ReturnValue == 0);
            }
        }

        private void RecordDispatch((int X, int Y) target, (int X, int Y)[] starts, bool fromQueue, bool vetoed)
        {
            issued.Add((target, starts, vetoed));
            AcceptLog.Info($"PATHFINDING_SHIFT_EXECUTE index={issued.Count} target={target} " +
                $"starts={string.Join(", ", starts)} queued={fromQueue} veto={vetoed}");
        }

        private void ObserveUnit(UnitMoveHereEventArgs args)
        {
            if (!submitted || args.Phase != EventHookPhase.Post || !units.Contains(args.UnitId) ||
                !destinations.Contains((args.TileX, args.TileY))) return;
            AcceptLog.Info($"PATHFINDING_SHIFT_UNIT id={args.UnitId} target=({args.TileX}, {args.TileY}) result={args.ReturnValue}");
        }

        internal int Count { get { lock (WorldActions.Engine()) return issued.Count; } }
        internal bool WasVetoed(int index) { lock (WorldActions.Engine()) return issued[index].Vetoed; }
        internal bool Finished { get { lock (WorldActions.Engine()) return cohorts.Count == 0; } }

        internal (int X, int Y)[] Starts(int index, (int X, int Y) target)
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(issued[index].Target == target,
                    $"waypoint {index + 1} was dispatched out of order: expected={target} actual={issued[index].Target}");
                return issued[index].Starts;
            }
        }

        internal static unsafe (int X, int Y) Tile(int id)
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                    unit != null && UnitAccess.IsReallyAlive(unit), $"queued actor {id} is no longer alive");
                return (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
            }
        }

        private static unsafe int ReadTribe(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) ? unit->r_TribeId : 0;

        private unsafe void LogUnfinishedSequence()
        {
            lock (WorldActions.Engine())
            {
                int tribeId = ReadTribe(units[0]);
                if (GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null)
                    AcceptLog.Info($"PATHFINDING_SHIFT_PENDING tribe={tribeId} mode={tribe->r_PatrolMode} points={tribe->r_CurrentPatrolPoints} index={tribe->r_PatrolCurrentTargetIndex} executed={issued.Count}");
                if (traceNativeMoves)
                {
                    AcceptLog.Info($"PATHFINDING_SHIFT_COHORTS count={cohorts.Count}");
                    foreach (DictionaryEntry entry in cohorts)
                    {
                        object state = entry.Value;
                        object Read(object value, string name) => AccessTools.Property(value.GetType(), name)?.GetValue(value);
                        var members = (Read(state, "Members") as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();
                        string identities = string.Join(",", members.Select(member => $"{Read(member, "UnitId")}/{Read(member, "GlobalId")}"));
                        AcceptLog.Info($"PATHFINDING_SHIFT_COHORT id={entry.Key} bound={Read(state, "BoundTribeId")}/{Read(state, "TribeGlobalId")} " +
                            $"members=[{identities}] active={Read(state, "Active")} pending={Read(state, "PendingCount")} " +
                            $"waiting={Read(state, "WaitForVanillaMovement")} redispatch={Read(state, "ActiveNeedsRedispatch")} " +
                            $"predecessor={Read(state, "ExternalAttack")}");
                    }
                }
                foreach (int id in units)
                    if (UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit))
                        AcceptLog.Info($"PATHFINDING_SHIFT_PENDING_UNIT id={id} tile=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}) " +
                            $"next=({unit->r_NextTilePositionX2},{unit->r_NextTilePositionY2}) ai={unit->r_AIState} " +
                            $"target=({unit->r_TargetTilePositionX},{unit->r_TargetTilePositionY}) path={unit->r_CurrentPathPlanIndex}/{unit->r_PathPlanLength}/{unit->r_PathPlanStateBitFlags} " +
                            $"action={unit->r_AI_LastIssuedTribeCommand} substep={unit->r_MovementSubstep}");
            }
        }

        public void Dispose()
        {
            if (submitted && (Count < destinations.Length || !Finished)) LogUnfinishedSequence();
            unitSubscription.Dispose();
            subscription.Dispose();
        }
    }
}
