using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using R3;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    // Deck tiles of a diagonally docked siege tower (DiagonalSiegeDockPolicy.DeckTiles). FBCB9319 audit:
    // - Placement: 0x15ECE0 state 8 calls 0x6D580(type 0x5E) at (dock-1, dock-1); 0x76D40 writes each
    //   footprint tile (height +0xD7E5A0, flags |= 0x10000000, building layer +0xB0BCA0 = id, +0xBA86E0,
    //   ChangedGrid +0xA20D40 = 2) and 0x725E0 refreshes each tile with 0xD90D0(pathManager, y, tile) and
    //   0x5B020(tileManager, tile). The SE OnBuildStructure Post runs after both; the deck tiles get the
    //   same writes, with height and +0xBA86E0 copied from the dock tile.
    // - Removal: every path that ends the tower building (damage 0x7EB00, splash 0x7DF60, tower
    //   dismantling 0xC43A0, bulldoze and others) reaches 0xB8310 -> 0x61FC0, which calls 0x62F60 for
    //   type 0x45 only (single call 0x6219D) and then 0x628F0 for the square. The detour on 0x62F60
    //   reads the building id before the original clears it and afterwards resets the deck tiles with the
    //   per-tile writes of 0x62F60 and 0x628F0 (flags &= 0xEFBFF0FF, building 0, height = default
    //   +0xDCCAC0, +0x1D1A730 = 0, +0xF05F40 bit 0x20, +0xBA86E0 = 0, units' +0x6C0/+0xA5A, ChangedGrid 2)
    //   and 0xD90D0. 0x61FC0's own area refresh 0xE3B90 (radius size+6) already covers the deck.
    // - Edges: 0xD86F0 links dock tiles (0x10000000) to every 8-neighbour with 0x100. A deck tile F also
    //   touches, diagonally, the tile behind its contact row (F - n, n = dock direction), e.g. the plain wall
    //   behind a crenel row; an axis dock's front row cannot reach a second row. 0xD86F0 is only called by
    //   0xD90D0 (local 3x3 refresh, owned by APIShared: TileRefreshBroker edge adjustment) and 0xDAA50 (full
    //   rebuild, Pathfinding's mask-rebuild observer); after both, the deck edge toward -n and the reverse
    //   edge are cleared in the direction bytes (0x51890D0, bit 1 << direction). Run diag-tower/010 showed
    //   the spearman entering the wall behind the crenels before this correction.
    // The deck is derived from the saved tile layers (building layer == tower id outside its square), so
    // saves, loads and multiplayer repair need no extra record; all writes run in the simulation call
    // that places or removes the tower.
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        internal const int TowerFootprintRemovalRva = 0x62F60;
        internal static readonly byte[] TowerFootprintRemovalPrologue = {
            0x48,0x89,0x5C,0x24,0x08, 0x48,0x89,0x6C,0x24,0x10, 0x48,0x89,0x74,0x24,0x18, 0x57 };
        private const int TileRefresh3x3Rva = 0xD90D0;
        private const string DeckEdgeAdjustmentId = "diagonal-siege-tower-deck-edges";
        private const int TileFlagCleanupRva = 0x5B020;
        private const int TileManagerRva = 0x405EDB0;
        private const int TileFlagsOffset = 0x898400, TileBuildingOffset = 0xB0BCA0, TileHeightOffset = 0xD7E5A0,
            TileDefaultHeightOffset = 0xDCCAC0, TileBuildingByteOffset = 0xBA86E0, TileChangedOffset = 0xA20D40,
            TileClearedByteOffset = 0x1D1A730, TileMiscDisplayOffset = 0xF05F40, TileUnitOffset = 0xBF6C00;
        private const uint DockTileFlag = 0x10000000, FootprintClearMask = 0xEFBFF0FF;
        private const int NativeBuildingRowSize = 0x32C, NativeBuildingTypeOffset = 0x12E,
            NativeBuildingBeginXOffset = 0x14A, NativeBuildingBeginYOffset = 0x14C;
        private const int NativeUnitTypeOffset = 0x6E6, NativeUnitWallXOffset = 0xA40, NativeUnitWallYOffset = 0xA42,
            NativeUnitNextOnTileOffset = 0x8FA, NativeUnitStandingBuildingOffset = 0x6C0, NativeUnitStandingByteOffset = 0xA5A;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate void TowerFootprintRemovalDelegate(IntPtr tileManager, int beginX, int beginY, int size);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void TileRefresh3x3Delegate(IntPtr pathManager, int y, int tile);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void TileFlagCleanupDelegate(IntPtr tileManager, int tile);

        private RedBirdDetour<TowerFootprintRemovalDelegate> towerFootprintRemovalDetour;
        private APIShared.Pathfinding.TileRefreshRegistration deckEdgeAdjustment;
        private APIShared.Pathfinding.TileRefreshHandler rootedDeckEdgeAdjustment;
        // Neighbour order of the tile manager's direction table: 0=N,1=NE,2=E,3=SE,4=S,5=SW,6=W,7=NW.
        private static readonly int[] DirectionDx = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] DirectionDy = { -1, -1, 0, 1, 1, 1, 0, -1 };
        private TowerFootprintRemovalDelegate rootedTowerFootprintRemoval;
        private TileRefresh3x3Delegate tileRefresh3x3;
        private TileFlagCleanupDelegate tileFlagCleanup;
        private IDisposable towerDeckPlacementSubscription;
        private bool towerDeckReady;

        // Called after the dock hook; the deck needs both the removal detour and the placement event.
        private void TryInstallDiagonalSiegeTowerDeck(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            HookTransaction transaction = null;
            try
            {
                if (!siegeTowerDockReady) throw new InvalidOperationException("dock hook unavailable");
                ValidateExactBytes(memory, TowerFootprintRemovalRva, TowerFootprintRemovalPrologue, "siege tower footprint removal entry");
                ValidateExactBytes(memory, TileRefresh3x3Rva, new byte[] { 0x48, 0x89, 0x5C, 0x24, 0x08, 0x48, 0x89, 0x6C, 0x24, 0x10 }, "tile 3x3 path refresh entry");
                ValidateExactBytes(memory, TileFlagCleanupRva, new byte[] { 0x48, 0x89, 0x5C, 0x24, 0x08, 0x57 }, "tile flag cleanup entry");
                tileRefresh3x3 = Marshal.GetDelegateForFunctionPointer<TileRefresh3x3Delegate>((IntPtr)(libraryBase + TileRefresh3x3Rva));
                tileFlagCleanup = Marshal.GetDelegateForFunctionPointer<TileFlagCleanupDelegate>((IntPtr)(libraryBase + TileFlagCleanupRva));
                rootedTowerFootprintRemoval = RemoveTowerFootprint;
                // APIShared owns 0xD90D0; its edge adjustment is the only allowed way to change refreshed edge bytes.
                if (!TryRegisterDeckEdgeAdjustment(out string adjustmentReason))
                    throw new InvalidOperationException("APIShared tile-refresh edge adjustment unavailable: " + adjustmentReason);
                transaction = CreateOwnedHookTransaction();
                towerFootprintRemovalDetour = AddDetour(transaction, libraryBase + TowerFootprintRemovalRva, rootedTowerFootprintRemoval);
                CommitResult result = CommitPermanentHooks(transaction, "Diagonal siege tower deck removal");
                ValidatePublishedCommandHooks(transaction);
                if (!result.IsCompleteSuccess || !towerFootprintRemovalDetour.Committed)
                    throw new InvalidOperationException("Tower footprint removal hook was not published.");
                towerDeckPlacementSubscription = BuildingR3EventHooks.OnBuildStructure.Observable
                    .Where(args => args.Phase == EventHookPhase.Post && args.Mappers == eMappers.MAPPER_SIEGE_TOWER_BASE)
                    .Subscribe(PlaceTowerDeck);
                towerDeckReady = true;
                deckEdgeAdjustment.SetEnabled(true);
                Shared.DebugLogHelper.LogInfo(log, $"Diagonal siege tower deck installed: removal 0x{TowerFootprintRemovalRva:X} (reference-rva), edge correction APIShared TileRefreshBroker + 0xDAA50 observer, placement OnBuildStructure Post.");
            }
            catch (Exception exception)
            {
                towerDeckReady = false;
                deckEdgeAdjustment?.Dispose();
                deckEdgeAdjustment = null;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_DIAGONAL_SIEGE_DECK_UNAVAILABLE: {exception.Message}");
            }
        }

        private byte* TileManagerBase => siegeDockModule + TileManagerRva;

        private void PlaceTowerDeck(BuildStructureEventArgs args)
        {
            if (!towerDeckReady || disposed) return;
            try
            {
                var tiles = new NativeSiegeDockTiles(siegeDockModule, siegeDockReachability, 0);
                int dockX = args.TileX + 1, dockY = args.TileY + 1;
                if (!tiles.IsInside(dockX, dockY)) return;
                int dockTile = tiles.Encode(dockX, dockY);
                byte* tm = TileManagerBase;
                int building = *(short*)(tm + TileBuildingOffset + (long)dockTile * 2);
                if (!IsLiveTowerBuilding(building, args.TileX, args.TileY)) return;
                if (!TryFindDockedTowerWall(dockTile, out int wallX, out int wallY) ||
                    !DiagonalSiegeDockPolicy.IsDiagonalDock(wallX, wallY, dockX, dockY)) return;
                byte height = tm[TileHeightOffset + dockTile];
                byte buildingByte = tm[TileBuildingByteOffset + dockTile];
                var deck = new List<int>(DiagonalSiegeDockPolicy.DeckTileCount);
                foreach (var (x, y) in DiagonalSiegeDockPolicy.DeckTiles(wallX, wallY, dockX, dockY))
                {
                    if (!tiles.IsInside(x, y)) continue;
                    int tile = tiles.Encode(x, y);
                    tm[TileHeightOffset + tile] = height;
                    *(uint*)(tm + TileFlagsOffset + (long)tile * 4) |= DockTileFlag;
                    *(short*)(tm + TileBuildingOffset + (long)tile * 2) = (short)building;
                    tm[TileBuildingByteOffset + tile] = buildingByte;
                    tm[TileChangedOffset + tile] = 2;
                    deck.Add(tile);
                }
                RefreshTowerDeck(tiles, deck, true);
                Shared.DebugLogHelper.LogDebug(log, $"SIEGE_DECK_PLACED building={building} dock=({dockX},{dockY}) wall=({wallX},{wallY}) tiles={deck.Count}");
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("diagonal-siege-tower-deck-place", exception);
            }
        }

        private void RemoveTowerFootprint(IntPtr tileManager, int beginX, int beginY, int size)
        {
            List<int> deck = null;
            NativeSiegeDockTiles tiles = null;
            // Read before the original: it clears the building layer of the square.
            try
            {
                if (towerDeckReady && !disposed)
                {
                    tiles = new NativeSiegeDockTiles(siegeDockModule, siegeDockReachability, 0);
                    deck = CollectTowerDeck(tiles, (byte*)tileManager, beginX, beginY, size);
                }
            }
            catch (Exception exception)
            {
                deck = null;
                ReportNativeDetourBarrier("diagonal-siege-tower-deck-collect", exception);
            }
            towerFootprintRemovalDetour.Original(tileManager, beginX, beginY, size);
            if (deck == null || deck.Count == 0) return;
            try
            {
                byte* tm = (byte*)tileManager;
                byte* units = siegeDockModule + NativeUnitManagerRva;
                foreach (int tile in deck)
                {
                    *(uint*)(tm + TileFlagsOffset + (long)tile * 4) &= FootprintClearMask;
                    *(short*)(tm + TileBuildingOffset + (long)tile * 2) = 0;
                    tm[TileHeightOffset + tile] = tm[TileDefaultHeightOffset + tile];
                    tm[TileClearedByteOffset + tile] = 0;
                    *(ushort*)(tm + TileMiscDisplayOffset + (long)tile * 2) &= unchecked((ushort)~0x20);
                    tm[TileBuildingByteOffset + tile] = 0;
                    // 0x628F0: every unit on the tile loses its standing-on-building state.
                    for (int unit = *(short*)(tm + TileUnitOffset + (long)tile * 2), guard = 0;
                        unit > 0 && unit < MaximumUnitCount && guard < MaximumUnitCount; guard++)
                    {
                        byte* row = units + (long)unit * NativeUnitRowSize;
                        *(int*)(row + NativeUnitStandingBuildingOffset) = 0;
                        row[NativeUnitStandingByteOffset] = 0;
                        unit = *(short*)(row + NativeUnitNextOnTileOffset);
                    }
                    tm[TileChangedOffset + tile] = 2;
                }
                RefreshTowerDeck(tiles, deck, false);
                Shared.DebugLogHelper.LogDebug(log, $"SIEGE_DECK_REMOVED begin=({beginX},{beginY}) tiles={deck.Count}");
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("diagonal-siege-tower-deck-remove", exception);
            }
        }

        // Separate method: an APIShared without the edge adjustment API fails here (MissingMethodException), not
        // in the caller, and only this feature stays inactive.
        private bool TryRegisterDeckEdgeAdjustment(out string reason)
        {
            try
            {
                rootedDeckEdgeAdjustment = CorrectDeckAfterRefresh;
                return APIShared.Pathfinding.TileRefreshBroker.TryRegisterEdgeAdjustment(PathfindingPlugin.PluginGuid,
                    DeckEdgeAdjustmentId, 0, rootedDeckEdgeAdjustment, out deckEdgeAdjustment, out reason);
            }
            catch (MissingMethodException exception)
            {
                reason = "installed APIShared is too old: " + exception.Message;
                return false;
            }
        }

        private void CorrectDeckAfterRefresh(int y, int tile)
        {
            if (!towerDeckReady || disposed) return;
            try
            {
                var tiles = new NativeSiegeDockTiles(siegeDockModule, siegeDockReachability, 0);
                if (!IsValidTileId(tile)) return;
                tiles.Decode(tile, out int x, out int ty);
                // 0xD86F0 recomputed the tile and its 8 neighbours; a deck tile or its behind tile can be among them.
                for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    CorrectDeckEdge(tiles, x + dx, ty + dy);
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("diagonal-siege-tower-deck-edges", exception);
            }
        }

        // Called after Vanilla's full direction rebuild 0xDAA50.
        internal void CorrectAllDeckEdges()
        {
            if (!towerDeckReady || disposed) return;
            try
            {
                var tiles = new NativeSiegeDockTiles(siegeDockModule, siegeDockReachability, 0);
                uint* flags = (uint*)(TileManagerBase + TileFlagsOffset);
                for (int tile = 0; tile < NativeTileCount; tile++)
                {
                    if ((flags[tile] & DockTileFlag) == 0) continue;
                    tiles.Decode(tile, out int x, out int y);
                    CorrectDeckEdge(tiles, x, y);
                }
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("diagonal-siege-tower-deck-rebuild", exception);
            }
        }

        // If (x,y) is a deck tile F, clear F's edge toward F - n and the reverse edge of F - n.
        private void CorrectDeckEdge(NativeSiegeDockTiles tiles, int x, int y)
        {
            if (!tiles.IsInside(x, y)) return;
            int tile = tiles.Encode(x, y);
            byte* tm = TileManagerBase;
            if ((*(uint*)(tm + TileFlagsOffset + (long)tile * 4) & DockTileFlag) == 0) return;
            int building = *(short*)(tm + TileBuildingOffset + (long)tile * 2);
            if (building <= 0) return;
            byte* record = siegeDockModule + NativeBuildingTypeBiasRva - NativeBuildingTypeOffset + (long)building * NativeBuildingRowSize;
            if (*(short*)(record + NativeBuildingTypeOffset) != (short)eStructs.STRUCT_SIEGE_TOWER) return;
            int beginX = *(short*)(record + NativeBuildingBeginXOffset), beginY = *(short*)(record + NativeBuildingBeginYOffset);
            if (x >= beginX && x < beginX + 3 && y >= beginY && y < beginY + 3) return;
            int centreX = beginX + 1, centreY = beginY + 1;
            if (!DiagonalSiegeDockPolicy.TryGetDeckBehind(x - centreX, y - centreY,
                    (ox, oy) => IsDeckTileOf(tiles, building, beginX, beginY, centreX + ox, centreY + oy),
                    out int behindDx, out int behindDy)) return;
            byte* masks = siegeDockModule + NativeMovementMaskRva;
            masks[tile] &= (byte)~(1 << DirectionIndex(behindDx, behindDy));
            if (tiles.IsInside(x + behindDx, y + behindDy))
                masks[tiles.Encode(x + behindDx, y + behindDy)] &= (byte)~(1 << DirectionIndex(-behindDx, -behindDy));
        }

        private bool IsDeckTileOf(NativeSiegeDockTiles tiles, int building, int beginX, int beginY, int x, int y)
        {
            if (!tiles.IsInside(x, y) || (x >= beginX && x < beginX + 3 && y >= beginY && y < beginY + 3)) return false;
            int tile = tiles.Encode(x, y);
            return (*(uint*)(TileManagerBase + TileFlagsOffset + (long)tile * 4) & DockTileFlag) != 0 &&
                *(short*)(TileManagerBase + TileBuildingOffset + (long)tile * 2) == building;
        }

        private static int DirectionIndex(int dx, int dy)
        {
            for (int i = 0; i < 8; i++)
                if (DirectionDx[i] == dx && DirectionDy[i] == dy) return i;
            throw new ArgumentException("not a neighbour direction");
        }

        // Deck = tiles around the square whose building layer still names this tower.
        private List<int> CollectTowerDeck(NativeSiegeDockTiles tiles, byte* tm, int beginX, int beginY, int size)
        {
            if (!tiles.IsInside(beginX, beginY)) return null;
            int building = *(short*)(tm + TileBuildingOffset + (long)tiles.Encode(beginX, beginY) * 2);
            if (!IsLiveTowerBuilding(building, beginX, beginY)) return null;
            List<int> deck = null;
            for (int y = beginY - 3; y < beginY + size + 3; y++)
            for (int x = beginX - 3; x < beginX + size + 3; x++)
            {
                if (x >= beginX && x < beginX + size && y >= beginY && y < beginY + size) continue;
                if (!tiles.IsInside(x, y)) continue;
                int tile = tiles.Encode(x, y);
                if (*(short*)(tm + TileBuildingOffset + (long)tile * 2) != building) continue;
                (deck ?? (deck = new List<int>(DiagonalSiegeDockPolicy.DeckTileCount))).Add(tile);
            }
            return deck;
        }

        private void RefreshTowerDeck(NativeSiegeDockTiles tiles, List<int> deck, bool placed)
        {
            IntPtr pathManager = (IntPtr)(siegeDockModule + NativePathManagerRva);
            foreach (int tile in deck)
            {
                tiles.Decode(tile, out _, out int y);
                tileRefresh3x3(pathManager, y, tile);
                if (placed) tileFlagCleanup((IntPtr)TileManagerBase, tile);
            }
        }

        private bool IsLiveTowerBuilding(int building, int beginX, int beginY)
        {
            if (building <= 0) return false;
            byte* record = siegeDockModule + NativeBuildingTypeBiasRva - NativeBuildingTypeOffset + (long)building * NativeBuildingRowSize;
            return *(short*)(record + NativeBuildingTypeOffset) == (short)eStructs.STRUCT_SIEGE_TOWER &&
                *(short*)(record + NativeBuildingBeginXOffset) == beginX &&
                *(short*)(record + NativeBuildingBeginYOffset) == beginY;
        }

        // The tower unit standing on the dock tile keeps its attacked wall tile at +0xA40/+0xA42 (0x15ECE0).
        private bool TryFindDockedTowerWall(int dockTile, out int wallX, out int wallY)
        {
            wallX = wallY = 0;
            byte* units = siegeDockModule + NativeUnitManagerRva;
            for (int unit = *(short*)(TileManagerBase + TileUnitOffset + (long)dockTile * 2), guard = 0;
                unit > 0 && unit < MaximumUnitCount && guard < MaximumUnitCount; guard++)
            {
                byte* row = units + (long)unit * NativeUnitRowSize;
                if (*(short*)(row + NativeUnitTypeOffset) == (short)eChimps.CHIMP_TYPE_SIEGE_TOWER)
                {
                    wallX = *(short*)(row + NativeUnitWallXOffset);
                    wallY = *(short*)(row + NativeUnitWallYOffset);
                    return true;
                }
                unit = *(short*)(row + NativeUnitNextOnTileOffset);
            }
            return false;
        }
    }
}
