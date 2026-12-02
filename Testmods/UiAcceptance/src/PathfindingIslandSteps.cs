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
        private static int owner;
        private static (int X, int Y) island, target;
        private static int digger, blocked, outside;

        internal static void Register() => Runner.Register("PathfindingIsland.Move", Move);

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

            int[] selected = { blocked, digger, outside };
            int startTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(selected.ToList()), "island selection refused");
            yield return new Until("mixed island group selected", () =>
                Volatile.Read(ref UiAcceptancePlugin.Ticks) >= startTick + 4 &&
                LocalSelectionAPI.TryCapture(owner, out var selection) && selection.Count == selected.Length &&
                Enumerable.Range(0, selection.Count).All(index => selected.Contains(selection[index].UnitId)));

            var previous = Snapshot(blocked);
            var priorDigger = Snapshot(digger);
            var priorOutside = Snapshot(outside);
            var trace = new MoveTrace();
            using var groups = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(trace.Group);
            using var units = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(trace.Unit);
            try
            {
                foreach (Wait wait in ClickWhenReady()) yield return wait;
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
            Runner.Require(afterOutside.X >= priorOutside.X + 3,
                $"group move reached game but did not advance outside soldier: before={priorOutside} after={afterOutside}");


            var afterBlocked = Snapshot(blocked);
            var afterDigger = Snapshot(digger);
            Runner.Require(afterBlocked.Equals(previous), "unreachable non-digger lost its coordinate or order fields");
            if (moats)
                yield return new Until("eligible digger crosses the friendly moat", () => Snapshot(digger).X >= island.X + 5);
            else
                Runner.Require(afterDigger.Equals(priorDigger), "digger received a cross-moat order while traversal was off");
            AcceptLog.Info($"PATHFINDING_ISLAND_MOVE moats={moats} island={island} target={target} outside={Snapshot(outside)} blockedBefore={previous} blockedAfter={afterBlocked} diggerAfter={Snapshot(digger)}");
        }

        private static IEnumerable<Wait> ClickWhenReady()
        {
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
            lock (HuntSteps.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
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
                    matches = CurrentTargetMatches();
                }
                if (matches && Volatile.Read(ref UiAcceptancePlugin.Ticks) >= startTick + 3 && IsAcceptedMove(feedback)) break;
            }
            AcceptLog.Info($"PATHFINDING_ISLAND_CURSOR target={target} matched={matches} feedback={feedback}");
            Runner.Require(matches && IsAcceptedMove(feedback), "ground move cursor never authorized the actual island target");
            foreach (Wait wait in InputSteps.ClickTile(target.X, target.Y, !ConfigSettings.Settings_SH1RTSControls))
                yield return wait;
        }

        private static bool IsAcceptedMove((int File, int Image, int Command, int Detail) value) =>
            value.File == 0x6B && value.Detail == 0 &&
            ((value.Image == 0 && value.Command == 1) || (value.Image == 20 && value.Command == 9));

        private static unsafe bool CurrentTargetMatches()
        {
            var players = GamePlayerManagerAPI.Instance;
            var cursor = players.GetCursorManager().Pointer;
            return cursor != null && cursor->r_MouseTileX == target.X && cursor->r_MouseTileY == target.Y &&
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
                for (int distance = 15; distance <= 45 && !found; distance += 3)
                for (int dy = -distance; dy <= distance && !found; dy += 3)
                for (int dx = -distance; dx <= distance && !found; dx += 3)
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
                    for (int dy = -3; dy <= 3; dy += 3)
                    for (int dx = -3; dx <= 3; dx += 3)
                    {
                        if (dx == 0 && dy == 0) continue;
                        EngineInterface.PlaceMapperItem(mapper, island.X + dx, island.Y + dy, 0, owner, true, false, 1);
                    }
                }
                finally { EngineInterface.StartMapperItem(0); }
                target = (island.X + 10, island.Y);
                AcceptLog.Info($"PATHFINDING_ISLAND_FIXTURE local={owner} island={island} target={target}");
            }
        }

        private static bool ClearPatch(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(x, y)) return false;
            int height = tiles.GetTileHeight(tiles.GetTileId(x, y));
            for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 11; dx++)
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
                for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = island.X + dx, y = island.Y + dy;
                    int tile = tiles.GetTileId(x, y);
                    var flags = tiles.GetTilePropertyFlag(tile);
                    bool moat = (flags & TilePropertyFlag.IsMoat) != 0;
                    if (moat) moatCount++;
                    if (moat != (Math.Max(Math.Abs(dx), Math.Abs(dy)) >= 2))
                        failures.Add($"{x},{y}/id={tile}/flags={flags}/height={tiles.GetTileHeight(tile)}");
                }
                Runner.Require(failures.Count == 0,
                    $"moat brush produced {moatCount}/72 moat cells, {failures.Count} misplaced cells: {string.Join(";", failures.Take(12))}");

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
            }
        }

        private static void SpawnGroup()
        {
            lock (HuntSteps.Engine())
            {
                blocked = Spawn(island.X, island.Y - 1, eChimps.CHIMP_TYPE_SWORDSMAN);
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

        private static unsafe (int X, int Y, int TargetX, int TargetY, int AttackMoveX, int AttackMoveY) Snapshot(int id)
        {
            lock (HuntSteps.Engine())
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                    unit != null && UnitAccess.IsReallyAlive(unit), "island test unit is unavailable");
                return (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY,
                    unit->r_TargetTilePositionX, unit->r_TargetTilePositionY,
                    unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY);
            }
        }
    }
}
