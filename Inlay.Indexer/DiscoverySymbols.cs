using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Inlay.Cli;

internal sealed record Evidence(Subject Subject, string Association, Location Location, string? Via = null);

internal sealed class DiscoverySymbols
{
    static readonly SymbolDisplayFormat Qualified = new(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);
    readonly Dictionary<(string Assembly, string Id), Subject> symbols = [];
    readonly HashSet<Subject> targets = [];

    public void Add(Owner owner, Compilation compilation)
    {
        var files = owner.Production.ToHashSet();
        bool Production(ISymbol symbol) => symbol.DeclaringSyntaxReferences.Any(r => files.Contains(r.SyntaxTree.FilePath));
        RegisterTypes(owner.Path, compilation.Assembly.Name,
            compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type).OfType<INamedTypeSymbol>(), Production);
    }

    public void AddReference(string project, IAssemblySymbol assembly)
    {
        RegisterTypes(project, assembly.Name, Types(assembly.GlobalNamespace), s => s.CanBeReferencedByName || s is INamedTypeSymbol { IsExtension: true });

        static IEnumerable<INamedTypeSymbol> Types(INamespaceOrTypeSymbol parent)
        {
            foreach (var child in parent.GetMembers().OfType<INamespaceOrTypeSymbol>())
            {
                if (child is INamedTypeSymbol type) yield return type;
                foreach (var nested in Types(child)) yield return nested;
            }
        }
    }

    void RegisterTypes(string project, string assembly, IEnumerable<INamedTypeSymbol> types, Func<ISymbol, bool> include)
    {
        foreach (var type in types.Where(t => include(t)))
        {
            var name = type.ToDisplayString(Qualified);
            void Register(ISymbol symbol, string label)
            {
                if (symbol.GetDocumentationCommentId() is not { } id) return;
                var target = new Subject(project, type.GetDocumentationCommentId()!, label, id);
                symbols[(assembly, id)] = target;
                targets.Add(target);
            }
            Register(type, name);
            foreach (var member in type.GetMembers())
                if (member is not INamedTypeSymbol && !member.IsImplicitlyDeclared && include(member))
                    Register(member, name + "." + member.Name);
        }
    }

    public Subject[] Subjects => [.. targets];

    public Subject? Companion(Owner owner, string path)
    {
        var stem = Path.GetFileName(path).Split('.')[0];
        var matches = targets.Where(t => t.Project == owner.Path && t.Id == t.Type &&
            (t.Name == stem || t.Name.EndsWith("." + stem, StringComparison.Ordinal))).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    Subject? Lookup(ISymbol symbol)
    {
        symbol = (symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced : symbol).OriginalDefinition;
        return symbol.ContainingAssembly is { } assembly && symbol.GetDocumentationCommentId() is { } id
            ? symbols.GetValueOrDefault((assembly.Name, id)) : null;
    }

    public HashSet<Subject> Associations(SemanticModel model, SyntaxNode node, IMethodSymbol? method, Subject? companion,
        List<Evidence>? evidence = null, int depth = 0)
    {
        var result = new HashSet<Subject>();
        void Add(Subject subject, string association, SyntaxNode source, string? via = null)
        {
            result.Add(subject);
            evidence?.Add(new(subject, association, source.GetLocation(), via));
        }

        if (companion != null) Add(companion, "companion", node);
        if (method != null)
        {
            foreach (var attribute in method.GetAttributes().Concat(method.ContainingType.GetAttributes())
                         .Where(a => a.AttributeClass?.ToDisplayString() == "Inlay.VerifiesAttribute"))
            {
                if (attribute.ConstructorArguments.FirstOrDefault().Value is not INamedTypeSymbol type || Lookup(type) is not { } target)
                    throw new InvalidOperationException($"Cannot resolve [Verifies] on {method}.");
                var source = attribute.ApplicationSyntaxReference?.GetSyntax() ?? node;
                Add(target, "explicit", source);
                if (attribute.ConstructorArguments.ElementAtOrDefault(1).Value is string member)
                {
                    var members = type.OriginalDefinition.GetMembers(member).Select(Lookup).OfType<Subject>().ToArray();
                    if (members.Length == 0) throw new InvalidOperationException($"Unknown [Verifies] member {type}.{member} on {method}.");
                    foreach (var match in members) Add(match, "explicit", source);
                }
                else
                {
                    foreach (var symbol in type.OriginalDefinition.GetMembers())
                        if (symbol is IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol &&
                            Lookup(symbol) is { } memberTarget)
                            Add(memberTarget, "explicit-type", source, target.Name);
                }
            }
        }

        References(model, node, null);
        if (depth > 0) FollowHelpers();
        return result;

        void References(SemanticModel semantic, SyntaxNode body, string? via)
        {
            foreach (var name in body.DescendantNodes(n => n is not AttributeListSyntax).OfType<SimpleNameSyntax>())
            {
                var symbol = GetAliasInfoIfIdentifier(semantic, name) ?? semantic.GetSymbolInfo(name).Symbol;
                if (symbol == null || Lookup(symbol) is not { } target) continue;
                var kind = via == null ? "direct" : "helper";
                Add(target, kind, name, via);
                if (symbol.ContainingType != null && Lookup(symbol.ContainingType) is { } parent)
                    Add(parent, kind, name, via);
            }
        }

        void FollowHelpers()
        {
            var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            if (method != null) visited.Add(method.OriginalDefinition);
            var queue = new Queue<(SemanticModel Model, SyntaxNode Body, int Level)>();
            queue.Enqueue((model, node, 0));
            while (queue.TryDequeue(out var current))
            {
                foreach (var call in current.Body.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (current.Model.GetSymbolInfo(call).Symbol is not IMethodSymbol called) continue;
                    var helper = (called.ReducedFrom ?? called).OriginalDefinition;
                    if (!visited.Add(helper) || Lookup(helper) != null ||
                        !SymbolEqualityComparer.Default.Equals(helper.ContainingAssembly, model.Compilation.Assembly)) continue;
                    foreach (var declaration in helper.DeclaringSyntaxReferences)
                    {
                        var body = declaration.GetSyntax();
                        var semantic = model.Compilation.GetSemanticModel(body.SyntaxTree);
                        References(semantic, body, helper.ToDisplayString());
                        if (current.Level + 1 < depth) queue.Enqueue((semantic, body, current.Level + 1));
                    }
                }
            }
        }
    }

    static ISymbol? GetAliasInfoIfIdentifier(SemanticModel model, SimpleNameSyntax name) =>
        name is IdentifierNameSyntax identifier ? model.GetAliasInfo(identifier)?.Target : null;
}
