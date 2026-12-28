using System;
using System.Collections.Generic;
using System.IO;

namespace SerpsModsHost
{
    internal static class DuplicateInstallationDetector
    {
        public static List<string> FindSeparateManifestDirectories(
            string pluginRoot,
            string expectedDirectory,
            string expectedGuid)
        {
            List<string> duplicates = new List<string>();
            if (string.IsNullOrWhiteSpace(pluginRoot) || !Shared.RuntimeFiles.DirectoryExists(pluginRoot))
                return duplicates;

            string canonicalExpected = CanonicalizeDirectory(expectedDirectory);
            foreach (string infoPath in Shared.RuntimeFiles.GetFiles(pluginRoot, "info.json", SearchOption.AllDirectories))
            {
                string directory = Path.GetDirectoryName(infoPath);
                if (string.IsNullOrWhiteSpace(directory) || PathsEqual(directory, canonicalExpected))
                    continue;

                try
                {
                    string guid = PackManifestJson.ReadStringProperty(Shared.RuntimeFiles.ReadAllText(infoPath), "GUID");
                    if (string.Equals(guid, expectedGuid, StringComparison.OrdinalIgnoreCase))
                        duplicates.Add(CanonicalizeDirectory(directory));
                }
                catch (InvalidDataException)
                {
                    // Unrelated malformed manifests are handled by their owning mod.
                }
                catch (IOException)
                {
                    // A transiently locked unrelated manifest must not disable this pack.
                }
                catch (UnauthorizedAccessException)
                {
                    // Access problems are reported by the caller if directory enumeration fails.
                }
            }

            duplicates.Sort(StringComparer.OrdinalIgnoreCase);
            return duplicates;
        }

        public static bool PathsEqual(string left, string right) =>
            string.Equals(
                CanonicalizeDirectory(left),
                CanonicalizeDirectory(right),
                StringComparison.OrdinalIgnoreCase);

        private static string CanonicalizeDirectory(string path) =>
            Shared.RuntimeFiles.FullPath(path ?? string.Empty)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
