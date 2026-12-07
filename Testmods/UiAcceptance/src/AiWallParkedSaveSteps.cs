using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using APIShared.Simulation;
using APIShared.Units;
using APIShared.WorldMutations;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private static IEnumerable<Wait> ExpectParkedSave()
        {
            yield return new Until("the committed waiting arrival shield to become saveable",
                () => ParkedWallRescue.ParkedSourceReady || ParkedWallRescue.Done);
            Runner.Require(ParkedWallRescue.ParkedSourceReady, ParkedWallRescue.Failure);
        }

        private sealed unsafe partial class AiWallRescueProbe
        {
            private const int FinishOffset = 380, RetryLimit = 6;
            private object moveBroker;
            private MethodInfo existingMove;
            private IDisposable parkedVeto;
            private MoatBrush wakeBrush;
            private bool allowRetry;
            private string parkedDigest;
            private long originalSession, loadedSession;
            private int loadAnchor, wakeTile, wakeTick;
            private readonly List<UnitMoveRunResult> vetoes = new List<UnitMoveRunResult>();
            internal bool ParkedSourceReady => Volatile.Read(ref parkedDigest) != null;

            private void ArmParkedSave()
            {
                var runtimeType = typeof(UnitMoveEvents).Assembly.GetType("APIShared.Units.UnitMoveRuntime", true);
                moveBroker = GameSteps.Read(runtimeType, null, "Broker", BindingFlags.Static);
                existingMove = moveBroker.GetType().GetMethod("Existing", PrivateInstance);
                Runner.Require(existingMove?.ReturnType.FullName == "APIShared.Units.UnitMoveBroker+ThreadState",
                    "the existing move observation scope is unavailable");
                wakeBrush = ResolveMoatBrush();
                parkedVeto = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(VetoOwnedRetry);
            }

            private static object ReadInternal(object owner, string member) =>
                GameSteps.Read(owner.GetType(), owner, member, BindingFlags.Instance);

            private object Ledger() => ReadInternal(ReadInternal(runtime, "Workers"), "Ledger");

            private void VetoOwnedRetry(UnitMoveHereEventArgs args)
            {
                if (!Volatile.Read(ref armed) || Done || allowRetry || !completedWall || args.Phase != EventHookPhase.Pre ||
                    args.UnitId != unitId || args.TileX != GoalX || args.TileY != GoalY || args.Unknown != 0) return;
                try
                {
                    var state = existingMove.Invoke(moveBroker, null);
                    var frame = state == null ? null : ReadInternal(state, "Frame");
                    if (frame == null || ReadInternal(frame, "Parent") != null) return;
                    var run = ReadInternal(frame, "Run");
                    if (run == null || !ReferenceEquals(run, ReadInternal(state, "Run")) || ReadInternal(run, "Parent") != null ||
                        (string)ReadInternal(run, "Owner") != BugfixesGuid || (int)ReadInternal(run, "Unit") != unitId ||
                        (int)ReadInternal(run, "X") != GoalX || (int)ReadInternal(run, "Y") != GoalY ||
                        (int)ReadInternal(run, "Extra") != 0 || (int)ReadInternal(run, "Wrappers") != 1 ||
                        (int)ReadInternal(run, "Originals") != 0) return;
                    var world = ReadInternal(frame, "World");
                    Runner.Require(WorldMutationEvents.TryGetCurrentWorld(out long sid, out long generation) &&
                        sid == session && (long)ReadInternal(world, "Session") == sid && (long)ReadInternal(world, "Generation") == generation,
                        "the bound rescue retry did not belong to the current native world");
                    Runner.Require(ReadActor()->r_PathPlanStateBitFlags == 5 && vetoes.Count < 32,
                        "the owned retry lacked a coherent arrival shield or exceeded its test budget");
                    vetoes.Add((UnitMoveRunResult)ReadInternal(run, "Result"));
                    args.SkipOriginalFunction = true;
                }
                catch (Exception error) { Volatile.Write(ref failure, error.Message); }
            }

            private void ObserveParkedSource(int tick)
            {
                if (tick <= WallTick || ParkedSourceReady) return;
                object ledger = Ledger();
                if (TryReadWaiting(ledger))
                {
                    Runner.Require(vetoes.Count > 1, "the native arrival shield never retried the preserved command");
                    foreach (var receipt in vetoes)
                        Runner.Require(receipt.Status == UnitMoveRunStatus.NoOriginal && receipt.WrapperReturned &&
                            !receipt.NativeInvoked && !receipt.NativeReturned, "the test veto did not preserve the unexecuted native move");
                    originalSession = session;
                    string digest = Digest(ledger);
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=arrival-shield-before-save " +
                        $"unit={unitId}/{globalId} bank=({movedX},{movedY}) goal=({GoalX},{GoalY}) flags=5 retries={RetryLimit} waiting=True vetoes={vetoes.Count} digest={digest}");
                    Volatile.Write(ref parkedDigest, digest);
                }
                else Runner.Require(tick < 1800, "the rescued soldier did not enter a committed waiting state");
            }

            private bool TryReadWaiting(object ledger)
            {
                var slots = (IDictionary)ReadInternal(ledger, "slotByUnit");
                if (!slots.Contains(unitId)) return false;
                var entry = ((Array)ReadInternal(ledger, "entries")).GetValue((int)slots[unitId]);
                if (!(bool)ReadInternal(entry, "Parked") || !(bool)ReadInternal(entry, "Waiting") ||
                    (int)ReadInternal(entry, "Retries") != RetryLimit) return false;
                var ticket = ReadInternal(entry, "Ticket");
                var actor = ReadActor();
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require((int)ReadInternal(ledger, "Count") == 1 && (int)ReadInternal(ledger, "ReservedCount") == 0 &&
                    (uint)ReadInternal(ticket, "UnitGlobalId") == globalId &&
                    Convert.ToInt32(ReadInternal(ticket, "Owner")) == Owner &&
                    (uint)ReadInternal(ticket, "TribeGlobalId") == tribeGlobal &&
                    Convert.ToInt32(ReadInternal(ticket, "RequestedX")) == GoalX &&
                    Convert.ToInt32(ReadInternal(ticket, "RequestedY")) == GoalY &&
                    actor->r_TargetTilePositionX2 == GoalX && actor->r_TargetTilePositionY2 == GoalY &&
                    actor->r_PathPlanStateBitFlags == 5 && actor->r_MovementSubstep == 8 &&
                    actor->r_CurrentTilePositionX == movedX && actor->r_CurrentTilePositionY == movedY &&
                    tiles.GetTileUnitId(tiles.GetTileId(movedX, movedY)) == unitId && actor->r_InterestingTodo4MaybeRandomPathing == 0 &&
                    tiles.GetTileUnitId(Tile) == 0 && relocationCalls == 1 && reissueCalls == 0,
                    "the original command receipt, waiting state or arrival-shield occupancy changed");
                return true;
            }

            private static string Digest(object ledger)
            {
                var serialize = ledger.GetType().GetMethod("TrySerialize", PrivateInstance);
                object[] args = { null };
                Runner.Require(serialize != null && (bool)serialize.Invoke(ledger, args) && args[0] is byte[],
                    "the committed protected order could not be serialized");
                using var sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash((byte[])args[0])).Replace("-", "");
            }

            private bool ObserveParkedReload(int tick)
            {
                var mission = UiAcceptancePlugin.Missions.Current;
                if (mission?.IsSave != true) return false;
                Runner.Require(ParkedSourceReady && mission.Mode.IsRealMultiplayer && mission.SessionId != originalSession &&
                    string.Equals(Path.GetFileNameWithoutExtension(mission.FilePath), "SerpAcceptance-" + AcceptLog.RunId, StringComparison.OrdinalIgnoreCase),
                    "the parked order needs this run's real multiplayer save in a new session");
                if (Interlocked.Read(ref UiAcceptancePlugin.AnchorSession) != mission.SessionId) return true;
                int anchor = Volatile.Read(ref UiAcceptancePlugin.AnchorTick);
                if (!SimulationClock.TryGetElapsedTicks(anchor, tick, out int elapsed)) return true;
                if (loadedSession == 0)
                {
                    Runner.Require(WorldMutationEvents.TryGetCurrentWorld(out long sid, out _) && sid == mission.SessionId,
                        "the loaded native world did not publish its local binding");
                    session = loadedSession = sid;
                    loadAnchor = anchor;
                    VerifyRestoredWaiting();
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=arrival-shield-after-load " +
                        $"archiveTick={anchor} unit={unitId}/{globalId} flags=5 retries={RetryLimit} waiting=True digest={parkedDigest}");
                    // Continuing AI construction can also wake a waiting order.
                    // Change and verify the chosen tile at the same tick as the restored state.
                    ChangeTerrainAndRelease(tick);
                }
                if (elapsed == FinishOffset)
                {
                    var slots = (IDictionary)ReadInternal(Ledger(), "slotByUnit");
                    Runner.Require(allowRetry && reissueTick > wakeTick && !slots.Contains(unitId),
                        "the controlled terrain change did not release the original shield");
                    CheckMovingResult(tick);
                    AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=arrival-shield-wake-result " +
                        $"archiveTick={loadAnchor} unit={unitId}/{globalId} goal=({GoalX},{GoalY}) wakeTile={wakeTile} " +
                        $"wakeTick={wakeTick} reissueTick={reissueTick} relocations={relocationCalls} orderReleased=True");
                }
                return true;
            }

            private void VerifyRestoredWaiting()
            {
                object ledger = Ledger();
                Runner.Require(TryReadWaiting(ledger) && Digest(ledger) == parkedDigest,
                    "the restored waiting receipt differs from the original saved arrival shield");
            }

            private void ChangeTerrainAndRelease(int tick)
            {
                object ledger = Ledger();
                Runner.Require((int)ReadInternal(ledger, "dirtyRemaining") == 0,
                    "another mutation had already queued an arrival-shield wake");
                var tiles = GameTileManagerAPI.Instance;
                int x = X + 6, y = Y - 3;
                wakeTile = tiles.GetTileId(x, y);
                Runner.Require(tiles.IsTileWalkableAndUnoccupied(wakeTile) && tiles.GetTileBuildingId(wakeTile) == 0 &&
                    tiles.GetTileVegetationId(wakeTile) == 0 && tiles.GetTileHeight(wakeTile) < 13 &&
                    tiles.GetTilePropertyFlag(wakeTile) == TilePropertyFlag.IsLand, "the local wake terrain control is unavailable");
                CompleteMoat(wakeBrush, Owner, wakeTile, y);
                Runner.Require(tiles.HasTilePropertyFlag(wakeTile, TilePropertyFlag.IsMoat) && tiles.GetTileHeight(wakeTile) == 0,
                    "the native geometry change did not occur");
                Runner.Require((int)ReadInternal(ledger, "dirtyRemaining") > 0,
                    "the native geometry change did not notify the arrival shield");
                wakeTick = tick;
                allowRetry = true;
            }
        }
    }
}
