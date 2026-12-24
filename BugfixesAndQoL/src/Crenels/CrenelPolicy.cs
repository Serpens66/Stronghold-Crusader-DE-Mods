using System;
using System.Collections.Generic;

namespace BugfixesAndQoL.Crenels
{
    internal sealed class CrenelCell
    {
        internal int Id, X, Y, Owner;
        internal bool IsWall, IsCrenel, High, Damaged, Structure;
        internal CrenelCell Copy() => (CrenelCell)MemberwiseClone();
        // Identity of a managed tile; heights are never remembered, they follow from the map.
        internal CrenelCell Identity() => new CrenelCell { Id = Id, X = X, Y = Y, Owner = Owner };
    }

    internal interface ICrenelWorld
    {
        bool TryRead(int x, int y, out CrenelCell cell);
    }

    // All decisions depend only on the synchronized map, owner and command coordinates.
    // No Unity, native addresses, frame time, local-player state or remembered heights.
    internal static class CrenelPolicy
    {
        internal const int MaximumCells = 320800; // Audited native packed tile capacity.
        // Cardinal N, E, S, W first, then the diagonals.
        internal static readonly int[] DX = { 0, 1, 0, -1, 1, 1, -1, -1 };
        internal static readonly int[] DY = { -1, 0, 1, 0, -1, 1, 1, -1 };

        // Tiles of one wall command in Vanilla's raster order (6F230).
        internal static List<CrenelCell> Raster(ICrenelWorld world, int x, int y, int endX, int endY, int maximum)
        {
            var result = new List<CrenelCell>();
            if (maximum <= 0) return result;
            long span = Math.Max(Math.Abs((long)endX - x), Math.Abs((long)endY - y));
            if (span > 800) throw new InvalidOperationException("Raster exceeds the native map axis.");
            // Vanilla advances each nonzero coordinate difference by one, then processes
            // the endpoint again. The second endpoint visit cannot create another tile.
            for (int i = 0; i <= span && i < maximum; i++)
            {
                if (!world.TryRead(x, y, out CrenelCell cell)) throw new InvalidOperationException("Invalid raster coordinate " + x + "," + y);
                result.Add(cell.Copy());
                if (x == endX && y == endY) break;
                x += Math.Sign((long)endX - x); y += Math.Sign((long)endY - y);
            }
            return result;
        }

        // Map checkerboard: Vanilla placement 6F230/6CB20 sets high exactly for odd x+y.
        internal static bool Parity(int x, int y) => ((x ^ y) & 1) != 0;

        internal static bool Crenel(CrenelCell cell) => cell != null && cell.IsWall && cell.IsCrenel;

        // Pieces with a diagonal crenel neighbour but no axis neighbour (diagonal rows, screen-horizontal).
        // Vanilla's neighbour table has no straight diagonal (axis neighbours only for directions 0/2/4/6).
        internal static bool IsDiagonalPiece(Func<int, int, CrenelCell> read, CrenelCell cell)
        {
            if (cell.Structure) return false;
            for (int n = 0; n < 4; n++) if (Crenel(read(cell.X + DX[n], cell.Y + DY[n]))) return false;
            for (int n = 4; n < 8; n++) if (Crenel(read(cell.X + DX[n], cell.Y + DY[n]))) return true;
            return false;
        }

        // Owner groups of the checkerboard option: the editor has no player context, so every editor
        // crenel belongs to the AI (+Editor) group.
        internal static bool OwnerManaged(bool editor, bool validPlayer, bool aiPlayer, bool manageHuman, bool manageAI) =>
            editor ? manageAI : validPlayer && (aiPlayer ? manageAI : manageHuman);

        // The runtime runs when the checkerboard manages an owner group of this kind of session or when the
        // diagonal fix is on; the fix applies to every player and every mode, the map editor included.
        internal static bool ActivationAllowed(bool editor, bool modeKnown, bool manageHuman, bool manageAI, bool fixDiagonals) =>
            editor ? manageAI || fixDiagonals : (manageHuman || manageAI || fixDiagonals) && modeKnown;

        // Per-cell gate: the checkerboard manages every crenel of its owner groups; the diagonal fix
        // (FixDiagonalCrenelHeights) manages diagonal pieces of every owner. Vanilla leaves those logically
        // all high while the row looks alternating on screen, and a dragged diagonal keeps stale path edges
        // after the renderer raised it. TargetHigh alternates them along x for both rules alike.
        internal static bool Manageable(Func<int, int, CrenelCell> read, CrenelCell cell, bool ownerManaged, bool fixDiagonals) =>
            Crenel(cell) && (ownerManaged || (fixDiagonals && IsDiagonalPiece(read, cell)));

        // Layout of the runtime's shape signature (CrenelRuntime.Signature): bit 256 marks a structure tile,
        // bit (9 + d) a live crenel neighbour in direction d of DX/DY (0..3 axis, 4..7 diagonal).
        internal const int SignatureStructure = 256;
        internal const int SignatureNeighbourShift = 9;

        // Shape recorded at the last normalization was a diagonal piece (same rule as IsDiagonalPiece).
        internal static bool WasDiagonalShape(int signature) =>
            signature >= 0 && (signature & SignatureStructure) == 0 &&
            ((signature >> SignatureNeighbourShift) & 0xF) == 0 && ((signature >> (SignatureNeighbourShift + 4)) & 0xF) != 0;

        // A crenel the diagonal fix alone managed stops being a diagonal piece (e.g. an axis neighbour was
        // built) while its owner group is not managed by the checkerboard: it returns to Vanilla. Vanilla
        // keeps every former diagonal piece high (sticky renderer bit), so a low one is raised again, with a
        // path refresh, instead of leaving the renderer to raise it later without one (stale edges).
        // Requires the recorded diagonal shape, so cells of an owner group that merely stopped being managed
        // are never raised.
        internal static bool ReleaseHigh(CrenelCell cell, bool ownerManaged, int priorSignature) =>
            Crenel(cell) && !ownerManaged && !cell.Damaged && !cell.Structure && !cell.High && WasDiagonalShape(priorSignature);

        // Neighbours of a changed tile: managed ones are normalized again (their shape may have changed,
        // also when they are no crenel any more), and with the diagonal fix unmanaged crenels that are
        // diagonal pieces now are adopted (building the second piece of a diagonal, or removing an axis
        // neighbour, makes an existing piece diagonal).
        internal static void CollectNeighbours(Func<int, int, CrenelCell> read, int x, int y, Func<int, bool> isManaged,
            bool fixDiagonals, ICollection<int> renormalize, ICollection<CrenelCell> adopt)
        {
            for (int d = 0; d < 8; d++)
            {
                CrenelCell next = read(x + DX[d], y + DY[d]);
                if (next == null) continue;
                if (isManaged(next.Id)) renormalize.Add(next.Id);
                else if (fixDiagonals && Crenel(next) && IsDiagonalPiece(read, next)) adopt.Add(next);
            }
        }

        // Target height, or null when Vanilla's own height stays untouched (damaged, building). Every
        // intact crenel follows the map checkerboard, so units cross any shape diagonally from low to low.
        // Diagonal pieces alternate along x instead: map parity would make a whole diagonal equally high
        // (x+y changes by 0 or 2 per step), and an all-high diagonal cannot be crossed. The same rule serves
        // the checkerboard and the stand-alone diagonal fix, so both agree on every diagonal piece.
        internal static bool? TargetHigh(Func<int, int, CrenelCell> read, CrenelCell cell)
        {
            if (!Crenel(cell) || cell.Damaged || cell.Structure) return null;
            if (IsDiagonalPiece(read, cell)) return (cell.X & 1) != 0;
            return Parity(cell.X, cell.Y);
        }

        // Cached reads of one consistent map state (one normalization pass).
        internal static Func<int, int, CrenelCell> Reader(ICrenelWorld world)
        {
            var cache = new Dictionary<long, CrenelCell>();
            return (x, y) =>
            {
                long key = ((long)x << 32) | (uint)y;
                if (cache.TryGetValue(key, out CrenelCell cached)) return cached;
                if (!world.TryRead(x, y, out CrenelCell cell)) cell = null;
                cache[key] = cell; return cell;
            };
        }
    }
}
