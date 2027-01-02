using System;
using System.Runtime.InteropServices;
using APIShared.Multiplayer;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks.Transaction;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // 0x181E30(unitManager, unitId, wallTile) -> dock tile or 0 (FBCB9319). Callers: tower handler
        // 0x15ECE0, attack-wall search 0xDFCF0, cursor 0x8C5F0, tribe/AI 0x122B40 and 0x11E960
        // (direct calls 0x8E79B, 0xDFE30, 0x1207BE, 0x122E90, 0x160200, 0x1603C6; no branch into
        // 0x181E31..0x181E35). APIShared's 0x181E00/19 hook ends before the CC padding at 0x181E13.
        internal const int SiegeTowerDockRva = 0x181E30;
        internal static readonly byte[] SiegeTowerDockPrologue = {
            0x48,0x89,0x5C,0x24,0x08, 0x55, 0x56, 0x57, 0x41,0x54, 0x41,0x55, 0x41,0x56, 0x41,0x57,
            0x48,0x83,0xEC,0x40 };
        private const int TileRowGridRva = 0x3AAE2A4;
        private const int NativeUnitRowSize = 0x490;
        private const int NativeUnitPlayerOffset = 0x6EE;
        private const int NativeUnitTileOffset = 0x72C;
        private const int NativeBuildingTypeStride = 0x32C;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate int SiegeTowerDockDelegate(IntPtr unitManager, int unitId, int wallTile);

        private RedBirdDetour<SiegeTowerDockDelegate> siegeTowerDockDetour;
        private SiegeTowerDockDelegate rootedSiegeTowerDock;
        private RegionPairReachabilityDelegate siegeDockReachability;
        private byte* siegeDockModule;
        private bool siegeTowerDockReady;
        private const string DiagonalSiegeTowerAgreementId = "diagonal-siege-tower-docking";
        private static volatile bool diagonalSiegeTowerAdmitted;

        // Changes where towers dock, so every peer needs the dock hook, the deck and APIShared's edge
        // adjustment. Real multiplayer uses the negotiated result; otherwise local readiness decides.
        internal static void RegisterDiagonalSiegeTowerAgreement(Func<UnitCommandPathRuntime> resolve) =>
            SimulationAgreement.Register(PathfindingPlugin.PluginGuid, DiagonalSiegeTowerAgreementId, false,
                () => resolve()?.DiagonalSiegeTowerTechnicallyReady == true, admitted => diagonalSiegeTowerAdmitted = admitted);

        // Docking without the deck would leave a corner-only contact, and without the AI rows the AI could not use
        // diagonal walls, so every part is required.
        private bool DiagonalSiegeTowerTechnicallyReady => siegeTowerDockReady && towerDeckReady && diagonalSiegeAiRowsReady && !disposed;

        internal bool DiagonalSiegeTowerDockingEnabled =>
            DiagonalSiegeTowerTechnicallyReady && settings.EnableMod && settings.EnableDiagonalSiegeTowerDocking &&
            (!APIShared.GameModes.GameModeHelper.IsRealMultiplayer() || diagonalSiegeTowerAdmitted);

        private void TryInstallDiagonalSiegeTowerDock(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            HookTransaction transaction = null;
            try
            {
                // Global layouts and the unit/building offsets below are hash-bound (FBCB9319).
                if (!Shared.DebugLogHelper.IsCurrentNativeLibraryVersion())
                    throw new InvalidOperationException("unknown CrusaderDE.dll; diagonal docking stays Vanilla");
                ValidateExactBytes(memory, SiegeTowerDockRva, SiegeTowerDockPrologue, "siege tower dock spot entry");
                siegeDockModule = (byte*)libraryBase;
                siegeDockReachability = Marshal.GetDelegateForFunctionPointer<RegionPairReachabilityDelegate>(
                    (IntPtr)(libraryBase + RegionPairReachabilityRva));
                rootedSiegeTowerDock = ChooseSiegeTowerDock;
                transaction = CreateOwnedHookTransaction();
                siegeTowerDockDetour = AddDetour(transaction, libraryBase + SiegeTowerDockRva, rootedSiegeTowerDock);
                CommitResult result = CommitPermanentHooks(transaction, "Diagonal siege tower docking");
                ValidatePublishedCommandHooks(transaction);
                siegeTowerDockReady = result.IsCompleteSuccess && siegeTowerDockDetour.Committed;
                if (!siegeTowerDockReady) throw new InvalidOperationException("Siege tower dock hook was not published.");
                Shared.DebugLogHelper.LogInfo(log, $"Diagonal siege tower docking hook installed at 0x{SiegeTowerDockRva:X} (reference-rva).");
            }
            catch (Exception exception)
            {
                siegeTowerDockReady = false;
                RollbackUnpublishedTransaction(transaction);
                Shared.DebugLogHelper.LogError(log, $"PATHFINDING_DIAGONAL_SIEGE_DOCK_UNAVAILABLE at 0x{SiegeTowerDockRva:X}: {exception.Message}");
            }
        }

        private NativeSiegeDockTiles DockTilesFor(int player) =>
            new NativeSiegeDockTiles(siegeDockModule, siegeDockReachability, player);

        private int ChooseSiegeTowerDock(IntPtr unitManager, int unitId, int wallTile)
        {
            int native = siegeTowerDockDetour.Original(unitManager, unitId, wallTile);
            if (native != 0 || !DiagonalSiegeTowerDockingEnabled) return native;
            try
            {
                if (!IsValidTileId(wallTile) || unitId <= 0 || unitId >= MaximumUnitCount) return native;
                byte* row = (byte*)unitManager + (long)unitId * NativeUnitRowSize;
                var tiles = DockTilesFor(*(short*)(row + NativeUnitPlayerOffset));
                int unitTile = *(int*)(row + NativeUnitTileOffset);
                if (!IsValidTileId(unitTile)) return native;
                tiles.SetSource(unitTile);
                tiles.Decode(wallTile, out int wallX, out int wallY);
                tiles.Decode(unitTile, out int unitX, out int unitY);
                return DiagonalSiegeDockPolicy.TryChoose(tiles, wallX, wallY, unitX, unitY, out int dockX, out int dockY)
                    ? tiles.Encode(dockX, dockY) : native;
            }
            catch (Exception exception)
            {
                ReportNativeDetourBarrier("diagonal-siege-tower-dock", exception);
                return native;
            }
        }

        // Reads the same globals as 0x181E30 (row table 0x402FF2C stride 3, tile row 0x3AAE2A4, flags
        // 0x48F71B0, building layer 0x4B6AA50, type 0x64CCCDE + id*0x32C, active byte 0x3A11EA4,
        // region grid 0x50EC690 read as signed short like Vanilla).
        private sealed class NativeSiegeDockTiles : DiagonalSiegeDockPolicy.ITiles
        {
            private readonly byte* module;
            private readonly RegionPairReachabilityDelegate reachability;
            private readonly int player;
            private int sourceRegion;

            internal NativeSiegeDockTiles(byte* module, RegionPairReachabilityDelegate reachability, int player)
            {
                this.module = module;
                this.reachability = reachability;
                this.player = player;
            }

            internal void SetSource(int unitTile) => sourceRegion = Region(unitTile);
            // The AI target pass asks from the attacker's camp region (0x2E97D10), like 0x10DF60.
            internal void SetSourceRegion(int region) => sourceRegion = region;
            internal int Encode(int x, int y) => ((int*)(module + RowLookupRva))[y * 3] + x;
            internal void Decode(int tile, out int x, out int y)
            {
                y = ((short*)(module + TileRowGridRva))[tile];
                x = tile - ((int*)(module + RowLookupRva))[y * 3];
            }
            private int Region(int tile) => ((short*)(module + PathRegionGridRva))[tile];

            public bool IsInside(int x, int y)
            {
                if (unchecked((uint)x) >= DiagonalSiegeDockPolicy.ActiveGridWidth ||
                    unchecked((uint)y) >= DiagonalSiegeDockPolicy.ActiveGridWidth) return false;
                return IsValidTileId(Encode(x, y));
            }
            public bool IsActive(int x, int y) =>
                module[MovementTargetAvailabilityRva + (long)y * DiagonalSiegeDockPolicy.ActiveGridWidth + x] != 0;
            public uint Flags(int x, int y) => ((uint*)(module + TileFlagsRva))[Encode(x, y)];
            public int BuildingId(int x, int y) => ((short*)(module + NativeBuildingLayerRva))[Encode(x, y)];
            public int BuildingType(int buildingId) =>
                *(short*)(module + NativeBuildingTypeBiasRva + (long)buildingId * NativeBuildingTypeStride);
            public bool IsReachable(int x, int y) =>
                reachability((IntPtr)(module + NativePathManagerRva), player, sourceRegion, Region(Encode(x, y)), 0) != 0;
        }
    }
}
