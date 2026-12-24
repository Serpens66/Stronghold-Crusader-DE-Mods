using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using APIShared.Multiplayer;
using APIShared.Simulation;
using APIShared.Units;
using APIShared.WorldMutations;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const int OffRepairTriggerTick = 570, OffRepairDeadline = 740, OffWakeObservationTicks = 120;
        private const string ArrivalRescueGuid = "BugfixesAndQoL_Serp";
        private static readonly AiWallRescueProbe ArrivalRepair = new AiWallRescueProbe(true, moving: true,
            parkedSave: true, parkedResync: true);
        private static readonly EmptyArrivalRepairProbe EmptyArrivalRepair = new EmptyArrivalRepairProbe();
        private static readonly Regex ArrivalTransfer = new Regex(
            @"RESYNC_DATA_COMPLETED repair=[0-9]+ records=[0-9]+ requestedRecords=1 transferredBytes=[1-9][0-9]*$");
        private static readonly Regex ArrivalHealthRestored = new Regex(
            @"MAKE_DESYNC_RESYNC_COMPLETED mode=vanilla .* restored=True$");
        private static MethodInfo queueArrivalRepair;

        private static void RegisterParkedResyncChecks()
        {
            Runner.Register("AiWallRescue.RegisterParkedResync", _ => GameSteps.Do(RegisterArrivalRepair));
            Runner.Register("AiWallRescue.ArmParkedResync", _ => ArmAiWallRescue(ArrivalRepair));
            Runner.Register("AiWallRescue.ExpectParkedResync", _ => ObserveAiWallRescue(ArrivalRepair));
            Runner.Register("AiWallRescue.ArmEmptyResync", _ => EmptyArrivalRepair.Arm());
            Runner.Register("AiWallRescue.ExpectEmptyResync", _ => EmptyArrivalRepair.Expect());
        }

        private static void RegisterArrivalRepair()
        {
            Runner.Require(GameSteps.MenuReady() && MultiplayerResyncEvents.IsAvailable,
                "native repair observers must be registered before the first mission");
            queueArrivalRepair = GameSteps.FindType("MakeDesync.Plugin")?.GetMethod("TryQueueAcceptance",
                BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string), typeof(int) }, null);
            Runner.Require(queueArrivalRepair?.ReturnType == typeof(bool), "MakeDesync's repair trigger is unavailable");
            Runner.Require(MultiplayerResyncEvents.TryRegister(FrameworkPlugin.Guid, "test-arrival-shield-before",
                () => { ArrivalRepair.BeforeArrivalRepair(); EmptyArrivalRepair.BeforeRepair(); },
                () => { }, out string reason, order: -200), reason);
            Runner.Require(MultiplayerResyncEvents.TryRegister(FrameworkPlugin.Guid, "test-arrival-shield-frozen",
                () => { ArrivalRepair.FrozenArrivalRepair(); EmptyArrivalRepair.FrozenRepair(); },
                () => { }, out reason, order: -50), reason);
            Runner.Require(MultiplayerResyncEvents.TryRegister(FrameworkPlugin.Guid, "test-arrival-shield-after",
                () => { },
                () => { ArrivalRepair.AfterArrivalRepair(); EmptyArrivalRepair.AfterRepair(); },
                out reason, order: 200), reason);
        }

        private static void QueueArrivalRepair(long session)
        {
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true && !mission.IsSave && mission.SessionId == session &&
                mission.Mode.RealNetworkGameMembers == 2, "arrival-shield repair requires the current two-peer mission");
            if (mission.IsHost == false)
                Runner.Require((bool)queueArrivalRepair.Invoke(null, new object[] { "units", -1 }),
                    "the client could not queue the real lord-health checksum difference");
        }

        private static void RequireArrivalTransfer(long origin)
        {
            Runner.Require(AcceptLog.Count(origin, ArrivalTransfer) == 1,
                "native repair did not transfer exactly one differing host record");
            if (FrameworkPlugin.Missions.Current?.IsHost == false)
                Runner.Require(AcceptLog.Count(origin, ArrivalHealthRestored) == 1,
                    "the native repair did not restore the altered client lord's health");
        }

        private static object RepairMember(object owner, string name) =>
            GameSteps.Read(owner.GetType(), owner, name, BindingFlags.Instance);

        private static MethodInfo RepairMethod(object owner, string name) =>
            owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);

        private static void RequireRescueAdmission(object feature, bool active)
        {
            Runner.Require((bool)RepairMember(feature, "Ready") && (bool)RepairMember(feature, "Active") == active,
                "the effective ground rescue admission did not match the two-PC case");
        }

        private static object ReadFrozenArrivalState(object feature, object workers)
        {
            var frozen = (byte[])RepairMethod(feature, "CaptureResyncState").Invoke(feature, null);
            var decode = feature.GetType().Assembly.GetType("BugfixesAndQoL.TrappedUnitRescue.RescueResyncCodec", true)
                .GetMethod("TryDecode", BindingFlags.Static | BindingFlags.NonPublic);
            object[] decoded = { frozen, null };
            object[] liveWorkerBytes = { null };
            Runner.Require(MultiplayerResyncEvents.IsInProgress && frozen.Length > 0 &&
                (bool)decode.Invoke(null, decoded) &&
                (bool)RepairMethod(workers, "TryCaptureResync").Invoke(workers, liveWorkerBytes) &&
                ((byte[])RepairMember(decoded[1], "Workers")).SequenceEqual((byte[])liveWorkerBytes[0]),
                "the production repair provider did not freeze the verified worker state");
            return decoded[1];
        }

        private static int ApplyArrivalWakeMoat(MoatBrush brush, int owner)
        {
            var tiles = GameTileManagerAPI.Instance;
            int y = IsolatedWallY - 3;
            int tile = tiles.GetTileId(IsolatedWallX + 6, y);
            Runner.Require(tiles.IsTileWalkableAndUnoccupied(tile) && tiles.GetTileBuildingId(tile) == 0 &&
                tiles.GetTileVegetationId(tile) == 0 && tiles.GetTileHeight(tile) < 13 &&
                tiles.GetTilePropertyFlag(tile) == TilePropertyFlag.IsLand, "the local wake terrain control is unavailable");
            CompleteMoat(brush, owner, tile, y);
            Runner.Require(tiles.HasTilePropertyFlag(tile, TilePropertyFlag.IsMoat) && tiles.GetTileHeight(tile) == 0,
                "the native geometry change did not occur");
            return tile;
        }

        private sealed unsafe partial class AiWallRescueProbe
        {
            // Vanilla collects unit checksums every 200 map ticks. MakeDesync applies on
            // its next simulation callback, leaving a short lead before the checksum.
            private const int NativeChecksumPeriod = 200, ArrivalSearchStart = 570, LastArrivalChecksum = 1800;
            private const int EarliestChecksumLead = 8, LatestChecksumLead = 3, ArrivalRepairGrace = 140;
            private const int ArrivalCleanWakeGrace = 2 * NativeChecksumPeriod;
            // The paired fixtures have reached the native repair fence 16 ticks after
            // the checksum. RecoveryTick visits 32 worker ledger slots per native tick.
            private const int ObservedRepairLead = 16, ResumeSlotVisitsPerTick = 32;
            private object arrivalLedgerBefore, queuedWaitingTicket, originalWaitingTicket;
            private int arrivalQueuedTick, arrivalChecksumTick, arrivalRepairTick, arrivalVetoCount, controlledWakeVetoCount;
            private long arrivalGenerationBefore, arrivalLogStart, arrivalLedgerGeneration;
            private string arrivalSchedule;
            private (int Cursor, int Remaining) arrivalDirtyBudget;
            private bool arrivalFrozen, arrivalRebound, observedNaturalWake;
            internal object PreviousWaitingTicket => Volatile.Read(ref originalWaitingTicket);
            internal long PreviousWaitingSession => originalSession;

            private bool ObserveParkedResync(int tick)
            {
                if (arrivalQueuedTick == 0 && tick >= ArrivalSearchStart)
                    FindWaitingRepairWindow(tick);
                if (!arrivalRebound)
                {
                    if (arrivalQueuedTick != 0 && tick >= arrivalChecksumTick + ArrivalRepairGrace)
                        throw new InvalidOperationException("the queued native repair did not restore the waiting arrival shield: " +
                            ArrivalWindowState(Ledger()));
                    return false;
                }
                if (!allowRetry && tick > arrivalRepairTick)
                    WaitForControlledArrivalWake(tick);
                if (allowRetry && tick == wakeTick + FinishOffset)
                {
                    var slots = (IDictionary)ReadInternal(Ledger(), "slotByUnit");
                    Runner.Require(!slots.Contains(unitId) && reissueTick > wakeTick && vetoes.Count == controlledWakeVetoCount,
                        "the selected terrain change did not release and complete the repaired arrival shield");
                    RequireArrivalTransfer(arrivalLogStart);
                    CheckMovingResult(tick);
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=arrival-shield-resync-wake " +
                        $"repairTick={arrivalRepairTick} unit={unitId}/{globalId} wakeTile={wakeTile} wakeTick={wakeTick} " +
                        $"reissueTick={reissueTick} relocations={relocationCalls} orderReleased=True");
                }
                return true;
            }

            private void WaitForControlledArrivalWake(int tick)
            {
                object ledger = Ledger();
                var budget = ArrivalDirtyBudget(ledger);
                object entry = ArrivalEntry(ledger);
                Runner.Require(entry != null && (int)ReadInternal(ledger, "Count") == 1 &&
                    (int)ReadInternal(ledger, "ReservedCount") == 0 && relocationCalls == 1 && reissueCalls == 0,
                    "the transferred arrival shield was lost or accepted a move before the controlled geometry change");
                if (!observedNaturalWake && vetoes.Count > arrivalVetoCount)
                {
                    observedNaturalWake = true;
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=arrival-shield-resync-natural-retry " +
                        $"repairTick={arrivalRepairTick} carriedDirty={arrivalDirtyBudget.Remaining} {ArrivalWindowState(ledger)}");
                }
                if (budget.Remaining != 0 || !TryReadWaiting(ledger))
                {
                    if (tick >= arrivalRepairTick + ArrivalCleanWakeGrace)
                        throw new InvalidOperationException("the restored arrival shield did not settle into a clean waiting state: " +
                            ArrivalWindowState(ledger));
                    return;
                }
                VerifyRestoredWaiting();
                controlledWakeVetoCount = vetoes.Count;
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=arrival-shield-resync-wake-baseline " +
                    $"repairTick={arrivalRepairTick} unit={unitId}/{globalId} carriedDirty={arrivalDirtyBudget.Remaining} " +
                    $"carriedCursor={arrivalDirtyBudget.Cursor} readyCursor={budget.Cursor} dirty=0 waiting=True " +
                    $"preControlVetoes={controlledWakeVetoCount - arrivalVetoCount}");
                ChangeTerrainAndRelease(tick);
            }

            private void FindWaitingRepairWindow(int tick)
            {
                if (tick == ArrivalSearchStart)
                    AcceptLog.Info($"ARRIVAL_RESYNC_SEARCH tick={tick} {ArrivalWindowState(Ledger())}");
                int lead = NativeChecksumPeriod - tick % NativeChecksumPeriod;
                if (lead > EarliestChecksumLead || lead < LatestChecksumLead) return;

                int checksum = tick + lead;
                object ledger = Ledger();
                object entry = ArrivalEntry(ledger);
                if (ParkedSourceReady && entry != null && (int)ReadInternal(ledger, "dirtyRemaining") == 0)
                {
                    bool waiting = TryReadWaiting(ledger);
                    if (waiting)
                        Runner.Require(Digest(ledger) == parkedDigest, "the original arrival-shield receipt changed before queuing repair");
                    long expectedWaitTick = waiting ? tick : ProjectFinalArrivalRetry(tick, ledger, entry);
                    if (expectedWaitTick < checksum + ObservedRepairLead)
                    {
                        var actor = ReadActor();
                        Runner.Require(actor->r_PathPlanStateBitFlags == 5 && actor->r_MovementSubstep == 8,
                            "the original actor lost its native arrival shield before queuing repair");
                        RequireRescueAdmission(feature, true);
                        queuedWaitingTicket = ReadInternal(entry, "Ticket");
                        arrivalLogStart = AcceptLog.Position;
                        QueueArrivalRepair(session);
                        arrivalQueuedTick = tick;
                        arrivalChecksumTick = checksum;
                        AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=arrival-shield-resync-queued " +
                            $"checksum={checksum} unit={unitId}/{globalId} expectedWaitTick={expectedWaitTick} sourceDigest={parkedDigest} " +
                            ArrivalWindowState(ledger));
                        return;
                    }
                }
                if (lead == LatestChecksumLead)
                {
                    string state = ArrivalWindowState(ledger);
                    AcceptLog.Info($"ARRIVAL_RESYNC_WINDOW_MISSED tick={tick} checksum={checksum} {state}");
                    Runner.Require(checksum < LastArrivalChecksum, "no undisturbed waiting arrival shield reached a native checksum window: " + state);
                }
            }

            private long ProjectFinalArrivalRetry(int tick, object ledger, object entry)
            {
                if (!(bool)ReadInternal(entry, "Parked") || (bool)ReadInternal(entry, "Waiting") ||
                    (int)ReadInternal(entry, "Retries") != RetryLimit - 1 ||
                    (int)ReadInternal(ledger, "Count") != 1 || (int)ReadInternal(ledger, "ReservedCount") != 0)
                    return long.MaxValue;

                // This chooses only when to send the checksum difference. The native
                // ledger still has to enter Waiting normally before the real repair.
                int capacity = ((Array)ReadInternal(ledger, "entries")).Length;
                int slot = (int)((IDictionary)ReadInternal(ledger, "slotByUnit"))[unitId];
                int cursor = (int)ReadInternal(ledger, "cursor");
                int nextVisit = (slot + capacity - cursor) % capacity / ResumeSlotVisitsPerTick + 1;
                int sweep = capacity / ResumeSlotVisitsPerTick;
                long due = (long)ReadInternal(entry, "Due");
                long clock = (long)ReadInternal(ReadInternal(feature, "workers"), "clock");
                long ticksAfterFirstVisit = Math.Max(0, due - clock - nextVisit);
                return tick + nextVisit + (ticksAfterFirstVisit + sweep - 1) / sweep * sweep;
            }

            internal void BeforeArrivalRepair()
            {
                if (!Volatile.Read(ref armed) || Done) return;
                try
                {
                    Runner.Require(MultiplayerResyncEvents.IsInProgress && arrivalRepairTick == 0 && arrivalQueuedTick != 0 &&
                        SimulationTickEvents.TryGetCurrentTick(out arrivalRepairTick) && arrivalRepairTick >= arrivalChecksumTick &&
                        WorldMutationEvents.TryGetCurrentWorld(out long sid, out arrivalGenerationBefore) && sid == session,
                        "repair missed the original waiting arrival shield and native world");
                    arrivalLedgerBefore = Ledger();
                    Runner.Require(TryReadWaiting(arrivalLedgerBefore) && Digest(arrivalLedgerBefore) == parkedDigest &&
                        ReferenceEquals(ReadInternal(ArrivalEntry(arrivalLedgerBefore), "Ticket"), queuedWaitingTicket),
                        $"the queued arrival shield was not still waiting at the native repair fence: " +
                        $"queued={arrivalQueuedTick} checksum={arrivalChecksumTick} tick={arrivalRepairTick} {ArrivalWindowState(arrivalLedgerBefore)}");
                    var slots = (IDictionary)ReadInternal(arrivalLedgerBefore, "slotByUnit");
                    Volatile.Write(ref originalWaitingTicket, queuedWaitingTicket);
                    arrivalSchedule = ArrivalSchedule(arrivalLedgerBefore);
                    arrivalDirtyBudget = ArrivalDirtyBudget(arrivalLedgerBefore);
                    arrivalLedgerGeneration = (long)ReadInternal(arrivalLedgerBefore, "generation");
                    arrivalVetoCount = vetoes.Count;
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={arrivalRepairTick} label=arrival-shield-repair-source " +
                        $"unit={unitId}/{globalId} flags=5 vetoes={arrivalVetoCount} digest={parkedDigest} {arrivalSchedule}");
                    if (FrameworkPlugin.Missions.Current.IsHost == false)
                    {
                        Runner.Require((bool)RepairMethod(arrivalLedgerBefore, "ReleaseOwned")
                            .Invoke(arrivalLedgerBefore, new[] { originalWaitingTicket }) && !slots.Contains(unitId) &&
                            ReadActor()->r_PathPlanStateBitFlags == 5,
                            "the client did not withdraw only the managed waiting test receipt");
                        AcceptLog.Info($"ARRIVAL_RESYNC_CLIENT_WITHDRAWN tick={arrivalRepairTick} unit={unitId}/{globalId}");
                    }
                }
                catch (Exception error) { Volatile.Write(ref failure, "before arrival repair: " + error.Message); }
            }

            internal void FrozenArrivalRepair()
            {
                if (!Volatile.Read(ref armed) || Done) return;
                try
                {
                    Runner.Require(arrivalRepairTick != 0, "arrival repair freeze ran without its source observation");
                    ReadFrozenArrivalState(feature, ReadInternal(feature, "workers"));
                    object ledger = Ledger();
                    int count = (int)ReadInternal(ledger, "Count");
                    Runner.Require(count == (FrameworkPlugin.Missions.Current.IsHost == true ? 1 : 0) &&
                        ArrivalDirtyBudget(ledger) == arrivalDirtyBudget,
                        "the frozen repair changed the dirty budget or missed the managed-only client withdrawal");
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={arrivalRepairTick} label=arrival-shield-frozen-budget " +
                        $"cursor={arrivalDirtyBudget.Cursor} dirty={arrivalDirtyBudget.Remaining}");
                    arrivalFrozen = true;
                }
                catch (Exception error) { Volatile.Write(ref failure, "frozen arrival repair: " + error.Message); }
            }

            internal void AfterArrivalRepair()
            {
                if (!Volatile.Read(ref armed) || Done) return;
                try
                {
                    Runner.Require(arrivalFrozen && !arrivalRebound && !MultiplayerResyncEvents.IsInProgress &&
                        SimulationTickEvents.TryGetCurrentTick(out int tick) && tick == arrivalRepairTick,
                        "the waiting receipt did not finish in the native repair tick");
                    Runner.Require(WorldMutationEvents.TryGetCurrentWorld(out long sid, out long generation) &&
                        sid == session && generation > arrivalGenerationBefore, "repair did not publish the new local world");
                    object workers = ReadInternal(feature, "workers"), ledger = Ledger();
                    VerifyRestoredWaiting();
                    Runner.Require(!ReferenceEquals(ledger, arrivalLedgerBefore) && arrivalSchedule == ArrivalSchedule(ledger) &&
                        ArrivalDirtyBudget(ledger) == arrivalDirtyBudget &&
                        (long)ReadInternal(ledger, "generation") == arrivalLedgerGeneration + 1 &&
                        (long)ReadInternal(workers, "world") == generation && (long)ReadInternal(workers, "session") == session &&
                        (int)ReadInternal(workers, "lastNativeTick") == arrivalRepairTick &&
                        vetoes.Count == arrivalVetoCount && relocationCalls == 1 && reissueCalls == 0,
                        "the authoritative waiting state, scheduler or native work changed across repair");
                    RequireRescueAdmission(feature, true);
                    int slot = (int)((IDictionary)ReadInternal(ledger, "slotByUnit"))[unitId];
                    int capacity = ((Array)ReadInternal(ledger, "entries")).Length;
                    bool carriedSweepReachesSlot = (slot + capacity - arrivalDirtyBudget.Cursor) % capacity < arrivalDirtyBudget.Remaining;
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={arrivalRepairTick} label=arrival-shield-repaired " +
                        $"unit={unitId}/{globalId} flags=5 newWorld=True ownedDuringRepair=0 digest={parkedDigest} " +
                        $"carriedSweepReachesSlot={carriedSweepReachesSlot} {arrivalSchedule}");
                    arrivalRebound = true;
                }
                catch (Exception error) { Volatile.Write(ref failure, "after arrival repair: " + error.Message); }
            }

            private string ArrivalSchedule(object ledger)
            {
                int slot = (int)((IDictionary)ReadInternal(ledger, "slotByUnit"))[unitId];
                object entry = ((Array)ReadInternal(ledger, "entries")).GetValue(slot);
                object workers = ReadInternal(feature, "workers");
                return $"slot={slot} serial={ReadInternal(entry, "Serial")} due={ReadInternal(entry, "Due")} " +
                    $"waiting={ReadInternal(entry, "Waiting")} parked={ReadInternal(entry, "Parked")} retries={ReadInternal(entry, "Retries")} " +
                    $"reserved={ReadInternal(ledger, "ReservedCount")} cursor={ReadInternal(ledger, "cursor")} " +
                    $"dirty={ReadInternal(ledger, "dirtyRemaining")} legacyCursor={ReadInternal(ledger, "legacyCursor")} " +
                    $"serialHead={ReadInternal(ledger, "serial")} clock={ReadInternal(workers, "clock")}";
            }

            private object ArrivalEntry(object ledger)
            {
                var slots = (IDictionary)ReadInternal(ledger, "slotByUnit");
                return slots.Contains(unitId) ? ((Array)ReadInternal(ledger, "entries")).GetValue((int)slots[unitId]) : null;
            }

            private static (int Cursor, int Remaining) ArrivalDirtyBudget(object ledger) =>
                ((int)ReadInternal(ledger, "cursor"), (int)ReadInternal(ledger, "dirtyRemaining"));

            private string ArrivalWindowState(object ledger)
            {
                object entry = ArrivalEntry(ledger);
                string receipt = entry == null ? "receipt=missing" :
                    $"waiting={ReadInternal(entry, "Waiting")} parked={ReadInternal(entry, "Parked")} " +
                    $"retries={ReadInternal(entry, "Retries")} due={ReadInternal(entry, "Due")}";
                return $"{receipt} dirty={ReadInternal(ledger, "dirtyRemaining")} reserved={ReadInternal(ledger, "ReservedCount")} " +
                    $"cursor={ReadInternal(ledger, "cursor")} clock={ReadInternal(ReadInternal(feature, "workers"), "clock")} vetoes={vetoes.Count}";
            }
        }

        private sealed class EmptyArrivalRepairProbe : IUnitMoveObserver
        {
            private const string Registration = "ai-wall-arrival-empty-repair";
            private UnitRelocationPolicyRegistration relocation;
            private object feature, workers, staleTicket, oldLedger;
            private MoatBrush brush;
            private long session, generationBefore, logStart;
            private int staleId, repairTick, wakeTick, wakeTile;
            private uint staleGlobal;
            private bool armed, frozen, rebound, done;
            private string failure;

            private object Ledger() => RepairMember(RepairMember(workers, "Supervisor"), "Ledger");
            private static int Count(object ledger) => (int)RepairMember(ledger, "Count");
            // Host OFF retains local legacy receipts without synchronizing or executing them.
            private void RequireInactiveLedger()
            {
                object ledger = Ledger();
                bool host = FrameworkPlugin.Missions.Current.IsHost == true;
                Runner.Require(ReferenceEquals(ledger, oldLedger) && Count(ledger) == (host ? 0 : 1) &&
                    (int)RepairMember(ledger, "ReservedCount") == 0 &&
                    ((IDictionary)RepairMember(ledger, "slotByUnit")).Contains(staleId) == !host,
                    "the inactive receipt changed or crossed peers");
            }
            private bool Active => Volatile.Read(ref armed) && Volatile.Read(ref failure) == null && !Volatile.Read(ref done);

            internal IEnumerable<Wait> Arm()
            {
                yield return new Until("the same isolated arena in a fresh lobby", () => MatchIsolatedWallLobby(out _, out _));
                staleTicket = ArrivalRepair.PreviousWaitingTicket;
                Runner.Require(ArrivalRepair.Result != null && staleTicket != null, "the preceding real waiting receipt is unavailable");
                staleId = (int)RepairMember(staleTicket, "UnitId");
                staleGlobal = (uint)RepairMember(staleTicket, "UnitGlobalId");
                feature = GameSteps.ResolveStatic("BugfixesAndQoL.TrappedUnitRescue.TrappedUnitRescueFeature::processOwner");
                workers = RepairMember(feature, "workers");
                brush = ResolveMoatBrush();
                Runner.Require(UnitMoveEvents.TryRegister(FrameworkPlugin.Guid, Registration, this,
                    out string reason, enabled: () => Active), reason);
                Runner.Require(UnitRelocationService.TryRegisterPolicy(FrameworkPlugin.Guid, Registration,
                    eChimps.CHIMP_TYPE_SPEARMAN, ObserveRelocation, out relocation, out reason), reason);
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, Registration, OnTick, out reason), reason);
                relocation.SetEnabled(true);
                Volatile.Write(ref armed, true);
            }

            internal IEnumerable<Wait> Expect()
            {
                try
                {
                    yield return new Until("the OFF repair and follow-up terrain change", () =>
                        Volatile.Read(ref done) || Volatile.Read(ref failure) != null);
                }
                finally
                {
                    Volatile.Write(ref armed, false);
                    relocation?.SetEnabled(false);
                }
                Runner.Require(Volatile.Read(ref done), Volatile.Read(ref failure) ?? "OFF repair did not finish");
            }

            IUnitMoveInvocation IUnitMoveObserver.TryBegin(UnitMoveContext context)
            {
                if (context.SessionId == session && context.UnitId == staleId && context.OriginOwnerGuid == ArrivalRescueGuid)
                    Volatile.Write(ref failure, "BugfixesAndQoL tried to issue a move for the stale receipt under Host OFF");
                return null;
            }

            private bool ObserveRelocation(UnitRelocationContext context)
            {
                if (Active && context.UnitId == staleId && context.OriginOwnerGuid == ArrivalRescueGuid)
                    Volatile.Write(ref failure, "BugfixesAndQoL tried to relocate the stale unit under Host OFF");
                return false;
            }

            private void OnTick(int tick)
            {
                if (!Active) return;
                try
                {
                    if (tick == OffRepairTriggerTick)
                    {
                        RequireRescueAdmission(feature, false);
                        var mission = FrameworkPlugin.Missions.Current;
                        session = mission?.SessionId ?? 0;
                        Runner.Require(session != 0 && session != ArrivalRepair.PreviousWaitingSession && Count(Ledger()) == 0,
                            "the new OFF mission must start with an empty ledger and distinct session");
                        logStart = AcceptLog.Position;
                        QueueArrivalRepair(session);
                    }
                    if (!rebound)
                    {
                        Runner.Require(tick < OffRepairDeadline, "the new OFF mission did not complete native repair");
                        return;
                    }
                    RequireInactiveLedger();
                    if (wakeTick == 0 && tick > repairTick)
                    {
                        wakeTile = ApplyArrivalWakeMoat(brush, Convert.ToInt32(RepairMember(staleTicket, "Owner")));
                        wakeTick = tick;
                    }
                    if (wakeTick != 0 && tick == wakeTick + OffWakeObservationTicks)
                    {
                        RequireRescueAdmission(feature, false);
                        Runner.Require(AcceptLog.Count(logStart, new Regex(
                            @"RESYNC_DATA_COMPLETED repair=[0-9]+ records=[1-9][0-9]* requestedRecords=0 transferredBytes=0$")) == 1 &&
                            AcceptLog.Count(logStart, ArrivalTransfer) == 0,
                            "OFF repair unexpectedly transferred private data");
                        if (FrameworkPlugin.Missions.Current.IsHost == false)
                            Runner.Require(AcceptLog.Count(logStart, ArrivalHealthRestored) == 1,
                                "OFF repair did not restore the altered client lord's health");
                        AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=arrival-shield-off-wake " +
                            $"staleUnit={staleId}/{staleGlobal} repairTick={repairTick} wakeTile={wakeTile} wakeTick={wakeTick} " +
                            "hostRescue=False activeReceipts=0 staleNativeMoves=0 staleRelocations=0");
                        Volatile.Write(ref done, true);
                    }
                }
                catch (Exception error) { Volatile.Write(ref failure, "OFF tick " + tick + ": " + error.Message); }
            }

            internal void BeforeRepair()
            {
                if (!Active) return;
                try
                {
                    Runner.Require(MultiplayerResyncEvents.IsInProgress && repairTick == 0 && session != 0 &&
                        SimulationTickEvents.TryGetCurrentTick(out repairTick) && repairTick > OffRepairTriggerTick &&
                        WorldMutationEvents.TryGetCurrentWorld(out long sid, out generationBefore) && sid == session,
                        "OFF repair did not occur in the fresh native mission");
                    RequireRescueAdmission(feature, false);
                    oldLedger = Ledger();
                    Runner.Require(Count(oldLedger) == 0, "the new OFF world contained an unexpected receipt");
                    if (FrameworkPlugin.Missions.Current.IsHost == false)
                    {
                        // Seed only the client's managed ledger at the repair fence. Never write a native
                        // unit flag or issue a route from a retired world.
                        object[] args = { staleTicket, null };
                        Runner.Require((bool)RepairMethod(oldLedger, "TryReserve").Invoke(oldLedger, args) &&
                            (bool)RepairMethod(oldLedger, "CommitPark").Invoke(oldLedger, new[] { args[1], (object)0L }) &&
                            Count(oldLedger) == 1 && ((IDictionary)RepairMember(oldLedger, "slotByUnit")).Contains(staleId),
                            "the test could not seed the retired managed receipt on the client");
                        AcceptLog.Info($"ARRIVAL_OFF_CLIENT_STALE_INSERTED tick={repairTick} unit={staleId}/{staleGlobal}");
                    }
                }
                catch (Exception error) { Volatile.Write(ref failure, "before OFF repair: " + error.Message); }
            }

            internal void FrozenRepair()
            {
                if (!Active) return;
                try
                {
                    Runner.Require(repairTick != 0, "OFF repair freeze did not follow the source observation");
                    RequireInactiveLedger();
                    var bytes = (byte[])RepairMethod(feature, "CaptureResyncState").Invoke(feature, null);
                    Runner.Require(MultiplayerResyncEvents.IsInProgress && bytes.Length == 0 &&
                        ((IDictionary)RepairMember(RepairMember(feature, "idleEscapes"), "receipts")).Count == 0,
                        "the OFF provider published rescue data");
                    int expected = Count(Ledger());
                    AcceptLog.Info($"ARRIVAL_OFF_FROZEN tick={repairTick} localReceipts={expected}");
                    frozen = true;
                }
                catch (Exception error) { Volatile.Write(ref failure, "frozen OFF repair: " + error.Message); }
            }

            internal void AfterRepair()
            {
                if (!Active) return;
                try
                {
                    Runner.Require(frozen && !rebound && !MultiplayerResyncEvents.IsInProgress &&
                        SimulationTickEvents.TryGetCurrentTick(out int tick) && tick == repairTick,
                        "OFF repair did not complete its native boundary");
                    Runner.Require(WorldMutationEvents.TryGetCurrentWorld(out long sid, out long generation) &&
                        sid == session && generation > generationBefore, "OFF repair did not publish its new local world");
                    RequireRescueAdmission(feature, false);
                    RequireInactiveLedger();
                    Runner.Require(!(bool)RepairMember(feature, "resyncHasState"),
                        "the OFF provider committed rescue data");
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={repairTick} label=arrival-shield-off-repaired " +
                        $"staleUnit={staleId}/{staleGlobal} hostRescue=False activeReceipts=0 reserved=0 newWorld=True");
                    rebound = true;
                }
                catch (Exception error) { Volatile.Write(ref failure, "after OFF repair: " + error.Message); }
            }
        }
    }
}
