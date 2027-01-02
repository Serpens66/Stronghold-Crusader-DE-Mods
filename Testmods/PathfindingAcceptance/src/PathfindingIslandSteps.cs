using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    internal static class PathfindingIslandSteps
    {
        private const int BrushSpacing = 3;
        private const int OuterHalfWidth = 4;
        private const int OuterHalfHeight = 16;
        private const int InnerHalfWidth = 1;
        private const int InnerHalfHeight = 13;
        private static int owner, moatOwner;
        private static bool friendlyMoat;
        private static (int X, int Y) island, target, priorTarget;
        private static int digger, blocked, outside;

        internal static void Register()
        {
            Runner.Register("PathfindingIsland.PrepareCohorts", PrepareCohorts);
            Runner.Register("PathfindingIsland.CrossCohort", CrossCohort);
            Runner.Register("PathfindingIsland.ClickMoatMixed", ClickMoatMixed);
            Runner.Register("PathfindingIsland.CheckGroupSlots", CheckGroupSlots);
            Runner.Register("PathfindingIsland.Move", Move);
            Runner.Register("PathfindingIsland.RepeatedCrossing", RepeatedCrossing);
            Runner.Register("PathfindingIsland.ShiftCrossing", ShiftCrossing);
            Runner.Register("PathfindingIsland.ShiftBlocked", ShiftBlocked);
        }

        private static IEnumerable<Wait> PrepareCohorts(Step step) =>
            PrepareRing(true, step.Arg(0, "own"), step.Arg(1, "manual") != "traversal-only");

        private static IEnumerable<Wait> ClickMoatMixed(Step step)
        {
            int y = island.Y + step.Int(0, 0);
            var destination = (X: island.X + BrushSpacing, Y: y);
            bool swordFirst = step.Arg(1, "mace") == "sword";
            int mace, sword;
            uint maceGlobal, swordGlobal;
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(friendlyMoat && tiles.GetTilePropertyFlag(tiles.GetTileId(destination.X, destination.Y))
                    .HasFlag(TilePropertyFlag.IsMoat), "mixed direct move needs a friendly moat target");
                if (swordFirst)
                {
                    sword = Spawn(island.X + 8, y + 1, eChimps.CHIMP_TYPE_SWORDSMAN);
                    mace = Spawn(island.X + 7, y, eChimps.CHIMP_TYPE_MACEMAN);
                }
                else
                {
                    mace = Spawn(island.X + 7, y, eChimps.CHIMP_TYPE_MACEMAN);
                    sword = Spawn(island.X + 8, y + 1, eChimps.CHIMP_TYPE_SWORDSMAN);
                }
                maceGlobal = UnitGlobalId(mace); swordGlobal = UnitGlobalId(sword);
            }
            try
            {
                foreach (Wait wait in SelectUnits(swordFirst ? new[] { sword, mace } : new[] { mace, sword })) yield return wait;
                var oldSword = Snapshot(sword);
                var trace = new MoveTrace(destination, new[] { mace, sword });
                using var groups = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(trace.Group);
                using var units = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(trace.Unit);
                try
                {
                    foreach (Wait wait in ClickWhenReady(destination)) yield return wait;
                    yield return new Until("the mace reaches the clicked moat while the swordsman keeps its order", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            Runner.Require(Snapshot(sword).Equals(oldSword), "the moat click changed the excluded swordsman's order");
                            return trace.Accepted && Snapshot(mace).Tile == destination;
                        }
                    });
                    Runner.Require(trace.LeaderId == (swordFirst ? sword : mace),
                        $"the fixture did not exercise the requested native leader: actual={trace.LeaderId} mace={mace} sword={sword}");
                }
                finally { trace.Log(); }
            }
            finally
            {
                lock (WorldActions.Engine())
                {
                    InputSteps.ClearMapHover();
                    DeleteActor(mace, maceGlobal);
                    DeleteActor(sword, swordGlobal);
                }
            }
            yield return new Until("the moat click actors are removed", () => UnitGlobalId(mace) != maceGlobal && UnitGlobalId(sword) != swordGlobal);
        }

        private static IEnumerable<Wait> PrepareRing(bool moats, string ownership = "own", bool manualCommands = true)
        {
            PathfindingHoverSteps.RequireCursorLayout();
            PathfindingHoverSteps.ReadEffectiveSettings(moats, manualCommands);
            PlaceRing(ownership);
            int placedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("queued moat brush operations executed", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= placedAt + 20);
            CheckRing();
        }

        private static IEnumerable<Wait> CheckGroupSlots(Step step)
        {
            int count = step.Int(0, 750);
            bool waterClick = step.Arg(1, "island") == "moat";
            bool occupiedIsland = step.Arg(2, "") == "occupied-island";
            var destination = (X: island.X + (waterClick ? BrushSpacing : 0), Y: island.Y);
            var actors = new List<(int Id, uint Global)>();
            var islandGuards = new List<(int Id, uint Global)>();
            (int Id, uint Global) anchorGuard = default;
            var tiles = GameTileManagerAPI.Instance;
            try
            {
                lock (WorldActions.Engine())
                {
                    var regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                    ushort shore = regions[tiles.GetTileId(island.X + 7, island.Y)];
                    for (int dx = 7; dx <= 52 && actors.Count < count; dx++)
                    for (int dy = -28; dy <= 28 && actors.Count < count; dy++)
                    {
                        int x = island.X + dx, y = island.Y + dy;
                        if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                        int tile = tiles.GetTileId(x, y);
                        if (regions[tile] != shore || tiles.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand ||
                            !tiles.IsTileWalkableAndUnoccupied(tile)) continue;
                        int id = Spawn(x, y, eChimps.CHIMP_TYPE_MACEMAN);
                        actors.Add((id, UnitGlobalId(id)));
                    }
                    Runner.Require(actors.Count == count, $"the exterior has only {actors.Count} valid starts for {count} units");
                    if (occupiedIsland)
                    {
                        for (int dy = -InnerHalfHeight; dy <= InnerHalfHeight; dy++)
                        for (int dx = -InnerHalfWidth; dx <= InnerHalfWidth; dx++)
                        {
                            if (dx == 0 && Math.Abs(dy) <= 1) continue;
                            int guard = Spawn(island.X + dx, island.Y + dy, eChimps.CHIMP_TYPE_SWORDSMAN);
                            islandGuards.Add((guard, UnitGlobalId(guard)));
                        }
                    }
                }
                int[] selected = actors.Select(actor => actor.Id).ToArray();
                foreach (Wait wait in SelectUnits(selected)) yield return wait;
                var starts = selected.Select(id => Snapshot(id).Tile).ToArray();
                if (occupiedIsland)
                {
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(islandGuards.All(guard =>
                        {
                            var current = Snapshot(guard.Id).Tile;
                            return tiles.GetTileUnitId(tiles.GetTileId(current.X, current.Y)) == guard.Id;
                        }), "the stationary swordsmen must occupy their island tiles before the Move");
                    }
                }
                if (waterClick)
                {
                    lock (WorldActions.Engine())
                    {
                        int tile = tiles.GetTileId(destination.X, destination.Y);
                        int occupant = tiles.GetTileUnitId(tile);
                        if (UnitGlobalId(occupant) == 0 || Snapshot(occupant).Tile != destination)
                        {
                            int guard = Spawn(destination.X, destination.Y, eChimps.CHIMP_TYPE_MACEMAN);
                            anchorGuard = (guard, UnitGlobalId(guard));
                        }
                    }
                    yield return new Until("a friendly unit occupies the clicked moat", () =>
                    {
                        int occupant = tiles.GetTileUnitId(tiles.GetTileId(destination.X, destination.Y));
                        return UnitGlobalId(occupant) != 0 && Snapshot(occupant).Tile == destination;
                    });
                }
                (int X, int Y)[] assigned = null;
                int initialGoals = 0;
                long commandStart = 0;
                double commandMs = -1;
                using var orders = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (!args.IsNewOrder || (args.TileX, args.TileY) != destination) return;
                    if (args.Phase == EventHookPhase.Pre) commandStart = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (args.Phase == EventHookPhase.Post && args.ReturnValue > 0 && assigned == null)
                    {
                        if (commandStart != 0)
                            commandMs = (System.Diagnostics.Stopwatch.GetTimestamp() - commandStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                        var ordersAtDispatch = selected.Select(Snapshot).ToArray();
                        initialGoals = ordersAtDispatch.Count(order => order.Goal == order.Requested);
                        assigned = ordersAtDispatch.Select(order => order.Requested).ToArray();
                    }
                });
                var hover = System.Diagnostics.Stopwatch.StartNew();
                foreach (Wait wait in HoverForMove(destination, true)) yield return wait;
                hover.Stop();
                foreach (Wait wait in InputSteps.ClickTile(destination.X, destination.Y, !ConfigSettings.Settings_SH1RTSControls)) yield return wait;
                int issued = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the island command assigned group slots", () => assigned != null || Volatile.Read(ref FrameworkPlugin.Ticks) > issued + 120);
                Runner.Require(assigned != null, "the group Move was not accepted");
                bool InWater((int X, int Y) tile) => (tiles.GetTilePropertyFlag(tiles.GetTileId(tile.X, tile.Y)) & TilePropertyFlag.IsMoat) != 0;
                bool OnIsland((int X, int Y) tile) => Math.Abs(tile.X - island.X) <= InnerHalfWidth && Math.Abs(tile.Y - island.Y) <= InnerHalfHeight;
                int wet = assigned.Count(InWater), dry = assigned.Count(OnIsland), unique = assigned.Distinct().Count();
                AcceptLog.Info($"PATHFINDING_ISLAND_SLOTS target={destination} actors={count} island={dry} moat={wet} unique={unique} " +
                    $"initialGoals={initialGoals} hoverReadyMs={hover.Elapsed.TotalMilliseconds:F3} commandPrePostMs={commandMs:F3}");
                int islandCapacity = (2 * InnerHalfWidth + 1) * (2 * InnerHalfHeight + 1);
                Runner.Require(initialGoals == count && unique == count && dry > 0 &&
                    (count > islandCapacity || waterClick || occupiedIsland ? wet > 0 : wet == 0) &&
                    (!occupiedIsland || dry == 3),
                    "group did not use distinct legal island and overflow slots");
                var arrivalTimer = System.Diagnostics.Stopwatch.StartNew();
                long nextSample = 5000;
                var targetArea = new HashSet<(int X, int Y)>();
                foreach (var slot in assigned)
                    for (int dy = -3; dy <= 3; dy++)
                    for (int dx = -3; dx <= 3; dx++)
                        targetArea.Add((slot.X + dx, slot.Y + dy));
                yield return new Until("the group arrives near its assigned places on land and in the moat", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        int arrived = 0, settledElsewhere = 0, onIsland = 0, onMoat = 0;
                        string firstMissing = null;
                        for (int i = 0; i < selected.Length; i++)
                        {
                            var state = Snapshot(selected[i]);
                            var current = state.Tile;
                            int distance = Math.Max(Math.Abs(current.X - assigned[i].X), Math.Abs(current.Y - assigned[i].Y));
                            if (distance > 3)
                            {
                                // The native collision resolver can settle a unit at a different
                                // spot inside the same group footprint (BEF-03).
                                bool settled = !state.HasLivePath && state.Requested == assigned[i] &&
                                    current == state.Goal && current != starts[i];
                                if (settled && (targetArea.Contains(current) ||
                                    distance == 4 && SameDryArrivalComponent(current, assigned[i])))
                                    settledElsewhere++;
                                else
                                {
                                    if (firstMissing == null && arrivalTimer.ElapsedMilliseconds >= nextSample)
                                        firstMissing = $"{selected[i]}:{state} assigned={assigned[i]}";
                                    continue;
                                }
                            }
                            arrived++;
                            if (OnIsland(current) && OnIsland(assigned[i])) onIsland++;
                            if (InWater(current) && InWater(assigned[i])) onMoat++;
                        }
                        if (arrived != count || onIsland == 0 || (wet > 0 && onMoat == 0))
                        {
                            if (arrivalTimer.ElapsedMilliseconds >= nextSample)
                            {
                                nextSample += 15000;
                                AcceptLog.Info($"PATHFINDING_ISLAND_PROGRESS target={destination} arrived={arrived}/{count} " +
                                    $"island={onIsland} moat={onMoat} settledElsewhere={settledElsewhere} firstMissing={firstMissing}");
                            }
                            return false;
                        }
                        AcceptLog.Info($"PATHFINDING_ISLAND_ARRIVAL target={destination} arrived={arrived} island={onIsland} " +
                            $"moat={onMoat} settledElsewhere={settledElsewhere}");
                        return true;
                    }
                });

                bool SameDryArrivalComponent((int X, int Y) current, (int X, int Y) assignedTile)
                {
                    if (InWater(current) || InWater(assignedTile)) return false;
                    var components = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                    ushort currentComponent = components[tiles.GetTileId(current.X, current.Y)];
                    return currentComponent != 0 && currentComponent == components[tiles.GetTileId(assignedTile.X, assignedTile.Y)];
                }
            }
            finally
            {
                lock (WorldActions.Engine())
                {
                    InputSteps.ClearMapHover();
                    foreach (var actor in actors) DeleteActor(actor.Id, actor.Global);
                    foreach (var guard in islandGuards) DeleteActor(guard.Id, guard.Global);
                    DeleteActor(anchorGuard.Id, anchorGuard.Global);
                }
            }
            yield return new Until("the island group is removed", () => actors.All(actor => UnitGlobalId(actor.Id) != actor.Global));
        }

        private static IEnumerable<Wait> CrossCohort(Step step)
        {
            string cohort = step.Arg(0);
            var kinds = cohort switch
            {
                "single-maceman" => new[] { eChimps.CHIMP_TYPE_MACEMAN },
                "macemen" => new[] { eChimps.CHIMP_TYPE_MACEMAN, eChimps.CHIMP_TYPE_MACEMAN },
                "archers" => new[] { eChimps.CHIMP_TYPE_ARCHER, eChimps.CHIMP_TYPE_ARCHER },
                "maceman-swordsman" => new[] { eChimps.CHIMP_TYPE_MACEMAN, eChimps.CHIMP_TYPE_SWORDSMAN },
                _ => throw new ArgumentException($"unknown moat cohort {cohort}")
            };
            int y = island.Y + step.Int(1, 0);
            var inside = (X: island.X, Y: y);
            var shore = (X: island.X + 10, Y: y);
            int[] selected;
            uint[] globals;
            lock (WorldActions.Engine())
            {
                selected = kinds.Select((kind, i) => Spawn(inside.X,
                    inside.Y + (kind == eChimps.CHIMP_TYPE_SWORDSMAN ? 5 : i + 1), kind)).ToArray();
                globals = selected.Select(UnitGlobalId).ToArray();
            }
            try
            {
                foreach (Wait wait in SelectUnits(selected)) yield return wait;
                Runner.Require(friendlyMoat == (moatOwner == owner || GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(owner, moatOwner)),
                    "moat owner team changed after the fixture was placed");
                if (!friendlyMoat)
                {
                    foreach (Wait wait in CheckHostileCrossing(selected, shore)) yield return wait;
                }
                int crossings = selected.Length == 1 ? 3 : 2;
                for (int attempt = 0; friendlyMoat && attempt < crossings; attempt++)
                {
                    bool entering = (attempt & 1) != 0;
                    var destination = entering ? inside : shore;
                    var before = selected.Select(Snapshot).ToArray();
                    bool ExpectedToCross(int i) => kinds[i] != eChimps.CHIMP_TYPE_SWORDSMAN;
                    bool Inside((int X, int Y) tile) => Math.Abs(tile.X - island.X) <= InnerHalfWidth &&
                        Math.Abs(tile.Y - island.Y) <= InnerHalfHeight;
                    bool MoverArrived(int i)
                    {
                        var tile = Snapshot(selected[i]).Tile;
                        int tolerance = selected.Length == 1 ? 0 : BrushSpacing;
                        return (entering ? Inside(tile) : tile.X > island.X + OuterHalfWidth) &&
                            Math.Abs(tile.X - destination.X) + Math.Abs(tile.Y - destination.Y) <= tolerance;
                    }

                    Runner.Require(Enumerable.Range(0, selected.Length).Where(ExpectedToCross).All(i =>
                        entering ? before[i].Tile.X > island.X + OuterHalfWidth : Inside(before[i].Tile)),
                        $"{cohort} must start on the opposite shore before crossing toward {destination}");
                    var trace = new MoveTrace(destination, selected);
                    using var groups = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(trace.Group);
                    using var units = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(trace.Unit);
                    try
                    {
                        foreach (Wait wait in ClickWhenReady(destination)) yield return wait;
                        int clickedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until("the simulation reported the move outcome or the observation window expired", () =>
                            trace.HasOutcome || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickedAt + 80);
                        Runner.Require(trace.Delivered, $"accepted cursor did not deliver the {cohort} click to {destination}");
                        Runner.Require(trace.Accepted, $"the simulation rejected the {cohort} move to {destination} after accepting the cursor");
                        yield return new Until($"all eligible {cohort} units reach the opposite shore", () =>
                            Enumerable.Range(0, selected.Length).Where(ExpectedToCross).All(MoverArrived));
                        if (cohort == "maceman-swordsman")
                        {
                            var sword = Snapshot(selected[1]);
                            if (entering)
                                Runner.Require(Inside(sword.Tile) && sword.Tile != before[1].Tile,
                                    "the swordsman already on the destination shore did not execute its local move");
                            else
                                Runner.Require(sword.Equals(before[1]), "mixed click changed the excluded swordsman's state");
                        }
                    }
                    finally
                    {
                        trace.Log();
                        AcceptLog.Info($"PATHFINDING_ISLAND_COHORT cohort={cohort} target={destination} entering={entering} " +
                            $"before={string.Join(", ", before)} after={string.Join(", ", selected.Select(Snapshot))}");
                    }
                }
            }
            finally
            {
                lock (WorldActions.Engine())
                {
                    InputSteps.ClearMapHover();
                    for (int i = 0; i < selected.Length; i++)
                        DeleteActor(selected[i], globals[i]);
                }
            }
            yield return new Until("the cohort actors are removed", () =>
                !selected.Where((id, i) => UnitGlobalId(id) == globals[i]).Any());
        }

        private static IEnumerable<Wait> CheckHostileCrossing(int[] selected, (int X, int Y) destination)
        {
            var before = selected.Select(Snapshot).ToArray();
            var trace = new MoveTrace(destination, selected);
            using var groups = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(trace.Group);
            using var units = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(trace.Unit);
            try
            {
                foreach (Wait wait in HoverForMove(destination, false)) yield return wait;
                foreach (Wait wait in InputSteps.ClickTile(destination.X, destination.Y, !ConfigSettings.Settings_SH1RTSControls))
                    yield return wait;
                int clickedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("a hostile moat blocks the move for the observation window", () =>
                    Volatile.Read(ref FrameworkPlugin.Ticks) >= clickedAt + 100);
                Runner.Require(!trace.Delivered && selected.Select(Snapshot).SequenceEqual(before),
                    "hostile-moat ground click delivered a move or changed an actor's state");
            }
            finally
            {
                trace.Log();
                AcceptLog.Info($"PATHFINDING_ISLAND_HOSTILE target={destination} local={owner} moatOwner={moatOwner} " +
                    $"before={string.Join(", ", before)} after={string.Join(", ", selected.Select(Snapshot))}");
            }
        }

        private static IEnumerable<Wait> Move(Step step)
        {
            bool moats = step.Arg(0, "") == "moats";
            foreach (Wait wait in PrepareRing(moats)) yield return wait;
            SpawnGroup();

            foreach (Wait wait in SelectUnits(blocked)) yield return wait;
            foreach (Wait wait in ClickWhenReady(priorTarget)) yield return wait;
            yield return new Until("swordsman follows its previous order inside the island", () => FollowsPreviousOrder(Snapshot(blocked)));

            foreach (Wait wait in SelectUnits(blocked, digger, outside)) yield return wait;
            var previous = Snapshot(blocked);
            Runner.Require(FollowsPreviousOrder(previous) && previous.Tile.Y + BrushSpacing < priorTarget.Y,
                $"mixed fixture needs an active previous order with distance remaining: priorTarget={priorTarget} before={previous}");
            var priorDigger = Snapshot(digger);
            var priorOutside = Snapshot(outside);
            AcceptLog.Info($"PATHFINDING_ISLAND_PRIOR_ORDER destination={priorTarget} state={previous}");
            var trace = new MoveTrace(target, new[] { outside, digger, blocked });
            using var groups = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(trace.Group);
            using var units = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(trace.Unit);
            try
            {
                foreach (Wait wait in ClickWhenReady(target)) yield return wait;
                var afterClick = Snapshot(blocked);
                Runner.Require(FollowsPreviousOrder(afterClick) && afterClick.Requested == previous.Requested,
                    $"group click replaced the excluded swordsman's prior order: before={previous} after={afterClick}");
                int after = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("simulation advances after the mixed command",
                    () => Volatile.Read(ref FrameworkPlugin.Ticks) >= after + 100);
            }
            finally
            {
                lock (WorldActions.Engine()) InputSteps.ClearMapHover();
                trace.Log();
            }
            var afterOutside = Snapshot(outside);
            Runner.Require(trace.MatchingGroups > 0, "accepted ground cursor did not stage a matching tribe move to the target");
            Runner.Require(afterOutside.Tile.X >= priorOutside.Tile.X + 3,
                $"group move reached game but did not advance outside soldier: before={priorOutside} after={afterOutside}");

            var afterBlocked = Snapshot(blocked);
            var afterDigger = Snapshot(digger);
            Runner.Require(afterBlocked.Tile.Y > previous.Tile.Y &&
                (afterBlocked.Tile == priorTarget || FollowsPreviousOrder(afterBlocked)),
                $"excluded swordsman did not continue its prior order: before={previous} after={afterBlocked}");
            if (moats)
                yield return new Until("eligible digger crosses the friendly moat", () => Snapshot(digger).Tile.X >= island.X + OuterHalfWidth + 1);
            else
                Runner.Require(afterDigger.Equals(priorDigger), "digger received a cross-moat order while traversal was off");
            AcceptLog.Info($"PATHFINDING_ISLAND_MOVE moats={moats} island={island} target={target} outside={afterOutside} blockedBefore={previous} blockedAfter={afterBlocked} priorTarget={priorTarget} diggerAfter={Snapshot(digger)}");

            if (moats)
            {
                foreach (bool diggerFirst in new[] { false, true })
                    foreach (Wait wait in CrossFromOutside(diggerFirst)) yield return wait;
            }
        }

        private static IEnumerable<Wait> CrossFromOutside(bool diggerFirst)
        {
            int y = island.Y + (diggerFirst ? -4 : 4);
            (int X, int Y) destination = (island.X, y);
            int x = island.X + OuterHalfWidth + 4;
            int mover, swordsman;
            lock (WorldActions.Engine())
            {
                if (diggerFirst)
                {
                    mover = Spawn(x, y, eChimps.CHIMP_TYPE_ARCHER);
                    swordsman = Spawn(x + 1, y, eChimps.CHIMP_TYPE_SWORDSMAN);
                }
                else
                {
                    swordsman = Spawn(x + 1, y, eChimps.CHIMP_TYPE_SWORDSMAN);
                    mover = Spawn(x, y, eChimps.CHIMP_TYPE_ARCHER);
                }
            }
            foreach (Wait wait in SelectUnits(mover, swordsman)) yield return wait;
            var before = Snapshot(swordsman);
            try
            {
                foreach (Wait wait in ClickWhenReady(destination)) yield return wait;
                yield return new Until("only the digger enters the moat island", () => Snapshot(mover).Tile.X <= island.X + InnerHalfWidth);
                Runner.Require(Snapshot(swordsman).Equals(before), "mixed moat command changed the ineligible swordsman's order");
                AcceptLog.Info($"PATHFINDING_ISLAND_ENTER diggerFirst={diggerFirst} archer={mover} swordsman={swordsman} target={destination}");
            }
            finally { lock (WorldActions.Engine()) InputSteps.ClearMapHover(); }
        }

        private static IEnumerable<Wait> RepeatedCrossing(Step step)
        {
            int y = island.Y + 7;
            int x = island.X + OuterHalfWidth + 4;
            int horseman, assassin, spearman, slave;
            lock (WorldActions.Engine())
            {
                horseman = Spawn(x + 1, y - 1, eChimps.CHIMP_TYPE_ARAB_HORSEMAN);
                assassin = Spawn(x + 1, y + 1, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                spearman = Spawn(x, y - 1, eChimps.CHIMP_TYPE_SPEARMAN);
                slave = Spawn(x, y + 1, eChimps.CHIMP_TYPE_ARAB_SLAVE);
            }
            foreach (Wait wait in SelectUnits(horseman, assassin, spearman, slave)) yield return wait;
            try
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    bool entering = attempt % 2 == 0;
                    (int X, int Y) destination = entering ? (island.X, y) : (x + 3, y);
                    var horseBefore = Snapshot(horseman);
                    var assassinBefore = Snapshot(assassin);
                    bool InTargetRegion(int id)
                    {
                        var tile = Snapshot(id).Tile;
                        return entering
                            ? Math.Abs(tile.X - island.X) <= InnerHalfWidth && Math.Abs(tile.Y - island.Y) <= InnerHalfHeight
                            : tile.X > island.X + OuterHalfWidth;
                    }

                    Runner.Require(!InTargetRegion(spearman) && !InTargetRegion(slave),
                        "both moat-capable units must start on the opposite side");
                    foreach (Wait wait in ClickWhenReady(destination)) yield return wait;
                    yield return new Until("both moat-capable units cross on the same mixed selection",
                        () => InTargetRegion(spearman) && InTargetRegion(slave));
                    if (entering)
                    {
                        Runner.Require(Snapshot(horseman).Equals(horseBefore) && Snapshot(assassin).Equals(assassinBefore),
                            "a unit without moat traversal changed its order on a cross-moat click");
                    }
                    else
                    {
                        int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until("exterior units execute their local move",
                            () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
                        Runner.Require(Snapshot(horseman).Tile != horseBefore.Tile &&
                            Snapshot(assassin).Tile != assassinBefore.Tile,
                            "a unit already on the destination side was excluded from the mixed move");
                    }

                    AcceptLog.Info($"PATHFINDING_ISLAND_REPEAT attempt={attempt + 1} entering={entering} " +
                        $"spearman={Snapshot(spearman)} slave={Snapshot(slave)} horseman={Snapshot(horseman)} assassin={Snapshot(assassin)}");
                }
            }
            finally { lock (WorldActions.Engine()) InputSteps.ClearMapHover(); }
        }

        private static IEnumerable<Wait> ShiftCrossing(Step step)
        {
            int y = island.Y - 8;
            int x = island.X + OuterHalfWidth + 4;
            int[] units;
            lock (WorldActions.Engine())
            {
                units = new[]
                {
                    Spawn(x + 1, y - 1, eChimps.CHIMP_TYPE_ARAB_HORSEMAN),
                    Spawn(x + 1, y + 1, eChimps.CHIMP_TYPE_ARAB_ASSASIN),
                    Spawn(x, y - 1, eChimps.CHIMP_TYPE_SPEARMAN),
                    Spawn(x, y + 1, eChimps.CHIMP_TYPE_ARAB_SLAVE)
                };
            }
            var inside = (X: island.X, Y: y);
            var outsideTarget = (X: x + 3, Y: y);
            var insideAgain = (X: island.X, Y: y + 2);
            using var queue = new PathfindingShiftOrders(units, inside, outsideTarget, insideAgain);
            foreach (var wait in queue.SelectAndEnqueue(owner, viaMouse: step.Arg(0, "") == "mouse")) yield return wait;
            uint[] globals = units.Select(UnitGlobalId).ToArray();
            var start = queue.InitialTiles;
            yield return new Until("the return and second entrance were dispatched", () => queue.Count >= 3);

            bool Inside((int X, int Y) tile) =>
                Math.Abs(tile.X - island.X) <= InnerHalfWidth && Math.Abs(tile.Y - island.Y) <= InnerHalfHeight;
            queue.Starts(0, inside);
            var afterEntry = queue.Starts(1, outsideTarget);
            Runner.Require(afterEntry[0] == start[0] && afterEntry[1] == start[1] && Inside(afterEntry[2]) && Inside(afterEntry[3]),
                "first queued crossing must move both diggers and leave the horseman and Assassin outside");
            var afterExit = queue.Starts(2, insideAgain);
            Runner.Require(afterExit.All(tile => tile.X > island.X + OuterHalfWidth) &&
                afterExit[0] != start[0] && afterExit[1] != start[1],
                "return waypoint must bring back both diggers and move both units already outside");
            yield return new Until("both diggers complete the second crossing without taking the other units",
                () => Inside(PathfindingShiftOrders.Tile(units[2])) && Inside(PathfindingShiftOrders.Tile(units[3])));
            yield return new Until("the completed waypoint queue is empty", () => queue.Finished);
            Runner.Require(PathfindingShiftOrders.Tile(units[0]) == afterExit[0] &&
                PathfindingShiftOrders.Tile(units[1]) == afterExit[1] && queue.Count == 3,
                "second queued crossing changed an excluded unit or duplicated a waypoint");
            AcceptLog.Info($"PATHFINDING_SHIFT_MOAT completed={queue.Count} sequence=entry,exit,entry " +
                $"final={string.Join(", ", units.Select(PathfindingShiftOrders.Tile))}");
            lock (WorldActions.Engine())
                for (int i = 0; i < units.Length; i++)
                    DeleteActor(units[i], globals[i]);
            yield return new Until("moat waypoint actors removed before the next selection", () =>
                !units.Where((id, i) => UnitGlobalId(id) == globals[i] && globals[i] != 0).Any());
        }

        private static IEnumerable<Wait> ShiftBlocked(Step step)
        {
            int x = island.X + OuterHalfWidth + 4, y = island.Y + 10;
            var first = (X: x + 3, Y: y);
            var blocked = (X: island.X, Y: y);
            var last = (X: x + 1, Y: y + 3);
            int[] units;
            lock (WorldActions.Engine())
            {
                units = new[] { Spawn(x, y, eChimps.CHIMP_TYPE_ARAB_HORSEMAN),
                    Spawn(x, y + 1, eChimps.CHIMP_TYPE_ARAB_HORSEMAN) };
            }
            // Insert a waypoint that could become blocked after it was clicked. The
            // simulation still receives it through the real Shift queue executor.
            long logStart = AcceptLog.Position;
            using var queue = new PathfindingShiftOrders(units, first, blocked, last);
            foreach (Wait wait in queue.SelectAndEnqueue(owner)) yield return wait;
            yield return new Until("both local waypoints and the blocked one were consumed", () => queue.Count >= 3);
            queue.Starts(0, first);
            var beforeBlocked = queue.Starts(1, blocked);
            var afterBlocked = queue.Starts(2, last);
            Runner.Require(queue.WasVetoed(1) && beforeBlocked.SequenceEqual(afterBlocked) && beforeBlocked.All(tile => tile.X > island.X + OuterHalfWidth) &&
                !beforeBlocked.SequenceEqual(queue.InitialTiles), "blocked waypoint moved the riders or ran before the initial move");
            yield return new Until("both riders reach the final local waypoint", () => units.Select(PathfindingShiftOrders.Tile).All(tile =>
                Math.Abs(tile.X - last.X) + Math.Abs(tile.Y - last.Y) <= BrushSpacing));
            yield return new Until("blocked waypoint left no queued commands", () => queue.Finished);
            Runner.Require(queue.Count == 3, "the blocked waypoint was dispatched repeatedly");
            string[] unexpectedErrors = AcceptLog.Errors(logStart).Where(error =>
                !error.Contains("[GameTribeManagerAPI] [IssueMoveHereCommand]") ||
                !error.Contains($"to position ({blocked.X}, {blocked.Y}). Result: 0")).ToArray();
            Runner.Require(unexpectedErrors.Length == 0, "unexpected waypoint error: " + string.Join(" | ", unexpectedErrors));
            step.AllowErrors = true; // The Extender reports an intentional Pre veto as a rejected API call.
            AcceptLog.Info($"PATHFINDING_SHIFT_BLOCKED consumed={queue.Count} target={blocked} final={string.Join(", ", units.Select(PathfindingShiftOrders.Tile))}");
        }

        private static IEnumerable<Wait> SelectUnits(params int[] selected)
        {
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(selected.ToList()), "island selection refused");
            yield return new Until("island test units selected", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 4 &&
                LocalSelectionAPI.TryCapture(owner, out var selection) && selection.Count == selected.Length &&
                Enumerable.Range(0, selection.Count).All(index => selected.Contains(selection[index].UnitId)));
        }

        private static IEnumerable<Wait> ClickWhenReady((int X, int Y) destination)
        {
            foreach (Wait wait in HoverForMove(destination, true)) yield return wait;
            foreach (Wait wait in InputSteps.ClickTile(destination.X, destination.Y, !ConfigSettings.Settings_SH1RTSControls))
                yield return wait;
        }

        private static IEnumerable<Wait> HoverForMove((int X, int Y) destination, bool allowed)
        {
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(destination.X, destination.Y));
            lock (WorldActions.Engine()) InputSteps.HoverMapTile(destination.X, destination.Y);
            int startTick = Volatile.Read(ref FrameworkPlugin.Ticks);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var feedback = default((int File, int Image, int Command, int Detail));
            bool matches = false, expectedFeedback = false;
            while (timer.ElapsedMilliseconds < 3500)
            {
                yield return NextFrame.Instance;
                lock (WorldActions.Engine())
                {
                    feedback = PathfindingHoverSteps.ReadCursorFeedback();
                    matches = CurrentTargetMatches(destination);
                }
                expectedFeedback = allowed ? IsAcceptedMove(feedback) : feedback == (0xAC, 0x41, 0x11, -10);
                if (matches && Volatile.Read(ref FrameworkPlugin.Ticks) >= startTick + 3 && expectedFeedback) break;
            }
            AcceptLog.Info($"PATHFINDING_ISLAND_CURSOR target={destination} matched={matches} allowed={allowed} feedback={feedback}");
            Runner.Require(matches && expectedFeedback && Volatile.Read(ref FrameworkPlugin.Ticks) >= startTick + 3,
                $"expected the actual island target to show {(allowed ? "an accepted move" : "an unreachable move")}");
        }

        private static bool IsAcceptedMove((int File, int Image, int Command, int Detail) value) =>
            value.File == 0x6B && value.Detail == 0 &&
            ((value.Image == 0 && value.Command == 1) || (value.Image == 20 && value.Command == 9));

        private static unsafe bool CurrentTargetMatches((int X, int Y) destination)
        {
            var players = GamePlayerManagerAPI.Instance;
            var cursor = players.GetCursorManager().Pointer;
            return cursor != null && cursor->r_MouseTileX == destination.X && cursor->r_MouseTileY == destination.Y &&
                cursor->r_HoverOverBuildingId == 0 && cursor->r_HoverOverUnitId == 0;
        }

        private sealed class MoveTrace
        {
            private readonly (int X, int Y) destination;
            private readonly int[] selected;
            private readonly List<string> observed = new List<string>();
            private int matchingDispatches, completedDispatch, acceptedDispatch;
            internal int MatchingGroups;
            internal int LeaderId;
            internal bool Delivered => Volatile.Read(ref matchingDispatches) > 0;
            internal bool HasOutcome => Volatile.Read(ref completedDispatch) > 0;
            internal bool Accepted => Volatile.Read(ref acceptedDispatch) > 0;

            internal MoveTrace((int X, int Y) destination, int[] selected)
            {
                this.destination = destination;
                this.selected = selected;
            }

            internal void Group(TribeIssueOrderMoveHereEventArgs args)
            {
                if (args.TileX != destination.X || args.TileY != destination.Y) return;
                Interlocked.Increment(ref matchingDispatches);
                if (args.Phase == EventHookPhase.Post)
                {
                    Interlocked.Increment(ref MatchingGroups);
                    LeaderId = ReadLeader(args.TribeId);
                    if (args.ReturnValue > 0) Interlocked.Increment(ref acceptedDispatch);
                    Interlocked.Increment(ref completedDispatch);
                }
                else if (args.SkipOriginalFunction) Interlocked.Increment(ref completedDispatch);
                Record($"group {args.Phase} tribe={args.TribeId} tile={args.TileX},{args.TileY} kind={args.MoveType} result={args.ReturnValue} skip={args.SkipOriginalFunction}");
            }

            private static unsafe int ReadLeader(int tribeId) =>
                GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null
                    ? tribe->r_LeaderUnitId : 0;

            internal void Unit(UnitMoveHereEventArgs args)
            {
                if (!selected.Contains(args.UnitId)) return;
                if (args.TileX == destination.X && args.TileY == destination.Y)
                {
                    Interlocked.Increment(ref matchingDispatches);
                    if (args.Phase == EventHookPhase.Post && args.ReturnValue > 0)
                    {
                        Interlocked.Increment(ref acceptedDispatch);
                        Interlocked.Increment(ref completedDispatch);
                    }
                }
                Record($"unit {args.Phase} id={args.UnitId} tile={args.TileX},{args.TileY} result={args.ReturnValue}");
            }

            private void Record(string entry)
            {
                lock (observed)
                    if (observed.Count < 20) observed.Add(entry);
            }

            internal void Log()
            {
                lock (observed)
                    AcceptLog.Info($"PATHFINDING_ISLAND_DISPATCH target={destination} matching={matchingDispatches} groups={MatchingGroups} observed={string.Join(";", observed)}");
            }
        }

        private static void PlaceRing(string ownership)
        {
            lock (WorldActions.Engine())
            {
                owner = WorldActions.Local();
                var player = GamePlayerManagerAPI.Instance;
                moatOwner = owner;
                friendlyMoat = ownership != "enemy";
                if (ownership != "own")
                {
                    Runner.Require(ownership == "allied" || ownership == "enemy", "unknown moat fixture ownership " + ownership);
                    int[] ais = player.GetAlivePlayerIds().Where(id => id != owner && player.GetPlayerKeepId(id) > 0)
                        .OrderBy(id => id).ToArray();
                    Runner.Require(ais.Length == 2 && ais.All(player.IsAIPlayer),
                        $"foreign moat fixture needs two living AI players with Keeps, found {string.Join(", ", ais.Select(id => $"{id}/AI={player.IsAIPlayer(id)}"))}");
                    moatOwner = ais[0];
                    int localTeam = player.GetPlayerTeam(owner);
                    if (localTeam == 0)
                    {
                        localTeam = 1;
                        player.SetPlayerTeam(owner, localTeam);
                    }
                    int opposingTeam = localTeam == 1 ? 2 : 1;
                    player.SetPlayerTeam(ais[1], opposingTeam);
                    player.SetPlayerTeam(moatOwner, friendlyMoat ? localTeam : opposingTeam);
                    Runner.Require(player.IsPlayerAlliedTo(owner, moatOwner) == friendlyMoat && !player.IsPlayerAlliedTo(owner, ais[1]),
                        "moat owner team does not match the test case");
                }
                var keep = player.GetPlayerKeepPosition(owner);
                bool found = false;
                for (int distance = 15; distance <= 90 && !found; distance += BrushSpacing)
                for (int dy = -distance; dy <= distance && !found; dy += BrushSpacing)
                for (int dx = -distance; dx <= distance && !found; dx += BrushSpacing)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != distance || !ClearPatch(keep.X + dx, keep.Y + dy)) continue;
                    // A clear patch near the local keep can still reject the far
                    // player's brush. Reserve clearance for the whole moat ring.
                    if (moatOwner != owner && !PathfindingHoverSteps.HasForeignMoatClearance(
                        (keep.X + dx, keep.Y + dy), moatOwner, OuterHalfWidth, OuterHalfHeight)) continue;
                    island = (keep.X + dx, keep.Y + dy);
                    found = true;
                }
                Runner.Require(found, "no flat vacant moat fixture patch near the local Keep");

                int mapper = (int)eMappers.MAPPER_DUGMOAT;
                Runner.Require(EngineInterface.StartMapperItem(mapper) == mapper, "Vanilla declined the completed moat brush");
                try
                {
                    for (int dy = -OuterHalfHeight + 1; dy < OuterHalfHeight; dy += BrushSpacing)
                    for (int dx = -BrushSpacing; dx <= BrushSpacing; dx += BrushSpacing)
                    {
                        if (dx == 0 && Math.Abs(dy) < InnerHalfHeight) continue;
                        EngineInterface.PlaceMapperItem(mapper, island.X + dx, island.Y + dy, 0, moatOwner, true, false, 1);
                    }
                }
                finally { EngineInterface.StartMapperItem(0); }
                target = (island.X + 10, island.Y);
                priorTarget = (island.X - InnerHalfWidth, island.Y + InnerHalfHeight - 1);
                AcceptLog.Info($"PATHFINDING_ISLAND_FIXTURE local={owner} moatOwner={moatOwner} ownership={ownership} " +
                    $"island={island} target={target} priorTarget={priorTarget}");
            }
        }

        private static bool ClearPatch(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(x, y)) return false;
            int height = tiles.GetTileHeight(tiles.GetTileId(x, y));
            for (int dy = -OuterHalfHeight; dy <= OuterHalfHeight; dy++)
            for (int dx = -OuterHalfWidth; dx <= 11; dx++)
            {
                if (!tiles.IsTileInsideMapBounds(x + dx, y + dy)) return false;
                int tile = tiles.GetTileId(x + dx, y + dy);
                if (tiles.GetTileHeight(tile) != height || !tiles.IsTileWalkableAndUnoccupied(tile) ||
                    tiles.GetTileBuildingId(tile) != 0 || tiles.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand) return false;
            }
            return true;
        }

        private static unsafe void CheckRing()
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var failures = new List<string>();
                int moatCount = 0;
                for (int dy = -OuterHalfHeight; dy <= OuterHalfHeight; dy++)
                for (int dx = -OuterHalfWidth; dx <= OuterHalfWidth; dx++)
                {
                    int x = island.X + dx, y = island.Y + dy;
                    int tile = tiles.GetTileId(x, y);
                    var flags = tiles.GetTilePropertyFlag(tile);
                    bool moat = (flags & TilePropertyFlag.IsMoat) != 0;
                    if (moat)
                    {
                        moatCount++;
                        if (!tiles.TryGetMoatWorkTaskAtTile(x, y, out var record) || record.Pointer->r_OwnerPlayerId != moatOwner)
                            failures.Add($"{x},{y}/id={tile}/expectedOwner={moatOwner}");
                    }
                    if (moat != (Math.Abs(dx) > InnerHalfWidth || Math.Abs(dy) > InnerHalfHeight))
                        failures.Add($"{x},{y}/id={tile}/flags={flags}/height={tiles.GetTileHeight(tile)}");
                }
                Runner.Require(failures.Count == 0,
                    $"moat brush produced {moatCount} moat cells, {failures.Count} shape or owner mismatches: {string.Join(";", failures.Take(12))}");

                int start = tiles.GetTileId(island.X, island.Y);
                int destination = tiles.GetTileId(target.X, target.Y);
                var regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                Runner.Require((uint)start < (uint)regions.Length && (uint)destination < (uint)regions.Length,
                    "test coordinates are outside the path component grid");
                ushort beforeStart = regions[start], beforeDestination = regions[destination];
                if (beforeStart == 0 || beforeDestination == 0 || beforeStart == beforeDestination)
                {
                    Runner.Require(PathComponentRefresh.TryRefresh(force: true, out bool rebuilt, out string reason) &&
                        rebuilt, "completed moat shape requires a published path component grid: " + reason);
                    regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                }
                AcceptLog.Info($"PATHFINDING_ISLAND_TOPOLOGY moatCells={moatCount} before={beforeStart}/{beforeDestination} after={regions[start]}/{regions[destination]}");
                Runner.Require(regions[start] > 0 && regions[destination] > 0 && regions[start] != regions[destination],
                    "completed moat brush did not generate isolated ground components");
                int oldGoal = tiles.GetTileId(priorTarget.X, priorTarget.Y);
                Runner.Require((uint)oldGoal < (uint)regions.Length && regions[oldGoal] == regions[start],
                    "the prior order must remain inside the isolated ground component");
            }
        }

        private static void SpawnGroup()
        {
            lock (WorldActions.Engine())
            {
                blocked = Spawn(priorTarget.X, island.Y - InnerHalfHeight + 1, eChimps.CHIMP_TYPE_SWORDSMAN);
                digger = Spawn(island.X, island.Y + 1, eChimps.CHIMP_TYPE_ARCHER);
                outside = Spawn(island.X + 5, island.Y, eChimps.CHIMP_TYPE_SPEARMAN);
            }
        }

        private static unsafe int Spawn(int x, int y, eChimps type)
        {
            var tiles = GameTileManagerAPI.Instance;
            int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, x, y,
                tiles.GetTileHeight(tiles.GetTileId(x, y)), type));
            Runner.Require(id > 0 && UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                unit->r_UnitChimp == type && unit->r_CurrentTilePositionX == x && unit->r_CurrentTilePositionY == y,
                "island unit creation projected or skipped " + type);
            return id;
        }

        private static unsafe uint UnitGlobalId(int id)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) ? unit->r_GlobalId : 0;
        }

        private static unsafe void DeleteActor(int id, uint globalId)
        {
            if (globalId != 0 && UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                UnitAccess.IsReallyAlive(unit) && unit->r_GlobalId == globalId)
                unit->r_AliveState = AliveState.MarkedForDeletion;
        }

        private static bool FollowsPreviousOrder(((int X, int Y) Tile, (int X, int Y) Goal, (int X, int Y) Requested, bool HasLivePath) state) =>
            state.HasLivePath && (state.Goal == priorTarget || state.Requested == priorTarget);

        private static unsafe ((int X, int Y) Tile, (int X, int Y) Goal, (int X, int Y) Requested, bool HasLivePath) Snapshot(int id)
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                    unit != null && UnitAccess.IsReallyAlive(unit), "island test unit is unavailable");
                return ((unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY),
                    (unit->r_TargetTilePositionX, unit->r_TargetTilePositionY),
                    (unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY),
                    unit->r_PathPlanStateBitFlags != 0 && unit->r_CurrentPathPlanIndex < unit->r_PathPlanLength);
            }
        }
    }
}
