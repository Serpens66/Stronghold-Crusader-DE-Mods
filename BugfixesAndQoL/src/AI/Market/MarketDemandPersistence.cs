using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using APIShared;
using APIShared.Economy;
using APIShared.Multiplayer;
using APIShared.Savegames;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;

namespace BugfixesAndQoL.AI.Market
{
    internal static unsafe partial class MarketPendingDemandFix
    {
        private const string AgreementFeature = "pending-demand-v1";
        private const string RepairRecord = "market-demand-ledger";
        private static AiMarketRegistration marketRegistration;
        private static VersionedSaveDataHandle saveHandle;
        private static MissionContext attempt;
        private static long preparedSession, restoredInvocation;
        private static MarketDemandSaveRow[] preparedRows;
        private static Exception preparedFailure;
        private static bool consumersReady, resyncRegistered, consumersAttempted, agreementRegistered;
        private static int requested;
        private static MarketDemandMissionState worldState;
        internal static bool FeatureReady => Ready && consumersReady && saveHandle != null && CorrectionFailures == 0 && AiMarketEvents.IsAvailable &&
            VersionedSaveData.IsAtomicWriteAvailable && NativeWorldRestoreEvents.IsAvailable;
        private static bool MultiplayerReady => Requested && (!(workshopTrade || reserves) || quote != null) && (!reserves || sales != null) && FeatureReady && agreementRegistered && resyncRegistered &&
            MultiplayerResyncEvents.CheckIntegrity() && MultiplayerResyncData.CheckIntegrity();
        private static bool Requested => System.Threading.Volatile.Read(ref requested) != 0;
        private static bool SelectedForCurrentWorld => Requested && FeatureReady && attempt != null && !attempt.IsEditor &&
            (!attempt.Mode.IsRealMultiplayer || worldState.Agreed);
        private static bool AdmittedForCurrentWorld => SelectedForCurrentWorld && !worldState.InRepair && !MultiplayerResyncEvents.IsInProgress;

        internal static void SetRequested(bool enabled, bool workshops = false, bool protect = false)
        {
            lock (gate)
            {
                workshopTrade = enabled && workshops;
                reserves = enabled && protect;
                sales?.SetEnabled(reserves);
                System.Threading.Volatile.Write(ref requested, enabled ? 1 : 0);
                if (!enabled) ClearPrivateLedger();
                PublishWorldGate();
            }
        }
        private static void ClearPrivateLedger()
        {
            Array.Clear(requests, 0, requests.Length);
            Array.Clear(decisionDepth, 0, decisionDepth.Length);
            preparedRows = null; preparedFailure = null; preparedSession = restoredInvocation = 0;
        }

        internal static void InitializeConsumers(BepInEx.Logging.ManualLogSource log)
        {
            if (consumersAttempted) return;
            consumersAttempted = true;
            RegisterSales(log);
            // Publish the optional feature catalogue even when a local native hook
            // is unavailable. Every peer then agrees to leave this fix inactive.
            try
            {
                SimulationAgreement.Register(Owner, AgreementFeature, false, () => MultiplayerReady, SetAgreement);
                agreementRegistered = true;
            }
            catch (Exception failure) { Shared.DebugLogHelper.LogError(log, "AI_MARKET_MP_UNAVAILABLE: " + failure); }
            bool marketReady = false, restoreReady = false, missionReady = false;
            try
            {
                if (!AiMarketEvents.TryRegister(Owner, "pending-demand", MarketBegin, MarketEnd,
                    out marketRegistration, out string reason, -100, FailCorrection)) throw new InvalidOperationException(reason);
                marketRegistration.SetEnabled(true); marketReady = true;
            }
            catch (Exception failure) { RegistrationFailure("market observer", failure); }
            try
            {
                var registration = new VersionedSaveDataRegistration(Owner, "AIMarketPendingDemand", 1, 1,
                    new[] { "ledger" }, CaptureLedger, _ => { })
                { Prepared = PrepareLedger, SimulationRelevant = true, RequireAtomicWrite = true };
                if (!VersionedSaveData.TryRegister(registration, out saveHandle, out string reason)) throw new InvalidOperationException(reason);
            }
            catch (Exception failure) { RegistrationFailure("save participant", failure); }
            try
            {
                if (!NativeWorldRestoreEvents.TryRegister(Owner, "market-ledger", RestoreLedger, out string reason, -100))
                    throw new InvalidOperationException(reason);
                restoreReady = true;
            }
            catch (Exception failure) { RegistrationFailure("restore participant", failure); }
            try
            {
                resyncRegistered = MultiplayerResync.TryRegister<Request[]>(Owner, RepairRecord, 1, MarketDemandSaveCodec.MaximumEncodedBytes,
                    CaptureRepairLedger, PrepareRepairLedger, CommitRepairLedger, out string reason,
                    SuspendForRepair, ResumeAfterRepair, order: -100,
                    checkpoint: CaptureLedgerCheckpoint, automatic: true);
                if (!resyncRegistered) Shared.DebugLogHelper.LogError(log, "AI_MARKET_MP_UNAVAILABLE: " + reason);
            }
            catch (Exception failure) { Shared.DebugLogHelper.LogError(log, "AI_MARKET_MP_UNAVAILABLE: " + failure); }
            try
            {
                if (!ApiShared.ForMod(Owner).TryGetMissionLifecycle(out var missions, out var diagnostic) ||
                    !missions.TryRegisterObserver("market-demand", OnDemandStarted, note => EndDemandAttempt(note.Context.SessionId), OnDemandInitialization, out diagnostic))
                    throw new InvalidOperationException(diagnostic?.Reason ?? "Market demand lifecycle unavailable.");
                missionReady = true;
            }
            catch (Exception failure) { RegistrationFailure("mission observer", failure); }
            consumersReady = marketReady && saveHandle != null && restoreReady && missionReady;
            lock (gate) PublishWorldGate();
        }
        private static void RegistrationFailure(string operation, Exception failure) =>
            RecordFailure(new InvalidOperationException("AI market " + operation + " unavailable.", failure));

        private static long MarketBegin(AiMarketContext context)
        {
            if (context.Operation != AiMarketOperation.PurchaseDecision || System.Threading.Volatile.Read(ref sessionActive) == 0) return 0;
            BeforeDecision(context.PlayerId, 0);
            long token = (workshopTrade || reserves && sales != null) && quote != null ? BeginWorkshopTrade(context.PlayerId) : 1;
            EnterDecision(context.PlayerId);
            return token;
        }
        private static void MarketEnd(AiMarketContext context, long token, bool completed, int rawResult)
        {
            if (token == 0) return;
            try { EndWorkshopTrade(context.PlayerId, token); }
            finally { LeaveDecision(context.PlayerId); AfterDecision(context.PlayerId); }
        }
        private static void SetAgreement(bool enabled)
        { lock (gate) { worldState.Agreed = enabled; if (!enabled && attempt?.Mode.IsRealMultiplayer == true) ClearPrivateLedger(); PublishWorldGate(); } }
        private static void PublishWorldGate()
        {
            bool allowed = worldState.CanObserve && AdmittedForCurrentWorld;
            sessionActive = allowed ? 1 : 0;
            if (writerGate != IntPtr.Zero) *(int*)writerGate = sessionActive;
            if (receiptGate != IntPtr.Zero) *(int*)receiptGate = allowed ? corrective : 0;
        }
        private static void OnDemandInitialization(MissionLifecycleNotification note)
        {
            if (!note.IsBeforeInitialization) return;
            lock (gate)
            {
                BeginDemandAttempt(note.Context);
                worldState.NativeArmed = note.Phase == MissionInitializationPhase.BeforeNativeStart;
                PublishWorldGate();
            }
        }
        private static void OnDemandStarted(MissionLifecycleNotification note)
        {
            // The main bootstrap owns the shared patch report. Revalidate this
            // feature without resetting a ledger restored before the first fold.
            lock (gate)
            {
                RecheckDemandIntegrity();
                BeginDemandAttempt(note.Context);
                worldState.NativeArmed = true;
                PublishWorldGate();
            }
        }
        private static void RecheckDemandIntegrity()
        {
            if (!Ready) return;
            MarketFixesDemandSource.Recheck();
            if (!AiMarketEvents.CheckIntegrity())
            { FailCorrection(new InvalidOperationException("Shared AI market entry integrity differs at mission start.")); return; }
            for (int index = 0; index < hooks.Length; index++)
                if (!hooks[index].IntegrityReady)
                { FailCorrection(new InvalidOperationException("Demand writer live integrity differs at mission start.")); return; }
        }
        private static void BeginDemandAttempt(MissionContext context)
        {
            lock (gate)
            {
                bool changed = worldState.Begin(context.SessionId, context.IsEditor, context.Mode.IsRealMultiplayer);
                if (!changed) { attempt = context; PublishWorldGate(); return; }
                End(); attempt = context;
                preparedSession = restoredInvocation = 0; preparedRows = null; preparedFailure = null;
                if (!context.IsEditor) Reset(context.SessionId);
                PublishWorldGate();
            }
        }
        private static void EndDemandAttempt(long id)
        { lock (gate) { if (attempt?.SessionId != id) return; End(); worldState.End(); attempt = null; preparedSession = 0; preparedRows = null; preparedFailure = null; } }
        private static void SuspendForRepair()
        { lock (gate) { worldState.InRepair = true; PublishWorldGate(); } }
        private static void ResumeAfterRepair()
        { lock (gate) { Array.Clear(decisionDepth, 0, decisionDepth.Length); worldState.InRepair = false; PublishWorldGate(); } }

        private static bool CaptureLedger(VersionedSaveWriter writer)
        {
            lock (gate)
            {
                if (SelectedForCurrentWorld && (worldState.InRepair || MultiplayerResyncEvents.IsInProgress))
                    throw new InvalidOperationException("Cannot save market ledger during repair.");
                var rows = AdmittedForCurrentWorld ? SnapshotLedger(repair: false) : Array.Empty<MarketDemandSaveRow>();
                writer.Write("ledger", MarketDemandSaveCodec.Encode(rows));
                return true;
            }
        }

        private static byte[] CaptureLedgerCheckpoint()
        {
            lock (gate)
                return AdmittedForCurrentWorld ? MarketDemandSaveCodec.Encode(SnapshotLedger(repair: true)) : Array.Empty<byte>();
        }

        private static byte[] CaptureRepairLedger()
        {
            lock (gate)
            {
                if (!SelectedForCurrentWorld) return Array.Empty<byte>();
                if (!worldState.InRepair) throw new InvalidOperationException("Market ledger writers were not suspended for repair.");
                // Private provenance is frozen at Started. Capture still reads current native
                // cells and policy, so the host takes this snapshot at the late boundary.
                return MarketDemandSaveCodec.Encode(SnapshotLedger(repair: true));
            }
        }

        private static MarketDemandSaveRow[] SnapshotLedger(bool repair)
        {
            var rows = new List<MarketDemandSaveRow>(MarketDemandSaveCodec.MaximumRows);
            for (int player = 1; player <= Players; player++)
            {
                if (decisionDepth[player] != 0)
                    throw new InvalidOperationException("Cannot capture market ledger inside an unfinished native purchase decision.");
                for (int good = 1; good < Goods; good++)
                {
                    Request r = requests[player * Goods + good];
                    if (!r.Target.Active) continue;
                    if (repair && r.WaitingAfter)
                        throw new InvalidOperationException("Cannot repair market ledger inside an unfinished native demand store.");
                    // Policy/ownership can end before the next market call. A detached row
                    // contributes no authority, and observing it must not change the live ledger.
                    if (!ValidateRestoredRequest(player, good, ref r, rebaseStock: repair)) continue;
                    rows.Add(r.ToSaveRow(player, good));
                }
            }
            return rows.ToArray();
        }

        private static Request[] PrepareRepairLedger(ReadOnlyMemory<byte> bytes)
        {
            lock (gate)
            {
                bool selected = SelectedForCurrentWorld;
                if (bytes.IsEmpty != !selected || (selected && !worldState.InRepair))
                    throw new InvalidDataException("Peers disagree on market ledger repair admission.");
                var rows = selected ? MarketDemandSaveCodec.Decode(bytes.ToArray()) : Array.Empty<MarketDemandSaveRow>();
                if (!TryPrepareRequests(rows, out var replacement))
                    throw new InvalidDataException("Host market ledger does not match the repaired native purchase cells, policy or origin.");
                return replacement;
            }
        }

        private static void CommitRepairLedger(Request[] replacement) => Volatile.Write(ref requests, replacement);

        private static void PrepareLedger(VersionedSaveLoad load)
        {
            lock (gate)
                if (!AdmittedForCurrentWorld) { ClearPrivateLedger(); return; }
            MarketDemandSaveRow[] rows = null; Exception error = null;
            try
            {
                if (load.Status == VersionedSaveLoadStatus.Restored)
                {
                    if (!load.Entries.TryGetValue("ledger", out byte[] bytes)) throw new InvalidOperationException("Missing market ledger entry.");
                    rows = MarketDemandSaveCodec.Decode(bytes);
                }
                else if (load.Status == VersionedSaveLoadStatus.NoRecord || load.Status == VersionedSaveLoadStatus.OutOfScope)
                    rows = Array.Empty<MarketDemandSaveRow>();
                else throw new InvalidOperationException("Market ledger cannot be restored: " + load.Status);
            }
            catch (Exception failure) { error = failure; }
            lock (gate)
            {
                if (!AdmittedForCurrentWorld) { ClearPrivateLedger(); return; }
                preparedSession = attempt.SessionId; preparedRows = rows; preparedFailure = error;
            }
        }
        private static bool RestoreLedger(NativeWorldRestoreContext context)
        {
            try
            {
                bool accepted = RestoreLedgerCore(context);
                if (!accepted)
                    ReportRestoreFault("ledger-restore-validation-failed", "AI market ledger cannot validate the restored native world.");
                return accepted;
            }
            catch (Exception failure)
            {
                ReportRestoreFault("ledger-restore-exception", "AI market ledger restore failed: " + failure.Message, failure);
                throw; // The shared restore owner catches this and rejects initialization once.
            }
        }
        private static void ReportRestoreFault(string causeCode, string message, Exception error = null)
        {
            bool active;
            lock (gate) active = AdmittedForCurrentWorld;
            if (active) SimulationAgreement.ReportFault(Owner, AgreementFeature, causeCode, message, error);
        }
        private static bool RestoreLedgerCore(NativeWorldRestoreContext context)
        {
            lock (gate)
            {
                if (!AdmittedForCurrentWorld) { ClearPrivateLedger(); return true; }
                if (context.Mission == null || attempt.SessionId != context.Mission.SessionId) return false;
                if (attempt.Mode.IsRealMultiplayer && !worldState.Agreed) return false;
                if (restoredInvocation == context.InvocationId) return true;
                if (preparedFailure != null) throw new InvalidOperationException("AI market ledger preparation failed.", preparedFailure);
                if (preparedSession != attempt.SessionId || preparedRows == null)
                {
                    if (attempt.IsSave) return false;
                    Array.Clear(requests, 0, requests.Length);
                    worldState.NativeArmed = true; PublishWorldGate(); return true;
                }
                if (!TryPrepareRequests(preparedRows, out var restored)) return false;
                Array.Copy(restored, requests, requests.Length);
                restoredInvocation = context.InvocationId; worldState.NativeArmed = true; PublishWorldGate(); return true;
            }
        }

        private static bool TryPrepareRequests(MarketDemandSaveRow[] rows, out Request[] replacement) =>
            MarketDemandSaveCodec.TryPrepare(rows, Goods, requests.Length, TryPrepareRequest, out replacement);

        private static bool TryPrepareRequest(MarketDemandSaveRow row, out Request request)
        {
            request = new Request { Target = row.Target, SourceRva = row.SourceRva, PolicySourceRva = row.PolicySourceRva,
                GoalSession = attempt.SessionId, SourceStock = row.SourceStock, GoalAmount = row.GoalAmount,
                AmmoOrigin = new MarketAmmoDemandSource.Origin { UnitId = row.UnitId, Owner = row.UnitOwner,
                    GlobalId = row.UnitGlobalId, CreationTick = row.UnitCreationTick } };
            return ValidateRestoredRequest(row.Player, row.Good, ref request);
        }

        private static bool ValidateRestoredRequest(int player, int good, ref Request request, bool rebaseStock = false)
        {
            if (attempt == null || request.GoalSession != session || request.GoalSession != attempt.SessionId ||
                !ValidCell(player, good) || !GamePlayerManagerAPI.Instance.IsAIPlayer(player) ||
                !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* resources) || resources == null ||
                !DescribeSource(request.SourceRva, good, out bool material, out MarketDemandSourceFamily family, out int padding) ||
                (material ? MarketDemandPolicy.MaterialStockGoal : family == MarketDemandSourceFamily.Ammo ? MarketDemandPolicy.AutoAmmo : MarketDemandPolicy.FixedBatch) != request.Target.Policy ||
                !DescribeSource(request.PolicySourceRva, good, out bool policyMaterial, out MarketDemandSourceFamily policyFamily, out _) ||
                policyMaterial != material || material && request.Target.MaterialPadding != padding || !material && (family != request.Target.Family || policyFamily != family) ||
                !CorrectionCovered(good) ||
                !TryPolicy(player, good, resources, request, out long policy) || policy != request.Target.PolicyToken) return false;
            int pending = ((int*)&resources->r_AIPendingMarketPurchaseAmountNull)[good];
            int stock = ((int*)&resources->r_TotalGoodsNull)[good];
            int aicId = unchecked((int)resources->r_AILordMinusOne);
            if (rebaseStock)
            {
                // Later Chores in the same dispatch list can change native stock after Started.
                // Retain already-proven credit on the detached copy and skip unobserved gains.
                if (!request.Target.TryRebaseObservedStock(pending, stock, aicId)) return false;
            }
            else if (pending != request.Target.ExpectedPending || stock != request.Target.LastObservedStock ||
                aicId != request.Target.AicId) return false;
            if (request.Target.Policy != MarketDemandPolicy.AutoAmmo) return true;
            // An ended origin can still own this exact positive cell. Preserve the row so the
            // next normal purchase decision can cancel it before Vanilla spends on the old goal.
            return request.AmmoOrigin.TryDesired(player, stock, out _) != MarketAmmoDemandSource.Result.Unknown;
        }
    }
}
