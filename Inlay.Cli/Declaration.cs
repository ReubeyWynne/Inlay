using System.IO.Enumeration;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Json.Serialization;

namespace Inlay.Cli;

internal sealed record Gap(string Key, string Subject, string File, int Line, string Reason);
internal sealed record Declaration([property: JsonIgnore] string ProjectPath, string ProjectFile, string Project, string Namespace,
    string Id, string TypeId, string Name, string Signature, string File, int Line, int EndLine, string Access, bool Trivial)
{
    public static IEnumerable<Declaration> Read(Owner owner, Compilation compilation, string root)
    {
        var files = owner.Production.ToHashSet();
        foreach (var type in compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type).OfType<INamedTypeSymbol>())
        {
            if (type.GetDocumentationCommentId() is not { } typeId) continue;
            foreach (var symbol in type.GetMembers().Prepend(type))
            {
                if (symbol.IsImplicitlyDeclared || symbol.GetDocumentationCommentId() is not { } id ||
                    symbol is not (IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol) && !ReferenceEquals(symbol, type)) continue;
                var source = symbol.DeclaringSyntaxReferences.FirstOrDefault(r => files.Contains(r.SyntaxTree.FilePath));
                if (source == null || source.SyntaxTree.FilePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
                    source.SyntaxTree.FilePath.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase) ||
                    symbol.GetAttributes().Any(a => a.AttributeClass?.Name == "GeneratedCodeAttribute")) continue;
                var trivial = source.GetSyntax() switch
                {
                    ParameterSyntax => true,
                    RecordDeclarationSyntax { ParameterList.Parameters.Count: 1, Members.Count: 0 }
                        when type.DeclaringSyntaxReferences.Length == 1 => true,
                    PropertyDeclarationSyntax { AccessorList: { } list } => list.Accessors.All(a => a.Body == null && a.ExpressionBody == null),
                    MethodDeclarationSyntax { Body.Statements.Count: 0 } => true,
                    _ => false
                };
                var access = "public";
                for (var item = symbol; item != null; item = item.ContainingType)
                {
                    if (item.DeclaredAccessibility is Accessibility.Private or Accessibility.ProtectedAndInternal) { access = "all"; break; }
                    if (item.DeclaredAccessibility == Accessibility.Internal) access = "internal";
                }
                var span = source.SyntaxTree.GetLineSpan(source.Span);
                yield return new(owner.Path, Path.GetRelativePath(root, owner.Path).Replace('\\', '/'), owner.Name, type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString(),
                    id, typeId, typeId[2..] + (ReferenceEquals(symbol, type) ? "" : "." + symbol.Name), symbol.ToDisplayString(),
                    Path.GetRelativePath(root, source.SyntaxTree.FilePath).Replace('\\', '/'),
                    span.StartLinePosition.Line + 1, span.EndLinePosition.Line + 1, access, trivial);
            }
        }
    }

    public static Gap[] Gaps(Declaration[] declarations, IEnumerable<Behaviour> checks, string access, string[] exclusions)
    {
        var links = checks.SelectMany(c => c.Associations).ToLookup(a => (a.Project, a.Id));
        var gaps = new List<Gap>();
        foreach (var declaration in declarations)
        {
            if (declaration.Trivial || access == "public" && declaration.Access != "public" ||
                access == "internal" && declaration.Access == "all") continue;
            if (exclusions.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, declaration.Name, false) ||
                FileSystemName.MatchesSimpleExpression(pattern, declaration.TypeId.AsSpan(2), false))) continue;
            var evidence = links[(declaration.ProjectFile, declaration.Id)];
            if (evidence.Any(a => a.Association is "direct" or "explicit" or "explicit-type")) continue;
            var reason = evidence.Any(a => a.Association == "helper") ? "Indirect references only" :
                evidence.Any() ? "Companion association only" : "No associated checks";
            gaps.Add(new(declaration.ProjectFile + ":" + declaration.Id, declaration.Name, declaration.File, declaration.Line, reason));
        }
        return [.. gaps];
    }
}
