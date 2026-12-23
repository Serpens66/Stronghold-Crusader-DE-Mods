using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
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
        private static readonly PendingRescueSaveProbe PendingRescueRepair = new PendingRescueSaveProbe(repairMode: true);

        private static void RegisterPendingRescueRepairChecks()
        {
            Runner.Register("PendingRescue.ArmResync", _ => GameSteps.Do(PendingRescueRepair.Arm));
            Runner.Register("PendingRescue.ExpectRepaired", _ => WaitForPendingRescue(PendingRescueRepair,
                "the pending bridge actors to resume real movement after the common repair", PendingRescueRepair.Finished));
        }

        private sealed unsafe partial class PendingRescueSaveProbe
        {
            private object repairFeature;
            private MethodInfo captureFrozen, decodeFrozen;
            private UnitRelocationPolicyRegistration observeRepairRelocation;
            private Dictionary<int, byte[]> preRepairRows;
            private string frozenDigest, escapeDigest;
            private int repairTick;
            private long repairedWorld, attemptsBeforeRepair, rescuesBeforeRepair;
            private bool repairBoundaryOpen;

            private void ArmRepair()
            {
                Runner.Require(string.IsNullOrEmpty(repairRegistrationFailure) && MultiplayerResyncEvents.IsAvailable,
                    "the common native repair observers were not published: " + repairRegistrationFailure);
                repairFeature = GameSteps.ResolveStatic(RescueNamespace + "TrappedUnitRescueFeature::processOwner");
                captureFrozen = repairFeature.GetType().GetMethod("CaptureResyncState", BindingFlags.Instance | Internal);
                decodeFrozen = repairFeature.GetType().Assembly.GetType(RescueNamespace + "RescueResyncCodec", true)
                    .GetMethod("TryDecode", BindingFlags.Static | Internal);
                Runner.Require(captureFrozen?.ReturnType == typeof(byte[]) && decodeFrozen?.ReturnType == typeof(bool),
                    "the read-only frozen rescue record is unavailable");
                Runner.Require(UnitRelocationService.TryRegisterPolicy(FrameworkPlugin.Guid, Registration, eChimps.CHIMP_TYPE_SPEARMAN,
                    ObserveRepairRelocation, out observeRepairRelocation, out string reason), reason);
                observeRepairRelocation.SetEnabled(true);
            }

            private static bool AwayFromRepairMoat(int x, int y, int radius) =>
                Math.Max(Math.Abs(x - IsolatedWallX), Math.Abs(y - (IsolatedWallY - 1))) > radius + 8;

            private bool ObserveRepairRelocation(UnitRelocationContext context)
            {
                if (context.OriginOwnerGuid == RescueOwner && actors.TryGetValue(context.UnitId, out var actor) && actor.Global == context.GlobalId)
                    TrackRepairScopeAction(context.UnitId, "relocation");
                return false;
            }

            private bool TrackRepairScopeAction(int id, string action)
            {
                if ((!repairBoundaryOpen && !MultiplayerResyncEvents.IsInProgress) || !actors.ContainsKey(id)) return false;
                Volatile.Write(ref fault, $"BugfixesAndQoL attempted {action} for pending unit {id} inside the common repair");
                return true;
            }

            internal void BeforeRepair()
            {
                if (!Volatile.Read(ref armed) || Volatile.Read(ref fault) != null) return;
                try
                {
                    Runner.Require(repairTick == 0 && Volatile.Read(ref sourceCaptured) && MultiplayerResyncEvents.IsInProgress &&
                        SimulationTickEvents.TryGetCurrentTick(out repairTick) && repairTick > BridgeTick &&
                        WorldMutationEvents.TryGetCurrentWorld(out long sid, out long world) && sid == sourceSession && world == sourceWorld,
                        "the native repair missed the real open bridge queue or its source world");
                    repairBoundaryOpen = true;
                    attemptsBeforeRepair = (long)Member(observer, "AttemptCount");
                    rescuesBeforeRepair = (long)Member(observer, "RescueCount");
                    var rows = ReadPending();
                    preRepairRows = CheckRows(rows, requireAll: false);
                    var entries = rows.Cast<object>().ToArray();
                    Runner.Require(entries.All(row => (int)Member(row, "Age") == repairTick - BridgeTick),
                        "the open repair rows did not originate from the actual bridge tick");
                    int attempts = entries.Sum(row => (int)Member(row, "Attempts"));
                    int waiting = entries.Count(row => (bool)Member(row, "AwaitingResources"));
                    int latestRetry = entries.Max(row => (int)Member(row, "RetryIn"));
                    escapeDigest = moatRescue?.EscapeProofForRepair(repairTick);
                    Runner.Require(!string.IsNullOrEmpty(escapeDigest), "the same native repair had no active verified moat escape");
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={sourceSession} tick={repairTick} label=pending-rescue-before-repair " +
                        $"sourceTick={BridgeTick} bridge={bridgeId} pending={preRepairRows.Count} attempts={attempts} waiting={waiting} nextRetryMax={latestRetry} escape={escapeDigest}");
                }
                catch (Exception error) { Volatile.Write(ref fault, "before repair: " + error); }
            }

            internal void ObserveFrozenRepair()
            {
                if (!Volatile.Read(ref armed) || Volatile.Read(ref fault) != null) return;
                try
                {
                    Runner.Require(repairBoundaryOpen && preRepairRows != null && MultiplayerResyncEvents.IsInProgress,
                        "the production freeze did not follow the saved queue observation");
                    var bytes = (byte[])captureFrozen.Invoke(repairFeature, null);
                    object[] args = { bytes, null };
                    Runner.Require(bytes.Length > 0 && (bool)decodeFrozen.Invoke(null, args) && args[1] != null,
                        "BugfixesAndQoL did not freeze a decodable complete repair record");
                    object decoded = args[1];
                    var frozenRows = CheckRows((Array)Member(decoded, "Pending"), requireAll: false);
                    Runner.Require(SameRepairRows(frozenRows) && Digest((byte[])Member(decoded, "Idle")) == escapeDigest,
                        "the real frozen repair record changed the pending proof or omitted the same running escape");
                    frozenDigest = Digest(bytes);
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={sourceSession} tick={repairTick} label=pending-rescue-frozen-repair " +
                        $"pending={frozenRows.Count} escape={escapeDigest} bytes={bytes.Length} digest={frozenDigest}");
                }
                catch (Exception error) { Volatile.Write(ref fault, "frozen repair: " + error); }
            }

            internal void AfterRepair()
            {
                if (!Volatile.Read(ref armed) || Volatile.Read(ref fault) != null) return;
                try
                {
                    Runner.Require(repairBoundaryOpen && frozenDigest != null && !MultiplayerResyncEvents.IsInProgress &&
                        SimulationTickEvents.TryGetCurrentTick(out int tick) && tick == repairTick &&
                        WorldMutationEvents.TryGetCurrentWorld(out long sid, out repairedWorld) && sid == sourceSession && repairedWorld > sourceWorld,
                        "the common repair did not publish a new local generation in the original repair tick");
                    var restored = CheckRows(ReadPending(), requireAll: false);
                    Runner.Require(SameRepairRows(restored) && (long)Member(observer, "AttemptCount") == attemptsBeforeRepair &&
                        (long)Member(observer, "RescueCount") == rescuesBeforeRepair,
                        "the restored causal proof or retry budgets changed, or a rescue ran inside repair");
                    var tiles = GameTileManagerAPI.Instance;
                    int onBridge = 0;
                    foreach (int id in restored.Keys)
                    {
                        var actor = actors[id];
                        var unit = ReadActor(actor);
                        Runner.Require(unit->r_TargetTilePositionX2 == actor.GoalX && unit->r_TargetTilePositionY2 == actor.GoalY &&
                            tiles.GetTileBuildingId(actor.Source) == bridgeId && actor.ReloadMoves == 0,
                            $"unit {id} lost its original bridge or order during repair");
                        actor.RepairedMoveOrigin = (int)unit->r_CurrentPositionTileId;
                        actor.AwaitedRepairMove = actor.RepairedMoveOrigin == actor.Source;
                        if (actor.AwaitedRepairMove) onBridge++;
                    }
                    Runner.Require(onBridge > 0, "native repair left no trapped candidate to exercise owned continuation");
                    savedRows = restored;
                    loadedSession = sourceSession;
                    repairBoundaryOpen = false;
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={sourceSession} tick={repairTick} label=pending-rescue-after-repair " +
                        $"pending={restored.Count} onBridge={onBridge} retryBudgetsEqual=True ownedDuringRepair=0 rebound=True digest={frozenDigest}");
                }
                catch (Exception error) { Volatile.Write(ref fault, "after repair: " + error); }
            }

            private bool SameRepairRows(Dictionary<int, byte[]> current) => preRepairRows.Count == current.Count &&
                preRepairRows.All(item => current.TryGetValue(item.Key, out byte[] bytes) && bytes.SequenceEqual(item.Value));

            private void RepairTick(int tick)
            {
                if (!Volatile.Read(ref armed) || Volatile.Read(ref fault) != null || Volatile.Read(ref passed)) return;
                try
                {
                    if (savedRows == null)
                    {
                        Runner.Require(tick < BridgeTick + 80, "no native repair restored the open bridge queue");
                        return;
                    }
                    if (tick - repairTick < 32 || (tick - repairTick) % 16 != 0) return;
                    var tiles = GameTileManagerAPI.Instance;
                    var positions = new StringBuilder();
                    int progressed = 0, moves = 0, reachedGoalArea = 0;
                    foreach (int id in savedRows.Keys.OrderBy(id => id))
                    {
                        var actor = actors[id];
                        var unit = ReadActor(actor);
                        int current = (int)unit->r_CurrentPositionTileId;
                        moves += actor.ReloadMoves;
                        if ((actor.AwaitedRepairMove && actor.ReloadMoves != 1) || current == actor.Source ||
                            current == actor.RepairedMoveOrigin || tiles.GetTileBuildingId(current) == bridgeId ||
                            CountOccupants(tiles.GetTileUnitId(current), id) != 1 || CountOccupants(tiles.GetTileUnitId(actor.Source), id) != 0)
                            continue;
                        progressed++;
                        positions.Append(id).Append('/').Append(actor.Global).Append(':').Append(current).Append(';');
                        if (Math.Abs(unit->r_CurrentTilePositionX - actor.GoalX) <= 1 && Math.Abs(unit->r_CurrentTilePositionY - actor.GoalY) <= 1)
                            reachedGoalArea++;
                    }
                    int pending = ReadPending().Length;
                    if (progressed < savedRows.Count || pending != 0)
                    {
                        if ((tick - repairTick) % 400 == 0)
                            AcceptLog.Info($"PENDING_RESCUE_REPAIR_PROGRESS tick={tick} moved={progressed}/{savedRows.Count} owned={moves} pending={pending}");
                        Runner.Require(tick < repairTick + SettleBudget,
                            $"the original repaired orders did not physically continue: moved={progressed}/{savedRows.Count} owned={moves} pending={pending}");
                        return;
                    }
                    Runner.Require(moves > 0, "the repaired queue did not exercise an owned native continuation");
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={sourceSession} tick={repairTick} label=pending-rescue-repair-progress " +
                        $"moveTick={tick} progressed={progressed} ownedMoves={moves} reachedGoalArea={reachedGoalArea} pending=0 positions={Digest(Encoding.UTF8.GetBytes(positions.ToString()))}");
                    observeRepairRelocation.SetEnabled(false);
                    Volatile.Write(ref passed, true);
                }
                catch (Exception error) { Volatile.Write(ref fault, $"repaired tick {tick}: {error}"); }
            }

            private static string Digest(byte[] bytes)
            {
                using var sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
            }
        }
    }
}
