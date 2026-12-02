using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace SerpsModsHost
{
    public sealed class PackManifest
    {
        internal const int CurrentSchemaVersion = 3;
        public int SchemaVersion { get; set; }
        public string PackGuid { get; set; }
        public string PackVersion { get; set; }
        public string HostVersion { get; set; }
        public string CreatedUtc { get; set; }
        public string RepositoryCommit { get; set; }
        public List<PackModRecord> Infrastructure { get; set; } = new List<PackModRecord>();
        public List<PackModRecord> Mods { get; set; } = new List<PackModRecord>();

        internal static string PluginDirectory(string plugins, PackModRecord record)
        {
            if (string.IsNullOrEmpty(record.Guid) ||
                !Regex.IsMatch(record.Guid, @"\A[A-Za-z0-9_-][A-Za-z0-9._-]*(?<!\.)\z") ||
                !string.Equals(record.RelativePath, record.Guid, StringComparison.Ordinal) ||
                string.Equals(record.Guid, SerpsModsHostRuntimeGuid, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"H002: Invalid direct plugin directory for {record.Guid}: {record.RelativePath}");
            return Path.Combine(plugins, record.RelativePath);
        }

        private const string SerpsModsHostRuntimeGuid = "SerpsMods_Serp";
    }

    public sealed class PackModRecord
    {
        public string Name { get; set; }
        public string Guid { get; set; }
        public string Version { get; set; }
        public string State { get; set; }
        public string RelativePath { get; set; }
        public string ReleaseUrl { get; set; }
        public string ReleaseTag { get; set; }
        public string SourceCommit { get; set; }
        public string PackageSha256 { get; set; }
        public string ExpectedSoftDependency { get; set; }
        public List<PackFileRecord> Files { get; set; } = new List<PackFileRecord>();
    }

    public sealed class PackFileRecord
    {
        public string Path { get; set; }
        public string Sha256 { get; set; }
        public long Size { get; set; }
    }
}
