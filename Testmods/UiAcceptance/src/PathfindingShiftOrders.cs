using APIShared;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace UiAcceptance
{
    internal sealed class PathfindingShiftOrders : IDisposable
    {
        [ThreadStatic] private static bool shiftForInsertion;
        internal (int X, int Y)[] InitialTiles { get; private set; }
        private readonly IDisposable subscription;
        private readonly int[] units;
        private readonly (int X, int Y)[] destinations;
        private readonly List<((int X, int Y) Target, (int X, int Y)[] Starts)> issued =
            new List<((int X, int Y), (int X, int Y)[])>();
        private IDictionary cohorts;
        private bool submitted;

        internal PathfindingShiftOrders(int[] units, params (int X, int Y)[] destinations)
        {
            this.units = units;
            this.destinations = destinations;
            subscription = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(Observe);
        }


        internal IEnumerable<Wait> SelectAndEnqueue(int owner)
        {
            int selectionTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(units.ToList()), "waypoint selection refused");
            yield return new Until("the complete waypoint selection is published", () =>
                Volatile.Read(ref UiAcceptancePlugin.Ticks) >= selectionTick + 4 &&
                LocalSelectionAPI.TryCapture(owner, out var selection) && selection.Count == units.Length &&
                Enumerable.Range(0, selection.Count).All(index => units.Contains(selection[index].UnitId)));
            lock (HuntSteps.Engine())
            {
                var director = EditorDirector.instance;
                Runner.Require(director != null, "the native map input context is missing");
                InitialTiles = units.Select(Tile).ToArray();
                var runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processExtendedShiftCommandQueueRuntime");
                Runner.Require(runtime != null, "the native Shift queue is not active");
                cohorts = AccessTools.Field(runtime.GetType(), "cohorts")?.GetValue(runtime) as IDictionary;
                Runner.Require(cohorts != null && cohorts.Count == 0, "waypoint fixture requires an empty queue");
                int tribe = ReadTribe(units[0]);
                Runner.Require(tribe > 0 && units.All(id => ReadTribe(id) == tribe),
                    "queued actors were not grouped in the selected native tribe");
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
            if (!submitted || shiftForInsertion || args.Phase != EventHookPhase.Pre ||
                !destinations.Contains((args.TileX, args.TileY)) || ReadTribe(units[0]) != args.TribeId)
                return;
            var starts = units.Select(Tile).ToArray();
            issued.Add(((args.TileX, args.TileY), starts));
            AcceptLog.Info($"PATHFINDING_SHIFT_EXECUTE index={issued.Count} target={issued[issued.Count - 1].Target} " +
                $"starts={string.Join(", ", starts)} veto={args.SkipOriginalFunction}");
        }

        internal int Count { get { lock (HuntSteps.Engine()) return issued.Count; } }
        internal bool Finished { get { lock (HuntSteps.Engine()) return cohorts.Count == 0; } }

        internal (int X, int Y)[] Starts(int index, (int X, int Y) target)
        {
            lock (HuntSteps.Engine())
            {
                Runner.Require(issued[index].Target == target,
                    $"waypoint {index + 1} was dispatched out of order: expected={target} actual={issued[index].Target}");
                return issued[index].Starts;
            }
        }

        internal static unsafe (int X, int Y) Tile(int id)
        {
            lock (HuntSteps.Engine())
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                    unit != null && UnitAccess.IsReallyAlive(unit), $"queued actor {id} is no longer alive");
                return (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
            }
        }

        private static unsafe int ReadTribe(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) ? unit->r_TribeId : 0;

        public void Dispose() => subscription.Dispose();
    }
}
