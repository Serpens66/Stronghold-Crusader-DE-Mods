using APIShared.Maps;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ExtendedData.Core
{
    internal static class TrailAuthoringSetup
    {
        // Vanilla stores these values in a positional, versioned setup string. Keep its
        // version and every other token, including fields unknown to this mod.
        private const int StartingGameSpeedOffset = 1;
        private const int AutoSaveOffset = 6;
        internal const int AutoSaveOff = 0;
        private const int MakerSectionDirectorySize = 4036;

        internal static void SaveMakerMission(string destination, Action<string> writeMission,
            IReadOnlyList<TrailLordSlot> slots)
        {
            string target = Path.GetFullPath(destination);
            string stage = Path.Combine(Path.GetDirectoryName(target), "." + Guid.NewGuid().ToString("N") + ".trail");
            string backup = Path.ChangeExtension(stage, ".backup");
            bool preserveBackup = false;
            try
            {
                writeMission(stage);
                if (!File.Exists(stage))
                    throw new IOException("The game did not write the Trail mission: " + target);
                ValidateMakerOutput(File.ReadAllBytes(stage));
                string sidecar = TrailLordRequirements.SidecarPath(stage);
                TrailLordRequirements.Create(stage, slots).Write(stage);

                bool replacing = File.Exists(target);
                if (replacing)
                {
                    File.Copy(target, backup);
                    Shared.AtomicFileReplacement.Replace(stage, target);
                }
                else File.Move(stage, target);
                try
                {
                    string sidecarTarget = TrailLordRequirements.SidecarPath(target);
                    if (File.Exists(sidecarTarget)) Shared.AtomicFileReplacement.Replace(sidecar, sidecarTarget);
                    else File.Move(sidecar, sidecarTarget);
                }
                catch (Exception publicationError)
                {
                    try
                    {
                        if (replacing) Shared.AtomicFileReplacement.Replace(backup, target);
                        else File.Delete(target);
                    }
                    catch (Exception recoveryError)
                    {
                        preserveBackup = true;
                        throw new IOException("Could not restore the previous Trail after a save error: " + backup,
                            new AggregateException(publicationError, recoveryError));
                    }
                    throw;
                }
            }
            finally
            {
                DeleteSaveTemporary(stage);
                DeleteSaveTemporary(TrailLordRequirements.SidecarPath(stage));
                if (!preserveBackup) DeleteSaveTemporary(backup);
            }
        }

        private static void ValidateMakerOutput(byte[] trail)
        {
            TrailContainerLayout layout = TrailContainer.ReadLayout(trail);
            if (!layout.HasRestartData)
                throw new InvalidDataException("The saved Trail mission has no restart data.");

            // The current native writer stores the directory size (including its tag), then
            // the payload length. It can report success after a short write. The Extender
            // may append an archive after the native payload.
            if (layout.DirectoryTag != MakerSectionDirectorySize ||
                trail.Length - layout.DirectoryTagOffset < MakerSectionDirectorySize)
                throw new InvalidDataException("The saved Trail mission has an incomplete or unsupported section directory.");

            int lengthOffset = layout.DirectoryTagOffset + sizeof(int);
            int payloadLength = TrailRestartMapReference.ReadInt32(trail, ref lengthOffset);
            int available = trail.Length - layout.DirectoryTagOffset - MakerSectionDirectorySize;
            if (payloadLength <= 0 || payloadLength > available)
                throw new InvalidDataException("The saved Trail mission has an incomplete native payload.");

            int payloadStart = layout.DirectoryTagOffset + MakerSectionDirectorySize;
            int nativeEnd = payloadStart + payloadLength;
            int archiveStart = FindAppendedArchiveStart(trail, payloadStart);
            if (archiveStart >= 0 ? archiveStart != nativeEnd : nativeEnd != trail.Length)
                throw new InvalidDataException("The saved Trail mission has an incomplete or misplaced appended archive.");
        }

        private static int FindAppendedArchiveStart(byte[] trail, int payloadStart)
        {
            // Derive the standalone ZIP's origin from its end record and central directory.
            // Looking for the first ZIP signature can mistake native data for an archive.
            // A complete ZIP may also exactly fill the space left by a short native write.
            const int endRecordSize = 22;
            int first = Math.Max(payloadStart, trail.Length - endRecordSize - ushort.MaxValue);
            using (var stream = new MemoryStream(trail, writable: false))
            using (var reader = new BinaryReader(stream))
            {
                for (int end = trail.Length - endRecordSize; end >= first; end--)
                {
                    if (trail[end] != 0x50) continue;
                    stream.Position = end;
                    if (reader.ReadUInt32() != 0x06054B50 || reader.ReadUInt32() != 0) continue;
                    ushort diskEntries = reader.ReadUInt16();
                    if (reader.ReadUInt16() != diskEntries) continue;
                    uint directorySize = reader.ReadUInt32();
                    uint directoryOffset = reader.ReadUInt32();
                    if (reader.ReadUInt16() != trail.Length - end - endRecordSize) continue;

                    long start = (long)end - directorySize - directoryOffset;
                    if (start < payloadStart) continue;
                    if (diskEntries == 0 && directorySize == 0 && directoryOffset == 0) return end;
                    if (diskEntries == 0 || directorySize < (long)diskEntries * 46 || directoryOffset < 30) continue;
                    stream.Position = end - directorySize;
                    if (reader.ReadUInt32() != 0x02014B50) continue;
                    stream.Position = start;
                    if (reader.ReadUInt32() == 0x04034B50) return (int)start;
                }
            }
            return -1;
        }

        private static void DeleteSaveTemporary(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static byte[] Neutralize(byte[] trail, int defaultGameSpeed)
        {
            TrailContainerLayout layout = TrailContainer.ReadLayout(trail);
            byte[] restart = TrailContainer.ReadRestartData(trail);
            TrailRestartMapReference.Read(restart, out int setupLengthOffset);
            int setupOffset = setupLengthOffset;
            int setupLength = TrailRestartMapReference.ReadInt32(restart, ref setupOffset);
            if (setupLength <= 0 || setupLength > restart.Length - setupOffset)
                throw new InvalidDataException("The Trail restart block has an invalid setup length.");

            var encoding = new UTF8Encoding(false, true);
            string[] fields = encoding.GetString(restart, setupOffset, setupLength).Split(',');
            if (!int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int firstField))
                throw new InvalidDataException("The Trail restart block has an invalid multiplayer setup.");
            // A negative format version precedes fairness; the oldest format starts with fairness.
            int fairnessIndex = firstField < 0 ? 1 : 0;
            int speedIndex = fairnessIndex + StartingGameSpeedOffset;
            int autoSaveIndex = fairnessIndex + AutoSaveOffset;
            if (fields.Length <= autoSaveIndex || !TryReadInteger(fields[speedIndex]) ||
                !TryReadInteger(fields[autoSaveIndex]))
                throw new InvalidDataException("The Trail restart block has an invalid multiplayer setup.");
            string speed = defaultGameSpeed.ToString(CultureInfo.InvariantCulture);
            string autoSave = AutoSaveOff.ToString(CultureInfo.InvariantCulture);
            if (fields[speedIndex] == speed && fields[autoSaveIndex] == autoSave)
                return trail;

            fields[speedIndex] = speed;
            fields[autoSaveIndex] = autoSave;

            byte[] neutralSetup = encoding.GetBytes(string.Join(",", fields));
            int changeInLength = neutralSetup.Length - setupLength;
            int absoluteSetupLengthOffset = layout.RestartPayloadOffset + setupLengthOffset;
            int absoluteSetupOffset = layout.RestartPayloadOffset + setupOffset;
            int suffixOffset = absoluteSetupOffset + setupLength;
            var result = new byte[checked(trail.Length + changeInLength)];
            Buffer.BlockCopy(trail, 0, result, 0, absoluteSetupLengthOffset);
            BitConverter.GetBytes(layout.RestartSize + changeInLength).CopyTo(result, layout.RestartSizeFieldOffset);
            BitConverter.GetBytes(neutralSetup.Length).CopyTo(result, absoluteSetupLengthOffset);
            neutralSetup.CopyTo(result, absoluteSetupOffset);
            Buffer.BlockCopy(trail, suffixOffset, result, suffixOffset + changeInLength, trail.Length - suffixOffset);
            TrailContainer.ReadLayout(result);
            return result;
        }

        internal static void NeutralizeExportCopies(string staging, int defaultGameSpeed)
        {
            foreach (string path in Directory.GetFiles(staging, "*.trail"))
            {
                byte[] original = File.ReadAllBytes(path);
                byte[] neutral = Neutralize(original, defaultGameSpeed);
                if (!ReferenceEquals(original, neutral)) File.WriteAllBytes(path, neutral);
            }
        }

        internal static byte[] StageCoopMissionAssets(
            string sourceTrail, string bundledTrail, string bundledMap, int defaultGameSpeed)
        {
            byte[] trail = Neutralize(File.ReadAllBytes(sourceTrail), defaultGameSpeed);
            File.WriteAllBytes(bundledTrail, trail);
            File.WriteAllBytes(bundledMap, TrailContainer.ExtractMap(trail));
            return TrailContainer.ReadRestartData(trail);
        }

        internal static void PublishExportCopies(string staging, string destination)
        {
            // The caller creates staging inside the destination so both sets use same-volume renames.
            string backup = Path.Combine(staging, "previous");
            Directory.CreateDirectory(backup);
            var rollback = new Stack<(string Source, string Target)>();
            bool preserveBackup = false;
            try
            {
                foreach (string target in Directory.GetFiles(destination, "*.trail"))
                {
                    string previous = Path.Combine(backup, Path.GetFileName(target));
                    File.Move(target, previous);
                    rollback.Push((previous, target));
                }
                foreach (string source in Directory.GetFiles(staging, "*.trail"))
                {
                    string target = Path.Combine(destination, Path.GetFileName(source));
                    File.Move(source, target);
                    rollback.Push((target, source));
                }
            }
            catch (Exception publicationError)
            {
                var errors = new List<Exception> { publicationError };
                while (rollback.Count > 0)
                {
                    (string source, string target) = rollback.Pop();
                    try { File.Move(source, target); }
                    catch (Exception recoveryError) { errors.Add(recoveryError); }
                }
                if (errors.Count > 1)
                {
                    preserveBackup = true;
                    throw new IOException("Trail export failed and recovery was incomplete. Remaining backups: [" +
                        backup + "].", new AggregateException(errors));
                }
                throw;
            }
            finally
            {
                if (!preserveBackup)
                {
                    // The caller reports cleanup failures if the staging directory is still occupied.
                    try
                    {
                        foreach (string previous in Directory.GetFiles(backup, "*.trail"))
                            File.Delete(previous);
                        Directory.Delete(backup);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static bool TryReadInteger(string field) =>
            int.TryParse(field, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
    }
}
