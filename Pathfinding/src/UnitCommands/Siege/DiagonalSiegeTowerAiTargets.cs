using System;
using System.Runtime.InteropServices;
using APIShared.Units.AiMilitary;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // AI siege towers take their wall from the per-attacker siege table that 0x10DF60 builds (tower block
        // 0x10E9CD..0x10EC3B, consumer 0x111F20, dispatch 0x122B40 case 0x414 -> 0x181E30 at 0x122E90). The
        // builder only tries the four axis sides of a wall tile and needs all three ring neighbours of a side
        // reachable from the attacker's camp, so a tile inside a diagonal wall line (its line neighbours sit on
        // opposite ring corners) never becomes a row. After the builder (APIShared AiGlobalTaskEvents adjustment,
        // before the cost pass 0x115B10 and the free count 0x112450) this appends rows for diagonal wall tiles with
        // Vanilla's row predicates on the two diagonal sides, and only when the docking policy finds a dock for the
        // attacker's camp. The approach tile is the side's axis neighbour, so rams (same rows, order 0x413) stand
        // orthogonally next to the wall as on Vanilla rows. FBCB9319 layouts, audited 2026-12-20.
        private const int SiegeRowCounterRva = 0x2EBAA00, SiegeRowStatisticRva = 0x2EBA9FC, SiegeRowsRva = 0x2EBAA08;
        private const int SiegeAttackerStride = 0x177BC, SiegeRowSize = 16, SiegeRowCapacity = 1000;
        private const int SiegeCampRegionRva = 0x2E97D10, SiegeDistanceRva = 0x5759230, SiegeDistanceStride = 0x9CA40;
        private const int SiegePlanBitsRva = 0x53AD4B0, SiegeExclusionListRva = 0x2E93E8C, SiegeExclusionCountRva = 0x2E97D0C;
        private const int SiegeSpacingRva = 0xE7530, SiegeSpacingDepth = 4;
        private const int TileOwnerLayerRva = 0x4E79D90, TileHeightLayerRva = 0x4DDD350, TileGroundHeightLayerRva = 0x4E2B870;
        private const int SiegeTileCount = 0x4E520;
        private const uint SiegeWallFlags = 0x300, SiegeRowBlockingFlag = 2, SiegeApproachBlockingFlags = 0x10000100;
        private const byte SiegePlanSpacingBit = 0x20;
        private const int SiegeMinimumWallRise = 0x14, SiegeApproachHeightTolerance = 16;
        private const string DiagonalSiegeAiRowsId = "diagonal-siege-tower-ai-rows";
        // Ring order of the native neighbour table: 0=N,1=NE,2=E,3=SE,4=S,5=SW,6=W,7=NW.
        private static readonly int[] RingDx = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] RingDy = { -1, -1, 0, 1, 1, 1, 0, -1 };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void SiegeSpacingDelegate(IntPtr pathManager, int depth, int x, int y);

        private SiegeSpacingDelegate siegeSpacing;
        private Action<AiGlobalTaskObservation> rootedDiagonalSiegeAiRows;
        private bool diagonalSiegeAiRowsReady, diagonalSiegeAiRowsReported;

        // Called after the dock and deck hooks; no hook of its own (APIShared owns 0x10DF60).
        private void TryInstallDiagonalSiegeTowerAiTargets(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            try
            {
                if (!siegeTowerDockReady || !towerDeckReady) throw new InvalidOperationException("dock or deck unavailable");
                ValidateExactBytes(memory, SiegeSpacingRva, new byte[] { 0x40, 0x53, 0x55, 0x56, 0x57, 0x48, 0x83, 0xEC, 0x28 }, "siege row spacing entry");
                siegeSpacing = Marshal.GetDelegateForFunctionPointer<SiegeSpacingDelegate>((IntPtr)(libraryBase + SiegeSpacingRva));
                if (!TryRegisterDiagonalSiegeAiRows(out string reason))
                    throw new InvalidOperationException("APIShared siege-task adjustment unavailable: " + reason);
                diagonalSiegeAiRowsReady = true;
                Shared.DebugLogHelper.LogInfo(log, "Diagonal siege tower AI targets installed: APIShared AiGlobalTaskEvents adjustment after 0x10DF60.");
            }
            catch (Exception exception)
            {
                diagonalSiegeAiRowsReady = false;
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_DIAGONAL_SIEGE_AI_TARGETS_UNAVAILABLE: {exception.Message}");
            }
        }

        // Separate method: an APIShared without the adjustment API fails here (MissingMethodException).
        private bool TryRegisterDiagonalSiegeAiRows(out string reason)
        {
            try
            {
                rootedDiagonalSiegeAiRows = AppendDiagonalSiegeAiRows;
                return AiGlobalTaskEvents.TryRegisterAdjustment(PathfindingPlugin.PluginGuid, DiagonalSiegeAiRowsId,
                    rootedDiagonalSiegeAiRows, out reason);
            }
            catch (MissingMethodException exception)
            {
                reason = "installed APIShared is too old: " + exception.Message;
                return false;
            }
        }

        // Simulation thread, inside the AI tick of every peer. Reads synchronized layers only and appends rows in
        // tile order, so every peer writes the same rows.
        private void AppendDiagonalSiegeAiRows(AiGlobalTaskObservation observation)
        {
            if (!diagonalSiegeAiRowsReady || !DiagonalSiegeTowerDockingEnabled) return;
            int attacker = observation.OwnerPlayerId, victim = observation.TargetPlayerId;
            if (attacker < 1 || attacker > 8 || victim < 1 || victim > 8) return;
            byte* m = siegeDockModule;
            byte* table = m + SiegeRowCounterRva + (long)attacker * SiegeAttackerStride;
            int count = *(int*)table;
            if (count < 0 || count >= SiegeRowCapacity) return;
            var tiles = new NativeSiegeDockTiles(m, siegeDockReachability, attacker);
            int camp = *(int*)(m + SiegeCampRegionRva);
            if (camp == 0) return;
            tiles.SetSourceRegion(camp);
            uint* flags = (uint*)(m + TileFlagsRva);
            short* buildings = (short*)(m + NativeBuildingLayerRva);
            short* distance = (short*)(m + SiegeDistanceRva + (long)victim * SiegeDistanceStride);
            byte* owners = m + TileOwnerLayerRva, heights = m + TileHeightLayerRva, ground = m + TileGroundHeightLayerRva;
            byte* plan = m + SiegePlanBitsRva;
            int added = 0;
            for (int tile = 0; tile < SiegeTileCount && count < SiegeRowCapacity; tile++)
            {
                uint f = flags[tile];
                if ((f & SiegeWallFlags) == 0 || (f & SiegeRowBlockingFlag) != 0 || buildings[tile] != 0 || distance[tile] <= 0 ||
                    (owners[tile] & 7) + 1 != victim || heights[tile] - ground[tile] <= SiegeMinimumWallRise ||
                    (plan[tile] & SiegePlanSpacingBit) != 0) continue;
                tiles.Decode(tile, out int x, out int y);
                // A diagonal line: its two neighbours on one diagonal carry 0x100 (same test as the dock policy).
                bool lineNeSw = IsSiegeWall(tiles, x + 1, y - 1) && IsSiegeWall(tiles, x - 1, y + 1);
                bool lineNwSe = IsSiegeWall(tiles, x - 1, y - 1) && IsSiegeWall(tiles, x + 1, y + 1);
                if (!lineNeSw && !lineNwSe) continue;
                if (IsSiegeExcluded(m, tile)) continue;
                for (int side = 1; side < 8; side += 2)
                {
                    // The sides of a NE-SW line are SE (3) and NW (7); of a NW-SE line NE (1) and SW (5).
                    if (!((lineNeSw && (side == 3 || side == 7)) || (lineNwSe && (side == 1 || side == 5)))) continue;
                    if (!SideReachable(tiles, x, y, side)) continue;
                    int ax = x + RingDx[side - 1], ay = y + RingDy[side - 1];
                    if (!tiles.IsInside(ax, ay)) continue;
                    int approach = tiles.Encode(ax, ay);
                    if ((flags[approach] & SiegeApproachBlockingFlags) != 0 || buildings[approach] != 0 ||
                        Math.Abs(ground[tile] - heights[approach]) > SiegeApproachHeightTolerance) continue;
                    if (!DiagonalSiegeDockPolicy.TryChoose(tiles, x, y, ax, ay, out _, out _)) continue;
                    int* row = (int*)(m + SiegeRowsRva + (long)attacker * SiegeAttackerStride + (long)count * SiegeRowSize);
                    row[0] = tile; row[1] = approach; row[2] = 0; row[3] = 0;
                    *(int*)table = ++count;
                    (*(int*)(m + SiegeRowStatisticRva + (long)attacker * SiegeAttackerStride))++;
                    siegeSpacing((IntPtr)(m + NativePathManagerRva), SiegeSpacingDepth, x, y);
                    added++;
                    break;
                }
            }
            if (added != 0 && !diagonalSiegeAiRowsReported)
            {
                diagonalSiegeAiRowsReported = true;
                Shared.DebugLogHelper.LogInfo(log, $"Diagonal siege tower AI targets added: attacker={attacker} victim={victim} rows={added} total={count}.");
            }
        }

        private static bool IsSiegeWall(NativeSiegeDockTiles tiles, int x, int y) =>
            tiles.IsInside(x, y) && (tiles.Flags(x, y) & 0x100) != 0;

        // 0x10DD90: the tile is in the attacker's exclusion list (read-only).
        private static bool IsSiegeExcluded(byte* m, int tile)
        {
            int* list = (int*)(m + SiegeExclusionListRva);
            int length = *(int*)(m + SiegeExclusionCountRva);
            for (int i = 0; i < length; i++) if (list[i] == tile) return true;
            return false;
        }

        // Vanilla's side test for odd sides: the diagonal neighbour and both axis neighbours of the side must be
        // reachable from the camp, asked in Vanilla's order d, d+1, d-1 with an early stop.
        private static bool SideReachable(NativeSiegeDockTiles tiles, int x, int y, int side)
        {
            return RingReachable(tiles, x, y, side) && RingReachable(tiles, x, y, (side + 1) & 7) && RingReachable(tiles, x, y, (side + 7) & 7);
        }

        private static bool RingReachable(NativeSiegeDockTiles tiles, int x, int y, int d)
        {
            int nx = x + RingDx[d], ny = y + RingDy[d];
            return tiles.IsInside(nx, ny) && tiles.IsReachable(nx, ny);
        }
    }
}
