using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using APIShared;
using APIShared.Multiplayer;
using BepInEx.Bootstrap;
using SHCDESE.Interop;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        internal sealed partial class PairedMovement
        {
            // The paired arrival-shield probe measured a native checksum every 200 map ticks;
            // MakeDesync applies on the next tick after the explicit client-only request.
            private const int ChecksumPeriod = 200, QueueLead = 8, RepairGrace = 140;
            private const int OneLadderOneClimberBytes = 69;
            private bool repairRoundTrip;
            private int repairChecksum, repairQueuedTick, repairStartedTick, repairCompletedTick, repairGroupOrders;
            private string repairFailure;
            private object repairRuntime, repairOriginalSession;
            private FieldInfo repairSessionField;
            private Func<byte[]> captureRepair;
            private Func<string, int, bool> queueRepair;
            private byte[] beforeRepairPayload;
            private Observation beforeRepairActor;
            private string repairDigest;

            private void ArmRepair()
            {
                var producer = Chainloader.PluginInfos["Pathfinding_Serp"].Instance.GetType().Assembly;
                var candidateType = producer.GetType("Pathfinding.UnitCommands.SlotlessLadderCandidate", throwOnError: true);
                repairRuntime = candidateType.GetProperty("Runtime", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
                var runtimeType = repairRuntime?.GetType();
                var capture = runtimeType?.GetMethod("CaptureRepair", BindingFlags.Instance | BindingFlags.NonPublic,
                    null, Type.EmptyTypes, null);
                repairSessionField = runtimeType?.GetField("current", BindingFlags.Instance | BindingFlags.NonPublic);
                Require(capture?.ReturnType == typeof(byte[]) && repairSessionField != null && !repairSessionField.FieldType.IsValueType,
                    "the candidate's read-only repair capture or session identity is unavailable");
                captureRepair = (Func<byte[]>)capture.CreateDelegate(typeof(Func<byte[]>), repairRuntime);

                var trigger = Chainloader.PluginInfos["MakeDesync_Serp"].Instance.GetType().GetMethod("TryQueueAcceptance",
                    BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(string), typeof(int) }, null);
                Require(trigger?.ReturnType == typeof(bool), "MakeDesync's existing repair trigger is unavailable");
                queueRepair = (Func<string, int, bool>)trigger.CreateDelegate(typeof(Func<string, int, bool>));
                Require(MultiplayerResyncData.IsAvailable, "the admitted resync data service is unavailable");
                Require(MultiplayerResyncEvents.TryRegister(Plugin.Guid, "paired-ladder-repair",
                    () => ObserveRepairBoundary(starting: true), () => ObserveRepairBoundary(starting: false),
                    out string reason, order: 200), reason);
                repairRoundTrip = true;
            }

            private bool CanObserveRepairTick()
            {
                Require(repairFailure == null, repairFailure);
                return !MultiplayerResyncEvents.IsInProgress;
            }

            private void ObserveRepairProgress(int tick)
            {
                Require(repairGroupOrders <= 1, "the original actor accepted another group move during its repair scenario");
                if (entryTick == 0)
                    return;
                if (repairChecksum == 0)
                {
                    repairChecksum = (tick / ChecksumPeriod + 1) * ChecksumPeriod;
                    if (repairChecksum - tick < QueueLead)
                        repairChecksum += ChecksumPeriod;
                }
                if (tick == repairChecksum - QueueLead)
                {
                    Require(!arrived && Read(fixture.spearman).Climbing && HasPrivateClimbBinding(fixture.spearman),
                        "the exact active climb ended before the planned one-repair window");
                    if (!host)
                        Require(queueRepair("units", -1), "MakeDesync declined the client-only units repair");
                    repairQueuedTick = tick;
                    fixture.note($"SLOTLESS_PAIRED_REPAIR_WINDOW host={host} actor={fixture.spearman} " +
                        $"ladder={fixture.ladder} tick={tick} checksum={repairChecksum}");
                }
                Require(repairCompletedTick != 0 || !arrived && tick < repairChecksum + RepairGrace,
                    $"the climb was not repaired before arrival or before the deadline: tick={tick} " +
                    $"checksum={repairChecksum} began={repairStartedTick} completed={repairCompletedTick}");
                if (!arrived)
                    return;
                Require(repairGroupOrders == 1 && repairQueuedTick > 0 && repairCompletedTick >= repairStartedTick &&
                    arrivalTick > repairCompletedTick && SameLiveActor(fixture.ladder),
                    "the original private ladder order did not continue after an observed native repair");
                fixture.note($"SLOTLESS_PAIRED_REPAIR_PASS host={host} actor={fixture.spearman} ladder={fixture.ladder} " +
                    $"orderTick={orderTick} entryTick={entryTick} repairStart={repairStartedTick} repairEnd={repairCompletedTick} " +
                    $"arrivalTick={arrivalTick} target={fixture.Destination} privateSerial={privateSerial} " +
                    $"sha256={repairDigest} reapplied=True newOrders=0 portals=0");
                orderObserver?.Dispose();
                Volatile.Write(ref passed, true);
            }

            private void ObserveRepairBoundary(bool starting)
            {
                if (!repairRoundTrip || failed || repairFailure != null || missions.Current?.SessionId != session)
                    return;
                try
                {
                    int tick = SHCDESE.API.GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                    Require(repairQueuedTick != 0 && !arrived && repairGroupOrders == 1 &&
                        tick >= repairChecksum && tick < repairChecksum + RepairGrace,
                        "the native repair is outside the one scheduled active-climb window");
                    var state = Read(fixture.spearman);
                    byte[] payload = CaptureExpectedRepair(state);
                    object ownerSession = repairSessionField.GetValue(repairRuntime);
                    Require(ownerSession != null, "the native repair has no private ladder session");
                    string digest = RepairDigest(payload);
                    if (starting)
                    {
                        Require(repairStartedTick == 0, "observed a second native repair start");
                        repairStartedTick = tick;
                        beforeRepairActor = state;
                        beforeRepairPayload = payload;
                        repairOriginalSession = ownerSession;
                    }
                    else
                    {
                        Require(repairStartedTick != 0 && repairCompletedTick == 0 &&
                            beforeRepairPayload.SequenceEqual(payload) && state.Progress >= beforeRepairActor.Progress &&
                            !ReferenceEquals(repairOriginalSession, ownerSession),
                            "the original private climb record was not reapplied during native repair completion");
                        repairDigest = digest;
                        repairCompletedTick = tick;
                        repairOriginalSession = null;
                    }
                    string boundary = starting ? "START" : "COMPLETE";
                    fixture.note($"SLOTLESS_PAIRED_REPAIR_{boundary} host={host} tick={tick} actor={fixture.spearman} " +
                        $"ladder={fixture.ladder} bytes={payload.Length} sha256={digest} portals=0 {state}");
                }
                catch (Exception error)
                {
                    repairFailure = error.Message;
                    fixture.note($"SLOTLESS_PAIRED_REPAIR_FAILED host={host} starting={starting} {error.Message}");
                }
            }

            private unsafe byte[] CaptureExpectedRepair(Observation state)
            {
                Require(state.Live && state.Climbing && state.Progress > 0 && state.Tile == fixture.installedFoot &&
                    ReadPortals().Length == 0,
                    $"the exact actor or installed ladder is absent at the native repair boundary: {state}");
                Require(UnitAccess.TryGetById(fixture.spearman.Id, out GameUnit* actor, out _) &&
                    actor->r_GlobalId == fixture.spearman.GlobalId && actor->r_SelectedConnectionRecordId == 0 &&
                    actor->r_SelectedConnectionRecordGlobalId == privateSerial &&
                    (actor->r_TargetTilePositionX2, actor->r_TargetTilePositionY2) == (fixture.wallX, fixture.wallY + 3),
                    "repair changed the private climb binding or the original target");
                byte[] payload = captureRepair();
                Require(payload.Length == OneLadderOneClimberBytes,
                    $"expected one exact private ladder and one climber in the repair payload, got {payload.Length} bytes");
                Require(SlotlessLadderGeometry.TryReadInstalled(fixture.ladder.Id, fixture.ladder.GlobalId, out var installed),
                    "cannot resolve the original installed ladder's geometry");
                var entry = Tiles.GetTileVectorFromId(installed.Foot);
                using var reader = new BinaryReader(new MemoryStream(payload, writable: false));
                Require(reader.ReadUInt32() >= privateSerial && reader.ReadInt32() == 1 && reader.ReadInt32() == 1 &&
                    MatchRepairLadder(reader) && reader.ReadInt32() == fixture.spearman.Id &&
                    reader.ReadUInt32() == fixture.spearman.GlobalId && MatchRepairLadder(reader) &&
                    reader.ReadInt32() == installed.Foot && reader.ReadInt32() == installed.Crest &&
                    reader.ReadInt32() == entry.X && reader.ReadInt32() == entry.Y &&
                    reader.ReadInt32() == fixture.wallX && reader.ReadInt32() == fixture.wallY + 3 && reader.ReadByte() == 1,
                    "the candidate's version-one repair bytes do not represent the installed ladder and exact continuing climb");
                return payload;
            }

            private bool MatchRepairLadder(BinaryReader reader) => reader.ReadInt32() == fixture.ladder.Id &&
                reader.ReadUInt32() == fixture.ladder.GlobalId && reader.ReadUInt32() == privateSerial;

            private static string RepairDigest(byte[] bytes)
            {
                using var sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
            }
        }
    }
}
