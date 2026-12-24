using MessagePack;
using MessagePack.Formatters;
using System;
using System.Collections.Generic;

namespace Pathfinding
{
    // Map-scoped fix state that the native save does not contain. Every record is a fixed-order
    // array with a leading version; readers reject unknown versions and invalid content as a
    // whole, so a damaged or newer record restores nothing instead of a partial state.
    public static class FeatureSaveLimits
    {
        public const int MaximumPlayerId = 8;
        public const int MaximumEntries = 10000;
        // Matches SynchronizedMovementCadencePatch.MaximumTrackedTribeId, the size of the
        // native cadence table that a restored synchronization must fit into.
        public const int MaximumTribeId = 4500;
    }

    [MessagePackObject]
    [MessagePackFormatter(typeof(AssassinClimbSaveStateFormatter))]
    public sealed class AssassinClimbSaveState
    {
        public const int CurrentVersion = 1;

        [Key(0)] public int Version = CurrentVersion;
        // Only players deviating from the default "climbing allowed" are stored.
        [Key(1)] public int[] ForbiddenPlayerIds = Array.Empty<int>();
    }

    [MessagePackObject]
    [MessagePackFormatter(typeof(TroopMovementSyncSaveStateFormatter))]
    public sealed class TroopMovementSyncSaveState
    {
        public const int CurrentVersion = 5;

        [Key(0)] public int Version = CurrentVersion;
        [Key(1)] public TroopMovementSyncSaveEntry[] Entries = Array.Empty<TroopMovementSyncSaveEntry>();
    }

    public struct TroopMovementSyncSaveEntry
    {
        public int TribeId;
        public uint TribeGlobalId;
        public bool Running;
        public bool NativeCadence;
        public TroopMarchPaceMember[] Members;
        public ushort RunningSpeedBonus;
        public ushort PreviousMovementSpeed;
        public ushort AppliedMovementSpeed;
    }

    public readonly struct TroopMarchPaceMember
    {
        public readonly ushort UnitId, Delay, Bonus;
        // Local to the tribe. Zero denotes a legacy receipt without order identity.
        public readonly ushort OrderGroup;
        public readonly uint GlobalId;
        public readonly byte Cadence;

        public TroopMarchPaceMember(ushort unitId, uint globalId, ushort delay, byte cadence, ushort bonus, ushort orderGroup = 0)
        {
            OrderGroup = orderGroup;
            UnitId = unitId;
            GlobalId = globalId;
            Delay = delay;
            Cadence = cadence;
            Bonus = bonus;
        }

        internal bool IsValid => UnitId > 0 && UnitId <= FeatureSaveLimits.MaximumEntries &&
            GlobalId != 0 && Cadence <= 2 && (Cadence == 1 || Bonus == 0);
    }

    internal static class FeatureSaveCodec
    {
        internal static void RequireHeader(ref MessagePackReader reader, int fieldCount, int currentVersion, string label)
        {
            int count = reader.ReadArrayHeader();
            if (count != fieldCount)
                throw new MessagePackSerializationException($"{label} has {count} fields; expected {fieldCount}.");
            int version = reader.ReadInt32();
            if (version != currentVersion)
                throw new MessagePackSerializationException($"{label} version {version} is not supported.");
        }

        internal static int ReadLength(ref MessagePackReader reader, int maximum, string label)
        {
            int length = reader.ReadArrayHeader();
            if (length < 0 || length > maximum)
                throw new MessagePackSerializationException($"{label} length {length} exceeds {maximum}.");
            return length;
        }

        internal static void Require(bool valid, string message)
        {
            if (!valid)
                throw new MessagePackSerializationException(message);
        }
    }

    public sealed class AssassinClimbSaveStateFormatter : IMessagePackFormatter<AssassinClimbSaveState>
    {
        private const int FieldCount = 2;

        public void Serialize(ref MessagePackWriter writer, AssassinClimbSaveState value, MessagePackSerializerOptions options)
        {
            Validate(value);
            writer.WriteArrayHeader(FieldCount);
            writer.Write(value.Version);
            writer.WriteArrayHeader(value.ForbiddenPlayerIds.Length);
            foreach (int playerId in value.ForbiddenPlayerIds)
                writer.Write(playerId);
        }

        public AssassinClimbSaveState Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
        {
            FeatureSaveCodec.RequireHeader(ref reader, FieldCount, AssassinClimbSaveState.CurrentVersion, "Assassin climb record");
            int length = FeatureSaveCodec.ReadLength(ref reader, FeatureSaveLimits.MaximumPlayerId, "Assassin climb player array");
            var playerIds = new int[length];
            for (int index = 0; index < length; index++)
                playerIds[index] = reader.ReadInt32();

            var value = new AssassinClimbSaveState { ForbiddenPlayerIds = playerIds };
            Validate(value);
            return value;
        }

        internal static void Validate(AssassinClimbSaveState value)
        {
            FeatureSaveCodec.Require(value != null && value.Version == AssassinClimbSaveState.CurrentVersion &&
                value.ForbiddenPlayerIds != null && value.ForbiddenPlayerIds.Length <= FeatureSaveLimits.MaximumPlayerId,
                "Assassin climb record header is invalid.");
            var players = new HashSet<int>();
            foreach (int playerId in value.ForbiddenPlayerIds)
            {
                FeatureSaveCodec.Require(playerId > 0 && playerId <= FeatureSaveLimits.MaximumPlayerId && players.Add(playerId),
                    "Assassin climb record contains an invalid or duplicate player ID.");
            }
        }
    }

    public sealed class TroopMovementSyncSaveStateFormatter : IMessagePackFormatter<TroopMovementSyncSaveState>
    {
        private const int FieldCount = 2;
        private const int EntryFieldCount = 6;
        private const int NativeCadenceVersion = 2;

        public void Serialize(ref MessagePackWriter writer, TroopMovementSyncSaveState value, MessagePackSerializerOptions options)
        {
            Validate(value);
            writer.WriteArrayHeader(FieldCount);
            bool cohortFormat = Array.Exists(value.Entries, entry => entry.Members != null || entry.NativeCadence);
            writer.Write(cohortFormat ? TroopMovementSyncSaveState.CurrentVersion : 1);
            writer.WriteArrayHeader(value.Entries.Length);
            foreach (TroopMovementSyncSaveEntry entry in value.Entries)
            {
                writer.WriteArrayHeader(EntryFieldCount + (cohortFormat ? 2 : 0));
                writer.Write(entry.TribeId);
                writer.Write(entry.TribeGlobalId);
                writer.Write(entry.Running);
                writer.Write(entry.RunningSpeedBonus);
                writer.Write(entry.PreviousMovementSpeed);
                writer.Write(entry.AppliedMovementSpeed);
                if (!cohortFormat) continue;
                writer.Write(entry.NativeCadence);
                var members = entry.Members;
                writer.WriteArrayHeader(members?.Length ?? 0);
                if (members == null) continue;
                foreach (var member in members)
                {
                    writer.WriteArrayHeader(6);
                    writer.Write(member.UnitId);
                    writer.Write(member.GlobalId);
                    writer.Write(member.Delay);
                    writer.Write(member.Cadence);
                    writer.Write(member.Bonus);
                    writer.Write(member.OrderGroup);
                }
            }
        }

        public TroopMovementSyncSaveState Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
        {
            FeatureSaveCodec.Require(reader.ReadArrayHeader() == FieldCount, "Troop movement record has an invalid field count.");
            int version = reader.ReadInt32();
            FeatureSaveCodec.Require(version is >= 1 and <= TroopMovementSyncSaveState.CurrentVersion,
                "Troop movement record version is not supported.");
            int length = FeatureSaveCodec.ReadLength(ref reader, FeatureSaveLimits.MaximumTribeId, "Troop movement entry array");
            var entries = new TroopMovementSyncSaveEntry[length];
            int remainingMembers = FeatureSaveLimits.MaximumEntries;
            for (int index = 0; index < length; index++)
            {
                FeatureSaveCodec.Require(reader.ReadArrayHeader() == EntryFieldCount + Math.Min(version - 1, 2),
                    "Troop movement entry has an invalid field count.");
                var entry = new TroopMovementSyncSaveEntry
                {
                    TribeId = reader.ReadInt32(),
                    TribeGlobalId = reader.ReadUInt32(),
                    Running = reader.ReadBoolean(),
                    RunningSpeedBonus = reader.ReadUInt16(),
                    PreviousMovementSpeed = reader.ReadUInt16(),
                    AppliedMovementSpeed = reader.ReadUInt16(),
                    NativeCadence = version >= NativeCadenceVersion && reader.ReadBoolean()
                };
                if (version == 3 && reader.ReadBoolean())
                {
                    FeatureSaveCodec.Require((!entry.NativeCadence || !entry.Running) &&
                        (entry.Running || entry.RunningSpeedBonus == 0), "Conflicting legacy troop cadence.");
                    entry.NativeCadence = true;
                    entry.Running = false;
                    entry.RunningSpeedBonus = 0;
                }
                if (version >= 4)
                {
                    int count = FeatureSaveCodec.ReadLength(ref reader, remainingMembers, "Troop movement cohort");
                    remainingMembers -= count;
                    if (count > 0) entry.Members = new TroopMarchPaceMember[count];
                    for (int member = 0; member < count; member++)
                    {
                        FeatureSaveCodec.Require(reader.ReadArrayHeader() == (version >= 5 ? 6 : 5), "Invalid troop movement member.");
                        entry.Members[member] = new TroopMarchPaceMember(reader.ReadUInt16(), reader.ReadUInt32(),
                            reader.ReadUInt16(), reader.ReadByte(), reader.ReadUInt16(), version >= 5 ? reader.ReadUInt16() : (ushort)0);
                    }
                }
                entries[index] = entry;
            }

            var value = new TroopMovementSyncSaveState { Entries = entries };
            Validate(value);
            return value;
        }

        internal static void Validate(TroopMovementSyncSaveState value)
        {
            FeatureSaveCodec.Require(value != null && value.Version == TroopMovementSyncSaveState.CurrentVersion &&
                value.Entries != null && value.Entries.Length <= FeatureSaveLimits.MaximumTribeId,
                "Troop movement record header is invalid.");
            var tribeIds = new HashSet<int>();
            var unitIds = new HashSet<int>();
            foreach (TroopMovementSyncSaveEntry entry in value.Entries)
            {
                FeatureSaveCodec.Require(entry.TribeId > 0 && entry.TribeId <= FeatureSaveLimits.MaximumTribeId &&
                    entry.TribeGlobalId != 0 && (entry.Running || entry.RunningSpeedBonus == 0) &&
                    (!entry.NativeCadence || !entry.Running) && tribeIds.Add(entry.TribeId) &&
                    (entry.Members == null || entry.NativeCadence && entry.Members.Length > 0),
                    "Troop movement record contains an invalid or duplicate tribe.");
                if (entry.Members == null) continue;
                int previousId = 0;
                foreach (var member in entry.Members)
                {
                    FeatureSaveCodec.Require(member.IsValid && member.UnitId > previousId && unitIds.Add(member.UnitId),
                        "Troop movement record contains an invalid or duplicate unit.");
                    previousId = member.UnitId;
                }
            }
        }
    }
}
