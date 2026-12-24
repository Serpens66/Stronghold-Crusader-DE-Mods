using APIShared.GameModes;
using APIShared.Multiplayer;
using BepInEx.Logging;
using Pathfinding.UnitCommands;
using R3;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace Pathfinding
{
    internal sealed unsafe class ExtendedShiftCommandQueueRuntime
    {
        // Old peers retain pending commands after repair, so they cannot share this agreement.
        // Peers must agree on which existing members keep their queues after a move or attack.
        internal const string AdmissionId = "shift-command-queue-v5";
        private static volatile bool MultiplayerQueueAdmitted;
        private static readonly object VetoedSynchronizedTarget = new object();
        private static readonly object ConsumedQueuedTarget = new object();
        internal static void ApplyMultiplayerAdmission(bool admitted) => MultiplayerQueueAdmitted = admitted;

        private bool simulationTickRegistered;
        private bool commandBoundaryFailed;
        private ConditionalWeakTable<TribeIssueOrderWithTargetEventArgs, object> previouslyVetoedTargets =
            new ConditionalWeakTable<TribeIssueOrderWithTargetEventArgs, object>();
        private readonly ConditionalWeakTable<TribeIssueOrderWithTargetEventArgs, WallQueueCandidates> wallQueueCandidates =
            new ConditionalWeakTable<TribeIssueOrderWithTargetEventArgs, WallQueueCandidates>();
        private sealed class WallQueueCandidates
        {
            internal readonly int Tribe, Tile;
            internal readonly TribeAICommand Command;
            internal readonly HashSet<QueueUnitIdentity> Members = new HashSet<QueueUnitIdentity>();

            internal WallQueueCandidates(TribeIssueOrderWithTargetEventArgs args)
            { Tribe = args.TribeId; Tile = args.TargetValue1; Command = args.AICommand; }
        }
        private QueueCommand dispatchingAttack;
        private int dispatchingAttackTribe;
        private bool dispatchingAttackExcluded;
        private enum QueuedDispatchResult { UnconfirmedOrAccepted, Refused, Excluded }
        private const int ReferenceTribeOverlayRenderRva = 0x1222A0;
        private const int ReferenceDrawSubmissionRva = 0x417A0;
        private const int GameTribeSize = 0x688;
        private const int MaximumNativeMovementWaypoints = 10;
        private const string NativeMoveChoreSource = "vanilla-chore-17";
        private const ushort SettledMovementSubstep = 8;
        // Native movement code addresses these as manager + tribeId * 0x688 +
        // 0x5DC/0x5DE. A public GameTribe* starts 0x2A bytes later.
        private const int MovementWaypointIndexOffset = QueueNativeContract.GameTribeWaypointIndexOffset;
        private const int MovementWaypointCountOffset = QueueNativeContract.GameTribeWaypointCountOffset;
        private const int MovementModeOffset = QueueNativeContract.GameTribeMovementModeOffset;
        private const int MaximumPendingCommands = 128;
        private const int ExpectedMoveChoreLifetimeTicks = 30;

        private const string MoveChoreHandlerPattern =
            "40 53 48 83 EC 30 8B 05 00 85 5E 08 C7 05 FE 84 5E 08 08 00 00 00 83 F8 01 " +
            "0F 85 A4 00 00 00 33 DB 44 8D 40 01 44 8B C8 89 5C 24 20 48 8D 15 19 08 6B 08 " +
            "48 8D 0D 06 38 56 08 E8 D1 EA 00 00";

        private const string TargetOrderChoreHandlerPattern =
            "40 53 48 83 EC 30 8B 05 F0 63 5E 08 C7 05 EE 63 5E 08 0F 00 00 00 83 F8 01 " +
            "0F 85 A3 00 00 00 33 DB 44 8D 40 01 44 8B C8 89 5C 24 20 48 8D 15 09 E7 6A 08 " +
            "48 8D 0D F6 16 56 08 E8 C1 C9 00 00";

        private const string TribeOverlayRenderPattern =
            "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 41 54 41 55 41 56 41 57 " +
            "48 83 EC 40 4C 63 E2 4C 8D 2D FA FA 8E 03 4D 69 F4 88 06 00 00 4C 8B F9";

        private const string DrawSubmissionPattern =
            "48 89 5C 24 08 48 89 74 24 10 48 89 7C 24 18 48 63 5C 24 30 41 8B F1 48 63 B9 " +
            "48 22 62 00 44 8B DA 4C 8B D1 85 DB 0F 88 AC 00 00 00 81 FF FA 00";

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ChoreHandlerDelegate();

        private readonly ManualLogSource log;
        private readonly PathfindingViewModel settings;
        private readonly LargeMoveTargetMarkerRuntime largeMoveTargets;
        private readonly ExtendedShiftOverlayRenderer overlayRenderer;
        // A cohort is the smallest set of units that currently shares mutable queue progress.
        // Unit identities remain authoritative; BoundTribeId is only the current dispatch vessel.
        private readonly Dictionary<long, TribeQueueState> cohorts = new Dictionary<long, TribeQueueState>();
        private readonly Dictionary<QueueUnitIdentity, long> unitToCohort =
            new Dictionary<QueueUnitIdentity, long>();
        private readonly Dictionary<int, ObservedAttack> observedAttacks = new Dictionary<int, ObservedAttack>();
        private readonly Dictionary<int, PendingTribeSource> pendingTribeSourcesByTargetId =
            new Dictionary<int, PendingTribeSource>();
        private readonly HashSet<int> loggedUnsupportedCommands = new HashSet<int>();
        private readonly HashSet<long> loggedPredecessorRedispatchFailures = new HashSet<long>();
        private readonly HashSet<long> loggedIsolationFailures = new HashSet<long>();
        private readonly HashSet<string> loggedUnexpectedFailures =
            new HashSet<string>(StringComparer.Ordinal);
        private readonly object unexpectedFailureLogRoot = new object();
        private readonly List<IDisposable> subscriptions = new List<IDisposable>();
        private readonly Stack<QueueWorkBuffers> workBufferPool = new Stack<QueueWorkBuffers>();
        private readonly List<TribeQueueState> overlayCohortBuffer = new List<TribeQueueState>();
        private readonly List<RuntimeExpectedMove> expectedMoveChores = new List<RuntimeExpectedMove>();
        private readonly List<RuntimeExpectedMove> expectedMoveEvents = new List<RuntimeExpectedMove>();
        private HookTransaction nativeTransaction;
        private HookTransaction multiplayerTransaction;
        private HookTransaction drawFilterTransaction;
        private UnitCommandPathRuntime.FastAppendDelegate originalSharedAppend;
        private UnitCommandPathRuntime.FastChoreDelegate originalSharedTarget;
        private readonly DetourHandle<ChoreHandlerDelegate> moveChoreHandlerHook =
            new DetourHandle<ChoreHandlerDelegate>();

        private IntPtr tribeManagerPointer;
        private IntPtr choreModePointer;
        private IntPtr choreTribeIdPointer;
        private IntPtr choreCommandOrTileXPointer;
        private IntPtr choreTileYPointer;
        private IntPtr choreMoveTypePointer;
        private IntPtr chorePatrolModePointer;
        private bool installed;
        private Func<bool> queueCommandHooksIntact;
        private Func<bool> moveChoreHooksIntact;
        private bool multiplayerMarkerFailureLogged;
        private bool? lastRealMultiplayerMode;
        private bool internalDispatch;
        private bool runtimeTickLogged;
        private bool? lastFeatureEnabled;
        private int currentTick;
        private long nextCohortId = 1;

        public ExtendedShiftCommandQueueRuntime(
            ManualLogSource log,
            PathfindingViewModel settings,
            UnitCommandPathRuntime formationRuntime)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            largeMoveTargets = new LargeMoveTargetMarkerRuntime(log, settings);
            overlayRenderer = new ExtendedShiftOverlayRenderer(log, largeMoveTargets)
            {
                // Display only, independent of the queue setting: every Pathfinding user sees Stop markers filtered.
                StopMarkers = new StopMarkerSuppression(() => settings.EnableMod)
            };

        }

        private bool FeatureEnabled =>
            settings.EnableMod && settings.EnableExtendedShiftCommandQueue && TribeCommandDispatchBoundary.IsAvailable;

        internal bool IsMultiplayerReady => installed && TribeCommandDispatchBoundary.QueueHooksApplied &&
            queueCommandHooksIntact?.Invoke() == true && moveChoreHooksIntact?.Invoke() == true;

        public void Install(
            CrusaderLibraryLoadContext context,
            bool referenceHashMatches)
        {
            UnitCommandPathRuntime sharedCommands = UnitCommandPathAPI.Runtime;
            if (sharedCommands == null)
            {
                Shared.DebugLogHelper.LogHookInstallFailure(log, "Extended Shift command queue", "shared command runtime", "The shared command runtime is unavailable.");
                return;
            }

            if (installed)
                return;
            if (!TribeCommandDispatchBoundary.IsAvailable)
                throw new InvalidOperationException("The final accepted command boundary is unavailable; Shift queue remains inactive.");
            if (context == null)
                throw new ArgumentNullException(nameof(context));
            if (!referenceHashMatches)
            {
                throw new InvalidOperationException(
                    "The Extended Shift command queue requires the validated fixed native layout.");
            }

            IntPtr libraryHandle = context.ModuleHandle;
            ReadOnlySpan<byte> memory = context.Memory;
            ulong libraryBase = unchecked((ulong)libraryHandle.ToInt64());

            int actualTribeSize = Marshal.SizeOf(typeof(GameTribe));
            if (actualTribeSize != GameTribeSize)
            {
                throw new InvalidOperationException(
                    $"GameTribe layout mismatch: expected=0x{GameTribeSize:X}, actual=0x{actualTribeSize:X}.");
            }
            int actualUnitSize = Marshal.SizeOf(typeof(GameUnit));
            int actualUnitGlobalIdOffset = Marshal.OffsetOf(
                typeof(GameUnit), nameof(GameUnit.r_GlobalId)).ToInt32();
            int actualBuildingSize = Marshal.SizeOf(typeof(GameBuilding));
            int actualBuildingGlobalIdOffset = Marshal.OffsetOf(
                typeof(GameBuilding), nameof(GameBuilding.r_GlobalId)).ToInt32();
            overlayRenderer.TargetMarkerProjectionAvailable = actualUnitSize == QueueNativeContract.GameUnitSize &&
                actualUnitGlobalIdOffset == QueueNativeContract.GameUnitGlobalIdOffset &&
                actualBuildingSize == QueueNativeContract.GameBuildingSize &&
                actualBuildingGlobalIdOffset == QueueNativeContract.GameBuildingGlobalIdOffset;
            if (!overlayRenderer.TargetMarkerProjectionAvailable)
            {
                Shared.DebugLogHelper.LogWarningLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/Install.visual-target-marker-fallback", $"VISUAL_TARGET_MARKER_FALLBACK: layout mismatch; " +
                    $"unit=0x{actualUnitSize:X}/0x{actualUnitGlobalIdOffset:X}, " +
                    $"building=0x{actualBuildingSize:X}/0x{actualBuildingGlobalIdOffset:X}. " +
                    "Command queues and destination flags remain enabled; attack icons are unavailable.");
            }
            int actualWaypointIndexOffset = Marshal.OffsetOf(
                typeof(GameTribe),
                nameof(GameTribe.r_PatrolCurrentTargetIndex)).ToInt32();
            int actualWaypointBaseOffset = Marshal.OffsetOf(
                typeof(GameTribe),
                nameof(GameTribe.r_PatrolPoint1TileX)).ToInt32();
            int actualWaypointCountOffset = Marshal.OffsetOf(
                typeof(GameTribe),
                nameof(GameTribe.r_CurrentPatrolPoints)).ToInt32();
            int actualMovementModeOffset = Marshal.OffsetOf(
                typeof(GameTribe),
                nameof(GameTribe.r_PatrolMode)).ToInt32();
            if (actualWaypointBaseOffset != QueueNativeContract.GameTribeWaypointBaseOffset ||
                actualWaypointIndexOffset != MovementWaypointIndexOffset ||
                actualWaypointCountOffset != MovementWaypointCountOffset ||
                actualMovementModeOffset != MovementModeOffset)
            {
                throw new InvalidOperationException(
                    $"GameTribe movement layout mismatch: expected=0x{QueueNativeContract.GameTribeWaypointBaseOffset:X}/" +
                    $"0x{MovementWaypointIndexOffset:X}/" +
                    $"0x{MovementWaypointCountOffset:X}/0x{MovementModeOffset:X}, " +
                    $"actual=0x{actualWaypointBaseOffset:X}/0x{actualWaypointIndexOffset:X}/" +
                    $"0x{actualWaypointCountOffset:X}/" +
                    $"0x{actualMovementModeOffset:X}.");
            }

            Shared.NativeResolution overlayRenderResolution = Shared.NativePatternResolver.ResolveUnique(
                memory,
                TribeOverlayRenderPattern,
                ReferenceTribeOverlayRenderRva,
                referenceHashMatches,
                name: "Vanilla tribe overlay renderer",
                log: null);
            if (overlayRenderResolution.Rva != ReferenceTribeOverlayRenderRva)
            {
                throw new InvalidOperationException(
                    $"Tribe overlay renderer resolved at unexpected RVA 0x{overlayRenderResolution.Rva:X}.");
            }

            tribeManagerPointer = new IntPtr(GameTribeManagerAPI.Instance.GetTribeManager().Pointer);

            nativeTransaction = new HookTransaction(
                context.Region,
                SHCDESE.BepInEx.Bootstrap.Plugin.Instance.LoggerFactory,
                CreateTransactionOptions());
            originalSharedAppend = sharedCommands.ContinueQueueAppend;
            originalSharedTarget = sharedCommands.ContinueQueueTarget;
            queueCommandHooksIntact = sharedCommands.InstallQueueCommandHooks(AppendMovementWaypoint, HandleTargetOrderChore);
            nativeTransaction.AddDetour(
                overlayRenderer.TribeOverlayRenderHook,
                HookTarget.FromAddress(libraryBase + ReferenceTribeOverlayRenderRva),
                RenderTribeOverlay);
            CommitResult nativeCommitResult = Shared.NativePatchGuard.Commit(nativeTransaction, "Command queue overlay");
            if (!nativeCommitResult.IsCompleteSuccess ||
                !overlayRenderer.TribeOverlayRenderHook.Success)
                throw new InvalidOperationException(
                    "One or more Extended Shift command queue native hooks were not installed.");

            InstallMultiplayerSynchronization(context, referenceHashMatches);
            InstallOptionalDrawFilter(context, referenceHashMatches);
            largeMoveTargets.Install(
                overlayRenderer.DrawFilterInstalled,
                context,
                referenceHashMatches);
            sharedCommands.queueTargetEvent = OnTargetOrder;
            sharedCommands.queueTargetAppliedEvent = OnTargetApplied;
            TribeCommandDispatchBoundary.BindQueue(OnFinalAcceptedTarget);
            sharedCommands.queueMoveEvent = OnMoveOrder;
            sharedCommands.dispatchLandedAttack = DispatchLandedAttack;
            sharedCommands.retireClimberQueue = (id, global) =>
            {
                if (installed && !internalDispatch) RetireQueueMember(new QueueUnitIdentity(id, global));
            };
            sharedCommands.queueDefersMove = DefersMoveOrder;
            subscriptions.Add(TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable
                .Subscribe(overlayRenderer.StopMarkers.OnTargetOrder));
            subscriptions.Add(TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable
                .Subscribe(overlayRenderer.StopMarkers.OnMoveOrder));
            subscriptions.Add(TribeR3EventHooks.OnTribeAssignUnit.Observable
                .Subscribe(OnTribeAssignUnit));
            subscriptions.Add(TribeR3EventHooks.OnTribeCreate.Observable
                .Subscribe(OnTribeCreate));
            subscriptions.Add(Shared.MissionEvents.Started
                .Subscribe(args => { if (!args.Context.IsSave) OnMapStart(); }));
            subscriptions.Add(Shared.MissionEvents.SaveLoading
                .Where(args => args.IsBeforeInitialization)
                .Subscribe(args => ResetMapState()));
            subscriptions.Add(Shared.MissionEvents.Ended
                .Subscribe(args => ResetMapState()));
            if (!simulationTickRegistered)
            {
                if (!APIShared.Simulation.SimulationTickEvents.TryRegister(PathfindingPlugin.PluginGuid, "shift-command-queue", OnTick, out string tickReason, 500))
                    throw new InvalidOperationException("Native simulation ticks unavailable: " + tickReason);
                simulationTickRegistered = true;
            }

            installed = true;
            ApplySetting();
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebug(
                    log,
                    "INITIALIZED: shared waypoint append, " +
                    $"overlayRenderRva=0x{overlayRenderResolution.Rva:X}, " +
                    "tribeUnassign=SHCDESE-2.3.0-wrapper, " +
                    $"drawFilterInstalled={overlayRenderer.DrawFilterInstalled}, " +
                    $"targetMarkerProjectionAvailable={overlayRenderer.TargetMarkerProjectionAvailable}, " +
                    $"largeMoveMarkerOverflowAvailable={largeMoveTargets.MarkerReplacementAvailable}, " +
                    $"multiplayerHooksReady={IsMultiplayerReady}, " +
                    $"GameTribeSize=0x{actualTribeSize:X}, " +
                    $"queueLimit={MaximumPendingCommands}, " +
                    $"featureEnabled={FeatureEnabled}. Command capture no longer depends on an OnStartMap event.");
        }

        public void ApplySetting()
        {
            largeMoveTargets.ApplySetting();
            bool enabled = FeatureEnabled;
            if (lastFeatureEnabled == enabled)
                return;

            lastFeatureEnabled = enabled;
            if (!enabled && !MultiplayerQueueAdmitted)
                ResetMapState();

            if (Shared.DebugLogHelper.DiagnosticsEnabled)
            {
                // Keep captures inside the enabled scope; otherwise the compiler can allocate them before the guard.
                var diagnosticEnabled = @enabled;
                Shared.DebugLogHelper.LogDebugLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/ApplySetting", () => $"Extended Shift command queue setting applied: enabled={diagnosticEnabled}.");
            }
        }

        private void InstallMultiplayerSynchronization(
            CrusaderLibraryLoadContext context,
            bool referenceHashMatches)
        {
            try
            {
                IntPtr libraryHandle = context.ModuleHandle;
                ReadOnlySpan<byte> memory = context.Memory;
                ulong libraryBase = unchecked((ulong)libraryHandle.ToInt64());
                Shared.NativeResolution moveResolution = Shared.NativePatternResolver.ResolveUnique(
                    memory,
                    MoveChoreHandlerPattern,
                    QueueNativeContract.MoveChoreHandlerRva,
                    referenceHashMatches,
                    name: "Vanilla Chore 17 handler",
                    log: null);
                if (moveResolution.Rva != QueueNativeContract.MoveChoreHandlerRva)
                    throw new InvalidOperationException("Move Chore handler resolved at an unexpected RVA.");

                // The table is populated at runtime. Checking it proves that opcodes 17, 36 and
                // 71 still select the exact handlers whose payload layouts this feature extends.
                ValidateChoreHandlerTableEntry(libraryHandle, QueueNativeContract.MoveChoreOpcode,
                    QueueNativeContract.MoveChoreHandlerRva);
                ValidateChoreHandlerTableEntry(libraryHandle, QueueNativeContract.TargetOrderChoreOpcode,
                    QueueNativeContract.TargetOrderChoreHandlerRva);
                ValidateChoreHandlerTableEntry(libraryHandle, QueueNativeContract.WaypointAppendChoreOpcode,
                    QueueNativeContract.WaypointAppendChoreHandlerRva);

                choreModePointer = libraryHandle + QueueNativeContract.ChoreModeRva;
                choreTribeIdPointer = libraryHandle + QueueNativeContract.ChoreTribeIdRva;
                choreCommandOrTileXPointer = libraryHandle + QueueNativeContract.ChoreCommandOrTileXRva;
                choreTileYPointer = libraryHandle + QueueNativeContract.ChoreTileYRva;
                choreMoveTypePointer = libraryHandle + QueueNativeContract.ChoreMoveTypeRva;
                chorePatrolModePointer = libraryHandle + QueueNativeContract.ChorePatrolModeRva;

                multiplayerTransaction = new HookTransaction(
                    context.Region,
                    SHCDESE.BepInEx.Bootstrap.Plugin.Instance.LoggerFactory,
                    CreateTransactionOptions());
                multiplayerTransaction.AddDetour(
                    moveChoreHandlerHook,
                    HookTarget.FromAddress(libraryBase + QueueNativeContract.MoveChoreHandlerRva),
                    HandleMoveChore);

                CommitResult multiplayerCommitResult = Shared.NativePatchGuard.Commit(multiplayerTransaction, "Command queue multiplayer sync");
                if (!multiplayerCommitResult.IsCompleteSuccess || !moveChoreHandlerHook.Success)
                    throw new InvalidOperationException("A multiplayer Chore marker hook reported no success.");

                Func<bool> moveSpanIntact = Shared.NativePatchGuard.CaptureIntegrity(
                    multiplayerCommitResult.Installed, "Command queue multiplayer sync");
                moveChoreHooksIntact = () => moveSpanIntact() &&
                    ChoreHandlerTableEntryMatches(libraryHandle, QueueNativeContract.MoveChoreOpcode, QueueNativeContract.MoveChoreHandlerRva) &&
                    ChoreHandlerTableEntryMatches(libraryHandle, QueueNativeContract.TargetOrderChoreOpcode, QueueNativeContract.TargetOrderChoreHandlerRva) &&
                    ChoreHandlerTableEntryMatches(libraryHandle, QueueNativeContract.WaypointAppendChoreOpcode, QueueNativeContract.WaypointAppendChoreHandlerRva);
            }
            catch (Exception exception)
            {
                moveChoreHooksIntact = null;

                Shared.DebugLogHelper.LogHookInstallFailure(log, "Extended Shift command queue", "multiplayer Chore marker", exception.ToString());
            }
        }

        private static void ValidateChoreHandlerTableEntry(
            IntPtr libraryHandle,
            int opcode,
            int expectedHandlerRva)
        {
            IntPtr tableEntry = libraryHandle + QueueNativeContract.ChoreHandlerTableRva + opcode * sizeof(long);
            long actual = Marshal.ReadInt64(tableEntry);
            long expected = (libraryHandle + expectedHandlerRva).ToInt64();
            if (actual != expected)
            {
                throw new InvalidOperationException(
                    $"Chore handler table mismatch for opcode {opcode}: " +
                    $"expected=0x{expected:X}, actual=0x{actual:X}.");
            }
        }

        private static bool ChoreHandlerTableEntryMatches(IntPtr libraryHandle, int opcode, int expectedHandlerRva) =>
            Marshal.ReadInt64(libraryHandle + QueueNativeContract.ChoreHandlerTableRva + opcode * sizeof(long)) ==
                (libraryHandle + expectedHandlerRva).ToInt64();

        private void HandleMoveChore()
        {
            bool trampolineEntered = false;
            bool markerWritten = false;
            int originalMoveType = 0;
            int choreMode = int.MinValue;
            try
            {
                choreMode = Marshal.ReadInt32(choreModePointer);
                int observedTribeId = Marshal.ReadInt32(choreTribeIdPointer);
                originalMoveType = Marshal.ReadInt32(choreMoveTypePointer);
                int markedMoveType = originalMoveType;
                if (ShouldMarkOutgoingMultiplayerOrder() &&
                    Marshal.ReadInt32(chorePatrolModePointer) != (int)TribePatrolMode.PatrolInfinite)
                {
                    int tribeId = observedTribeId;
                    if (IsLocalSelectedTribe(tribeId, out _) &&
                        QueueNativeContract.TryMarkMoveTypeForQueue(
                            markedMoveType,
                            out int queueMarkedMoveType))
                    {
                        markedMoveType = queueMarkedMoveType;
                    }
                }
                if (markedMoveType != originalMoveType)
                {
                    Marshal.WriteInt32(choreMoveTypePointer, markedMoveType);
                    markerWritten = true;
                }

                InvokeOriginalMoveChore(choreMode, ref trampolineEntered);
            }
            catch (Exception exception)
            {
                LogMultiplayerMarkerFailure("Chore 17", exception);
                if (!trampolineEntered)
                {
                    try
                    {
                        InvokeOriginalMoveChore(choreMode, ref trampolineEntered);
                    }
                    catch (Exception trampolineException)
                    {
                        LogMultiplayerMarkerFailure("Chore 17 trampoline", trampolineException);
                    }
                }
            }
            finally
            {
                if (markerWritten)
                {
                    try
                    {
                        Marshal.WriteInt32(choreMoveTypePointer, originalMoveType);
                    }
                    catch (Exception restoreException)
                    {
                        LogMultiplayerMarkerFailure("Chore 17 restore", restoreException);
                    }
                }
            }
        }

        private void InvokeOriginalMoveChore(
            int choreMode,
            ref bool trampolineEntered)
        {
            trampolineEntered = true;
            if (choreMode != QueueNativeContract.ChoreExecuteMode)
            {
                moveChoreHandlerHook.Original();
                return;
            }
            using (new FormationMoveSupport.SourceScope(NativeMoveChoreSource))
                moveChoreHandlerHook.Original();
        }

        private void HandleTargetOrderChore()
        {
            bool trampolineEntered = false;
            bool markerWritten = false;
            int originalCommand = 0;
            try
            {
                if (ShouldMarkOutgoingMultiplayerOrder())
                {
                    int tribeId = Marshal.ReadInt32(choreTribeIdPointer);
                    originalCommand = Marshal.ReadInt32(choreCommandOrTileXPointer);
                    if (IsLocalSelectedTribe(tribeId, out _) &&
                        QueueNativeContract.TryMarkTargetCommandForQueue(
                            originalCommand,
                            out int markedCommand))
                    {
                        Marshal.WriteInt32(choreCommandOrTileXPointer, markedCommand);
                        markerWritten = true;
                    }
                }

                trampolineEntered = true;
                originalSharedTarget();
            }
            catch (Exception exception)
            {
                LogMultiplayerMarkerFailure("Chore 36", exception);
                if (!trampolineEntered)
                {
                    try
                    {
                        originalSharedTarget();
                    }
                    catch (Exception trampolineException)
                    {
                        LogMultiplayerMarkerFailure("Chore 36 trampoline", trampolineException);
                    }
                }
            }
            finally
            {
                if (markerWritten)
                {
                    try
                    {
                        Marshal.WriteInt32(choreCommandOrTileXPointer, originalCommand);
                    }
                    catch (Exception restoreException)
                    {
                        LogMultiplayerMarkerFailure("Chore 36 restore", restoreException);
                    }
                }
            }
        }

        private bool ShouldMarkOutgoingMultiplayerOrder() =>
            installed &&
            MultiplayerQueueAdmitted &&
            FeatureEnabled &&
            !internalDispatch &&
            Marshal.ReadInt32(choreModePointer) == QueueNativeContract.ChorePackMode &&
            IsRealMultiplayer() &&
            IsShiftPressed();

        private void LogMultiplayerMarkerFailure(string chore, Exception exception)
        {

            if (multiplayerMarkerFailureLogged)
                return;
            multiplayerMarkerFailureLogged = true;
            Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/LogMultiplayerMarkerFailure", $"MULTIPLAYER_MARKER_FAIL_OPEN: {chore}; Vanilla order retained; {exception.Message}");
        }

        private void InstallOptionalDrawFilter(
            CrusaderLibraryLoadContext context,
            bool referenceHashMatches)
        {
            try
            {
                IntPtr libraryHandle = context.ModuleHandle;
                ReadOnlySpan<byte> memory = context.Memory;
                ulong libraryBase = unchecked((ulong)libraryHandle.ToInt64());
                Shared.NativeResolution resolution = Shared.NativePatternResolver.ResolveUnique(
                    memory,
                    DrawSubmissionPattern,
                    ReferenceDrawSubmissionRva,
                    referenceHashMatches,
                    name: "Vanilla overlay draw submission",
                    log: null);
                if (resolution.Rva != ReferenceDrawSubmissionRva)
                    throw new InvalidOperationException($"Draw submission resolved at unexpected RVA 0x{resolution.Rva:X}.");

                drawFilterTransaction = new HookTransaction(
                    context.Region,
                    SHCDESE.BepInEx.Bootstrap.Plugin.Instance.LoggerFactory,
                    CreateTransactionOptions());
                drawFilterTransaction.AddDetour(
                    overlayRenderer.DrawSubmissionHook,
                    HookTarget.FromAddress(libraryBase + ReferenceDrawSubmissionRva),
                    overlayRenderer.SubmitOverlayMarker);
                CommitResult drawCommitResult = Shared.NativePatchGuard.Commit(drawFilterTransaction, "Command queue draw filter");
                overlayRenderer.DrawFilterInstalled = drawCommitResult.IsCompleteSuccess && overlayRenderer.DrawSubmissionHook.Success;
                if (!overlayRenderer.DrawFilterInstalled)
                    throw new InvalidOperationException("Draw-submission hook reported no success.");
            }
            catch (Exception exception)
            {
                overlayRenderer.DrawFilterInstalled = false;
                Shared.DebugLogHelper.LogHookInstallFailure(log, "Extended Shift command queue", "overlay draw-submission filter", exception.ToString());
            }
        }

        private void OnMapStart()
        {
            previouslyVetoedTargets = new ConditionalWeakTable<TribeIssueOrderWithTargetEventArgs, object>();
            largeMoveTargets.Reset();
            cohorts.Clear();
            unitToCohort.Clear();
            nextCohortId = 1;
            expectedMoveChores.Clear();
            expectedMoveEvents.Clear();
            observedAttacks.Clear();
            pendingTribeSourcesByTargetId.Clear();
            loggedPredecessorRedispatchFailures.Clear();
            loggedIsolationFailures.Clear();
        }

        private void ResetMapState()
        {
            previouslyVetoedTargets = new ConditionalWeakTable<TribeIssueOrderWithTargetEventArgs, object>();
            largeMoveTargets.Reset();
            cohorts.Clear();
            unitToCohort.Clear();
            nextCohortId = 1;
            expectedMoveChores.Clear();
            expectedMoveEvents.Clear();
            observedAttacks.Clear();
            pendingTribeSourcesByTargetId.Clear();
            loggedPredecessorRedispatchFailures.Clear();
            loggedIsolationFailures.Clear();
        }

        internal void DiscardPendingAfterResync()
        {
            if (!MultiplayerQueueAdmitted || cohorts.Count == 0) return;

            QueueWorkBuffers buffers = RentWorkBuffers();
            try
            {
                foreach (TribeQueueState state in cohorts.Values)
                {
                    state.DiscardPending();
                    if (state.IsEmpty)
                        buffers.CohortIds.Add(state.CohortId);
                }
                foreach (long id in buffers.CohortIds)
                    RemoveCohort(id);
            }
            finally
            {
                buffers.Clear();
                workBufferPool.Push(buffers);
            }
        }

        private void OnTargetOrder(TribeIssueOrderWithTargetEventArgs args)
        {
            // This event also carries routine AI and non-Shift orders. Only actual queue
            // transitions are useful crash breadcrumbs; recording every callback hid them.
            OnTargetOrderCore(args);
        }

        private void OnTargetOrderCore(TribeIssueOrderWithTargetEventArgs args)
        {
            if (!installed || internalDispatch)
                return;

            int commandValue = (int)args.AICommand;
            bool realMultiplayer = IsRealMultiplayer();
            if (args.SkipOriginalFunction)
            {
                previouslyVetoedTargets.Remove(args);
                // Protocol normalization is independent of queue admission. A later
                // subscriber may restore execution; never expose our private MP bit.
                if (realMultiplayer && QueueNativeContract.TryDecodeQueuedTargetCommand(commandValue, out int decoded))
                {
                    args.AICommand = (TribeAICommand)decoded;
                    previouslyVetoedTargets.Add(args, VetoedSynchronizedTarget);
                }
                else previouslyVetoedTargets.Add(args, new object());
                return;
            }

            // Only native recipients of a ground attack supersede their earlier work.
            // Resolve this after the last mutable Pre handler has accepted the order.
            if (args.AICommand == TribeAICommand.AttackTilePosition) return;

            // AI orders can never originate from Shift input and must not touch queue state.
            bool aiOwned = IsAiOwnedAliveTribe(args.TribeId);
            if (realMultiplayer)
            {
                if (QueueNativeContract.TryDecodeQueuedTargetCommand(
                        commandValue,
                        out int decodedCommand))
                {
                    args.AICommand = (TribeAICommand)decodedCommand;
                    // A late hook failure must never turn a marked Chore into an immediate order.
                    args.SkipOriginalFunction = true;
                    args.ReturnValue = 1;
                    previouslyVetoedTargets.Add(args, ConsumedQueuedTarget);
                    if (!MaintainMultiplayerQueue() || aiOwned) return;

                    if (TryGetAliveTribe(args.TribeId, out GameTribe* synchronizedTribe) &&
                        QueueCommandClassifier.TryClassifyTarget(
                            decodedCommand,
                            out QueueCommandKind synchronizedKind))
                    {
                        QueueCommand synchronizedCommand = new QueueCommand(
                            synchronizedKind,
                            args.TargetValue1,
                            args.TargetValue2,
                            args.a6);
                        TryEnqueueSynchronizedCommand(args.TribeId, synchronizedTribe, synchronizedCommand);
                    }

                    return;
                }

                return;
            }

            if (!FeatureEnabled || aiOwned || APIShared.Units.UnitOrders.IsProgrammaticOrder(args.TribeId))
                return;

            if (!IsLocalSelectedTribe(args.TribeId, out GameTribe* tribe))
                return;

            bool supported = QueueCommandClassifier.TryClassifyTarget(commandValue, out QueueCommandKind kind);
            bool shiftPressed = IsShiftPressed();

            if (!shiftPressed) return;

            if (!supported)
            {
                if (loggedUnsupportedCommands.Add(commandValue))
                {
                    Shared.DebugLogHelper.LogWarningLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/OnTargetOrderCore", $"UNSUPPORTED_SHIFT_COMMAND: command={args.AICommand}/{commandValue}, " +
                        $"arg1={args.TargetValue1}, arg2={args.TargetValue2}, arg3={args.a6}; Vanilla handles it.");
                }
                return;
            }

            QueueCommand command = new QueueCommand(kind, args.TargetValue1, args.TargetValue2, args.a6);
            previouslyVetoedTargets.Add(args, ConsumedQueuedTarget);
            if (!TryApplyQueuedCommand(args.TribeId, tribe, command))
            {
                args.SkipOriginalFunction = true;
                args.ReturnValue = 1;
                RecordQueueFull(args.TribeId, command);
                return;
            }

            args.SkipOriginalFunction = true;
            args.ReturnValue = 1;
        }

        private void OnFinalAcceptedTarget(TribeIssueOrderWithTargetEventArgs args)
        {
            if (!installed || args.SkipOriginalFunction || args.Phase != EventHookPhase.Pre) return;
            if (previouslyVetoedTargets.TryGetValue(args, out object veto))
                previouslyVetoedTargets.Remove(args);
            if (internalDispatch)
            {
                if (MatchesDispatchingAttack(args)) UnitCommandPathAPI.Runtime?.StageQueueTarget(args);
                return;
            }

            bool multiplayer = IsRealMultiplayer();
            if (ReferenceEquals(veto, ConsumedQueuedTarget) ||
                (multiplayer && ReferenceEquals(veto, VetoedSynchronizedTarget) && !MaintainMultiplayerQueue()))
            {
                args.SkipOriginalFunction = true;
                args.ReturnValue = 1;
                return;
            }
            if (IsAiOwnedAliveTribe(args.TribeId) || (multiplayer && !MultiplayerQueueAdmitted)) return;
            if (!multiplayer && !FeatureEnabled && args.a6 != 1 &&
                QueueCommandClassifier.TryClassifyTarget((int)args.AICommand, out _) &&
                IsLocalSelectedTribe(args.TribeId, out _))
                UnitCommandPathAPI.Runtime?.StageQueueTarget(args);
            // Before the local-selection gate: the decision uses synchronized fields only.
            if (args.AICommand == TribeAICommand.UnitStop && (multiplayer || FeatureEnabled))
                GatherSelectionForStop(args);
            if (!multiplayer && (!FeatureEnabled ||
                (!APIShared.Units.UnitOrders.IsProgrammaticOrder(args.TribeId) && !IsLocalSelectedTribe(args.TribeId, out _)))) return;
            if (IsWallQueueCommand(args.AICommand) && unitToCohort.Count != 0)
                CaptureWallQueueCandidates(args);
            UnitCommandPathAPI.Runtime?.StageQueueTarget(args);
        }

        // HUD Stop to the owner's selection tribe: queue members the queue isolated out of that selection rejoin
        // it before Vanilla's Stop, and their queues end. Runs on every peer at the same accepted dispatch.
        private void GatherSelectionForStop(TribeIssueOrderWithTargetEventArgs args)
        {
            if (unitToCohort.Count == 0 || !TryGetAliveTribe(args.TribeId, out GameTribe* target))
                return;
            int targetTribeId = args.TribeId;
            int owner = target->r_PlayerIdOwner;
            QueueWorkBuffers buffers = RentWorkBuffers();
            try
            {
                List<QueueStopUnit> views = buffers.StopUnits;
                Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                for (int spanIndex = 0; spanIndex < units.Length; spanIndex++)
                {
                    ref GameUnit unit = ref units[spanIndex];
                    if (unit.r_TribeId != targetTribeId && unit.r_UnitSelected != owner)
                        continue;
                    views.Add(new QueueStopUnit(spanIndex + 1, unit.r_GlobalId, unit.r_TribeId,
                        unit.r_ControllableForPlayerId, unit.r_UnitSelected, APIShared.UnitAccess.IsReallyAlive(in unit)));
                }
                List<QueueStopMove> plan = buffers.StopMoves;
                if (!QueueStopSelectionGathering.TryPlan(targetTribeId, owner, views, unitToCohort.ContainsKey, plan))
                    return;

                List<(QueueStopMove Move, uint SourceGlobal)> moved = buffers.StopMoved;
                foreach (QueueStopMove move in plan)
                {
                    uint sourceGlobal = TryGetAliveTribe(move.SourceTribeId, out GameTribe* source) ? source->r_GlobalId : 0;
                    if (sourceGlobal == 0 || !TryUnassignUnit(move.Identity, move.SourceTribeId) ||
                        !GameTribeManagerAPI.Instance.AssignUnit(targetTribeId, move.Identity.UnitId) ||
                        !TryGetLivingUnit(move.Identity, out GameUnit* joined) || joined->r_TribeId != targetTribeId)
                    {
                        moved.Add((move, sourceGlobal));
                        bool restored = RollBackStopGathering(moved, targetTribeId);
                        Shared.CrashBreadcrumbDiagnostics.Record("ShiftQueueStopGatherFailure", targetTribeId,
                            move.Identity.UnitId, currentTick, outcome: -1);
                        Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/GatherSelectionForStop",
                            $"STOP_GATHER_FAILED: tribeId={targetTribeId}, unitId={move.Identity.UnitId}, sourceTribeId={move.SourceTribeId}, " +
                            $"rolledBack={restored}; Vanilla Stop reaches only the current tribe members, the other queues continue.");
                        return;
                    }
                    moved.Add((move, sourceGlobal));
                }

                foreach (var entry in moved)
                    RetireQueueMember(entry.Move.Identity);
                Shared.CrashBreadcrumbDiagnostics.Record("ShiftQueueStopGather", targetTribeId, moved.Count, currentTick);
            }
            catch (Exception exception)
            {
                if (IsRealMultiplayer() && MultiplayerQueueAdmitted)
                    SimulationAgreement.ReportFault(PathfindingPlugin.PluginGuid, AdmissionId, "stop-gather-failed",
                        "Pathfinding Shift queue Stop gathering failed: " + exception.Message, exception, currentTick);
                Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/GatherSelectionForStop",
                    $"STOP_GATHER_EXCEPTION: tribeId={targetTribeId}, error={exception}");
            }
            finally
            {
                buffers.Clear();
                workBufferPool.Push(buffers);
            }
        }

        // Every attempted member (the last one may have failed midway) returns to its source tribe,
        // newest first. A source tribe that emptied meanwhile is gone; such a member stays in the
        // selection tribe, where its queue ends like the others.
        private bool RollBackStopGathering(List<(QueueStopMove Move, uint SourceGlobal)> attempted, int targetTribeId)
        {
            bool restored = true;
            for (int index = attempted.Count - 1; index >= 0; index--)
            {
                (QueueStopMove move, uint sourceGlobal) = attempted[index];
                if (!TryGetLivingUnit(move.Identity, out GameUnit* unit))
                    continue;
                if (unit->r_TribeId == move.SourceTribeId)
                    continue;
                bool sourceAlive = TryGetAliveTribe(move.SourceTribeId, out GameTribe* source) && source->r_GlobalId == sourceGlobal;
                if (!sourceAlive)
                {
                    restored = false;
                    if (unit->r_TribeId == 0)
                        GameTribeManagerAPI.Instance.AssignUnit(targetTribeId, move.Identity.UnitId);
                    RetireQueueMember(move.Identity);
                    continue;
                }
                if (unit->r_TribeId == targetTribeId && !TryUnassignUnit(move.Identity, targetTribeId))
                {
                    restored = false;
                    RetireQueueMember(move.Identity);
                    continue;
                }
                if (!TryGetLivingUnit(move.Identity, out unit) || unit->r_TribeId != 0 ||
                    !GameTribeManagerAPI.Instance.AssignUnit(move.SourceTribeId, move.Identity.UnitId))
                    restored = false;
            }
            return restored;
        }

        private void RetireQueueMember(QueueUnitIdentity member)
        {
            if (!unitToCohort.TryGetValue(member, out long cohortId))
                return;
            unitToCohort.Remove(member);
            if (!cohorts.TryGetValue(cohortId, out TribeQueueState state))
                return;
            state.RemoveMember(member);
            if (state.Members.Count == 0)
                RemoveCohort(cohortId);
        }

        private static bool IsWallQueueCommand(TribeAICommand command) =>
            command == TribeAICommand.AttackWallTileId || command == TribeAICommand.Unknown35;

        private void CaptureWallQueueCandidates(TribeIssueOrderWithTargetEventArgs args)
        {
            QueueWorkBuffers buffers = RentWorkBuffers();
            try
            {
                CaptureTribeMembers(args.TribeId, buffers.Members);
                WallQueueCandidates candidates = null;
                foreach (QueueUnitIdentity member in buffers.Members)
                    if (unitToCohort.ContainsKey(member) && TryGetLivingUnit(member, out GameUnit* unit) &&
                        !MatchesWallTargetPayload(unit, args.TargetValue1))
                        (candidates ??= new WallQueueCandidates(args)).Members.Add(member);
                if (candidates != null) wallQueueCandidates.Add(args, candidates);
            }
            finally
            {
                buffers.Clear();
                workBufferPool.Push(buffers);
            }
        }

        private static bool MatchesWallTargetPayload(GameUnit* unit, int tile)
        {
            // 120832/120854 use command 23. Both melee branches (120A14/120A75,
            // 120AE5/120B96) clear the command. An AI state change alone does not publish a target.
            return tile > 0 && unit->r_AI_ContextTargetBuildingTileId == (uint)tile &&
                (TribeAICommand)unit->r_AI_LastIssuedTribeCommand is TribeAICommand.Unknown0 or TribeAICommand.AttackWallTileId;
        }

        private static bool HasPublishedWallTarget(GameUnit* unit, int tile)
        {
            const ushort WallApproachAiState = 101; // 12083F, 120A59 and 120B30.
            return unit->r_AIState == WallApproachAiState && MatchesWallTargetPayload(unit, tile);
        }

        private bool MatchesDispatchingAttack(TribeIssueOrderWithTargetEventArgs args) =>
            dispatchingAttack != null && args.TribeId == dispatchingAttackTribe &&
            args.TargetValue1 == dispatchingAttack.Argument1 && args.TargetValue2 == dispatchingAttack.Argument2 &&
            QueueCommandClassifier.TryClassifyTarget((int)args.AICommand, out QueueCommandKind kind) &&
            kind == dispatchingAttack.Kind;

        private void OnTargetApplied(TribeIssueOrderWithTargetEventArgs args, long result)
        {
            if (IsWallQueueCommand(args.AICommand))
            {
                if (wallQueueCandidates.TryGetValue(args, out WallQueueCandidates wall))
                {
                    wallQueueCandidates.Remove(args);
                    if (result > 0 && wall.Tribe == args.TribeId && wall.Tile == args.TargetValue1 && wall.Command == args.AICommand)
                        CancelQueuesForTribeUnits(args.TribeId, targetOrder: args, wallCandidates: wall.Members);
                }
                if (result > 0 && !internalDispatch) observedAttacks.Remove(args.TribeId);
                return;
            }

            if (!internalDispatch && args.a6 != 1 &&
                QueueCommandClassifier.TryClassifyTarget((int)args.AICommand, out QueueCommandKind requested) &&
                TryGetAliveTribe(args.TribeId, out GameTribe* group))
                UnitCommandPathAPI.Runtime?.RememberClimbingAttacks(args, group, requested);
            if (result <= 0 || (!internalDispatch && !FeatureEnabled && !MultiplayerQueueAdmitted)) return;
            if (internalDispatch)
            {
                if (MatchesDispatchingAttack(args))
                    dispatchingAttackExcluded = CancelQueuesForTribeUnits(args.TribeId, targetOrder: args, observeOnly: true);
                return;
            }

            bool groundAttack = args.AICommand == TribeAICommand.AttackTilePosition;
            bool recognizedAttack = QueueCommandClassifier.TryClassifyTarget((int)args.AICommand, out QueueCommandKind kind);
            bool noRecipient = CancelQueuesForTribeUnits(args.TribeId, groundAttack,
                targetOrder: recognizedAttack ? args : null);
            if (noRecipient) return;
            if (recognizedAttack && TryGetAliveTribe(args.TribeId, out GameTribe* tribe))
                observedAttacks[args.TribeId] = new ObservedAttack(tribe->r_GlobalId,
                    new QueueCommand(kind, args.TargetValue1, args.TargetValue2, args.a6));
            else observedAttacks.Remove(args.TribeId);
        }

        private void OnMoveOrder(TribeIssueOrderMoveHereEventArgs args)
        {
            // Both phases fire for ordinary AI movement as well. Queue actions are recorded
            // centrally after they have passed the local/Shift/marker classification.
            OnMoveOrderCore(args);
        }

        // Read-only classification before the shared command filter. A queued
        // waypoint is checked when executed, not against its insertion-time start.
        private bool DefersMoveOrder(TribeIssueOrderMoveHereEventArgs args)
        {
            if (!installed || internalDispatch || args.IsPatrolPath == (short)TribePatrolMode.PatrolInfinite ||
                IsAiOwnedAliveTribe(args.TribeId)) return false;
            if (IsRealMultiplayer())
                return QueueNativeContract.TryDecodeQueuedMoveType((int)args.MoveType, out _);
            return FeatureEnabled && IsSinglePlayerShiftMove(args, FormationMoveSupport.Source == NativeMoveChoreSource) &&
                IsLocalSelectedTribe(args.TribeId, out _);
        }

        // Only a new order can be a Shift insertion. The native patrol legs of 11A980 (11B520(point,
        // patrol 0, newOrder 0)) are continuations of the running order, whatever key the player holds.
        private bool IsSinglePlayerShiftMove(TribeIssueOrderMoveHereEventArgs args, bool fromNativeMoveChore) =>
            !UnitCommandPathAPI.FormationDispatchActive && !APIShared.Units.UnitOrders.IsProgrammaticOrder(args.TribeId) &&
            args.IsNewOrder &&
            // Chore 17 preserves Shift at click time, even if execution happens after key-up.
            (fromNativeMoveChore
                ? args.IsPatrolPath == (short)TribePatrolMode.PatrolOnce
                : IsShiftPressed());

        private void OnTribeAssignUnit(TribeAssignUnitEventArgs args)
        {
            if (!installed || !FeatureEnabled || args.Phase != EventHookPhase.Pre ||
                args.UnitId <= 0 || args.TribeId <= 0 ||
                !APIShared.UnitAccess.TryGetById(args.UnitId, out GameUnit* unit, out _) ||
                unit == null)
            {
                return;
            }

            int sourceTribeId = unit->r_TribeId;
            int targetTribeId = args.TribeId;
            if (!TryGetAliveTribe(targetTribeId, out GameTribe* targetTribe) ||
                targetTribe->r_UnitsInGroup != 0)
            {
                return;
            }

            uint sourceTribeGlobalId;
            if (sourceTribeId > 0 && sourceTribeId != targetTribeId &&
                TryGetAliveTribe(sourceTribeId, out GameTribe* sourceTribe) &&
                sourceTribe->r_PlayerIdOwner == targetTribe->r_PlayerIdOwner)
            {
                sourceTribeGlobalId = sourceTribe->r_GlobalId;
                pendingTribeSourcesByTargetId.Remove(targetTribeId);
            }
            else if (pendingTribeSourcesByTargetId.TryGetValue(
                         targetTribeId,
                         out PendingTribeSource pendingSource))
            {
                pendingTribeSourcesByTargetId.Remove(targetTribeId);
                if (targetTribe->r_GlobalId != pendingSource.TargetTribeGlobalId ||
                    !pendingSource.MemberGlobalIds.TryGetValue(
                        args.UnitId,
                        out uint expectedGlobalId) ||
                    unit->r_GlobalId != expectedGlobalId)
                {
                    return;
                }

                sourceTribeId = pendingSource.SourceTribeId;
                sourceTribeGlobalId = pendingSource.SourceTribeGlobalId;
            }
            else
            {
                return;
            }

            MirrorTransientTribeState(
                sourceTribeId,
                sourceTribeGlobalId,
                targetTribeId,
                targetTribe->r_GlobalId);
        }

        private void OnTribeCreate(TribeCreateEventArgs args)
        {
            // The patrol split's tribe has no selection source. In real multiplayer the selection
            // (tribe manager +0) is local to each peer while simulation-side creates (fast scheduler,
            // soldier isolation, dedicated queue tribes) run on all peers: mirroring state from it
            // would diverge (analysis 12.12.2026), so the heuristic is single-player only.
            if (!installed || !FeatureEnabled || args.Phase != EventHookPhase.Post ||
                args.ReturnValue <= 0 || args.ReturnValue > int.MaxValue ||
                UnitCommandPathRuntime.CreatingPatrolSplitTribe || IsRealMultiplayer())
            {
                return;
            }

            GameTribeManager* manager =
                GameTribeManagerAPI.Instance.GetTribeManager().Pointer;
            if (manager == null || manager->CurrentSelectedTribeId > int.MaxValue)
                return;

            int sourceTribeId = unchecked((int)manager->CurrentSelectedTribeId);
            int targetTribeId = unchecked((int)args.ReturnValue);
            PruneExpectedMoveSignals(expectedMoveChores);
            PruneExpectedMoveSignals(expectedMoveEvents);
            bool hasTransientState = observedAttacks.ContainsKey(sourceTribeId) ||
                expectedMoveChores.Exists(signal => signal.TribeId == sourceTribeId) ||
                expectedMoveEvents.Exists(signal => signal.TribeId == sourceTribeId);
            if (!hasTransientState ||
                !TryGetAliveTribe(sourceTribeId, out GameTribe* sourceTribe) ||
                !TryGetAliveTribe(targetTribeId, out GameTribe* targetTribe) ||
                sourceTribe->r_PlayerIdOwner != args.PlayerIdOwner ||
                targetTribe->r_PlayerIdOwner != args.PlayerIdOwner ||
                targetTribe->r_UnitsInGroup != 0)
            {
                return;
            }

            var memberIds = new List<int>();
            GameTribeManagerAPI.Instance.GetUnits(sourceTribeId, memberIds);
            var memberGlobalIds = new Dictionary<int, uint>(memberIds.Count);
            foreach (int unitId in memberIds)
            {
                if (unitId > 0 &&
                    APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) &&
                    unit != null)
                {
                    memberGlobalIds[unitId] = unit->r_GlobalId;
                }
            }

            if (memberGlobalIds.Count != 0)
            {
                pendingTribeSourcesByTargetId[targetTribeId] = new PendingTribeSource(
                    sourceTribeId,
                    sourceTribe->r_GlobalId,
                    targetTribe->r_GlobalId,
                    memberGlobalIds);
            }
        }

        private void MirrorTransientTribeState(
            int sourceTribeId,
            uint sourceTribeGlobalId,
            int targetTribeId,
            uint targetTribeGlobalId)
        {
            if (observedAttacks.TryGetValue(sourceTribeId, out ObservedAttack observed) &&
                observed.TribeGlobalId == sourceTribeGlobalId &&
                IsTargetAlive(observed.Command) &&
                (!observedAttacks.TryGetValue(targetTribeId, out ObservedAttack targetObserved) ||
                 targetObserved.TribeGlobalId != targetTribeGlobalId))
            {
                observedAttacks[targetTribeId] = new ObservedAttack(
                    targetTribeGlobalId,
                    observed.Command);
            }

            MirrorExpectedMoveSignals(expectedMoveChores, sourceTribeId, targetTribeId);
            MirrorExpectedMoveSignals(expectedMoveEvents, sourceTribeId, targetTribeId);
        }

        private void MirrorExpectedMoveSignals(
            List<RuntimeExpectedMove> signals,
            int sourceTribeId,
            int targetTribeId)
        {
            if (signals.Count == 0 || !Shared.MissionEvents.TryGetCurrentMapTick(out currentTick)) return;
            PruneExpectedMoveSignals(signals);
            int sourceCount = signals.Count;
            for (int sourceIndex = 0; sourceIndex < sourceCount; sourceIndex++)
            {
                RuntimeExpectedMove source = signals[sourceIndex];
                if (source.TribeId != sourceTribeId)
                    continue;

                bool alreadyMirrored = false;
                for (int targetIndex = 0; targetIndex < signals.Count; targetIndex++)
                {
                    RuntimeExpectedMove target = signals[targetIndex];
                    if (target.TribeId == targetTribeId &&
                        ReferenceEquals(target.Command, source.Command) &&
                        target.ExpiresAfterTick == source.ExpiresAfterTick)
                    {
                        alreadyMirrored = true;
                        break;
                    }
                }

                if (!alreadyMirrored)
                {
                    signals.Add(new RuntimeExpectedMove(
                        targetTribeId,
                        source.Command,
                        source.ExpiresAfterTick));
                }
            }
        }

        private void OnMoveOrderCore(TribeIssueOrderMoveHereEventArgs args)
        {
            if (!installed)
                return;

            if (args.Phase == EventHookPhase.Post)
            {
                var accepted = UnitCommandPathAPI.Runtime?.ConsumeQueueMove();
                if (accepted == null || accepted.SkipOriginalFunction || args.ReturnValue <= 0) return;
                if (accepted.IsPatrolPath == (short)TribePatrolMode.PatrolInfinite)
                    CancelQueueForPatrol(accepted.TribeId);
                else
                {
                    observedAttacks.Remove(accepted.TribeId);
                    CancelQueuesForMove(accepted);
                }
                return;
            }
            if (args.Phase != EventHookPhase.Pre)
                return;

            if (internalDispatch)
                return;

            bool realMultiplayer = IsRealMultiplayer();
            int decodedMoveType = 0;
            bool marked = realMultiplayer && QueueNativeContract.TryDecodeQueuedMoveType(
                (int)args.MoveType, out decodedMoveType);
            if (marked) args.MoveType = (TribeMoveType)decodedMoveType;
            if (marked && !MaintainMultiplayerQueue())
            {
                args.SkipOriginalFunction = true;
                args.ReturnValue = 1;
                return;
            }
            if (realMultiplayer && !MultiplayerQueueAdmitted) return;
            if (IsAiOwnedAliveTribe(args.TribeId))
                return;

            // The queue cannot represent an infinite patrol. Keep its native mode and points,
            // and retire old queue work before it can redispatch over the new patrol.
            if (args.IsPatrolPath == (short)TribePatrolMode.PatrolInfinite)
            {
                if (realMultiplayer || FeatureEnabled) UnitCommandPathAPI.Runtime?.StageQueueMove(args);
                return;
            }

            if (realMultiplayer)
            {
                if (marked)
                {
                    args.SkipOriginalFunction = true;
                    args.ReturnValue = 1;

                    if (TryGetAliveTribe(args.TribeId, out GameTribe* synchronizedTribe))
                    {
                        QueueCommand synchronizedCommand = new QueueCommand(
                            QueueCommandKind.Move,
                            args.TileX,
                            args.TileY,
                            (int)args.MoveType);
                        TryEnqueueSynchronizedCommand(args.TribeId, synchronizedTribe, synchronizedCommand);
                    }

                    return;
                }

                UnitCommandPathAPI.Runtime?.StageQueueMove(args);
                return;
            }

            if (!FeatureEnabled)
                return;

            if (APIShared.Units.UnitOrders.IsProgrammaticOrder(args.TribeId))
            {
                UnitCommandPathAPI.Runtime?.StageQueueMove(args);
                return;
            }

            if (!IsLocalSelectedTribe(args.TribeId, out GameTribe* tribe))
                return;

            bool fromNativeMoveChore = FormationMoveSupport.Source == NativeMoveChoreSource;
            if (!IsSinglePlayerShiftMove(args, fromNativeMoveChore))
            {
                UnitCommandPathAPI.Runtime?.StageQueueMove(args);
                return;
            }

            // Validate time before changing queue state; native initialization has no stamp.
            if (!Shared.MissionEvents.TryGetCurrentMapTick(out currentTick)) return;
            QueueCommand command = new QueueCommand(
                QueueCommandKind.Move,
                args.TileX,
                args.TileY,
                (int)args.MoveType);
            bool duplicateEvent = !fromNativeMoveChore && TryConsumeExpectedMoveSignal(
                expectedMoveEvents, args.TribeId, command);
            if (!duplicateEvent)
            {
                if (!TryApplyQueuedCommand(args.TribeId, tribe, command))
                {
                    RecordQueueFull(args.TribeId, command);
                }
                else if (!fromNativeMoveChore)
                {
                    // The native first click emits only Chore 17. Other move sources can
                    // pair with the append event and still need duplicate suppression.
                    expectedMoveChores.Add(new RuntimeExpectedMove(
                        args.TribeId, command, unchecked(currentTick + ExpectedMoveChoreLifetimeTicks)));
                }
            }

            args.SkipOriginalFunction = true;
            args.ReturnValue = 1;
        }



        private void TryEnqueueSynchronizedCommand(
            int tribeId,
            GameTribe* tribe,
            QueueCommand command)
        {
            if (!TryApplyQueuedCommand(tribeId, tribe, command))
            {
                RecordQueueFull(tribeId, command);
            }
        }

        private void AppendMovementWaypoint(
            IntPtr tribeManager,
            int serializedTribeId,
            ushort tileX,
            ushort tileY,
            int waypointIndex,
            short moveMode)
        {
            // Chore 71 is also used by Vanilla movement. Avoid a breadcrumb unless the
            // classified command changes queue state or the hook fails.
            AppendMovementWaypointCore(
                tribeManager,
                serializedTribeId,
                tileX,
                tileY,
                waypointIndex,
                moveMode);
        }

        private void AppendMovementWaypointCore(
            IntPtr tribeManager,
            int serializedTribeId,
            ushort tileX,
            ushort tileY,
            int waypointIndex,
            short moveMode)
        {
            bool multiplayer = installed && !internalDispatch && IsRealMultiplayer();
            bool hasTick = false;
            try
            {
                int tribeId = QueueNativeContract.WaypointChoreValueToTribeId(serializedTribeId);
                // Chore 71 serializes the same one-based game ID used by the manager APIs.
                // Treating it as a span index misses the real queue and lets Vanilla append
                // the Move a second time, which breaks mixed-command ordering.
                if (multiplayer)
                {
                    if (!MultiplayerQueueAdmitted) goto Vanilla;
                    if (!MaintainMultiplayerQueue()) return;
                }
                if (installed && FeatureEnabled && !internalDispatch)
                {
                    // Chore 71 is also emitted for AI movement. It has no Shift semantics.
                    if (IsAiOwnedAliveTribe(tribeId))
                        goto Vanilla;

                    if (moveMode == (short)TribePatrolMode.PatrolInfinite)
                    {
                        CancelQueueForPatrol(tribeId);
                        goto Vanilla;
                    }

                    hasTick = Shared.MissionEvents.TryGetCurrentMapTick(out currentTick);
                    if (!hasTick)
                    {
                        if (!multiplayer) goto Vanilla;
                        SimulationAgreement.ReportFault(PathfindingPlugin.PluginGuid, AdmissionId, "waypoint-tick-unavailable",
                            $"Pathfinding Shift queue could not read the simulation tick for an admitted waypoint (tribe={serializedTribeId}, waypoint={waypointIndex}, tile={tileX},{tileY}, mode={moveMode}).");
                        return;
                    }

                    if (multiplayer)
                    {
                        if (TryGetAliveTribe(tribeId, out GameTribe* synchronizedTribe))
                        {
                            TryEnqueueSynchronizedCommand(
                                tribeId,
                                synchronizedTribe,
                                new QueueCommand(QueueCommandKind.Move, tileX, tileY, moveMode));
                            return;
                        }

                        goto Vanilla;
                    }

                    QueueCommand command = new QueueCommand(
                        QueueCommandKind.Move, tileX, tileY, moveMode);
                    if (TryConsumeExpectedMoveSignal(expectedMoveChores, tribeId, command))
                        return;

                    // A normal Shift append carries the native one-pass sentinel.
                    // Its Chore can execute after the Shift key has been released.
                    if ((moveMode == (short)TribePatrolMode.PatrolOnce || HasQueuedUnitInTribe(tribeId) || IsShiftPressed()) &&
                        IsLocalSelectedTribe(tribeId, out GameTribe* selectedTribe))
                    {
                        if (TryApplyQueuedCommand(tribeId, selectedTribe, command))
                        {
                            // Some native input paths may reach the Chore hook first. In that
                            // case this is the authoritative insertion and the later event is deduplicated.
                                    expectedMoveEvents.Add(new RuntimeExpectedMove(
                                tribeId, command, unchecked(currentTick + ExpectedMoveChoreLifetimeTicks)));
                        }
                        else
                        {
                            RecordQueueFull(tribeId, command);
                        }
                        return;
                    }
                }
            }
            catch (Exception exception)
            {
                if (multiplayer && MultiplayerQueueAdmitted)
                {
                    SimulationAgreement.ReportFault(PathfindingPlugin.PluginGuid, AdmissionId, "waypoint-failed",
                        $"Pathfinding Shift queue waypoint failed (tribe={serializedTribeId}, waypoint={waypointIndex}, tile={tileX},{tileY}, mode={moveMode}): {exception.Message}",
                        exception, hasTick ? (long?)currentTick : null);
                    return;
                }
                Shared.CrashBreadcrumbDiagnostics.Record("ShiftQueueWaypointFailure", outcome: -1);
                if (ShouldLogUnexpectedOnce(
                    "ShiftQueueWaypoint:" + exception.GetType().FullName))
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/AppendMovementWaypointCore", $"WAYPOINT_HOOK_FAIL_OPEN: {exception}");
                }
            }

        Vanilla:
            originalSharedAppend(
                tribeManager,
                serializedTribeId,
                tileX,
                tileY,
                waypointIndex,
                moveMode);
        }

        private void RenderTribeOverlay(IntPtr tribeManager, int tribeId)
        {
            bool trampolineEntered = false;
            try
            {
                RenderTribeOverlayCore(tribeManager, tribeId, ref trampolineEntered);
            }
            catch (Exception exception)
            {
                Shared.CrashBreadcrumbDiagnostics.Record(
                    "ShiftQueueOverlayFailure",
                    tribeId,
                    outcome: -1);
                if (ShouldLogUnexpectedOnce(
                    "ShiftQueueOverlay:" + exception.GetType().FullName))
                {
                    Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/RenderTribeOverlay", $"OVERLAY_HOOK_FAIL_OPEN: {exception}");
                }
                if (!trampolineEntered)
                    overlayRenderer.InvokeOriginalTribeOverlay(tribeManager, tribeId);
            }
        }

        private void RecordQueueFull(int tribeId, QueueCommand command)
        {
            Shared.CrashBreadcrumbDiagnostics.Record(
                "ShiftQueueFull",
                tribeId,
                (int)command.Kind,
                outcome: -1);
            if (ShouldLogUnexpectedOnce("ShiftQueueFull"))
            {
                Shared.DebugLogHelper.LogWarningLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/RecordQueueFull", $"QUEUE_FULL: tribeId={tribeId}, limit={MaximumPendingCommands}, rejected={command}. " +
                    "Further occurrences in this session are aggregated by crash diagnostics.");
            }
        }

        private void RenderTribeOverlayCore(IntPtr tribeManager, int tribeId, ref bool trampolineEntered)
        {
            overlayCohortBuffer.Clear();
            if (installed && FeatureEnabled)
            {
                foreach (TribeQueueState candidate in cohorts.Values)
                {
                    if (candidate.BoundTribeId == tribeId)
                        overlayCohortBuffer.Add(candidate);
                }
                overlayCohortBuffer.Sort(CompareCohorts);
            }

            if (overlayCohortBuffer.Count == 0 || !TryGetAliveTribe(tribeId, out GameTribe* tribe))
            {
                trampolineEntered = true;
                overlayRenderer.InvokeOriginalTribeOverlay(tribeManager, tribeId);
                return;
            }

            uint tribeGlobalId = tribe->r_GlobalId;
            int tribeOwner = tribe->r_PlayerIdOwner;
            for (int index = overlayCohortBuffer.Count - 1; index >= 0; index--)
            {
                TribeQueueState state = overlayCohortBuffer[index];
                if (!state.MatchesTribe(tribeGlobalId, tribeOwner) ||
                    state.CurrentVisualSlots.Count == 0)
                    overlayCohortBuffer.RemoveAt(index);
            }
            if (overlayCohortBuffer.Count == 0)
            {
                trampolineEntered = true;
                overlayRenderer.InvokeOriginalTribeOverlay(tribeManager, tribeId);
                return;
            }

            for (int index = 0; index < overlayCohortBuffer.Count; index++)
                overlayRenderer.RenderCohortOverlay(
                    tribeManager, tribeId, tribe, overlayCohortBuffer[index], ref trampolineEntered);
            overlayCohortBuffer.Clear();
        }

        private void OnTick(int tick)
        {
            // The current tick is already attached to meaningful queue records. A scope on
            // every simulation tick used to overwrite the complete 256-entry crash ring.
            // An exception must not escape into the shared tick publisher, where it would
            // skip the remaining OnTick subscribers of this peer.
            try { OnTickCore(tick); }
            catch (Exception exception)
            {
                if (MultiplayerQueueAdmitted && IsRealMultiplayer())
                    SimulationAgreement.ReportFault(PathfindingPlugin.PluginGuid, AdmissionId, "simulation-tick-failed",
                        "Pathfinding Shift queue simulation tick failed: " + exception.Message, exception, tick);
                try { Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/OnTick", $"Extended Shift command queue tick failed: tick={tick}, error={exception}"); }
                catch { }
            }
        }

        private bool MaintainCommandBoundary(int? tick = null)
        {
            if (MultiplayerQueueAdmitted && IsRealMultiplayer()) return MaintainMultiplayerQueue(tick);
            if (TribeCommandDispatchBoundary.IsAvailable) return true;
            if (!commandBoundaryFailed) { commandBoundaryFailed = true; ResetMapState(); }
            return false;
        }

        private bool MaintainMultiplayerQueue(int? tick = null)
        {
            bool admitted = MultiplayerQueueAdmitted;
            if (admitted && IsMultiplayerReady) return true;
            if (admitted)
                SimulationAgreement.ReportFault(PathfindingPlugin.PluginGuid, AdmissionId, "required-command-hook-lost",
                    "Pathfinding Shift queue lost a required command hook during the multiplayer session.", tick: tick);
            else
                SimulationAgreement.ReportFault(PathfindingPlugin.PluginGuid, AdmissionId, "marked-order-without-agreement",
                    "Pathfinding received a marked Shift order without a multiplayer agreement.", tick: tick);
            return false;
        }

        private void OnTickCore(int tick)
        {
            if (!installed)
                return;

            currentTick = tick;
            bool multiplayer = IsRealMultiplayer();
            if (multiplayer && !MultiplayerQueueAdmitted) return;
            if (!MaintainCommandBoundary(tick)) return;
            if (!multiplayer && !FeatureEnabled)
                return;
            if (!runtimeTickLogged)
            {
                runtimeTickLogged = true;
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebug(log, $"RUNTIME_ACTIVE: firstTick={tick}.");
            }
            // Keep currentTick and the first runtime marker current even while idle.
            if (cohorts.Count == 0 && expectedMoveChores.Count == 0 && expectedMoveEvents.Count == 0)
                return;
            QueueWorkBuffers buffers = RentWorkBuffers();
            try
            {
                PruneExpectedMoveSignals(expectedMoveChores);
                PruneExpectedMoveSignals(expectedMoveEvents);
                ReconcileCohorts();
                CoalesceEquivalentCohorts();

                buffers.CohortIds.Clear();
                foreach (long cohortId in cohorts.Keys)
                    buffers.CohortIds.Add(cohortId);
                buffers.CohortIds.Sort((left, right) => CompareCohorts(cohorts[left], cohorts[right]));
                for (int index = 0; index < buffers.CohortIds.Count; index++)
                    ProcessCohort(buffers.CohortIds[index]);
            }
            finally
            {
                buffers.Clear();
                workBufferPool.Push(buffers);
            }
        }

        private void ProcessCohort(long cohortId)
        {
            if (!cohorts.TryGetValue(cohortId, out TribeQueueState state) ||
                state.BoundTribeId <= 0 ||
                !TryGetMatchingAliveTribe(
                    state.BoundTribeId,
                    state.TribeGlobalId,
                    state.OwnerPlayerId,
                    out GameTribe* tribe))
                return;
            int tribeId = state.BoundTribeId;
            // Do not dequeue an order while a member is still in a non-interruptible transition.
            foreach (var member in state.Members)
                if (TryGetLivingUnit(member, out GameUnit* actor) &&
                    UnitCommandPathAPI.Runtime?.IsClimbingForQueue(actor) == true) return;

            if (state.ExternalAttack != null)
            {
                if (!IsTargetAlive(state.ExternalAttack))
                {
                    state.CompleteExternalAttack();
                }
                else if (state.ExternalAttackNeedsRedispatch)
                {
                    if (!EnsureDedicatedTribe(state, ref tribeId, ref tribe))
                        return;
                    QueuedDispatchResult outcome = Dispatch(tribeId, state.ExternalAttack);
                    if (outcome == QueuedDispatchResult.Refused)
                    {
                        Shared.CrashBreadcrumbDiagnostics.Record(
                            "ShiftQueuePredecessorRedispatchFailure",
                            tribeId,
                            (int)state.ExternalAttack.Kind,
                            currentTick,
                            outcome: -1);
                        if (loggedPredecessorRedispatchFailures.Add(cohortId) &&
                            ShouldLogUnexpectedOnce("ShiftQueuePredecessorRedispatchFailure"))
                        {
                            Shared.DebugLogHelper.LogWarningLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/ProcessCohort", $"PREDECESSOR_REDISPATCH_FAILED: tribeId={tribeId}, " +
                                $"command={state.ExternalAttack}; retrying.");
                        }
                        return;
                    }
                    loggedPredecessorRedispatchFailures.Remove(cohortId);
                    if (outcome == QueuedDispatchResult.Excluded)
                        state.CompleteExternalAttack();
                    else
                    {
                        state.MarkExternalAttackRedispatched();
                        return;
                    }
                }
                else
                {
                    return;
                }
            }

            if (state.WaitForVanillaMovement)
            {
                state.UpdateVanillaVisualProgress(ReadMovementWaypointIndex(tribe));
                if (!HasCompletedMovementSequence(state, tribe))
                    return;

                state.WaitForVanillaMovement = false;
                state.CompleteVanillaVisuals();
            }

            if (state.Active != null)
            {
                if (state.Active.IsAttack && !IsTargetAlive(state.Active))
                    state.CompleteActive();
            }

            if (state.Active != null)
            {
                if (!EnsureDedicatedTribe(state, ref tribeId, ref tribe))
                    return;
                if (state.ActiveNeedsRedispatch)
                {
                    if (state.Active.IsAttack && !IsTargetAlive(state.Active))
                        state.CompleteActive();
                    else if (Dispatch(tribeId, state.Active) == QueuedDispatchResult.UnconfirmedOrAccepted)
                    {
                        state.MarkActiveRedispatched();
                        return;
                    }
                    else
                    {
                        LogCommandFailureOnce(
                            "ShiftQueueRedispatchFailure",
                            "REDISPATCH_FAILED",
                            tribeId,
                            state.Active,
                            "skipping");
                        state.CompleteActive();
                    }
                }

                if (state.Active != null)
                {
                    bool complete = state.Active.Kind == QueueCommandKind.Move
                        ? HasCompletedMovementSequence(state, tribe)
                        : !IsTargetAlive(state.Active);
                    if (!complete)
                        return;

                    state.CompleteActive();
                }
            }

            if (state.PendingCount != 0 && !EnsureDedicatedTribe(state, ref tribeId, ref tribe))
                return;

            while (state.TryActivateNext(out QueueCommand command))
            {
                if (command.IsAttack && !IsTargetAlive(command))
                {
                    state.CompleteActive();
                    continue;
                }

                if (Dispatch(tribeId, command) == QueuedDispatchResult.UnconfirmedOrAccepted)
                    return;

                LogCommandFailureOnce(
                    "ShiftQueueDispatchFailure",
                    "DISPATCH_FAILED",
                    tribeId,
                    command,
                    "skipping");
                state.CompleteActive();
            }

            if (state.IsEmpty)
                RemoveCohort(cohortId);
        }

        private static bool HasCompletedMovementSequence(TribeQueueState state, GameTribe* tribe)
        {
            // Vanilla advances recorded waypoints only while its patrol mode is active.
            // An individually dispatched move may leave unused slots in the tribe.
            return (ReadMovementMode(tribe) == (short)TribePatrolMode.None || ReadMovementWaypointCount(tribe) == 0) &&
                !HasIndividualMovement(state);
        }

        private static bool HasIndividualMovement(TribeQueueState state)
        {
            UnitCommandTraversalProvider traversal = UnitCommandPathAPI.Traversal;
            // The common group mover (118E00) starts per-unit paths without
            // publishing native tribe waypoint bookkeeping. Check our own members.
            var members = state.Members;
            for (int i = 0; i < members.Count; i++)
            {
                QueueUnitIdentity member = members[i];
                if (!TryGetLivingUnit(member, out GameUnit* unit) || unit->r_TribeId != state.BoundTribeId) continue;
                if (UnitCommandPathAPI.Runtime?.IsClimbingForQueue(unit) == true ||
                    traversal?.HasPendingUnit(member.UnitId, member.GlobalId) == true || IsNativeMoveInProgress(in *unit))
                    return true;
            }
            return false;
        }

        private static bool IsNativeMoveInProgress(in GameUnit unit)
        {
            if (unit.r_AI_LastIssuedTribeCommand != (ushort)TribeAICommand.MoveHerePosition) return false;
            if (unit.r_PathPlanStateBitFlags != 0 && unit.r_CurrentPathPlanIndex < unit.r_PathPlanLength) return true;

            // 1855A0 consumes the last direction before moving to its tile. Only the
            // live walking states (2 and 4) continue processing that step.
            if (unit.r_PathPlanStateBitFlags is 2 or 4 &&
                (unit.r_MovementSubstep < SettledMovementSubstep ||
                 unit.r_NextTilePositionX2 != unit.r_CurrentTilePositionX ||
                 unit.r_NextTilePositionY2 != unit.r_CurrentTilePositionY)) return true;

            // The Assassin state machine suspends ordinary stepping until the climb ends.
            return unit.r_UnitChimp == eChimps.CHIMP_TYPE_ARAB_ASSASIN &&
                AssassinClimbCancellationPolicy.IsClimbingState(unit.r_AIState);
        }

        // A direct order may arrive with Shift disabled. Reuse the native command
        // executor and its verified subset split without appending a Shift waypoint.
        private void DispatchLandedAttack(int tribeId, QueueCommand command, List<QueueUnitIdentity> members)
        {
            if (!installed || internalDispatch || !TryGetAliveTribe(tribeId, out GameTribe* tribe) ||
                !IsTargetAlive(command)) return;
            var subset = new TribeQueueState(tribe->r_GlobalId, MaximumPendingCommands, members,
                tribe->r_PlayerIdOwner, 0, tribeId);
            if (!EnsureDedicatedTribe(subset, ref tribeId, ref tribe)) return;
            if (Dispatch(tribeId, command, landed: true) != QueuedDispatchResult.UnconfirmedOrAccepted) return;
            foreach (var member in members)
                if (unitToCohort.TryGetValue(member, out long key) && cohorts.TryGetValue(key, out var state))
                {
                    state.WaitForVanillaMovement = false;
                    state.ExternalAttack = command;
                }
        }

        private QueuedDispatchResult Dispatch(int tribeId, QueueCommand command, bool landed = false)
        {
            bool issued;
            internalDispatch = true;
            dispatchingAttack = command.IsAttack ? command : null;
            dispatchingAttackTribe = tribeId;
            dispatchingAttackExcluded = false;
            try
            {
                switch (command.Kind)
                {
                    case QueueCommandKind.Move:
                        using (new FormationMoveSupport.SourceScope("shift-queue"))
                            issued = UnitCommandPathAPI.Runtime.IssueQueuedMove(
                                tribeId, command.Argument1, command.Argument2, (TribeMoveType)command.Argument3);
                        break;
                    case QueueCommandKind.AttackUnit:
                        issued = GameTribeManagerAPI.Instance.AttackUnitEx(
                            tribeId,
                            command.Argument1,
                            command.Argument2);
                        break;
                    case QueueCommandKind.AttackBuilding:
                        // Chore 16 can send a signed building modifier even for a normal attack.
                        issued = landed
                            ? GameTribeManagerAPI.Instance.IssueTargettedCommand(tribeId, TribeAICommand.AttackBuilding,
                                command.Argument1, command.Argument2, command.Argument3)
                            : GameTribeManagerAPI.Instance.AttackBuildingEx(tribeId, command.Argument1, command.Argument2);
                        break;
                    case QueueCommandKind.ForceAttackBuilding:
                        issued = GameTribeManagerAPI.Instance.ForceAttackBuildingEx(
                            tribeId,
                            command.Argument1,
                            command.Argument2);
                        break;
                    default:
                        issued = false;
                        break;
                }
            }
            finally
            {
                internalDispatch = false;
                dispatchingAttack = null;
            }

            if (dispatchingAttackExcluded)
                return QueuedDispatchResult.Excluded;
            if (issued)
            {
                Shared.CrashBreadcrumbDiagnostics.Record(
                    "ShiftQueueDispatch",
                    tribeId,
                    (int)command.Kind,
                    currentTick);
            }
            return issued ? QueuedDispatchResult.UnconfirmedOrAccepted : QueuedDispatchResult.Refused;
        }

        private bool TryApplyQueuedCommand(int tribeId, GameTribe* tribe, QueueCommand command)
        {
            QueueWorkBuffers buffers = RentWorkBuffers();
            try
            {
                // Mode-0 is authoritative. Reconcile immediately so a Chore affects exactly
                // the units Vanilla currently placed in its serialized tribe, never stale siblings.
                ReconcileCohorts();
                List<QueueUnitIdentity> tribeMembers = buffers.Members;
                CaptureTribeMembers(tribeId, tribeMembers);
                if (tribeMembers.Count == 0)
                    return false;

                List<TribeQueueState> affected = buffers.States;
                List<QueueUnitIdentity> unqueued = buffers.OtherMembers;
                HashSet<long> seen = buffers.SeenCohorts;
                foreach (QueueUnitIdentity member in tribeMembers)
                {
                    if (unitToCohort.TryGetValue(member, out long cohortId) &&
                        cohorts.TryGetValue(cohortId, out TribeQueueState state))
                    {
                        if (seen.Add(cohortId))
                            affected.Add(state);
                    }
                    else
                    {
                        unqueued.Add(member);
                    }
                }

                affected.Sort(CompareCohorts);
                if (affected.Any(state => !state.CanEnqueue))
                    return false;

                TribeQueueState created = null;
                if (unqueued.Count != 0)
                {
                    created = CreateCohort(tribeId, tribe, unqueued);
                    if (!created.CanEnqueue)
                    {
                        RemoveCohort(created.CohortId);
                        return false;
                    }
                }

                if (created != null)
                    affected.Add(created);
                bool enqueued = QueueCohortOperations.TryEnqueueAtomically(affected, command);
                if (enqueued)
                {
                    Shared.CrashBreadcrumbDiagnostics.Record(
                        "ShiftQueueEnqueue",
                        tribeId,
                        (int)command.Kind,
                        tribeMembers.Count,
                        currentTick);
                }
                return enqueued;
            }
            finally
            {
                buffers.Clear();
                workBufferPool.Push(buffers);
            }
        }

        private TribeQueueState CreateCohort(
            int tribeId,
            GameTribe* tribe,
            List<QueueUnitIdentity> members)
        {
            long cohortId = nextCohortId++;
            TribeQueueState state = new TribeQueueState(
                tribe->r_GlobalId,
                MaximumPendingCommands,
                members,
                tribe->r_PlayerIdOwner,
                cohortId,
                tribeId);
            ushort nativeWaypointCount = ReadMovementWaypointCount(tribe);
            bool hasExternalAttack = observedAttacks.TryGetValue(tribeId, out ObservedAttack observed) &&
                observed.TribeGlobalId == tribe->r_GlobalId && IsTargetAlive(observed.Command);
            state.WaitForVanillaMovement = !hasExternalAttack && !HasCompletedMovementSequence(state, tribe);
            if (state.WaitForVanillaMovement && ReadMovementMode(tribe) != (short)TribePatrolMode.None)
                CaptureVanillaVisualSlots(state, tribe, nativeWaypointCount);
            if (hasExternalAttack)
                state.ExternalAttack = observed.Command;
            cohorts.Add(cohortId, state);
            foreach (QueueUnitIdentity member in members)
                unitToCohort[member] = cohortId;
            return state;
        }

        private static void CaptureVanillaVisualSlots(
            TribeQueueState state,
            GameTribe* tribe,
            ushort waypointCount)
        {
            int count = Math.Min((int)waypointCount, MaximumNativeMovementWaypoints);
            int currentWaypointIndex = ReadMovementWaypointIndex(tribe);
            short moveMode = ReadMovementMode(tribe);
            ushort* points = &tribe->r_PatrolPoint1TileX;
            for (int pointIndex = 1; pointIndex < count; pointIndex++)
            {
                QueueCommand command = new QueueCommand(
                    QueueCommandKind.Move,
                    points[pointIndex * 2],
                    points[pointIndex * 2 + 1],
                    moveMode);
                state.AddVanillaWaypoint(
                    command,
                    pointIndex,
                    completed: pointIndex < currentWaypointIndex);
            }
        }

        private void CancelQueueForPatrol(int tribeId)
        {
            observedAttacks.Remove(tribeId);
            CancelQueuesForTribeUnits(tribeId);
            expectedMoveChores.RemoveAll(signal => signal.TribeId == tribeId);
            expectedMoveEvents.RemoveAll(signal => signal.TribeId == tribeId);
        }

        private void CancelQueuesForMove(TribeIssueOrderMoveHereEventArgs args) =>
            CancelQueuesForTribeUnits(args.TribeId,
                moveExclusions: UnitCommandPathAPI.Runtime?.GetMoveQueueExclusions(args));

        // A true result requires a complete, nonempty group with explicit exclusion
        // for every member. A native success code or unobserved member cannot do that.
        private bool CancelQueuesForTribeUnits(int tribeId, bool groundAttackOnly = false,
            ManualRegionAdmissionBatch moveExclusions = null,
            TribeIssueOrderWithTargetEventArgs targetOrder = null, bool observeOnly = false,
            HashSet<QueueUnitIdentity> wallCandidates = null)
        {
            QueueWorkBuffers buffers = RentWorkBuffers();
            try
            {
                List<QueueUnitIdentity> affected = buffers.Members;
                CaptureTribeMembers(tribeId, affected, groundAttackOnly);
                int removedMembers = 0;
                int removedCohorts = 0;
                bool allExcluded = targetOrder != null && affected.Count != 0;
                foreach (QueueUnitIdentity member in affected)
                {
                    if (moveExclusions?.KeepsPreviousOrder(member.UnitId, member.GlobalId) == true)
                        continue;
                    if (wallCandidates != null)
                    {
                        if (!wallCandidates.Contains(member) || !TryGetLivingUnit(member, out GameUnit* unit) ||
                            !HasPublishedWallTarget(unit, targetOrder.TargetValue1)) continue;
                    }
                    else if (targetOrder != null)
                    {
                        QueueTargetRecipient recipient = UnitCommandPathAPI.Runtime?.GetQueueTargetRecipient(targetOrder, member) ??
                            QueueTargetRecipient.Unobserved;
                        allExcluded &= recipient == QueueTargetRecipient.Excluded;
                        if (observeOnly && !allExcluded) return false;
                        if (observeOnly || recipient != QueueTargetRecipient.Accepted) continue;
                    }
                    if (!unitToCohort.TryGetValue(member, out long cohortId) ||
                        !cohorts.TryGetValue(cohortId, out TribeQueueState state))
                        continue;
                    unitToCohort.Remove(member);
                    state.RemoveMember(member);
                    removedMembers++;
                    if (state.Members.Count == 0)
                    {
                        cohorts.Remove(cohortId);
                        removedCohorts++;
                        loggedPredecessorRedispatchFailures.Remove(cohortId);
                        loggedIsolationFailures.Remove(cohortId);
                    }
                }
                if (removedMembers != 0)
                {
                    Shared.CrashBreadcrumbDiagnostics.Record(
                        "ShiftQueueCancel",
                        tribeId,
                        removedMembers,
                        removedCohorts,
                        currentTick);
                }
                return allExcluded;
            }
            finally
            {
                buffers.Clear();
                workBufferPool.Push(buffers);
            }
        }

        private void ReconcileCohorts()
        {
            QueueWorkBuffers buffers = RentWorkBuffers();
            try
            {
                buffers.CohortIds.Clear();
                buffers.CohortIds.AddRange(cohorts.Keys);
                buffers.CohortIds.Sort();
                foreach (long cohortId in buffers.CohortIds)
                {
                    if (!cohorts.TryGetValue(cohortId, out TribeQueueState state))
                        continue;
                    buffers.ClearBranches();
                    SortedDictionary<int, List<QueueUnitIdentity>> branches = buffers.Branches;
                    buffers.Members.Clear();
                    buffers.Members.AddRange(state.Members);
                    foreach (QueueUnitIdentity member in buffers.Members)
                    {
                        if (!TryGetLivingUnit(member, out GameUnit* unit))
                        {
                            unitToCohort.Remove(member);
                            continue;
                        }
                        int memberTribeId = unit->r_TribeId;
                        if (!branches.TryGetValue(memberTribeId, out List<QueueUnitIdentity> branch))
                        {
                            branch = buffers.RentBranch();
                            branches.Add(memberTribeId, branch);
                        }
                        branch.Add(member);
                    }

                    if (branches.Count == 0)
                    {
                        RemoveCohort(cohortId);
                        continue;
                    }

                    bool first = true;
                    foreach (KeyValuePair<int, List<QueueUnitIdentity>> branch in branches)
                    {
                        branch.Value.Sort(QueueUnitIdentity.Compare);
                        uint tribeGlobalId = 0;
                        if (branch.Key > 0 && TryGetAliveTribe(branch.Key, out GameTribe* branchTribe) &&
                            branchTribe->r_PlayerIdOwner == state.OwnerPlayerId)
                            tribeGlobalId = branchTribe->r_GlobalId;

                        if (first)
                        {
                            first = false;
                            state.ReplaceMembers(branch.Value);
                            state.RebindTribe(branch.Key, tribeGlobalId);
                            foreach (QueueUnitIdentity member in branch.Value)
                                unitToCohort[member] = state.CohortId;
                        }
                        else
                        {
                            long branchId = nextCohortId++;
                            TribeQueueState clone = state.CloneForBranch(
                                branchId, branch.Key, tribeGlobalId, branch.Value);
                            cohorts.Add(branchId, clone);
                            foreach (QueueUnitIdentity member in branch.Value)
                                unitToCohort[member] = branchId;
                        }
                    }

                    if (branches.Count > 1)
                        RecordQueueTopology("ShiftQueueSplit", state);
                }
            }
            finally
            {
                buffers.Clear();
                workBufferPool.Push(buffers);
            }
        }

        private bool EnsureDedicatedTribe(
            TribeQueueState state,
            ref int tribeId,
            ref GameTribe* tribe)
        {
            QueueWorkBuffers buffers = RentWorkBuffers();
            try
            {
                foreach (QueueUnitIdentity member in state.Members)
                {
                    if (!TryGetLivingUnit(member, out GameUnit* unit) || unit->r_TribeId != tribeId)
                        return false;
                }

                if (tribe->r_UnitsInGroup == state.Members.Count)
                    return true;

                int originalTribeId = tribeId;
                TribeStance stance = tribe->r_TribeStance;
                long createdValue = GameTribeManagerAPI.Instance.Create(state.OwnerPlayerId, false);
                if (createdValue <= 0 || createdValue > int.MaxValue)
                {
                    LogIsolationFailure(state, $"create returned {createdValue}");
                    return false;
                }
                int newTribeId = unchecked((int)createdValue);
                if (!TryGetAliveTribe(newTribeId, out GameTribe* newTribe))
                {
                    LogIsolationFailure(state, $"created tribe {newTribeId} is unavailable");
                    return false;
                }
                newTribe->r_TribeStance = stance;

                List<QueueUnitIdentity> moved = buffers.OtherMembers;
                // Constructor and ReplaceMembers keep this list sorted by UnitId/GlobalId.
                buffers.Members.AddRange(state.Members);
                foreach (QueueUnitIdentity member in buffers.Members)
                {
                    if (!TryUnassignUnit(member, originalTribeId) ||
                        !GameTribeManagerAPI.Instance.AssignUnit(newTribeId, member.UnitId) ||
                        !TryGetLivingUnit(member, out GameUnit* unit) || unit->r_TribeId != newTribeId)
                    {
                        RollBackTribeSplit(moved, member, originalTribeId, newTribeId);
                        GameTribeManagerAPI.Instance.DeleteTribeSafe(newTribeId);
                        LogIsolationFailure(state, $"assignment failed for unit {member.UnitId}");
                        return false;
                    }
                    moved.Add(member);
                }

                tribeId = newTribeId;
                tribe = newTribe;
                state.RebindTribe(newTribeId, newTribe->r_GlobalId);
                loggedIsolationFailures.Remove(state.CohortId);
                RecordQueueTopology("ShiftQueueIsolate", state);
                return true;
            }
            finally
            {
                buffers.Clear();
                workBufferPool.Push(buffers);
            }
        }

        private void LogIsolationFailure(TribeQueueState state, string reason)
        {
            Shared.CrashBreadcrumbDiagnostics.Record(
                "ShiftQueueIsolationRetry",
                state.BoundTribeId,
                state.Members.Count,
                currentTick,
                outcome: -1);
            if (loggedIsolationFailures.Add(state.CohortId) &&
                ShouldLogUnexpectedOnce("ShiftQueueIsolationRetry"))
            {
                Shared.DebugLogHelper.LogWarningLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/LogIsolationFailure", $"COHORT_ISOLATION_RETRY: cohort={state.CohortId}, " +
                    $"tribeId={state.BoundTribeId}, reason={reason}.");
            }
        }

        private void RollBackTribeSplit(
            List<QueueUnitIdentity> moved,
            QueueUnitIdentity failed,
            int originalTribeId,
            int newTribeId)
        {
            if (TryGetLivingUnit(failed, out GameUnit* failedUnit) && failedUnit->r_TribeId == 0)
                GameTribeManagerAPI.Instance.AssignUnit(originalTribeId, failed.UnitId);
            for (int index = moved.Count - 1; index >= 0; index--)
            {
                QueueUnitIdentity member = moved[index];
                if (TryGetLivingUnit(member, out GameUnit* unit) && unit->r_TribeId == newTribeId &&
                    !TryUnassignUnit(member, newTribeId))
                {
                    Shared.CrashBreadcrumbDiagnostics.Record(
                        "ShiftQueueRollbackFailure",
                        member.UnitId,
                        newTribeId,
                        currentTick,
                        outcome: -1);
                    if (ShouldLogUnexpectedOnce("ShiftQueueRollbackFailure"))
                    {
                        Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/RollBackTribeSplit", $"Queue rollback could not unassign unitId={member.UnitId} from tribeId={newTribeId}. " +
                            "Further occurrences are aggregated by crash diagnostics.");
                    }
                    continue;
                }
                GameTribeManagerAPI.Instance.AssignUnit(originalTribeId, member.UnitId);
            }
        }

        private bool TryUnassignUnit(QueueUnitIdentity member, int tribeId)
        {
            if (!TryGetLivingUnit(member, out GameUnit* unit) || unit->r_TribeId != tribeId)
                return false;

            // The Script Extender wrapper uses the validated native argument order.
            if (!GameTribeManagerAPI.Instance.UnassignUnit(tribeId, member.UnitId))
                return false;

            return TryGetLivingUnit(member, out unit) && unit->r_TribeId != tribeId;
        }

        private void CoalesceEquivalentCohorts()
        {
            QueueWorkBuffers buffers = RentWorkBuffers();
            try
            {
                Dictionary<int, List<TribeQueueState>> byTribe = buffers.ByTribe;
                foreach (TribeQueueState state in cohorts.Values)
                {
                    if (!byTribe.TryGetValue(state.BoundTribeId, out List<TribeQueueState> states))
                    {
                        states = buffers.RentStates();
                        byTribe.Add(state.BoundTribeId, states);
                    }
                    states.Add(state);
                }

                List<int> tribeIds = buffers.TribeIds;
                tribeIds.AddRange(byTribe.Keys);
                tribeIds.Sort();
                foreach (int groupedTribeId in tribeIds)
                {
                    List<TribeQueueState> ordered = byTribe[groupedTribeId];
                    if (ordered.Count < 2)
                        continue;
                    ordered.Sort(CompareCohorts);
                    for (int leftIndex = 0; leftIndex < ordered.Count; leftIndex++)
                    {
                        TribeQueueState left = ordered[leftIndex];
                        if (!cohorts.ContainsKey(left.CohortId))
                            continue;
                        for (int rightIndex = leftIndex + 1; rightIndex < ordered.Count; rightIndex++)
                        {
                            TribeQueueState right = ordered[rightIndex];
                            if (!cohorts.ContainsKey(right.CohortId) ||
                                !HaveEquivalentExecutionState(left, right))
                                continue;
                            List<QueueUnitIdentity> merged = buffers.Members;
                            merged.Clear();
                            buffers.SeenMembers.Clear();
                            foreach (QueueUnitIdentity member in left.Members)
                                if (buffers.SeenMembers.Add(member)) merged.Add(member);
                            foreach (QueueUnitIdentity member in right.Members)
                                if (buffers.SeenMembers.Add(member)) merged.Add(member);
                            merged.Sort(QueueUnitIdentity.Compare);
                            left.ReplaceMembers(merged);
                            foreach (QueueUnitIdentity member in right.Members)
                                unitToCohort[member] = left.CohortId;
                            cohorts.Remove(right.CohortId);
                            loggedPredecessorRedispatchFailures.Remove(right.CohortId);
                            loggedIsolationFailures.Remove(right.CohortId);
                            RecordQueueTopology("ShiftQueueCoalesce", left);
                        }
                    }
                }
            }
            finally
            {
                buffers.Clear();
                workBufferPool.Push(buffers);
            }
        }

        private QueueWorkBuffers RentWorkBuffers() =>
            workBufferPool.Count == 0 ? new QueueWorkBuffers() : workBufferPool.Pop();

        // Workspaces never escape a call. Nested work borrows another instance; persistent
        // cohort members are copied by TribeQueueState, never backed by these scratch lists.
        private sealed class QueueWorkBuffers
        {
            internal readonly List<long> CohortIds = new List<long>();
            internal readonly List<int> TribeIds = new List<int>();
            internal readonly List<QueueUnitIdentity> Members = new List<QueueUnitIdentity>();
            internal readonly List<QueueUnitIdentity> OtherMembers = new List<QueueUnitIdentity>();
            internal readonly List<TribeQueueState> States = new List<TribeQueueState>();
            internal readonly HashSet<long> SeenCohorts = new HashSet<long>();
            internal readonly HashSet<QueueUnitIdentity> SeenMembers = new HashSet<QueueUnitIdentity>();
            internal readonly List<QueueStopUnit> StopUnits = new List<QueueStopUnit>();
            internal readonly List<QueueStopMove> StopMoves = new List<QueueStopMove>();
            internal readonly List<(QueueStopMove Move, uint SourceGlobal)> StopMoved =
                new List<(QueueStopMove Move, uint SourceGlobal)>();
            internal readonly SortedDictionary<int, List<QueueUnitIdentity>> Branches =
                new SortedDictionary<int, List<QueueUnitIdentity>>();
            internal readonly Dictionary<int, List<TribeQueueState>> ByTribe =
                new Dictionary<int, List<TribeQueueState>>();
            private readonly Stack<List<QueueUnitIdentity>> branchPool = new Stack<List<QueueUnitIdentity>>();
            private readonly Stack<List<TribeQueueState>> statePool = new Stack<List<TribeQueueState>>();

            internal List<QueueUnitIdentity> RentBranch() =>
                branchPool.Count == 0 ? new List<QueueUnitIdentity>() : branchPool.Pop();
            internal List<TribeQueueState> RentStates() =>
                statePool.Count == 0 ? new List<TribeQueueState>() : statePool.Pop();

            internal void ClearBranches()
            {
                foreach (List<QueueUnitIdentity> branch in Branches.Values)
                {
                    branch.Clear();
                    branchPool.Push(branch);
                }
                Branches.Clear();
            }

            internal void Clear()
            {
                ClearBranches();
                foreach (List<TribeQueueState> states in ByTribe.Values)
                {
                    states.Clear();
                    statePool.Push(states);
                }
                ByTribe.Clear();
                CohortIds.Clear();
                TribeIds.Clear();
                Members.Clear();
                OtherMembers.Clear();
                States.Clear();
                SeenCohorts.Clear();
                SeenMembers.Clear();
                StopUnits.Clear();
                StopMoves.Clear();
                StopMoved.Clear();
            }
        }

        private static bool HaveEquivalentExecutionState(TribeQueueState left, TribeQueueState right)
        {
            if (left.OwnerPlayerId != right.OwnerPlayerId ||
                left.WaitForVanillaMovement != right.WaitForVanillaMovement ||
                left.ActiveNeedsRedispatch != right.ActiveNeedsRedispatch ||
                left.ExternalAttackNeedsRedispatch != right.ExternalAttackNeedsRedispatch ||
                !SameCommand(left.Active, right.Active) ||
                !SameCommand(left.ExternalAttack, right.ExternalAttack))
                return false;
            if (!left.HasSamePendingCommands(right))
                return false;
            return left.CurrentVisualPageNumber == right.CurrentVisualPageNumber &&
                left.OutstandingVisualCount == right.OutstandingVisualCount &&
                HaveEquivalentVisualState(left, right);
        }

        private static bool HaveEquivalentVisualState(TribeQueueState left, TribeQueueState right)
        {
            if (left.VisualPages.Count != right.VisualPages.Count)
                return false;
            for (int pageIndex = 0; pageIndex < left.VisualPages.Count; pageIndex++)
            {
                QueueVisualPage leftPage = left.VisualPages[pageIndex];
                QueueVisualPage rightPage = right.VisualPages[pageIndex];
                if (leftPage.PageNumber != rightPage.PageNumber || leftPage.Slots.Count != rightPage.Slots.Count)
                    return false;
                for (int slotIndex = 0; slotIndex < leftPage.Slots.Count; slotIndex++)
                {
                    QueueVisualSlot leftSlot = leftPage.Slots[slotIndex];
                    QueueVisualSlot rightSlot = rightPage.Slots[slotIndex];
                    if (leftSlot.Ordinal != rightSlot.Ordinal || leftSlot.Completed != rightSlot.Completed ||
                        !SameCommand(leftSlot.Command, rightSlot.Command))
                        return false;
                }
            }
            return true;
        }

        private static bool SameCommand(QueueCommand left, QueueCommand right) =>
            ReferenceEquals(left, right) || (left != null && left.HasSamePayload(right));

        private void RemoveCohort(long cohortId)
        {
            if (!cohorts.TryGetValue(cohortId, out TribeQueueState state))
                return;
            foreach (QueueUnitIdentity member in state.Members)
            {
                if (unitToCohort.TryGetValue(member, out long mapped) && mapped == cohortId)
                    unitToCohort.Remove(member);
            }
            cohorts.Remove(cohortId);
            loggedPredecessorRedispatchFailures.Remove(cohortId);
            loggedIsolationFailures.Remove(cohortId);
        }

        private bool HasQueuedUnitInTribe(int tribeId)
        {
            foreach (TribeQueueState state in cohorts.Values)
            {
                if (state.BoundTribeId == tribeId)
                    return true;
            }
            return false;
        }

        private static bool TryGetLivingUnit(QueueUnitIdentity identity, out GameUnit* unit)
        {
            unit = null;
            return GameUnitManagerAPI.Instance.IsValidId(identity.UnitId) &&
                APIShared.UnitAccess.TryGetById(identity.UnitId, out unit, out _) && unit != null &&
                APIShared.UnitAccess.IsReallyAlive(unit) && unit->r_GlobalId == identity.GlobalId;
        }

        private bool TryConsumeExpectedMoveSignal(
            List<RuntimeExpectedMove> signals,
            int tribeId,
            QueueCommand command)
        {
            if (signals.Count == 0 || !Shared.MissionEvents.TryGetCurrentMapTick(out currentTick)) return false;
            PruneExpectedMoveSignals(signals);
            for (int index = 0; index < signals.Count; index++)
            {
                if (signals[index].TribeId == tribeId && signals[index].Command.HasSamePayload(command))
                {
                    signals.RemoveAt(index);
                    return true;
                }
            }
            return false;
        }

        private void PruneExpectedMoveSignals(List<RuntimeExpectedMove> signals)
        {
            if (signals.Count == 0 || !Shared.MissionEvents.TryGetCurrentMapTick(out currentTick)) return;
            for (int index = signals.Count - 1; index >= 0; index--)
            {
                if (unchecked(currentTick - signals[index].ExpiresAfterTick) > 0)
                    signals.RemoveAt(index);
            }
        }

        private void RecordQueueTopology(string operation, TribeQueueState state)
        {
            Shared.CrashBreadcrumbDiagnostics.Record(
                operation,
                state.BoundTribeId,
                state.Members.Count,
                state.PendingCount,
                currentTick);
        }

        private void LogCommandFailureOnce(
            string diagnosticOperation,
            string logCode,
            int tribeId,
            QueueCommand command,
            string disposition)
        {
            Shared.CrashBreadcrumbDiagnostics.Record(
                diagnosticOperation,
                tribeId,
                command == null ? -1 : (int)command.Kind,
                currentTick,
                outcome: -1);
            if (!ShouldLogUnexpectedOnce(diagnosticOperation))
                return;

            Shared.DebugLogHelper.LogWarningLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/LogCommandFailureOnce", $"{logCode}: tribeId={tribeId}, command={command}; {disposition}. " +
                "Further occurrences are aggregated by crash diagnostics.");
        }

        private bool ShouldLogUnexpectedOnce(string signature)
        {
            string normalized = signature ?? string.Empty;
            bool firstOccurrence;
            lock (unexpectedFailureLogRoot)
                firstOccurrence = loggedUnexpectedFailures.Add(normalized);

            // Keep the diagnostic signature even though BepInEx logging has its own
            // rate limit that also works when crash diagnostics are disabled.
            Shared.CrashBreadcrumbDiagnostics.ShouldLogUnexpected(normalized);
            return firstOccurrence;
        }

        private static int CompareCohorts(TribeQueueState left, TribeQueueState right)
        {
            int owner = left.OwnerPlayerId.CompareTo(right.OwnerPlayerId);
            if (owner != 0) return owner;
            int unit = left.SmallestUnitId.CompareTo(right.SmallestUnitId);
            if (unit != 0) return unit;
            int global = left.SmallestGlobalId.CompareTo(right.SmallestGlobalId);
            return global != 0 ? global : left.CohortId.CompareTo(right.CohortId);
        }

        private static void CaptureTribeMembers(int tribeId, List<QueueUnitIdentity> members, bool groundAttackOnly = false)
        {
            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            for (int spanIndex = 0; spanIndex < units.Length; spanIndex++)
            {
                ref GameUnit unit = ref units[spanIndex];
                if (unit.r_TribeId != tribeId || !(groundAttackOnly
                    ? NativeGroundAttackAdmission.CanReceive(in unit)
                    : APIShared.UnitAccess.IsReallyAlive(in unit)))
                    continue;
                int unitId = spanIndex + 1;
                members.Add(new QueueUnitIdentity(unitId, unit.r_GlobalId));
            }
        }

        private bool IsLocalSelectedTribe(int tribeId, out GameTribe* tribe)
        {
            tribe = null;
            if (!GameTribeManagerAPI.Instance.IsValidId(tribeId) ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out tribe) ||
                tribe == null || tribe->r_AliveState != AliveState.IsAlive ||
                !ManualCommandOwner.Is(tribe->r_PlayerIdOwner) ||
                tribe->r_PlayerIdOwner != GamePlayerManagerAPI.Instance.GetLocalPlayerId())
            {
                return false;
            }

            int localPlayerId = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            if (localPlayerId < 1 || localPlayerId > 8)
                return false;
            if (!LocalSelectionSnapshot.TryCapture(localPlayerId, out APIShared.LocalSelectionSnapshot selectedUnits))
                return false;
            for (int index = 0; index < selectedUnits.Count; index++)
            {
                int unitId = selectedUnits[index].UnitId;
                if (!GameUnitManagerAPI.Instance.IsValidId(unitId) ||
                    !APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                    unit == null)
                {
                    continue;
                }

                if (APIShared.UnitAccess.IsReallyAlive(unit) && unit->r_TribeId == tribeId)
                    return true;
            }
            return false;
        }

        private static HookTransactionOptions CreateTransactionOptions() =>
            new HookTransactionOptions
            {
                Backend = HookInstallPhase.Backend(),
                FailureMode = TransactionFailureMode.RollbackAndThrow,
                // This runtime is process-rooted; startup never tears these hooks down.
                OwnsHooks = false,
                // Published through Shared.NativePatchGuard.Commit after the span check.
                InstallOnCommit = false
            };

        private static bool TryGetAliveTribe(int tribeId, out GameTribe* tribe)
        {
            tribe = null;
            return GameTribeManagerAPI.Instance.IsValidId(tribeId) &&
                GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out tribe) &&
                tribe != null &&
                tribe->r_AliveState == AliveState.IsAlive;
        }

        // AI-controlled: a valid owner whose orders are not player-issued. In the map editor the user
        // commands AI-owned players as well (ManualCommandOwner), so their Shift orders use the queue.
        private static bool IsAiOwnedAliveTribe(int tribeId) =>
            TryGetAliveTribe(tribeId, out GameTribe* tribe) &&
            GamePlayerManagerAPI.Instance.IsPlayerIdValid(tribe->r_PlayerIdOwner) &&
            !ManualCommandOwner.Is(tribe->r_PlayerIdOwner);

        private static bool TryGetMatchingAliveTribe(
            int tribeId,
            uint expectedGlobalId,
            int expectedOwnerPlayerId,
            out GameTribe* tribe)
        {
            tribe = null;
            return GameTribeManagerAPI.Instance.IsValidId(tribeId) &&
                GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out tribe) &&
                tribe != null &&
                tribe->r_AliveState == AliveState.IsAlive &&
                tribe->r_GlobalId == expectedGlobalId &&
                tribe->r_PlayerIdOwner == expectedOwnerPlayerId;
        }

        private static bool IsTargetAlive(QueueCommand command)
        {
            if (command == null || !command.IsAttack)
                return false;

            if (command.Kind == QueueCommandKind.AttackUnit)
            {
                if (!GameUnitManagerAPI.Instance.IsValidId(command.Argument1) ||
                    !APIShared.UnitAccess.TryGetById(command.Argument1, out GameUnit* unit, out _) ||
                    unit == null)
                {
                    return false;
                }
                return APIShared.UnitAccess.IsReallyAlive(unit) &&
                    unit->r_GlobalId == unchecked((uint)command.Argument2) &&
                    unit->r_CurrentHealth != 0;
            }

            if (!APIShared.BuildingAccess.TryGetById(command.Argument1, out GameBuilding* building, out _) ||
                building == null)
            {
                return false;
            }
            return building->r_AliveState == AliveState.IsAlive &&
                building->r_GlobalId == unchecked((uint)command.Argument2) &&
                building->r_CurrentHealth > 0;
        }

        private static ushort ReadMovementWaypointCount(GameTribe* tribe) =>
            *(ushort*)((byte*)tribe + MovementWaypointCountOffset);

        private static ushort ReadMovementWaypointIndex(GameTribe* tribe) =>
            *(ushort*)((byte*)tribe + MovementWaypointIndexOffset);

        private static short ReadMovementMode(GameTribe* tribe) =>
            *(short*)((byte*)tribe + MovementModeOffset);

        private static bool IsShiftPressed() =>
            EditorDirector.instance != null && EditorDirector.instance.shiftPressed;

        private bool IsRealMultiplayer()
        {
            bool realMultiplayer = GameModeHelper.Capture().IsRealMultiplayer;
            if (lastRealMultiplayerMode != realMultiplayer)
            {
                lastRealMultiplayerMode = realMultiplayer;
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                {
                    // Keep captures inside the enabled scope; otherwise the compiler can allocate them before the guard.
                    var diagnosticRealMultiplayer = @realMultiplayer;
                    Shared.DebugLogHelper.LogDebugLimited(log, "Pathfinding/ExtendedShiftCommandQueueRuntime/IsRealMultiplayer", () => $"Extended Shift queue mode: realMultiplayer={diagnosticRealMultiplayer}, " +
                            $"synchronizedQueueing={(diagnosticRealMultiplayer && MultiplayerQueueAdmitted)}.");
                }
            }
            return realMultiplayer;
        }

        private sealed class ObservedAttack
        {
            public ObservedAttack(uint tribeGlobalId, QueueCommand command)
            {
                TribeGlobalId = tribeGlobalId;
                Command = command;
            }

            public uint TribeGlobalId { get; }
            public QueueCommand Command { get; }
        }

        private sealed class RuntimeExpectedMove
        {
            public RuntimeExpectedMove(int tribeId, QueueCommand command, int expiresAfterTick)
            {
                TribeId = tribeId;
                Command = command;
                ExpiresAfterTick = expiresAfterTick;
            }

            public int TribeId { get; }
            public QueueCommand Command { get; }
            public int ExpiresAfterTick { get; }
        }

        private sealed class PendingTribeSource
        {
            public PendingTribeSource(
                int sourceTribeId,
                uint sourceTribeGlobalId,
                uint targetTribeGlobalId,
                Dictionary<int, uint> memberGlobalIds)
            {
                SourceTribeId = sourceTribeId;
                SourceTribeGlobalId = sourceTribeGlobalId;
                TargetTribeGlobalId = targetTribeGlobalId;
                MemberGlobalIds = memberGlobalIds;
            }

            public int SourceTribeId { get; }
            public uint SourceTribeGlobalId { get; }
            public uint TargetTribeGlobalId { get; }
            public Dictionary<int, uint> MemberGlobalIds { get; }
        }

    }
}
