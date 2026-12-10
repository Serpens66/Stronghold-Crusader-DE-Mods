using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace BugfixesAndQoL
{
    internal sealed unsafe partial class AiEngagePhaseSixFixRuntime
    {
        private readonly object gate = new object();
        private GroupState[] groups = new GroupState[PlayerLimit + 1];
        private readonly (AiEngageFailedTargetPacket Packet, int RetryAt)[] deferredReports =
            new (AiEngageFailedTargetPacket, int)[PlayerLimit + 1];
        private bool worldReady = true, requested = true, multiplayerWorld = true;
        private static bool agreement = true;
        private readonly int admissionHost = 1;
        private int discardThroughTick, generation, pendingPublications;
        private long session;
        private readonly object log = null;
        private readonly NativeBoundary native = new NativeBoundary();
        private sealed class NativeBoundary { internal Func<bool> Integrity => throw new NotSupportedException(); }
        private static bool SupportsMode(GameplayMode mode) => throw new NotSupportedException();

        // The native query boundary supplies the live group key and original target
        // independently. Matching, validation, expiry and ledger replacement use production code.
        private static GroupKey liveGroup;
        private static Target liveTarget, cachedTarget;
        private static bool hasLiveGroup = true, hasLiveTarget = true;

        private static bool TryReadGroup(int id, out GroupKey key, out Target cached)
        {
            key = liveGroup;
            cached = cachedTarget;
            return hasLiveGroup && id == key.Tribe;
        }

        private static bool IsLiveTarget(Target target, int victim) =>
            hasLiveTarget && victim == liveGroup.Victim && target.Equals(liveTarget);

        private static int Main(string[] fields)
        {
            int[] row = fields.Select(value => unchecked((int)uint.Parse(value))).ToArray();
            Require(row.Length == 8, "the archive supplies all eight fields");
            liveGroup = new GroupKey(row[0], row[1], unchecked((uint)row[2]), row[3], unchecked((uint)row[4]));
            liveTarget = new Target(row[5], unchecked((uint)row[6]));
            cachedTarget = liveTarget;
            int failure = row[7], cutoffTick = failure + 200;
            MissionEvents.Tick = cutoffTick;

            var host = new AiEngagePhaseSixFixRuntime();
            host.groups[row[0]] = new GroupState(liveGroup);
            host.groups[row[0]].Rejected.Add((liveTarget, failure));
            host.ResetForRepair();
            var client = new AiEngagePhaseSixFixRuntime();
            client.groups[row[0]] = new GroupState(liveGroup);
            client.groups[row[0]].Pending = new Receipt(liveTarget, 1, 100000001, failure, failure) { FailureTick = failure };
            client.pendingPublications = 1 << row[0];
            client.deferredReports[row[0]] = (new AiEngageFailedTargetPacket(), cutoffTick);
            client.repairedTargets = new RepairedTargetState(cutoffTick - 1, client.groups);
            client.ResetForRepair();
            Require(client.groups[row[0]].Pending == null && client.pendingPublications == 0 && client.generation == 1 &&
                client.deferredReports[row[0]].Packet == null && client.repairedTargets == null,
                "repair start clears transient publication state");

            byte[] hostBytes = host.CaptureRepairTargets();
            byte[] localBytes = client.CaptureRepairTargets();
            Require(hostBytes.Length == 36 && Read(hostBytes, 0) == cutoffTick &&
                row.Select((word, index) => Read(hostBytes, 4 + 4 * index) == word).All(equal => equal),
                "host repair start preserves the original row and capture prefixes the host cutoff");
            Require(localBytes.Length == 4 && !SHA256.HashData(hostBytes).SequenceEqual(SHA256.HashData(localBytes)),
                "a client with no row cannot reuse its local bytes in the fixture");
            host.requested = false;
            Require(host.CaptureRepairTargets().SequenceEqual(localBytes), "disabled feature emits only the shared cutoff");
            host.requested = true;
            agreement = false;
            Require(host.CaptureRepairTargets().Length == 0 && !host.CanUseTargets, "an unagreed world neither uses nor emits repair targets");
            agreement = true;
            APIShared.Multiplayer.MultiplayerResyncEvents.IsInProgress = true;
            Require(!host.CanUseTargets && host.CaptureRepairTargets().SequenceEqual(hostBytes),
                "repair suspends gameplay use while allowing the host snapshot");
            APIShared.Multiplayer.MultiplayerResyncEvents.IsInProgress = false;

            // This local copy models delivery after the SDK's independent digest gate.
            byte[] delivered = (byte[])hostBytes.Clone();
            client.groups[row[0]].Rejected.Add((new Target(row[5] + 1, unchecked((uint)(row[6] + 1))), failure - 1));
            byte[] oldActiveLedger = client.CaptureTargets();
            var prepared = client.PrepareRepairTargets(delivered);
            Require(client.CaptureTargets().SequenceEqual(oldActiveLedger), "prepare leaves the different active client ledger intact");
            client.CommitRepairTargets(prepared);
            Require(client.CaptureTargets().SequenceEqual(oldActiveLedger), "commit stages state until repair completion");
            client.ResetAfterRepair();
            Require(client.discardThroughTick == cutoffTick && client.CaptureRepairTargets().SequenceEqual(hostBytes),
                "completion publishes the exact original rejection and host cutoff");

            Require(HasRow(client, WithWord(hostBytes, 0, failure + 599)), "row remains valid at age 599");
            cachedTarget = new Target(row[5] + 1, unchecked((uint)(row[6] + 1)));
            Require(HasRow(client, hostBytes), "a changed native selection does not invalidate the original live target");
            cachedTarget = liveTarget;
            Require(!HasRow(client, WithWord(hostBytes, 0, failure + 600)), "row expires at age 600");
            Require(!HasRow(client, WithWord(hostBytes, 0, failure - 1)), "a future failure remains invalid");
            Require(!HasRow(client, WithWord(hostBytes, 12, row[2] + 1)), "changed group Global-ID is dropped");
            Require(!HasRow(client, WithWord(hostBytes, 20, row[4] + 1)), "changed siege attempt is dropped");
            Require(!HasRow(client, WithWord(hostBytes, 28, row[6] + 1)), "changed target Global-ID is dropped");
            hasLiveGroup = false;
            Require(!HasRow(client, hostBytes), "missing live siege group is dropped");
            hasLiveGroup = true;
            hasLiveTarget = false;
            Require(!HasRow(client, hostBytes), "missing live target is dropped");
            hasLiveTarget = true;
            ExpectMalformed(client, hostBytes[..^1], "truncated record");
            ExpectMalformed(client, WithWord(hostBytes, 4, 0), "invalid owner");
            ExpectMalformed(client, hostBytes.Concat(hostBytes.Skip(4)).ToArray(), "duplicate live row");

            int newerCutoff = cutoffTick + 50;
            MissionEvents.Tick = newerCutoff;
            host.requested = false;
            byte[] emptyHostSnapshot = host.CaptureRepairTargets();
            client.CommitRepairTargets(client.PrepareRepairTargets(emptyHostSnapshot));
            client.ResetAfterRepair();
            Require(client.CaptureTargets().Length == 0 && client.discardThroughTick == newerCutoff,
                "cutoff-only host snapshot clears the old rejection and advances the cutoff");
            Require(client.PrepareRepairTargets(Array.Empty<byte>()) == null,
                "an inactive empty envelope remains distinct from an active cutoff-only snapshot");

            MissionEvents.Tick = newerCutoff + 1;
            var report = new AiEngageFailedTargetPacket
            {
                Owner = row[0], Tribe = row[1], TribeGlobal = unchecked((uint)row[2]), Victim = row[3],
                SiegeAttempt = unchecked((uint)row[4]), Building = row[5], BuildingGlobal = unchecked((uint)row[6]),
                FailureTick = newerCutoff,
            };
            client.ReceiveFailure(new AuthenticatedChoreMessage<AiEngageFailedTargetPacket>(1, report));
            Require(client.CaptureTargets().Length == 0, "report at the host cutoff is discarded");
            report.FailureTick = newerCutoff + 2;
            client.ReceiveFailure(new AuthenticatedChoreMessage<AiEngageFailedTargetPacket>(1, report));
            Require(client.CaptureTargets().Length == 0, "a host report from a future tick is discarded");
            report.FailureTick = newerCutoff + 1;
            client.ReceiveFailure(new AuthenticatedChoreMessage<AiEngageFailedTargetPacket>(2, report));
            Require(client.CaptureTargets().Length == 0, "separate peer cannot publish the new rejection");
            APIShared.Multiplayer.MultiplayerResyncEvents.IsInProgress = true;
            client.ReceiveFailure(new AuthenticatedChoreMessage<AiEngageFailedTargetPacket>(1, report));
            Require(client.CaptureTargets().Length == 0, "valid host report cannot mutate the ledger during repair");
            APIShared.Multiplayer.MultiplayerResyncEvents.IsInProgress = false;
            client.ReceiveFailure(new AuthenticatedChoreMessage<AiEngageFailedTargetPacket>(1, report));
            Require(client.CaptureTargets().Length == 32, "matching newer host report can populate the active ledger");
            return 0;
        }

        private static bool HasRow(AiEngagePhaseSixFixRuntime receiver, byte[] bytes) =>
            receiver.PrepareRepairTargets(bytes).Groups[liveGroup.Owner]?.Rejected.Count == 1;

        private static int Read(byte[] data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));
        private static byte[] WithWord(byte[] data, int offset, int value)
        {
            var copy = (byte[])data.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(offset, 4), value);
            return copy;
        }

        private static void ExpectMalformed(AiEngagePhaseSixFixRuntime receiver, byte[] bytes, string description)
        {
            try { receiver.PrepareRepairTargets(bytes); }
            catch (InvalidDataException) { Console.WriteLine("PASS validation rejects " + description); return; }
            throw new InvalidOperationException("Unexpected acceptance: " + description);
        }

        private static void Require(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
            Console.WriteLine("PASS " + description);
        }
    }

    internal static class MissionEvents
    {
        internal static int Tick;
        internal static bool TryGetCurrentMapTick(out int tick) { tick = Tick; return true; }
    }
    internal readonly record struct MeleeAttackPointObservation(uint TribeGlobalId, int ChoreSender, int ChoreCommandId, int ChoreScheduledTick);
    internal sealed class AiEngageFailedTargetPacket
    {
        internal int Owner, Tribe, Victim, Building, FailureTick;
        internal uint TribeGlobal, SiegeAttempt, BuildingGlobal;
    }
    internal sealed record AuthenticatedChoreMessage<T>(int SenderPlayerId, T Packet);
    internal sealed record GameplaySessionStartedContext(bool IsLoadedSave);
    internal sealed record GameplayMode(bool IsRealMultiplayer);
    internal static class BugfixesAndQoLPlugin { internal const string PluginGuid = "BugfixesAndQoL_Serp"; }
}

namespace APIShared.Multiplayer
{
    internal static class MultiplayerResyncEvents { internal static bool IsInProgress; }
}

// Unused save-registration and engine boundaries throw if accidentally reached.
namespace APIShared.Savegames
{
    internal sealed class VersionedSaveDataRegistration
    {
        internal VersionedSaveDataRegistration(string owner, string record, int current, int reader, string[] entries,
            Func<VersionedSaveWriter, bool> save, Action<VersionedSaveLoad> load) => throw new NotSupportedException();
        internal bool SimulationRelevant, RequireAtomicWrite;
        internal Action<VersionedSaveLoad> Prepared;
    }
    internal enum VersionedSaveLoadStatus { Restored }
    internal sealed record VersionedSaveLoad(long MissionSessionId, VersionedSaveLoadStatus Status,
        System.Collections.Generic.Dictionary<string, byte[]> Entries);
    internal sealed class VersionedSaveWriter { internal void Write(string entry, byte[] bytes) => throw new NotSupportedException(); }
    internal static class VersionedSaveData
    {
        internal static bool TryRegister(VersionedSaveDataRegistration registration, out object handle, out string reason) => throw new NotSupportedException();
    }
    internal sealed record NativeWorldRestoreContext(NativeMission Mission);
    internal sealed record NativeMission(bool IsSave, long SessionId, BugfixesAndQoL.GameplayMode Mode);
    internal static class NativeWorldRestoreEvents
    {
        internal static bool TryRegister(string owner, string record, Func<NativeWorldRestoreContext, bool> restore, out string reason) =>
            throw new NotSupportedException();
    }
}
namespace SHCDESE.API
{
    internal sealed class GameTimeManagerAPI
    {
        internal static GameTimeManagerAPI Instance => throw new NotSupportedException();
        internal int GetElapsedMapTicks() => throw new NotSupportedException();
    }
}
namespace Shared
{
    internal static class DebugLogHelper
    {
        internal static void LogError(object log, string text) => throw new NotSupportedException(text);
    }
}
