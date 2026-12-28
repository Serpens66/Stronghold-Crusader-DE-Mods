using System;
using System.IO;
using System.Security.Cryptography;

namespace SerpsModsHost
{
    internal enum PackFileState
    {
        Matching,
        // The mod was replaced by a newer version on its own; the pack's hashes say nothing about it.
        NewerVersion,
        Damaged
    }

    /// <summary>Compares one installed mod with the files recorded in the pack.</summary>
    internal static class PackFileIntegrity
    {
        internal static PackFileState Check(string directory, PackModRecord mod, out string detail)
        {
            detail = string.Empty;
            try
            {
                if (!Shared.RuntimeFiles.DirectoryExists(directory))
                    return Damaged($"Missing mod directory for {mod.Guid}: {directory}", out detail);

                string infoPath = Path.Combine(directory, "info.json");
                if (!Shared.RuntimeFiles.Exists(infoPath))
                    return Damaged($"Missing file for {mod.Guid}: info.json", out detail);
                PackManifestJson.ReadStringProperties(
                    Shared.RuntimeFiles.ReadAllText(infoPath), "GUID", "Version", out string guid, out string version);
                if (!string.Equals(guid, mod.Guid, StringComparison.Ordinal))
                    return Damaged($"info.json identity mismatch for {mod.Guid}.", out detail);
                if (IsNewerVersion(version, mod.Version))
                {
                    detail = version;
                    return PackFileState.NewerVersion;
                }

                foreach (PackFileRecord file in mod.Files ?? new System.Collections.Generic.List<PackFileRecord>())
                {
                    string path = ResolveContainedPath(directory, file.Path);
                    if (!Shared.RuntimeFiles.Exists(path))
                        return Damaged($"Missing file for {mod.Guid}: {file.Path}", out detail);
                    if (new Shared.RuntimeFiles.Metadata(path).Length != file.Size)
                        return Damaged($"Size mismatch for {mod.Guid}/{file.Path}.", out detail);
                    if (!string.Equals(ComputeSha256(path), file.Sha256, StringComparison.OrdinalIgnoreCase))
                        return Damaged($"SHA-256 mismatch for {mod.Guid}/{file.Path}.", out detail);
                }

                if (!string.Equals(version, mod.Version, StringComparison.Ordinal))
                    return Damaged($"info.json identity mismatch for {mod.Guid}.", out detail);
                return PackFileState.Matching;
            }
            catch (Exception ex)
            {
                return Damaged($"Files of {mod.Guid} could not be checked: {ex.Message}", out detail);
            }
        }

        internal static bool IsNewerVersion(string installed, string packed) =>
            Version.TryParse(installed, out Version actual) &&
            Version.TryParse(packed, out Version expected) && actual > expected;

        private static PackFileState Damaged(string message, out string detail)
        {
            detail = message;
            return PackFileState.Damaged;
        }

        private static string ResolveContainedPath(string parent, string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
                throw new InvalidDataException($"Invalid relative path: {relative}");
            string fullParent = Shared.RuntimeFiles.FullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Shared.RuntimeFiles.FullPath(Path.Combine(parent, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(fullParent, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Path leaves its package root: {relative}");
            return full;
        }

        private static string ComputeSha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = Shared.RuntimeFiles.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
        }
    }
}
