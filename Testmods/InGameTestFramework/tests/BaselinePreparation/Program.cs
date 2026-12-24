using System.Text.Json;
using InGameTestFramework;

// Offline only: no game assemblies, reflection loading, runner, installation or process access.
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 1) throw new ArgumentException("Supply the PathfindingAcceptance directory.");
            string root = Path.GetFullPath(args[0]);
            NegativeControls();
            int total = 0;
            foreach (var manifest in Directory.EnumerateDirectories(Path.GetDirectoryName(root))
                .Select(dir => Path.Combine(dir, "suite.json")).Where(File.Exists))
            {
                using var suite = JsonDocument.Parse(File.ReadAllText(manifest));
                if (suite.RootElement.GetProperty("kind").GetString() != "framework") continue;
                foreach (var entry in suite.RootElement.GetProperty("tests").EnumerateArray())
                {
                    var path = Path.Combine(Path.GetDirectoryName(manifest), "scenarios", entry.GetProperty("id").GetString() + ".json");
                    Validate(Scenario.Read(path), entry.GetProperty("role").GetString());
                    total++;
                }
            }
            Console.WriteLine($"PASS framework parser and expectations: {total} files.");
            using var catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "pathfinding-baseline-tests.json")));
            var ids = new HashSet<string>();
            var checkedFiles = new HashSet<string>();
            foreach (var item in catalog.RootElement.GetProperty("cases").EnumerateArray())
            {
                string id = item.GetProperty("id").GetString();
                if (!ids.Add(id)) throw new InvalidDataException("Duplicate case: " + id);
                string status = item.GetProperty("preparation").GetString();
                if (status != "prepared" && status != "partial" && status != "conditional")
                    throw new InvalidDataException("Unknown preparation status: " + id);
                string gap = item.GetProperty("remainingEvidence").GetString();
                if (status != "prepared" && string.IsNullOrWhiteSpace(gap))
                    throw new InvalidDataException("Missing evidence boundary: " + id);
                foreach (var scenario in item.GetProperty("scenarios").EnumerateArray())
                {
                    string relative = scenario.GetProperty("file").GetString();
                    string file = Path.GetFullPath(Path.Combine(root, "scenarios", relative));
                    string scenarioRoot = Path.GetFullPath(Path.Combine(root, "scenarios")) + Path.DirectorySeparatorChar;
                    if (!file.StartsWith(scenarioRoot, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Scenario outside scenario directory: " + relative);
                    Scenario parsed = Scenario.Read(file);
                    Validate(parsed, scenario.GetProperty("role").GetString());
                    foreach (var action in scenario.GetProperty("requiredActions").EnumerateArray())
                        if (!parsed.Steps.Any(step => step.Do == action.GetString()))
                            throw new InvalidDataException(relative + " is missing required action " + action);
                    if (scenario.TryGetProperty("requiredSteps", out var requiredSteps))
                        foreach (var idValue in requiredSteps.EnumerateArray())
                            if (!parsed.Steps.Any(step => step.Id == idValue.GetString()))
                                throw new InvalidDataException(relative + " is missing required step " + idValue);
                    checkedFiles.Add(relative);
                }
                foreach (var source in item.GetProperty("supportingFiles").EnumerateArray())
                    if (!File.Exists(Path.GetFullPath(Path.Combine(root, source.GetString()))))
                        throw new FileNotFoundException(id + " supporting file missing: " + source);
                Console.WriteLine(id + " " + status + ": " + gap);
            }
            for (int n = 1; n <= 17; n++)
                if (!ids.Contains("PF-T" + n.ToString("00"))) throw new InvalidDataException("Missing case " + n);
            if (ids.Count != 17) throw new InvalidDataException("Unexpected case IDs.");
            Console.WriteLine($"PASS offline preparation: {ids.Count} cases, {checkedFiles.Count} actual-parser scenarios; negative controls passed. No runtime verdict.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    private static void Validate(Scenario scenario, string expectedRole)
    {
        if (!scenario.Enabled || scenario.Role != expectedRole)
            throw new InvalidDataException("Disabled scenario or wrong peer role: " + scenario.Series);
        foreach (var step in scenario.Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Do) || step.TimeoutMs <= 0)
                throw new InvalidDataException("Invalid action or unbounded wait: " + step.Id);
            foreach (var expectation in step.Expect)
                if (expectation.Min < 0 || expectation.Max < expectation.Min)
                    throw new InvalidDataException("Invalid expectation: " + step.Id);
        }
    }

    private static void NegativeControls()
    {
        // Fixtures deliberately exercise the real parser and the role/timeout checks.
        // Keep them in the OS temp directory, uniquely owned and removed on failure too.
        string file = Path.Combine(Path.GetTempPath(), "shcde-baseline-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            void Reject(string text, string role = "sp")
            {
                File.WriteAllText(file, text);
                try { Validate(Scenario.Read(file), role); }
                catch (InvalidDataException) { return; }
                throw new Exception("Negative control incorrectly accepted: " + text);
            }
            Reject("{\"enabled\":true,\"steps\":[{\"id\":\"same\",\"do\":\"WaitTicks\"},{\"id\":\"same\",\"do\":\"WaitTicks\"}]}");
            Reject("{\"enabled\":true,\"role\":\"host\",\"steps\":[{\"do\":\"WaitTicks\"}]}", "client");
            Reject("{\"enabled\":true,\"steps\":[{\"do\":\"WaitTicks\",\"timeoutMs\":0}]}");
            Reject("{\"enabled\":true,\"steps\":[{\"do\":\"WaitTicks\",\"expect\":[{\"marker\":\"x\",\"min\":2,\"max\":1}]}]}");
            Reject("{\"enabled\":true,\"steps\":[]}");
            Reject("{\"enabled\":true,\"steps\":[{}]}");
        }
        finally { File.Delete(file); }
    }
}
