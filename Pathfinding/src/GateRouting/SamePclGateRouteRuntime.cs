using APIShared.GateRouting.Native;
using static APIShared.GateRouting.Native.GateRoutingNativeHooks;
using BepInEx.Logging;
using APIShared;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Core.Memory;
using RedBird.X64.Assembly;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pathfinding.GateRouting
{
    internal readonly struct SamePclCoverageSnapshot
    {
        internal SamePclCoverageSnapshot(bool installed, bool ownerConflict, long queries,
            long preserved, long rejectedEdges, long successWithRejectedEdges, long negativeWithRejectedEdges,
            long humanSuccessWithRejectedEdges, long aiSuccessWithRejectedEdges, long attackEdges,
            long buildingEdges, long candidateEdges, long cursorCommandEdges,
            long directCursorQueries, long directCursorEdges,
            long cursorPclChecks, long cursorPclWrapperCalls,
            long cursorSamePclEligible, long cursorDifferentPcl,
            long cursorDifferentPclEligible,
            long cursorValidationRequests, long cursorResultForcedZero,
            long cursorNativeRefreshes, long cursorCacheHits,
            long cursorExactCacheHits, long cursorReferenceNoRoutes,
            long cursorProvenPolicyBlocks,
            long cursorValidationDeferrals, long cursorPolicyBlocked,
            long cursorReachable, long cursorRejectedEdges, long cursorUnitPending,
            long cursorValidationTicks,
            long cursorValidationMaxTicks,
            long missingContexts, long invalidPlayers, long unownedCandidates, long scopeMismatches,
            long slotConflicts, long poolExhaustions, long exceptions,
            long aiQueries, long aiNegativeWithRejectedEdges, long attackQueries,
            long buildingApproachQueries, long buildingConsumerQueries,
            long alternateBuildingConsumerQueries, long candidateQueries,
            long aiTacticalTargetQueries, long aiTacticalBuildingEdges,
            long aiTacticalUnitEdges, long aiTacticalFallbackEdges,
            long aiTacticalInvalidPlayers, long aiTacticalScopeConflicts,
            long aiTacticalExceptions, long cursorCommandQueries,
            long negativeWithoutRejectedEdges, long aiNegativeWithoutRejectedEdges, long incompleteSearches)
        {
            NegativeWithoutRejectedEdges = negativeWithoutRejectedEdges;
            AiNegativeWithoutRejectedEdges = aiNegativeWithoutRejectedEdges;
            IncompleteSearches = incompleteSearches;
            CursorCommandQueries = cursorCommandQueries;
            Installed = installed; OwnerConflict = ownerConflict; Queries = queries;
            Preserved = preserved; RejectedEdges = rejectedEdges; SuccessWithRejectedEdges = successWithRejectedEdges;
            NegativeWithRejectedEdges = negativeWithRejectedEdges; HumanSuccessWithRejectedEdges = humanSuccessWithRejectedEdges; AiSuccessWithRejectedEdges = aiSuccessWithRejectedEdges;
            AttackEdges = attackEdges; BuildingEdges = buildingEdges;
            CandidateEdges = candidateEdges; CursorCommandEdges = cursorCommandEdges;
            DirectCursorQueries = directCursorQueries; DirectCursorEdges = directCursorEdges;
            CursorPclChecks = cursorPclChecks; CursorNativeRefreshes = cursorNativeRefreshes;
            CursorPclWrapperCalls = cursorPclWrapperCalls;
            CursorSamePclEligible = cursorSamePclEligible;
            CursorDifferentPcl = cursorDifferentPcl;
            CursorDifferentPclEligible = cursorDifferentPclEligible;
            CursorValidationRequests = cursorValidationRequests;
            CursorResultForcedZero = cursorResultForcedZero;
            CursorCacheHits = cursorCacheHits; CursorExactCacheHits = cursorExactCacheHits;
            CursorReferenceNoRoutes = cursorReferenceNoRoutes;
            CursorProvenPolicyBlocks = cursorProvenPolicyBlocks;
            CursorValidationDeferrals = cursorValidationDeferrals;
            CursorPolicyBlocked = cursorPolicyBlocked; CursorReachable = cursorReachable;
            CursorRejectedEdges = cursorRejectedEdges;
            CursorUnitPending = cursorUnitPending; CursorValidationTicks = cursorValidationTicks;
            CursorValidationMaxTicks = cursorValidationMaxTicks;
            MissingContexts = missingContexts; InvalidPlayers = invalidPlayers; UnownedCandidates = unownedCandidates;
            ScopeMismatches = scopeMismatches; SlotConflicts = slotConflicts;
            PoolExhaustions = poolExhaustions; Exceptions = exceptions;
            AiQueries = aiQueries; AiNegativeWithRejectedEdges = aiNegativeWithRejectedEdges;
            AttackQueries = attackQueries; BuildingApproachQueries = buildingApproachQueries;
            BuildingConsumerQueries = buildingConsumerQueries;
            AlternateBuildingConsumerQueries = alternateBuildingConsumerQueries;
            CandidateQueries = candidateQueries;
            AiTacticalTargetQueries = aiTacticalTargetQueries;
            AiTacticalBuildingEdges = aiTacticalBuildingEdges;
            AiTacticalUnitEdges = aiTacticalUnitEdges;
            AiTacticalFallbackEdges = aiTacticalFallbackEdges;
            AiTacticalInvalidPlayers = aiTacticalInvalidPlayers;
            AiTacticalScopeConflicts = aiTacticalScopeConflicts;
            AiTacticalExceptions = aiTacticalExceptions;
        }
        internal bool Installed { get; }
        internal bool OwnerConflict { get; }
        internal long Queries { get; }
        internal long NegativeWithoutRejectedEdges { get; }
        internal long AiNegativeWithoutRejectedEdges { get; }
        internal long IncompleteSearches { get; }
        internal long Preserved { get; }
        internal long RejectedEdges { get; }
        internal long SuccessWithRejectedEdges { get; }
        internal long NegativeWithRejectedEdges { get; }
        internal long HumanSuccessWithRejectedEdges { get; }
        internal long AiSuccessWithRejectedEdges { get; }
        internal long AttackEdges { get; }
        internal long BuildingEdges { get; }
        internal long CandidateEdges { get; }
        internal long CursorCommandEdges { get; }
        internal long CursorCommandQueries { get; }
        internal long DirectCursorQueries { get; }
        internal long DirectCursorEdges { get; }
        internal long CursorPclChecks { get; }
        internal long CursorPclWrapperCalls { get; }
        internal long CursorSamePclEligible { get; }
        internal long CursorDifferentPcl { get; }
        internal long CursorDifferentPclEligible { get; }
        internal long CursorValidationRequests { get; }
        internal long CursorResultForcedZero { get; }
        internal long CursorNativeRefreshes { get; }
        internal long CursorCacheHits { get; }
        internal long CursorExactCacheHits { get; }
        internal long CursorReferenceNoRoutes { get; }
        internal long CursorProvenPolicyBlocks { get; }
        internal long CursorValidationDeferrals { get; }
        internal long CursorPolicyBlocked { get; }
        internal long CursorReachable { get; }
        internal long CursorRejectedEdges { get; }
        internal long CursorUnitPending { get; }
        internal long CursorValidationTicks { get; }
        internal long CursorValidationMaxTicks { get; }
        internal long MissingContexts { get; }
        internal long InvalidPlayers { get; }
        internal long UnownedCandidates { get; }
        internal long ScopeMismatches { get; }
        internal long SlotConflicts { get; }
        internal long PoolExhaustions { get; }
        internal long Exceptions { get; }
        internal long AiQueries { get; }
        internal long AiNegativeWithRejectedEdges { get; }
        internal long AttackQueries { get; }
        internal long BuildingApproachQueries { get; }
        internal long BuildingConsumerQueries { get; }
        internal long AlternateBuildingConsumerQueries { get; }
        internal long CandidateQueries { get; }
        internal long AiTacticalTargetQueries { get; }
        internal long AiTacticalBuildingEdges { get; }
        internal long AiTacticalUnitEdges { get; }
        internal long AiTacticalFallbackEdges { get; }
        internal long AiTacticalInvalidPlayers { get; }
        internal long AiTacticalScopeConflicts { get; }
        internal long AiTacticalExceptions { get; }
    }

    // Vanilla remains the only route finder. Managed detours merely bind an immutable
    // player mask for the duration of a complete query; eleven movement adapters and
    // three tactical-target adapters AND that mask into Vanilla's own edge checks
    // without changing the global grid.
    // TEMP_GATE_MIGRATION_DIAGNOSTICS: optional observers attach through the partial Diag* methods
    // implemented in SamePclGateRouteRuntime.DevDiag.cs (SERP_DEVDIAG builds only).
    internal sealed unsafe partial class SamePclGateRouteRuntime : IEnemyGatePathPolicy, IEnemyGateRoutePolicyProvider
#if SERP_DEVDIAG
        , IEnemyGateRegionPairObserver, IEnemyGateAssassinObserver, ITemporaryAssassinGateObserver
#endif
    {
        private long integrityRevision;
        internal long SupportIntegrityRevision => Interlocked.Read(ref integrityRevision);
        private long CountIntegrityError(ref long counter)
        {
            long value = Interlocked.Increment(ref counter);
            Interlocked.Increment(ref integrityRevision);
            return value;
        }
        private readonly GateRoutingNativeHooks nativeHooks;
        private const int ThreadSlotStride = 32;
        private const int NativeSnapshotPoolSize = 4;
        private static readonly long CursorRefreshInterval = Math.Max(
            1L, Stopwatch.Frequency / 5L);

        private sealed class PlayerKindSnapshot
        {
            internal static readonly PlayerKindSnapshot Empty = new PlayerKindSnapshot(new bool[9]);
            private readonly bool[] ai;
            internal PlayerKindSnapshot(bool[] values) { ai = values ?? new bool[9]; }
            internal bool IsAi(int player) => player > 0 && player < ai.Length && ai[player];
        }

        private sealed class TribePlayerSnapshot
        {
            internal static readonly TribePlayerSnapshot Empty =
                new TribePlayerSnapshot(Array.Empty<int>(), Array.Empty<uint>());
            private readonly int[] owners;
            private readonly uint[] globals;
            internal TribePlayerSnapshot(int[] values, uint[] identities)
            { owners = values ?? Array.Empty<int>(); globals = identities ?? Array.Empty<uint>(); }
            internal int Resolve(int tribeId) => tribeId > 0 && tribeId < owners.Length
                ? owners[tribeId] : -1;
            internal uint Global(int tribeId) => tribeId > 0 && tribeId < globals.Length
                ? globals[tribeId] : 0;
            // Allocation-free per-tick freshness check against the live native tribe slots.
            internal bool Matches(Span<GameTribe> tribes)
            {
                if (owners.Length != tribes.Length) return false;
                for (int tribeId = 1; tribeId < tribes.Length; tribeId++)
                    if (owners[tribeId] != tribes[tribeId].r_PlayerIdOwner ||
                        globals[tribeId] != tribes[tribeId].r_GlobalId) return false;
                return true;
            }
        }

        private sealed class NativeMaskSnapshot
        {
            internal static readonly NativeMaskSnapshot Empty = new NativeMaskSnapshot();
            internal readonly IntPtr[] PlayerMasks = new IntPtr[9];
            internal int Readers;
            internal bool Filling;
            internal ulong Fingerprint;
            private readonly IntPtr storage;
            private NativeMaskSnapshot() { }
            internal NativeMaskSnapshot(bool allocate)
            {
                if (!allocate) return;
                storage = Marshal.AllocHGlobal(checked(
                    GateRoutingNativeLayout.MaximumTileIdExclusive * 8));
            }
            internal void Fill(RouteTilePolicySnapshot source)
            {
                for (int player = 1; player <= 8; player++)
                {
                    PlayerMasks[player] = IntPtr.Zero;
                    byte[] mask = source?.DirectionMasks != null &&
                        player < source.DirectionMasks.Length ? source.DirectionMasks[player] : null;
                    if (mask == null || mask.Length !=
                        GateRoutingNativeLayout.MaximumTileIdExclusive) continue;
                    IntPtr target = IntPtr.Add(storage, checked((player - 1) * mask.Length));
                    Marshal.Copy(mask, 0, target, mask.Length);
                    PlayerMasks[player] = target;
                }
                Fingerprint = source?.TopologyFingerprint ?? 0UL;
            }
        }

        private readonly ManualLogSource log;

        private readonly IntPtr threadSlots;
        private readonly IntPtr tacticalThreadSlots;
        private readonly ScanRegion region;
        private readonly ulong libraryBase;
        private readonly object maskGate = new object();
        private readonly NativeMaskSnapshot[] maskPool;
        private volatile NativeMaskSnapshot currentMasks = NativeMaskSnapshot.Empty;
        private volatile RouteTilePolicySnapshot publishedPolicy = RouteTilePolicySnapshot.Empty;
        private readonly GateRoutePolicySource routePolicySource = new GateRoutePolicySource();
        private RouteTilePolicySnapshot pendingPolicy;
        private int policyGeneration;
        private volatile PlayerKindSnapshot playerKinds = PlayerKindSnapshot.Empty;
        private volatile TribePlayerSnapshot tribePlayers = TribePlayerSnapshot.Empty;
        private readonly bool ownerConflict;
        // APIShared publishes originals before any patch. Read them directly: a native call can
        // arrive before InstallMovement returns and before this provider can copy its results.
        private BuildingConsumerDelegate originalAlternateConsumer => nativeHooks.OriginalAlternateConsumer;
        private CandidateSearchDelegate originalCandidateSearch => nativeHooks.OriginalCandidateSearch;
        private AiTacticalTargetDelegate originalAiTacticalTarget => nativeHooks.OriginalAiTacticalTarget;
        private readonly DirectTileSearchDelegate originalDirectTileSearch;
        private long queries, preserved, rejectedEdges, successWithRejectedEdges, negativeWithRejectedEdges;
        private long negativeWithoutRejectedEdges, aiNegativeWithoutRejectedEdges, incompleteSearches;
        private long humanSuccessWithRejectedEdges, aiSuccessWithRejectedEdges, attackEdges, buildingEdges, candidateEdges;
        private long cursorCommandQueries, cursorCommandEdges, directCursorQueries, directCursorEdges;
        private long cursorPclChecks, cursorPclWrapperCalls, cursorSamePclEligible,
            cursorDifferentPcl, cursorDifferentPclEligible,
            cursorValidationRequests, cursorResultForcedZero;
        private long cursorNativeRefreshes, cursorCacheHits,
            cursorExactCacheHits, cursorReferenceNoRoutes, cursorProvenPolicyBlocks;
        private long cursorValidationDeferrals, cursorPolicyBlocked, cursorReachable,
            cursorRejectedEdges;
        private long cursorUnitPending, cursorValidationTicks, cursorValidationMaxTicks;
        private long missingContexts, invalidPlayers, unownedCandidates, scopeMismatches;
        private string invalidPlayerContext;
        internal string InvalidPlayerContext => Volatile.Read(ref invalidPlayerContext) ?? "none";
        private long slotConflicts, poolExhaustions, exceptions;
        private long aiQueries, aiNegativeWithRejectedEdges, attackQueries, buildingApproachQueries,
            buildingConsumerQueries, alternateBuildingConsumerQueries, candidateQueries;
        private long aiTacticalTargetQueries, aiTacticalBuildingEdges,
            aiTacticalUnitEdges, aiTacticalFallbackEdges, aiTacticalInvalidPlayers,
            aiTacticalScopeConflicts, aiTacticalExceptions;
        private int lastPoolExhaustionGeneration = -1;
        private readonly int[] samplePublished = new int[10];
        private readonly int[] sampleRequested = new int[10];
        private readonly int[] sampleNative = new int[10];
        private readonly int[] sampleTribe = new int[10];
        private readonly int[] sampleUsed = new int[10];
        private readonly int[] tacticalEdgeSampleState = new int[3];
        private readonly int[] tacticalEdgeSampleSource = new int[3];
        private readonly int[] tacticalEdgeSampleTarget = new int[3];
        private readonly int[] tacticalEdgeSampleDirection = new int[3];
        private readonly CursorPreviewCache cursorCache = new CursorPreviewCache(CursorRefreshInterval);
        private long cursorEpoch;
        private int cursorValidationActive;
        private int cursorSampleState, cursorSamplePlayer, cursorSampleUnit,
            cursorSampleGlobal, cursorSampleStartX, cursorSampleStartY,
            cursorSampleTargetX, cursorSampleTargetY, cursorSampleTargetTile,
            cursorSampleAllowed, cursorSampleReferenceResult, cursorSampleFilteredResult;
        private long cursorSampleFingerprint, cursorSampleRejectedEdges,
            cursorSampleElapsedTicks;
        private int cursorDecisionSampleState, cursorDecisionSamplePlayer,
            cursorDecisionSampleUnit, cursorDecisionSampleTargetPcl,
            cursorDecisionSampleSourcePcl, cursorDecisionSampleBrokerResult,
            cursorDecisionSampleFinalResult;
        private long nextPlayerRefresh;
        private int installAttempted;
        private bool hooksInstalled;

        private readonly IEnemyGatePathPolicy registeredProvider;
        private readonly DeferredGateDiagnosticErrors deferredErrors;
        private bool DetailedDiagnostics { get { bool detailed = false; DiagIsDetailed(ref detailed); return detailed; } }

        internal SamePclGateRouteRuntime(ManualLogSource log, ReadOnlySpan<byte> memory,
            ScanRegion region, ulong libraryBase, bool existingHookOwner,
            object diagnostics, GateRoutingNativeHooks nativeHooks, DeferredGateDiagnosticErrors deferredErrors = null)
        {
            this.nativeHooks = nativeHooks;
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.region = region;
            this.libraryBase = libraryBase;
            DiagInitialize(diagnostics);
            this.deferredErrors = deferredErrors;
            registeredProvider = DetailedDiagnostics ? (IEnemyGatePathPolicy)this : new FunctionalGatePolicyAdapter(this, this);
            // Traversal providers share player-neutral tiles of the currently published policy.
            Pathfinding.UnitCommands.GatePolicyNeutrality.Current = tileId => publishedPolicy.IsPlayerNeutral(tileId);
            Pathfinding.UnitCommands.GatePolicyNeutrality.CurrentMasks = () => publishedPolicy.DirectionMasks;
            ownerConflict = existingHookOwner;
            maskPool = new NativeMaskSnapshot[NativeSnapshotPoolSize];
            for (int index = 0; index < maskPool.Length; index++)
                maskPool[index] = new NativeMaskSnapshot(true);
            GateRoutingNativeLayout.ValidateMovementSites(
                memory, existingHookOwner);
            originalDirectTileSearch = Marshal.GetDelegateForFunctionPointer<DirectTileSearchDelegate>(
                new IntPtr(unchecked((long)(libraryBase +
                    (ulong)GateRoutingNativeLayout.DirectTileSearchRva))));
            threadSlots = GateNativeSearchScopes.Allocate(GateNativeSearchScopes.GenericSlotCount * ThreadSlotStride);
            tacticalThreadSlots = GateNativeSearchScopes.Allocate(GateNativeSearchScopes.TacticalSlotCount * GateNativeSearchScopes.TacticalSlotStride);
        }

        private void InstallHooks()
        {
            nativeHooks.InstallMovementWithEffectivePcl(threadSlots,tacticalThreadSlots,FilterAlternateConsumer,
                FilterCandidateSearch,FilterAiTacticalTarget,FilterDirectCursorSearch,FilterCursorPclDecision);
            hooksInstalled=true;
        }

        internal bool Installed => hooksInstalled;

        // Installs the movement hooks during plugin initialization instead of on the first non-empty
        // gate mask: that first mask arrives in the first simulation tick of a map, and installing
        // there froze the map start for ~230 ms (user decision 2026-10-20: longer game start rather
        // than map-start lags). Same single attempt as before; empty masks keep every filter on the
        // Vanilla result.
        internal void InstallHooksEagerly()
        {
            if (Installed || Interlocked.CompareExchange(ref installAttempted, 1, 0) != 0) return;
            InstallHooks();
        }

        bool IEnemyGatePathPolicy.HasPublishedMask =>
            publishedPolicy.NonEmptyPlayerMaskCount != 0;
#if SERP_DEVDIAG
        void IEnemyGateRegionPairObserver.ObserveRegionPair(int playerId,
            int sourceComponentId, int destinationComponentId, int queryMode,
            int vanillaResult, int effectiveResult, string source) =>
            DiagRegionPair(playerId, sourceComponentId,
                destinationComponentId, queryMode, vanillaResult, effectiveResult, source);
#endif

        bool IEnemyGateRoutePolicyProvider.TryCaptureRoutePolicy(int playerId,
            out IEnemyGateRoutePolicySnapshot snapshot) =>
            routePolicySource.TryCaptureRoutePolicy(playerId, out snapshot);

        bool IEnemyGatePathPolicy.IsDirectionAllowed(int playerId, int tileId, int direction) =>
            publishedPolicy.IsDirectionAllowed(playerId, tileId, direction);
        // TEMP_GATE_ROUTE_ACCEPTANCE: read-only publication identity.
        // TEMP_GATE_ROUTE_ACCEPTANCE: retains gate geometry even when all player masks are empty.
#if SERP_DEVDIAG
        private RouteTilePolicySnapshot temporaryPublishedPolicy = RouteTilePolicySnapshot.Empty;

        internal Action<RouteTilePolicySnapshot, int> TemporaryPolicyPublished;

        internal RouteTilePolicySnapshot TemporaryAcceptanceSnapshot => temporaryPublishedPolicy;
#endif

        // TEMP_MACEMEN_GATE_DIAGNOSTICS: functional publication exists in every mode.
        internal RouteTilePolicySnapshot MacemenDiagnosticSnapshot => publishedPolicy;
#if SERP_DEVDIAG
        private void NotifyTemporaryPublication(RouteTilePolicySnapshot policy, int generation)
        {
            if (!DetailedDiagnostics) return;
            temporaryPublishedPolicy = policy ?? RouteTilePolicySnapshot.Empty;
            try { TemporaryPolicyPublished?.Invoke(temporaryPublishedPolicy, generation); }
            catch (Exception error) { TemporaryGateRouteAcceptanceBridge.ReportFailure("capture-policy-publication", error); }
        }
#endif

        // TEMP_GATE_ROUTE_ACCEPTANCE: remove optional forwarding after acceptance.
#if SERP_DEVDIAG
        void ITemporaryAssassinGateObserver.ObserveAssassinStage(object token, int player, string stage, string result, string detail) =>
            DiagAssassinStage(token, player, stage, result, detail);

        void ITemporaryAssassinGateObserver.ObserveAssassinDecision(object token, int player, int from, int to, int direction,
            bool prepared, AssassinTransitionKind movement, bool allowed, int gate, uint global, string evidence) =>
            DiagAssassinDecision(token, player, from, to, direction, prepared, movement, allowed, gate, global, evidence);

        object IEnemyGateAssassinObserver.BeginAssassinSearch(int startX, int startY,
            int targetX, int targetY, int maximumNodes, int continuation, string nativeState)
        {
            object token = null;
            DiagBeginAssassinSearch(ref token, startX, startY, targetX, targetY, maximumNodes, continuation, nativeState);
            return token;
        }

        void IEnemyGateAssassinObserver.ObserveAssassinEdge(object token, int playerId,
            int fromTile, int toTile, int direction, bool climb) =>
            DiagAssassinEdge(token, playerId, fromTile, toTile, direction, climb);

        void IEnemyGateAssassinObserver.ObserveAssassinPolicyFiltering(object token, int playerId,
            long ground, long climb) =>
            DiagAssassinPolicyFiltering(token, playerId, ground, climb);

        void IEnemyGateAssassinObserver.ObserveAssassinBuildingSearch(int tribeId,
            int buildingId, int sourceRegion, int rawSearchPlayer) =>
            DiagAssassinBuildingSearch(tribeId, buildingId, sourceRegion, rawSearchPlayer);

        void IEnemyGateAssassinObserver.EndAssassinSearch(object token, int playerId,
            int vanillaResult, int effectiveResult, string outcome, bool cacheHit, int routeLength) =>
            DiagEndAssassinSearch(token, playerId, vanillaResult, effectiveResult, outcome, cacheHit, routeLength);
#endif

        int IEnemyGatePathPolicy.ResolveTribePlayer(int tribeId) =>
            tribePlayers.Resolve(tribeId);

        int IEnemyGatePathPolicy.ResolveBuildingPlayer(int rawSearchArgument, int tribeId)
            => ResolveBuildingMovementPlayer(rawSearchArgument, tribeId);

        private volatile bool buildingMapEditor;
        internal void SetBuildingMapMode(bool editor) { buildingMapEditor = editor; }

        private int ResolveBuildingMovementPlayer(int rawSearchArgument, int tribeId)
        {
            try
            {
                TribePlayerSnapshot snapshot = tribePlayers;
                int liveOwner = 0, leaderId = 0, control = -1, planning = 0;
                uint liveGlobal = 0, leaderGlobal = 0;
                if (tribeId > 0 && GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null)
                {
                    liveOwner = tribe->r_PlayerIdOwner; liveGlobal = tribe->r_GlobalId;
                    leaderId = tribe->r_LeaderUnitId;
                    planning = unchecked((short)(tribe->N00000580 & 0xFFFF));
                    if (leaderId > 0 && APIShared.UnitAccess.TryGetById(leaderId, out GameUnit* leader, out _) && leader != null)
                    {
                        leaderGlobal = leader->r_GlobalId;
                        control = BuildingSearchPlayerContext.NativeControlWord(
                            leader->r_ControllableForPlayerId);
                        if (leader->r_GlobalId != leaderGlobal ||
                            BuildingSearchPlayerContext.NativeControlWord(
                                leader->r_ControllableForPlayerId) != control)
                            leaderGlobal = 0;
                    }
                    // Do not accept an identity/control transition across the two lookups.
                    if (tribe->r_GlobalId != liveGlobal || tribe->r_PlayerIdOwner != liveOwner ||
                        tribe->r_LeaderUnitId != leaderId) liveGlobal = 0;
                }
                var context = new BuildingSearchPlayerContext(rawSearchArgument, tribeId,
                    snapshot.Resolve(tribeId), snapshot.Global(tribeId), liveOwner, liveGlobal,
                    leaderId, leaderGlobal, control, planning, buildingMapEditor);
                if (context.Failure != null) CountIntegrityError(ref scopeMismatches);
                DiagBuildingContext(context);
                return context.MovementPlayer;
            }
            catch (Exception ex)
            {
                CountIntegrityError(ref exceptions);
                DiagBuildingException(rawSearchArgument, tribeId, ex);
                return -1;
            }
        }

        int IEnemyGatePathPolicy.ResolveCursorPlayer(int tribeId)
        {
            int nativePlayer = *(int*)(libraryBase +
                (ulong)GateRoutingNativeLayout.ActivePlayerIdRva);
            return ValidateExplicitPlayer(nativePlayer, tribePlayers.Resolve(tribeId), "shared-cursor");
        }

        object IEnemyGatePathPolicy.EnterNativeSearch(int playerId, EnemyGateSearchKind kind)
        {
            Shared.DevDiag.Count("gate.search.scoped");
            QueryKind localKind = SharedKind(kind, playerId);
            CaptureScopeSample(localKind, playerId, playerId, -1, playerId);
            CountSharedSearch(kind, localKind);
            long measured = 0;
            Shared.DevDiag.Start(ref measured);
            QueryScope scope = Enter(playerId, localKind);
            Shared.DevDiag.StopSpike(ref measured, "gate.search.enter", 10000);
            DiagBeginSharedSearch(playerId, kind);
            return ScopeBox.Rent(scope);
        }

        void IEnemyGatePathPolicy.ExitNativeSearch(
            object scope, EnemyGateSearchKind kind, bool completed, bool success)
        {
            if (!(scope is ScopeBox box) || !ScopeBox.TryTake(box, out QueryScope query)) return;
            try
            {
                QueryKind localKind = query.Diagnostic.Kind;
                long measured = 0;
                Shared.DevDiag.Start(ref measured);
                long touched = Complete(query, localKind,
                    kind == EnemyGateSearchKind.Builder, success, completed);
                Shared.DevDiag.StopSpike(ref measured, "gate.search.complete", 10000);
                DiagCompleteSharedSearch(kind, query.PlayerId, query.Diagnostic, completed, success, touched, query.Snapshot.Fingerprint);
            }
            finally
            {
                DiagEndNativeSearch(kind, completed, success);
            }
        }

        private void CountSharedSearch(EnemyGateSearchKind kind, QueryKind localKind)
        {
            switch (kind)
            {
                case EnemyGateSearchKind.Builder:
                    if (localKind == QueryKind.AiBuilder) Interlocked.Increment(ref aiQueries);
                    break;
                case EnemyGateSearchKind.Attack: Interlocked.Increment(ref attackQueries); break;
                case EnemyGateSearchKind.BuildingApproach:
                    Interlocked.Increment(ref buildingApproachQueries); break;
                case EnemyGateSearchKind.BuildingConsumer:
                    Interlocked.Increment(ref buildingConsumerQueries); break;
                case EnemyGateSearchKind.CursorCommand:
                    Interlocked.Increment(ref cursorCommandQueries); break;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private QueryKind SharedKind(EnemyGateSearchKind kind, int playerId)
        {
            switch (kind)
            {
                case EnemyGateSearchKind.Builder:
                    return playerKinds.IsAi(playerId) ? QueryKind.AiBuilder : QueryKind.HumanBuilder;
                case EnemyGateSearchKind.Attack: return QueryKind.Attack;
                case EnemyGateSearchKind.BuildingApproach:
                case EnemyGateSearchKind.BuildingConsumer: return QueryKind.BuildingApproach;
                case EnemyGateSearchKind.CursorCommand: return QueryKind.CursorCommand;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        internal void UpdatePolicy(RouteTilePolicySnapshot policy)
        {
            if (policy == null || policy.NonEmptyPlayerMaskCount == 0)
            {
                lock (maskGate)
                {
                    policyGeneration++;
                    pendingPolicy = null;
                    currentMasks = NativeMaskSnapshot.Empty;
                    publishedPolicy = RouteTilePolicySnapshot.Empty;
                    routePolicySource.Publish(RouteTilePolicySnapshot.Empty);
#if SERP_DEVDIAG
                    NotifyTemporaryPublication(policy, policyGeneration);
#endif

                }
                return;
            }
            try
            {
                if (!Installed && Interlocked.CompareExchange(ref installAttempted, 1, 0) == 0)
                    InstallHooks();
                if (!Installed) return;
                if (ownerConflict && !EnemyGatePathPolicyBridge.TryRegister(registeredProvider))
                    throw new InvalidOperationException("another enemy-gate policy provider owns APIShared");
            }
            catch (Exception ex)
            {
                CountIntegrityError(ref exceptions);
                if (deferredErrors != null) deferredErrors.Record("Native gate-mask publication failed open / " + ex.GetType().Name, ex.Message);
                else Shared.DebugLogHelper.LogWarning(log,
                    $"Native gate-mask publication failed open: {ex.GetType().Name}: {ex.Message}");
                return;
            }
            int generation;
            lock (maskGate)
            {
                generation = ++policyGeneration;
                pendingPolicy = policy;
                // Never let a query acquire stale access policy while a replacement is built.
                currentMasks = NativeMaskSnapshot.Empty;
                publishedPolicy = RouteTilePolicySnapshot.Empty;
                routePolicySource.Publish(RouteTilePolicySnapshot.Empty);
#if SERP_DEVDIAG
                NotifyTemporaryPublication(RouteTilePolicySnapshot.Empty, generation);
#endif

            }
            TryPublishPending(policy, generation);
        }

        // Runs once per simulation tick (render frame only in the map editor). The tribe
        // ownership snapshot feeds gameplay masks on every peer, so it is refreshed in the
        // same tick as any tribe change instead of on a wall-clock interval.
        private const long PlayerKindRefreshIntervalTicks = 40;

        internal void ProcessTick(long now)
        {
            RouteTilePolicySnapshot retry;
            int generation;
            lock (maskGate)
            {
                retry = pendingPolicy;
                generation = policyGeneration;
            }
            if (retry != null) TryPublishPending(retry, generation);
            Span<GameTribe> tribes = GameTribeManagerAPI.Instance.GetTribeAsSpan();
            if (tribePlayers.Matches(tribes)) { RefreshPlayerKindsIfDue(now); return; }
            // Allocates two arrays of the tribe span; measured to decide whether reuse is worth it.
            Shared.DevDiag.Count("gate.tribes.rebuild");
            Shared.DevDiag.Count("gate.tribes.rebuild.slots", tribes.Length);
            var owners = new int[tribes.Length];
            var globals = new uint[tribes.Length];
            // Script Extender 2.7 exposes the complete native tribe-slot span.
            // Slot 0 is reserved; every other span index is already the tribe ID.
            for (int tribeId = 1; tribeId < tribes.Length; tribeId++)
            {
                owners[tribeId] = tribes[tribeId].r_PlayerIdOwner;
                globals[tribeId] = tribes[tribeId].r_GlobalId;
            }
            tribePlayers = new TribePlayerSnapshot(owners, globals);
            RefreshPlayerKindsIfDue(now);
        }

        // AI/human classification only selects diagnostic query counters.
        private void RefreshPlayerKindsIfDue(long now)
        {
            if (now < Volatile.Read(ref nextPlayerRefresh)) return;
            Volatile.Write(ref nextPlayerRefresh, now + PlayerKindRefreshIntervalTicks);
            var ai = new bool[9];
            for (int player = 1; player <= 8; player++)
                ai[player] = GamePlayerManagerAPI.Instance.IsAIPlayer(player);
            playerKinds = new PlayerKindSnapshot(ai);
        }

        private int FilterCursorPclDecision(IntPtr manager, int player,
            int targetPcl, int sourcePcl, int mode, int unitId, int effectiveResult)
        {
            if (!GateRoutingFeature.IsActive) return effectiveResult;
            int finalResult = effectiveResult;
            Interlocked.Increment(ref cursorPclWrapperCalls);
            try
            {
                bool samePcl = targetPcl == sourcePcl;
                if (targetPcl != sourcePcl)
                    Interlocked.Increment(ref cursorDifferentPcl);
                // The native dispatcher tests EAX for zero, including after a broker transform.
                if (effectiveResult != 0)
                {
                    Interlocked.Increment(ref cursorPclChecks);
                    if (samePcl) Interlocked.Increment(ref cursorSamePclEligible);
                    else Interlocked.Increment(ref cursorDifferentPclEligible);
                    NativeMaskSnapshot snapshot = currentMasks;
                    int tileBefore = *(int*)(libraryBase +
                        (ulong)GateRoutingNativeLayout.CursorMouseTileIdRva);
                    int targetX = *(int*)(libraryBase +
                        (ulong)GateRoutingNativeLayout.CursorMouseTileXRva);
                    int targetY = *(int*)(libraryBase +
                        (ulong)GateRoutingNativeLayout.CursorMouseTileYRva);
                    int tileAfter = *(int*)(libraryBase +
                        (ulong)GateRoutingNativeLayout.CursorMouseTileIdRva);
                    bool valid = player > 0 && player <= 8 && unitId > 0 &&
                        snapshot.Fingerprint != 0 &&
                        snapshot.PlayerMasks[player] != IntPtr.Zero &&
                        tileBefore == tileAfter && targetX >= 0 && targetX < 800 &&
                        targetY >= 0 && targetY < 800 && tileAfter >= 0 &&
                        tileAfter < GateRoutingNativeLayout.MaximumTileIdExclusive &&
                        *(int*)(libraryBase + (ulong)GateRoutingNativeLayout.TileRowStartRva +
                            unchecked((ulong)(targetY * 12))) + targetX == tileAfter;
                    if (valid)
                    {
                        Interlocked.Increment(ref cursorValidationRequests);
                        bool allowed;
                        if (TryValidateCursorPreview(player, unitId, targetX, targetY,
                                tileAfter, targetPcl, sourcePcl, snapshot.Fingerprint,
                                out allowed))
                        {
                            finalResult = EnemyGatePathfindingPolicy.ApplyCursorPreviewResult(
                                effectiveResult, true, allowed);
                            if (finalResult == 0 && effectiveResult != 0)
                            {
                                Interlocked.Increment(ref cursorPolicyBlocked);
                                Interlocked.Increment(ref cursorResultForcedZero);
                            }
                        }
                        else
                        {
                            Interlocked.Increment(ref cursorUnitPending);
                        }
                    }
                }
            }
            catch
            {
                CountIntegrityError(ref exceptions);
                finalResult = effectiveResult;
            }
            CaptureCursorDecisionSample(player, unitId, targetPcl, sourcePcl,
                effectiveResult, finalResult);
            return finalResult;
        }

        private bool TryValidateCursorPreview(int player, int unitId, int targetX,
            int targetY, int targetTile, int targetPcl, int sourcePcl,
            ulong fingerprint, out bool allowed)
        {
            allowed = true;
            if (!Installed) return false;
            if (Interlocked.CompareExchange(ref cursorValidationActive, 1, 0) != 0)
            {
                Interlocked.Increment(ref cursorValidationDeferrals);
                return false;
            }
            try
            {
                uint thread = GetCurrentThreadId();
                byte* activeSlot = (byte*)threadSlots + ((thread &
                    (GateNativeSearchScopes.GenericSlotCount - 1)) * ThreadSlotStride);
                byte* tacticalSlot = (byte*)tacticalThreadSlots + ((thread &
                    (GateNativeSearchScopes.TacticalSlotCount - 1)) *
                    GateNativeSearchScopes.TacticalSlotStride);
                if (Volatile.Read(ref *(int*)(activeSlot + GateNativeSearchScopes.GenericSlotDepthOffset)) != 0 ||
                    Volatile.Read(ref *(int*)(tacticalSlot + GateNativeSearchScopes.TacticalSlotDepthOffset)) != 0)
                {
                    Interlocked.Increment(ref cursorValidationDeferrals);
                    return false;
                }
                long epoch = Volatile.Read(ref cursorEpoch);
                int generation = Volatile.Read(ref policyGeneration);
                long now = Stopwatch.GetTimestamp();
                NativeMaskSnapshot snapshot = currentMasks;
                if (player <= 0 || player > 8 || fingerprint == 0 ||
                    snapshot.Fingerprint != fingerprint ||
                    snapshot.PlayerMasks[player] == IntPtr.Zero) return false;
                if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                    unit == null || !APIShared.UnitAccess.IsReallyAlive(unit) ||
                    unit->r_ControllableForPlayerId != player)
                {
                    Interlocked.Increment(ref cursorUnitPending);
                    return false;
                }
                int startX = unit->r_CurrentTilePositionX;
                int startY = unit->r_CurrentTilePositionY;
                if (startX < 0 || startY < 0 || startX >= 800 || startY >= 800 ||
                    targetX < 0 || targetX >= 800 || targetY < 0 || targetY >= 800 ||
                    targetTile < 0 ||
                    targetTile >= GateRoutingNativeLayout.MaximumTileIdExclusive ||
                    *(int*)(libraryBase + (ulong)GateRoutingNativeLayout.TileRowStartRva +
                        unchecked((ulong)(targetY * 12))) + targetX != targetTile) return false;

                CursorPreviewCache.Key key = new CursorPreviewCache.Key(player, unitId,
                    unchecked((int)unit->r_GlobalId), startX, startY, targetX, targetY,
                    targetPcl, sourcePcl, epoch, generation, fingerprint);
                if (cursorCache.TryGet(key, now, out allowed))
                {
                    if (!CursorSnapshotMatches(snapshot, epoch, generation)) return false;
                    Interlocked.Increment(ref cursorCacheHits);
                    Interlocked.Increment(ref cursorExactCacheHits);
                    return true;
                }
                long started = Stopwatch.GetTimestamp();
                int referenceResult = 0;
                int filteredResult = 0;
                long touched = 0;
                IntPtr manager = new IntPtr(unchecked((long)(libraryBase +
                    (ulong)GateRoutingNativeLayout.NativePathManagerRva)));
                QueryScope referenceScope = Enter(player, QueryKind.CursorPreview, true);
                if (referenceScope.Slot == null ||
                    !ReferenceEquals(referenceScope.Snapshot, snapshot))
                {
                    Complete(referenceScope, QueryKind.CursorPreview, true, false);
                    return false;
                }
                try
                {
                    referenceResult = originalDirectTileSearch(manager,
                        startX, startY, targetX, targetY,
                        GateRoutingNativeLayout.DirectCursorSearchNodeLimit);
                }
                catch
                {
                    CountIntegrityError(ref exceptions);
                    return false;
                }
                finally
                {
                    Complete(referenceScope, QueryKind.CursorPreview, true,
                        referenceResult > 0);
                }
                if (!CursorSnapshotMatches(snapshot, epoch, generation)) return false;
                if (referenceResult <= 0)
                    Interlocked.Increment(ref cursorReferenceNoRoutes);
                else
                {
                    CaptureScopeSample(QueryKind.CursorPreview, player, player, -1, player);
                    QueryScope filteredScope = Enter(player, QueryKind.CursorPreview);
                    if (filteredScope.Slot == null ||
                        !ReferenceEquals(filteredScope.Snapshot, snapshot))
                    {
                        Complete(filteredScope, QueryKind.CursorPreview, true, false);
                        return false;
                    }
                    try
                    {
                        filteredResult = originalDirectTileSearch(manager,
                            startX, startY, targetX, targetY,
                            GateRoutingNativeLayout.DirectCursorSearchNodeLimit);
                    }
                    catch
                    {
                        CountIntegrityError(ref exceptions);
                        return false;
                    }
                    finally
                    {
                        touched = Complete(filteredScope, QueryKind.CursorPreview, true,
                            filteredResult > 0);
                    }
                }
                if (!CursorSnapshotMatches(snapshot, epoch, generation)) return false;
                long elapsed = Stopwatch.GetTimestamp() - started;
                Interlocked.Increment(ref cursorNativeRefreshes);
                Interlocked.Add(ref cursorValidationTicks, elapsed);
                UpdateMaximum(ref cursorValidationMaxTicks, elapsed);
                if (filteredResult > 0) Interlocked.Increment(ref cursorReachable);
                allowed = !EnemyGatePathfindingPolicy.ShouldBlockCursorPreview(
                    referenceResult, filteredResult, touched);
                if (!allowed) Interlocked.Increment(ref cursorProvenPolicyBlocks);

                if (unit->r_GlobalId != unchecked((uint)key.Global) ||
                    unit->r_CurrentTilePositionX != startX || unit->r_CurrentTilePositionY != startY ||
                    !APIShared.UnitAccess.IsReallyAlive(unit) || unit->r_ControllableForPlayerId != player)
                    return false;
                cursorCache.Put(key, now, allowed);

                if (Interlocked.CompareExchange(ref cursorSampleState, 1, 0) == 0)
                {
                    cursorSamplePlayer = player;
                    cursorSampleUnit = unitId;
                    cursorSampleGlobal = unchecked((int)unit->r_GlobalId);
                    cursorSampleStartX = startX;
                    cursorSampleStartY = startY;
                    cursorSampleTargetX = targetX;
                    cursorSampleTargetY = targetY;
                    cursorSampleTargetTile = targetTile;
                    cursorSampleFingerprint = unchecked((long)fingerprint);
                    cursorSampleRejectedEdges = touched;
                    cursorSampleElapsedTicks = elapsed;
                    cursorSampleReferenceResult = referenceResult;
                    cursorSampleFilteredResult = filteredResult;
                    cursorSampleAllowed = allowed ? 1 : 0;
                    Volatile.Write(ref cursorSampleState, 2);
                }
                return CursorSnapshotMatches(snapshot, epoch, generation);
            }
            finally
            {
                Volatile.Write(ref cursorValidationActive, 0);
            }
        }

        private bool CursorSnapshotMatches(NativeMaskSnapshot snapshot, long epoch, int generation) =>
            ReferenceEquals(currentMasks, snapshot) &&
            Volatile.Read(ref cursorEpoch) == epoch &&
            Volatile.Read(ref policyGeneration) == generation;

        private void CaptureCursorDecisionSample(int player, int unitId,
            int targetPcl, int sourcePcl, int brokerResult, int finalResult)
        {
            if (!DetailedDiagnostics) return;
            if (Interlocked.CompareExchange(ref cursorDecisionSampleState, 1, 0) != 0)
                return;
            cursorDecisionSamplePlayer = player;
            cursorDecisionSampleUnit = unitId;
            cursorDecisionSampleTargetPcl = targetPcl;
            cursorDecisionSampleSourcePcl = sourcePcl;
            cursorDecisionSampleBrokerResult = brokerResult;
            cursorDecisionSampleFinalResult = finalResult;
            Volatile.Write(ref cursorDecisionSampleState, 2);
        }

        private void TryPublishPending(RouteTilePolicySnapshot policy, int generation)
        {
            NativeMaskSnapshot slot = null;
            lock (maskGate)
            {
                if (generation != policyGeneration || !ReferenceEquals(policy, pendingPolicy) ||
                    (!ReferenceEquals(policy, RouteTilePolicySnapshot.Empty) && policy.RulesVersion != APIShared.GateAccessRules.Version)) return;
                for (int index = 0; index < maskPool.Length; index++)
                {
                    NativeMaskSnapshot candidate = maskPool[index];
                    if (candidate.Filling || candidate.Readers != 0 ||
                        ReferenceEquals(candidate, currentMasks)) continue;
                    candidate.Filling = true;
                    slot = candidate;
                    break;
                }
            }
            if (slot == null)
            {
                if (Interlocked.Exchange(ref lastPoolExhaustionGeneration, generation) != generation)
                    CountIntegrityError(ref poolExhaustions);
                Shared.DevDiag.Log(() => $"gate-policy publish deferred generation={generation} thread={Thread.CurrentThread.ManagedThreadId}");
                return;
            }
            try
            {
                slot.Fill(policy);
                lock (maskGate)
                {
                    slot.Filling = false;
                    if (generation != policyGeneration || !ReferenceEquals(policy, pendingPolicy) ||
                    (!ReferenceEquals(policy, RouteTilePolicySnapshot.Empty) && policy.RulesVersion != APIShared.GateAccessRules.Version)) return;
                    currentMasks = slot;
                    publishedPolicy = policy;
                    Shared.DevDiag.Log(() => $"gate-policy published generation={generation} masks={policy.NonEmptyPlayerMaskCount} thread={Thread.CurrentThread.ManagedThreadId}");
                    routePolicySource.Publish(policy);
                    pendingPolicy = null;
#if SERP_DEVDIAG
                    NotifyTemporaryPublication(policy, generation);
#endif

                }
            }
            catch (Exception ex)
            {
                lock (maskGate) slot.Filling = false;
                CountIntegrityError(ref exceptions);
                if (deferredErrors != null) deferredErrors.Record("Native gate-mask slot fill failed open / " + ex.GetType().Name, ex.Message);
                else Shared.DebugLogHelper.LogWarning(log,
                    $"Native gate-mask slot fill failed open: {ex.GetType().Name}: {ex.Message}");
            }
        }

        internal SamePclCoverageSnapshot GetCoverageSnapshot() =>
            new SamePclCoverageSnapshot(Installed, ownerConflict, Read(ref queries),
                Read(ref preserved), Read(ref rejectedEdges), Read(ref successWithRejectedEdges), Read(ref negativeWithRejectedEdges),
                Read(ref humanSuccessWithRejectedEdges), Read(ref aiSuccessWithRejectedEdges), Read(ref attackEdges),
                Read(ref buildingEdges), Read(ref candidateEdges), Read(ref cursorCommandEdges),
                Read(ref directCursorQueries), Read(ref directCursorEdges),
                Read(ref cursorPclChecks), Read(ref cursorPclWrapperCalls),
                Read(ref cursorSamePclEligible), Read(ref cursorDifferentPcl),
                Read(ref cursorDifferentPclEligible),
                Read(ref cursorValidationRequests), Read(ref cursorResultForcedZero),
                Read(ref cursorNativeRefreshes),
                Read(ref cursorCacheHits), Read(ref cursorExactCacheHits),
                Read(ref cursorReferenceNoRoutes), Read(ref cursorProvenPolicyBlocks),
                Read(ref cursorValidationDeferrals),
                Read(ref cursorPolicyBlocked), Read(ref cursorReachable),
                Read(ref cursorRejectedEdges), Read(ref cursorUnitPending),
                Read(ref cursorValidationTicks),
                Read(ref cursorValidationMaxTicks),
                Read(ref missingContexts), Read(ref invalidPlayers), Read(ref unownedCandidates), Read(ref scopeMismatches),
                Read(ref slotConflicts), Read(ref poolExhaustions), Read(ref exceptions),
                Read(ref aiQueries), Read(ref aiNegativeWithRejectedEdges), Read(ref attackQueries),
                Read(ref buildingApproachQueries), Read(ref buildingConsumerQueries),
                Read(ref alternateBuildingConsumerQueries), Read(ref candidateQueries),
                Read(ref aiTacticalTargetQueries), Read(ref aiTacticalBuildingEdges),
                Read(ref aiTacticalUnitEdges), Read(ref aiTacticalFallbackEdges),
                Read(ref aiTacticalInvalidPlayers), Read(ref aiTacticalScopeConflicts),
                Read(ref aiTacticalExceptions), Read(ref cursorCommandQueries),
                Read(ref negativeWithoutRejectedEdges), Read(ref aiNegativeWithoutRejectedEdges), Read(ref incompleteSearches));
        internal void ResetCounters()
        {
            tribePlayers = TribePlayerSnapshot.Empty;
            Volatile.Write(ref nextPlayerRefresh, 0);
            Reset(ref queries); Reset(ref preserved); Reset(ref rejectedEdges); Reset(ref successWithRejectedEdges);
            Reset(ref negativeWithoutRejectedEdges); Reset(ref aiNegativeWithoutRejectedEdges); Reset(ref incompleteSearches);
            Reset(ref negativeWithRejectedEdges); Reset(ref humanSuccessWithRejectedEdges); Reset(ref aiSuccessWithRejectedEdges);
            Reset(ref attackEdges); Reset(ref buildingEdges); Reset(ref candidateEdges);
            Reset(ref cursorCommandEdges); Reset(ref directCursorQueries); Reset(ref directCursorEdges);
            Reset(ref cursorPclChecks); Reset(ref cursorPclWrapperCalls);
            Reset(ref cursorSamePclEligible); Reset(ref cursorDifferentPcl);
            Reset(ref cursorDifferentPclEligible);
            Reset(ref cursorValidationRequests); Reset(ref cursorResultForcedZero);
            Reset(ref cursorNativeRefreshes); Reset(ref cursorCacheHits);
            Reset(ref cursorExactCacheHits); Reset(ref cursorReferenceNoRoutes);
            Reset(ref cursorProvenPolicyBlocks);
            Reset(ref cursorValidationDeferrals); Reset(ref cursorPolicyBlocked);
            Reset(ref cursorReachable); Reset(ref cursorRejectedEdges);
            Reset(ref cursorUnitPending);
            Reset(ref cursorValidationTicks); Reset(ref cursorValidationMaxTicks);
            Reset(ref missingContexts); Reset(ref invalidPlayers); Reset(ref unownedCandidates);
            Volatile.Write(ref invalidPlayerContext, null);
            Reset(ref scopeMismatches); Reset(ref slotConflicts); Reset(ref poolExhaustions);
            Reset(ref exceptions);
            Reset(ref cursorCommandQueries);
            Reset(ref aiQueries); Reset(ref aiNegativeWithRejectedEdges); Reset(ref attackQueries);
            Reset(ref buildingApproachQueries); Reset(ref buildingConsumerQueries);
            Reset(ref alternateBuildingConsumerQueries); Reset(ref candidateQueries);
            Reset(ref aiTacticalTargetQueries); Reset(ref aiTacticalBuildingEdges);
            Reset(ref aiTacticalUnitEdges); Reset(ref aiTacticalFallbackEdges);
            Reset(ref aiTacticalInvalidPlayers); Reset(ref aiTacticalScopeConflicts);
            Reset(ref aiTacticalExceptions);
            Interlocked.Increment(ref cursorEpoch);
            cursorCache.Clear();
            Volatile.Write(ref cursorSampleState, 0);
            Volatile.Write(ref cursorDecisionSampleState, 0);
            for (int index = 0; index < samplePublished.Length; index++)
                Volatile.Write(ref samplePublished[index], 0);
            for (int index = 0; index < tacticalEdgeSampleState.Length; index++)
                Volatile.Write(ref tacticalEdgeSampleState[index], 0);
        }

        // A wall order can follow Create/AssignUnit before ProcessTick publishes
        // the new group. A reused slot may even have a different previous owner.
        private int ResolveAlternateOwner(IntPtr manager, int tribeId)
        {
            try
            {
                var api = GameTribeManagerAPI.Instance;
                if (manager == IntPtr.Zero || manager != new IntPtr(api.GetTribeManager().Pointer) ||
                    !api.IsValidId(tribeId) || !api.TryGetTribeById(tribeId, out GameTribe* group) ||
                    group == null || group->r_AliveState != AliveState.IsAlive)
                    return 0;

                uint identity = group->r_GlobalId;
                int owner = group->r_PlayerIdOwner;
                if (identity == 0 || !GamePlayerManagerAPI.Instance.IsPlayerIdValid(owner) ||
                    group->r_AliveState != AliveState.IsAlive || group->r_PlayerIdOwner != owner ||
                    group->r_GlobalId != identity)
                    return 0;
                return owner;
            }
            catch (Exception)
            {
                CountIntegrityError(ref exceptions);
                return 0;
            }
        }

        private void FilterAlternateConsumer(IntPtr tribeManager, int tribe, int variant)
        {
            if (!GateRoutingFeature.IsActive) { originalAlternateConsumer(tribeManager,tribe,variant);return; }
            Interlocked.Increment(ref alternateBuildingConsumerQueries);
            int player = ResolveAlternateOwner(tribeManager, tribe);
            CaptureScopeSample(QueryKind.AlternateBuildingApproach, tribe, -1, ResolveTribePlayer(tribe), player);
            QueryScope scope = Enter(player, QueryKind.AlternateBuildingApproach);
            bool completed = false;
            // TEMP_GATE_ROUTE_ACCEPTANCE: mirror shared diagnostic scopes without another native call.
            DiagBeginAlternateConsumer(player);
            try { originalAlternateConsumer(tribeManager, tribe, variant); completed = true; }
            catch { CountIntegrityError(ref exceptions); throw; }
            finally
            {
                try { Complete(scope, QueryKind.AlternateBuildingApproach, false, false, completed); }
                finally
                {
                    DiagEndAlternateConsumer(completed);
                }
            }
        }
        private void FilterCandidateSearch(IntPtr manager, int startTileId, int count,
            int targetPcl, int player, int mode, int candidateClass)
        {
            if (!GateRoutingFeature.IsActive) { originalCandidateSearch(manager,startTileId,count,targetPcl,player,mode,candidateClass);return; }
            Interlocked.Increment(ref candidateQueries);
            CaptureScopeSample(QueryKind.CandidateSearch, player, player, -1, player);
            QueryScope scope = Enter(player, QueryKind.CandidateSearch);
            bool completed = false;
            try { originalCandidateSearch(manager, startTileId, count,
                    targetPcl, player, mode, candidateClass); completed = true; }
            catch { CountIntegrityError(ref exceptions); throw; }
            finally { Complete(scope, QueryKind.CandidateSearch, false, false, completed); }
        }
        private void FilterAiTacticalTarget(IntPtr tribeManager, int tribe)
        {
            if (!GateRoutingFeature.IsActive) { originalAiTacticalTarget(tribeManager,tribe);return; }
            Interlocked.Increment(ref aiTacticalTargetQueries);
            int snapshotPlayer = ResolveTribePlayer(tribe);
            int nativePlayer = -1;
            int player = -1;
            if (tribeManager != IntPtr.Zero && snapshotPlayer > 0 && snapshotPlayer <= 8)
            {
                nativePlayer = *(int*)((byte*)tribeManager +
                    tribe * GateRoutingNativeLayout.NativeTribeRecordStride +
                    GateRoutingNativeLayout.NativeTribePlayerIdOffset);
                if (nativePlayer > 0 && nativePlayer <= 8)
                {
                    if (nativePlayer == snapshotPlayer) player = nativePlayer;
                    else CountIntegrityError(ref aiTacticalScopeConflicts);
                }
            }
            if (player < 1) CountIntegrityError(ref aiTacticalInvalidPlayers);
            CaptureScopeSample(QueryKind.AiTacticalTarget, snapshotPlayer,
                nativePlayer, snapshotPlayer, player);
            TacticalQueryScope scope = EnterTactical(player);
            try { originalAiTacticalTarget(tribeManager, tribe); }
            catch
            {
                CountIntegrityError(ref aiTacticalExceptions);
                CountIntegrityError(ref exceptions);
                throw;
            }
            finally { CompleteTactical(scope); }
        }

        private int FilterDirectCursorSearch(IntPtr manager, int x, int y,
            int argument4, int argument5, int argument6)
        {
            if (!GateRoutingFeature.IsActive) { return originalDirectTileSearch(manager,x,y,argument4,argument5,argument6); }
            int player = *(int*)(libraryBase +
                (ulong)GateRoutingNativeLayout.ActivePlayerIdRva);
            CaptureScopeSample(QueryKind.DirectCursor, player, player, -1, player);
            Interlocked.Increment(ref directCursorQueries);
            QueryScope scope = Enter(player, QueryKind.DirectCursor); int result = 0; bool completed = false;
            try
            {
                result = originalDirectTileSearch(manager, x, y, argument4, argument5, argument6);
                completed = true;
                return result;
            }
            catch { CountIntegrityError(ref exceptions); throw; }
            finally { Complete(scope, QueryKind.DirectCursor, true, result > 0, completed); }
        }
        private int ResolveTribePlayer(int tribeId) => tribePlayers.Resolve(tribeId);

        private int ValidateExplicitPlayer(int nativePlayer, int tribePlayer, string source)
        {
            if (nativePlayer <= 0 || nativePlayer > 8 || tribePlayer <= 0 || tribePlayer > 8)
                return -1;
            if (nativePlayer != tribePlayer)
            {
                CountIntegrityError(ref scopeMismatches);
                DiagScopeMismatch(source, nativePlayer, tribePlayer);
                return -1;
            }
            return nativePlayer;
        }

        private void CaptureScopeSample(QueryKind kind, int requested, int native, int tribe, int used)
        {
            if (!DetailedDiagnostics) return;
            int index = (int)kind;
            if (Interlocked.CompareExchange(ref samplePublished[index], 1, 0) != 0) return;
            sampleRequested[index] = requested;
            sampleNative[index] = native;
            sampleTribe[index] = tribe;
            sampleUsed[index] = used;
            Volatile.Write(ref samplePublished[index], 2);
        }

        internal string DescribeScopeSamples()
        {
            var text = new System.Text.StringBuilder();
            for (int index = 0; index < samplePublished.Length; index++)
            {
                if (Volatile.Read(ref samplePublished[index]) != 2) continue;
                if (text.Length > 0) text.Append(';');
                text.Append((QueryKind)index).Append("(requested=").Append(sampleRequested[index])
                    .Append(",native=").Append(sampleNative[index])
                    .Append(",tribe=").Append(sampleTribe[index])
                    .Append(",used=").Append(sampleUsed[index]).Append(')');
            }
            return text.Length == 0 ? "none" : text.ToString();
        }

        internal string DescribeCursorPreviewSample()
        {
            if (Volatile.Read(ref cursorSampleState) != 2) return "none";
            return "player=" + cursorSamplePlayer +
                ",unit=" + cursorSampleUnit +
                ",global=" + cursorSampleGlobal +
                ",start=" + cursorSampleStartX + "/" + cursorSampleStartY +
                ",target=" + cursorSampleTargetX + "/" + cursorSampleTargetY +
                ",tile=" + cursorSampleTargetTile +
                ",fingerprint=0x" + unchecked((ulong)cursorSampleFingerprint).ToString("X16") +
                ",rejectedEdges=" + cursorSampleRejectedEdges +
                ",referenceResult=" + cursorSampleReferenceResult +
                ",filteredResult=" + cursorSampleFilteredResult +
                ",allowed=" + (cursorSampleAllowed != 0) +
                ",elapsedTicks=" + cursorSampleElapsedTicks;
        }

        internal string DescribeCursorDecisionSample()
        {
            if (Volatile.Read(ref cursorDecisionSampleState) != 2) return "none";
            return "player=" + cursorDecisionSamplePlayer +
                ",unit=" + cursorDecisionSampleUnit +
                ",targetPcl=" + cursorDecisionSampleTargetPcl +
                ",sourcePcl=" + cursorDecisionSampleSourcePcl +
                ",brokerResult=" + cursorDecisionSampleBrokerResult +
                ",finalResult=" + cursorDecisionSampleFinalResult;
        }

        internal string DescribeAiTacticalEdgeSamples()
        {
            string[] names = { "building", "unit", "fallback" };
            var text = new System.Text.StringBuilder();
            for (int index = 0; index < tacticalEdgeSampleState.Length; index++)
            {
                if (Volatile.Read(ref tacticalEdgeSampleState[index]) != 2) continue;
                if (text.Length > 0) text.Append(';');
                text.Append(names[index]).Append("(source=")
                    .Append(tacticalEdgeSampleSource[index]).Append(",target=")
                    .Append(tacticalEdgeSampleTarget[index]).Append(",directionBit=0x")
                    .Append(tacticalEdgeSampleDirection[index].ToString("X2")).Append(')');
            }
            return text.Length == 0 ? "none" : text.ToString();
        }

        private QueryScope Enter(int player, QueryKind diagnosticKind, bool unmasked = false)
        {
            Interlocked.Increment(ref queries);
            NativeMaskSnapshot snapshot;
            GateRoutePolicySource.Publication routePublication;
            IntPtr mask;
            lock (maskGate)
            {
                snapshot = currentMasks;
                routePublication = routePolicySource.Current;
                snapshot.Readers++;
                mask = routePublication.RulesVersion == APIShared.GateAccessRules.Version && !unmasked && player > 0 && player < snapshot.PlayerMasks.Length
                    ? snapshot.PlayerMasks[player] : IntPtr.Zero;
            }
            // Wall action 35 passes zero deliberately. Other callers cannot be distinguished here.
            if (player == 0 && diagnosticKind == QueryKind.CandidateSearch)
                Interlocked.Increment(ref unownedCandidates);
            else if (player <= 0 || player >= snapshot.PlayerMasks.Length)
            {
                Volatile.Write(ref invalidPlayerContext, "kind=" + diagnosticKind + ",player=" + player +
                    ",maskSlots=" + snapshot.PlayerMasks.Length + ",unmasked=" + unmasked +
                    ",rulesVersion=" + routePublication.RulesVersion + "; action=unmasked-original-query");
                CountIntegrityError(ref invalidPlayers);
                Interlocked.Increment(ref missingContexts);
            }
            byte* slot=GateNativeSearchScopes.Enter(threadSlots,mask,out IntPtr previous,out long previousTouched);
            if(slot==null) {
                CountIntegrityError(ref slotConflicts);return new QueryScope(snapshot,null,IntPtr.Zero,0,player,diagnosticKind,
                    routePolicySource.Enter(player,unmasked,false,routePublication));
            }
            return new QueryScope(snapshot, slot, previous, previousTouched, player, diagnosticKind,
                routePolicySource.Enter(player, unmasked, true, routePublication));
        }

        private TacticalQueryScope EnterTactical(int player)
        {
            NativeMaskSnapshot snapshot;
            IntPtr mask;
            lock (maskGate)
            {
                snapshot = currentMasks;
                snapshot.Readers++;
                mask = routePolicySource.Current.RulesVersion == APIShared.GateAccessRules.Version && player > 0 && player < snapshot.PlayerMasks.Length
                    ? snapshot.PlayerMasks[player] : IntPtr.Zero;
            }
            byte* slot = GateNativeSearchScopes.EnterTactical(tacticalThreadSlots, mask);
            if (slot == null) { CountIntegrityError(ref aiTacticalScopeConflicts); return new TacticalQueryScope(snapshot, null); }
            return new TacticalQueryScope(snapshot, slot);
        }

        private void CompleteTactical(TacticalQueryScope scope)
        {
            if (scope.Slot != null)
            {
                long building = *(long*)(scope.Slot +
                    GateNativeSearchScopes.TacticalSlotBuildingTouchedOffset);
                long unit = *(long*)(scope.Slot +
                    GateNativeSearchScopes.TacticalSlotUnitTouchedOffset);
                long fallback = *(long*)(scope.Slot +
                    GateNativeSearchScopes.TacticalSlotFallbackTouchedOffset);
                if (building != 0)
                {
                    Interlocked.Add(ref aiTacticalBuildingEdges, building);
                    CaptureTacticalEdgeSample(0, scope.Slot,
                        GateNativeSearchScopes.TacticalSlotBuildingSourceOffset,
                        GateNativeSearchScopes.TacticalSlotBuildingTargetOffset,
                        GateNativeSearchScopes.TacticalSlotBuildingDirectionOffset);
                }
                if (unit != 0)
                {
                    Interlocked.Add(ref aiTacticalUnitEdges, unit);
                    CaptureTacticalEdgeSample(1, scope.Slot,
                        GateNativeSearchScopes.TacticalSlotUnitSourceOffset,
                        GateNativeSearchScopes.TacticalSlotUnitTargetOffset,
                        GateNativeSearchScopes.TacticalSlotUnitDirectionOffset);
                }
                if (fallback != 0)
                {
                    Interlocked.Add(ref aiTacticalFallbackEdges, fallback);
                    CaptureTacticalEdgeSample(2, scope.Slot,
                        GateNativeSearchScopes.TacticalSlotFallbackSourceOffset,
                        GateNativeSearchScopes.TacticalSlotFallbackTargetOffset,
                        GateNativeSearchScopes.TacticalSlotFallbackDirectionOffset);
                }
                GateNativeSearchScopes.LeaveTactical(scope.Slot);
            }
            lock (maskGate) scope.Snapshot.Readers--;
        }

        private void CaptureTacticalEdgeSample(int category, byte* slot,
            int sourceOffset, int targetOffset, int directionOffset)
        {
            if (!DetailedDiagnostics) return;
            if (Interlocked.CompareExchange(ref tacticalEdgeSampleState[category], 1, 0) != 0)
                return;
            tacticalEdgeSampleSource[category] = *(int*)(slot + sourceOffset);
            tacticalEdgeSampleTarget[category] = *(int*)(slot + targetOffset);
            tacticalEdgeSampleDirection[category] = *(int*)(slot + directionOffset);
            Volatile.Write(ref tacticalEdgeSampleState[category], 2);
        }

        private long Complete(QueryScope scope, QueryKind kind, bool hasResultContract, bool success, bool completed = true)
        {
            long touched=GateNativeSearchScopes.Leave(scope.Slot,scope.PreviousMask,scope.PreviousTouched);
            lock (maskGate) scope.Snapshot.Readers--;
            routePolicySource.Leave(scope.RouteQuery);
            if (kind != QueryKind.CursorPreview)
            {
                DiagScopeResult(scope.PlayerId, kind, hasResultContract, completed, success, touched);
            }
            // Reference/preview calls have their own proof counters. Void calls have no route verdict.
            if (hasResultContract && kind != QueryKind.CursorPreview)
            {
                if (!completed) Interlocked.Increment(ref incompleteSearches);
                else if (!success && touched == 0)
                {
                    Interlocked.Increment(ref negativeWithoutRejectedEdges);
                    if (kind == QueryKind.AiBuilder) Interlocked.Increment(ref aiNegativeWithoutRejectedEdges);
                }
            }
            if (touched == 0)
            {
                if (kind != QueryKind.CursorPreview)
                    Interlocked.Increment(ref preserved);
                return 0;
            }
            Interlocked.Add(ref rejectedEdges, touched);
            if (kind == QueryKind.CursorPreview)
            {
                Interlocked.Add(ref cursorRejectedEdges, touched);
                return touched;
            }
            if (!hasResultContract)
            {
                switch (kind)
                {
                    case QueryKind.Attack: Interlocked.Add(ref attackEdges, touched); break;
                    case QueryKind.BuildingApproach:
                    case QueryKind.AlternateBuildingApproach:
                        Interlocked.Add(ref buildingEdges, touched); break;
                    case QueryKind.CandidateSearch: Interlocked.Add(ref candidateEdges, touched); break;
                    case QueryKind.CursorCommand: Interlocked.Add(ref cursorCommandEdges, touched); break;
                }
                return touched;
            }
            if (kind == QueryKind.DirectCursor)
                Interlocked.Add(ref directCursorEdges, touched);
            if (!completed) return touched;
            if (!success)
            {
                Interlocked.Increment(ref negativeWithRejectedEdges);
                if (kind == QueryKind.AiBuilder) Interlocked.Increment(ref aiNegativeWithRejectedEdges);
                return touched;
            }
            Interlocked.Increment(ref successWithRejectedEdges);
            switch (kind)
            {
                case QueryKind.AiBuilder: Interlocked.Increment(ref aiSuccessWithRejectedEdges); break;
                case QueryKind.HumanBuilder: Interlocked.Increment(ref humanSuccessWithRejectedEdges); break;
            }
            return touched;
        }

        private readonly struct QueryScope
        {
            internal QueryScope(NativeMaskSnapshot snapshot, byte* slot, IntPtr previousMask,
                long previousTouched, int playerId, QueryKind diagnosticKind, GateRoutePolicySource.Query routeQuery)
            { Snapshot = snapshot; Slot = slot; PreviousMask = previousMask;
              PreviousTouched = previousTouched; PlayerId = playerId;
              Diagnostic = new SearchDiagnosticContext(diagnosticKind); RouteQuery = routeQuery; }
            internal NativeMaskSnapshot Snapshot { get; }
            internal byte* Slot { get; }
            internal IntPtr PreviousMask { get; }
            internal long PreviousTouched { get; }
            internal int PlayerId { get; }
            internal SearchDiagnosticContext Diagnostic { get; }
            internal GateRoutePolicySource.Query RouteQuery { get; }
        }

        // The APIShared search contract carries the scope as object. Reusing per-thread
        // boxes avoids one heap allocation per native search; the box is private to this
        // provider and returned exactly once by the paired exit call.
        private sealed class ScopeBox
        {
            [ThreadStatic] private static ScopeBox free;
            private ScopeBox next;
            private QueryScope value;
            private bool rented;
            internal static ScopeBox Rent(QueryScope value)
            {
                ScopeBox box = free;
                if (box != null) free = box.next;
                else box = new ScopeBox();
                box.next = null;
                box.value = value;
                box.rented = true;
                return box;
            }
            // A repeated exit for the same token is ignored, exactly like a foreign token.
            internal static bool TryTake(ScopeBox box, out QueryScope value)
            {
                value = box.value;
                if (!box.rented) return false;
                box.rented = false;
                box.value = default;
                box.next = free;
                free = box;
                return true;
            }
        }

        // TEMP_GATE_MIGRATION_DIAGNOSTICS: implemented only in SamePclGateRouteRuntime.DevDiag.cs.
        partial void DiagInitialize(object diagnostics);
        partial void DiagIsDetailed(ref bool detailed);
        partial void DiagRegionPair(int playerId, int sourceComponentId, int destinationComponentId,
            int queryMode, int vanillaResult, int effectiveResult, string source);
        partial void DiagAssassinStage(object token, int player, string stage, string result, string detail);
        partial void DiagAssassinDecision(object token, int player, int from, int to, int direction,
            bool prepared, AssassinTransitionKind movement, bool allowed, int gate, uint global, string evidence);
        partial void DiagBeginAssassinSearch(ref object token, int startX, int startY, int targetX, int targetY,
            int maximumNodes, int continuation, string nativeState);
        partial void DiagAssassinEdge(object token, int playerId, int fromTile, int toTile, int direction, bool climb);
        partial void DiagAssassinPolicyFiltering(object token, int playerId, long ground, long climb);
        partial void DiagAssassinBuildingSearch(int tribeId, int buildingId, int sourceRegion, int rawSearchPlayer);
        partial void DiagEndAssassinSearch(object token, int playerId, int vanillaResult, int effectiveResult,
            string outcome, bool cacheHit, int routeLength);
        partial void DiagBuildingContext(BuildingSearchPlayerContext context);
        partial void DiagBuildingException(int rawSearchArgument, int tribeId, Exception error);
        partial void DiagBeginSharedSearch(int playerId, EnemyGateSearchKind kind);
        partial void DiagCompleteSharedSearch(EnemyGateSearchKind kind, int playerId, SearchDiagnosticContext diagnostic,
            bool completed, bool success, long touched, ulong fingerprint);
        partial void DiagEndNativeSearch(EnemyGateSearchKind kind, bool completed, bool success);
        partial void DiagBeginAlternateConsumer(int player);
        partial void DiagEndAlternateConsumer(bool completed);
        partial void DiagScopeMismatch(string source, int nativePlayer, int tribePlayer);
        partial void DiagScopeResult(int playerId, QueryKind kind, bool hasResultContract, bool completed, bool success, long touched);

        private readonly struct TacticalQueryScope
        {
            internal TacticalQueryScope(NativeMaskSnapshot snapshot, byte* slot)
            { Snapshot = snapshot; Slot = slot; }
            internal NativeMaskSnapshot Snapshot { get; }
            internal byte* Slot { get; }
        }

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
        private static void UpdateMaximum(ref long target, long candidate)
        {
            long observed;
            while (candidate > (observed = Interlocked.Read(ref target)) &&
                Interlocked.CompareExchange(ref target, candidate, observed) != observed) { }
        }
        private static long Read(ref long value) => Interlocked.Read(ref value);
        private static void Reset(ref long value) => Interlocked.Exchange(ref value, 0);
    }
}
