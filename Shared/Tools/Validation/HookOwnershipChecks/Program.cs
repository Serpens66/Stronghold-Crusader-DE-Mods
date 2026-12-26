using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Source preflight. Only follow statically identifiable patch sinks. Native
// registration still has to check the actual live bytes and dynamic ranges.
class Program
{
    static readonly HashSet<string> Shared = new(StringComparer.Ordinal)
    {
        "FRONT_Multiplayer.Update", "FRONT_Multiplayer.StartSkirmishGame",
        "FRONT_Multiplayer.ButtonClicked", "FRONT_Multiplayer_AISettings.ButtonClicked",
        "EngineInterface.PlaceMapperItem", "EngineInterface.StartMapperItem", "EngineInterface.run",
        "EngineInterface.SaveSaveGame", "EditorDirector.preDLLCallActions", "EditorDirector.Update",
        "EditorDirector.updateLeftMouseStateForEngine", "EditorDirector.SetEditorPlayerID",
        "CameraControls2D.Update", "MainViewModel.InBuildingGameAction", "MainViewModel.setUpInbuilding",
        "MainViewModel.ButtonBuySell", "HUD_Troops.SetupSelectedTroops", "GameMap.addUpdateFly",
        "Director.MyFixedUpdate", "Director.forceEarlyEngine", "Director.UpdateMultiplayer", "Director.startSimThread"
    };
    record Site(string Owner, string Source, string Target, long Start = 0, long End = 0);
    readonly List<Site> sites = new()
    {
        new("APIShared", "MovementCadence", null, 0x184203, 0x18421A),
        new("APIShared", "Tanner", null, 0x13EF38, 0x13EF48),
        new("APIShared", "GateRouting", null, 0x185D55, 0x185D69),
        new("APIShared", "VisibleMap", null, 0x41D60, 0x41D6A)
    };

    static string Simple(SyntaxNode node) => node.ToString().Split('.').Last();
    static string Name(ExpressionSyntax node) => node switch
    {
        LiteralExpressionSyntax s => s.Token.ValueText,
        InvocationExpressionSyntax n when n.Expression.ToString() == "nameof" => Simple(n.ArgumentList.Arguments[0].Expression),
        _ => null
    };
    static string Target(ExpressionSyntax[] args)
    {
        for (int i = 1; i < args.Length; i++)
            if (args[i-1] is TypeOfExpressionSyntax type && Name(args[i]) is string name)
                return Simple(type.Type) + "." + name;
        return null;
    }

    void Scan(string owner, string file, string code)
    {
        if (!new[]{"Patch","Hook","Detour","AddSite","NativeSiteSpan","FromAddress"}.Any(code.Contains)) return;
        var root = CSharpSyntaxTree.ParseText(code).GetRoot();
        foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
        {
            foreach (var attr in type.AttributeLists.SelectMany(list => list.Attributes))
                if (Simple(attr.Name) == "HarmonyPatch" && attr.ArgumentList != null &&
                    Target(attr.ArgumentList.Arguments.Select(x => x.Expression).ToArray()) is string annotatedTarget)
                    sites.Add(new(owner, file + ":" + (attr.GetLocation().GetLineSpan().StartLinePosition.Line + 1), annotatedTarget));
            var fields = type.Members.OfType<FieldDeclarationSyntax>().SelectMany(f => f.Declaration.Variables);
            foreach (var member in type.Members.Where(m => m is not TypeDeclarationSyntax))
            {
                var nodes = member.DescendantNodes().ToArray();
                var declarations = fields.Concat(nodes.OfType<VariableDeclaratorSyntax>()).Distinct().ToArray();
                var vars = declarations.Where(v => v.Initializer != null)
                    .Select(v => (Key: v.Identifier.ValueText, Value: v.Initializer.Value))
                    .Concat(nodes.OfType<AssignmentExpressionSyntax>()
                        .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
                            (a.Left is IdentifierNameSyntax || a.Left is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax }))
                        .Select(a => (Key: Simple(a.Left), Value: a.Right)))
                    .Where(pair => !pair.Value.IsKind(SyntaxKind.NullLiteralExpression))
                    .ToLookup(pair => pair.Key, pair => pair.Value);

                // Target-typed new has no explicit type on the creation expression.
                // Recover it from a local/field declaration or a direct assignment.
                TypeSyntax CreationType(BaseObjectCreationExpressionSyntax creation)
                {
                    if (creation is ObjectCreationExpressionSyntax named) return named.Type;
                    if (creation.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax d } })
                        return d.Type;
                    if (creation.Parent is AssignmentExpressionSyntax assignment && assignment.Right == creation)
                    {
                        var matching = declarations.Where(v => v.Identifier.ValueText == Simple(assignment.Left))
                            .Select(v => ((VariableDeclarationSyntax)v.Parent).Type).ToArray();
                        if (matching.Length == 1) return matching[0];
                    }
                    return null;
                }
                ExpressionSyntax Resolve(ExpressionSyntax e)
                {
                    for (int i = 0; i < 6 && e is IdentifierNameSyntax id; i++)
                    {
                        var candidates = vars[id.Identifier.ValueText].Where(x => x.SpanStart < id.SpanStart ||
                            x.Ancestors().OfType<FieldDeclarationSyntax>().Any()).ToArray();
                        if (candidates.Length != 1) break;
                        e = candidates[0];
                    }
                    return e;
                }
                string Method(ExpressionSyntax e)
                {
                    if (Resolve(e) is not InvocationExpressionSyntax call) return null;
                    var a = call.ArgumentList.Arguments.Select(x => x.Expression).ToArray();
                    if (call.Expression is MemberAccessExpressionSyntax { Expression: TypeOfExpressionSyntax t } m &&
                        m.Name.Identifier.Text == "GetMethod" && a.Length > 0 && Name(a[0]) is string n)
                        return Simple(t.Type) + "." + n;
                    if (type.Identifier.Text == "ExtendedDataRuntime" && Simple(call.Expression) == "RequireMethod" &&
                        a.Length > 0 && Name(a[0]) is string lobbyMethod) return "FRONT_Multiplayer." + lobbyMethod;
                    return Target(a);
                }
                long? Value(ExpressionSyntax e, int depth = 0)
                {
                    if (depth > 10 || e == null) return null;
                    long? Next(ExpressionSyntax x) => Value(x, depth + 1);
                    return Resolve(e) switch
                    {
                        LiteralExpressionSyntax l when l.IsKind(SyntaxKind.NumericLiteralExpression) => Convert.ToInt64(l.Token.Value),
                        ParenthesizedExpressionSyntax p => Next(p.Expression),
                        CastExpressionSyntax c => Next(c.Expression),
                        CheckedExpressionSyntax c => Next(c.Expression),
                        IdentifierNameSyntax id when id.Identifier.Text is "imageBase" or "libraryBase" or "libraryHandle" => 0,
                        BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) => Next(b.Left) + Next(b.Right),
                        MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax i } m
                            when m.Name.Identifier.Text == "Rva" && Simple(i.Expression) == "ResolveUnique" &&
                                i.ArgumentList.Arguments.Count >= 3 => Next(i.ArgumentList.Arguments[2].Expression),
                        _ => null
                    };
                }
                foreach (var node in nodes)
                {
                    if (node is not (AttributeSyntax or InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax)) continue;
                    string location = file + ":" + (node.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                    if (node is AttributeSyntax attr && Simple(attr.Name) == "HarmonyPatch" && attr.ArgumentList != null &&
                        Target(attr.ArgumentList.Arguments.Select(x => x.Expression).ToArray()) is string annotated)
                        sites.Add(new(owner, location, annotated));
                    if (node is not InvocationExpressionSyntax && node is not BaseObjectCreationExpressionSyntax) continue;
                    var call = node as InvocationExpressionSyntax;
                    var ctor = node as BaseObjectCreationExpressionSyntax;
                    var args = call?.ArgumentList ?? ctor?.ArgumentList;
                    if (args == null || args.Arguments.Count == 0) continue;
                    var callee = call?.Expression ?? CreationType(ctor);
                    if (callee == null) continue;
                    string name = Simple(callee);
                    var a = args.Arguments.Select(x => x.Expression).ToArray();
                    if (name is "Hook" or "ILHook" or "Detour" or "Patch" or "InstallHook" or "PatchMethod" ||
                        name.StartsWith("Hook<", StringComparison.Ordinal) ||
                        name == "Install" && call?.Expression is MemberAccessExpressionSyntax receiver &&
                        Simple(receiver.Expression).EndsWith("Hook", StringComparison.Ordinal))
                    {
                        string target = Method(a[0]) ?? Target(a);
                        if (target != null) sites.Add(new(owner, location, target));
                    }
                    if (name == "NativeSiteSpan" && a.Any(x => Simple(x) == "CallOnly")) continue;
                    int index = name switch { "AddSite" => 1, "NativeSiteSpan" or "FromAddress" => 0, _ => -1 };
                    if (index < 0 || a.Length <= index || Value(a[index]) is not long start || start <= 0) continue;
                    long length = name != "FromAddress" && a.Length > index+1 ? Value(a[index+1]) ?? 1 : 1;
                    if (name == "FromAddress" && node.Parent?.Parent?.Parent is InvocationExpressionSyntax install)
                    {
                        var size = install.ArgumentList.Arguments.FirstOrDefault(x => x.NameColon?.Name.Identifier.Text == "hookSize");
                        length = Value(size?.Expression) ?? 1;
                    }
                    sites.Add(new(owner, location, null, start, start + length));
                }
            }
        }
    }

    IEnumerable<string> Errors(string scope)
    {
        for (int i = 0; i < sites.Count; i++)
        {
            Site a = sites[i];
            if (a.Target != null && Shared.Contains(a.Target) && (scope == "" || scope == a.Owner))
                yield return $"{a.Source} uses private hook on {a.Target}. Register through APIShared.";
            for (int j = 0; j < i; j++)
            {
                Site b = sites[j];
                if (a.Owner == b.Owner || scope != "" && a.Owner != scope && b.Owner != scope) continue;
                if (a.Target != null ? a.Target == b.Target : b.Target == null && a.Start < b.End && b.Start < a.End)
                    yield return $"{a.Source} and {b.Source} share {a.Target ?? $"RVA 0x{Math.Max(a.Start,b.Start):X}"}.";
            }
        }
    }
    static int Main(string[] args)
    {
        var test = new Program();
        test.Scan("A","a", @"class A { void F() { var x = typeof(CameraControls2D).GetMethod(""Update""); new Hook(x,h);
          h.Patch(AccessTools.Method(typeof(Other),nameof(Other.F))); var y = typeof(EditorDirector).GetMethod(""Update"");
          new NativeSiteSpan(0x13EF38,1,NativeSiteMode.CallOnly); g.AddSite(memory,0x13EF28,16,h); } }");
        test.Scan("B","b", @"class B { const int Rva = 0x13EF30; void F() { new Hook(typeof(Other).GetMethod(""F""),h);
          var address = ResolveUnique(memory,p,Rva,true).Rva; g.AddSite(memory,address+7,2,h); } }");
        if (test.Errors("A").Count()!=3 || test.Errors("B").Count()!=3 || test.Errors("").Count()!=4)
            throw new Exception("Hook ownership fixtures failed");
        var spans = new Program();
        spans.Scan("C", "c", @"[HarmonyPatch(typeof(EngineInterface), nameof(EngineInterface.run))]
            class C { void F() { tx.AddInline(h,HookTarget.FromAddress(libraryBase+0x184200),emit,hookSize:4);
                tx.AddInline(h,HookTarget.FromAddress(libraryBase+0x13EF48),emit,hookSize:16); } }");
        if (spans.Errors("").Count() != 2) throw new Exception("Hook interval or Harmony attribute fixture failed");
        var lobby = new Program();
        lobby.Scan("D", "d", @"class D { void F() {
            new Hook(typeof(FRONT_Multiplayer).GetMethod(""Update""), h);
            InstallHook(typeof(FRONT_Multiplayer).GetMethod(""StartSkirmishGame""), h);
            new Hook(FindMethod(typeof(FRONT_Multiplayer), ""ButtonClicked""), h);
            var ai = typeof(FRONT_Multiplayer_AISettings).GetMethod(""ButtonClicked"");
            new Hook(ai, h);
        } }");
        if (lobby.Errors("").Count() != 4) throw new Exception("Private lobby hook fixture failed");
        var inferred = new Program();
        inferred.Scan("E", "e", @"class E { Hook field; void F() {
            MethodInfo target = null;
            target = typeof(FRONT_Multiplayer).GetMethod(""Update"");
            new Hook(target, h);
            Hook second = new(typeof(FRONT_Multiplayer).GetMethod(""ButtonClicked""), h);
            this.field = new(target, h);
            var unused = typeof(FRONT_Multiplayer).GetMethod(""StartSkirmishGame"");
            Other harmless = new(unused, h);
        } }");
        if (inferred.Errors("").Count() != 3) throw new Exception("Assigned target or implicit construction fixture failed");
        var check = new Program();
        var root = Path.GetFullPath(args[0]);
        foreach (var dir in Directory.EnumerateDirectories(root).Order())
        {
            string owner = Path.GetFileName(dir);
            if (owner is "VanillaQoL" or "APIShared" or "shcde-script-extender" || !Directory.Exists(Path.Combine(dir,"src"))
                || !Directory.EnumerateFiles(dir,"*.csproj").Any()) continue;
            foreach (var file in Directory.EnumerateFiles(Path.Combine(dir,"src"),"*.cs",SearchOption.AllDirectories).Order())
                check.Scan(owner, Path.GetRelativePath(root,file), File.ReadAllText(file));
        }
        var errors = check.Errors(args.Length > 1 ? args[1] : "").ToList();
        // Internal services must also go through LobbyHooks. Branch builds may select
        // a separate API source tree, or provide only the compiled SDK.
        var api = Environment.GetEnvironmentVariable("SHCDE_BRANCH_API_ROOT");
        var source = Path.Combine(string.IsNullOrWhiteSpace(api) ? Path.Combine(root, "APIShared") : api, "src");
        if (Directory.Exists(source))
        {
            var internalCheck = new Program();
            foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
            {
                string code = File.ReadAllText(file);
                if (code.Contains("FRONT_Multiplayer") && Path.GetRelativePath(source, file) != Path.Combine("Core","Events","LobbyHooks.cs"))
                    internalCheck.Scan("APIShared", Path.GetRelativePath(source, file), code);
            }
            foreach (var site in internalCheck.sites)
                if (site.Target != null && site.Target.StartsWith("FRONT_Multiplayer", StringComparison.Ordinal) && Shared.Contains(site.Target))
                    errors.Add($"{site.Source} uses private hook on {site.Target}. Register through LobbyHooks.");
        }
        foreach (string error in errors) Console.Error.WriteLine(error);
        Console.WriteLine($"Hook ownership checks: {check.sites.Count} sites, {errors.Count} conflicts.");
        return errors.Count == 0 ? 0 : 1;
    }
}
