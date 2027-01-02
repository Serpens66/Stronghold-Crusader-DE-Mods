using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System.Collections.Generic;
using System.Threading;

namespace UnitLimit
{
    public sealed partial class UnitLimitRuntime
    {
        private readonly object externalReservationSyncRoot = new object();
        private readonly Dictionary<long, ExternalUnitReservation> externalReservations =
            new Dictionary<long, ExternalUnitReservation>();
        private long nextExternalReservationId;
        private long armedExternalReservationId;
        private int externalLimitsAdmitted;

        internal const string ExternalLimitsAgreementId = "external-limits";

        // Knight transformations (ExtraFeatures) read the limits in a Chore on every peer. In real multiplayer a peer
        // without its unit cache or repair boundary would decide alone; the optional agreement admits the external limits
        // on all peers or on none (then transformations ignore UnitLimit everywhere, logged as an error at the start).
        // Registration fails only for a contract violation (thread, duplicate); the external limits then stay unadmitted here,
        // and the agreement refuses a lobby whose peers registered different features.
        internal void RegisterExternalLimitAgreement()
        {
            try
            {
                APIShared.Multiplayer.SimulationAgreement.Register(UnitLimitPlugin.PluginGuid, ExternalLimitsAgreementId, false,
                    IsExternalLimitReady, admitted => Volatile.Write(ref externalLimitsAdmitted, admitted ? 1 : 0));
            }
            catch (System.Exception error)
            {
                Shared.DebugLogHelper.LogError(log, "UnitLimit external-limit agreement unavailable: " + error.Message);
            }
        }

        // Side-effect free; startup results only.
        private bool IsExternalLimitReady() => libraryInitialized && activeUnitCacheAvailable && resyncRegistered;

        // Outside real multiplayer the agreement retires its features (false); there the local checks decide alone.
        private bool ExternalLimitsAgreed =>
            !Shared.GameplayModActivationGate.Snapshot.IsRealMultiplayer || Volatile.Read(ref externalLimitsAdmitted) != 0;

        // Unity thread, at the start of a gameplay session.
        private void ReportUnadmittedExternalLimits()
        {
            // Knight transformations create knights and swordsmen; other limits are not affected.
            if (ExternalLimitsAgreed || !EffectsEnabled ||
                !(activeUnitLimits.TryGetValue(eChimps.CHIMP_TYPE_KNIGHT, out int knights) && knights >= 0 ||
                  activeUnitLimits.TryGetValue(eChimps.CHIMP_TYPE_SWORDSMAN, out int swordsmen) && swordsmen >= 0))
                return;
            Shared.DebugLogHelper.LogError(log, "UnitLimit limits are not admitted for knight transformations in this multiplayer " +
                "world (a peer lacks the unit cache or the repair boundary); transformations ignore unit limits on all peers.");
        }

        internal bool TryGetExternalCapacity(int playerId, int rawUnitType, out int count, out int limit)
        {
            count = 0;
            limit = -1;
            if (!TryGetFiniteExternalLimit(playerId, rawUnitType, out eChimps unitType, out limit))
                return false;

            RemoveExpiredPendingRecruitments();
            count = GetEffectiveUnitCount(playerId, unitType);
            return true;
        }

        internal bool TryReserveExternalUnit(
            int playerId,
            int rawUnitType,
            out long reservationId,
            out int count,
            out int limit)
        {
            reservationId = 0;
            count = 0;
            limit = -1;
            if (!TryGetFiniteExternalLimit(playerId, rawUnitType, out eChimps unitType, out limit))
                return true;

            bool limitReached;
            lock (externalReservationSyncRoot)
            {
                count = GetSimulationUnitCountLocked(playerId, unitType);
                limitReached = count >= limit;
                if (limitReached)
                    reservationId = 0;
                else
                    reservationId = CreateExternalReservationLocked(playerId, unitType);

                if (!limitReached)
                    count++;
            }

            // Called from the knight transformation Chore on the simulation thread: presentation goes to Unity.
            if (limitReached)
            {
                ShowUnitLimitReachedMessageForLocalPlayer(playerId, unitType, limit);
                return false;
            }

            UnitLimitIntegration.NotifyStateChanged();
            RunPresentationOnUnity(RefreshCurrentUnitLimitTooltip);
            return true;
        }

        private long CreateExternalReservationLocked(int playerId, eChimps unitType)
        {
            do
            {
                nextExternalReservationId++;
                if (nextExternalReservationId <= 0)
                    nextExternalReservationId = 1;
            }
            while (externalReservations.ContainsKey(nextExternalReservationId));

            long reservationId = nextExternalReservationId;
            externalReservations.Add(
                reservationId,
                new ExternalUnitReservation(playerId, unitType));
            return reservationId;
        }

        internal bool TryArmExternalReservation(long reservationId)
        {
            lock (externalReservationSyncRoot)
            {
                if (!externalReservations.ContainsKey(reservationId))
                    return false;

                if (armedExternalReservationId == reservationId)
                    return true;
                if (armedExternalReservationId != 0)
                    return false;

                armedExternalReservationId = reservationId;
                return true;
            }
        }

        internal void ReleaseExternalReservation(long reservationId)
        {
            bool changed;
            lock (externalReservationSyncRoot)
            {
                if (armedExternalReservationId == reservationId)
                    armedExternalReservationId = 0;
                changed = externalReservations.Remove(reservationId);
            }

            if (!changed)
                return;

            UnitLimitIntegration.NotifyStateChanged();
            RunPresentationOnUnity(RefreshCurrentUnitLimitTooltip);
        }

        private bool TryConsumeArmedExternalReservation(int playerId, eChimps unitType)
        {
            bool consumed = false;
            lock (externalReservationSyncRoot)
            {
                long reservationId = armedExternalReservationId;
                if (reservationId != 0 &&
                    externalReservations.TryGetValue(reservationId, out ExternalUnitReservation reservation) &&
                    reservation.PlayerId == playerId &&
                    reservation.UnitType == unitType)
                {
                    externalReservations.Remove(reservationId);
                    armedExternalReservationId = 0;
                    consumed = true;
                }
            }

            return consumed;
        }

        private int GetEffectiveUnitCount(int playerId, eChimps unitType)
        {
            lock (externalReservationSyncRoot)
                return GetEffectiveUnitCountLocked(playerId, unitType);
        }

        private int GetEffectiveUnitCountLocked(int playerId, eChimps unitType)
        {
            return CountAliveUnits(playerId, unitType) +
                GetPendingRecruitmentCountLocked(playerId, unitType) +
                GetExternalReservationCountLocked(playerId, unitType);
        }

        // Callers decide in the simulation on every peer (ExtraFeatures' knight transformation Chore), so the decision
        // reads only state that is equal there: live units and the external reservations, which are created and
        // released in the simulation as well (and cleared only at mission or settings changes). Pending recruitments are recorded only on the peer whose player clicked
        // and expire by wall-clock time; counting them would let peers decide differently. In the short window
        // between a recruit click and the recruit's arrival this may let one transformation exceed the limit.
        private int GetSimulationUnitCountLocked(int playerId, eChimps unitType)
        {
            return CountAliveUnits(playerId, unitType) +
                GetExternalReservationCountLocked(playerId, unitType);
        }

        private int GetExternalReservationCountLocked(int playerId, eChimps unitType)
        {
            int count = 0;
            foreach (ExternalUnitReservation reservation in externalReservations.Values)
            {
                if (reservation.PlayerId == playerId && reservation.UnitType == unitType)
                    count++;
            }

            return count;
        }

        private bool TryGetFiniteExternalLimit(
            int playerId,
            int rawUnitType,
            out eChimps unitType,
            out int limit)
        {
            unitType = (eChimps)rawUnitType;
            limit = -1;
            return IsEffectsActive && APIShared.VariantOrders.Current(playerId)?.IsBuilding != false &&
                ExternalLimitsAgreed &&
                activeUnitCacheAvailable &&
                IsUsableHumanPlayerId(playerId) &&
                SoldierChimps.Contains(unitType) &&
                activeUnitLimits.TryGetValue(unitType, out limit) &&
                limit >= 0;
        }

        private void ClearExternalReservations(string reason)
        {
            int count;
            lock (externalReservationSyncRoot)
            {
                count = externalReservations.Count;
                externalReservations.Clear();
                armedExternalReservationId = 0;
            }

            if (count == 0)
                return;

            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    LogDebug("UnitLimit/UnitLimitRuntime.Integration/ClearExternalReservations", "Clearing external unit reservations:", reason, "count", count);
            }
            UnitLimitIntegration.NotifyStateChanged();
        }

        private readonly struct ExternalUnitReservation
        {
            internal ExternalUnitReservation(int playerId, eChimps unitType)
            {
                PlayerId = playerId;
                UnitType = unitType;
            }

            internal int PlayerId { get; }
            internal eChimps UnitType { get; }
        }
    }
}
