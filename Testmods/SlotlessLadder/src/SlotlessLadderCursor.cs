using System;
using System.Threading;
using APIShared;
using APIShared.GateRouting.Native;
using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.API.LowLevel;

namespace SlotlessLadder
{
    internal sealed unsafe class SlotlessLadderCursor
    {
        private const int GroundMoveReturn = 0x8F1C4;
        private const int WallClimbReturn = 0x8E872;
        private const int WallGroundReturn = 0x8E8EF;
        private static int sampleRequested;
        private static string sample;
        private readonly byte* module;
        private readonly SlotlessLadderRuntime runtime;

        private SlotlessLadderCursor(CrusaderLibraryLoadContext context, SlotlessLadderRuntime runtime)
        {
            module = (byte*)context.ModuleHandle;
            this.runtime = runtime;
        }

        // Register during LibraryLoaded. The broker owns the native hook and starts disabled.
        internal static bool TryRegister(CrusaderLibraryLoadContext context, SlotlessLadderRuntime runtime,
            out PclReachabilityRegistration registration, out string reason)
        {
            var cursor = new SlotlessLadderCursor(context, runtime);
            return PclReachabilityBroker.TryRegister(Plugin.Guid, "ladder-move-cursor", 0,
                PclReachabilityScope.DispatcherBoolean, cursor.Offer, out registration, out reason);
        }

        private int? Offer(in PclReachabilityResult query)
        {
            if (!IsMoveQuery(query.NativeReturnRva)) return null;
            bool record = Interlocked.Exchange(ref sampleRequested, 0) != 0;
            int? offered = OfferCore(in query, out var detail);
            if (record)
                Volatile.Write(ref sample, $"rva={query.NativeReturnRva:X} player={query.Player} " +
                    $"components={query.SecondComponent}/{query.FirstComponent} mode={query.Mode} " +
                    $"original={query.OriginalResult} current={query.CurrentResult} {detail}");
            return offered;
        }

        internal static void RequestSample()
        {
            Volatile.Write(ref sample, null);
            Volatile.Write(ref sampleRequested, 1);
        }

        internal static string ReadSample() => Volatile.Read(ref sample) ?? "no attributed ground query";

        private int? OfferCore(in PclReachabilityResult query, out string detail)
        {
            detail = "query gate";
            // The published gate cursor forwards this specific query with return RVA -1.
            if (!query.IsDispatcherBoolean ||
                query.OriginalResult != 0 || query.CurrentResult != 0 ||
                query.Manager != (IntPtr)(module + GateRoutingNativeLayout.NativePathManagerRva) ||
                query.Player <= 0 || query.Player > GamePlayerManagerAPI.MAX_PLAYERS ||
                query.Player != *(int*)(module + GateRoutingNativeLayout.ActivePlayerIdRva))
                return null;

            detail = "mouse tile gate";
            int target = *(int*)(module + GateRoutingNativeLayout.CursorMouseTileIdRva);
            int x = *(int*)(module + GateRoutingNativeLayout.CursorMouseTileXRva);
            int y = *(int*)(module + GateRoutingNativeLayout.CursorMouseTileYRva);
            if ((uint)target >= GateRoutingNativeLayout.MaximumTileIdExclusive ||
                (uint)x >= GateRoutingNativeLayout.MapGridWidth || (uint)y >= GateRoutingNativeLayout.MapGridWidth ||
                *(int*)(module + GateRoutingNativeLayout.TileRowStartRva + y * 12) + x != target ||
                *(int*)(module + GateRoutingNativeLayout.CursorMouseTileIdRva) != target)
                return null;

            detail = "selection snapshot gate";
            // The completed snapshot supplies only the ID. The native count and the live
            // 18D460 selection fields corroborate it without rerunning that search.
            var selection = GameData.Instance?.lastGameState;
            if (selection?.numSelectedChimps != 1 || selection.selectedChimps == null ||
                selection.selectedChimps.Length == 0 ||
                GamePlayerManagerAPI.Instance.GetSelectedChimpsCount(query.Player) != 1)
                return null;

            detail = "native actor gate";
            int unitId = selection.selectedChimps[0];
            if (!UnitAccess.TryGetById(unitId, out var unit, out _) || !UnitAccess.IsReallyAlive(unit) ||
                unit->r_UnitHover == 0 || unit->r_ControllableForPlayerId != query.Player)
                return null;

            // The cursor passes destination first. The route and climb use source first.
            bool allowed = runtime.TryOfferCursor(unitId, target, query.SecondComponent, query.FirstComponent);
            detail = allowed ? "private leg accepted" : "private leg rejected";
            return allowed ? 1 : (int?)null;
        }

        // The wall branches still choose their normal movement continuation and rerun its ground query.
        private static bool IsMoveQuery(int returnRva) =>
            returnRva == GroundMoveReturn || returnRva == -1 || returnRva == WallClimbReturn || returnRva == WallGroundReturn;
    }
}
