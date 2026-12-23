using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private const int KeepMoatBrushWidth = 3;

        private static IEnumerable<Wait> KeepMoat(Step step)
        {
            PrepareOwnKeepMoatFixture();
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(keepTile.X, keepTile.Y));
            yield return new Delay(350);
            foreach (Wait wait in ClickKeep(attempt: -1, allow: true, macemanOnly: true, moat: false)) yield return wait;

            foreach (Wait wait in FinishKeepMoatTerrain()) yield return wait;
            foreach (Wait wait in ClickKeep(attempt: 0, allow: false)) yield return wait;
            foreach (Wait wait in ClickKeep(attempt: 1, allow: true, macemanOnly: true)) yield return wait;
            foreach (Wait wait in ClickKeep(attempt: 2, allow: true)) yield return wait;
            foreach (Wait wait in ClickKeep(attempt: 3, allow: true)) yield return wait;
        }

        private static IEnumerable<Wait> KeepWallMoat(Step step)
        {
            PrepareOwnKeepMoatFixture();
            var wall = (West: west, North: north, East: east, South: south);
            (int West, int North, int East, int South) moat;
            lock (WorldActions.Engine())
            {
                FindKeepMoatBounds(wall);
                moat = (west, north, east, south);
                source = FindKeepMoatStart();
                (west, north, east, south) = wall;
                BuildWallRing(owner);
            }
            int wallAt = Volatile.Read(ref FrameworkPlugin.Ticks);
            try
            {
                yield return new Until("the inner stone wall has been published", () =>
                    Volatile.Read(ref FrameworkPlugin.Ticks) >= wallAt + 20);
                CheckWalls(owner);
            }
            finally { (west, north, east, south) = moat; }
            foreach (Wait wait in FinishKeepMoatTerrain()) yield return wait;

            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(keepTile.X, keepTile.Y));
            yield return new Delay(350);
            foreach (Wait wait in ClickKeep(attempt: 0, allow: false, mixedBlocked: true)) yield return wait;
            source = FindKeepInteriorStart(wall);
            foreach (Wait wait in ClickKeep(attempt: 1, allow: true, fromInside: true)) yield return wait;
        }

        private static IEnumerable<Wait> FinishKeepMoatTerrain(int moatOwner = 0)
        {
            if (moatOwner == 0) moatOwner = owner;
            PlaceKeepMoat(moatOwner);
            int placedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("completed moat brush published", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= placedAt + 20);
            CheckKeepMoat(moatOwner);
            CheckKeepMoatTopology();
        }

        private static unsafe void PrepareOwnKeepMoatFixture()
        {
            RequireCursorLayout();
            ReadEffectiveSettings(moats: true);
            Runner.Require(APIShared.Simulation.PeaceTimeState.TryGetActive(out bool peace) && !peace,
                "Keep and moat fixture requires peace time disabled");
            lock (WorldActions.Engine())
            {
                owner = WorldActions.Local();
                BindFixtureKeep(owner);
                FindKeepMoatBounds();
                source = FindKeepMoatStart();
                AcceptLog.Info($"PATHFINDING_KEEP_MOAT_FIXTURE owner={owner} keep={keepId}/{keepGlobal} " +
                    $"tile={keepTile} source={source}");
            }
        }

        private static void PlaceKeepMoat(int moatOwner)
        {
            lock (WorldActions.Engine())
            {
                int mapper = (int)eMappers.MAPPER_DUGMOAT;
                Runner.Require(EngineInterface.StartMapperItem(mapper) == mapper, "completed moat brush unavailable");
                try
                {
                    for (int y = north; y < south; y += KeepMoatBrushWidth)
                    for (int x = west; x < east; x += KeepMoatBrushWidth)
                    {
                        if (!IsKeepMoatBorder(x, y)) continue;
                        EngineInterface.PlaceMapperItem(mapper, x + 1, y + 1, 0, moatOwner, true, false, 1);
                    }
                }
                finally { EngineInterface.StartMapperItem(0); }
                AcceptLog.Info($"PATHFINDING_KEEP_MOAT_RING keep={keepId}/{keepGlobal} owner={moatOwner} " +
                    $"ring=({west},{north})..({east},{south})");
            }
        }

        private static unsafe void FindKeepMoatBounds((int West, int North, int East, int South)? wall = null)
        {
            GameBuilding* keep = GetKeep();
            var players = GamePlayerManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            var door = players.GetPlayerKeepDoorPosition(keepOwner);
            int size = checked((int)keep->r_OccupyTileGridSize);
            int minX = Math.Min(keep->r_TilePositionXBegin, door.X);
            int minY = Math.Min(keep->r_TilePositionYBegin, door.Y);
            int maxX = Math.Max(keep->r_TilePositionXBegin + size - 1, door.X);
            int maxY = Math.Max(keep->r_TilePositionYBegin + size - 1, door.Y);
            if (wall.HasValue)
            {
                // Preserve dry cells between the two complete boundaries.
                var inner = wall.Value;
                minX = inner.West - 1;
                minY = inner.North - 1;
                maxX = inner.East + 1;
                maxY = inner.South + 1;
            }
            int level = tiles.GetTileHeight(tiles.GetTileId(door.X, door.Y));
            for (int pad = KeepMoatBrushWidth + 1; pad <= 20; pad++)
            for (int shiftY = -3; shiftY <= 3; shiftY++)
            for (int shiftX = -3; shiftX <= 3; shiftX++)
            {
                west = minX - pad + shiftX;
                north = minY - pad + shiftY;
                int width = ((maxX - minX + 1 + 2 * pad + KeepMoatBrushWidth - 1) / KeepMoatBrushWidth) * KeepMoatBrushWidth;
                int height = ((maxY - minY + 1 + 2 * pad + KeepMoatBrushWidth - 1) / KeepMoatBrushWidth) * KeepMoatBrushWidth;
                east = west + width - 1;
                south = north + height - 1;
                if (IsKeepMoatBorder(minX, minY) || IsKeepMoatBorder(maxX, maxY)) continue;
                if (KeepMoatTiles().All(point => IsFreeGround(point.X, point.Y) &&
                    tiles.GetTileHeight(tiles.GetTileId(point.X, point.Y)) == level &&
                    tiles.GetTilePropertyFlag(tiles.GetTileId(point.X, point.Y)) == TilePropertyFlag.IsLand))
                    return;
            }
            throw new StepFailure("no brush-aligned vacant moat perimeter encloses the same Keep and its door");
        }

        private static IEnumerable<(int X, int Y)> KeepMoatTiles()
        {
            for (int y = north; y <= south; y++)
            for (int x = west; x <= east; x++)
                if (IsKeepMoatBorder(x, y)) yield return (x, y);
        }

        private static bool IsKeepMoatBorder(int x, int y) =>
            x < west + KeepMoatBrushWidth || x > east - KeepMoatBrushWidth ||
            y < north + KeepMoatBrushWidth || y > south - KeepMoatBrushWidth;

        private static unsafe void CheckKeepMoat(int moatOwner)
        {
            lock (WorldActions.Engine())
            {
                RequireKeep();
                var tiles = GameTileManagerAPI.Instance;
                var invalid = new List<string>();
                int valid = 0, expected = 0;
                foreach (var p in KeepMoatTiles())
                {
                    expected++;
                    TilePropertyFlag flags = tiles.GetTilePropertyFlag(tiles.GetTileId(p.X, p.Y));
                    bool hasRecord = tiles.TryGetMoatWorkTaskAtTile(p.X, p.Y, out var record) && !record.IsNull;
                    if ((flags & TilePropertyFlag.IsMoat) != 0 && hasRecord && record.Pointer->r_OwnerPlayerId == moatOwner)
                    {
                        valid++;
                        continue;
                    }
                    if (invalid.Count < 16)
                        invalid.Add($"{p}:flags={flags}/" + (hasRecord
                            ? $"owner={record.Pointer->r_OwnerPlayerId}/progress={record.Pointer->r_Progress}"
                            : "no moat record"));
                }
                Runner.Require(valid == expected, $"completed owner-{moatOwner} Keep moat cells {valid}/{expected}; " +
                    $"first gaps {string.Join("; ", invalid)}");
            }
        }

        private static void CheckKeepMoatTopology()
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var pathing = GamePathingManagerAPI.Instance;
                var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(keepOwner);
                int outside = tiles.GetTileId(source.X, source.Y), entrance = tiles.GetTileId(door.X, door.Y);
                var regions = pathing.GetPathComponentGrid();
                ushort previousOutside = regions[outside], previousEntrance = regions[entrance];
                if (!IsRingReady())
                {
                    Runner.Require(PathComponentRefresh.TryRefresh(force: true, out bool rebuilt, out string reason) &&
                        rebuilt, "the stamped Keep moat must publish its component grid. " + reason);
                    regions = pathing.GetPathComponentGrid();
                }
                AcceptLog.Info($"PATHFINDING_KEEP_MOAT_TOPOLOGY source={source} door=({door.X},{door.Y}) " +
                    $"before={previousOutside}/{previousEntrance} after={regions[outside]}/{regions[entrance]}");
                Runner.Require(IsRingReady(), "the completed Keep moat must separate two distinct ground components");
            }
        }

        private static (int X, int Y) FindKeepMoatStart()
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(keepOwner);
                ushort exterior = regions[tiles.GetTileId(door.X, door.Y)];
                Runner.Require(exterior != 0, "the native Keep entrance needs a valid path component");
                for (int x = east + 4; x <= east + 18; x++)
                for (int y = keepTile.Y - 6; y <= keepTile.Y + 6; y++)
                    if (IsKeepRosterStart(x, y, regions, exterior)) return (x, y);
                throw new StepFailure("no vacant four-unit start near the exterior of the Keep moat");
            }
        }

        private static (int X, int Y) FindKeepInteriorStart((int West, int North, int East, int South) wall)
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var regions = GamePathingManagerAPI.Instance.GetPathComponentGrid();
                var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(keepOwner);
                ushort interior = regions[tiles.GetTileId(door.X, door.Y)];
                for (int y = wall.North + 1; y < wall.South - 1; y++)
                for (int x = wall.West + 1; x < wall.East - 1; x++)
                    if (Math.Abs(x - keepTile.X) + Math.Abs(y - keepTile.Y) > 6 &&
                        IsKeepRosterStart(x, y, regions, interior))
                        return (x, y);
                throw new StepFailure("no vacant four-unit start on the Keep side of the inner wall");
            }
        }

        private static bool IsKeepRosterStart(int x, int y, Span<ushort> regions, ushort component)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int dy = 0; dy < 2; dy++)
            for (int dx = 0; dx < 2; dx++)
                if (!IsFreeGround(x + dx, y + dy) || regions[tiles.GetTileId(x + dx, y + dy)] != component)
                    return false;
            return true;
        }

        private static IEnumerable<Wait> ClickKeep(int attempt, bool allow, bool macemanOnly = false,
            bool moat = true, bool mixedBlocked = false, bool fromInside = false)
        {
            int[] units;
            uint[] globals;
            lock (WorldActions.Engine())
            {
                var types = macemanOnly
                    ? new[] { eChimps.CHIMP_TYPE_MACEMAN }
                    : allow || mixedBlocked
                    ? new[] { eChimps.CHIMP_TYPE_ARAB_HORSEMAN, eChimps.CHIMP_TYPE_MACEMAN,
                        eChimps.CHIMP_TYPE_ARAB_ASSASIN, eChimps.CHIMP_TYPE_ARAB_SLAVE }
                    : new[] { eChimps.CHIMP_TYPE_ARAB_HORSEMAN, eChimps.CHIMP_TYPE_ARAB_ASSASIN };
                units = types.Select((type, i) => Spawn(source.X + i % 2, source.Y + i / 2, type)).ToArray();
                globals = new uint[units.Length];
            }

            try
            {
                yield return new Until("the native Keep roster has published its living identities", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        for (int i = 0; i < units.Length; i++)
                            globals[i] = WallUnitGlobalId(units[i]);
                        return globals.All(id => id != 0);
                    }
                });
                int selectedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(units.ToList()), "Keep moat selection refused");
                yield return new Until("Keep moat selection published", () =>
                    Volatile.Read(ref FrameworkPlugin.Ticks) >= selectedAt + 4 &&
                    LocalSelectionAPI.TryCapture(owner, out var selected) && selected.Count == units.Length &&
                    Enumerable.Range(0, selected.Count).All(i => units.Contains(selected[i].UnitId)));
                var starts = units.Select(PathfindingShiftOrders.Tile).ToArray();
                Runner.Require(units.All(id => IsInsideWall(id) == fromInside),
                    $"all members must start on the requested side of the Keep enclosure: inside={fromInside}");

                lock (WorldActions.Engine()) InputSteps.HoverMapTile(keepTile.X, keepTile.Y);
                int hoverAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("native cursor picked the Keep", () =>
                {
                    lock (WorldActions.Engine())
                        return Volatile.Read(ref FrameworkPlugin.Ticks) >= hoverAt + 4 &&
                            GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keepId;
                });
                (int X, int Y) destination;
                lock (WorldActions.Engine())
                {
                    RequireKeep();
                    var feedback = ReadCursorFeedback();
                    destination = ReadKeepMoveDestination();
                    AcceptLog.Info($"PATHFINDING_KEEP_MOAT attempt={attempt} moat={moat} expectedMove={allow} " +
                        $"macemanOnly={macemanOnly} keep={keepId}/{keepGlobal} " +
                        $"clicked={keepTile} destination={destination} feedback={feedback}");
                    Runner.Require(allow ? IsKeepMoveFeedback(feedback) : feedback == (0xAC, 0x41, 0x11, -10),
                        $"unexpected Keep cursor for roster {string.Join(",", units)}");
                    if (allow)
                        Runner.Require(destination.X >= west + KeepMoatBrushWidth && destination.X <= east - KeepMoatBrushWidth &&
                            destination.Y >= north + KeepMoatBrushWidth && destination.Y <= south - KeepMoatBrushWidth,
                            "accepted Keep movement must target the area around the Keep");
                    if (fromInside)
                        Runner.Require(destination == keepTile, "the interior mixed cohort must target the actual Keep roof");
                }

                int accepted = 0;
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.ReturnValue != 0 &&
                        args.TribeId == KeepActorTribe(units[0]) && (args.TileX, args.TileY) == destination)
                        Interlocked.Increment(ref accepted);
                }))
                {
                    foreach (Wait wait in InputSteps.ClickTile(keepTile.X, keepTile.Y, !ConfigSettings.Settings_SH1RTSControls))
                        yield return wait;
                    if (allow)
                    {
                        yield return new Until("the Keep move carries the cursor destination", () => Volatile.Read(ref accepted) > 0);
                        bool Arrived(int id)
                        {
                            var position = PathfindingShiftOrders.Tile(id);
                            return IsInsideWall(id) &&
                                Math.Abs(position.X - destination.X) + Math.Abs(position.Y - destination.Y) <= 4;
                        }
                        if (macemanOnly)
                            yield return new Until("the selected Maceman reaches the exact Keep movement target",
                                () => PathfindingShiftOrders.Tile(units[0]) == destination);
                        else
                        {
                            yield return new Until("the eligible troops arrive at the Keep",
                                () => Arrived(units[1]) && Arrived(units[3]) && (!fromInside || Arrived(units[2])));
                            Runner.Require(PathfindingShiftOrders.Tile(units[0]) == starts[0] &&
                                (fromInside || PathfindingShiftOrders.Tile(units[2]) == starts[2]),
                                "an excluded member moved on the Keep order");
                        }
                    }
                    else
                    {
                        int clickedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until("rejected Keep click remains inactive", () =>
                            Volatile.Read(ref FrameworkPlugin.Ticks) >= clickedAt + 20);
                        Runner.Require(Volatile.Read(ref accepted) == 0 &&
                            units.Select(PathfindingShiftOrders.Tile).SequenceEqual(starts),
                            "an ineligible group got a Move across the completed moat");
                    }
                    AcceptLog.Info($"PATHFINDING_KEEP_MOAT_RESULT attempt={attempt} accepted={Volatile.Read(ref accepted)} " +
                        $"units={string.Join(",", units.Select(PathfindingShiftOrders.Tile))}");
                }
            }
            finally
            {
                lock (WorldActions.Engine())
                {
                    InputSteps.ClearMapHover();
                    for (int i = 0; i < units.Length; i++) DeleteWallActor(units[i], globals[i]);
                }
            }
            yield return new Until("the completed Keep moat cohort is removed", () =>
                units.Where((id, i) => WallUnitGlobalId(id) == globals[i]).Count() == 0);
        }
    }
}
