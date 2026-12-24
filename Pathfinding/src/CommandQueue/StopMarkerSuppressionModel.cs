using System.Collections.Generic;

namespace Pathfinding
{
    // One selected member as Vanilla's tribe overlay 0x1222A0 reads it (LINEUP_MARKERS.md, 2026-12-13 audit):
    // persistent target marker at MarkerX/Y (+0x2D8/+0x2DA) while the countdown +0x78 runs, or while the route cursor
    // +0xF6 is below the length +0xF8 and the last tribe command +0x398 is neither 4, 5 nor 0x10. Hidden covers the
    // renderer's member gate (+0x29C, +0x354, owner = viewing player).
    internal readonly struct StopMarkerMember
    {
        internal StopMarkerMember(int tile, bool hidden, int markerX, int markerY, int countdown, int cursor, int length,
            int order, int routeX, int routeY, bool stopped, int stopX, int stopY)
        {
            Tile = tile; Hidden = hidden; MarkerX = markerX; MarkerY = markerY; Countdown = countdown; Cursor = cursor;
            Length = length; Order = order; RouteX = routeX; RouteY = routeY; Stopped = stopped; StopX = stopX; StopY = stopY;
        }
        internal readonly int Tile, MarkerX, MarkerY, Countdown, Cursor, Length, Order, RouteX, RouteY, StopX, StopY;
        internal readonly bool Hidden, Stopped;
    }

    // G18/B (user decision 13.12.2026, display only): Stop (0x11E960 case 0x1F) clears the route but keeps the marker
    // tile; a member that Vanilla then unstacks (0x181890 -> 0xF03C0 -> 0x196280) walks a route to a free tile while
    // 0x1222A0 still draws the marker at the previous target. Such a marker is suppressed locally. Nothing here writes
    // simulation state.
    internal static class StopMarkerSuppressionModel
    {
        internal static bool VanillaDraws(in StopMarkerMember member) =>
            !member.Hidden && (member.Countdown != 0 ||
                member.Cursor < member.Length && (uint)(member.Order - 4) > 1 && member.Order != 0x10);

        // Countdown 0 (no click feedback of a newer command), the marker is still the one recorded at Stop, and the
        // drawing route leads elsewhere (a new Move writes its own slot as route target and marker alike).
        internal static bool IsStale(in StopMarkerMember member) =>
            member.Stopped && member.Countdown == 0 && VanillaDraws(member) &&
            member.MarkerX == member.StopX && member.MarkerY == member.StopY &&
            (member.RouteX != member.MarkerX || member.RouteY != member.MarkerY);

        // Vanilla merges markers by tile (0x417A0): a tile is suppressed only if every member drawing there is stale.
        internal static void CollectSuppressedTiles(IReadOnlyList<StopMarkerMember> members, HashSet<int> output)
        {
            output.Clear();
            for (int i = 0; i < members.Count; i++)
                if (IsStale(members[i])) output.Add(members[i].Tile);
            if (output.Count == 0) return;
            for (int i = 0; i < members.Count; i++)
                if (VanillaDraws(members[i]) && !IsStale(members[i])) output.Remove(members[i].Tile);
        }
    }
}
