using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Shared;

namespace BugfixesAndQoL
{
    // Only the host's UI edit invokes this reader. The synchronized setting contains resolved categories only.
    internal static class RaidFocusImport
    {
        internal static string Resolve(string input, string root)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            if (input.Length > 512) throw new FormatException("512");
            var entries = input.Split(',');
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < entries.Length; i++)
            {
                string[] parts = entries[i].Split('=');
                if (parts.Length != 2) throw new FormatException("=");
                string value = parts[1].Trim();
                if (!value.StartsWith("@", StringComparison.Ordinal)) continue;
                if (!files.TryGetValue(value, out var focus))
                {
                    if (files.Count >= 8) throw new FormatException("8");
                    focus = ReadFocus(root, value.Substring(1));
                    files.Add(value, focus);
                }
                entries[i] = parts[0].Trim() + "=" + focus;
            }
            string result = string.Join(",", entries);
            if (!RaidFocusProfiles.TryParse(result, out _)) throw new FormatException("RaidFocus");
            return result;
        }

        private static string ReadFocus(string root, string source)
        {
            string[] names = source.Split('/');
            if (names.Length > 2) throw new FormatException("folder/file");
            foreach (string name in names)
                if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith(".", StringComparison.Ordinal) ||
                    name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains("\\") || name.Contains(":"))
                    throw new FormatException("name");
            byte[] data = null;
            foreach (string collection in new[] { "CustomLords", "ExtendedLords" })
            {
                string path = Path.Combine(root, collection, names[0], names[names.Length - 1] + ".lordjson");
                var found = PersonalDataIO.ReadOptional(PersonalDataIO.Normalize(path), 1024 * 1024);
                if (found == null) continue;
                if (data != null) throw new FormatException("ambiguous lord");
                data = found;
            }
            if (data == null) throw new FileNotFoundException(source);
            var json = new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF');
            var lord = DependencyFreeJson.Parse(json, true) as Dictionary<string, object>;
            var tactics = Field(lord, "aictactics") as Dictionary<string, object>;
            if (tactics == null) throw new FormatException("aictactics");
            string policy = Field(tactics, "RaidTargetPolicy") as string;
            if (string.Equals(policy, "Native", StringComparison.OrdinalIgnoreCase) || policy == null)
                return "Native";
            if (!string.Equals(policy, "NearestReachable", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(policy, "Opportunistic", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(policy, "RandomNearby", StringComparison.OrdinalIgnoreCase)) throw new FormatException("RaidTargetPolicy");
            string value = Field(tactics, "RaidFocus") as string;
            foreach (string category in new[] { "Food", "Industry", "HighValue" })
                if (string.Equals(value, category, StringComparison.OrdinalIgnoreCase)) return category;
            throw new FormatException("RaidFocus");
        }

        private static bool Matches(string key, string name) =>
            string.Equals(key, name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "AICTactics_" + name, StringComparison.OrdinalIgnoreCase);

        private static object Field(Dictionary<string, object> fields, string name)
        {
            if (fields == null) throw new FormatException(name);
            bool seen = false;
            object result = null;
            foreach (var item in fields)
            {
                if (!Matches(item.Key, name)) continue;
                if (seen) throw new FormatException(name);
                if (item.Value == null || (name != "aictactics" && !(item.Value is string))) throw new FormatException(name);
                seen = true;
                result = item.Value;
            }
            return result;
        }
    }
}
