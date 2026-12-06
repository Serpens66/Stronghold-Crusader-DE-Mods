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

namespace UiAcceptance
{
    internal static class PathfindingIslandSteps
    {
        private const int BrushSpacing = 3;
        private const int OuterHalfWidth = 4;
        private const int OuterHalfHeight = 16;
        private const int InnerHalfWidth = 1;
        private const int InnerHalfHeight = 13;
        private static int owner;
        private static (int X, int Y) island, target, priorTarget;
        private static int digger, blocked, outside;

        internal static void Register()
        {
            Runner.Register("PathfindingIsland.Move", Move);
            Runner.Register("PathfindingIsland.RepeatedCrossing", RepeatedCrossing);
            Runner.Register("PathfindingIsland.ShiftCrossing", ShiftCrossing);
        }

        private static IEnumerable<Wait> Move(Step step)
        {
            bool moats = step.Arg(0, "") == "moats";
            PathfindingHoverSteps.RequireCursorLayout();
            PathfindingHoverSteps.ReadEffectiveSettings(moats);
            PlaceRing();
            int placedAt = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("queued moat brush operations executed", () =>
                Volatile.Read(ref UiAcceptancePlugin.Ticks) >= placedAt + 20);
            CheckRing();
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
            var trace = new MoveTrace();
            using var groups = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(trace.Group);
            using var units = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(trace.Unit);
            try
            {
                foreach (Wait wait in ClickWhenReady(target)) yield return wait;
                var afterClick = Snapshot(blocked);
                Runner.Require(FollowsPreviousOrder(afterClick) && afterClick.Requested == previous.Requested,
                    $"group click replaced the excluded swordsman's prior order: before={previous} after={afterClick}");
                int after = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until("simulation advances after the mixed command",
                    () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= after + 100);
            }
            finally
            {
                lock (HuntSteps.Engine()) InputSteps.ClearMapHover();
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
            lock (HuntSteps.Engine())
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
            finally { lock (HuntSteps.Engine()) InputSteps.ClearMapHover(); }
        }

        private static IEnumerable<Wait> RepeatedCrossing(Step step)
        {
            int y = island.Y + 7;
            int x = island.X + OuterHalfWidth + 4;
            int horseman, assassin, spearman, slave;
            lock (HuntSteps.Engine())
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
                        int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                        yield return new Until("exterior units execute their local move",
                            () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 20);
                        Runner.Require(Snapshot(horseman).Tile != horseBefore.Tile &&
                            Snapshot(assassin).Tile != assassinBefore.Tile,
                            "a unit already on the destination side was excluded from the mixed move");
                    }

                    AcceptLog.Info($"PATHFINDING_ISLAND_REPEAT attempt={attempt + 1} entering={entering} " +
                        $"spearman={Snapshot(spearman)} slave={Snapshot(slave)} horseman={Snapshot(horseman)} assassin={Snapshot(assassin)}");
                }
            }
            finally { lock (HuntSteps.Engine()) InputSteps.ClearMapHover(); }
        }

        private static IEnumerable<Wait> ShiftCrossing(Step step)
        {
            int y = island.Y - 8;
            int x = island.X + OuterHalfWidth + 4;
            int[] units;
            lock (HuntSteps.Engine())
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
            foreach (var wait in queue.SelectAndEnqueue(owner)) yield return wait;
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
        }

        private static IEnumerable<Wait> SelectUnits(params int[] selected)
        {
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(selected.ToList()), "island selection refused");
            yield return new Until("island test units selected", () =>
                Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 4 &&
                LocalSelectionAPI.TryCapture(owner, out var selection) && selection.Count == selected.Length &&
                Enumerable.Range(0, selection.Count).All(index => selected.Contains(selection[index].UnitId)));
        }

        private static IEnumerable<Wait> ClickWhenReady((int X, int Y) destination)
        {
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(destination.X, destination.Y));
            lock (HuntSteps.Engine()) InputSteps.HoverMapTile(destination.X, destination.Y);
            int startTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var feedback = default((int File, int Image, int Command, int Detail));
            bool matches = false;
            while (timer.ElapsedMilliseconds < 3500)
            {
                yield return NextFrame.Instance;
                lock (HuntSteps.Engine())
                {
                    feedback = PathfindingHoverSteps.ReadCursorFeedback();
                    matches = CurrentTargetMatches(destination);
                }
                if (matches && Volatile.Read(ref UiAcceptancePlugin.Ticks) >= startTick + 3 && IsAcceptedMove(feedback)) break;
            }
            AcceptLog.Info($"PATHFINDING_ISLAND_CURSOR target={destination} matched={matches} feedback={feedback}");
            Runner.Require(matches && IsAcceptedMove(feedback), "ground move cursor never authorized the actual island target");
            foreach (Wait wait in InputSteps.ClickTile(destination.X, destination.Y, !ConfigSettings.Settings_SH1RTSControls))
                yield return wait;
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
            private readonly List<string> observed = new List<string>();
            internal int MatchingGroups;

            internal void Group(TribeIssueOrderMoveHereEventArgs args)
            {
                if (args.TileX != target.X || args.TileY != target.Y) return;
                if (args.Phase == EventHookPhase.Post) Interlocked.Increment(ref MatchingGroups);
                Record($"group {args.Phase} tribe={args.TribeId} tile={args.TileX},{args.TileY} kind={args.MoveType} result={args.ReturnValue}");
            }

            internal void Unit(UnitMoveHereEventArgs args)
            {
                if (args.UnitId != outside && args.UnitId != digger && args.UnitId != blocked) return;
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
                    AcceptLog.Info($"PATHFINDING_ISLAND_DISPATCH groups={MatchingGroups} observed={string.Join(";", observed)}");
            }
        }

        private static void PlaceRing()
        {
            lock (HuntSteps.Engine())
            {
                owner = HuntSteps.Local();
                var player = GamePlayerManagerAPI.Instance;
                var keep = player.GetPlayerKeepPosition(owner);
                bool found = false;
                for (int distance = 15; distance <= 90 && !found; distance += BrushSpacing)
                for (int dy = -distance; dy <= distance && !found; dy += BrushSpacing)
                for (int dx = -distance; dx <= distance && !found; dx += BrushSpacing)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != distance || !ClearPatch(keep.X + dx, keep.Y + dy)) continue;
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
                        EngineInterface.PlaceMapperItem(mapper, island.X + dx, island.Y + dy, 0, owner, true, false, 1);
                    }
                }
                finally { EngineInterface.StartMapperItem(0); }
                target = (island.X + 10, island.Y);
                priorTarget = (island.X - InnerHalfWidth, island.Y + InnerHalfHeight - 1);
                AcceptLog.Info($"PATHFINDING_ISLAND_FIXTURE local={owner} island={island} target={target} priorTarget={priorTarget}");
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

        private static void CheckRing()
        {
            lock (HuntSteps.Engine())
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
                    if (moat) moatCount++;
                    if (moat != (Math.Abs(dx) > InnerHalfWidth || Math.Abs(dy) > InnerHalfHeight))
                        failures.Add($"{x},{y}/id={tile}/flags={flags}/height={tiles.GetTileHeight(tile)}");
                }
                Runner.Require(failures.Count == 0,
                    $"moat brush produced {moatCount} moat cells, {failures.Count} misplaced cells: {string.Join(";", failures.Take(12))}");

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
            lock (HuntSteps.Engine())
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

        private static bool FollowsPreviousOrder(((int X, int Y) Tile, (int X, int Y) Goal, (int X, int Y) Requested, bool HasLivePath) state) =>
            state.HasLivePath && (state.Goal == priorTarget || state.Requested == priorTarget);

        private static unsafe ((int X, int Y) Tile, (int X, int Y) Goal, (int X, int Y) Requested, bool HasLivePath) Snapshot(int id)
        {
            lock (HuntSteps.Engine())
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
