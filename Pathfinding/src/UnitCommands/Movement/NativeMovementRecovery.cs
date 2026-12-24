using APIShared;
using APIShared.Pathfinding;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Core.Memory;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.Interop;
using static Iced.Intel.AssemblerRegisters;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate ulong MoatWriteDelegate(IntPtr manager, byte owner, uint x, uint y, int mode, byte replace);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate void MoatDeleteDelegate(IntPtr manager, uint id);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate void MaskRebuildDelegate(IntPtr manager);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate int PreBuilderRecoveryDelegate(IntPtr manager, int id, int x, int y, int targetX, int targetY);
        internal MoatWriteDelegate originalMoatWrite;
        internal MoatDeleteDelegate originalMoatDelete;
        internal MaskRebuildDelegate originalMaskRebuild;
        internal readonly List<Delegate> connectivityDelegates = new List<Delegate>();
        private TileRefreshRegistration tileRefreshRegistration;
        internal RedBirdDetour<MoatWriteDelegate> moatWriteDetour;
        internal RedBirdDetour<MoatDeleteDelegate> moatDeleteDetour;
        internal RedBirdDetour<MaskRebuildDelegate> maskRebuildDetour;
        internal readonly HookHandle<X64InlineHook> preBuilderRecoveryHook =
            new HookHandle<X64InlineHook>();
        internal HookTransaction connectivityHookTransaction;
        internal long nativeModeEntries, preBuilderFailures, preBuilderRecovered;
        internal int noBuilderDetails;
        internal readonly Dictionary<string, long> preBuilderRejections = new Dictionary<string, long>();

        internal void InstallConnectivityAndRecovery(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            if (disposed) return;
            HookTransaction pendingTransaction = null;
            TileRefreshRegistration pendingTileRefresh = null;
            try
            {
                if (!TileRefreshBroker.TryRegister(PathfindingPlugin.PluginGuid, "movement-cache-refresh", 0,
                        ObserveSharedTileRefresh, out pendingTileRefresh, out string reason))
                    throw new InvalidOperationException("Shared tile refresh unavailable: " + reason);

                pendingTransaction = CreateOwnedHookTransaction();
                nativePortalGateStates = (byte*)(libraryBase + 0x64CCED2);
                // Function-entry detours retain the complete native ABI. The inline adapter
                // is reserved for the one validated mid-function recovery site.
                moatWriteDetour = InstallConnectivityObserver(pendingTransaction, memory, libraryBase, 0x59210,
                    "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 56 48 83 EC 20 49 63 F8 8B EA 49 63 F1 48 8B D9 81 FF 1F",
                    (MoatWriteDelegate)((manager, owner, x, y, mode, replace) => {
                        ulong result = originalMoatWrite(manager, owner, x, y, mode, replace);
                        try
                        {
                            int tile = x < MapWidth && y < MapWidth ? GameTileManagerAPI.Instance.GetTileId((int)x, (int)y) : -1;
                            InvalidateMovementSearchData(tile); if (tile >= 0) DirtyCursorTile(tile);
                        }
                        catch (Exception ex) { InvalidateConnectivity(ex); }
                        return result;
                    }));
                moatDeleteDetour = InstallConnectivityObserver(pendingTransaction, memory, libraryBase, 0x61E70,
                    "81 FA FF F9 00 00 77 53 53 48 83 EC 20 48 8B D9 48 63 CA 48 8B C1 48 03 C0 80 BC C3 3C EE F3 01 00 7E 33 4C 8D 89 E3 3E",
                    (MoatDeleteDelegate)((manager, id) => {
                        int tile = id > 0 && id <= MaximumMoatRecordId ? *(int*)((byte*)manager + MoatRecordArrayOffset + id * MoatRecordSize) : -1;
                        originalMoatDelete(manager, id);
                        try { InvalidateMovementSearchData(tile); DirtyCursorTile(tile); } catch (Exception ex) { InvalidateConnectivity(ex); }
                    }));
                maskRebuildDetour = InstallConnectivityObserver(pendingTransaction, memory, libraryBase, 0xDAA50,
                    "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 33 DB 48 8D 3D 3C 38 9D 03 89 99 34 5F 15 00 48 8B F1 0F BF 17 44 8B C3 48",
                    (MaskRebuildDelegate)(manager => {
                        if (nativeManualProbe) return;
                        originalMaskRebuild(manager);
                        // Diagonal siege-tower decks: 0xD86F0 linked them past the contact row again (DiagonalSiegeTowerDeck).
                        CorrectAllDeckEdges();
                        try { InvalidateMovementSearchData(directionsOnly: true); cursorTopologies.Clear(); } catch (Exception ex) { InvalidateConnectivity(ex); }
                    }));

                InstallManualProbeRepairGuards(pendingTransaction, libraryBase);

                const int failureRva = 0x19664B;
                ValidateExactBytes(memory, failureRva, new byte[] {
                    0x33,0xC0,0x8B,0xD6,0x48,0x89,0x05,0x8E,0x70,0xF1,0x05,0x49,0x8B,0xCF }, "pre-builder failure block through 196659");
                ValidateExactBytes(memory, 0x196585, new byte[] { 0x4D,0x8D,0x8F,0x58,0x06,0,0,0xBA,0x90,0x04,0,0 }, "native unit-buffer initialization");
                PreBuilderRecoveryDelegate callback = TryRecoverBeforeBuilder;
                connectivityDelegates.Add(callback);
                ulong address = unchecked((ulong)Marshal.GetFunctionPointerForDelegate(callback).ToInt64());
                pendingTransaction.AddInline(
                    preBuilderRecoveryHook,
                    HookTarget.FromAddress(libraryBase + failureRva),
                    (asm, original, returnAddress) =>
                        EmitRecoveryAdapter(asm, original, address, libraryBase),
                    hookSize: 14);
                InstallPlacementAdapters(pendingTransaction, memory, libraryBase);

                CommitResult commitResult = CommitPermanentHooks(pendingTransaction, "Connectivity and movement recovery");
                originalMoatWrite = moatWriteDetour.Original;
                originalMoatDelete = moatDeleteDetour.Original;
                originalMaskRebuild = maskRebuildDetour.Original;
                CompleteManualProbeRepairGuards();
                CompletePlacementAdapterInstallation();
                ValidatePublishedCommandHooks(pendingTransaction);

                if (!commitResult.IsCompleteSuccess ||
                    !moatWriteDetour.Committed || !moatDeleteDetour.Committed ||
                    !maskRebuildDetour.Committed || !preBuilderRecoveryHook.Success ||
                    !preBuilderRecoveryHook.IsInstalled || preBuilderRecoveryHook.Failure != null ||
                    preBuilderRecoveryHook.ResolvedAddress != libraryBase + failureRva ||
                    !formationSlotDetour.Committed || !assassinGroundFormationSlotDetour.Committed ||
                    !commonGroupMoveDetour.Committed ||
                    !nativeUnstackDetour.Committed || !freePlaceDetour.Committed)
                {
                    throw new InvalidOperationException(
                        $"The connectivity/recovery/placement hooks were not installed atomically: {commitResult}.");
                }

                if (!probePclRebuild.Committed || !probeBuildingsRepair.Committed || !probeConnectionsRepair.Committed)
                    throw new InvalidOperationException("Manual probe guard owner was not validated.");
                connectivityHookTransaction = pendingTransaction;
                EnemyBridgeDiagnosticBridge.PublishTopologyOwner();
                tileRefreshRegistration = pendingTileRefresh;
                pendingTileRefresh.SetEnabled(true);
            }
            catch
            {
                pendingTileRefresh?.Dispose();
                tileRefreshRegistration = null;
                if (IsPublished(pendingTransaction))
                {
                    DisableSharedPathfindingCallbacks();
                    TryLogDiagnosticFailure("published-command-initialization", new InvalidOperationException("Published hooks retained; command extensions disabled."));
                    return;
                }
                try { RollbackUnpublishedTransaction(pendingTransaction); } catch { }
                RollbackUnpublishedConnectivityHooks();
                throw;
            }
        }

        private void ObserveSharedTileRefresh(int tileY, int tileId)
        {
            if (disposed) return;
            try
            {
                InvalidateMovementSearchData(tileId);
                DirtyCursorTile(tileId);
            }
            catch (Exception ex)
            {
                InvalidateConnectivity(ex);
            }
        }

        internal static void EmitRecoveryAdapter(
            Assembler asm,
            ReadOnlySpan<Instruction> original,
            ulong address,
            ulong libraryBase)
        {
            // At 19664B RSP is 16-byte aligned. RSI/RDI/RBP/R12-R15 are live
            // nonvolatile state; the managed ABI preserves them. All volatile GPRs
            // and flags are dead on BOTH continuations, and no XMM value is live.
            // Native start stack slots must be read before any overlapping write.
            asm.sub(rsp, 0x30);
            asm.mov(rcx, r15); asm.mov(edx, esi);
            asm.mov(r8d, __dword_ptr[rsp + 0xA0]); asm.mov(r9d, __dword_ptr[rsp + 0xA8]);
            asm.mov(__dword_ptr[rsp + 0x20], r14d); asm.mov(__dword_ptr[rsp + 0x28], ebp);
            asm.mov(rax, address); asm.call(rax); asm.add(rsp, 0x30);
            asm.test(eax, eax);
            var failed = asm.CreateLabel(); asm.je(failed);
            asm.jmp(libraryBase + 0x196585);
            asm.Label(ref failed);
            foreach (var instruction in original) asm.AddInstruction(instruction);
        }

        internal void RollbackUnpublishedConnectivityHooks()
        {
            RollbackUnpublishedTransaction(connectivityHookTransaction);
            connectivityHookTransaction = null;
        }

        internal RedBirdDetour<T> InstallConnectivityObserver<T>(
            HookTransaction transaction,
            ReadOnlySpan<byte> memory,
            ulong libraryBase,
            int rva,
            string bytes,
            T callback) where T : Delegate
        {
            string[] parts = bytes.Split(' '); var expected = new byte[parts.Length];
            for (int i = 0; i < parts.Length; i++) expected[i] = Convert.ToByte(parts[i], 16);
            ValidateExactBytes(memory, rva, expected, "connectivity observer entry");
            // Known reference build: the exact bytes above suffice; another build proves uniqueness by scan.
            if (Shared.NativePatternResolver.ResolveUnique(memory, bytes, rva, Shared.DebugLogHelper.IsCurrentNativeLibraryVersion(), "connectivity observer").Rva != rva)
                throw new InvalidOperationException("Connectivity observer does not match its validated function entry.");
            RedBirdDetour<T> detour = AddDetour(
                transaction, libraryBase + unchecked((uint)rva), callback);
            connectivityDelegates.Add(callback);
            return detour;
        }

        // tile >= 0: a native tile or moat update of that tile (3x3 area); the traversal provider
        // refreshes only that area. terrain == false: no terrain changed (a nested unit move),
        // so the provider's terrain caches stay valid. directionsOnly: a native mask rebuild that
        // rewrote only the direction bytes (see InvalidateFastMoatDirections).
        internal void InvalidateMovementSearchData(int tile = -1, bool terrain = true, bool directionsOnly = false)
        {
            placementRevision++;
            InvalidateManualGroupAdmission();
            if (!terrain) { }
            else if (tile >= 0 && IsValidTileId(tile)) InvalidateFastMoatTile(tile);
            else if (directionsOnly) InvalidateFastMoatDirections();
            else InvalidateFastMoatData();
            weightedMoatRoutePlanner.SetSearchSession(null, -1, mapEpoch, CaptureCurrentGameTick());
            nativeGroundDecisions.Clear(); activeMoveCommand?.TargetedRouteDecisions.Clear();
            cacheMapEpoch = -1;
        }

        internal void InvalidateConnectivity(Exception ex)
        {
            cursorTopologies.Clear();
            TryLogDiagnosticFailure("connectivity-invalidation", ex);
        }

        internal int TryRecoverBeforeBuilder(IntPtr manager, int id, int x, int y, int targetX, int targetY)
        {
            try
            {
                preBuilderFailures++;
                UnitMoveFrame frame = GetCurrentUnitMoveFrame();
                if (frame?.Command != null)
                    frame.Command.PreBuilderFailures++;
                if (disposed || manager != (IntPtr)nativeUnitManager || frame == null ||
                    frame.BuilderReached || frame.RecoveryAttempted || frame.Args.UnitId != id) return RejectPreBuilder(frame, "context-or-duplicate");
                frame.RecoveryAttempted = true;
                PlanScope plan = GetUnitMovePlan(frame, id);
                if (plan == null || !plan.ModeObserved || plan.TargetX != targetX || plan.TargetY != targetY ||
                    !APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null) return RejectPreBuilder(frame, "identity-mode-or-target");
                GetNativeMovementStart(unit, out int actualX, out int actualY);
                if (x != actualX || y != actualY || (uint)targetX >= MapWidth || (uint)targetY >= MapWidth ||
                    movementTargetAvailability[targetY * MapWidth + targetX] == 0) return RejectPreBuilder(frame, "start-or-unavailable-target");
                int target = GameTileManagerAPI.Instance.GetTileId(targetX, targetY);
                if (!IsValidTileId(target) || HasDownstreamMovementBlockingFlags(tileFlags[target])) return RejectPreBuilder(frame, "blocked-target");
                // The addon accepts the same unit-bound native failure frame as its
                // original Fast runtime. A cursor/group diagnostic is not simulation
                // authority and must not suppress internal or resumed unit commands.
                plan.VanillaFailureProven = true;
                plan.ExactRouteEndpoints = true;
                if (!TryFindRequiredFriendlyCompletedMoatRouteForPlan(plan, out _))
                    return RejectPreBuilder(frame, "no-required-friendly-moat-route");
                WeightedMoatEncodedRoute route = plan.QualifiedRoute?.Route ??
                    plan.QualifiedTerminalRoute;
                WeightedMoatRouteSummary summary = plan.QualifiedRoute?.Summary ??
                    plan.QualifiedTerminalSummary;
                if (!route.IsValid || summary.MoatEdges <= 0 ||
                    !ValidateRecoveryEdges(plan.PlayerId, x, y, targetX, targetY, route))
                    return RejectPreBuilder(frame, "no-audited-encodable-friendly-route");
                plan.QualifiedTerminalRoute = route; plan.QualifiedTerminalSummary = summary;
                plan.FriendlyRouteQualified = true; plan.ExactRouteEndpoints = true;
                plan.RouteStartX = x; plan.RouteStartY = y;
                // Match the direct-to-builder branch: destination PCL, and no failed
                // portal's zero intermediate in the unit record. No output is published here.
                frame.FailedDestinationRegion = *(short*)((byte*)unit + (0x900 - NativeUnitSlotDataOffset));
                frame.FailedPortalRegion = *(short*)((byte*)unit + (0x8EC - NativeUnitSlotDataOffset));
                frame.RecoveryApplied = true;
                *(short*)((byte*)unit + (0x900 - NativeUnitSlotDataOffset)) =
                    unchecked((short)pathRegionGrid[target]); // native slot preserves the UInt16 region bits
                *(short*)((byte*)unit + (0x8EC - NativeUnitSlotDataOffset)) = frame.PrePortalRegion; // slot+8EC
                if (activeAttackCommand != null)
                    EnsureAttackCommandCandidates(activeAttackCommand);
                preBuilderRecovered++;
                if (frame.Command != null)
                    frame.Command.PreBuilderRecovered++;
                return 1;
            }
            catch (Exception ex) { TryLogDiagnosticFailure("pre-builder-recovery", ex); return 0; }
        }

        internal int RejectPreBuilder(UnitMoveFrame frame, string reason)
        {
            if (frame != null) frame.RecoveryRejection = reason;
            if (frame?.Command != null)
            {
                frame.Command.PreBuilderRejectionReasons.TryGetValue(reason, out int commandCount);
                frame.Command.PreBuilderRejectionReasons[reason] = commandCount + 1;
            }
            preBuilderRejections.TryGetValue(reason, out long count);
            preBuilderRejections[reason] = count + 1;
            return 0;
        }

        internal string FormatRecoveryRejections()
        {
            var text = new System.Text.StringBuilder();
            foreach (var entry in preBuilderRejections)
            {
                if (text.Length != 0) text.Append(',');
                text.Append(entry.Key).Append(':').Append(entry.Value);
            }
            return text.Length == 0 ? "none" : text.ToString();
        }

        internal bool ValidateRecoveryEdges(int player, int x, int y, int targetX, int targetY, WeightedMoatEncodedRoute route)
        {
            if (!route.IsValid || route.DirectionCount > 2000) return false;
            weightedMoatRoutePlanner.BeginReachabilityProbe();
            try
            {
                for (int i = 0; i < route.DirectionCount; i++)
                {
                    int direction = (route.Bytes[i >> 1] >> ((i & 1) * 4)) & 15;
                    if (direction >= 8) return false;
                    int nx = x + WeightedMoatRoutePlanner.DirectionX[direction], ny = y + WeightedMoatRoutePlanner.DirectionY[direction];
                    if ((uint)nx >= MapWidth || (uint)ny >= MapWidth || !weightedMoatRoutePlanner.TryGetTraversalEdge(player,
                        x, y, GameTileManagerAPI.Instance.GetTileId(x, y), nx, ny, GameTileManagerAPI.Instance.GetTileId(nx, ny),
                        direction, i == route.DirectionCount - 1, false, MoatTraversalPolicy.FriendlyOnly, out _, out _)) return false;
                    x = nx; y = ny;
                }
                return x == targetX && y == targetY;
            }
            finally { weightedMoatRoutePlanner.EndReachabilityProbe(); }
        }

        internal void RestoreFailedRecovery(UnitMoveFrame frame, long result)
        {
            if (result > 0 || !frame.RecoveryApplied || frame.Plan == null ||
                !APIShared.UnitAccess.TryGetById(frame.Plan.UnitId, out GameUnit* unit, out _) || unit == null ||
                frame.Plan.UnitGlobalId != unit->r_GlobalId || frame.Plan.PlayerId != unit->r_ControllableForPlayerId) return;
            *(short*)((byte*)unit + (0x900 - NativeUnitSlotDataOffset)) = frame.FailedDestinationRegion;
            *(short*)((byte*)unit + (0x8EC - NativeUnitSlotDataOffset)) = frame.FailedPortalRegion;
        }

        [System.Diagnostics.Conditional("SERP_DEVDIAG")]
        internal void LogUnitWithoutBuilder(UnitMoveFrame frame, long result)
        {
#if SERP_DEVDIAG
            if (result > 0 || noBuilderDetails++ >= 32) return;
            int x = frame.Args.TileX, y = frame.Args.TileY;
            int tile = (uint)x < MapWidth && (uint)y < MapWidth ? GameTileManagerAPI.Instance.GetTileId(x, y) : -1;
            LogDetailedInfo($"Pathfinding stage=friendly-moat-movement-unit-no-builder unit={frame.Args.UnitId} " +
                $"click=({frame.Command?.TargetX},{frame.Command?.TargetY}) unitTarget=({x},{y}) " +
                $"reason={frame.RecoveryRejection ?? (frame.RegionReached ? "native-after-region" : frame.NativeModeReached ? "native-after-mode" : "native-before-mode")} " +
                $"modeReached={frame.NativeModeReached} regionReached={frame.RegionReached} recoveryAttempted={frame.RecoveryAttempted} " +
                $"availability={(IsValidTileId(tile) ? movementTargetAvailability[y * MapWidth + x] : 0)} " +
                $"targetFlags={(IsValidTileId(tile) ? tileFlags[tile] : 0):X8} targetRegion={(IsValidTileId(tile) ? pathRegionGrid[tile] : 0)} result={result}.");
#endif
        }
    }
}
