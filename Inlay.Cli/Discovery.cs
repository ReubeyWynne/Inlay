using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.MSBuild;

namespace Inlay.Cli;

internal static class Discovery
{
    public static Check[] Find(Workspace workspace, Runner[] runners, string? subject, bool noBuild)
    {
        using var session = MSBuildWorkspace.Create(new Dictionary<string, string> { ["Configuration"] = workspace.Configuration });
        if (noBuild)
        {
            session.LoadMetadataForReferencedProjects = true;
            foreach (var owner in runners.Select(r => r.Owner).Distinct())
                if (!session.CurrentSolution.Projects.Any(p => p.FilePath == owner.Path))
                    session.OpenProjectAsync(owner.Path).GetAwaiter().GetResult();
            foreach (var runner in runners)
                session.OpenProjectAsync(runner.Path).GetAwaiter().GetResult();
        }
        else
        {
            var solution = Generation.DiscoverySolution(workspace, runners);
            Dotnet.Capture(workspace.Root, "restore", solution, $"-p:Configuration={workspace.Configuration}");
            session.OpenSolutionAsync(solution).GetAwaiter().GetResult();
        }

        var errors = session.Diagnostics.Where(d => d.Kind == WorkspaceDiagnosticKind.Failure).ToArray();
        if (errors.Length > 0)
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(d => d.Message)));

        var symbols = new DiscoverySymbols();
        var compilations = new Dictionary<Runner, Compilation>();
        foreach (var project in session.CurrentSolution.Projects)
        {
            var runner = runners.FirstOrDefault(r => r.Path == project.FilePath);
            var owner = runner?.Mode == Mode.Source ? runner.Owner : workspace.Owners.FirstOrDefault(o => o.Path == project.FilePath);
            if (runner is null && owner is null) continue;
            var compilation = project.GetCompilationAsync().GetAwaiter().GetResult()
                ?? throw new InvalidOperationException($"Cannot analyse {project.FilePath}.");
            if (runner != null) compilations.Add(runner, compilation);
            if (owner != null) symbols.Add(owner, compilation);
        }

        var selected = subject == null ? null : symbols.Resolve(subject);
        var checks = new List<Check>();
        foreach (var runner in runners)
        {
            var compilation = compilations[runner];
            var files = runner.Files.ToHashSet();
            foreach (var tree in compilation.SyntaxTrees.Where(t => files.Contains(t.FilePath)))
            {
                var model = compilation.GetSemanticModel(tree);
                var companion = symbols.Companion(runner.Owner, tree.FilePath);
                var root = tree.GetRoot();
                void Record(SyntaxNode node, string type, string name, string kind, IMethodSymbol? method)
                {
                    var targets = symbols.Associations(model, node, method, companion);
                    if (selected != null && !selected.Overlaps(targets)) return;
                    checks.Add(new Check(runner, type, name, tree.FilePath, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                        kind, targets.Select(t => t.Name).Distinct().Order(StringComparer.Ordinal).ToArray()));
                }

                if (runner.Mode == Mode.Contract)
                {
                    Record(root, runner.Owner.Name, Path.GetFileName(tree.FilePath), "contract", null);
                    continue;
                }

                foreach (var node in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(node) is not IMethodSymbol method || method.DeclaredAccessibility == Accessibility.Private) continue;
                    if (Kind(method, runner.Framework) is { } kind)
                        Record(node, RuntimeName(method.ContainingType), method.Name, kind, method);
                }
            }
        }
        if (subject != null && checks.Count == 0)
            throw new InvalidOperationException($"No matching checks for {subject}.");
        return checks.OrderBy(c => c.File, StringComparer.Ordinal).ThenBy(c => c.Line).ToArray();
    }

    static string RuntimeName(INamedTypeSymbol type) => type.ContainingType is { } parent
        ? RuntimeName(parent) + "+" + type.MetadataName
        : type.ContainingNamespace.IsGlobalNamespace ? type.MetadataName : type.ContainingNamespace + "." + type.MetadataName;

    static string? Kind(IMethodSymbol method, string framework)
    {
        var test = false;
        var property = false;
        foreach (var attribute in method.GetAttributes())
            for (var type = attribute.AttributeClass; type != null; type = type.BaseType)
            {
                var name = type.ToDisplayString();
                test |= framework switch
                {
                    "xunit" => name is "Xunit.FactAttribute" or "Xunit.TheoryAttribute",
                    "nunit" => name is "NUnit.Framework.TestAttribute" or "NUnit.Framework.TestCaseAttribute"
                        or "NUnit.Framework.TestCaseSourceAttribute" or "NUnit.Framework.TheoryAttribute",
                    "tunit" => name == "TUnit.Core.TestAttribute",
                    _ => false
                };
                property |= name == "Inlay.ForAllAttribute";
            }
        return !test ? null : property ? "property" : "example";
    }
}
