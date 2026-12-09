using System;
using System.Collections.Generic;
using System.Linq;
using APIShared.Automation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace DrawbridgeEditorProbe
{
    internal sealed partial class EditorProbe
    {
        private static readonly (int X, int Y)[] BrushCenters =
        {
            (378, 279), (381, 281), (376, 282), (376, 284), (381, 284), (384, 284), (387, 284), (390, 284), (393, 284), (394, 284), (372, 286), (375, 286), (397, 286), (371, 288), (397, 289), (372, 291), (375, 291), (376, 292), (381, 292), (384, 292), (387, 292), (390, 292), (393, 292), (395, 292), (376, 295), (381, 295), (378, 297)
        };

        private (TilePropertyFlag Flags, PathEdgeMask Edges, int Region, bool MoatWork)[] mapPainted;
        private const int MinX = 368, MaxX = 399, MinY = 276, MaxY = 300;
        private const int Width = MaxX - MinX + 1;
        private static readonly (int X, int Y)[] Landings = { (391, 288), (374, 288), (379, 283), (379, 293) };

        private IEnumerable<AutomationWait> PaintMap(AutomationRun run)
        {
            var mission = run.CurrentMission;
            var unchanged = InEditor(CaptureMap);
            Require(unchanged.All(tile => tile.Flags == TilePropertyFlag.IsLand && !tile.MoatWork),
                "The map rectangle and its immediate surroundings must remain bare land.");
            int mapper = (int)eMappers.MAPPER_DUGMOAT;
            MainViewModel.Instance.MEMode = 1;
            int player = EditorDirector.instance.ActivePlayerID;
            Require(EngineInterface.StartMapperItem(mapper) == mapper, "The editor did not select the completed-moat brush.");
            try
            {
                foreach (var center in BrushCenters)
                    EngineInterface.PlaceMapperItem(mapper, center.X, center.Y, BrushSize, player,
                        inGameNotEditor: false, constructingOnly: false, mouseState: EditorPaint);
            }
            finally
            {
                EngineInterface.StartMapperItem((int)eMappers.MAPPER_NULL);
            }

            yield return run.WaitForTicks(mission, 35);
            mapPainted = InEditor(CaptureMap);
            CheckRing(mapPainted, "PAINTED");
        }

        private IEnumerable<AutomationWait> VerifyMap(AutomationRun run)
        {
            yield return run.WaitForTicks(run.CurrentMission, 25);
            var restored = InEditor(CaptureMap);
            CheckRing(restored, "RELOADED");
            Require(restored.Select(t => (t.Flags, t.Edges, t.MoatWork))
                .SequenceEqual(mapPainted.Select(t => (t.Flags, t.Edges, t.MoatWork))),
                "The saved map changed terrain flags, edges or moat tasks on reload.");
            int exteriorRegion = restored[Index(MinX, MinY)].Region;
            int interiorRegion = restored[Index(Landings[0].X, Landings[0].Y)].Region;
            Require(exteriorRegion > 0 && interiorRegion > 0 && exteriorRegion != interiorRegion,
                $"Expected distinct native terrain regions: interior={interiorRegion} exterior={exteriorRegion}.");
            Require(HasEdges(restored, (379, 286), (379, 285), PathEdgeMask.North, PathEdgeMask.South) &&
                HasEdges(restored, (379, 290), (379, 291), PathEdgeMask.South, PathEdgeMask.North) &&
                HasEdges(restored, (377, 288), (376, 288), PathEdgeMask.West, PathEdgeMask.East),
                "A prepared landing lost its reciprocal edge before gate and bridge placement.");
            Report($"MAP_TERRAIN_OK outside={exteriorRegion} landings={string.Join(",", Landings.Select(p => restored[Index(p.X, p.Y)].Region))} candidateLandEdges=3");
        }

        private static bool HasEdges((TilePropertyFlag Flags, PathEdgeMask Edges, int Region, bool MoatWork)[] map,
            (int X, int Y) from, (int X, int Y) to, PathEdgeMask outEdge, PathEdgeMask backEdge) =>
            (map[Index(from.X, from.Y)].Edges & outEdge) != 0 && (map[Index(to.X, to.Y)].Edges & backEdge) != 0;

        private static int Index(int x, int y) => (y - MinY) * Width + x - MinX;

        private void CheckRing((TilePropertyFlag Flags, PathEdgeMask Edges, int Region, bool MoatWork)[] map, string phase)
        {
            var expected = new HashSet<int>();
            foreach (var center in BrushCenters)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                expected.Add(Index(center.X + dx, center.Y + dy));
            var mismatches = new List<string>();
            for (int i = 0; i < map.Length; i++)
            {
                var cell = map[i];
                bool shouldBlock = expected.Contains(i);
                if (shouldBlock
                    ? (cell.Flags & TilePropertyFlag.IsMoat) == 0 || cell.Edges != PathEdgeMask.None || !cell.MoatWork
                    : cell.Flags != TilePropertyFlag.IsLand || cell.MoatWork)
                    mismatches.Add($"({MinX + i % Width},{MinY + i / Width})/{cell.Flags}/{cell.Edges}/{cell.MoatWork}");
            }
            Report($"RING {phase} brushes={BrushCenters.Length} expected={expected.Count} mismatches={mismatches.Count} first={string.Join(",", mismatches.Take(12))}");
            Require(mismatches.Count == 0, "Sperrring differs from the verified brush footprint.");
        }

        private static (TilePropertyFlag Flags, PathEdgeMask Edges, int Region, bool MoatWork)[] CaptureMap()
        {
            var tiles = GameTileManagerAPI.Instance;
            var path = GamePathingManagerAPI.Instance;
            var capture = new (TilePropertyFlag, PathEdgeMask, int, bool)[Width * (MaxY - MinY + 1)];
            for (int y = MinY; y <= MaxY; y++)
            for (int x = MinX; x <= MaxX; x++)
            {
                Require(tiles.IsTileInsideMapBounds(x, y), "Map coordinate outside the layer.");
                int id = tiles.GetTileId(x, y);
                capture[Index(x, y)] = (tiles.GetTilePropertyFlag(id), path.GetPathEdgeMask(x, y),
                    path.GetPathComponentIdByTileId(id),
                    tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) && !work.IsNull);
            }
            return capture;
        }
    }
}
