using BepInEx.Logging;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.MapLoader;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;

namespace UnitLimit
{
    internal sealed class ActiveUnitCache : IDisposable
    {
        private readonly object syncRoot = new object();
        private readonly Dictionary<int, UnitSnapshot> snapshotsById = new Dictionary<int, UnitSnapshot>();
        private readonly Dictionary<UnitCountKey, int> countsByOwnerAndType = new Dictionary<UnitCountKey, int>();
        private readonly List<IDisposable> subscriptions = new List<IDisposable>();
        private readonly ManualLogSource log;
        private readonly bool verboseUnitEventLogging;
        private static readonly TimeSpan TransitionWarningInterval = TimeSpan.FromSeconds(10);
        private DateTime nextTransitionOwnerWarningUtc;
        private DateTime nextTransitionTypeWarningUtc;
        private int suppressedTransitionOwnerWarnings;
        private int suppressedTransitionTypeWarnings;
        private bool workerOwnerMismatchLogged;
        private bool subscribed;

        public event Action<ActiveUnitChangedEventArgs> OnActiveUnitChanged;

        public ActiveUnitCache(ManualLogSource log = null, bool verboseUnitEventLogging = false)
        {
            this.log = log;
            this.verboseUnitEventLogging = verboseUnitEventLogging;
        }

        public void SubscribeHooks()
        {
            if (subscribed)
                return;

            try
            {
                subscriptions.Add(Shared.GameplaySessionLifecycle.SubscribeStarted(
                    log,
                    _ => ResyncAll(true)));
                subscriptions.Add(Shared.MissionEvents.Ended
                    .Subscribe(_ => Clear()));
                subscriptions.Add(UnitR3EventHooks.OnUnitCreate.Observable
                    .Subscribe(OnUnitCreate));
                subscriptions.Add(UnitR3EventHooks.OnUnitDelete.Observable
                    .Subscribe(OnUnitDelete));
                subscriptions.Add(UnitR3EventHooks.OnUnitTransition.Observable
                    .Subscribe(OnUnitTransition));

                subscribed = true;
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitLimit/ActiveUnitCache/SubscribeHooks", "ActiveUnitCache hooks subscribed.");
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            foreach (IDisposable subscription in subscriptions)
            {
                try { subscription.Dispose(); }
                catch (Exception ex) { Shared.DebugLogHelper.LogErrorLimited(log, "UnitLimit/ActiveUnitCache/Dispose", "ActiveUnitCache subscription cleanup failed:", ex); }
            }

            subscriptions.Clear();
            subscribed = false;
            Clear();
        }

        // Match only the small published mark list against the existing cache. A reused
        // slot or a late mark must never subtract an unrelated object from its template.
        internal int CountVariants(int playerId, eChimps unitType, APIShared.VariantOrder order = null)
        {
            lock (syncRoot)
            {
                var catalog = APIShared.Units.UnitCatalog.Entries;
                int count = 0;
                for (int i = 0; i < catalog.Count; i++)
                {
                    var entry = catalog[i];
                    if (entry.NativeType != (int)unitType || (order != null && entry.Order != order)) continue;
                    var members = entry.Members;
                    for (int j = 0; j < members.Count; j++)
                    {
                        var mark = members[j];
                        if (snapshotsById.TryGetValue(mark.UnitId, out var item) &&
                            item.GlobalId == mark.GlobalId && item.OwnerId == playerId &&
                            IsActiveUnitState(item.AliveState) &&
                            (item.UnitType == unitType || (order != null && mark.IsPendingRecruitment))) count++;
                    }
                }
                return count;
            }
        }

        public int GetActiveUnitCount(int playerId, eChimps unitType)
        {
            lock (syncRoot)
            {
                return countsByOwnerAndType.TryGetValue(new UnitCountKey(playerId, unitType), out int count)
                    ? Math.Max(0, count - CountVariants(playerId, unitType))
                    : 0;
            }
        }

        public void ResyncAll(bool raiseEvents)
        {
            Dictionary<int, UnitSnapshot> seenSnapshots = new Dictionary<int, UnitSnapshot>();
            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            int scannedUnits = units.Length;
            int aliveUnits = 0;
            for (int spanIndex = 0; spanIndex < units.Length; spanIndex++)
            {
                UnitSnapshot snapshot = UnitSnapshot.From(units[spanIndex]);
                if (!IsActiveUnitState(snapshot.AliveState))
                    continue;

                aliveUnits++;
                seenSnapshots[spanIndex + 1] = snapshot;
            }

            List<ActiveUnitChangedEventArgs> events = null;
            lock (syncRoot)
            {
                HashSet<int> previousUnitIds = new HashSet<int>(snapshotsById.Keys);
                foreach (KeyValuePair<int, UnitSnapshot> pair in seenSnapshots)
                {
                    int unitId = pair.Key;
                    UnitSnapshot snapshot = pair.Value;
                    bool hadSnapshot = snapshotsById.TryGetValue(unitId, out UnitSnapshot oldSnapshot);

                    snapshotsById[unitId] = snapshot;
                    previousUnitIds.Remove(unitId);

                    if (!raiseEvents)
                        continue;

                    if (!hadSnapshot)
                        AddUnitEvent(ref events, unitId, hadSnapshot ? oldSnapshot : default(UnitSnapshot), snapshot, ActiveUnitChangeReason.ResyncAdded);
                    else if (TryGetChangeReason(oldSnapshot, snapshot, out ActiveUnitChangeReason reason))
                        AddUnitEvent(ref events, unitId, oldSnapshot, snapshot, reason);
                }

                foreach (int unitId in previousUnitIds)
                {
                    snapshotsById.TryGetValue(unitId, out UnitSnapshot oldSnapshot);
                    snapshotsById.Remove(unitId);
                    if (raiseEvents)
                        AddUnitEvent(ref events, unitId, oldSnapshot, default(UnitSnapshot), ActiveUnitChangeReason.ResyncRemoved);
                }
            }

            RebuildCounts();
            int humanActiveIds = GetHumanActiveUnitIdCount();
            int humanCountKeys = GetHumanCountKeyCount();
            if (humanActiveIds > 0 || humanCountKeys > 0)
            {
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitLimit/ActiveUnitCache/ResyncAll",
                    "ActiveUnitCache ResyncAll:",
                    "raiseEvents", raiseEvents,
                    "scanned", scannedUnits,
                    "alive", aliveUnits,
                    "humanActiveIds", humanActiveIds,
                    "humanCountKeys", humanCountKeys);
                }
            }
            if (verboseUnitEventLogging)
                LogAllCounts("ActiveUnitCache ResyncAll count");
            RaiseEvents(events);
        }

        private void OnUnitCreate(UnitCreateEventArgs args)
        {
            if (args.Phase != EventHookPhase.Post || args.ReturnValue <= 0 || args.ReturnValue > int.MaxValue)
                return;


            NotifyNativeSnapshotChanged((int)args.ReturnValue, ActiveUnitChangeReason.Created);
        }

        private void OnUnitDelete(UnitDeleteEventArgs args)
        {
            if (args.Phase != EventHookPhase.Pre || args.UnitId == 0 || args.UnitId > int.MaxValue)
                return;

            RemoveUnit((int)args.UnitId, ActiveUnitChangeReason.Deleted);
        }

        private void OnUnitTransition(UnitTransitionEventArgs args)
        {

            if (args.Phase != EventHookPhase.Pre || args.UnitId <= 0)
                return;

            if (!IsKnownUnitType(args.NextUnitType))
            {
                if (TryReserveTransitionWarning(
                    ref nextTransitionTypeWarningUtc,
                    ref suppressedTransitionTypeWarnings,
                    out int suppressedWarnings))
                {
                    LogWarning(
                        "ActiveUnitCache ignored transition with invalid target type: " +
                        "source=" + args.Source +
                        ", unitId=" + args.UnitId +
                        ", eventOwner=" + args.PlayerOwnerId +
                        ", nextUnitType=" + (int)args.NextUnitType +
                        FormatSuppressedWarningSuffix(suppressedWarnings));
                }
                return;
            }

            if (!TryReadSnapshot(args.UnitId, out UnitSnapshot snapshot))
                return;

            if (!IsValidPlayerId(snapshot.OwnerId))
            {
                if (TryReserveTransitionWarning(
                    ref nextTransitionOwnerWarningUtc,
                    ref suppressedTransitionOwnerWarnings,
                    out int suppressedWarnings))
                {
                    LogWarning(
                        "ActiveUnitCache ignored transition because the native snapshot owner is invalid: " +
                        "source=" + args.Source +
                        ", unitId=" + args.UnitId +
                        ", eventOwner=" + args.PlayerOwnerId +
                        ", snapshotOwner=" + snapshot.OwnerId +
                        FormatSuppressedWarningSuffix(suppressedWarnings));
                }
                return;
            }

            // SCRIPT EXTENDER BUG WORKAROUND: some transition hooks expose an unreliable
            // event owner. The validated native unit remains authoritative. Remove this
            // normalization only after the upstream owner is verified correct for every
            // transition source; revalidate event semantics after every Extender update.
            if (args.PlayerOwnerId != snapshot.OwnerId)
            {
                if (args.Source == UnitTransitionSource.Worker)
                {
                    bool shouldLog;
                    lock (syncRoot)
                    {
                        shouldLog = !workerOwnerMismatchLogged;
                        workerOwnerMismatchLogged = true;
                    }
                    if (shouldLog)
                    {
                        LogWarning(
                            "ActiveUnitCache normalized the known unreliable Worker transition owner; " +
                            "further Worker owner mismatches are suppressed for this session: " +
                            "unitId=" + args.UnitId +
                            ", eventOwner=" + args.PlayerOwnerId +
                            ", snapshotOwner=" + snapshot.OwnerId + ".");
                    }
                }
                else if (TryReserveTransitionWarning(
                    ref nextTransitionOwnerWarningUtc,
                    ref suppressedTransitionOwnerWarnings,
                    out int suppressedWarnings))
                {
                    LogWarning(
                        "ActiveUnitCache normalized mismatching transition owner: " +
                        "source=" + args.Source +
                        ", unitId=" + args.UnitId +
                        ", eventOwner=" + args.PlayerOwnerId +
                        ", snapshotOwner=" + snapshot.OwnerId +
                        FormatSuppressedWarningSuffix(suppressedWarnings));
                }
            }

            UnitSnapshot transitionedSnapshot = new UnitSnapshot(
                snapshot.AliveState,
                args.NextUnitType,
                snapshot.TransformIntoUnitOfType,
                snapshot.OwnerId, snapshot.GlobalId);

            ActiveUnitChangeReason reason = args.Source == UnitTransitionSource.Disband
                ? ActiveUnitChangeReason.Disbanded
                : ActiveUnitChangeReason.TypeChanged;
            UpdateSnapshot(args.UnitId, transitionedSnapshot, reason, true);
        }

        internal void NotifyNativeSnapshotChanged(int unitId, ActiveUnitChangeReason fallbackReason, bool preferFallbackReason = false)
        {
            if (unitId <= 0)
                return;

            if (TryReadSnapshot(unitId, out UnitSnapshot snapshot))
            {
                UpdateSnapshot(unitId, snapshot, fallbackReason, preferFallbackReason);
            }
            else
            {
                if (ShouldLogCacheChange(fallbackReason, 0))
                {
                    {
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                            LogDebug("UnitLimit/ActiveUnitCache/NotifyNativeSnapshotChanged",
                        "ActiveUnitCache NotifyNativeSnapshotChanged missing snapshot:",
                        "unitId", unitId,
                        "reason", fallbackReason,
                        "preferFallbackReason", preferFallbackReason);
                    }
                }
                RemoveUnit(unitId, fallbackReason);
            }
        }

        private unsafe bool TryReadSnapshot(int unitId, out UnitSnapshot snapshot)
        {
            snapshot = default(UnitSnapshot);
            if (!APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _))
                return false;

            snapshot = UnitSnapshot.From(*unit);
            return true;
        }

        private void UpdateSnapshot(int unitId, UnitSnapshot snapshot, ActiveUnitChangeReason fallbackReason, bool preferFallbackReason)
        {
            ActiveUnitChangedEventArgs eventArgs = null;
            lock (syncRoot)
            {
                bool hadSnapshot = snapshotsById.TryGetValue(unitId, out UnitSnapshot oldSnapshot);
                bool isActive = IsActiveUnitState(snapshot.AliveState);

                if (!isActive)
                {
                    snapshotsById.Remove(unitId);
                    if (hadSnapshot)
                    {
                        eventArgs = CreateEvent(unitId, hadSnapshot ? oldSnapshot : default(UnitSnapshot), snapshot, fallbackReason);
                        ApplyCountDelta(eventArgs);
                    }
                }
                else
                {
                    snapshotsById[unitId] = snapshot;

                    if (!hadSnapshot)
                    {
                        eventArgs = CreateEvent(unitId, hadSnapshot ? oldSnapshot : default(UnitSnapshot), snapshot, fallbackReason);
                        ApplyCountDelta(eventArgs);
                    }
                    else if (TryGetChangeReason(oldSnapshot, snapshot, out ActiveUnitChangeReason reason))
                    {
                        eventArgs = CreateEvent(unitId, oldSnapshot, snapshot, preferFallbackReason ? fallbackReason : reason);
                        ApplyCountDelta(eventArgs);
                    }
                }
            }

            if (eventArgs != null)
                ApplyAndRaiseEvent(eventArgs);
        }

        private void RemoveUnit(int unitId, ActiveUnitChangeReason reason)
        {
            ActiveUnitChangedEventArgs eventArgs = null;
            UnitSnapshot removedSnapshot = default(UnitSnapshot);
            lock (syncRoot)
            {
                bool hadSnapshot = snapshotsById.TryGetValue(unitId, out UnitSnapshot oldSnapshot);
                removedSnapshot = oldSnapshot;
                snapshotsById.Remove(unitId);

                if (hadSnapshot)
                {
                    eventArgs = CreateEvent(unitId, oldSnapshot, default(UnitSnapshot), reason);
                    ApplyCountDelta(eventArgs);
                }
            }

            if (eventArgs != null)
                ApplyAndRaiseEvent(eventArgs);
        }

        private void ApplyAndRaiseEvent(ActiveUnitChangedEventArgs eventArgs)
        {
            OnActiveUnitChanged?.Invoke(eventArgs);
        }

        private void RaiseEvents(List<ActiveUnitChangedEventArgs> events)
        {
            if (events == null || events.Count == 0)
                return;

            events.Sort((left, right) => left.UnitId.CompareTo(right.UnitId));
            foreach (ActiveUnitChangedEventArgs eventArgs in events)
                OnActiveUnitChanged?.Invoke(eventArgs);

            // Resync rebuilds the whole count table atomically. The limit mods do not consume
            // batch count events, so avoid replaying deltas into the freshly rebuilt cache.
        }

        private void ApplyCountDelta(ActiveUnitChangedEventArgs eventArgs)
        {
            bool oldCounted = TryGetActiveCountKey(eventArgs.OldSnapshot, out UnitCountKey oldKey);
            bool newCounted = TryGetActiveCountKey(eventArgs.NewSnapshot, out UnitCountKey newKey);
            if (oldCounted && newCounted && oldKey.Equals(newKey))
                return;

            if (oldCounted)
                ApplyCountDelta(oldKey, -1, eventArgs.UnitId, eventArgs.Reason);

            if (newCounted)
                ApplyCountDelta(newKey, 1, eventArgs.UnitId, eventArgs.Reason);
        }

        private bool ApplyCountDelta(UnitCountKey key, int delta, int unitId, ActiveUnitChangeReason reason)
        {
            countsByOwnerAndType.TryGetValue(key, out int oldCount);
            int newCount = oldCount + delta;
            if (newCount <= 0)
            {
                countsByOwnerAndType.Remove(key);
                newCount = 0;
            }
            else
            {
                countsByOwnerAndType[key] = newCount;
            }

            if (oldCount == newCount)
                return false;

            if (ShouldLogCacheChange(reason, key.PlayerId))
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/ActiveUnitCache/ApplyCountDelta",
                        "ActiveUnitCache count changed:",
                        "player", key.PlayerId,
                        "type", key.UnitType,
                        "old", oldCount,
                        "new", newCount,
                        "delta", newCount - oldCount,
                        "unitId", unitId,
                        "reason", reason);
            }

            return true;
        }

        private static bool TryGetActiveCountKey(UnitSnapshot snapshot, out UnitCountKey key)
        {
            if (IsActiveUnitState(snapshot.AliveState))
            {
                key = new UnitCountKey(snapshot.OwnerId, snapshot.UnitType);
                return true;
            }

            key = default(UnitCountKey);
            return false;
        }

        private void RebuildCounts()
        {
            lock (syncRoot)
            {
                countsByOwnerAndType.Clear();
                foreach (UnitSnapshot snapshot in snapshotsById.Values)
                {
                    if (!IsActiveUnitState(snapshot.AliveState))
                        continue;

                    UnitCountKey key = new UnitCountKey(snapshot.OwnerId, snapshot.UnitType);
                    countsByOwnerAndType.TryGetValue(key, out int count);
                    countsByOwnerAndType[key] = count + 1;
                }
            }

            int humanCountKeys = GetHumanCountKeyCount();
            if (humanCountKeys > 0)
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitLimit/ActiveUnitCache/RebuildCounts", "ActiveUnitCache RebuildCounts:", "humanCountKeys", humanCountKeys);
                }
        }

        private int GetHumanActiveUnitIdCount()
        {
            lock (syncRoot)
            {
                int count = 0;
                foreach (UnitSnapshot snapshot in snapshotsById.Values)
                {
                    if (IsActiveUnitState(snapshot.AliveState) && ShouldLogPlayer(snapshot.OwnerId))
                        count++;
                }

                return count;
            }
        }

        private int GetHumanCountKeyCount()
        {
            lock (syncRoot)
            {
                int count = 0;
                foreach (UnitCountKey key in countsByOwnerAndType.Keys)
                {
                    if (ShouldLogPlayer(key.PlayerId))
                        count++;
                }

                return count;
            }
        }

        private void LogAllCounts(string prefix)
        {
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
            {
                // Keep captures inside the enabled scope; otherwise the compiler can allocate them before the guard.
                var diagnosticPrefix = @prefix;
                Shared.DebugLogHelper.LogDebugLimited(log, "UnitLimit/src/ActiveUnitCache.cs.Summary", () =>
                {
                    int keys = 0;
                    int total = 0;
                    lock (syncRoot)
                    {
                        foreach (KeyValuePair<UnitCountKey, int> pair in countsByOwnerAndType)
                        {
                            if (!ShouldLogPlayer(pair.Key.PlayerId)) continue;
                            keys++;
                            total += pair.Value;
                        }
                    }
                    return diagnosticPrefix + ": humanCountKeys=" + keys + ", aliveTotal=" + total + ".";
                });
            }
        }

        private static void AddUnitEvent(ref List<ActiveUnitChangedEventArgs> events, int unitId, UnitSnapshot oldSnapshot, UnitSnapshot newSnapshot, ActiveUnitChangeReason reason)
        {
            if (events == null)
                events = new List<ActiveUnitChangedEventArgs>();

            events.Add(CreateEvent(unitId, oldSnapshot, newSnapshot, reason));
        }

        private static ActiveUnitChangedEventArgs CreateEvent(int unitId, UnitSnapshot oldSnapshot, UnitSnapshot newSnapshot, ActiveUnitChangeReason reason)
        {
            return new ActiveUnitChangedEventArgs(unitId, oldSnapshot, newSnapshot, reason);
        }

        private static bool TryGetChangeReason(UnitSnapshot oldSnapshot, UnitSnapshot newSnapshot, out ActiveUnitChangeReason reason)
        {
            if (oldSnapshot.AliveState != newSnapshot.AliveState)
            {
                reason = ActiveUnitChangeReason.AliveStateChanged;
                return true;
            }

            if (oldSnapshot.UnitType != newSnapshot.UnitType)
            {
                reason = ActiveUnitChangeReason.TypeChanged;
                return true;
            }

            if (oldSnapshot.OwnerId != newSnapshot.OwnerId)
            {
                reason = ActiveUnitChangeReason.OwnerChanged;
                return true;
            }

            reason = default(ActiveUnitChangeReason);
            return false;
        }

        private bool ShouldLogCacheChange(ActiveUnitChangeReason reason, int playerId)
        {
            return verboseUnitEventLogging &&
                (reason == ActiveUnitChangeReason.Disbanded || ShouldLogPlayer(playerId));
        }

        private static bool ShouldLogPlayer(int playerId)
        {
            try
            {
                return GamePlayerManagerAPI.Instance.IsPlayerIdValid(playerId) &&
                    !GamePlayerManagerAPI.Instance.IsAIPlayer(playerId);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsActiveUnitState(AliveState aliveState)
        {
            return aliveState == AliveState.IsAlive ||
                aliveState == AliveState.NeedsInit;
        }

        private static bool IsValidPlayerId(int playerId)
        {
            return playerId > 0 && playerId <= GamePlayerManagerAPI.MAX_PLAYERS;
        }

        private static bool IsKnownUnitType(eChimps unitType)
        {
            int value = (int)unitType;
            return value >= (int)eChimps.CHIMP_TYPE_NULL &&
                value < (int)eChimps.CHIMP_NUM_TYPES;
        }

        private bool TryReserveTransitionWarning(
            ref DateTime nextWarningUtc,
            ref int suppressedWarnings,
            out int previouslySuppressedWarnings)
        {
            lock (syncRoot)
            {
                DateTime now = DateTime.UtcNow;
                if (now < nextWarningUtc)
                {
                    suppressedWarnings++;
                    previouslySuppressedWarnings = 0;
                    return false;
                }

                nextWarningUtc = now + TransitionWarningInterval;
                previouslySuppressedWarnings = suppressedWarnings;
                suppressedWarnings = 0;
                return true;
            }
        }

        private static string FormatSuppressedWarningSuffix(int suppressedWarnings)
        {
            return suppressedWarnings > 0
                ? ". Suppressed " + suppressedWarnings + " similar warnings since the previous sample."
                : ".";
        }

        private void Clear()
        {
            int suppressedOwnerWarnings;
            int suppressedTypeWarnings;
            lock (syncRoot)
            {
                snapshotsById.Clear();
                countsByOwnerAndType.Clear();
                suppressedOwnerWarnings = suppressedTransitionOwnerWarnings;
                suppressedTypeWarnings = suppressedTransitionTypeWarnings;
                suppressedTransitionOwnerWarnings = 0;
                suppressedTransitionTypeWarnings = 0;
                workerOwnerMismatchLogged = false;
                nextTransitionOwnerWarningUtc = default(DateTime);
                nextTransitionTypeWarningUtc = default(DateTime);
            }

            if (suppressedOwnerWarnings > 0 || suppressedTypeWarnings > 0)
            {
                LogWarning(
                    "ActiveUnitCache transition anomaly summary: " +
                    "suppressedOwnerWarnings=" + suppressedOwnerWarnings +
                    ", suppressedTypeWarnings=" + suppressedTypeWarnings + ".");
            }
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/ActiveUnitCache/Clear", "ActiveUnitCache cleared.");
            }
        }

        private void LogDebug(string site, params object[] parts)
        {
            Shared.DebugLogHelper.LogDebugLimited(log, site, parts);
        }

        private void LogWarning(string message, [System.Runtime.CompilerServices.CallerFilePath] string callerFile = "", [System.Runtime.CompilerServices.CallerLineNumber] int callerLine = 0)
        {
            Shared.DebugLogHelper.LogWarningLimited(log, callerFile + ":" + callerLine, message);
        }

        internal enum ActiveUnitChangeReason
        {
            Created,
            Deleted,
            AliveStateChanged,
            TypeChanged,
            OwnerChanged,
            Disbanded,
            ResyncAdded,
            ResyncRemoved
        }

        internal sealed class ActiveUnitChangedEventArgs
        {
            public readonly int UnitId;
            public readonly UnitSnapshot OldSnapshot;
            public readonly UnitSnapshot NewSnapshot;
            public readonly ActiveUnitChangeReason Reason;

            public ActiveUnitChangedEventArgs(int unitId, UnitSnapshot oldSnapshot, UnitSnapshot newSnapshot, ActiveUnitChangeReason reason)
            {
                UnitId = unitId;
                OldSnapshot = oldSnapshot;
                NewSnapshot = newSnapshot;
                Reason = reason;
            }
        }

        internal readonly struct UnitSnapshot
        {
            public readonly AliveState AliveState;
            public readonly eChimps UnitType;
            public readonly eChimps TransformIntoUnitOfType;
            public readonly int OwnerId;
            public readonly uint GlobalId;

            public UnitSnapshot(AliveState aliveState, eChimps unitType, eChimps transformIntoUnitOfType, int ownerId, uint globalId = 0)
            {
                GlobalId = globalId;
                AliveState = aliveState;
                UnitType = unitType;
                TransformIntoUnitOfType = transformIntoUnitOfType;
                OwnerId = ownerId;
            }

            // By reference: GameUnit is >1 KB and ResyncAll reads every slot.
            public static UnitSnapshot From(in GameUnit unit)
            {
                return new UnitSnapshot(
                    unit.r_AliveState,
                    unit.r_UnitChimp,
                    unit.r_TransformIntoUnitOfType,
                    unit.r_ControllableForPlayerId, unit.r_GlobalId);
            }
        }

        // IEquatable avoids boxing on every dictionary lookup (per GUI check and unit event).
        private struct UnitCountKey : IEquatable<UnitCountKey>
        {
            public readonly int PlayerId;
            public readonly eChimps UnitType;

            public UnitCountKey(int playerId, eChimps unitType)
            {
                PlayerId = playerId;
                UnitType = unitType;
            }

            public bool Equals(UnitCountKey other) => PlayerId == other.PlayerId && UnitType == other.UnitType;

            public override bool Equals(object obj) => obj is UnitCountKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (PlayerId * 397) ^ (int)UnitType;
                }
            }
        }
    }
}
