using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using APIShared.Patching;
using BepInEx.Logging;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using UnityEngine;

namespace BugfixesAndQoL.MapPings
{
    internal static class RadarCapture
    {
        private const string NativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        private const int RadarObjectRva = 0x3496220;
        private const int WidthOffset = 0x44, LookupOffset = 0x70;
        private const int LookupCapacity = 0x271000 / sizeof(int);
        private const int PackedTileCount = 320800;
        private static readonly ConditionalWeakTable<byte[], BufferStamp> stamps = new ConditionalWeakTable<byte[], BufferStamp>();
        private static IntPtr radar;
        private static ManualLogSource log;
        private static volatile bool available;
        internal static volatile bool Demand;
        private static int generation;
        private static ProjectionFrame pending, displayed;
        private static ProjectionFrame cached;
        private static (int Generation, int Width, int A, int B, int C, int D, int E) cachedKey;

        internal static void Install(ManualLogSource logger, CrusaderLibraryLoadContext context)
        {
            log = logger;
            Initialize(context);
        }

        private static void Initialize(CrusaderLibraryLoadContext context)
        {
            try
            {
                string path = Path.Combine(Application.dataPath, "Plugins/x86_64/CrusaderDE.dll");
                using (var stream = File.OpenRead(path))
                using (var hash = SHA256.Create())
                    if (!string.Equals(BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", ""), NativeHash, StringComparison.Ordinal))
                        throw new InvalidOperationException("Radar lookup has no audited native contract for this game build.");
                if (context.ModuleHandle == IntPtr.Zero) throw new InvalidOperationException("Native module handle is unavailable.");
                radar = IntPtr.Add(context.ModuleHandle, RadarObjectRva);

                MethodInfo run = AccessTools.DeclaredMethod(typeof(EngineInterface), nameof(EngineInterface.run), new[] { typeof(bool) });
                MethodInfo process = AccessTools.DeclaredMethod(typeof(GameMap), nameof(GameMap.processTestMap));
                MethodInfo apply = AccessTools.DeclaredMethod(typeof(GameMap), nameof(GameMap.ApplyRadarMap));
                if (run == null || process == null || apply == null ||
                    AccessTools.DeclaredField(typeof(GameMap), "lastRadarMap")?.FieldType != typeof(byte[]))
                    throw new MissingMemberException("Managed radar buffer contract");
                Edit(PatchProcessor.GetOriginalInstructions(run));
                var harmony = new Harmony(BugfixesAndQoLPlugin.PluginGuid + ".MapPings.Radar");
                harmony.Patch(process, postfix: new HarmonyMethod(typeof(RadarCapture), nameof(Processed))
                {
                    after = new[] { "BugfixesAndQoL_Serp.VanillaPerformance.MinimapThrottle" },
                    priority = Priority.Last
                });
                harmony.Patch(apply, prefix: new HarmonyMethod(typeof(RadarCapture), nameof(BeforeUpload)),
                    postfix: new HarmonyMethod(typeof(RadarCapture), nameof(Uploaded)));
                harmony.Patch(run, transpiler: new HarmonyMethod(typeof(RadarCapture), nameof(Transpile)));
            }
            catch (Exception error)
            {
                available = false;
                LogUnavailable(error);
            }
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> input) =>
            SafeTranspiler.Run(BugfixesAndQoLPlugin.PluginGuid, "radar-buffer", input, Edit, log, applied => available = applied);

        private static IEnumerable<CodeInstruction> Edit(IEnumerable<CodeInstruction> input)
        {
            var code = input.ToList();
            var ticks = code.Select((instruction, index) => (instruction, index))
                .Where(entry => entry.instruction.operand is MethodInfo m &&
                    m.DeclaringType == typeof(EngineInterface) && m.Name == "DLL_RunTick")
                .Select(entry => entry.index).ToArray();
            FieldInfo radarMap = AccessTools.DeclaredField(typeof(MemoryBuffers.MemBuffer), "radarMap");
            var loads = code.Select((instruction, index) => (instruction, index))
                .Where(entry => entry.instruction.LoadsField(radarMap)).Select(entry => entry.index).ToArray();
            int enter = code.FindIndex(i => i.operand is MethodInfo m && m.DeclaringType == typeof(Monitor) && m.Name == "Enter");
            int exit = code.FindIndex(i => i.operand is MethodInfo m && m.DeclaringType == typeof(Monitor) && m.Name == "Exit");
            if (ticks.Length != 1 || loads.Length != 1 || enter < 0 || loads[0] <= enter || loads[0] >= ticks[0] ||
                ticks[0] >= exit || !code[loads[0] - 1].IsLdloc())
                throw new InvalidOperationException("Radar capture requires the actual tick buffer inside the engine monitor.");
            var buffer = code[loads[0] - 1];
            code.InsertRange(ticks[0] + 1, new[] {
                new CodeInstruction(buffer.opcode, buffer.operand),
                new CodeInstruction(OpCodes.Ldfld, radarMap),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(RadarCapture), nameof(Capture)))
            });
            return code;
        }

        private static unsafe void Capture(byte[] radarMap)
        {
            if (!available || !Demand || radarMap == null) return;
            try
            {
                int currentGeneration = Volatile.Read(ref generation);
                var stamp = stamps.GetOrCreateValue(radarMap);
                stamp.Frame = null;
                int width = Marshal.ReadInt32(radar, WidthOffset);
                GameMap map = GameMap.instance;
                if (map == null || width < 8 || width > 800 || width != map.RadarMapWidth ||
                    width != map.RadarMapHeight || width * width > LookupCapacity ||
                    width * width * 4 > radarMap.Length) return;
                var lookup = (int*)Marshal.ReadIntPtr(radar, LookupOffset);
                var tiles = GameTileManagerAPI.Instance;
                if (lookup == null || tiles == null || tiles.MapColumnLookupTable == null || tiles.MapRowLookupTable == null) return;

                int left = width / 8 * 2, right = width * 3 / 8 * 2;
                int top = width / 4 & ~1, bottom = width * 3 / 4 & ~1;
                int middleX = width / 4 * 2, middleY = width / 2 | 1;
                var key = (currentGeneration, width,
                    lookup[top * width + left / 2], lookup[top * width + right / 2],
                    lookup[bottom * width + left / 2], lookup[bottom * width + right / 2],
                    lookup[middleY * width + middleX / 2]);
                if (cachedKey == key)
                {
                    stamp.Frame = cached;
                    return;
                }
                cachedKey = key;
                cached = null;
                if (!TryPoint(key.Item3, tiles, out PingPoint a) ||
                    !TryPoint(key.Item4, tiles, out PingPoint b) ||
                    !TryPoint(key.Item5, tiles, out PingPoint c) ||
                    !RadarProjection.TryFit(a, b, c, left + 1, top, right - left, bottom - top, width, width, out var projection))
                    return;
                if (!MatchesEvenRow(key.Item6, right, bottom, tiles, projection) ||
                    !TryPoint(key.Item7, tiles, out PingPoint oddRowTile) ||
                    !projection.TryAlignPixelCenters(oddRowTile, middleX, middleY, out RadarProjection aligned)) return;
                cached = stamp.Frame = new ProjectionFrame(currentGeneration, aligned);
            }
            catch (Exception error)
            {
                available = false;
                LogUnavailable(error);
            }
        }

        private static bool MatchesEvenRow(int tileId, int x, int y, GameTileManagerAPI tiles, RadarProjection projection)
        {
            if (!TryPoint(tileId, tiles, out PingPoint tile)) return false;
            PingPoint pixel = projection.Pixel(tile.X, tile.Y);
            return Math.Abs(pixel.X - (x + 1)) <= 0.01 && Math.Abs(pixel.Y - y) <= 0.01;
        }

        private static bool TryPoint(int tileId, GameTileManagerAPI tiles, out PingPoint point)
        {
            point = default;
            if (tileId <= 0 || tileId >= PackedTileCount) return false;
            var tile = tiles.GetTileVectorFromId(tileId);
            if (tile.X >= 800 || tile.Y >= 800 || tiles.GetTileId(tile.X, tile.Y) != tileId) return false;
            point = new PingPoint(tile.X, tile.Y);
            return true;
        }

        private static void Processed(byte[] radarMap, byte[] ___lastRadarMap)
        {
            if (!available || !Demand) { pending = null; return; }
            if (radarMap == null || !ReferenceEquals(radarMap, ___lastRadarMap)) return;
            pending = stamps.TryGetValue(radarMap, out BufferStamp stamp) ? stamp.Frame : null;
        }

        private static void BeforeUpload(byte[] ___lastRadarMap, out bool __state) => __state = ___lastRadarMap != null;

        private static void Uploaded(bool __state)
        {
            if (!__state) return;
            displayed = pending;
            pending = null;
        }

        internal static bool TryGet(out RadarProjection projection)
        {
            ProjectionFrame frame = displayed;
            projection = frame == null ? default : frame.Projection;
            return available && frame != null && frame.Generation == Volatile.Read(ref generation);
        }

        internal static void Reset()
        {
            Demand = false;
            Interlocked.Increment(ref generation);
            displayed = pending = null;
        }

        private static void LogUnavailable(Exception error)
        {
            log.LogError($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] PING_RADAR_UNAVAILABLE {error}");
        }

        private sealed class BufferStamp { internal volatile ProjectionFrame Frame; }

        private sealed class ProjectionFrame
        {
            internal readonly int Generation;
            internal readonly RadarProjection Projection;
            internal ProjectionFrame(int generation, RadarProjection projection) { Generation = generation; Projection = projection; }
        }
    }
}
