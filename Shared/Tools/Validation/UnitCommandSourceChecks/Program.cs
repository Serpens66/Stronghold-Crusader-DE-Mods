using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Compiler diagnostics only. No mod assembly is emitted, copied or installed.
var root = Path.GetFullPath(args[0]);
var game = @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition";
var framework = @"C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8.1";
var projects = new[] {"APIShared/APIShared.csproj", "BugfixesAndQoL/BugfixesAndQoL.csproj", "Pathfinding/Pathfinding.csproj"};
if (args.Contains("--formation-tests"))
    projects = projects.Concat(new[] {
        "Pathfinding/tests/Formations.Tests/Formations.Tests.csproj",
        "Pathfinding/tests/ExtendedShiftCommandQueue.Tests/ExtendedShiftCommandQueue.Tests.csproj"
    }).ToArray();
if (args.Contains("--update-plan"))
{
    // Compile the reviewed update inventory without emitting or installing mods.
    string planPath = args[Array.IndexOf(args, "--update-plan") + 1];
    using var plan = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, planPath)));
    using var inventory = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "Shared/Tools/ScriptExtenderUpdate/mods.json")));
    var selected = plan.RootElement.GetProperty("ImpactReview").GetProperty("BuildMods").EnumerateArray()
        .Select(x => x.GetString()).ToHashSet();
    var reviewed = inventory.RootElement.EnumerateArray().Where(m => selected.Contains(m.GetProperty("Name").GetString()))
        .OrderBy(m => m.GetProperty("BuildOrder").GetInt32()).ThenBy(m => m.GetProperty("Name").GetString())
        .Select(m => m.GetProperty("Project").GetString()).ToList();
    foreach (var name in plan.RootElement.GetProperty("TestMods").EnumerateArray())
        reviewed.Add(Path.GetRelativePath(root, new[] { "Testmods", "Entwürfe" }
            .Select(folder => Path.Combine(root, folder, name.GetString())).Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*.csproj"))
            .Single(p => !Path.GetFileName(p).Contains(".PolicyTests."))));
    projects = reviewed.ToArray();
}
if (args.Contains("--really-alive"))
    projects = new[] {
        "APIShared/APIShared.csproj", "BugfixesAndQoL/BugfixesAndQoL.csproj",
        "ExtraFeatures/ExtraFeatures.csproj", "ImprovedHunters/ImprovedHunters.csproj",
        "RandomEvents/RandomEvents.csproj", "StartConditions/StartConditions.csproj",
        "Entwürfe/AIDefenseTest/AIDefenseTest.csproj",
        "Testmods/EnemyGatePathfindingTest/EnemyGatePathfindingTest.csproj",
        "Pathfinding/Pathfinding.csproj",
        "Entwürfe/OutpostTest/OutpostTest.csproj",
        "Entwürfe/StockpileAccessFixTest/StockpileAccessFixTest.csproj",
        "Entwürfe/VirtualUnitsPrototype/VirtualUnitsPrototype.csproj"
    };
if (args.Contains("--projects-file"))
    projects = File.ReadAllLines(Path.Combine(root, args[Array.IndexOf(args, "--projects-file") + 1])).Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
var compilations = new Dictionary<string, CSharpCompilation>();
var orderedProjects = new List<string>();
void AddProject(string relative)
{
    relative = Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(root, relative)));
    if (orderedProjects.Contains(relative)) return;
    var path = Path.Combine(root, relative);
    var document = XDocument.Load(path);
    foreach (var entry in document.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
        AddProject(Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path), (string)entry.Attribute("Include")))));
    // A HintPath into a sibling project's own bin folder (APIShared -> Content\bin\...\APIShared.Content.dll)
    // is compiled from that project's sources: a fresh source copy has not built the DLL yet.
    foreach (var entry in document.Descendants().Where(e => e.Name.LocalName == "Reference"))
    {
        var include = ((string)entry.Attribute("Include")).Split(',')[0];
        var hint = entry.Elements().FirstOrDefault(e => e.Name.LocalName == "HintPath")?.Value;
        if (hint == null || hint.StartsWith("$")) continue;
        var firstSegment = hint.Split('\\', '/')[0];
        var sibling = Path.Combine(Path.GetDirectoryName(path), firstSegment, include + ".csproj");
        if (firstSegment.Length > 0 && File.Exists(sibling)) AddProject(Path.GetRelativePath(root, Path.GetFullPath(sibling)));
    }
    orderedProjects.Add(relative);
}
foreach (var relative in projects) AddProject(relative);
int errors = 0;
var usageReport = args.Contains("--api-usage-report") ? new ApiUsageReport(root) : null;
// The source-only check does not evaluate Directory.Build.targets. Read its linked
// runtime I/O consumers so that compilation sees the same shared helper as MSBuild.
var ioConsumers = XDocument.Load(Path.Combine(root, "Directory.Build.targets")).Descendants("_RuntimeIOConsumer")
    .SelectMany(item => System.Text.RegularExpressions.Regex.Matches((string)item.Attribute("Include") ?? "",
        @"WithMetadataValue\('Filename',\s*'([^']+)'\)").Cast<System.Text.RegularExpressions.Match>())
    .Select(match => match.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
var ioSource = Path.Combine(root, "Shared", "Runtime", "Persistence", "PersonalDataIO.cs");
foreach (var relative in orderedProjects)
{
    var project = Path.Combine(root, relative);
    var folder = Path.GetDirectoryName(project);
    var xml = XDocument.Load(project);
    var name = xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "AssemblyName")?.Value ?? Path.GetFileNameWithoutExtension(project);
    var properties = new Dictionary<string, string> {
        ["GameDir"] = game, ["ExtenderDir"] = game + @"\BepInEx\plugins\000shcdese",
        ["ApiSharedDir"] = game + @"\BepInEx\plugins\APIShared_Serp", ["MSBuildThisFileDirectory"] = folder + "\\",
        ["MSBuildProjectDirectory"] = folder,
        ["MSBuildSDKsPath"] = Directory.GetDirectories(@"C:\Program Files\dotnet\sdk")
            .OrderByDescending(p => Version.Parse(Path.GetFileName(p))).First() + @"\Sdks"
    };
    foreach (var property in xml.Descendants().Where(e => e.Parent?.Name.LocalName == "PropertyGroup"))
        if (!properties.ContainsKey(property.Name.LocalName)) properties[property.Name.LocalName] = property.Value;
    string Expand(string value)
    {
        for (int pass = 0; pass < 16 && value.Contains("$("); pass++)
            foreach (var property in properties) value = value.Replace("$(" + property.Key + ")", property.Value);
        return value;
    }
    var defines = xml.Descendants().Where(e => e.Name.LocalName == "DefineConstants").SelectMany(e => e.Value.Split(';')).Where(s => !s.Contains('$') && s.Length > 0);
    bool diagnosticsEnabled = args.Contains("--diagnostic");
    if (diagnosticsEnabled) defines = defines.Append("SERP_DEVDIAG");
    var parse = new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: defines);
    string[] ExpandCompileItems(string pattern, bool required)
    {
        string path = Path.GetFullPath(Path.Combine(folder, pattern));
        if (!path.Contains('*')) return new[] { path };
        int wildcard = path.IndexOf('*');
        string directory = path.Substring(0, wildcard).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Directory.Exists(directory))
        {
            if (required) throw new DirectoryNotFoundException(directory);
            return Array.Empty<string>();
        }
        return Directory.GetFiles(directory, Path.GetFileName(path),
            path.Contains("**") ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
    }
    // Honour the item's own Exclude like MSBuild (APIShared builds ProjectileEvents into its bootstrap).
    var sources = xml.Descendants().Where(e => e.Name.LocalName == "Compile" && e.Attribute("Include") != null).SelectMany(e => {
        var excluded = ((string)e.Attribute("Exclude") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(x => ExpandCompileItems(x, false)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ExpandCompileItems((string)e.Attribute("Include"), true).Where(p => !excluded.Contains(p));
    }).Distinct().ToArray();
    bool coreProject = xml.Root.Attribute("Sdk") != null;
    if (coreProject)
        // SDK default items include subfolders (APIShared.Content/ModSettings); build output is never source.
        sources = sources.Concat(Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(p => !Path.GetRelativePath(folder, p).Split(Path.DirectorySeparatorChar).Any(s => s == "bin" || s == "obj"))).Distinct().ToArray();
    var removedSources = xml.Descendants().Where(e => e.Name.LocalName == "Compile" && e.Attribute("Remove") != null)
        .Select(e => Path.GetFullPath(Path.Combine(folder, (string)e.Attribute("Remove")))).ToHashSet(StringComparer.OrdinalIgnoreCase);
    // Mirror Directory.Build.targets without invoking a mod build or emitting a DLL.
    if (diagnosticsEnabled && Directory.Exists(Path.Combine(folder, "src")))
        sources = sources.Concat(Directory.GetFiles(Path.Combine(folder, "src"), "*.DevDiag.cs", SearchOption.AllDirectories)).Distinct().ToArray();
    sources = sources.Where(p => !removedSources.Contains(p) &&
        (diagnosticsEnabled || !p.EndsWith(".DevDiag.cs", StringComparison.OrdinalIgnoreCase))).ToArray();
    if (sources.Any(p => ioConsumers.Contains(Path.GetFileNameWithoutExtension(p))) &&
        !sources.Contains(ioSource, StringComparer.OrdinalIgnoreCase))
        sources = sources.Append(ioSource).ToArray();
    var trees = sources.Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), parse, p)).ToList();
    if (coreProject && xml.Descendants().Any(e => e.Name.LocalName == "ImplicitUsings" && e.Value == "enable"))
        trees.Add(CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;", parse, "ImplicitUsings.g.cs"));
    var refs = new List<MetadataReference>();
    // A netstandard library (APIShared.Content) is consumed by .NET Framework mods: compile it against
    // the same Framework references, otherwise its System.Runtime identity cannot bind for consumers.
    bool netStandard = coreProject && xml.Descendants().Any(e => e.Name.LocalName == "TargetFramework" && e.Value.StartsWith("netstandard"));
    bool netCore = coreProject && !netStandard;
    string referenceFramework = netCore ? Directory.GetDirectories(@"C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref")
        .OrderByDescending(p => Version.Parse(Path.GetFileName(p))).SelectMany(p => Directory.GetDirectories(Path.Combine(p, "ref"))).First() : framework;
    var frameworkNames = xml.Descendants().Where(e => e.Name.LocalName == "Reference")
        .Select(e => ((string)e.Attribute("Include")).Split(',')[0]).Append("mscorlib").Append("System").Append("System.Core")
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
    foreach (var path in Directory.GetFiles(referenceFramework, "*.dll").Where(p => !p.Contains(".Thunk.") && !p.Contains(".Wrapper.") &&
        (netCore || frameworkNames.Contains(Path.GetFileNameWithoutExtension(p))))) refs.Add(MetadataReference.CreateFromFile(path));
    if (!netCore)
        foreach (var path in Directory.GetFiles(Path.Combine(framework, "Facades"), "*.dll")) refs.Add(MetadataReference.CreateFromFile(path));
    foreach (var entry in xml.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
    {
        var dependencyPath = Path.GetFullPath(Path.Combine(folder, (string)entry.Attribute("Include")));
        var dependencyName = XDocument.Load(dependencyPath).Descendants().First(e => e.Name.LocalName == "AssemblyName").Value;
        refs.Add(compilations[dependencyName].ToMetadataReference());
    }
    foreach (var entry in xml.Descendants().Where(e => e.Name.LocalName == "Reference"))
    {
        var include = ((string)entry.Attribute("Include")).Split(',')[0];
        var aliasesText = entry.Elements().FirstOrDefault(e => e.Name.LocalName == "Aliases")?.Value;
        var referenceProperties = string.IsNullOrWhiteSpace(aliasesText) ? MetadataReferenceProperties.Assembly :
            MetadataReferenceProperties.Assembly.WithAliases(aliasesText.Split(',').Select(a => a.Trim()));
        if (compilations.TryGetValue(include, out var dependency)) { refs.Add(dependency.ToMetadataReference(aliases: referenceProperties.Aliases)); continue; }
        var hint = entry.Elements().FirstOrDefault(e => e.Name.LocalName == "HintPath")?.Value;
        if (hint == null) continue;
        hint = Expand(hint);
        var resolved = Path.GetFullPath(Path.Combine(folder, hint));
        if (!File.Exists(resolved)) { Console.WriteLine("Missing reference: " + resolved); errors++; continue; }
        if (args.Contains("--real") && include == "Assembly-CSharp") resolved = Path.Combine(game, "Stronghold Crusader Definitive Edition_Data/Managed/Assembly-CSharp.dll");
        if (include == "SHCDESE" || include == "Assembly-CSharp") Console.WriteLine(name + " verified reference " + include + ": " + resolved);
        refs.Add(MetadataReference.CreateFromFile(resolved, referenceProperties));
    }
    var compilation = CSharpCompilation.Create(name, trees, refs.DistinctBy(r => r is CompilationReference c ? c.Compilation.AssemblyName : r.Display),
        new CSharpCompilationOptions(coreProject && xml.Descendants().Any(e => e.Name.LocalName == "OutputType" && e.Value == "Exe")
            ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
    compilations.Add(name, compilation);
    var diagnostics = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    Console.WriteLine(name + ": " + sources.Length + " sources, " + diagnostics.Length + " errors");
    foreach (var diagnostic in diagnostics) Console.WriteLine(diagnostic);
    errors += diagnostics.Length;
    if (usageReport != null && diagnostics.Length == 0 && name != "APIShared")
        usageReport.Add(compilation);
    if (name == "ThirdPartyMod.Examples" && diagnostics.Length == 0)
    {
        var settings = compilation.GetTypeByMetadataName("ThirdPartyMod.ExampleSettings");
        var publicMembers = new HashSet<string>();
        for (var type = settings; type != null; type = type.BaseType)
            foreach (var member in type.GetMembers().Where(m => m.DeclaredAccessibility == Accessibility.Public))
                publicMembers.Add(member.Name);
        var xaml = XDocument.Load(Path.Combine(folder, "Override/ScriptExtenderUI/APISharedExample.xaml"));
        foreach (var attribute in xaml.Descendants().Attributes())
        {
            var match = System.Text.RegularExpressions.Regex.Match(attribute.Value, @"^\{Binding\s+([^,}\s]+)");
            if (match.Success && !publicMembers.Contains(match.Groups[1].Value))
            {
                Console.WriteLine("Invalid public example XAML binding: " + match.Groups[1].Value);
                errors++;
            }
        }
        Console.WriteLine("Public example XAML bindings verified against compiled inherited contracts.");
    }
}
if (usageReport != null)
    usageReport.Write(Path.GetFullPath(Path.Combine(root, args[Array.IndexOf(args, "--api-usage-report") + 1])));
return errors == 0 ? 0 : 1;
