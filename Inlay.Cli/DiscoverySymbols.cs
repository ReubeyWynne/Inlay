using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Inlay.Cli;

internal sealed class DiscoverySymbols
{
    internal sealed record Target(string Project, string Type, string Name, string Id);

    static readonly SymbolDisplayFormat Qualified = new(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);
    readonly Dictionary<(string Assembly, string Id), Target> symbols = [];
    readonly HashSet<Target> targets = [];

    public void Add(Owner owner, Compilation compilation)
    {
        var files = owner.Production.ToHashSet();
        bool Production(ISymbol symbol) => symbol.DeclaringSyntaxReferences.Any(r => files.Contains(r.SyntaxTree.FilePath));
        foreach (var type in compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type).OfType<INamedTypeSymbol>().Where(Production))
        {
            var name = type.ToDisplayString(Qualified);
            void Register(ISymbol symbol, string label)
            {
                if (symbol.GetDocumentationCommentId() is not { } id) return;
                var target = new Target(owner.Path, type.GetDocumentationCommentId()!, label, id);
                symbols[(compilation.Assembly.Name, id)] = target;
                targets.Add(target);
            }
            Register(type, name);
            foreach (var member in type.GetMembers())
                if (member is not INamedTypeSymbol && !member.IsImplicitlyDeclared && Production(member))
                    Register(member, name + "." + member.Name);
        }
    }

    public HashSet<Target> Resolve(string subject)
    {
        var matches = targets.Where(t => t.Id == subject || t.Name == subject || t.Name.EndsWith("." + subject, StringComparison.Ordinal)).ToHashSet();
        if (matches.Count == 0) throw new InvalidOperationException($"Unknown subject '{subject}'.");
        if (matches.Select(t => (t.Project, t.Type, t.Name)).Distinct().Count() > 1)
        {
            var options = matches.Select(t => $"{t.Id} ({Path.GetFileName(t.Project)})").Order(StringComparer.Ordinal);
            throw new InvalidOperationException($"Ambiguous subject '{subject}'. Specify a project or symbol ID: {string.Join(", ", options)}.");
        }
        return matches;
    }

    public Target? Companion(Owner owner, string path)
    {
        var stem = Path.GetFileName(path).Split('.')[0];
        var matches = targets.Where(t => t.Project == owner.Path && t.Id == t.Type &&
            (t.Name == stem || t.Name.EndsWith("." + stem, StringComparison.Ordinal))).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    Target? Lookup(ISymbol symbol)
    {
        symbol = (symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced : symbol).OriginalDefinition;
        return symbol.ContainingAssembly is { } assembly && symbol.GetDocumentationCommentId() is { } id
            ? symbols.GetValueOrDefault((assembly.Name, id)) : null;
    }

    public HashSet<Target> Associations(SemanticModel model, SyntaxNode node, IMethodSymbol? method, Target? companion)
    {
        var result = new HashSet<Target>();
        if (companion != null) result.Add(companion);
        if (method != null)
        {
            foreach (var attribute in method.GetAttributes().Concat(method.ContainingType.GetAttributes())
                         .Where(a => a.AttributeClass?.ToDisplayString() == "Inlay.VerifiesAttribute"))
            {
                if (attribute.ConstructorArguments.FirstOrDefault().Value is not INamedTypeSymbol type || Lookup(type) is not { } target)
                    throw new InvalidOperationException($"Cannot resolve [Verifies] on {method}.");
                result.Add(target);
                if (attribute.ConstructorArguments.ElementAtOrDefault(1).Value is string member)
                {
                    var members = type.OriginalDefinition.GetMembers(member).Select(Lookup).OfType<Target>().ToArray();
                    if (members.Length == 0) throw new InvalidOperationException($"Unknown [Verifies] member {type}.{member} on {method}.");
                    result.UnionWith(members);
                }
            }
        }

        foreach (var name in node.DescendantNodes(n => n is not AttributeListSyntax).OfType<SimpleNameSyntax>())
        {
            var symbol = GetAliasInfoIfIdentifier(model, name) ?? model.GetSymbolInfo(name).Symbol;
            if (symbol == null || Lookup(symbol) is not { } target) continue;
            result.Add(target);
            if (symbol.ContainingType != null && Lookup(symbol.ContainingType) is { } parent)
                result.Add(parent);
        }
        return result;
    }

    static ISymbol? GetAliasInfoIfIdentifier(SemanticModel model, SimpleNameSyntax name) =>
        name is IdentifierNameSyntax identifier ? model.GetAliasInfo(identifier)?.Target : null;
}
