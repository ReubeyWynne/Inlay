using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Inlay.Cli;

internal sealed record IndexInput(Runner Runner, Dictionary<string, string> Projects);

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class IndexAnalyzer : DiagnosticAnalyzer
{
    static readonly DiagnosticDescriptor Failure = new("INLAY210", "Cannot index checks", "{0}",
        "Inlay", DiagnosticSeverity.Error, isEnabledByDefault: true, customTags: [WellKnownDiagnosticTags.NotConfigurable]);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Failure];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationAction(Index);
    }

    static void Index(CompilationAnalysisContext context)
    {
        var options = context.Options;
        try
        {
            if (!options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.InlayIndexPath", out var path)
                || string.IsNullOrWhiteSpace(path))
                throw new InvalidOperationException("The compiler did not receive InlayIndexPath.");
            var file = options.AdditionalFiles.Single(f => Path.GetFileName(f.Path) == "inlay.runner.json");
            var input = JsonSerializer.Deserialize<IndexInput>(file.GetText(context.CancellationToken)!.ToString())!;
            var runner = input.Runner;
            var symbols = new DiscoverySymbols();
            if (runner.Mode == Mode.Source) symbols.Add(runner.Owner, context.Compilation);
            foreach (var assembly in context.Compilation.SourceModule.ReferencedAssemblySymbols)
                if (input.Projects.TryGetValue(assembly.Name, out var project))
                    symbols.AddReference(project, assembly);

            var index = CheckDiscovery.Collect(symbols, new() { [runner] = context.Compilation });
            context.CancellationToken.ThrowIfCancellationRequested();
            var temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(index));
                File.Move(temp, path, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            context.ReportDiagnostic(Diagnostic.Create(Failure, Location.None, e.Message));
        }
    }
}
