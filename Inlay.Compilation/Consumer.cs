using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Inlay;

public sealed class Consumer(string imports = "", params string[] references)
{
    static readonly Lazy<CSharpCompilation> Framework = new(() =>
    {
        var directory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var assemblies = Directory.EnumerateFiles(directory, "*.dll")
            .Where(p => Path.GetFileName(p).StartsWith("System.") && !p.EndsWith(".Native.dll"))
            .Select(p => MetadataReference.CreateFromFile(p));
        return CSharpCompilation.Create("Consumer", references: assemblies,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    });

    readonly CSharpCompilation baseline = Framework.Value.AddReferences(
        references.Select(path => MetadataReference.CreateFromFile(path)));

    public Consumer WithAspNetCore()
    {
        var paths = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var http = paths.FirstOrDefault(path => Path.GetFileName(path) == "Microsoft.AspNetCore.Http.Abstractions.dll")
            ?? throw new InvalidOperationException("Add Microsoft.AspNetCore.App to the runner.");
        var directory = Path.GetDirectoryName(http)!;
        var framework = paths.Where(path => Path.GetDirectoryName(path) == directory &&
            Path.GetFileName(path).StartsWith("Microsoft.", StringComparison.Ordinal));
        return new Consumer(imports, references.Concat(framework).Distinct().ToArray());
    }

    (SyntaxTree Tree, CSharpCompilation Compilation) Check(string body, params string[] expected)
    {
        var tree = CSharpSyntaxTree.ParseText($"{imports}\nclass Probe {{ void Run() {{\n{body}\n}} }}");
        var compilation = baseline.AddSyntaxTrees(tree);
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (!errors.Select(e => e.Id).Order().SequenceEqual(expected.Order()))
            throw new Exception($"Expected [{string.Join(", ",expected)}], got [{string.Join("; ",errors.Select(e => e.ToString()))}] for {body}");
        return (tree, compilation);
    }

    public void Compiles(string body) => Check(body);
    public void Rejects(string diagnostic, string body) => Check(body, diagnostic);

    public void Infers<T>(string expression)
    {
        var (tree, compilation) = Check($"var actual = {expression};");
        var declaration = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().First();
        var model = compilation.GetSemanticModel(tree);
        var actual = ((ILocalSymbol)model.GetDeclaredSymbol(declaration)!).Type;
        var expected = Resolve(compilation, typeof(T));
        if (!SymbolEqualityComparer.Default.Equals(actual, expected))
            throw new Exception($"Expected {expected}, inferred {actual} for {expression}");
    }

    static ITypeSymbol Resolve(CSharpCompilation compilation, Type type)
    {
        if (type.IsArray) return compilation.CreateArrayTypeSymbol(Resolve(compilation, type.GetElementType()!), type.GetArrayRank());
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        var symbol = compilation.GetTypeByMetadataName(definition.FullName!)
            ?? throw new Exception($"Missing or ambiguous reference for {definition}");
        return type.IsGenericType ? symbol.Construct(type.GenericTypeArguments.Select(t => Resolve(compilation,t)).ToArray()) : symbol;
    }
}
