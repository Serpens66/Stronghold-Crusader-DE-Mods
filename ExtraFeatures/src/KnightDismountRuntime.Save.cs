using APIShared;
using APIShared.Savegames;
using SHCDESE.API;
using SHCDESE.API.Components.Timer;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using CrusaderDE;
using System;

namespace ExtraFeatures
{
    internal sealed unsafe partial class KnightDismountRuntime
    {
        private bool saveRegistered;
        private long stagedSession;
        private KnightOrder[] stagedOrders, restoreRows;
        private GameTimeStamp restoreTime;

        internal void RegisterPendingSave()
        {
            if (saveRegistered) return;
            var registration = new VersionedSaveDataRegistration(ExtraFeaturesPlugin.PluginGuid,
                "KnightPending", 1, 1, new[] { "orders" }, CapturePending, LoadPending)
            { SimulationRelevant = true, RequireAtomicWrite = true };
            if (!VersionedSaveData.TryRegister(registration, out _, out string reason))
                throw new InvalidOperationException(reason);
            saveRegistered = true;
        }

        private static long ElapsedUnits(GameTimeStamp start, long prior) =>
            prior + GameTimeManagerAPI.Instance.GetElapsedGameTimeUnits(start);

        private bool CapturePending(VersionedSaveWriter writer)
        {
            lock (EngineLock.Gate)
            {
                if (restoreRows != null)
                {
                    writer.Write("orders", KnightOrder.Encode(restoreRows, GamePlayerManagerAPI.MAX_PLAYERS));
                    return true;
                }
                if (pendingTransformations.Count == 0) return true;
                var rows = new KnightOrder[pendingTransformations.Count];
                int index = 0;
                foreach (var pending in pendingTransformations.Values)
                    rows[index++] = new KnightOrder
                    {
                        GlobalId = pending.Snapshot.GlobalId, UnitId = pending.Snapshot.UnitId,
                        PlayerId = pending.PlayerId, Mount = pending.Action == MountAction,
                        DelayMs = pending.DelayMilliseconds, Gold = pending.PaidGold,
                        Elapsed = Math.Min(pending.DelayMilliseconds * 1000L,
                            ElapsedUnits(pending.StartTime, pending.PriorUnits)),
                        StableId = pending.Allocation.StableId, StableGlobalId = pending.Allocation.StableGlobalId,
                        Stall = pending.Allocation.Slot
                    };
                Array.Sort(rows, (a, b) => a.GlobalId.CompareTo(b.GlobalId));
                writer.Write("orders", KnightOrder.Encode(rows, GamePlayerManagerAPI.MAX_PLAYERS));
                return true;
            }
        }

        private void LoadPending(VersionedSaveLoad load)
        {
            lock (EngineLock.Gate)
            {
                stagedSession = load.MissionSessionId;
                stagedOrders = null;
                if (load.Status == VersionedSaveLoadStatus.Restored && load.Entries.TryGetValue("orders", out byte[] data))
                    stagedOrders = KnightOrder.Decode(data, GamePlayerManagerAPI.MAX_PLAYERS);
            }
        }

        private void BeginSavedTransformations(long session, bool save)
        {
            restoreRows = save && session == stagedSession ? stagedOrders : null;
            if (session == stagedSession) stagedOrders = null;
            if (restoreRows == null) return;
            restoreTime = GameTimeManagerAPI.Instance.CaptureTimeStamp();
            if (!IsPendingRuntimeActive()) RestoreReservations();
        }

        // UnitLimit clears process-local reservations during Started. Rebuild them once
        // after those handlers, before normal pending completion. Native horse links persist.
        private void RestoreReservations()
        {
            var rows = restoreRows;
            if (rows == null) return;
            restoreRows = null;
            foreach (var row in rows)
            {
                var pending = new PendingKnightTransformation
                {
                    Snapshot = new UnitTransformSnapshot { UnitId = row.UnitId, GlobalId = row.GlobalId },
                    PlayerId = row.PlayerId, Action = row.Mount ? MountAction : DismountAction,
                    PaidGold = row.Gold, DelayMilliseconds = row.DelayMs, PriorUnits = row.Elapsed,
                    StartTime = restoreTime
                };
                int unit = FindAliveUnitIdByGlobalId(row.GlobalId, row.UnitId);
                if (row.Mount && unit > 0 && StableHorseAccess.Current.FindLink(unit, (uint)row.GlobalId,
                    row.PlayerId, out StableHorseSlot slot) == StableHorseLinkStatus.Linked &&
                    slot.StableId == row.StableId && slot.StableGlobalId == row.StableGlobalId && slot.Slot == row.Stall)
                {
                    pending.Allocation = slot;
                    pending.HasHorseAllocation = true;
                }
                var target = row.Mount ? eChimps.CHIMP_TYPE_KNIGHT : eChimps.CHIMP_TYPE_SWORDSMAN;
                if (!IsPendingRuntimeActive() || unit <= 0 || (row.Mount && !pending.HasHorseAllocation) ||
                    !unitLimitBridge.TryReserveOne(row.PlayerId, target, out pending.LimitReservationId, out _, out _))
                {
                    CancelPending(pending, "restore-invalid", refundGold: true, releaseReservedHorse: true);
                    continue;
                }
                pendingTransformations.Add(row.GlobalId, pending);
                pendingViewStale = true;
            }
            if (pendingTransformations.Count != 0) EnsureVisualSubscriptions();
        }
    }
}
