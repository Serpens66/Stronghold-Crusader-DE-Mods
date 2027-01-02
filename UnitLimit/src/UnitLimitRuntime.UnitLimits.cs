using BepInEx.Logging;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.EventAPI.MapLoader;
using SHCDESE.EventAPI.Player;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;

namespace UnitLimit
{
    public sealed partial class UnitLimitRuntime
    {
        // IEquatable avoids boxing on every dictionary lookup (per GUI check and unit event).
        private struct PendingRecruitmentKey : IEquatable<PendingRecruitmentKey>
        {
            public readonly int PlayerId;
            public readonly eChimps UnitType;

            public PendingRecruitmentKey(int playerId, eChimps unitType)
            {
                PlayerId = playerId;
                UnitType = unitType;
            }

            public bool Equals(PendingRecruitmentKey other) => PlayerId == other.PlayerId && UnitType == other.UnitType;

            public override bool Equals(object obj) => obj is PendingRecruitmentKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return (PlayerId * 397) ^ (int)UnitType;
                }
            }
        }

        private sealed class PendingRecruitmentQueue
        {
            private readonly Queue<DateTime> expirations = new Queue<DateTime>();

            public int Count => expirations.Count;

            public void Add(DateTime expiration, int amount)
            {
                for (int i = 0; i < amount; i++)
                    expirations.Enqueue(expiration);
            }

            public bool ConsumeOne()
            {
                if (expirations.Count == 0)
                    return false;

                expirations.Dequeue();
                return true;
            }

            public int RemoveExpired(DateTime now)
            {
                int before = expirations.Count;
                while (expirations.Count > 0 && expirations.Peek() <= now)
                    expirations.Dequeue();

                return before - expirations.Count;
            }
        }

        private readonly struct ExpiredPendingRecruitment
        {
            public readonly PendingRecruitmentKey Key;
            public readonly int Expired;
            public readonly int Remaining;

            public ExpiredPendingRecruitment(PendingRecruitmentKey key, int expired, int remaining)
            {
                Key = key;
                Expired = expired;
                Remaining = remaining;
            }
        }

        internal MakeTroopGameActionDecision DecideMakeTroopGameAction(
            int amount,
            eChimps unitType,
            int rawUnitType,
            bool interpretCtrlSentinel)
        {
            try
            {
                return DecideLocalUnitRecruitmentRequest(
                    amount,
                    unitType,
                    rawUnitType,
                    interpretCtrlSentinel);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "UnitLimit/UnitLimitRuntime.UnitLimits/DecideMakeTroopGameAction", "Unit limit game action event failed:", ex);
                return MakeTroopGameActionDecision.AllowOriginal();
            }
        }

        private MakeTroopGameActionDecision DecideLocalUnitRecruitmentRequest(
            int amount,
            eChimps unitType,
            int rawUnitType,
            bool interpretCtrlSentinel)
        {
            if (!activeUnitCacheAvailable ||
                (IsEngineerSiegeUnit(unitType) && !activeSiegeTentCacheAvailable))
            {
                return MakeTroopGameActionDecision.AllowOriginal();
            }

            if (!IsEffectsActive)
                return MakeTroopGameActionDecision.AllowOriginal();

            if (amount <= 0)
                return MakeTroopGameActionDecision.AllowOriginal();

            if (!SoldierChimps.Contains(unitType))
                return MakeTroopGameActionDecision.AllowOriginal();

            if (!activeUnitLimits.TryGetValue(unitType, out int limit) || limit < 0)
                return MakeTroopGameActionDecision.AllowOriginal();

            int playerId = GetLocalHumanPlayerId();
            if (playerId <= 0 || APIShared.VariantOrders.Current(playerId)?.IsBuilding == false)
                return MakeTroopGameActionDecision.AllowOriginal();

            RemoveExpiredPendingRecruitments();
            int liveCount = CountAliveUnits(playerId, unitType);
            int pendingCount = GetPendingRecruitmentCount(playerId, unitType);
            int effectiveCount = GetEffectiveUnitCount(playerId, unitType);
            int remaining = limit - effectiveCount;
            int vanillaRequestedAmount = amount;
            if (remaining > 0 &&
                interpretCtrlSentinel &&
                !TryGetCurrentVanillaRecruitAmount(unitType, out vanillaRequestedAmount))
            {
                // Forward the remaining limit as a conservative ceiling. Vanilla
                // still owns peasants, weapons, gold and its native feedback.
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/DecideLocalUnitRecruitmentRequest.could-not-resolve-vanilla",
                    "UnitLimit could not resolve Vanilla's current Ctrl amount; forwarding remaining limit:",
                    "unit", unitType,
                    "player", playerId,
                    "remaining", remaining,
                    "rawUnitType", rawUnitType);
                }
                return MakeTroopGameActionDecision.ForwardAmount(
                    remaining,
                    playerId,
                    unitType,
                    remaining);
            }

            APIShared.Recruitment.RecruitmentConstraintDecision constraint =
                APIShared.Recruitment.RecruitmentRequestPolicy.ApplyMaximum(
                    amount,
                    vanillaRequestedAmount,
                    remaining,
                    interpretCtrlSentinel);
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/DecideLocalUnitRecruitmentRequest.recruitment-decision",
                log,
                "UnitLimit recruitment decision:",
                "unit", unitType,
                "player", playerId,
                "live", liveCount,
                "pending", pendingCount,
                "effective", effectiveCount,
                "remaining", remaining,
                "incomingAmount", amount,
                "interpretCtrlSentinel", interpretCtrlSentinel,
                "vanillaRequestedAmount", vanillaRequestedAmount,
                "effectiveRequestedAmount", constraint.EffectiveRequestedAmount,
                "constraintAction", constraint.Action,
                "forwardedAmount", constraint.AmountToForward,
                "limit", limit,
                "rawUnitType", rawUnitType);
            }

            if (constraint.Action != APIShared.Recruitment.RecruitmentConstraintAction.Block)
            {
                int amountToReserve = constraint.Action == APIShared.Recruitment.RecruitmentConstraintAction.ForwardAmount
                    ? constraint.AmountToForward
                    : constraint.EffectiveRequestedAmount;
                return constraint.Action == APIShared.Recruitment.RecruitmentConstraintAction.ForwardAmount
                    ? MakeTroopGameActionDecision.ForwardAmount(
                        constraint.AmountToForward,
                        playerId,
                        unitType,
                        amountToReserve)
                    : MakeTroopGameActionDecision.AllowOriginalWithPending(
                        playerId,
                        unitType,
                        amountToReserve);
            }

            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/DecideLocalUnitRecruitmentRequest.make-troop-block-exceeded",
                log,
                "MakeTroop block: unit limit exceeded",
                unitType,
                "player", playerId,
                "live", liveCount,
                "pending", pendingCount,
                "effective", effectiveCount,
                "remaining", remaining,
                "incomingAmount", amount,
                "interpretCtrlSentinel", interpretCtrlSentinel,
                "vanillaRequestedAmount", vanillaRequestedAmount,
                "effectiveRequestedAmount", constraint.EffectiveRequestedAmount,
                "constraintAction", constraint.Action,
                "limit", limit,
                "rawUnitType", rawUnitType);
            }

            if (remaining <= 0)
                ShowUnitLimitReachedMessageForLocalPlayer(playerId, unitType, limit);

            RefreshCurrentUnitLimitTooltip();
            return MakeTroopGameActionDecision.BlockAction();
        }

        private void CompleteMakeTroopGameAction(
            MakeTroopGameActionDecision decision,
            int finalChainAmount,
            bool hasConcreteChainAmount)
        {
            int amountToReserve = APIShared.Recruitment.RecruitmentRequestPolicy.ReconcilePendingAmount(
                decision.PendingAmount,
                finalChainAmount,
                hasConcreteChainAmount);
            if (amountToReserve <= 0 || decision.PendingPlayerId <= 0)
                return;

            ReservePendingRecruitment(
                decision.PendingPlayerId,
                decision.PendingUnitType,
                amountToReserve);
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/CompleteMakeTroopGameAction",
                "UnitLimit finalized pending recruitment:",
                "unit", decision.PendingUnitType,
                "player", decision.PendingPlayerId,
                "plannedAmount", decision.PendingAmount,
                "finalChainAmount", finalChainAmount,
                "hasConcreteChainAmount", hasConcreteChainAmount,
                "reservedAmount", amountToReserve);
            }
            RefreshCurrentUnitLimitTooltip();
        }

        private int CountAliveUnits(int playerId, eChimps unitType)
        {
            if (IsEngineerSiegeUnit(unitType))
            {
                return activeUnitCache.GetActiveUnitCount(playerId, unitType) +
                    CountActiveSiegeTentBuildings(playerId, unitType);
            }

            return activeUnitCache.GetActiveUnitCount(playerId, unitType);
        }

        private int CountActiveSiegeTentBuildings(int playerId, eChimps unitType)
        {
            return activeSiegeTentCache.GetActiveSiegeTentCount(playerId, unitType);
        }

        private static bool IsEngineerSiegeUnit(eChimps unitType)
        {
            switch (unitType)
            {
                case eChimps.CHIMP_TYPE_CATAPULT:
                case eChimps.CHIMP_TYPE_TREBUCHET:
                case eChimps.CHIMP_TYPE_BATTERING_RAM:
                case eChimps.CHIMP_TYPE_SIEGE_TOWER:
                case eChimps.CHIMP_TYPE_PORTABLE_SHIELD:
                case eChimps.CHIMP_TYPE_ARAB_BALLISTA:
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryGetSiegeUnitFromMapper(eMappers mapper, out eChimps unitType)
        {
            switch (mapper)
            {
                case eMappers.MAPPER_CATAPULT:
                    unitType = eChimps.CHIMP_TYPE_CATAPULT;
                    return true;
                case eMappers.MAPPER_TREBUCHET:
                    unitType = eChimps.CHIMP_TYPE_TREBUCHET;
                    return true;
                case eMappers.MAPPER_BATTERING_RAM:
                    unitType = eChimps.CHIMP_TYPE_BATTERING_RAM;
                    return true;
                case eMappers.MAPPER_SIEGE_TOWER:
                    unitType = eChimps.CHIMP_TYPE_SIEGE_TOWER;
                    return true;
                case eMappers.MAPPER_PORTABLE_SHIELD:
                    unitType = eChimps.CHIMP_TYPE_PORTABLE_SHIELD;
                    return true;
                case eMappers.MAPPER_PEOPLE_ARAB_BALLISTA:
                case eMappers.MAPPER_ARAB_BALLISTA:
                    unitType = eChimps.CHIMP_TYPE_ARAB_BALLISTA;
                    return true;
                default:
                    unitType = eChimps.CHIMP_TYPE_NULL;
                    return false;
            }
        }

        private void OnBuildingPlacementValidation(BuildingPlacementValidationEventArgs args)
        {
            try
            {
                ValidateSiegeTentPlacement(args);
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "UnitLimit/UnitLimitRuntime.UnitLimits/OnBuildingPlacementValidation", "Unit limit siege placement validation failed:", ex);
            }
        }

        private void ValidateSiegeTentPlacement(BuildingPlacementValidationEventArgs args)
        {
            if (!IsEffectsActive)
                return;

            if (GamePlayerManagerAPI.Instance.IsAIPlayer(args.PlayerId))
                return;

            if (APIShared.VariantOrders.Current(args.PlayerId) != null ||
                !TryGetSiegeUnitFromMapper(args.Mappers, out eChimps unitType))
                return;

            if (!activeUnitLimits.TryGetValue(unitType, out int limit) || limit < 0)
                return;

            int count = CountAliveUnits(args.PlayerId, unitType);
            if (count < limit)
                return;

            args.CustomValidationRules = true;
            args.ForceBlockPlacementState = true;
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/ValidateSiegeTentPlacement",
                "Siege tent placement blocked by unit limit:",
                "player", args.PlayerId,
                "mapper", args.Mappers,
                "unit", unitType,
                "count", count,
                "limit", limit);
            }
            ShowUnitLimitReachedMessage(unitType, limit);
        }

        // pendingRecruitments is written by recruit clicks, tooltips and GUI checks on Unity and read or consumed by
        // unit events and Chore refreshes on the engine thread; every access holds externalReservationSyncRoot.
        // Nothing under that lock takes the engine monitor, notifies, logs or touches UI.
        private int GetPendingRecruitmentCount(int playerId, eChimps unitType)
        {
            lock (externalReservationSyncRoot)
                return GetPendingRecruitmentCountLocked(playerId, unitType);
        }

        private int GetPendingRecruitmentCountLocked(int playerId, eChimps unitType)
        {
            PendingRecruitmentKey key = new PendingRecruitmentKey(playerId, unitType);
            if (!pendingRecruitments.TryGetValue(key, out PendingRecruitmentQueue pending))
                return 0;

            return pending.Count;
        }

        private void ReservePendingRecruitment(int playerId, eChimps unitType, int amount)
        {
            if (amount <= 0)
                return;

            PendingRecruitmentKey key = new PendingRecruitmentKey(playerId, unitType);
            DateTime expiration = DateTime.UtcNow + PendingRecruitmentLifetime;
            lock (externalReservationSyncRoot)
            {
                if (!pendingRecruitments.TryGetValue(key, out PendingRecruitmentQueue pending))
                {
                    pending = new PendingRecruitmentQueue();
                    pendingRecruitments[key] = pending;
                }

                pending.Add(expiration, amount);
            }

            UnitLimitIntegration.NotifyStateChanged();
        }

        private bool ConsumePendingRecruitment(int playerId, eChimps unitType)
        {
            RemoveExpiredPendingRecruitments();
            PendingRecruitmentKey key = new PendingRecruitmentKey(playerId, unitType);
            lock (externalReservationSyncRoot)
            {
                if (!pendingRecruitments.TryGetValue(key, out PendingRecruitmentQueue pending) || !pending.ConsumeOne())
                    return false;

                int remaining = pending.Count;
                if (remaining == 0)
                    pendingRecruitments.Remove(key);
            }

            return true;
        }

        private void RemoveExpiredPendingRecruitments()
        {
            DateTime now = DateTime.UtcNow;
            List<PendingRecruitmentKey> emptyKeys = null;
            List<ExpiredPendingRecruitment> expiredForLog = null;
            bool changed = false;
            lock (externalReservationSyncRoot)
            {
                if (pendingRecruitments.Count == 0)
                    return;

                foreach (KeyValuePair<PendingRecruitmentKey, PendingRecruitmentQueue> entry in pendingRecruitments)
                {
                    int expired = entry.Value.RemoveExpired(now);
                    if (expired > 0)
                    {
                        changed = true;
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        {
                            if (expiredForLog == null)
                                expiredForLog = new List<ExpiredPendingRecruitment>();

                            expiredForLog.Add(new ExpiredPendingRecruitment(entry.Key, expired, entry.Value.Count));
                        }
                    }

                    if (entry.Value.Count == 0)
                    {
                        if (emptyKeys == null)
                            emptyKeys = new List<PendingRecruitmentKey>();

                        emptyKeys.Add(entry.Key);
                    }
                }

                if (emptyKeys != null)
                {
                    foreach (PendingRecruitmentKey key in emptyKeys)
                        pendingRecruitments.Remove(key);
                }
            }

            if (expiredForLog != null)
            {
                foreach (ExpiredPendingRecruitment entry in expiredForLog)
                {
                    if (ShouldLogHumanPlayer(entry.Key.PlayerId))
                        LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/RemoveExpiredPendingRecruitments", "Pending recruit expired:", entry.Key.UnitType, "player", entry.Key.PlayerId, "expired", entry.Expired, "remaining", entry.Remaining);
                }
            }

            if (changed)
                UnitLimitIntegration.NotifyStateChanged();
        }

        private void ClearPendingRecruitments(string reason)
        {
            int count;
            lock (externalReservationSyncRoot)
            {
                count = pendingRecruitments.Count;
                pendingRecruitments.Clear();
            }

            if (count == 0)
                return;

            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/ClearPendingRecruitments", "Clearing pending recruitments:", reason, "keys", count);
            }
            UnitLimitIntegration.NotifyStateChanged();
        }

        private void OnActiveUnitChanged(ActiveUnitCache.ActiveUnitChangedEventArgs args)
        {
            bool oldSnapshotRelevant = IsLocalSoldierSnapshot(args.OldSnapshot);
            bool newSnapshotRelevant = IsLocalSoldierSnapshot(args.NewSnapshot);
            if (!oldSnapshotRelevant && !newSnapshotRelevant)
                return;

            if (newSnapshotRelevant &&
                (args.Reason == ActiveUnitCache.ActiveUnitChangeReason.Created ||
                    args.Reason == ActiveUnitCache.ActiveUnitChangeReason.TypeChanged))
            {
                eChimps pendingUnitType = GetPendingRecruitmentUnitType(args.NewSnapshot);
                bool consumedExternal = args.Reason == ActiveUnitCache.ActiveUnitChangeReason.Created &&
                    TryConsumeArmedExternalReservation(args.NewSnapshot.OwnerId, pendingUnitType);
                if (!consumedExternal)
                    ConsumePendingRecruitment(args.NewSnapshot.OwnerId, pendingUnitType);
            }

            RefreshCurrentUnitLimitTooltip();
            UnitLimitIntegration.NotifyStateChanged();
        }

        private void OnActiveSiegeTentChanged(ActiveSiegeTentCache.ActiveSiegeTentChangedEventArgs args)
        {
            if (!IsLocalPlayer(args.PlayerId))
                return;

            RefreshCurrentUnitLimitTooltip();
        }

        private bool IsLocalSoldierSnapshot(ActiveUnitCache.UnitSnapshot snapshot)
        {
            return IsActiveUnitState(snapshot.AliveState) &&
                (SoldierChimps.Contains(snapshot.UnitType) ||
                    (snapshot.UnitType == eChimps.CHIMP_SIEGE_TENT &&
                        IsEngineerSiegeUnit(snapshot.TransformIntoUnitOfType))) &&
                IsLocalPlayer(snapshot.OwnerId);
        }

        private static eChimps GetPendingRecruitmentUnitType(ActiveUnitCache.UnitSnapshot snapshot)
        {
            if (snapshot.UnitType == eChimps.CHIMP_SIEGE_TENT &&
                IsEngineerSiegeUnit(snapshot.TransformIntoUnitOfType))
            {
                return snapshot.TransformIntoUnitOfType;
            }

            return snapshot.UnitType;
        }

        private static bool IsActiveUnitState(AliveState aliveState)
        {
            return aliveState == AliveState.IsAlive ||
                aliveState == AliveState.NeedsInit;
        }

        private void ShowUnitLimitReachedMessageForLocalPlayer(int playerId, eChimps unitType, int limit)
        {
            if (!IsLocalPlayer(playerId))
                return;

            ShowUnitLimitReachedMessage(unitType, limit);
        }

        // Show raises PropertyChanged on Noesis-bound view models; simulation callers (external reservations from
        // a Chore) post it to Unity, where a message from an ended mission or after deactivation is dropped.
        private void ShowUnitLimitReachedMessage(eChimps unitType, int limit)
        {
            if (IsUnityThread)
            {
                ShowUnitLimitReachedMessageOnUnity(unitType, limit);
                return;
            }

            RunPresentationOnUnity(() =>
            {
                if (IsEffectsActive)
                    ShowUnitLimitReachedMessageOnUnity(unitType, limit);
            });
        }

        private void ShowUnitLimitReachedMessageOnUnity(eChimps unitType, int limit)
        {
            string message = SerpLocalization.Get(SerpLocalization.Max) + " " + limit + " " + GetLocalizedUnitName(unitType);
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/ShowUnitLimitReachedMessage", "Unit limit notification shown:", unitType, message);
            }
            if (IsEngineerSiegeUnit(unitType))
                DisplaySiegeLimitNotification(message);
            else
                DisplayLimitNotification(message);
        }

        private void ApplyUnitLimits()
        {
            variantLimits = UnitLimitLobbyViewModel.ParseSerializedLimits(settings.UnitLimits);
            ClearExternalReservations("ApplyUnitLimits");
            activeUnitLimits.Clear();
            Dictionary<eChimps, int> parsedLimits = ParseEnumAmounts<eChimps>(settings.UnitLimits);
            foreach (KeyValuePair<eChimps, int> entry in parsedLimits)
            {
                if (!SoldierChimps.Contains(entry.Key))
                {
                    {
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                            LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/ApplyUnitLimits.type-not-supported-recruitable", "Unit limit type is not a supported recruitable soldier:", entry.Key);
                    }
                    continue;
                }

                activeUnitLimits[entry.Key] = entry.Value;
                if (entry.Value >= 0)
                    {
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                            LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/ApplyUnitLimits.active", "Active unit limit:", entry.Key, "=", entry.Value);
                    }
            }

            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime.UnitLimits/ApplyUnitLimits.applied-active-rules", "Applied active unit limit rules:", activeUnitLimits.Count);
            }
            RefreshCurrentUnitLimitTooltip();
            UnitLimitIntegration.NotifyStateChanged();
        }

        private void ResetUnitRecruitableTracking()
        {
            ClearPendingRecruitments("ResetUnitRecruitableTracking");
        }

        private int GetLocalHumanPlayerId()
        {
            int playerId = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            return IsUsableHumanPlayerId(playerId) ? playerId : -1;
        }

        private bool IsUsableHumanPlayerId(int playerId)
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

        private bool ShouldLogHumanPlayer(int playerId)
        {
            return IsUsableHumanPlayerId(playerId);
        }

    }
}

