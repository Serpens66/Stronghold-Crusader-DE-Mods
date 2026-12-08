using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using BepInEx;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace WallAbrissProbe
{
    internal static class WallState
    {
        private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        private const int RefundRemainderRva = 0x379CFE8;
        private const int PlayerResourceStride = 0x583C;
        private const int LastPlayer = 8; // Fixed one-based native resource slots in the audited image.
        private static IntPtr module;

        internal static void InitializeRemainder(CrusaderLibraryLoadContext context)
        {
            try
            {
                if (context.ModuleHandle == IntPtr.Zero ||
                    context.Memory.Length < RefundRemainderRva + LastPlayer * PlayerResourceStride + sizeof(short))
                    throw new InvalidOperationException("Refund remainder outside the loaded image.");
                string path = Path.Combine(Paths.GameRootPath, "Stronghold Crusader Definitive Edition_Data",
                    "Plugins", "x86_64", "CrusaderDE.dll");
                using (var stream = File.OpenRead(path))
                using (var sha = SHA256.Create())
                {
                    if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") != NativeHash)
                        throw new InvalidOperationException("Unknown native game hash.");
                }
                Interlocked.Exchange(ref module, context.ModuleHandle);
                WallAbrissProbePlugin.Emit($"WALL_ABRISS_REFUND_REMAINDER method=reference-rva rva=0x{RefundRemainderRva:X}");
            }
            catch (Exception error)
            {
                WallAbrissProbePlugin.Emit("WALL_ABRISS_REFUND_REMAINDER_UNAVAILABLE " + error.Message);
            }
        }

        internal static string ReadStock(int player)
        {
            if (player < 1 || player > LastPlayer) return "stone=- refundQuarters=-";
            int stone = GamePlayerManagerAPI.Instance.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS);
            var address = Interlocked.CompareExchange(ref module, IntPtr.Zero, IntPtr.Zero);
            short? remainder = address == IntPtr.Zero ? (short?)null :
                Marshal.ReadInt16(address, RefundRemainderRva + player * PlayerResourceStride);
            return $"stone={stone} refundQuarters={remainder?.ToString() ?? "-"}";
        }

        internal static string ReadTile(int tile)
        {
            var manager = GameTileManagerAPI.Instance;
            var logic = manager.GetLogicLayer();
            if ((uint)tile >= (uint)logic.Length) return "tileState=outside-grid";
            int flags = logic[tile];
            bool wall = ((TilePropertyFlag)flags & TilePropertyFlag.IsWall) != 0;
            byte ownerFlags = manager.GetWallOwnerLayer()[tile];
            // The low three bits are zero-based. After removal the raw field can retain its former value.
            int? owner = wall ? (ownerFlags & 7) + 1 : (int?)null;
            var xy = manager.GetTileVectorFromId(tile);
            return $"x={xy.X} y={xy.Y} flags=0x{flags:X8} wall={wall} " +
                   $"height={manager.GetHeightLayer()[tile]} defaultHeight={manager.GetDefaultHeightLayer()[tile]} " +
                   $"owner={owner?.ToString() ?? "-"} wallOwnerRaw=0x{ownerFlags:X2} unit={manager.GetChimpLayer()[tile]} " +
                   $"structure={manager.GetStructureLayer()[tile]} display=0x{manager.GetMiscDisplayLayer()[tile]:X4}";
        }
    }
}
