// Feature: Permit cavalry movement commands onto passable stockpile tiles.
//
// CrusaderDE.dll SHA-256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2:
// the Goodsyard JNEs at RVAs 0x8E6EC and 0x8EB50 deliberately route stockpile
// building hovers into Vanilla's ordinary-movement checks. Vanilla then classifies
// cavalry as requiring an additional wall/elevated-tile check. Because stockpile
// tiles deliberately carry IsWall, that branch rejects them before its exact flood.
// For Goodsyard targets only, make the cursor and its order-feedback path retain
// their already-computed ordinary movement result while leaving every other
// special-unit target unchanged.
// The same four mounted types have movement-class table value zero. MoveHere therefore
// applies one additional endpoint-only IsWall|IsElevated test at RVA 0x19648D.
// For an already validated Goodsyard command, redirect only that test's read to a
// private zero word; keep both the original test/branch and Vanilla's cavalry path
// builder unchanged.
// The read-only route probe 0x18E1E0 repeats the same endpoint-only test at 0x18E303
// (profile zero -> IsWall|IsElevated -> return -1). Pathfinding's per-member command
// admission and Vanilla's targeted group order (caller 0x11E960, result at 0x120608) ask
// that probe, so without a matching probe exception a mounted member was excluded as
// unreachable although 196280 would accept it (run 034, trp02). The probe exception is
// narrower than the 196280 one: besides Goodsyard it requires DCD60's physical rule R
// (0x102 with building 0, or a whitelisted building), so a probe never admits a tile the
// mounted unit cannot physically enter. Changing 0x11E960's answer for such tiles is the
// intent of the fix: cavalry may enter a permitted stockpile tile by any player order.
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Abstractions.Hooks;
using RedBird.Core.Memory;
using RedBird.X64.Assembly;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using RedBird.X64.Hooks.Context;

namespace Pathfinding
{
    internal sealed unsafe class MountedStockpileMovementPatch
    {
        internal const string CursorMountedClassificationPattern =
            "E8 ?? ?? ?? ?? 85 C0 74 66 4C 63 0D ?? ?? ?? ?? 48 8D 15 ?? ?? ?? ?? 4E 0F BF 94 4A E4 C4 09 00";
        internal const string FeedbackMountedClassificationPattern =
            "E8 ?? ?? ?? ?? 85 C0 74 6A 4C 63 0D ?? ?? ?? ?? 48 8D 15 ?? ?? ?? ?? 4E 0F BF 94 4A A4 E2 AA 03";
        internal const string MountedEndpointWallGatePattern =
            "44 39 94 24 80 00 00 00 75 11 F7 84 8A B0 71 8F 04 00 01 00 10 " +
            "0F 85 CE 02 00 00 44 8B AC 24 90 00 00 00 44 3B E3 0F 84 D6 00 00 00";

        // 0x18E206..0x18E30E of the probe 0x18E1E0, pinned whole: it fixes the registers the
        // callback reads (R15 = one-based unit ID, RBX = unit manager + ID * 0x490, RBP = X,
        // RSI = Y, R12D = movement profile, RCX = target tile, EAX = target tile flags); none
        // of them is written again before the hook. The image is hash-bound; no fallback.
        internal const string ProbeEndpointWallGatePattern =
            "4C 63 FA 4C 8D 35 F0 1D E7 FF 49 69 DF 90 04 00 00 49 63 E8 48 03 D9 49 63 F1 48 0F BF 83 E6 06 00 00 " +
            "45 8B A4 86 40 25 32 00 81 FD 1F 03 00 00 0F 87 2C 02 00 00 81 FE 1F 03 00 00 0F 87 20 02 00 00 " +
            "48 69 D6 20 03 00 00 48 03 D5 42 80 BC 32 A4 1E A1 03 00 0F 84 07 02 00 00 41 8B D7 E8 D7 85 00 00 " +
            "8B 0D 75 F4 F1 05 85 C0 41 BD 01 00 00 00 41 0F 45 CD 33 C0 89 0D 61 F4 F1 05 44 0F BF 8B 1C 07 00 00 " +
            "66 89 83 4C 0A 00 00 44 3B CD 75 13 0F BF 8B 1E 07 00 00 3B CE 75 08 41 8B C5 E9 C3 01 00 00 " +
            "48 0F BF 93 1E 07 00 00 4C 8D 05 47 1D E7 FF 48 8D 0C 52 41 8B 84 8E 2C FF 02 04 41 03 C1 48 63 C8 " +
            "48 8D 04 76 41 8B 84 80 2C FF 02 04 03 C5 45 0F BF B4 4E 90 C6 0E 05 48 63 C8 41 8B 84 88 B0 71 8F 04 " +
            "41 0F BF BC 48 90 C6 0E 05 A8 30 0F 85 6A 01 00 00 45 85 E4 75 0B A9 00 01 00 10 0F 85 5A 01 00 00";
        internal const int ProbeEndpointWallGatePatternRva = 0x18E206;
        // test r12d,r12d; jne +0B (span end); test eax,10000100h; jne 18E468 (return -1).
        // Starting at 0x18E303 is not allowed: 0x18E301's JNE targets 0x18E30E, which would then
        // lie inside a 14-byte span. With this 16-byte span that target is exactly the span end;
        // RedBird replays the displaced JNE rel8 through Iced's block encoder (Movement.Tests
        // executes the installed backend on these bytes). No other edge of 0x18E1E0 targets
        // 0x18E2FF..0x18E30D.
        internal const int ProbeEndpointWallGateHookRva = 0x18E2FE;
        internal const int ProbeEndpointWallGateHookSize = 16;
        internal static readonly byte[] ProbeEndpointWallGateHookBytes =
        {
            0x45, 0x85, 0xE4, 0x75, 0x0B, 0xA9, 0x00, 0x01, 0x00, 0x10,
            0x0F, 0x85, 0x5A, 0x01, 0x00, 0x00
        };
        private const int ProbeEndpointWallGateShortJumpRva = 0x18E301;
        private const int ProbeEndpointWallGateFailureJumpRva = 0x18E308;
        private const int ProbeEndpointWallGateFailureRva = 0x18E468;
        // DCD60's physical predicate R: (flags & 0x102) == 0x102 with building 0, else a
        // whitelisted building type (layer 0x4B6AA50, type word 0x64CCCDE + ID * 0x32C,
        // whitelist 0x2E68D0). Pinned so the probe exception reads the same tables.
        private const int RestrictedSurfacePredicateRva = 0xDCDC0;
        private static readonly byte[] RestrictedSurfacePredicateBytes =
        {
            0x25, 0x02, 0x01, 0x00, 0x00, 0x3D, 0x02, 0x01, 0x00, 0x00, 0x75, 0x0C,
            0x66, 0x41, 0x83, 0xBC, 0x4B, 0x50, 0xAA, 0xB6, 0x04, 0x00, 0x74, 0x42,
            0xF7, 0xC2, 0x00, 0x01, 0x00, 0x10, 0x74, 0x3A,
            0x49, 0x0F, 0xBF, 0x84, 0x4B, 0x50, 0xAA, 0xB6, 0x04, 0x66, 0x85, 0xC0, 0x74, 0x1B,
            0x48, 0x69, 0xC8, 0x2C, 0x03, 0x00, 0x00,
            0x4A, 0x0F, 0xBF, 0x84, 0x19, 0xDE, 0xCC, 0x4C, 0x06,
            0x41, 0x83, 0xBC, 0x83, 0xD0, 0x68, 0x2E, 0x00, 0x00
        };
        private const int BuildingLayerRva = 0x4B6AA50;
        private const int BuildingTypeBiasRva = 0x64CCCDE;
        private const int BuildingWhitelistRva = 0x2E68D0;
        private const int BuildingRecordStride = 0x32C;
        private const int MaximumBuildingId = 10000;

        private const int CursorClassificationCallRva = 0x8F209;
        private const int FeedbackClassificationCallRva = 0x195F5E;
        private const int CursorClassificationFunctionRva = 0x196B20;
        private const int FeedbackClassificationFunctionRva = 0x180B60;
        private const int ClassificationHookOffset = 5;
        private const int ClassificationHookSize = 18;
        private const int MountedEndpointWallGatePatternRva = 0x196483;
        private const int MountedEndpointWallGateHookOffset = 0xA;
        private const int MountedEndpointWallGateHookSize = 17;
        private const int MountedEndpointWallGateJumpOffset = 11;
        private const int MountedEndpointWallGateFailureRva = 0x19676C;
        private const int CursorTargetTileRva = 0x3A11E38;
        private const int FeedbackTargetTileRva = 0x3A11E28;
        private const int MovementTargetAvailabilityRva = 0x3A11EA4;
        private const int TileYLookupRva = 0x3AAE2A4;
        private const int RowLookupRva = 0x402FF2C;
        private const int TileFlagsRva = 0x48F71B0;
        private const int MapWidth = 800;
        private const int NativeTileCount = 0x4E520;
        private const int NativeUnitCount = 10000;
        private const int UnitFromManagerRelativeBaseOffset = 0x65C;
        private static readonly byte[] CursorClassificationHookBytes =
        {
            0x85, 0xC0, 0x74, 0x66, 0x4C, 0x63, 0x0D, 0x1F, 0x2C,
            0x98, 0x03, 0x48, 0x8D, 0x15, 0xA0, 0x2B, 0x98, 0x03
        };
        private static readonly byte[] FeedbackClassificationHookBytes =
        {
            0x85, 0xC0, 0x74, 0x6A, 0x4C, 0x63, 0x0D, 0xBA, 0xBE,
            0x87, 0x03, 0x48, 0x8D, 0x15, 0x8B, 0xA0, 0xE6, 0xFF
        };
        private static readonly byte[] MountedEndpointWallGateHookBytes =
        {
            0xF7, 0x84, 0x8A, 0xB0, 0x71, 0x8F, 0x04, 0x00, 0x01, 0x00, 0x10,
            0x0F, 0x85, 0xCE, 0x02, 0x00, 0x00
        };
        private static readonly byte[] PrimaryGoodsyardJumpBytes =
            { 0x0F, 0x85, 0x96, 0x08, 0x00, 0x00 };
        private static readonly byte[] AlternateGoodsyardJumpBytes =
            { 0x0F, 0x85, 0xF4, 0x01, 0x00, 0x00 };

        private readonly ManualLogSource log;
        private readonly int* cursorTargetTile;
        private readonly int* feedbackTargetTile;
        private readonly byte* movementTargetAvailability;
        private readonly short* tileYLookup;
        private readonly int* rowLookup;
        private readonly uint* tileFlags;
        private readonly ushort* buildingLayer;
        private readonly byte* buildingTypes;
        private readonly int* buildingWhitelist;
        private readonly int buildingTypeCount;
        private HookTransaction transaction;
        private readonly HookHandle<X64InlineHook> cursorClassificationHook = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> feedbackClassificationHook = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> mountedEndpointWallGateHook = new HookHandle<X64InlineHook>();
        private readonly HookHandle<X64InlineHook> probeEndpointWallGateHook = new HookHandle<X64InlineHook>();
        private IntPtr endpointZeroFlags;
        private bool classificationCallbackFailureLogged;
        private bool endpointCallbackFailureLogged;
        private bool probeCallbackFailureLogged;
        private int enabled;

        public MountedStockpileMovementPatch(
            ManualLogSource log,
            ScanRegion region,
            ReadOnlySpan<byte> memory,
            ulong libraryBase,
            bool referenceHashMatches)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            if (!referenceHashMatches)
            {
                throw new InvalidOperationException(
                    "The mounted-stockpile movement hooks require the audited CrusaderDE.dll layout.");
            }

            Shared.NativeResolution cursorResolution = Shared.NativePatternResolver.ResolveUnique(
                memory, CursorMountedClassificationPattern, CursorClassificationCallRva, referenceHashMatches,
                "mounted-stockpile cursor mounted classification", log);
            Shared.NativeResolution feedbackResolution = Shared.NativePatternResolver.ResolveUnique(
                memory, FeedbackMountedClassificationPattern, FeedbackClassificationCallRva, referenceHashMatches,
                "mounted-stockpile order-feedback mounted classification", log);
            Shared.NativeResolution endpointResolution = Shared.NativePatternResolver.ResolveUnique(
                memory, MountedEndpointWallGatePattern, MountedEndpointWallGatePatternRva, referenceHashMatches,
                "mounted-stockpile per-unit endpoint wall gate", log);

            ValidateClassificationCallAndSpan(
                memory, cursorResolution.Rva, CursorClassificationFunctionRva,
                CursorClassificationHookBytes, "cursor");
            ValidateClassificationCallAndSpan(
                memory, feedbackResolution.Rva, FeedbackClassificationFunctionRva,
                FeedbackClassificationHookBytes, "order-feedback");
            ValidateExactBytes(
                memory, endpointResolution.Rva + MountedEndpointWallGateHookOffset,
                MountedEndpointWallGateHookBytes, "mounted per-unit endpoint wall-gate hook span");
            ValidateRelativeJump(
                memory, endpointResolution.Rva + MountedEndpointWallGateHookOffset +
                    MountedEndpointWallGateJumpOffset,
                MountedEndpointWallGateFailureRva, "mounted per-unit endpoint rejection");
            ValidateExactBytes(memory, 0x8E6EC, PrimaryGoodsyardJumpBytes, "primary Goodsyard movement jump");
            ValidateExactBytes(memory, 0x8EB50, AlternateGoodsyardJumpBytes, "alternate Goodsyard movement jump");

            Shared.NativeResolution probeResolution = Shared.NativePatternResolver.ResolveUnique(
                memory, ProbeEndpointWallGatePattern, ProbeEndpointWallGatePatternRva, referenceHashMatches,
                "mounted-stockpile probe endpoint wall gate", log);
            // The register contract belongs to the pinned function body; a match elsewhere is no proof.
            if (probeResolution.Rva != ProbeEndpointWallGatePatternRva)
                throw new InvalidOperationException(
                    $"The mounted-stockpile probe endpoint gate resolved to RVA 0x{probeResolution.Rva:X}, " +
                    $"not the audited 0x{ProbeEndpointWallGatePatternRva:X}.");
            ValidateExactBytes(memory, ProbeEndpointWallGateHookRva, ProbeEndpointWallGateHookBytes,
                "mounted probe endpoint wall-gate hook span");
            ValidateShortJump(memory, ProbeEndpointWallGateShortJumpRva,
                ProbeEndpointWallGateHookRva + ProbeEndpointWallGateHookSize, "mounted probe profile branch");
            ValidateRelativeJump(memory, ProbeEndpointWallGateFailureJumpRva, ProbeEndpointWallGateFailureRva,
                "mounted probe endpoint rejection");
            ValidateExactBytes(memory, RestrictedSurfacePredicateRva, RestrictedSurfacePredicateBytes,
                "DCD60 restricted-surface predicate");
            int typeCount = 0;
            foreach (eStructs value in Enum.GetValues(typeof(eStructs)))
                typeCount = Math.Max(typeCount, (int)value + 1);
            if (typeCount <= 0 || BuildingWhitelistRva > memory.Length - typeCount * sizeof(int))
                throw new InvalidOperationException("The movement surface building whitelist is outside the validated image.");
            buildingTypeCount = typeCount;

            cursorTargetTile = (int*)(libraryBase + CursorTargetTileRva);
            feedbackTargetTile = (int*)(libraryBase + FeedbackTargetTileRva);
            movementTargetAvailability = (byte*)(libraryBase + MovementTargetAvailabilityRva);
            tileYLookup = (short*)(libraryBase + TileYLookupRva);
            rowLookup = (int*)(libraryBase + RowLookupRva);
            tileFlags = (uint*)(libraryBase + TileFlagsRva);
            buildingLayer = (ushort*)(libraryBase + BuildingLayerRva);
            buildingTypes = (byte*)(libraryBase + BuildingTypeBiasRva);
            buildingWhitelist = (int*)(libraryBase + BuildingWhitelistRva);

            try
            {
                endpointZeroFlags = Marshal.AllocHGlobal(sizeof(uint));
                *(uint*)endpointZeroFlags = 0;
                transaction = PathfindingHookInfrastructure.CreateOwnedTransaction(region);
                PathfindingHookInfrastructure.AddContextHook(transaction, cursorClassificationHook,
                    libraryBase + unchecked((ulong)(cursorResolution.Rva + ClassificationHookOffset)),
                    CorrectCursorMountedClassification,
                    registers: X64SmartCPUContextRegs.RAX,
                    hookSize: ClassificationHookSize,
                    errorMode: CallbackErrorMode.LogAndContinue,
                    placement: OverwrittenInstructionPlacement.AfterCallback);
                PathfindingHookInfrastructure.AddContextHook(transaction, feedbackClassificationHook,
                    libraryBase + unchecked((ulong)(feedbackResolution.Rva + ClassificationHookOffset)),
                    CorrectFeedbackMountedClassification,
                    registers: X64SmartCPUContextRegs.RAX,
                    hookSize: ClassificationHookSize,
                    errorMode: CallbackErrorMode.LogAndContinue,
                    placement: OverwrittenInstructionPlacement.AfterCallback);
                PathfindingHookInfrastructure.AddContextHook(transaction, mountedEndpointWallGateHook,
                    libraryBase + unchecked((ulong)(endpointResolution.Rva + MountedEndpointWallGateHookOffset)),
                    PermitMountedGoodsyardEndpoint,
                    registers: X64SmartCPUContextRegs.Volatile |
                        X64SmartCPUContextRegs.RSI | X64SmartCPUContextRegs.RDI |
                        X64SmartCPUContextRegs.RBP | X64SmartCPUContextRegs.R14,
                    hookSize: MountedEndpointWallGateHookSize,
                    errorMode: CallbackErrorMode.LogAndContinue,
                    placement: OverwrittenInstructionPlacement.AfterCallback);
                // Reads R15/RBX/RBP/RSI/R12/RCX/EAX, may write RAX (dead after the displaced JNE).
                PathfindingHookInfrastructure.AddContextHook(transaction, probeEndpointWallGateHook,
                    libraryBase + unchecked((ulong)ProbeEndpointWallGateHookRva),
                    PermitMountedGoodsyardProbeEndpoint,
                    registers: X64SmartCPUContextRegs.Volatile |
                        X64SmartCPUContextRegs.RBX | X64SmartCPUContextRegs.RBP | X64SmartCPUContextRegs.RSI |
                        X64SmartCPUContextRegs.R12 | X64SmartCPUContextRegs.R15,
                    hookSize: ProbeEndpointWallGateHookSize,
                    errorMode: CallbackErrorMode.LogAndContinue,
                    placement: OverwrittenInstructionPlacement.AfterCallback);
                CommitResult commitResult = Shared.NativePatchGuard.Commit(transaction, "Mounted stockpile movement");
                if (!commitResult.IsCompleteSuccess || !cursorClassificationHook.Success || !feedbackClassificationHook.Success ||
                    !mountedEndpointWallGateHook.Success || !probeEndpointWallGateHook.Success)
                {
                    throw new InvalidOperationException(
                        "The mounted-stockpile cursor, order-feedback, endpoint and probe hooks were not installed atomically.");
                }
                if (probeEndpointWallGateHook.Hook == null ||
                    probeEndpointWallGateHook.Hook.DisplacedByteCount != ProbeEndpointWallGateHookSize)
                {
                    throw new InvalidOperationException(
                        "The mounted-stockpile probe hook does not displace exactly the audited 16-byte span.");
                }
                SetEnabled(true);
            }
            catch
            {
                transaction?.Dispose();
                transaction = null;
                FreeEndpointZeroFlags();
                throw;
            }

            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebug(
                    log,
                    $"Pathfinding mounted-stockpile movement hooks installed; " +
                    $"cursor=0x{cursorResolution.Rva + ClassificationHookOffset:X}, " +
                    $"orderFeedback=0x{feedbackResolution.Rva + ClassificationHookOffset:X}, " +
                    $"endpoint=0x{endpointResolution.Rva + MountedEndpointWallGateHookOffset:X}, " +
                    $"probeEndpoint=0x{ProbeEndpointWallGateHookRva:X}.");
        }

        internal void SetEnabled(bool value)
        {
            Volatile.Write(ref enabled, value ? 1 : 0);
            Shared.DebugLogHelper.LogDebugLimited(log, "Pathfinding/MountedStockpileMovementPatch/SetEnabled", value
                    ? "Pathfinding mounted-stockpile movement hooks enabled logically."
                    : "Pathfinding mounted-stockpile movement hooks disabled logically.");
        }

        private void CorrectCursorMountedClassification(NativePointer<X64SmartCPUContext> context) =>
            CorrectMountedClassification(context, cursorTargetTile);

        private void CorrectFeedbackMountedClassification(NativePointer<X64SmartCPUContext> context) =>
            CorrectMountedClassification(context, feedbackTargetTile);

        private void CorrectMountedClassification(
            NativePointer<X64SmartCPUContext> context,
            int* targetTilePointer)
        {
            if (Volatile.Read(ref enabled) == 0 || unchecked((long)context.Pointer->RAX) <= 0)
                return;

            try
            {
                long vanillaClassificationResult = unchecked((long)context.Pointer->RAX);
                int targetTileId = *targetTilePointer;
                bool coordinateValid = TryResolveTileCoordinates(targetTileId, out int targetX, out int targetY);
                bool targetAvailable = coordinateValid &&
                    movementTargetAvailability[targetY * MapWidth + targetX] != 0;
                uint targetFlags = coordinateValid ? tileFlags[targetTileId] : 0;
                if (!coordinateValid || !targetAvailable ||
                    (targetFlags & MountedStockpileMovementPolicy.GoodsyardRelated) == 0)
                {
                    return;
                }

                // Selection enumeration is comparatively expensive and the cursor invokes
                // this path repeatedly, so only perform it for an eligible Goodsyard tile.
                CaptureMountedSelection(
                    out int selectedCount,
                    out int mountedCount,
                    out bool allResolved);

                if (!MountedStockpileMovementPolicy.ShouldUseNormalMovementClassification(
                        vanillaClassificationResult, coordinateValid, targetAvailable, targetFlags,
                        selectedCount, mountedCount, allResolved))
                {
                    return;
                }

                // The displaced test/je now takes the same branch used by ordinary units,
                // retaining Vanilla's already-computed region result in EBX or EDI.
                context.Pointer->RAX = 0;
            }
            catch (Exception ex)
            {
                if (!classificationCallbackFailureLogged)
                {
                    classificationCallbackFailureLogged = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/MountedStockpileMovementPatch/CorrectMountedClassification", $"Mounted-stockpile classification callback failed closed; Vanilla result is retained: {ex}");
                }
            }
        }

        private void PermitMountedGoodsyardEndpoint(NativePointer<X64SmartCPUContext> context)
        {
            // This callback runs immediately before the displaced test/jne pair and
            // only on Vanilla's movement-class-zero path.
            if (Volatile.Read(ref enabled) == 0 || endpointZeroFlags == IntPtr.Zero)
                return;

            try
            {
                int targetTileId = unchecked((int)context.Pointer->RCX);
                bool coordinateValid = TryResolveTileCoordinates(targetTileId, out int targetX, out int targetY) &&
                    targetX == unchecked((int)context.Pointer->R14) &&
                    targetY == unchecked((int)context.Pointer->RBP);
                bool targetAvailable = coordinateValid &&
                    movementTargetAvailability[targetY * MapWidth + targetX] != 0;
                uint targetFlags = coordinateValid ? tileFlags[targetTileId] : 0;
                bool vanillaWallGateRejected =
                    (targetFlags & MountedStockpileMovementPolicy.IsWallOrElevated) != 0;
                if (!coordinateValid || !targetAvailable || !vanillaWallGateRejected ||
                    (targetFlags & MountedStockpileMovementPolicy.GoodsyardRelated) == 0)
                {
                    return;
                }

                // FUN_180196280 receives a 1-based unit ID. Its RDI is not a
                // GameUnit pointer: it is managerBase + unitId * 0x490, while the
                // corresponding GameUnit starts another 0x65C bytes later.
                int unitId = unchecked((int)context.Pointer->RSI);
                GameUnit* currentUnit = null;
                bool currentUnitResolved = (uint)unitId - 1u < NativeUnitCount &&
                    GameUnitManagerAPI.Instance != null &&
                    APIShared.UnitAccess.TryGetById(unitId, out currentUnit, out _) &&
                    currentUnit != null &&
                    (ulong)currentUnit == context.Pointer->RDI + UnitFromManagerRelativeBaseOffset &&
                    APIShared.UnitAccess.IsReallyAlive(currentUnit) &&
                    IsPlayableMountedType(currentUnit->r_UnitChimp);

                if (!MountedStockpileMovementPolicy.ShouldBypassMountedEndpointWallGate(
                        vanillaWallGateRejected,
                        coordinateValid, targetAvailable, targetFlags,
                        currentUnitResolved))
                {
                    return;
                }

                // RCX and the image-base value in RDX are dead after the displaced
                // test/jne pair. Redirect that one read to our zero word so the
                // original TEST produces ZF=1 and the original JNE falls through.
                context.Pointer->RCX = 0;
                context.Pointer->RDX = unchecked(
                    (ulong)endpointZeroFlags.ToInt64() - (ulong)TileFlagsRva);
            }
            catch (Exception ex)
            {
                if (!endpointCallbackFailureLogged)
                {
                    endpointCallbackFailureLogged = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/MountedStockpileMovementPatch/PermitMountedGoodsyardEndpoint", $"Mounted-stockpile endpoint callback failed closed; Vanilla rejection is retained: {ex}");
                }
            }
        }

        private void PermitMountedGoodsyardProbeEndpoint(NativePointer<X64SmartCPUContext> context)
        {
            // Runs before the displaced `test r12d,r12d; jne; test eax,10000100h; jne` of 0x18E1E0.
            if (Volatile.Read(ref enabled) == 0)
                return;

            try
            {
                X64SmartCPUContext* registers = context.Pointer;
                uint targetFlags = unchecked((uint)registers->RAX);
                bool vanillaProbeWallGateRejects = unchecked((uint)registers->R12) == 0 &&
                    (targetFlags & MountedStockpileMovementPolicy.IsWallOrElevated) != 0;
                if (!vanillaProbeWallGateRejects || (targetFlags & MountedStockpileMovementPolicy.GoodsyardRelated) == 0)
                    return;

                int targetTileId = unchecked((int)registers->RCX);
                bool coordinateValid = TryResolveTileCoordinates(targetTileId, out int targetX, out int targetY) &&
                    targetX == unchecked((int)registers->RBP) &&
                    targetY == unchecked((int)registers->RSI) &&
                    tileFlags[targetTileId] == targetFlags;
                bool targetAvailable = coordinateValid &&
                    movementTargetAvailability[targetY * MapWidth + targetX] != 0;
                bool restrictedSurfaceAllowed = coordinateValid &&
                    UnitCommands.MovementSurfacePolicy.Allows(UnitCommands.RouteSurfaceClass.RestrictedMovement,
                        ReadRestrictedSurfaceTile(targetTileId, targetFlags));

                // R15 is the one-based unit ID, RBX = unit manager + ID * 0x490 (GameUnit at +0x65C).
                int unitId = unchecked((int)registers->R15);
                GameUnit* currentUnit = null;
                bool currentUnitResolved = (uint)unitId - 1u < NativeUnitCount &&
                    GameUnitManagerAPI.Instance != null &&
                    APIShared.UnitAccess.TryGetById(unitId, out currentUnit, out _) &&
                    currentUnit != null &&
                    (ulong)currentUnit == registers->RBX + UnitFromManagerRelativeBaseOffset &&
                    APIShared.UnitAccess.IsReallyAlive(currentUnit) &&
                    IsPlayableMountedType(currentUnit->r_UnitChimp);

                if (!MountedStockpileMovementPolicy.ShouldBypassMountedProbeEndpointWallGate(
                        vanillaProbeWallGateRejects, coordinateValid, targetAvailable, targetFlags,
                        restrictedSurfaceAllowed, currentUnitResolved))
                {
                    return;
                }

                // EAX is dead after the displaced JNE (every successor writes EAX before reading
                // it), so clearing it makes the original TEST set ZF and the JNE fall through.
                registers->RAX = 0;
            }
            catch (Exception ex)
            {
                if (!probeCallbackFailureLogged)
                {
                    probeCallbackFailureLogged = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/MountedStockpileMovementPatch/PermitMountedGoodsyardProbeEndpoint", $"Mounted-stockpile probe endpoint callback failed closed; Vanilla rejection is retained: {ex}");
                }
            }
        }

        // Same reading as UnitCommandPathRuntime.ReadMovementSurfaceTile (DCD60, FBCB9319). Only
        // the bounds needed for the dereference are imposed; an unreadable type grants nothing.
        private byte ReadRestrictedSurfaceTile(int tileId, uint flags)
        {
            int building = buildingLayer[tileId];
            bool whitelisted = false;
            if ((flags & MountedStockpileMovementPolicy.IsWallOrElevated) != 0 &&
                building != 0 && building <= MaximumBuildingId)
            {
                int type = *(short*)(buildingTypes + building * BuildingRecordStride);
                if ((uint)type < (uint)buildingTypeCount)
                    whitelisted = buildingWhitelist[type] != 0;
            }
            return UnitCommands.MovementSurfacePolicy.EncodeTile(flags, building, whitelisted);
        }

        private void FreeEndpointZeroFlags()
        {
            if (endpointZeroFlags == IntPtr.Zero)
                return;

            Marshal.FreeHGlobal(endpointZeroFlags);
            endpointZeroFlags = IntPtr.Zero;
        }

        private bool TryResolveTileCoordinates(int tileId, out int x, out int y)
        {
            x = -1;
            y = -1;
            if ((uint)tileId >= NativeTileCount)
                return false;

            y = tileYLookup[tileId];
            if ((uint)y >= MapWidth)
                return false;

            x = tileId - rowLookup[y * 3];
            return (uint)x < MapWidth;
        }

        private static void CaptureMountedSelection(
            out int selectedCount,
            out int mountedCount,
            out bool allResolved)
        {
            selectedCount = 0;
            mountedCount = 0;
            allResolved = true;
            int localPlayerId = GamePlayerManagerAPI.Instance?.GetLocalPlayerId() ?? -1;
            if (localPlayerId < 1 || localPlayerId > 8)
            {
                allResolved = false;
                return;
            }
            if (!LocalSelectionSnapshot.TryCapture(localPlayerId, out APIShared.LocalSelectionSnapshot selected))
            {
                allResolved = false;
                return;
            }
            if (selected == null || selected.Count == 0 || GameUnitManagerAPI.Instance == null)
            {
                allResolved = false;
                return;
            }

            selectedCount = selected.Count;
            for (int index = 0; index < selected.Count; index++)
            {
                int unitId = selected[index].UnitId;
                if (unitId <= 0 ||
                    !APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                    unit == null ||
                    !APIShared.UnitAccess.IsReallyAlive(unit))
                {
                    allResolved = false;
                    continue;
                }

                eChimps type = unit->r_UnitChimp;
                if (IsPlayableMountedType(type))
                    mountedCount++;
            }
        }

        private static bool IsPlayableMountedType(eChimps type)
        {
            switch (type)
            {
                case eChimps.CHIMP_TYPE_KNIGHT:
                case eChimps.CHIMP_TYPE_ARAB_HORSEMAN:
                case eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER:
                case eChimps.CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL:
                    return true;
                default:
                    return false;
            }
        }

        private static void ValidateClassificationCallAndSpan(
            ReadOnlySpan<byte> memory,
            int callRva,
            int expectedFunctionRva,
            byte[] expectedSpan,
            string stage)
        {
            ValidateExactBytes(
                memory, callRva + ClassificationHookOffset, expectedSpan,
                stage + " mounted-classification hook span");
            if (callRva < 0 || callRva > memory.Length - ClassificationHookOffset || memory[callRva] != 0xE8)
                throw new InvalidOperationException(
                    "The mounted-stockpile " + stage + " classification call is not CALL rel32.");

            int displacement = memory[callRva + 1] |
                memory[callRva + 2] << 8 |
                memory[callRva + 3] << 16 |
                memory[callRva + 4] << 24;
            int targetRva = checked(callRva + ClassificationHookOffset + displacement);
            if (targetRva != expectedFunctionRva)
            {
                throw new InvalidOperationException(
                    $"The mounted-stockpile {stage} call targets RVA 0x{targetRva:X}, " +
                    $"not the audited mounted classifier 0x{expectedFunctionRva:X}.");
            }
        }

        private static void ValidateExactBytes(
            ReadOnlySpan<byte> memory,
            int rva,
            byte[] expected,
            string label)
        {
            if (rva < 0 || rva > memory.Length - expected.Length ||
                !memory.Slice(rva, expected.Length).SequenceEqual(expected))
            {
                throw new InvalidOperationException("The native " + label + " bytes do not match the audited DLL.");
            }
        }

        private static void ValidateShortJump(
            ReadOnlySpan<byte> memory,
            int jumpRva,
            int expectedTargetRva,
            string label)
        {
            if (jumpRva < 0 || jumpRva > memory.Length - 2 || memory[jumpRva] != 0x75)
                throw new InvalidOperationException("The native " + label + " is not JNE rel8.");
            int targetRva = jumpRva + 2 + unchecked((sbyte)memory[jumpRva + 1]);
            if (targetRva != expectedTargetRva)
            {
                throw new InvalidOperationException(
                    $"The native {label} targets RVA 0x{targetRva:X}, not 0x{expectedTargetRva:X}.");
            }
        }

        private static void ValidateRelativeJump(
            ReadOnlySpan<byte> memory,
            int jumpRva,
            int expectedTargetRva,
            string label)
        {
            if (jumpRva < 0 || jumpRva > memory.Length - 6 ||
                memory[jumpRva] != 0x0F || memory[jumpRva + 1] != 0x85)
            {
                throw new InvalidOperationException("The native " + label + " is not JNE rel32.");
            }

            int displacement = memory[jumpRva + 2] |
                memory[jumpRva + 3] << 8 |
                memory[jumpRva + 4] << 16 |
                memory[jumpRva + 5] << 24;
            int targetRva = checked(jumpRva + 6 + displacement);
            if (targetRva != expectedTargetRva)
            {
                throw new InvalidOperationException(
                    $"The native {label} targets RVA 0x{targetRva:X}, not 0x{expectedTargetRva:X}.");
            }
        }
    }
}
