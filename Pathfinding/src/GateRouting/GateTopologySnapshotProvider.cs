using APIShared.Pathfinding;
using APIShared.GateRouting.Native;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace Pathfinding.GateRouting
{
    internal readonly struct TopologyCoverageSnapshot
    {
        internal TopologyCoverageSnapshot(int errors, long accessScans, long accessChanges,
            long accessRepublishes, long suppressedRawChanges, int peakTracked,
            int peakCaptured, int peakBlockedPairs, long captureTransitions,
            long recaptureTransitions, bool drawbridgeObserved)
        {
            Errors = errors; AccessScans = accessScans; AccessChanges = accessChanges;
            AccessRepublishes = accessRepublishes; SuppressedRawChanges = suppressedRawChanges;
            PeakTracked = peakTracked; PeakCaptured = peakCaptured;
            PeakBlockedPairs = peakBlockedPairs; CaptureTransitions = captureTransitions;
            RecaptureTransitions = recaptureTransitions; DrawbridgeObserved = drawbridgeObserved;
        }

        internal int Errors { get; }
        internal long AccessScans { get; }
        internal long AccessChanges { get; }
        internal long AccessRepublishes { get; }
        internal long SuppressedRawChanges { get; }
        internal int PeakTracked { get; }
        internal int PeakCaptured { get; }
        internal int PeakBlockedPairs { get; }
        internal long CaptureTransitions { get; }
        internal long RecaptureTransitions { get; }
        internal bool DrawbridgeObserved { get; }
    }

    internal readonly struct GateLiveStateObservation
    {
        internal GateLiveStateObservation(int gateId, string state, string detail)
        { GateId = gateId; State = state; Detail = detail; }

        internal int GateId { get; }
        internal string State { get; }
        internal string Detail { get; }
    }

    // Builds immutable policy snapshots outside native callbacks.
    internal sealed unsafe class GateTopologySnapshotProvider
    {
        private const int MaximumErrorsPerCategory = 8;
        // Gate policies change pathfinding on every peer, so their refresh timing may only
        // depend on simulation state: intervals are simulation ticks (40 per game second),
        // never render frames or wall-clock time. The map editor drives the same
        // schedule from render frames because it has no simulation and no peers.
        private const long TopologySafetyIntervalTicks = 40;
        private const long AccessSafetyIntervalTicks = 40;

        private readonly ManualLogSource log;
        private readonly object snapshotLock = new object();

        private volatile TopologySnapshot snapshot = TopologySnapshot.Empty;
        private volatile NativeGateAccessSnapshot accessSnapshot = NativeGateAccessSnapshot.Empty;
        private TopologySnapshot lastStableTopologySnapshot = TopologySnapshot.Empty;
        private NativeGateAccessSnapshot lastStableAccessSnapshot = NativeGateAccessSnapshot.Empty;
        private Action<RouteTilePolicySnapshot> routePolicyConsumer;
        private Action<NativeGateAccessSnapshot> gateAccessConsumer;
        private readonly DeferredCaptureRefreshRequest captureRefresh = new DeferredCaptureRefreshRequest();
        private readonly Shared.DeferredSnapshotRefreshRequest captureEvents = new Shared.DeferredSnapshotRefreshRequest();
#if SERP_DEVDIAG
        internal readonly CaptureTransitionDiagnostics CaptureDiagnostics = new CaptureTransitionDiagnostics();
#endif
        private long accessPublicationGeneration;
        private int epochActive;
        private int epochNumber;
        private int initializedDeferredEpoch;
        private int accessRefreshRequired;
        private int accessPolicyWasCleared;
        private int routePolicyWasCleared;
        private string pendingEpochReason = "map start";
        private long nextSnapshotAt;
        private long nextAccessAt;
        private ulong lastAccessFingerprint;
        private ulong lastTopologySignature;
        private ulong lastTopologyFingerprint;
        private long integrityRevision;
        internal long SupportIntegrityRevision => Interlocked.Read(ref integrityRevision);
        private int CountIntegrityError(ref int counter)
        {
            int value = Interlocked.Increment(ref counter);
            Interlocked.Increment(ref integrityRevision);
            return value;
        }
        private int snapshotErrors;
        private long accessScans;
        private long accessChanges;
        private long accessRepublishes;
        private long suppressedRawAccessChanges;
        private long topologyBuilds;
        private long topologyChanges;
        private long captureTransitions;
        private long recaptureTransitions;
        private long peakTrackedRecords;
        private long peakCapturedRecords;
        private long peakBlockedPairs;
        private int drawbridgeObserved;
#if SERP_DEVDIAG
        private readonly bool detailedDiagnostics;
#else
#pragma warning disable CS0162 // Release: compile-time false diagnostic switches drop their branches.
        private const bool detailedDiagnostics = false;
#endif
        private readonly DeferredGateDiagnosticErrors deferredErrors;
        internal int DiagnosticEpoch => Volatile.Read(ref epochNumber);

        internal GateTopologySnapshotProvider(ManualLogSource log, bool detailedDiagnostics = true, DeferredGateDiagnosticErrors deferredErrors = null)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
#if SERP_DEVDIAG
            this.detailedDiagnostics = detailedDiagnostics;
#endif
            this.deferredErrors = deferredErrors;
        }

        internal bool HasCurrentSlotlessMask(int gate, uint global, int owner, int capturer, ushort blockedPlayers)
        {
            RouteTilePolicySnapshot current = snapshot.RoutePolicy;
            return current.RulesVersion == APIShared.GateAccessRules.Version &&
                current.HasSlotlessCoverage(gate, global, owner, capturer, blockedPlayers);
        }

        internal void SetRoutePolicyConsumer(Action<RouteTilePolicySnapshot> consumer)
        {
            routePolicyConsumer = consumer;
            consumer?.Invoke(snapshot.RoutePolicy);
        }

        internal void SetGateAccessConsumer(Action<NativeGateAccessSnapshot> consumer)
        {
            gateAccessConsumer = consumer;
            consumer?.Invoke(accessSnapshot);
        }

        internal void BeginExplicitEpoch(string reason)
        {
            if (Interlocked.CompareExchange(ref epochActive, 1, 0) != 0)
                return;
            pendingEpochReason = reason ?? "unspecified";
            Interlocked.Increment(ref epochNumber);
            ResetHotCounters();
            captureRefresh.Begin(Volatile.Read(ref epochNumber));
            captureEvents.Reset();
            Interlocked.Exchange(ref accessPublicationGeneration, 0);
#if SERP_DEVDIAG
            try { CaptureDiagnostics.Reset(epochNumber); } catch { RecordSnapshotFailure(); }
#endif
        }

        private int peakMissingRequiredMasks;

        internal void EndEpoch(string reason)
        {
            if (Interlocked.CompareExchange(ref epochActive, 0, 1) != 1)
                return;
            captureRefresh.Reset();
            captureEvents.Reset();
            RouteTilePolicySnapshot coverage = snapshot.RoutePolicy;
            if (Shared.DebugLogHelper.DiagnosticsEnabled) Shared.DebugLogHelper.LogDebug(log,
                $"Gate mask coverage: epoch={epochNumber}, missingRequiredMasks={coverage.MissingRequiredGateMasks.Length}, " +
                $"peakMissingRequiredMasks={peakMissingRequiredMasks}, gateIds=[{string.Join(",", coverage.MissingRequiredGateMasks)}], " +
                $"coverage={(Read(ref topologyBuilds) == 0 ? "unavailable" : coverage.MissingRequiredGateMasks.Length == 0 ? "complete-for-tracked-gates" : "INCOMPLETE")}; technical integrity is separate.");
            if (detailedDiagnostics) {
                                         if (Shared.DebugLogHelper.DiagnosticsEnabled)
                                             Shared.DebugLogHelper.LogDebug(log,
                $"Gate topology epoch {epochNumber} ended ({reason ?? "unspecified"}): " +
                $"accessScans={Read(ref accessScans)}, accessChanges={Read(ref accessChanges)}, " +
                $"builds={Read(ref topologyBuilds)}, changes={Read(ref topologyChanges)}, " +
                $"snapshotErrors={Volatile.Read(ref snapshotErrors)}.");
                                     }
        }

        internal string DescribeState()
        {
            NativeGateAccessSnapshot access = accessSnapshot;
            TopologySnapshot topology = snapshot;
            return $"access(fingerprint=0x{access.TopologyFingerprint:X16},raw=0x{access.RawFingerprint:X16}," +
                $"tracked={access.TrackedRecords}," +
                $"captured={access.CapturedRecords},uncaptured={access.UncapturedRecords}," +
                $"blockedPairs={access.BlockedPlayerGatePairs},scans={Read(ref accessScans)}," +
                $"changes={Read(ref accessChanges)},republishes={Read(ref accessRepublishes)}," +
                $"suppressedRaw={Read(ref suppressedRawAccessChanges)}," +
                $"peakTracked={Read(ref peakTrackedRecords)},peakCaptured={Read(ref peakCapturedRecords)}," +
                $"peakBlockedPairs={Read(ref peakBlockedPairs)},captureTransitions={Read(ref captureTransitions)}," +
                $"recaptureTransitions={Read(ref recaptureTransitions)}), " +
                $"route(fingerprint=0x{topology.Fingerprint:X16}," +
                $"combinations={topology.Combinations.Length},builds={Read(ref topologyBuilds)}," +
                $"changes={Read(ref topologyChanges)},drawbridgeObserved={Volatile.Read(ref drawbridgeObserved)}," +
                $"nonEmptyPlayerMasks={topology.RoutePolicy.NonEmptyPlayerMaskCount}," +
                $"maskedDirectedEdges={topology.RoutePolicy.MaskedDirectedEdges}," +
                $"ambiguousPassages={topology.RoutePolicy.AmbiguousPassages},missingRequiredMasks={topology.RoutePolicy.MissingRequiredGateMasks.Length}), " +
                $"errors={Volatile.Read(ref snapshotErrors)}";
        }

        internal TopologyCoverageSnapshot GetCoverageSnapshot() => new TopologyCoverageSnapshot(
            Volatile.Read(ref snapshotErrors), Read(ref accessScans), Read(ref accessChanges),
            Read(ref accessRepublishes), Read(ref suppressedRawAccessChanges),
            unchecked((int)Read(ref peakTrackedRecords)), unchecked((int)Read(ref peakCapturedRecords)),
            unchecked((int)Read(ref peakBlockedPairs)), Read(ref captureTransitions),
            Read(ref recaptureTransitions), Volatile.Read(ref drawbridgeObserved) != 0);

        // Read every identified gate once, with optional confirmed drawbridge links.
        // Values are sampled at existing callbacks; no gate or route state is changed.
        internal string DescribeGateRole(int playerId, int gateId, uint globalId, int owner, int captured) =>
            GateDiagnosticClassification.Describe(accessSnapshot, playerId, gateId, globalId, owner, captured) +
                ",maskCoverage=" + snapshot.RoutePolicy.DescribeGateMask(gateId, globalId, owner, captured);

        internal GateLiveStateObservation[] CaptureGateStates(int playerId)
        {
            if (Volatile.Read(ref epochActive) == 0)
                return Array.Empty<GateLiveStateObservation>();
            TopologySnapshot current = snapshot;
            var result = new List<GateLiveStateObservation>();
            GameBuildingManagerAPI buildings = GameBuildingManagerAPI.Instance;
            GamePathingManagerAPI pathing = GamePathingManagerAPI.Instance;
            Span<byte> directions = GameTileManagerAPI.Instance.GetGatePathLayer();
            var observed = new HashSet<int>();
            foreach (GateBridgeInfo info in current.Combinations)
            {
                if (info.GateId <= 0 || !observed.Add(info.GateId))
                    continue;
                if (!APIShared.BuildingAccess.TryGetById(buildings, info.GateId, out GameBuilding* gate, out _) ||
                    gate == null || gate->r_GlobalId != info.GateGlobal)
                {
                    result.Add(new GateLiveStateObservation(info.GateId,
                        GateDiagnosticClassification.Unknown("gate-identity-changed"),
                        "gateGlobal=" + info.GateGlobal));
                    continue;
                }
                var bridges = new StringBuilder();
                var bridgeIds = new HashSet<int>();
                bool bridgeIdentityChanged = false;
                foreach (GateBridgeInfo link in current.Combinations)
                {
                    if (link.GateId != info.GateId || link.BridgeId <= 0 || !bridgeIds.Add(link.BridgeId)) continue;
                    if (bridges.Length != 0) bridges.Append('/');
                    bridges.Append(link.BridgeId).Append(':').Append(link.BridgeGlobal).Append(':');
                    if (!APIShared.BuildingAccess.TryGetById(buildings, link.BridgeId, out GameBuilding* bridge, out _) ||
                        bridge == null || bridge->r_GlobalId != link.BridgeGlobal)
                    { bridges.Append("identity-changed"); bridgeIdentityChanged = true; }
                    else bridges.Append((int)bridge->r_AliveState);
                }
                int connectionEnabled = -1;
                if (pathing.TryGetPathConnectionRecordByBuildingId(
                        info.GateId, out PathConnectionRecord* connection) &&
                    connection != null && connection->r_BuildingId == info.GateId &&
                    connection->r_SubjectGlobalId == info.GateGlobal)
                    connectionEnabled = connection->r_IsEnabledOrOpen;
                int entryDirection = (uint)info.EntryTile < (uint)directions.Length
                    ? directions[info.EntryTile] : -1;
                int exitDirection = (uint)info.ExitTile < (uint)directions.Length
                    ? directions[info.ExitTile] : -1;
                string role = bridgeIdentityChanged ? GateDiagnosticClassification.Unknown("bridge-identity-changed") :
                    DescribeGateRole(playerId, info.GateId, info.GateGlobal,
                        gate->r_PlayerIdOwner, gate->r_CapturedByPlayerId);
                string state = role + ",gateStateRaw=" + (gate->r_GateState | (gate->r_GateState2 << 8)) +
                    ",savedAt0xCC=" + gate->N0001201E +
                    ",walkableAt0xD4=" + (int)gate->r_AIWalkableState +
                    ",connectionEnabled=" + connectionEnabled +
                    ",entryDir=" + entryDirection + ",exitDir=" + exitDirection +
                    ",bridgeCount=" + bridgeIds.Count;
                result.Add(new GateLiveStateObservation(info.GateId, state,
                    "gateGlobal=" + info.GateGlobal + ",bridgesIdGlobalAlive=" +
                    (bridges.Length == 0 ? "none" : bridges.ToString()) + ",owner=" + gate->r_PlayerIdOwner +
                    ",captured=" + gate->r_CapturedByPlayerId));
            }
            return result.ToArray();
        }

        internal void RequestCaptureSnapshot(bool post) =>
            captureEvents.Request(Volatile.Read(ref epochActive) != 0, post);

        // Runs in the same simulation tick directly after OnGameTick, so a detected
        // capture/owner change is republished before any pathfinding of that tick.
        private int? scheduleTick;
        private long scheduleTime;
        internal void ProcessTick(long now)
        {
            if (Volatile.Read(ref epochActive) == 0)
                return;
            try
            {
                int raw = unchecked((int)now);
                if (!scheduleTick.HasValue || initializedDeferredEpoch != Volatile.Read(ref epochNumber))
                    scheduleTime = unchecked((uint)raw);
                else scheduleTime += unchecked((uint)(raw - scheduleTick.Value));
                scheduleTick = raw;
                now = scheduleTime;
                InitializeDeferredEpochIfNeeded(now);
                bool capturePost = captureEvents.Consume();
                if (capturePost | captureRefresh.Consume(Volatile.Read(ref epochNumber)))
                {
                    Volatile.Write(ref accessRefreshRequired, 1);
                    Volatile.Write(ref nextAccessAt, 0);
                    Volatile.Write(ref nextSnapshotAt, 0);
                    if (capturePost)
                        if (detailedDiagnostics) {
                                                     if (Shared.DebugLogHelper.DiagnosticsEnabled)
                                                         Shared.DebugLogHelper.LogDebug(log,
                            "Gate capture Post refresh deferred, epoch=" + Volatile.Read(ref epochNumber));
                                                 }
                }
                RefreshGateAccessIfDue(now);
                RefreshTopologyIfDue(now);
            }
            catch (Exception ex)
            {
                LogBoundedError(ref snapshotErrors,
                    "Deferred gate-topology snapshot failed without changing game state", ex);
            }
        }

        internal void OnGameTick()
        {
            // Script Extender contract: this is a cheap accepted-record freshness probe
            // only. Full topology/footprint rebuilding runs in ProcessTick right after it
            // in the same tick and is capped at once per game second unless state changes.
            if (Volatile.Read(ref epochActive) == 0)
                return;
            try
            {
                TopologySnapshot current = snapshot;
                if (current.Combinations.Length == 0)
                    return;
                GameBuildingManagerAPI buildings = GameBuildingManagerAPI.Instance;
                for (int index = 0; index < current.Combinations.Length; index++)
                {
                    GateBridgeInfo info = current.Combinations[index];
                    if ((info.GateId > 0 && HasBuildingStateChanged(
                            buildings, info.GateId, info.GateGlobal,
                            info.Owner, info.CapturedBy, info.GateAliveState, checkCaptured: true)) ||
                        (info.BridgeId > 0 && HasBuildingStateChanged(
                            buildings, info.BridgeId, info.BridgeGlobal,
                            info.Owner, 0, info.BridgeAliveState, checkCaptured: false)))
                    {
                        Volatile.Write(ref nextSnapshotAt, 0);
                        Volatile.Write(ref nextAccessAt, 0);
                        // A capture/owner change invalidates both policies immediately.
                        // ProcessTick rebuilds them in this tick, outside native callbacks.
                        snapshot = TopologySnapshot.Empty;
                        accessSnapshot = NativeGateAccessSnapshot.Empty;
                        Volatile.Write(ref routePolicyWasCleared, 1);
                        Volatile.Write(ref accessPolicyWasCleared, 1);
                        Volatile.Write(ref accessRefreshRequired, 1);
                        routePolicyConsumer?.Invoke(RouteTilePolicySnapshot.Empty);
                        gateAccessConsumer?.Invoke(NativeGateAccessSnapshot.Empty);
                        return;
                    }
                }
            }
            catch
            {
                // A tick-side freshness failure is fail-open. The bounded deferred
                // full scan remains authoritative and will retry normally.
                CountIntegrityError(ref snapshotErrors);
            }
        }

        private static bool HasBuildingStateChanged(
            GameBuildingManagerAPI buildings,
            int buildingId,
            uint globalId,
            int owner,
            int capturedBy,
            int aliveState,
            bool checkCaptured)
        {
            if (buildingId <= 0 || !APIShared.BuildingAccess.TryGetById(buildings, buildingId, out GameBuilding* building, out _) ||
                building == null)
                return true;
            return building->r_GlobalId != globalId ||
                building->r_PlayerIdOwner != owner ||
                (checkCaptured && building->r_CapturedByPlayerId != capturedBy) ||
                (int)building->r_AliveState != aliveState;
        }

        internal void RecordSnapshotFailure() => CountIntegrityError(ref snapshotErrors);

        private void ResetHotCounters()
        {
            peakMissingRequiredMasks = 0;
            Reset(ref accessScans); Reset(ref accessChanges);
            Reset(ref accessRepublishes); Reset(ref suppressedRawAccessChanges);
            Reset(ref topologyBuilds); Reset(ref topologyChanges);
            Reset(ref captureTransitions); Reset(ref recaptureTransitions);
            Reset(ref peakTrackedRecords); Reset(ref peakCapturedRecords);
            Reset(ref peakBlockedPairs);
            Volatile.Write(ref drawbridgeObserved, 0);
            Interlocked.Exchange(ref snapshotErrors, 0);
        }

        private void InitializeDeferredEpochIfNeeded(long now)
        {
            int currentEpoch = Volatile.Read(ref epochNumber);
            if (initializedDeferredEpoch == currentEpoch)
                return;
            initializedDeferredEpoch = currentEpoch;
            // Stay outside the native query/building mutation stack. NeedsInit is a
            // valid temporary editor state and is diagnosed after this deferred delay.
            Volatile.Write(ref nextSnapshotAt, now);
            Volatile.Write(ref nextAccessAt, now);
            snapshot = TopologySnapshot.Empty;
            accessSnapshot = NativeGateAccessSnapshot.Empty;
            lastStableTopologySnapshot = TopologySnapshot.Empty;
            lastStableAccessSnapshot = NativeGateAccessSnapshot.Empty;
            routePolicyConsumer?.Invoke(RouteTilePolicySnapshot.Empty);
            gateAccessConsumer?.Invoke(NativeGateAccessSnapshot.Empty);
            lastAccessFingerprint = 0;
            lastTopologySignature = 0;
            lastTopologyFingerprint = 0;
            Volatile.Write(ref accessPolicyWasCleared, 0);
            Volatile.Write(ref routePolicyWasCleared, 0);
            Volatile.Write(ref accessRefreshRequired, 1);
            if (detailedDiagnostics) {
                                         if (Shared.DebugLogHelper.DiagnosticsEnabled)
                                             Shared.DebugLogHelper.LogDebug(log,
                $"Gate topology epoch {currentEpoch} started ({pendingEpochReason}). " +
                "Access and topology safety scans run at most once per game second or immediately " +
                "after a detected tracked-state change; " +
                "the native Same-PCL filter is published only after a non-empty direction mask exists.");
                                     }
        }

        private void RefreshGateAccessIfDue(long now)
        {
            long due = Volatile.Read(ref nextAccessAt);
            if (Volatile.Read(ref accessRefreshRequired) == 0 && now < due) return;
            if (Interlocked.CompareExchange(
                    ref nextAccessAt, now + AccessSafetyIntervalTicks, due) != due) return;
            RefreshGateAccess();
        }

        private readonly List<int> slotlessBridgeScratch = new List<int>();

        private void RefreshGateAccess()
        {
            long rulesRevision = APIShared.GateAccessRules.Version;
            long measured = 0;
            Shared.DevDiag.Start(ref measured);
            ulong fingerprint = ComputeGateAccessFingerprint(out int recordCapacity);
            Shared.DevDiag.Stop(ref measured, "gate.access.fingerprint");
            Interlocked.Increment(ref accessScans);
            bool forced = Volatile.Read(ref accessRefreshRequired) != 0;
            if (!forced && fingerprint == lastAccessFingerprint)
                return;

            NativeGateAccessSnapshot rebuilt = BuildGateAccessSnapshot(fingerprint, recordCapacity);
            if (rulesRevision != APIShared.GateAccessRules.Version) return;
            NativeGateAccessSnapshot previous = lastStableAccessSnapshot;
            bool policyChanged = !previous.PolicyEquals(rebuilt);
            bool rawChanged = fingerprint != lastAccessFingerprint;
            lastAccessFingerprint = fingerprint;
            Volatile.Write(ref accessRefreshRequired, 0);
            if (policyChanged)
            {
                RecordAccessCoverage(previous, rebuilt);
                // Formatting compares every record; only detailed diagnosis logs it.
                string changes = detailedDiagnostics ? FormatAccessChanges(previous, rebuilt, 24) : null;
                PublishAccessSnapshot(rebuilt);
                Volatile.Write(ref accessPolicyWasCleared, 0);
                Interlocked.Increment(ref accessChanges);
                Volatile.Write(ref nextSnapshotAt, 0);
                if (detailedDiagnostics) {
                                             if (Shared.DebugLogHelper.DiagnosticsEnabled)
                                                 Shared.DebugLogHelper.LogDebug(log,
                    $"Gate access policy changed: fingerprint=0x{rebuilt.TopologyFingerprint:X16}, " +
                    $"tracked={rebuilt.TrackedRecords}, captured={rebuilt.CapturedRecords}, " +
                    $"uncaptured={rebuilt.UncapturedRecords}, blockedPairs={rebuilt.BlockedPlayerGatePairs}, " +
                    $"records=[{changes}].");
                                         }
                return;
            }

            if (rawChanged)
                Interlocked.Increment(ref suppressedRawAccessChanges);
            if (Interlocked.Exchange(ref accessPolicyWasCleared, 0) != 0 || forced)
            {
                // Republish the freshly verified equivalent policy after a tick-side
                // fail-open window or a capture request, without counting a semantic change.
                PublishAccessSnapshot(rebuilt);
                Interlocked.Increment(ref accessRepublishes);
            }
        }

        internal void ObserveCaptureMismatch(NativeGateAccessSnapshot source,
            int buildingId, uint globalId, int owner, int captured)
        {
            int epoch = Volatile.Read(ref epochNumber);
            if (Volatile.Read(ref epochActive) == 0 ||
                !CaptureSnapshotMismatch.RequiresRefresh(source, epoch,
                    Interlocked.Read(ref accessPublicationGeneration), buildingId, globalId, owner, captured)) return;
#if SERP_DEVDIAG
            captureRefresh.RequestWithDiagnostics(epoch,
                () => CaptureDiagnostics.Observe(source, buildingId, globalId, owner, captured), RecordSnapshotFailure);
#else
            captureRefresh.Request(epoch);
#endif
        }

        private void PublishAccessSnapshot(NativeGateAccessSnapshot rebuilt)
        {
            NativeGateAccessSnapshot published = rebuilt.WithDiagnosticPublication(
                epochNumber, Interlocked.Increment(ref accessPublicationGeneration));
            lastStableAccessSnapshot = published;
            accessSnapshot = published;
#if SERP_DEVDIAG
            try { CaptureDiagnostics.Publish(published); } catch { RecordSnapshotFailure(); }
#endif
            gateAccessConsumer?.Invoke(published);
        }

        private void RefreshTopologyIfDue(long now)
        {
            long due = Volatile.Read(ref nextSnapshotAt);
            if (now < due) return;
            if (Interlocked.CompareExchange(
                    ref nextSnapshotAt, now + TopologySafetyIntervalTicks, due) != due)
                return;
            long rulesRevision = APIShared.GateAccessRules.Version;
            long measured = 0;
            Shared.DevDiag.Start(ref measured);
            ulong signature = ComputeTopologySignature(lastStableAccessSnapshot.TopologyFingerprint);
            Shared.DevDiag.Stop(ref measured, "gate.topology.signature");
            bool changed = signature != lastTopologySignature;
            if (!Monitor.TryEnter(snapshotLock))
                return;
            try
            {
                bool firstBuild = Read(ref topologyBuilds) == 0;
                TopologySnapshot previous = lastStableTopologySnapshot;
                bool policyWasCleared = changed;
                if (policyWasCleared)
                {
                    // A structural transition must never expose stale blocked tiles,
                    // even while the replacement snapshot is being assembled.
                    snapshot = TopologySnapshot.Empty;
                    Volatile.Write(ref routePolicyWasCleared, 1);
                    routePolicyConsumer?.Invoke(RouteTilePolicySnapshot.Empty);
                }
                Shared.DevDiag.Start(ref measured);
                TopologySnapshot rebuilt = BuildTopologySnapshot(detailedDiagnostics && firstBuild, previous);
                Shared.DevDiag.Stop(ref measured, previous.Fingerprint == rebuilt.Fingerprint
                    ? "gate.topology.rebuild.same" : "gate.topology.rebuild.changed");
                if (rulesRevision != APIShared.GateAccessRules.Version) return;
                snapshot = rebuilt;
                lastStableTopologySnapshot = rebuilt;
                lastTopologySignature = signature;
                Interlocked.Increment(ref topologyBuilds);
                bool policyChanged = rebuilt.Fingerprint != lastTopologyFingerprint;
                bool republishRequired = Interlocked.Exchange(ref routePolicyWasCleared, 0) != 0;
                if (policyChanged || republishRequired)
                    routePolicyConsumer?.Invoke(rebuilt.RoutePolicy);
                peakMissingRequiredMasks = Math.Max(peakMissingRequiredMasks, rebuilt.RoutePolicy.MissingRequiredGateMasks.Length);
                RecordTopologyCoverage(rebuilt);
                // Cache validity is functional state in release builds too; only reporting is diagnostic.
                if (policyChanged) lastTopologyFingerprint = rebuilt.Fingerprint;
#if SERP_DEVDIAG
                if (policyChanged)
                {
                    Interlocked.Increment(ref topologyChanges);
                    if (detailedDiagnostics) {
                                                 if (Shared.DebugLogHelper.DiagnosticsEnabled)
                                                     Shared.DebugLogHelper.LogDebug(log,
                        $"Gate/drawbridge topology changed: epoch={epochNumber}, " +
                        $"combinations={rebuilt.Combinations.Length}, " +
                        $"fingerprint=0x{rebuilt.Fingerprint:X16}, " +
                        $"nonEmptyPlayerMasks={rebuilt.RoutePolicy.NonEmptyPlayerMaskCount}, " +
                        $"maskedDirectedEdges={rebuilt.RoutePolicy.MaskedDirectedEdges}, " +
                        $"entities=[{FormatTopologyChanges(previous, rebuilt, 24)}], " +
                        $"{rebuilt.Rejections.Format()}.");
                                             }
                    if (detailedDiagnostics) {
                                                 if (Shared.DebugLogHelper.DiagnosticsEnabled)
                                                     Shared.DebugLogHelper.LogDebug(log,
                        $"Gate passage axes: {rebuilt.RoutePolicy.DirectionMaskDiagnostics}.");
                                             }
                    if (detailedDiagnostics) LogTestCases(rebuilt);
                }
#endif

                if (firstBuild && !string.IsNullOrEmpty(rebuilt.Detail))
                    if (detailedDiagnostics) {
                                                 if (Shared.DebugLogHelper.DiagnosticsEnabled)
                                                     Shared.DebugLogHelper.LogDebug(log,
                        $"Initial gate/drawbridge topology detail: {rebuilt.Detail}");
                                             }
            }
            catch (Exception ex)
            {
                LogBoundedError(ref snapshotErrors, "Gate/drawbridge topology snapshot failed", ex);
            }
            finally
            {
                Monitor.Exit(snapshotLock);
            }
        }

        // TEMP_GATE_ROUTE_ACCEPTANCE: existing snapshot only, once per topology change.
#if SERP_DEVDIAG
        private void LogTestCases(TopologySnapshot current)
        {
            var bridges = new HashSet<int>();
            foreach (GateBridgeInfo info in current.Combinations)
                if (info.GateId > 0 && info.BridgeId > 0) bridges.Add(info.GateId);
            var seen = new HashSet<int>();
            foreach (GateBridgeInfo info in current.Combinations)
            {
                if (info.GateId <= 0 || !seen.Add(info.GateId)) continue;
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        Shared.DebugLogHelper.LogDebug(log, "TEMP_GATE_ROUTE_ACCEPTANCE test-setup: epoch=" + epochNumber +
                    ",gate=" + info.GateId + "/" + info.GateGlobal + ",entryExitPcl=" + info.EntryPcl + "/" + info.ExitPcl +
                    ",testCase=" + GateSearchEvidence.TopologyCase(info.EntryPcl, info.ExitPcl, bridges.Contains(info.GateId)) +
                    ",basis=published-topology-snapshot,actualQuery=not-proven,physicalGateState=not-inferred");
            }
        }
#endif

        private TopologySnapshot BuildTopologySnapshot(
            bool includeDetail,
            TopologySnapshot previous)
        {
            GameBuildingManagerAPI buildingApi = GameBuildingManagerAPI.Instance;
            GameTileManagerAPI tileApi = GameTileManagerAPI.Instance;
            Span<GameBuilding> buildings = buildingApi.GetBuildingsAsSpan();
            var gateInfosById = new Dictionary<int, GateBridgeInfo>();
            var combinations = new List<GateBridgeInfo>();
            var detail = includeDetail ? new StringBuilder() : null;
            TopologyRejections rejections = default;
            string[] rejectionSamples = includeDetail
                ? new string[Enum.GetValues(typeof(TopologyDiagnosticDisposition)).Length]
                : null;
            ulong fingerprint = 1469598103934665603UL ^ unchecked((ulong)APIShared.GateAccessRules.Version);

            // Script Extender 2.4 exposes the authoritative macro-connection records.
            // Record zero and inactive records are reserved and must be skipped.
            var gateEntries = GamePathingManagerAPI.Instance.GetPathConnectionArray();
            for (int entryIndex = 0; entryIndex < gateEntries.Length; entryIndex++)
            {
                PathConnectionRecord* entryPointer = gateEntries.GetValuePointer(entryIndex);
                if (entryPointer == null || entryPointer->r_IsActive == 0 ||
                    entryPointer->r_BuildingId <= 0)
                    continue;
                rejections.ScannedGatehouses++;
                int gateId = entryPointer->r_BuildingId;
                if (gateInfosById.ContainsKey(gateId) || !APIShared.BuildingAccess.TryGetById(buildingApi, gateId, out GameBuilding* gate, out _) || gate == null)
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidGatehouseId,
                        gateId, 0, 0, 0, 0, "connection-record lookup");
                    continue;
                }
                if (!IsDiagnosticActive(gate->r_AliveState))
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidGateState,
                        gateId, gate->r_GlobalId, gate->r_PlayerIdOwner,
                        gate->r_CapturedByPlayerId, (int)gate->r_AliveState, "connection-record gate");
                    continue;
                }
                if (gate->r_GlobalId == 0)
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidGlobalId,
                        gateId, gate->r_GlobalId, gate->r_PlayerIdOwner,
                        gate->r_CapturedByPlayerId, (int)gate->r_AliveState, "connection-record gate");
                    continue;
                }
                GameBuilding gateSnapshot = *gate;
                PathConnectionRecord entry = *entryPointer;
                if (entry.r_SubjectGlobalId != gateSnapshot.r_GlobalId)
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InconsistentReread,
                        gateId, gateSnapshot.r_GlobalId, gateSnapshot.r_PlayerIdOwner,
                        gateSnapshot.r_CapturedByPlayerId, (int)gateSnapshot.r_AliveState,
                        "record/building global mismatch");
                    continue;
                }
                int entryTile = unchecked((int)entry.r_EntryTileId);
                int exitTile = unchecked((int)entry.r_ExitTileId);
                bool doorTilesValid = entryTile > 0 && exitTile > 0 &&
                    tileApi.IsValidTileId(entryTile) && tileApi.IsValidTileId(exitTile);
                if (!doorTilesValid)
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidDoorTiles,
                        gateId, gateSnapshot.r_GlobalId, gateSnapshot.r_PlayerIdOwner,
                        gateSnapshot.r_CapturedByPlayerId, (int)gateSnapshot.r_AliveState,
                        $"entry={entryTile}/exit={exitTile}; retaining coordinate/orientation evidence");
                }
                int entryPcl = doorTilesValid ? ReadPcl(tileApi, entryTile) : -1;
                int exitPcl = doorTilesValid ? ReadPcl(tileApi, exitTile) : -1;
                if (!TryCollectBuildingTiles(
                        tileApi, gateId, ref gateSnapshot, out TileDiagnostic[] gateTiles,
                        out SparseFootprintAccumulator gateFootprint))
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidFootprint,
                        gateId, gateSnapshot.r_GlobalId, gateSnapshot.r_PlayerIdOwner,
                        gateSnapshot.r_CapturedByPlayerId, (int)gateSnapshot.r_AliveState,
                        FormatFootprintFailure(gateSnapshot, gateFootprint,
                            entryTile, exitTile, "gate uses door-tile fallback"));
                    gateTiles = CollectDoorTiles(tileApi, entryTile, exitTile);
                }
                int[] relevantPcls = CollectRelevantPcls(gateTiles);
                bool[] unrelatedByPlayer = BuildUnrelatedPlayers(
                    gateSnapshot.r_PlayerIdOwner, gateSnapshot.r_CapturedByPlayerId, gateId, gateSnapshot.r_GlobalId);
                var gateInfo = new GateBridgeInfo(
                    gateId, gateSnapshot.r_GlobalId, gateSnapshot.r_PlayerIdOwner,
                    gateSnapshot.r_CapturedByPlayerId, entry.r_IsEnabledOrOpen != 0,
                    (int)gateSnapshot.r_AliveState, entryPcl, exitPcl, entryTile, exitTile,
                    entry.r_EntryTilePositionX, entry.r_EntryTilePositionY,
                    entry.r_ExitTilePositionX, entry.r_ExitTilePositionY,
                    entry.r_SubtypeOrOrientation,
                    0, 0, 0, 0, relevantPcls, gateTiles, unrelatedByPlayer,
                    0, doorTilesValid ? "standalone-gate" : "connection-record-coordinate-fallback");
                gateInfosById.Add(gateId, gateInfo);
                combinations.Add(gateInfo);
                rejections.AcceptedGatehouses++;
                fingerprint = MixRoutePolicy(fingerprint, gateInfo);
            }

            // A newly placed editor gate may still be NeedsInit and absent from the
            // active connection records. Retain a clearly
            // labelled footprint-only diagnostic record; it never changes game state.
            for (int buildingIndex = 0; buildingIndex < buildings.Length; buildingIndex++)
            {
                int gateId = buildingIndex + 1;
                // This safety scan runs every game second over the whole building array;
                // copy the large native struct only for actual gatehouses.
                if (!IsGatehouseBuildingType(buildings[buildingIndex].r_BuildingType) ||
                    gateInfosById.ContainsKey(gateId))
                    continue;
                GameBuilding gate = buildings[buildingIndex];
                rejections.ScannedGatehouses++;
                if (!IsDiagnosticActive(gate.r_AliveState))
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidGateState,
                        gateId, gate.r_GlobalId, gate.r_PlayerIdOwner,
                        gate.r_CapturedByPlayerId, (int)gate.r_AliveState, "fallback gate");
                    continue;
                }
                if (gate.r_GlobalId == 0)
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidGlobalId,
                        gateId, gate.r_GlobalId, gate.r_PlayerIdOwner,
                        gate.r_CapturedByPlayerId, (int)gate.r_AliveState, "fallback gate");
                    continue;
                }
                if (!TryCollectBuildingTiles(
                        tileApi, gateId, ref gate, out TileDiagnostic[] gateTiles,
                        out SparseFootprintAccumulator gateFootprint))
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidFootprint,
                        gateId, gate.r_GlobalId, gate.r_PlayerIdOwner,
                        gate.r_CapturedByPlayerId, (int)gate.r_AliveState,
                        FormatFootprintFailure(gate, gateFootprint, -1, -1, "fallback gate"));
                    gateTiles = Array.Empty<TileDiagnostic>();
                }
                bool[] unrelatedByPlayer = BuildUnrelatedPlayers(
                    gate.r_PlayerIdOwner, gate.r_CapturedByPlayerId, gateId, gate.r_GlobalId);
                bool slotless = DrawbridgeDeckClosure.TryGetSlotlessBridgeGate(gateId, gate.r_GlobalId, out var apertures);
                var entryPosition = slotless ? tileApi.GetTileVectorFromId(apertures.Entry) : default;
                var exitPosition = slotless ? tileApi.GetTileVectorFromId(apertures.Exit) : default;
                var fallbackInfo = new GateBridgeInfo(
                    gateId, gate.r_GlobalId, gate.r_PlayerIdOwner,
                    gate.r_CapturedByPlayerId, false, (int)gate.r_AliveState,
                    -1, -1, slotless ? apertures.Entry : -1, slotless ? apertures.Exit : -1,
                    slotless ? entryPosition.X : -1, slotless ? entryPosition.Y : -1,
                    slotless ? exitPosition.X : -1, slotless ? exitPosition.Y : -1, 0,
                    0, 0, 0, 0, CollectRelevantPcls(gateTiles),
                    gateTiles, unrelatedByPlayer, 0, slotless ? SlotlessBridgeLink : "building-footprint-fallback");
                gateInfosById.Add(gateId, fallbackInfo);
                combinations.Add(fallbackInfo);
                rejections.AcceptedGatehouses++;
                rejections.FallbackGatehouses++;
                fingerprint = MixRoutePolicy(fingerprint, fallbackInfo);
            }

            // Script Extender contract: the Span is zero-based and its
            // public building ID is index + 1. r_GatehouseId is deliberately logged
            // as an opaque raw value until its editor/runtime ID space is confirmed.
            // NeedsInit is active in editor maps, as in ActiveBuildingCache.
            for (int buildingIndex = 0; buildingIndex < buildings.Length; buildingIndex++)
            {
                int buildingId = buildingIndex + 1;
                if (buildings[buildingIndex].r_BuildingType != eStructs.STRUCT_DRAWBRIDGE)
                    continue;
                GameBuilding building = buildings[buildingIndex];
                rejections.ScannedDrawbridges++;
                if (!IsDiagnosticActive(building.r_AliveState))
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidBridge,
                        buildingId, building.r_GlobalId, building.r_PlayerIdOwner,
                        building.r_CapturedByPlayerId, (int)building.r_AliveState, "drawbridge");
                    continue;
                }
                if (building.r_GlobalId == 0)
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidGlobalId,
                        buildingId, building.r_GlobalId, building.r_PlayerIdOwner,
                        building.r_CapturedByPlayerId, (int)building.r_AliveState, "drawbridge");
                    continue;
                }
                if (!TryCollectBuildingTiles(
                        tileApi, buildingId, ref building, out TileDiagnostic[] bridgeTiles,
                        out SparseFootprintAccumulator bridgeFootprint))
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidFootprint,
                        buildingId, building.r_GlobalId, building.r_PlayerIdOwner,
                        building.r_CapturedByPlayerId, (int)building.r_AliveState,
                        FormatFootprintFailure(building, bridgeFootprint, -1, -1, "drawbridge"));
                    continue;
                }
                int rawGatehouseId = building.r_GatehouseId;
                bool nativeLink = gateInfosById.TryGetValue(rawGatehouseId, out GateBridgeInfo gateInfo) &&
                    gateInfo.Owner == building.r_PlayerIdOwner;
                bool spatialLink = !nativeLink && TryFindUniqueAdjacentGate(
                    bridgeTiles, building.r_PlayerIdOwner, gateInfosById, out gateInfo);
                if (!nativeLink && !spatialLink)
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InvalidGatehouseId,
                        buildingId, building.r_GlobalId, building.r_PlayerIdOwner,
                        building.r_CapturedByPlayerId, (int)building.r_AliveState,
                        $"drawbridge rawGatehouseId={rawGatehouseId}");
                    var orphanInfo = new GateBridgeInfo(
                        0, 0, building.r_PlayerIdOwner, building.r_CapturedByPlayerId,
                        false, 0, -1, -1, -1, -1, -1, -1, -1, -1, 0,
                        buildingId, building.r_GlobalId,
                        0, (int)building.r_AliveState, CollectRelevantPcls(bridgeTiles),
                        bridgeTiles, BuildUnrelatedPlayers(
                            building.r_PlayerIdOwner, building.r_CapturedByPlayerId),
                        rawGatehouseId, "unlinked-bridge-diagnostic");
                    combinations.Add(orphanInfo);
                    rejections.OrphanBridgeCandidates++;
                    if (detail != null)
                    {
                        string orphan = FormatOrphanBridge(
                            buildingId, building, rawGatehouseId, bridgeTiles,
                            gateInfosById);
                        AppendTopologyDetail(detail, orphan);
                    }
                    continue;
                }
                if (!APIShared.BuildingAccess.TryGetById(buildingApi, buildingId, out GameBuilding* reread, out _) ||
                    reread == null || reread->r_GlobalId != building.r_GlobalId ||
                    reread->r_GatehouseId != rawGatehouseId ||
                    !IsDiagnosticActive(reread->r_AliveState))
                {
                    RecordRejection(ref rejections, rejectionSamples,
                        TopologyDiagnosticDisposition.InconsistentReread,
                        buildingId, building.r_GlobalId, building.r_PlayerIdOwner,
                        building.r_CapturedByPlayerId, (int)building.r_AliveState,
                        $"drawbridge rawGatehouseId={rawGatehouseId}");
                    continue;
                }
                var bridgeInfo = new GateBridgeInfo(
                    gateInfo.GateId, gateInfo.GateGlobal, gateInfo.Owner, gateInfo.CapturedBy,
                    gateInfo.IsOpen, gateInfo.GateAliveState, gateInfo.EntryPcl, gateInfo.ExitPcl,
                    gateInfo.EntryTile, gateInfo.ExitTile,
                    gateInfo.EntryX, gateInfo.EntryY, gateInfo.ExitX, gateInfo.ExitY,
                    gateInfo.SubtypeOrOrientation,
                    buildingId, building.r_GlobalId, gateInfo.GateId, (int)building.r_AliveState,
                    CollectRelevantPcls(bridgeTiles), bridgeTiles, gateInfo.UnrelatedByPlayer,
                    rawGatehouseId, nativeLink ? "native-building-id" : "unique-footprint-adjacency");
                combinations.Add(bridgeInfo);
                rejections.Add(TopologyDiagnosticDisposition.Accepted);
                fingerprint = MixRoutePolicy(fingerprint, bridgeInfo);
            }
            if (detail != null)
            {
                if (detail.Length == 0)
                    detail.Append("no rejection or orphan samples");
                detail.Append(" | ").Append(rejections.Format());
                for (int index = 0; index < rejectionSamples.Length; index++)
                    if (!string.IsNullOrEmpty(rejectionSamples[index]))
                        AppendTopologyDetail(detail,
                            "firstReject(" + (TopologyDiagnosticDisposition)index + ")=" +
                            rejectionSamples[index]);
            }
            GateBridgeInfo[] combinationArray = combinations.ToArray();
            // Deck state (alive transition, moat cells) is not part of MixRoutePolicy, so the
            // computed deck cells themselves decide whether a stored policy may be reused.
            bool deckClosure = DeckClosureActive;
            fingerprint = MixSignature(fingerprint, deckClosure ? DeckClosureMarker : 0u);
            if (deckClosure) fingerprint = MixGateDecks(tileApi, fingerprint, combinationArray);
            RouteTilePolicySnapshot routePolicy = previous.Fingerprint == fingerprint
                ? previous.RoutePolicy
                : BuildRoutePolicySnapshot(tileApi, fingerprint, combinationArray, deckClosure);
            return new TopologySnapshot(
                fingerprint, combinationArray, detail?.ToString(), rejections, routePolicy);
        }

        private ulong ComputeGateAccessFingerprint(out int recordCapacity)
        {
            slotlessBridgeScratch.Clear();
            GameBuildingManagerAPI buildings = GameBuildingManagerAPI.Instance;
            recordCapacity = buildings.GetBuildingsAsSpan().Length + 1;
            var entries = GamePathingManagerAPI.Instance.GetPathConnectionArray();
            ulong fingerprint = 1469598103934665603UL ^ unchecked((ulong)APIShared.GateAccessRules.Version);
            for (int index = 0; index < entries.Length; index++)
            {
                PathConnectionRecord* entry = entries.GetValuePointer(index);
                if (entry == null || entry->r_IsActive == 0 || entry->r_BuildingId <= 0)
                    continue;
                unchecked
                {
                    fingerprint = (fingerprint ^ (uint)entry->r_BuildingId) * 1099511628211UL;
                    fingerprint = (fingerprint ^ entry->r_SubjectGlobalId) * 1099511628211UL;
                    if (APIShared.BuildingAccess.TryGetById(buildings, entry->r_BuildingId, out GameBuilding* gate, out _) &&
                        gate != null)
                    {
                        fingerprint = MixAccessIdentity(fingerprint, in *gate);
                    }
                }
            }
            if (!DrawbridgeDeckClosure.GroundPortalsActive) return fingerprint;
            Span<GameBuilding> span = buildings.GetBuildingsAsSpan();
            for (int index = 0; index < span.Length; index++)
            {
                ref GameBuilding gate = ref span[index];
                int gateId = index + 1;
                if (!IsGatehouseBuildingType(gate.r_BuildingType) ||
                    !DrawbridgeDeckClosure.TryGetSlotlessBridgeGate(gateId, gate.r_GlobalId, out _)) continue;
                slotlessBridgeScratch.Add(gateId);
                fingerprint = MixAccessIdentity(MixSignature(fingerprint, (uint)gateId), in gate);
            }
            return fingerprint;
        }

        private static ulong MixAccessIdentity(ulong fingerprint, in GameBuilding gate)
        {
            fingerprint = MixSignature(fingerprint, gate.r_GlobalId);
            fingerprint = MixSignature(fingerprint, (uint)gate.r_PlayerIdOwner);
            fingerprint = MixSignature(fingerprint, (uint)gate.r_CapturedByPlayerId);
            fingerprint = MixSignature(fingerprint, (uint)gate.r_AliveState);
            fingerprint = MixSignature(fingerprint, BuildRelatedPlayerMask(gate.r_PlayerIdOwner));
            fingerprint = MixSignature(fingerprint, BuildRelatedPlayerMask(gate.r_CapturedByPlayerId));
            return MixSignature(fingerprint, BuildUnrelatedPlayerMask(gate.r_PlayerIdOwner, gate.r_CapturedByPlayerId));
        }

        private NativeGateAccessSnapshot BuildGateAccessSnapshot(ulong fingerprint, int recordCapacity)
        {
            if (recordCapacity <= 1)
                return new NativeGateAccessSnapshot(Array.Empty<NativeGateAccessRecord>(), fingerprint,
                    Array.Empty<uint>());
            var records = new NativeGateAccessRecord[recordCapacity];
            var gateGlobals = new uint[recordCapacity];
            GameBuildingManagerAPI buildings = GameBuildingManagerAPI.Instance;
            Span<GameBuilding> buildingSpan = buildings.GetBuildingsAsSpan();
            for (int spanIndex = 0; spanIndex < buildingSpan.Length; spanIndex++)
            {
                ref GameBuilding building = ref buildingSpan[spanIndex];
                if (IsGatehouseBuildingType(building.r_BuildingType) &&
                    IsDiagnosticActive(building.r_AliveState) && building.r_GlobalId != 0)
                    gateGlobals[spanIndex + 1] = building.r_GlobalId;
            }
            var entries = GamePathingManagerAPI.Instance.GetPathConnectionArray();
            for (int index = 0; index < entries.Length; index++)
            {
                PathConnectionRecord* entry = entries.GetValuePointer(index);
                if (entry == null || entry->r_IsActive == 0 || entry->r_BuildingId <= 0 ||
                    entry->r_BuildingId >= records.Length || records[entry->r_BuildingId].Valid ||
                    !APIShared.BuildingAccess.TryGetById(buildings, entry->r_BuildingId, out GameBuilding* gate, out _) ||
                    gate == null || !IsDiagnosticActive(gate->r_AliveState) ||
                    !IsGatehouseBuildingType(gate->r_BuildingType) ||
                    gate->r_GlobalId == 0 || gate->r_GlobalId != entry->r_SubjectGlobalId)
                    continue;
                records[entry->r_BuildingId] = MakeGateAccessRecord(entry->r_BuildingId, in *gate);
            }
            foreach (int gate in slotlessBridgeScratch)
                records[gate] = MakeGateAccessRecord(gate, in buildingSpan[gate - 1]);
            return new NativeGateAccessSnapshot(records, fingerprint, gateGlobals,
                slotlessBridgeGateIds: slotlessBridgeScratch.ToArray());
        }

        private static NativeGateAccessRecord MakeGateAccessRecord(int gateId, in GameBuilding gate)
        {
            ushort effective = BuildEffectiveMask(gateId, gate.r_GlobalId, gate.r_PlayerIdOwner, gate.r_CapturedByPlayerId);
            ushort baseline = BuildUnrelatedPlayerMask(gate.r_PlayerIdOwner, gate.r_CapturedByPlayerId);
            return new NativeGateAccessRecord(true, gate.r_PlayerIdOwner, gate.r_CapturedByPlayerId,
                BuildRelatedPlayerMask(gate.r_PlayerIdOwner), BuildRelatedPlayerMask(gate.r_CapturedByPlayerId),
                effective, unchecked((ushort)(baseline ^ effective)));
        }

        private static ulong MixSignature(ulong hash, uint value)
        {
            unchecked { return (hash ^ value) * 1099511628211UL; }
        }

        private static bool TryFindUniqueAdjacentGate(
            TileDiagnostic[] bridgeTiles,
            int bridgeOwner,
            Dictionary<int, GateBridgeInfo> gates,
            out GateBridgeInfo match)
        {
            match = default;
            RouteTilePoint[] bridge = ToFootprintPoints(bridgeTiles);
            var candidates = new List<GateBridgeInfo>();
            var points = new List<RouteTilePoint[]>();
            foreach (KeyValuePair<int, GateBridgeInfo> pair in gates)
            {
                candidates.Add(pair.Value);
                points.Add(ToFootprintPoints(pair.Value.Tiles));
            }
            bool[] eligible = new bool[candidates.Count];
            for (int index = 0; index < candidates.Count; index++)
                eligible[index] = candidates[index].Owner == bridgeOwner;
            int selected = EnemyGatePathfindingPolicy.FindUniqueAdjacentCandidate(
                bridge, points.ToArray(), eligible);
            if (selected < 0)
                return false;
            match = candidates[selected];
            return true;
        }

        private static RouteTilePoint[] ToFootprintPoints(TileDiagnostic[] tiles)
        {
            var points = new List<RouteTilePoint>();
            if (tiles != null)
            {
                for (int index = 0; index < tiles.Length; index++)
                    if (tiles[index].Footprint)
                        points.Add(new RouteTilePoint(tiles[index].X, tiles[index].Y));
            }
            return points.ToArray();
        }

        private static ulong ComputeTopologySignature(ulong accessFingerprint)
        {
            ulong signature = MixSignature(accessFingerprint, DeckClosureActive ? DeckClosureMarker : 0u);
            if (DrawbridgeDeckClosure.GroundPortalsActive)
                signature = MixSignature(signature, SlotlessBridgeMarker);
            GameTileManagerAPI tiles = GameTileManagerAPI.Instance;
            Span<GameBuilding> buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int index = 0; index < buildings.Length; index++)
            {
                ref GameBuilding building = ref buildings[index];
                if (!IsGatehouseBuildingType(building.r_BuildingType) &&
                    building.r_BuildingType != eStructs.STRUCT_DRAWBRIDGE)
                    continue;
                if (!IsDiagnosticActive(building.r_AliveState) || building.r_GlobalId == 0)
                    continue;
                unchecked
                {
                    signature = MixSignature(signature, (uint)(index + 1));
                    signature = MixSignature(signature, (uint)building.r_BuildingType);
                    signature = MixSignature(signature, building.r_GlobalId);
                    signature = MixSignature(signature, (uint)building.r_PlayerIdOwner);
                    signature = MixSignature(signature, (uint)building.r_CapturedByPlayerId);
                    signature = MixSignature(signature, (uint)building.r_GatehouseId);
                    signature = MixSignature(signature, building.r_TilePositionXBegin);
                    signature = MixSignature(signature, building.r_TilePositionYBegin);
                    signature = MixSignature(signature, building.r_OccupyTileGridSize);
                    TryReadSparseFootprint(tiles, index + 1, ref building, null,
                        out SparseFootprintAccumulator footprint);
                    signature = MixSignature(signature, (uint)footprint.Status);
                    signature = MixSignature(signature, (uint)footprint.ValidTileCount);
                    signature = MixSignature(signature, (uint)footprint.EmptyCellCount);
                    signature = MixSignature(signature, footprint.InvalidTileId);
                    signature = MixSignature(signature, (uint)(footprint.InvalidCellIndex + 1));
                    signature = MixSignature(signature, (uint)footprint.Fingerprint);
                    signature = MixSignature(signature, (uint)(footprint.Fingerprint >> 32));

                }
            }

            var connections = GamePathingManagerAPI.Instance.GetPathConnectionArray();
            for (int index = 0; index < connections.Length; index++)
            {
                PathConnectionRecord* record = connections.GetValuePointer(index);
                if (record == null || record->r_IsActive == 0 || record->r_BuildingId <= 0)
                    continue;
                int buildingIndex = record->r_BuildingId - 1;
                if (buildingIndex < 0 || buildingIndex >= buildings.Length)
                    continue;
                ref GameBuilding gate = ref buildings[buildingIndex];
                if (!IsDiagnosticActive(gate.r_AliveState) || gate.r_GlobalId == 0 ||
                    !IsGatehouseBuildingType(gate.r_BuildingType) ||
                    gate.r_GlobalId != record->r_SubjectGlobalId)
                    continue;
                unchecked
                {
                    signature = MixSignature(signature, (uint)index);
                    signature = MixSignature(signature, (uint)record->r_BuildingId);
                    signature = MixSignature(signature, (uint)record->r_SubjectGlobalId);
                    signature = MixSignature(signature, (uint)record->r_EntryTileId);
                    signature = MixSignature(signature, (uint)record->r_ExitTileId);
                    signature = MixSignature(signature, (uint)record->r_EntryTilePositionX);
                    signature = MixSignature(signature, (uint)record->r_EntryTilePositionY);
                    signature = MixSignature(signature, (uint)record->r_ExitTilePositionX);
                    signature = MixSignature(signature, (uint)record->r_ExitTilePositionY);
                    signature = MixSignature(signature, (uint)record->r_SubtypeOrOrientation);
                }
            }
            return signature;
        }

        private RouteTilePolicySnapshot BuildRoutePolicySnapshot(
            GameTileManagerAPI tiles,
            ulong fingerprint,
            GateBridgeInfo[] combinations,
            bool deckClosure)
        {
            int maskedDeckEdges = 0;
            byte[][] directionMasks = new byte[9][];
            var edgeOwners = new GateEdgeOwnership[9];
            // TEMP_GATE_ROUTE_ACCEPTANCE: geometry before player permissions, detail mode only.
            var diagnosticGateEdges = detailedDiagnostics ? new GateEdgeOwnership() : null;
            var gatesById = new Dictionary<int, GateBridgeInfo>();
            var bridgesByGateId = new Dictionary<int, GateBridgeInfo>();
            for (int index = 0; index < combinations.Length; index++)
            {
                GateBridgeInfo candidate = combinations[index];
                if (candidate.GateId > 0 && candidate.BridgeId == 0)
                    gatesById[candidate.GateId] = candidate;
                else if (candidate.GateId > 0 && candidate.BridgeId > 0 &&
                    !bridgesByGateId.ContainsKey(candidate.GateId))
                    bridgesByGateId.Add(candidate.GateId, candidate);
            }
            var gateIdentities = new Dictionary<int, RouteTilePolicySnapshot.GateIdentity>();
            foreach (var pair in gatesById)
                gateIdentities.Add(pair.Key, new RouteTilePolicySnapshot.GateIdentity(pair.Value.GateGlobal,
                    pair.Value.Owner, pair.Value.CapturedBy,
                    pair.Value.LinkMethod == SlotlessBridgeLink ? CollectBlockedPlayers(pair.Value) : (ushort)0));
            var axisDiagnostics = detailedDiagnostics ? new StringBuilder() : null;
            int maskedDirectedEdges = 0;
            int ambiguousPassages = 0;
            var missingRequiredMasks = new List<int>();
            var maskedGates = new HashSet<int>();
            HashSet<int> coveredSlotlessGates = null;
            for (int infoIndex = 0; infoIndex < combinations.Length; infoIndex++)
            {
                GateBridgeInfo info = combinations[infoIndex];
                bool isGate = info.GateId > 0 && info.BridgeId == 0;
                // Bridge linkage supplies gate identity and axis only.
                if (!isGate)
                    continue;
                bool required = Array.Exists(info.UnrelatedByPlayer, value => value);
                bool slotless = info.LinkMethod == SlotlessBridgeLink;
                gatesById.TryGetValue(info.GateId, out GateBridgeInfo gateInfo);
                bridgesByGateId.TryGetValue(info.GateId, out GateBridgeInfo linkedBridge);
                if (TryResolvePassageAxis(info, gateInfo, linkedBridge,
                        out bool horizontalPassage, out PassageAxisSource axisSource))
                {
                    if (diagnosticGateEdges != null)
                        ClearGatehouseOuterDirections(tiles, info, horizontalPassage, null, diagnosticGateEdges, info.GateId,
                            out _, out _, out _, out _, out _, out _);
                    int entityEdges = 0;
                    bool slotlessCoverage = slotless;
                    int firstFrom = -1, firstTo = -1, firstDirection = -1;
                    int secondFrom = -1, secondTo = -1, secondDirection = -1;
                    for (int player = 1; player <= 8; player++)
                    {
                        if (player >= info.UnrelatedByPlayer.Length ||
                            !info.UnrelatedByPlayer[player])
                            continue;
                        byte[] masks = directionMasks[player];
                        bool created = masks == null;
                        if (masks == null)
                        {
                            masks = new byte[GateRoutingNativeLayout.MaximumTileIdExclusive];
                            for (int index = 0; index < masks.Length; index++) masks[index] = 0xFF;
                            directionMasks[player] = masks;
                        }
                        GateEdgeOwnership ownership = edgeOwners[player] ??
                            (edgeOwners[player] = new GateEdgeOwnership());
                        int sampleFrom, sampleTo, sampleDirection;
                        int sampleFrom2, sampleTo2, sampleDirection2;
                        int changedEdges = ClearGatehouseOuterDirections(
                                tiles, info, horizontalPassage, masks, ownership, info.GateId,
                                out sampleFrom, out sampleTo, out sampleDirection,
                                out sampleFrom2, out sampleTo2, out sampleDirection2);
                        int deckEdges = deckClosure ? ClearDrawbridgeDeckEntries(tiles, info, masks, ownership) : 0;
                        maskedDeckEdges += deckEdges;
                        if (slotless && (changedEdges == 0 || deckEdges == 0)) slotlessCoverage = false;
                        if (changedEdges == 0 && deckEdges == 0 && created)
                            directionMasks[player] = null;
                        else if (changedEdges > 0)
                        {
                            entityEdges = Math.Max(entityEdges, changedEdges);
                            if (firstFrom < 0)
                            {
                                firstFrom = sampleFrom;
                                firstTo = sampleTo;
                                firstDirection = sampleDirection;
                                secondFrom = sampleFrom2;
                                secondTo = sampleTo2;
                                secondDirection = sampleDirection2;
                            }
                        }
                    }
                    if (slotlessCoverage)
                        (coveredSlotlessGates ??= new HashSet<int>()).Add(info.GateId);
                    if (entityEdges == 0)
                    {
                        if (required) { ambiguousPassages++; missingRequiredMasks.Add(info.GateId); }
                        AppendAxisDiagnostic(axisDiagnostics, info, horizontalPassage,
                            axisSource, 0, firstFrom, firstTo, firstDirection,
                            secondFrom, secondTo, secondDirection, required ? "missing-mask" : "not-required");
                    }
                    else
                    {
                        maskedDirectedEdges += entityEdges;
                        maskedGates.Add(info.GateId);
                        AppendAxisDiagnostic(axisDiagnostics, info, horizontalPassage,
                            axisSource, entityEdges, firstFrom, firstTo, firstDirection,
                            secondFrom, secondTo, secondDirection,
                            "entry-exit-outer");
                    }
                }
                else
                {
                    ambiguousPassages++;
                    if (required) missingRequiredMasks.Add(info.GateId);
                    AppendAxisDiagnostic(axisDiagnostics, info, false,
                        PassageAxisSource.None, 0, -1, -1, -1,
                        -1, -1, -1, "ambiguous");
                }
            }
            if (axisDiagnostics != null && maskedDeckEdges > 0)
                axisDiagnostics.Append(" deckEntryEdges=").Append(maskedDeckEdges);
            return new RouteTilePolicySnapshot(
                directionMasks, fingerprint, maskedDirectedEdges, ambiguousPassages,
                axisDiagnostics == null || axisDiagnostics.Length == 0 ? "none" : axisDiagnostics.ToString(), edgeOwners, gateIdentities, diagnosticGateEdges, missingRequiredMasks.ToArray(), maskedGates, coveredSlotlessGates);
        }

        private static bool TryResolvePassageAxis(
            GateBridgeInfo info,
            GateBridgeInfo gate,
            GateBridgeInfo linkedBridge,
            out bool horizontal,
            out PassageAxisSource source)
        {
            GateBridgeInfo coordinateSource = gate.GateId > 0 ? gate : info;
            if (!TryGetFootprintBounds(coordinateSource.Tiles,
                    out int gateMinX, out int gateMinY, out int gateMaxX, out int gateMaxY))
            {
                horizontal = false;
                source = PassageAxisSource.None;
                return false;
            }
            int bridgeMinX = 0, bridgeMinY = 0, bridgeMaxX = 0, bridgeMaxY = 0;
            bool hasBridge = linkedBridge.BridgeId > 0 && TryGetFootprintBounds(
                linkedBridge.Tiles, out bridgeMinX, out bridgeMinY,
                out bridgeMaxX, out bridgeMaxY);
            bool coordinatesAvailable =
                coordinateSource.EntryX != coordinateSource.ExitX ||
                coordinateSource.EntryY != coordinateSource.ExitY;
            return PassageAxisResolver.TryResolve(
                coordinatesAvailable,
                coordinateSource.EntryX, coordinateSource.EntryY,
                coordinateSource.ExitX, coordinateSource.ExitY,
                gateMinX, gateMinY, gateMaxX, gateMaxY,
                hasBridge, bridgeMinX, bridgeMinY, bridgeMaxX, bridgeMaxY,
                out horizontal, out source);
        }

        private static bool TryGetFootprintBounds(
            TileDiagnostic[] diagnostics,
            out int minX, out int minY, out int maxX, out int maxY)
        {
            minX = minY = int.MaxValue;
            maxX = maxY = int.MinValue;
            for (int index = 0; index < diagnostics.Length; index++)
            {
                TileDiagnostic tile = diagnostics[index];
                if (!tile.Footprint) continue;
                minX = Math.Min(minX, tile.X); maxX = Math.Max(maxX, tile.X);
                minY = Math.Min(minY, tile.Y); maxY = Math.Max(maxY, tile.Y);
            }
            return minX <= maxX && minY <= maxY;
        }

        private static void AppendAxisDiagnostic(
            StringBuilder text,
            GateBridgeInfo info,
            bool horizontal,
            PassageAxisSource source,
            int edges,
            int firstFrom,
            int firstTo,
            int firstDirection,
            int secondFrom,
            int secondTo,
            int secondDirection,
            string barrier)
        {
            if (text == null) return;
            if (text.Length > 0) text.Append(';');
            text.Append(info.BridgeId > 0 ? "bridge#" : "gate#")
                .Append(info.BridgeId > 0 ? info.BridgeId : info.GateId)
                .Append("/axis=").Append(source == PassageAxisSource.None
                    ? "ambiguous" : horizontal ? "horizontal" : "vertical")
                .Append("/axisSource=").Append(source)
                .Append("/gateId=").Append(info.GateId).Append("/gateGlobal=").Append(info.GateGlobal)
                .Append("/bridgeId=").Append(info.BridgeId).Append("/bridgeGlobal=").Append(info.BridgeGlobal)
                .Append("/barrier=").Append(barrier)
                .Append("/maskedEdges=").Append(edges)
                .Append("/firstEdge=").Append(firstFrom).Append("->").Append(firstTo)
                .Append("/dir=").Append(firstDirection < 0 ? "none" :
                    "0x" + (1 << firstDirection).ToString("X2"))
                .Append("/secondEdge=").Append(secondFrom).Append("->").Append(secondTo)
                .Append("/dir=").Append(secondDirection < 0 ? "none" :
                    "0x" + (1 << secondDirection).ToString("X2"));
        }

        // Drawbridge deck entry mask. Only consistent together with the region closure of
        // DrawbridgeDeckClosure (same setting): without it a masked deck inside an accepted
        // region would cause failing searches, so the mask follows its IsActive state.
        private const uint DeckClosureMarker = 0xB41D6E5u;
        private const uint SlotlessBridgeMarker = 0xB41D6E6u;
        private const string SlotlessBridgeLink = "slotless-bridge-apertures";
        private static bool DeckClosureActive => DrawbridgeDeckClosure.IsActive;

        // Deck = mapper cell with a moat task index, exactly the cells Vanilla blocks when
        // raising (0x645C0). The mapper pointer comes from the installed, hash-bound closure.
        private const int DrawbridgeFootprintCells = DrawbridgeDeckClosure.FootprintCells;
        private static ReadOnlySpan<int> DeckDx => PathTileDirections.Dx;
        private static ReadOnlySpan<int> DeckDy => PathTileDirections.Dy;

        // Deck cells of the live drawbridge of the gate owner whose footprint holds the endpoint.
        private static int CollectGateDeck(GameTileManagerAPI tiles, int endpointTile, int gateOwner, Span<int> deck)
        {
            Span<UInt16> structures = tiles.GetStructureLayer();
            if ((uint)endpointTile >= (uint)structures.Length) return 0;
            int bridgeId = structures[endpointTile];
            if (bridgeId <= 0 || !APIShared.BuildingAccess.TryGetById(bridgeId, out GameBuilding* bridge, out _) || bridge == null ||
                bridge->r_BuildingType != eStructs.STRUCT_DRAWBRIDGE || bridge->r_AliveState != AliveState.IsAlive ||
                bridge->r_PlayerIdOwner != gateOwner)
                return 0;
            int orientation = bridge->r_SpriteVariationIndex;
            if (orientation < 0 || orientation > 6 || (orientation & 1) != 0) return 0;
            int* mapper = DrawbridgeDeckClosure.DeckMapper(orientation);
            if (mapper == null) return 0;
            uint* occupied = &bridge->r_OccupiedTileIdsArrayBegin;
            Span<UInt16> moatTasks = GamePathingManagerAPI.Instance.GetMoatWorkTaskIndexGrid();
            int count = 0;
            for (int cell = 0; cell < DrawbridgeFootprintCells && count < deck.Length; cell++)
            {
                uint tile = occupied[cell];
                if (mapper[cell] == 0 || tile >= (uint)moatTasks.Length || moatTasks[(int)tile] == 0) continue;
                deck[count++] = (int)tile;
            }
            return count;
        }

        private static ulong MixGateDecks(GameTileManagerAPI tiles, ulong hash, GateBridgeInfo[] combinations)
        {
            Span<int> deck = stackalloc int[DrawbridgeFootprintCells];
            for (int index = 0; index < combinations.Length; index++)
            {
                GateBridgeInfo info = combinations[index];
                if (info.GateId <= 0 || info.BridgeId != 0) continue;
                for (int side = 0; side < 2; side++)
                {
                    int endpoint = side == 0 ? info.EntryTile : info.ExitTile;
                    if (side == 1 && endpoint == info.EntryTile) break;
                    int count = CollectGateDeck(tiles, endpoint, info.Owner, deck);
                    hash = MixSignature(hash, (uint)count);
                    for (int cell = 0; cell < count; cell++) hash = MixSignature(hash, (uint)deck[cell]);
                }
            }
            return hash;
        }

        // Blocks every edge INTO the deck for a player the gate does not admit. Leaving the deck
        // stays possible, so a unit that is already on it is never trapped by the mask.
        private static int ClearDrawbridgeDeckEntries(GameTileManagerAPI tiles, GateBridgeInfo info, byte[] masks, GateEdgeOwnership ownership)
        {
            if (masks == null) return 0;
            int changed = ClearDeckEntriesAt(tiles, info.EntryTile, info, masks, ownership);
            if (info.ExitTile != info.EntryTile)
                changed += ClearDeckEntriesAt(tiles, info.ExitTile, info, masks, ownership);
            return changed;
        }

        private static int ClearDeckEntriesAt(GameTileManagerAPI tiles, int endpointTile, GateBridgeInfo info, byte[] masks, GateEdgeOwnership ownership)
        {
            Span<int> deck = stackalloc int[DrawbridgeFootprintCells];
            int deckCount = CollectGateDeck(tiles, endpointTile, info.Owner, deck);
            int changed = 0;
            for (int i = 0; i < deckCount; i++)
            {
                if ((uint)deck[i] >= (uint)masks.Length) continue;
                var at = tiles.GetTileVectorFromId(deck[i]);
                for (int direction = 0; direction < 8; direction++)
                {
                    int x = at.X + DeckDx[direction], y = at.Y + DeckDy[direction];
                    if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                    int neighbour = tiles.GetTileId(x, y);
                    if ((uint)neighbour >= (uint)masks.Length || deck.Slice(0, deckCount).IndexOf(neighbour) >= 0) continue;
                    int inward = (direction + 4) & 7; // from the neighbour into the deck cell
                    byte before = masks[neighbour];
                    masks[neighbour] = unchecked((byte)(before & ~(1 << inward)));
                    if (masks[neighbour] != before) { changed++; ownership.Record(neighbour, inward, info.GateId); }
                }
            }
            return changed;
        }

        private static int ClearGatehouseOuterDirections(
            GameTileManagerAPI tiles, GateBridgeInfo info,
            bool horizontalPassage, byte[] masks, GateEdgeOwnership ownership, int gateId,
            out int firstFrom, out int firstTo, out int firstDirection,
            out int secondFrom, out int secondTo, out int secondDirection)
        {
            firstFrom = firstTo = firstDirection = secondFrom = secondTo = secondDirection = -1;
            if (!TryGetFootprintBounds(info.Tiles, out int minX, out int minY, out int maxX, out int maxY)) return 0;
            return GatePassageMask.ClearGatehouseOuterDirections(
                (x, y) => tiles.IsTileInsideMapBounds(x, y) ? tiles.GetTileId(x, y) : -1,
                minX, minY, maxX, maxY, info.EntryX, info.EntryY, info.ExitX, info.ExitY,
                horizontalPassage, masks, ownership, gateId,
                out firstFrom, out firstTo, out firstDirection, out secondFrom, out secondTo, out secondDirection);
        }

        private static bool TryCollectBuildingTiles(GameTileManagerAPI tiles, int buildingId,
            ref GameBuilding building, out TileDiagnostic[] diagnostics,
            out SparseFootprintAccumulator footprintSummary)
        {
            diagnostics = Array.Empty<TileDiagnostic>();
            var footprint = new HashSet<int>();
            if (!TryReadSparseFootprint(tiles, buildingId, ref building, footprint, out footprintSummary))
                return false;
            diagnostics = BuildTileDiagnostics(tiles, footprint);
            return diagnostics.Length != 0;
        }

        private static bool TryReadSparseFootprint(
            GameTileManagerAPI tiles,
            int buildingId,
            ref GameBuilding building,
            HashSet<int> destination,
            out SparseFootprintAccumulator summary)
        {
            if (building.r_BuildingType == eStructs.STRUCT_GATE_MAIN && building.r_OccupyTileGridSize == 7)
                return TryReadLargeGateFootprint(tiles, buildingId, building, destination, out summary);
            summary = new SparseFootprintAccumulator(building.r_OccupyTileGridSize);
            if (summary.Status == SparseFootprintStatus.InvalidGridSize)
                return false;

            fixed (GameBuilding* buildingPointer = &building)
            {
                uint* occupiedTileIds = &buildingPointer->r_OccupiedTileIdsArrayBegin;
                for (int index = 0; index < summary.CellCount; index++)
                {
                    uint rawTileId = occupiedTileIds[index];
                    if (rawTileId == 0)
                    {
                        summary.AddCell(index, 0, false, 0, 0);
                        continue;
                    }
                    bool valid = rawTileId <= int.MaxValue &&
                        tiles.IsValidTileId(unchecked((int)rawTileId));
                    if (!valid)
                    {
                        summary.AddCell(index, rawTileId, false, 0, 0);
                        return false;
                    }
                    int tileId = unchecked((int)rawTileId);
                    UnmanagedVector2<ushort> position = tiles.GetTileVectorFromId(tileId);
                    summary.AddCell(index, rawTileId, true, position.X, position.Y);
                    destination?.Add(tileId);
                }
            }
            return summary.IsValid;
        }

        private static bool TryReadLargeGateFootprint(GameTileManagerAPI tiles, int buildingId,
            GameBuilding building, HashSet<int> destination, out SparseFootprintAccumulator summary)
        {
            summary = SparseFootprintAccumulator.ReconstructedLargeGate();
            var seeds = new List<ConnectedGateFootprint.Cell>();
            uint* inlineTiles = &building.r_OccupiedTileIdsArrayBegin;
            for (int index = 0; index < SparseFootprintAccumulator.MaximumCellCount; index++)
            {
                uint raw = inlineTiles[index];
                if (raw == 0) continue;
                if (raw > int.MaxValue || !tiles.IsValidTileId((int)raw) ||
                    tiles.GetTileBuildingId((int)raw) != buildingId)
                {
                    summary.Reject(SparseFootprintStatus.IncompleteGeometry); return false;
                }
                var point = tiles.GetTileVectorFromId((int)raw);
                seeds.Add(new ConnectedGateFootprint.Cell((int)raw, point.X, point.Y));
            }
            if (!ConnectedGateFootprint.TryCollect(buildingId, seeds, (x, y) =>
                {
                    if (!tiles.IsTileInsideMapBounds(x, y)) return null;
                    int id = tiles.GetTileId(x, y);
                    if (!tiles.IsValidTileId(id) || tiles.GetTileBuildingId(id) != buildingId) return null;
                    var position = tiles.GetTileVectorFromId(id);
                    if (position.X != x || position.Y != y) return null;
                    return new ConnectedGateFootprint.Cell(id, x, y);
                }, out ConnectedGateFootprint.Cell[] cells))
            {
                summary.Reject(SparseFootprintStatus.IncompleteGeometry); return false;
            }
            var live = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            if (buildingId <= 0 || buildingId > live.Length ||
                !ReadFootprintIdentity(buildingId, building).Matches(ReadFootprintIdentity(buildingId, live[buildingId - 1])))
            {
                summary.Reject(SparseFootprintStatus.IdentityChanged); return false;
            }
            for (int index = 0; index < cells.Length; index++)
            {
                var cell = cells[index];
                summary.AddCell(index, (uint)cell.Id, true, cell.X, cell.Y);
            }
            foreach (var cell in cells) destination?.Add(cell.Id);
            return summary.IsValid;
        }

        private static GateFootprintIdentity ReadFootprintIdentity(int buildingId, GameBuilding building) =>
            new GateFootprintIdentity(buildingId, building.r_GlobalId, (int)building.r_BuildingType,
                (int)building.r_AliveState, building.r_PlayerIdOwner, building.r_CapturedByPlayerId,
                building.r_OccupyTileGridSize, building.r_TilePositionXBegin, building.r_TilePositionYBegin);

        private static string FormatFootprintFailure(
            GameBuilding building,
            SparseFootprintAccumulator footprint,
            int entryTile,
            int exitTile,
            string context)
        {
            return $"{context}; reason={footprint.Status}; type={(int)building.r_BuildingType}; " +
                $"grid={building.r_OccupyTileGridSize}; start={building.r_TilePositionXBegin}/" +
                $"{building.r_TilePositionYBegin}; valid={footprint.ValidTileCount}; " +
                $"holes={footprint.EmptyCellCount}; invalidCell={footprint.InvalidCellIndex}; " +
                $"invalidTile={footprint.InvalidTileId}; entry={entryTile}; exit={exitTile}";
        }

        private static TileDiagnostic[] CollectDoorTiles(
            GameTileManagerAPI tiles, int entryTile, int exitTile)
        {
            var footprint = new HashSet<int>();
            if (tiles.IsValidTileId(entryTile)) footprint.Add(entryTile);
            if (tiles.IsValidTileId(exitTile)) footprint.Add(exitTile);
            return BuildTileDiagnostics(tiles, footprint, false);
        }

        private static TileDiagnostic[] BuildTileDiagnostics(
            GameTileManagerAPI tiles, HashSet<int> footprint, bool isFootprint = true)
        {
            var all = new Dictionary<int, bool>();
            foreach (int tileId in footprint)
            {
                all[tileId] = true;
                var position = tiles.GetTileVectorFromId(tileId);
                AddPerimeter(tiles, all, footprint, position.X - 1, position.Y);
                AddPerimeter(tiles, all, footprint, position.X + 1, position.Y);
                AddPerimeter(tiles, all, footprint, position.X, position.Y - 1);
                AddPerimeter(tiles, all, footprint, position.X, position.Y + 1);
            }

            var result = new List<TileDiagnostic>(all.Count);
            foreach (KeyValuePair<int, bool> pair in all)
            {
                int tileId = pair.Key;
                var position = tiles.GetTileVectorFromId(tileId);
                result.Add(new TileDiagnostic(tileId, position.X, position.Y, isFootprint && pair.Value,
                    ReadPcl(tiles, tileId), tiles.TileManager.GatePathGrid[tileId],
                    tiles.GetTileBuildingId(tileId), unchecked((int)tiles.GetTilePropertyFlag(tileId)),
                    tiles.IsTileWalkableAndUnoccupied(tileId)));
            }
            result.Sort((left, right) => left.TileId.CompareTo(right.TileId));
            return result.ToArray();
        }

        private static int[] CollectRelevantPcls(TileDiagnostic[] tiles)
        {
            var pcls = new HashSet<int>();
            foreach (TileDiagnostic tile in tiles)
                if (tile.Pcl >= 0) pcls.Add(tile.Pcl);
            return ToArray(pcls);
        }

        private static bool[] BuildUnrelatedPlayers(int owner, int captured, int gateId=0, uint global=0)
        {
            bool[] unrelated = new bool[9];
            for (int player = 1; player <= 8; player++)
            {
                unrelated[player] = GateRoutingFeature.IsBlocked(player,gateId,global,owner,captured,
                    EnemyGatePathfindingPolicy.IsUnrelatedGateCombination(player, owner, captured, IsValidPlayer, AreAllied));
            }
            return unrelated;
        }

        private static ushort BuildEffectiveMask(int gate,uint global,int owner,int captured)
        {
            ushort mask=0;
            for(int player=1;player<=8;player++)if(GateRoutingFeature.IsBlocked(player,gate,global,owner,captured,
                EnemyGatePathfindingPolicy.IsUnrelatedGateCombination(player,owner,captured,IsValidPlayer,AreAllied)))mask|=(ushort)(1<<player);
            return mask;
        }

        private static ushort BuildUnrelatedPlayerMask(int owner, int captured)
        {
            ushort mask = 0;
            for (int player = 1; player <= 8; player++)
            {
                if (EnemyGatePathfindingPolicy.IsUnrelatedGateCombination(
                        player, owner, captured, IsValidPlayer, AreAllied))
                    mask |= unchecked((ushort)(1 << player));
            }
            return mask;
        }

        internal static ushort BuildRelatedPlayerMask(int subject)
        {
            if (!IsValidPlayer(subject))
                return 0;
            ushort mask = 0;
            for (int player = 1; player <= 8; player++)
                if (IsValidPlayer(player) && AreAllied(player, subject))
                    mask |= unchecked((ushort)(1 << player));
            return mask;
        }

        private static void AppendTopologyDetail(StringBuilder detail, string value)
        {
            if (detail.Length > 0) detail.Append(" | ");
            detail.Append(value);
        }

        private static void RecordRejection(
            ref TopologyRejections rejections,
            string[] samples,
            TopologyDiagnosticDisposition disposition,
            int buildingId,
            uint globalId,
            int owner,
            int captured,
            int aliveState,
            string note)
        {
            rejections.Add(disposition);
            int index = (int)disposition;
            if (samples == null || index < 0 || index >= samples.Length ||
                samples[index] != null)
                return;
            samples[index] = $"building={buildingId}/global={globalId}/owner={owner}/" +
                $"captured={captured}/alive={aliveState}/note={note}";
        }

        private static string FormatOrphanBridge(
            int bridgeId,
            GameBuilding bridge,
            int rawGatehouseId,
            TileDiagnostic[] tiles,
            Dictionary<int, GateBridgeInfo> gateInfos)
        {
            List<KeyValuePair<int, int>> candidates = GetSpatialGateCandidates(tiles, gateInfos);
            var text = new StringBuilder();
            bool hasBridgeBounds = TryGetFootprintBounds(tiles,
                out int bridgeMinX, out int bridgeMinY, out int bridgeMaxX, out int bridgeMaxY);
            text.Append("orphanBridge#").Append(bridgeId).Append("/g").Append(bridge.r_GlobalId)
                .Append(" state=").Append((int)bridge.r_AliveState)
                .Append(" owner=").Append(bridge.r_PlayerIdOwner)
                .Append(" captured=").Append(bridge.r_CapturedByPlayerId)
                .Append(" rawGatehouseId=").Append(rawGatehouseId)
                .Append(" bounds=");
            if (hasBridgeBounds)
                text.Append(bridgeMinX).Append('/').Append(bridgeMinY).Append('-')
                    .Append(bridgeMaxX).Append('/').Append(bridgeMaxY);
            else
                text.Append("unavailable");
            text
                .Append(" pcls=").Append(string.Join("/", CollectRelevantPcls(tiles)))
                .Append(" footprintAdjacentSameOwnerGates=[");
            bool firstAdjacent = true;
            RouteTilePoint[] bridgePoints = ToFootprintPoints(tiles);
            foreach (KeyValuePair<int, GateBridgeInfo> pair in gateInfos)
            {
                if (pair.Value.Owner != bridge.r_PlayerIdOwner ||
                    !EnemyGatePathfindingPolicy.AreFootprintsCardinallyAdjacent(
                        bridgePoints, ToFootprintPoints(pair.Value.Tiles)))
                    continue;
                if (!firstAdjacent) text.Append(';');
                text.Append("gate#").Append(pair.Key);
                firstAdjacent = false;
            }
            text.Append("] spatialGateCandidates=[");
            for (int index = 0; index < candidates.Count && index < 8; index++)
            {
                if (index > 0) text.Append(';');
                int gateId = candidates[index].Key;
                GateBridgeInfo gate = gateInfos[gateId];
                text.Append("gate#").Append(gateId).Append("/g").Append(gate.GateGlobal)
                    .Append("/distance=").Append(candidates[index].Value);
                if (TryGetFootprintBounds(gate.Tiles,
                        out int gateMinX, out int gateMinY, out int gateMaxX, out int gateMaxY))
                    text.Append("/bounds=").Append(gateMinX).Append('/')
                        .Append(gateMinY).Append('-').Append(gateMaxX).Append('/')
                        .Append(gateMaxY);
            }
            if (candidates.Count > 8) text.Append(";+").Append(candidates.Count - 8);
            text.Append("] tiles=[");
            for (int index = 0; index < tiles.Length; index++)
            {
                if (index > 0) text.Append(';');
                text.Append(tiles[index].Format());
            }
            return text.Append(']').ToString();
        }

        private static List<KeyValuePair<int, int>> GetSpatialGateCandidates(
            TileDiagnostic[] bridgeTiles, Dictionary<int, GateBridgeInfo> gates)
        {
            var candidates = new List<KeyValuePair<int, int>>(gates.Count);
            if (!TryGetFootprintBounds(bridgeTiles,
                    out int bridgeMinX, out int bridgeMinY, out int bridgeMaxX, out int bridgeMaxY))
                return candidates;
            foreach (KeyValuePair<int, GateBridgeInfo> pair in gates)
            {
                if (!TryGetFootprintBounds(pair.Value.Tiles,
                        out int gateMinX, out int gateMinY, out int gateMaxX, out int gateMaxY))
                    continue;
                int distance = EnemyGatePathfindingPolicy.CalculateRectangleDistance(
                    bridgeMinX, bridgeMinY, bridgeMaxX, bridgeMaxY,
                    gateMinX, gateMinY, gateMaxX, gateMaxY);
                candidates.Add(new KeyValuePair<int, int>(pair.Key, distance));
            }
            candidates.Sort((left, right) =>
            {
                int compare = left.Value.CompareTo(right.Value);
                return compare != 0 ? compare : left.Key.CompareTo(right.Key);
            });
            return candidates;
        }

        private static void AddPerimeter(GameTileManagerAPI tiles, Dictionary<int, bool> all,
            HashSet<int> footprint, int x, int y)
        {
            if (!tiles.IsTileInsideMapBounds(x, y))
                return;
            int tileId = tiles.GetTileId(x, y);
            if (tileId > 0 && tiles.IsValidTileId(tileId) && !footprint.Contains(tileId) && !all.ContainsKey(tileId))
                all.Add(tileId, false);
        }

        private void LogBoundedError(ref int counter, string category, Exception ex)
        {
            int count = Interlocked.Increment(ref counter);
            if (deferredErrors != null) deferredErrors.Record(category + " / " + ex.GetType().Name, ex.Message);
            else if (count <= MaximumErrorsPerCategory)
                Shared.DebugLogHelper.LogWarning(log,
                    $"{category} ({count}/{MaximumErrorsPerCategory}): {ex.GetType().Name}: {ex.Message}");
        }

        private static int ReadPcl(GameTileManagerAPI tiles, int tileId) =>
            tileId >= 0 && tiles.IsValidTileId(tileId)
                ? GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(tileId)
                : -1;

        private static bool IsDiagnosticActive(AliveState aliveState) =>
            aliveState == AliveState.NeedsInit || aliveState == AliveState.IsAlive;

        private static bool IsGatehouseBuildingType(eStructs buildingType) =>
            buildingType == eStructs.STRUCT_GATEHOUSE ||
            buildingType == eStructs.STRUCT_GATE_MAIN ||
            buildingType == eStructs.STRUCT_GATE_INNER ||
            buildingType == eStructs.STRUCT_GATE_WOOD ||
            buildingType == eStructs.STRUCT_GATE_POSTERN;

        private static bool IsValidPlayer(int playerId) => GamePlayerManagerAPI.Instance.IsPlayerIdValid(playerId);
        private static bool AreAllied(int first, int second) => first == second ||
            GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(first, second);

        private static int[] ToArray(HashSet<int> values)
        {
            int[] result = new int[values.Count];
            values.CopyTo(result);
            Array.Sort(result);
            return result;
        }

        private static ulong MixRoutePolicy(ulong hash, GateBridgeInfo info)
        {
            unchecked
            {
                hash = (hash ^ (uint)info.GateId) * 1099511628211UL;
                hash = (hash ^ info.GateGlobal) * 1099511628211UL;
                hash = (hash ^ (uint)info.BridgeId) * 1099511628211UL;
                hash = (hash ^ info.BridgeGlobal) * 1099511628211UL;
                hash = (hash ^ (uint)info.EntryX) * 1099511628211UL;
                hash = (hash ^ (uint)info.EntryY) * 1099511628211UL;
                hash = (hash ^ (uint)info.ExitX) * 1099511628211UL;
                hash = (hash ^ (uint)info.ExitY) * 1099511628211UL;
                hash = (hash ^ CollectBlockedPlayers(info)) * 1099511628211UL;
                foreach (TileDiagnostic tile in info.Tiles)
                {
                    if (tile.Footprint)
                    {
                        hash = (hash ^ (uint)tile.TileId) * 1099511628211UL;
                    }
                }
                return hash;
            }
        }

        private static ushort CollectBlockedPlayers(GateBridgeInfo info)
        {
            ushort blocked = 0;
            for (int player = 1; player < info.UnrelatedByPlayer.Length && player <= 8; player++)
                if (info.UnrelatedByPlayer[player]) blocked |= (ushort)(1 << player);
            return blocked;
        }

        private static string FormatAccessChanges(
            NativeGateAccessSnapshot previous,
            NativeGateAccessSnapshot current,
            int limit)
        {
            NativeGateAccessRecord[] oldRecords = previous?.RecordsByBuildingId ??
                Array.Empty<NativeGateAccessRecord>();
            NativeGateAccessRecord[] newRecords = current?.RecordsByBuildingId ??
                Array.Empty<NativeGateAccessRecord>();
            int length = Math.Max(oldRecords.Length, newRecords.Length);
            var text = new StringBuilder();
            int changed = 0;
            for (int buildingId = 1; buildingId < length; buildingId++)
            {
                NativeGateAccessRecord oldRecord = buildingId < oldRecords.Length
                    ? oldRecords[buildingId] : default;
                NativeGateAccessRecord newRecord = buildingId < newRecords.Length
                    ? newRecords[buildingId] : default;
                if (oldRecord.Valid == newRecord.Valid &&
                    oldRecord.OwnerPlayerId == newRecord.OwnerPlayerId &&
                    oldRecord.CapturedByPlayerId == newRecord.CapturedByPlayerId &&
                    oldRecord.OwnerRelatedPlayers == newRecord.OwnerRelatedPlayers &&
                    oldRecord.CapturerRelatedPlayers == newRecord.CapturerRelatedPlayers &&
                    oldRecord.UnrelatedPlayers == newRecord.UnrelatedPlayers)
                    continue;
                changed++;
                if (changed > limit)
                    continue;
                if (text.Length > 0) text.Append(';');
                text.Append('#').Append(buildingId).Append(':')
                    .Append(FormatAccessRecord(oldRecord)).Append("->")
                    .Append(FormatAccessRecord(newRecord));
            }
            if (changed == 0)
                return "fingerprint-only/no-record-diff";
            if (changed > limit)
                text.Append(";+").Append(changed - limit);
            return text.ToString();
        }

        private static string FormatAccessRecord(NativeGateAccessRecord record) => !record.Valid
            ? "absent"
            : $"o{record.OwnerPlayerId}/c{record.CapturedByPlayerId}/" +
                $"om0x{record.OwnerRelatedPlayers:X}/cm0x{record.CapturerRelatedPlayers:X}/" +
                $"bm0x{record.UnrelatedPlayers:X}";

        private static string FormatTopologyChanges(
            TopologySnapshot previous,
            TopologySnapshot current,
            int limit)
        {
            var oldByKey = new Dictionary<long, GateBridgeInfo>();
            foreach (GateBridgeInfo info in previous.Combinations)
                oldByKey[TopologyKey(info)] = info;
            var text = new StringBuilder();
            int changed = 0;
            foreach (GateBridgeInfo info in current.Combinations)
            {
                long key = TopologyKey(info);
                string kind;
                if (!oldByKey.TryGetValue(key, out GateBridgeInfo old))
                    kind = "added";
                else
                {
                    oldByKey.Remove(key);
                    if (RoutePolicyEquals(old, info))
                        continue;
                    kind = "changed";
                }
                changed++;
                if (changed <= limit)
                {
                    if (text.Length > 0) text.Append(';');
                    text.Append(kind).Append(':').Append(info.Format());
                }
            }
            foreach (GateBridgeInfo info in oldByKey.Values)
            {
                changed++;
                if (changed <= limit)
                {
                    if (text.Length > 0) text.Append(';');
                    text.Append("removed:gate#").Append(info.GateId)
                        .Append("/bridge#").Append(info.BridgeId);
                }
            }
            if (changed == 0)
                return "policy-fingerprint-only/no-entity-diff";
            if (changed > limit)
                text.Append(";+").Append(changed - limit);
            return text.ToString();
        }

        private void RecordAccessCoverage(
            NativeGateAccessSnapshot previous,
            NativeGateAccessSnapshot current)
        {
            UpdateMaximum(ref peakTrackedRecords, current.TrackedRecords);
            UpdateMaximum(ref peakCapturedRecords, current.CapturedRecords);
            UpdateMaximum(ref peakBlockedPairs, current.BlockedPlayerGatePairs);
            NativeGateAccessRecord[] oldRecords = previous?.RecordsByBuildingId ??
                Array.Empty<NativeGateAccessRecord>();
            NativeGateAccessRecord[] newRecords = current?.RecordsByBuildingId ??
                Array.Empty<NativeGateAccessRecord>();
            int length = Math.Max(oldRecords.Length, newRecords.Length);
            for (int buildingId = 1; buildingId < length; buildingId++)
            {
                NativeGateAccessRecord oldRecord = buildingId < oldRecords.Length
                    ? oldRecords[buildingId] : default;
                NativeGateAccessRecord newRecord = buildingId < newRecords.Length
                    ? newRecords[buildingId] : default;
                CaptureTransitionKind transition =
                    EnemyGatePathfindingPolicy.ClassifyCaptureTransition(
                        oldRecord.Valid, oldRecord.CapturedByPlayerId,
                        newRecord.Valid, newRecord.CapturedByPlayerId);
                if (transition == CaptureTransitionKind.Captured)
                    Interlocked.Increment(ref captureTransitions);
                else if (transition == CaptureTransitionKind.Recaptured)
                    Interlocked.Increment(ref recaptureTransitions);
            }
        }

        private void RecordTopologyCoverage(TopologySnapshot current)
        {
            for (int index = 0; index < current.Combinations.Length; index++)
            {
                if (current.Combinations[index].BridgeId <= 0)
                    continue;
                Volatile.Write(ref drawbridgeObserved, 1);
                return;
            }
        }

        private static long TopologyKey(GateBridgeInfo info) =>
            (unchecked((long)(uint)info.GateId) << 32) | unchecked((uint)info.BridgeId);

        private static bool RoutePolicyEquals(GateBridgeInfo left, GateBridgeInfo right)
        {
            if (left.GateGlobal != right.GateGlobal || left.BridgeGlobal != right.BridgeGlobal ||
                left.UnrelatedByPlayer.Length != right.UnrelatedByPlayer.Length)
                return false;
            for (int player = 1; player < left.UnrelatedByPlayer.Length; player++)
                if (left.UnrelatedByPlayer[player] != right.UnrelatedByPlayer[player])
                    return false;
            var leftTiles = new List<int>();
            var rightTiles = new List<int>();
            foreach (TileDiagnostic tile in left.Tiles)
                if (tile.Footprint) leftTiles.Add(tile.TileId);
            foreach (TileDiagnostic tile in right.Tiles)
                if (tile.Footprint) rightTiles.Add(tile.TileId);
            leftTiles.Sort();
            rightTiles.Sort();
            if (leftTiles.Count != rightTiles.Count)
                return false;
            for (int index = 0; index < leftTiles.Count; index++)
                if (leftTiles[index] != rightTiles[index])
                    return false;
            return true;
        }

        private static void Reset(ref long value) => Interlocked.Exchange(ref value, 0);
        private static long Read(ref long value) => Interlocked.Read(ref value);

        private static void UpdateMaximum(ref long target, long candidate)
        {
            long observed;
            while (candidate > (observed = Interlocked.Read(ref target)) &&
                Interlocked.CompareExchange(ref target, candidate, observed) != observed)
            { }
        }

        private static ulong Mix(ulong hash, TopologyRejections rejections)
        {
            unchecked
            {
                hash = (hash ^ (uint)rejections.ScannedDrawbridges) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.Accepted) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.ScannedGatehouses) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.AcceptedGatehouses) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.FallbackGatehouses) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.OrphanBridgeCandidates) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.InvalidBridge) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.GatehouseId) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.GateState) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.GlobalId) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.GatehouseEntry) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.DoorTiles) * 1099511628211UL;
                hash = (hash ^ (uint)rejections.Footprint) * 1099511628211UL;
                return (hash ^ (uint)rejections.InconsistentReread) * 1099511628211UL;
            }
        }

        private sealed class TopologySnapshot
        {
            internal static readonly TopologySnapshot Empty = new TopologySnapshot(
                0, Array.Empty<GateBridgeInfo>(), "not captured", default,
                RouteTilePolicySnapshot.Empty);
            internal TopologySnapshot(ulong fingerprint, GateBridgeInfo[] combinations,
                string detail, TopologyRejections rejections, RouteTilePolicySnapshot routePolicy)
            { Fingerprint = fingerprint; Combinations = combinations; Detail = detail;
              Rejections = rejections; RoutePolicy = routePolicy ?? RouteTilePolicySnapshot.Empty; }
            internal ulong Fingerprint { get; }
            internal GateBridgeInfo[] Combinations { get; }
            internal string Detail { get; }
            internal TopologyRejections Rejections { get; }
            internal RouteTilePolicySnapshot RoutePolicy { get; }
        }

        private readonly struct GateBridgeInfo
        {
            internal GateBridgeInfo(int gateId, uint gateGlobal, int owner, int capturedBy,
                bool isOpen, int gateAliveState, int entryPcl, int exitPcl,
                int entryTile, int exitTile,
                int entryX, int entryY, int exitX, int exitY, int subtypeOrOrientation,
                int bridgeId,
                uint bridgeGlobal, int linkedGateId, int bridgeAliveState,
                int[] relevantPcls, TileDiagnostic[] tiles, bool[] unrelatedByPlayer,
                int rawGatehouseId, string linkMethod)
            {
                GateId = gateId; GateGlobal = gateGlobal; Owner = owner; CapturedBy = capturedBy;
                IsOpen = isOpen; GateAliveState = gateAliveState; EntryPcl = entryPcl;
                ExitPcl = exitPcl; EntryTile = entryTile; ExitTile = exitTile;
                EntryX = entryX; EntryY = entryY; ExitX = exitX; ExitY = exitY;
                SubtypeOrOrientation = subtypeOrOrientation;
                BridgeId = bridgeId; BridgeGlobal = bridgeGlobal;
                LinkedGateId = linkedGateId; BridgeAliveState = bridgeAliveState;
                RelevantPcls = relevantPcls; Tiles = tiles; UnrelatedByPlayer = unrelatedByPlayer;
                RawGatehouseId = rawGatehouseId; LinkMethod = linkMethod ?? "unknown";
            }
            internal int GateId { get; }
            internal uint GateGlobal { get; }
            internal int Owner { get; }
            internal int CapturedBy { get; }
            internal bool IsOpen { get; }
            internal int GateAliveState { get; }
            internal int EntryPcl { get; }
            internal int ExitPcl { get; }
            internal int EntryTile { get; }
            internal int ExitTile { get; }
            internal int EntryX { get; }
            internal int EntryY { get; }
            internal int ExitX { get; }
            internal int ExitY { get; }
            internal int SubtypeOrOrientation { get; }
            internal int BridgeId { get; }
            internal uint BridgeGlobal { get; }
            internal int LinkedGateId { get; }
            internal int BridgeAliveState { get; }
            internal int[] RelevantPcls { get; }
            internal TileDiagnostic[] Tiles { get; }
            internal bool[] UnrelatedByPlayer { get; }
            internal int RawGatehouseId { get; }
            internal string LinkMethod { get; }

            internal string Format()
            {
                var text = new StringBuilder();
                if (GateId > 0)
                {
                    text.Append("gate#").Append(GateId).Append("/g").Append(GateGlobal)
                        .Append(" owner=").Append(Owner).Append(" captured=").Append(CapturedBy)
                        .Append(" state=").Append(GateAliveState)
                        .Append(" connectionEnabledAtSnapshot=").Append(IsOpen)
                        .Append(" entryExitPcl=").Append(EntryPcl).Append('/')
                        .Append(ExitPcl).Append(" entryExitXY=").Append(EntryX).Append('/')
                        .Append(EntryY).Append('-').Append(ExitX).Append('/').Append(ExitY)
                        .Append(" orientationRaw=").Append(SubtypeOrOrientation)
                        .Append(" linkMethod=").Append(LinkMethod);
                }
                else
                {
                    text.Append("unlinkedBridge owner=").Append(Owner)
                        .Append(" captured=").Append(CapturedBy)
                        .Append(" linkMethod=").Append(LinkMethod);
                }
                if (BridgeId > 0)
                {
                    text.Append(" bridge#").Append(BridgeId).Append("/g").Append(BridgeGlobal)
                        .Append(" state=").Append(BridgeAliveState)
                        .Append(" linkedGate=").Append(LinkedGateId)
                        .Append(" rawGatehouseId=").Append(RawGatehouseId);
                }
                ushort blockedMask = 0;
                for (int player = 1; player < UnrelatedByPlayer.Length && player <= 8; player++)
                    if (UnrelatedByPlayer[player])
                        blockedMask |= unchecked((ushort)(1 << player));
                int minX = int.MaxValue;
                int minY = int.MaxValue;
                int maxX = int.MinValue;
                int maxY = int.MinValue;
                int minimumTileId = int.MaxValue;
                int maximumTileId = int.MinValue;
                int footprintCount = 0;
                ulong footprintHash = 1469598103934665603UL;
                for (int index = 0; index < Tiles.Length; index++)
                {
                    if (!Tiles[index].Footprint)
                        continue;
                    footprintCount++;
                    minX = Math.Min(minX, Tiles[index].X);
                    minY = Math.Min(minY, Tiles[index].Y);
                    maxX = Math.Max(maxX, Tiles[index].X);
                    maxY = Math.Max(maxY, Tiles[index].Y);
                    minimumTileId = Math.Min(minimumTileId, Tiles[index].TileId);
                    maximumTileId = Math.Max(maximumTileId, Tiles[index].TileId);
                    unchecked
                    {
                        footprintHash = (footprintHash ^ (uint)Tiles[index].TileId) *
                            1099511628211UL;
                    }
                }
                text.Append(" pcls=").Append(string.Join("/", RelevantPcls))
                    .Append(" blockedMask=0x").Append(blockedMask.ToString("X"))
                    .Append(" bounds=");
                if (footprintCount == 0)
                    text.Append("none");
                else
                    text.Append(minX).Append('/').Append(minY).Append('-')
                        .Append(maxX).Append('/').Append(maxY);
                text.Append(" footprint=").Append(footprintCount);
                if (footprintCount > 0)
                    text.Append("/tileRange=").Append(minimumTileId).Append('-')
                        .Append(maximumTileId).Append("/hash=0x")
                        .Append(footprintHash.ToString("X16"));
                return text.ToString();
            }
        }

        private struct TopologyRejections
        {
            internal int ScannedGatehouses;
            internal int AcceptedGatehouses;
            internal int FallbackGatehouses;
            internal int OrphanBridgeCandidates;
            internal int ScannedDrawbridges;
            internal int Accepted;
            internal int InvalidBridge;
            internal int GatehouseId;
            internal int GateState;
            internal int GlobalId;
            internal int GatehouseEntry;
            internal int DoorTiles;
            internal int Footprint;
            internal int InconsistentReread;

            internal void Add(TopologyDiagnosticDisposition disposition, int count = 1)
            {
                switch (disposition)
                {
                    case TopologyDiagnosticDisposition.Accepted: Accepted += count; break;
                    case TopologyDiagnosticDisposition.InvalidBridge: InvalidBridge += count; break;
                    case TopologyDiagnosticDisposition.InvalidGatehouseId: GatehouseId += count; break;
                    case TopologyDiagnosticDisposition.InvalidGateState: GateState += count; break;
                    case TopologyDiagnosticDisposition.InvalidGlobalId: GlobalId += count; break;
                    case TopologyDiagnosticDisposition.MissingGatehouseEntry: GatehouseEntry += count; break;
                    case TopologyDiagnosticDisposition.InvalidDoorTiles: DoorTiles += count; break;
                    case TopologyDiagnosticDisposition.InvalidFootprint: Footprint += count; break;
                    case TopologyDiagnosticDisposition.InconsistentReread: InconsistentReread += count; break;
                }
            }

            internal string Format() =>
                "topologyRecords(gates=" + ScannedGatehouses + "/accepted=" + AcceptedGatehouses +
                "/fallback=" + FallbackGatehouses +
                ",bridges=" + ScannedDrawbridges + "/accepted=" + Accepted +
                "/orphanCandidates=" + OrphanBridgeCandidates +
                ",rejected=[bridge=" + InvalidBridge + ",gateId=" + GatehouseId +
                ",gateState=" + GateState + ",global=" + GlobalId +
                ",entry=" + GatehouseEntry + ",doors=" + DoorTiles +
                ",footprint=" + Footprint + ",reread=" + InconsistentReread + "])";
        }

        private readonly struct TileDiagnostic
        {
            internal TileDiagnostic(int tileId, int x, int y, bool footprint, int pcl, byte gatePath,
                int buildingId, int flags, bool walkable)
            { TileId = tileId; X = x; Y = y; Footprint = footprint; Pcl = pcl; GatePath = gatePath;
                BuildingId = buildingId; Flags = flags; Walkable = walkable; }
            internal int TileId { get; }
            internal int X { get; }
            internal int Y { get; }
            internal bool Footprint { get; }
            internal int Pcl { get; }
            internal byte GatePath { get; }
            internal int BuildingId { get; }
            internal int Flags { get; }
            internal bool Walkable { get; }
            internal string Format() => (Footprint ? "F" : "R") + TileId + "@" + X + "/" + Y +
                ":p" + Pcl + ":g" + GatePath + ":b" + BuildingId + ":f0x" + Flags.ToString("X") +
                ":w" + (Walkable ? 1 : 0);
        }
    }
}
