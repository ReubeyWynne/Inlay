using System.IO.Enumeration;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Json.Serialization;

namespace Inlay.Cli;

internal sealed record Gap(string Key, string Subject, string File, int Line, string Reason);
internal sealed record Declaration([property: JsonIgnore] string ProjectPath, string ProjectFile, string Project, string Namespace,
    string Id, string TypeId, string Name, string Signature, string File, int Line, int EndLine, string Access, bool Trivial)
{
    public static IEnumerable<Declaration> Read(Owner owner, Compilation compilation, string root, bool skipImplementations)
    {
        var files = owner.Production.ToHashSet();
        foreach (var type in compilation.GetSymbolsWithName(_ => true, SymbolFilter.Type).OfType<INamedTypeSymbol>())
        {
            if (type.GetDocumentationCommentId() is not { } typeId) continue;
            var implementations = skipImplementations
                ? type.AllInterfaces.SelectMany(i => i.GetMembers()).Select(type.FindImplementationForInterfaceMember)
                    .ToHashSet(SymbolEqualityComparer.Default)
                : null;
            foreach (var symbol in type.GetMembers().Prepend(type))
            {
                if (symbol.IsImplicitlyDeclared || symbol.GetDocumentationCommentId() is not { } id ||
                    symbol is not (IMethodSymbol { MethodKind: MethodKind.Ordinary } or IPropertySymbol) && !ReferenceEquals(symbol, type)) continue;
                if (skipImplementations && (symbol.IsOverride || implementations!.Contains(symbol))) continue;
                var source = symbol.DeclaringSyntaxReferences.FirstOrDefault(r => files.Contains(r.SyntaxTree.FilePath));
                if (source == null || source.SyntaxTree.FilePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
                    source.SyntaxTree.FilePath.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase) ||
                    symbol.GetAttributes().Any(a => a.AttributeClass?.Name == "GeneratedCodeAttribute")) continue;
                var trivial = source.GetSyntax() switch
                {
                    ParameterSyntax => true,
                    RecordDeclarationSyntax { Members.Count: 0 }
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

    public static (Gap[] Gaps, int TypeOnlyCount) Gaps(Declaration[] declarations, IEnumerable<Behaviour> checks,
        Command command, Owner[] owners)
    {
        var links = checks.SelectMany(c => c.Associations).ToLookup(a => (a.Project, a.Id));
        var exclusions = owners.ToDictionary(o => o.Path, o => o.Get("InlayGapExclusions", "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(command.GapExclusions).ToArray());
        var gaps = new List<Gap>();
        var typeOnlyCount = 0;
        foreach (var declaration in declarations)
        {
            if (declaration.Trivial || command.Access == "public" && declaration.Access != "public" ||
                command.Access == "internal" && declaration.Access == "all") continue;
            if (exclusions[declaration.ProjectPath].Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, declaration.Name, false) ||
                FileSystemName.MatchesSimpleExpression(pattern, declaration.TypeId.AsSpan(2), false))) continue;
            var evidence = links[(declaration.ProjectFile, declaration.Id)];
            if (evidence.Any(a => a.Association is "direct" or "explicit")) continue;
            var typeOnly = evidence.Any(a => a.Association == "explicit-type");
            if (typeOnly)
            {
                typeOnlyCount++;
                if (!command.Strict) continue;
            }
            var reason = typeOnly ? "Type-level verification only" : evidence.Any(a => a.Association == "helper") ? "Indirect references only" :
                evidence.Any() ? "Companion association only" : "No associated checks";
            gaps.Add(new(declaration.ProjectFile + ":" + declaration.Id, declaration.Name, declaration.File, declaration.Line, reason));
        }
        return ([.. gaps], typeOnlyCount);
    }
}
