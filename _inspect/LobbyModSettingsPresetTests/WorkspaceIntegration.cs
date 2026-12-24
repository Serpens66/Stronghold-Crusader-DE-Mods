using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace LobbyModSettingsPresetTests
{
    internal static class Program
    {
        private static void TestWorkspacePublishedReleases()
        {
            string workspace = FindWorkspaceRoot();
            var releases = new[]
            {
                new { Mod = "BugfixesAndQoL", Version = "1.0.154", Commit = "f674e9aee" },
                new { Mod = "BuildingCosts", Version = "1.0.106", Commit = "4185561af" },
                new { Mod = "BuildingLimit", Version = "1.0.24", Commit = "9f580bbc7" },
                new { Mod = "CastlePlanner", Version = "0.8.29", Commit = "1a8523d6c" },
                new { Mod = "ExtraFeatures", Version = "1.0.98", Commit = "cf337ec23" },
                new { Mod = "RandomEvents", Version = "1.0.42", Commit = "3729ba298" },
                new { Mod = "StartConditions", Version = "1.0.27", Commit = "b30c09299" },
                new { Mod = "UnitCosts", Version = "1.0.29", Commit = "597b3dbd1" },
                new { Mod = "UnitLimit", Version = "1.0.99", Commit = "4e5980a39" },
            };

            foreach (var release in releases)
            {
                // Local staging is pruned after publication. Check the immutable release
                // input (tag, commit, version and identity) independently of retained caches.
                string tag = release.Mod + "/v" + release.Version;
                string revision = ReadGit(workspace, "rev-parse --verify " + tag + "^{commit}").Trim();
                Assert(revision.StartsWith(release.Commit, StringComparison.Ordinal),
                    $"Unexpected release commit for {tag}: {revision}");
                string info = ReadGit(workspace, "show " + revision + ":" + release.Mod + "/BepInEx/plugins/" + release.Mod + "_Serp/info.json");
                Assert(info.Contains("\"Version\": \"" + release.Version + "\"") &&
                       info.Contains("\"GUID\": \"" + release.Mod + "_Serp\""), "Unexpected manifest for " + tag);

                string source = ReadGit(workspace, "show " + revision + ":Shared/PresetLobbyModSettingsViewModel.cs");
                Assert(source.Contains("private const int SchemaVersion = 1;") &&
                        source.Contains("__SerpActivePreset") &&
                        source.Contains("__SerpPreset1") &&
                        source.Contains("__SerpPreset2"),
                    $"Published preset contract changed for {release.Mod} {release.Version} ({release.Commit}).");
            }

            Console.WriteLine($"Validated {releases.Length} published schema-1 preset contracts from published Git tags.");
        }

        private static string FindWorkspaceRoot()
        {
            DirectoryInfo directory = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (directory != null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, ".git")) &&
                    Directory.Exists(Path.Combine(directory.FullName, ".release-output")))
                    return directory.FullName;
                directory = directory.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate the repository root and .release-output baseline.");
        }

        private static string ReadGit(string workspace, string arguments)
        {
            var start = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = arguments,
                WorkingDirectory = workspace,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using (Process process = Process.Start(start))
            {
                string output = process.StandardOutput.ReadToEnd();
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException($"Could not read release source {arguments}: {error}");
                return output;
            }
        }

        private static int Main()
        {
            try { TestWorkspacePublishedReleases(); Console.WriteLine("PASS: LobbyModSettingsPresetTests workspace integration."); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
