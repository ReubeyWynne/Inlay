using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Inlay.Cli;

internal static class CheckDiscovery
{
    public static IndexData Collect(DiscoverySymbols symbols, Dictionary<Runner, Compilation> compilations,
        int depth = 0, Action<IndexedCheck, IMethodSymbol?, List<Evidence>, SemanticModel>? observe = null)
    {
        var subjects = symbols.Subjects;
        var ids = subjects.Index().ToDictionary(pair => pair.Item, pair => pair.Index);
        var checks = new List<IndexedCheck>();
        var tests = new List<Audit.Test>();
        foreach (var (runner, compilation) in compilations)
        {
            var files = runner.Files.ToHashSet();
            foreach (var tree in compilation.SyntaxTrees.Where(t => files.Contains(t.FilePath)))
            {
                var model = compilation.GetSemanticModel(tree);
                var companion = symbols.Companion(runner.Owner, tree.FilePath);
                var root = tree.GetRoot();
                void Record(SyntaxNode node, string type, string name, string kind, IMethodSymbol? method)
                {
                    List<Evidence>? evidence = observe == null ? null : [];
                    var targets = symbols.Associations(model, node, method, companion, evidence, depth);
                    var check = new IndexedCheck(runner.Path, type, name, tree.FilePath, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                        kind, targets.Select(t => ids[t]).ToArray())
                    {
                        EndLine = node.GetLocation().GetLineSpan().EndLinePosition.Line + 1,
                        Accepted = method == null ? [] : Audit.Accepted(method)
                    };
                    if (method != null) tests.Add(new(check, method, (MethodDeclarationSyntax)node, model));
                    checks.Add(check);
                    observe?.Invoke(check, method, evidence!, model);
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
        return new(subjects, checks.OrderBy(c => c.File, StringComparer.Ordinal).ThenBy(c => c.Line).ToArray(),
            Audit.Read(tests).OrderBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line).ToArray());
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
