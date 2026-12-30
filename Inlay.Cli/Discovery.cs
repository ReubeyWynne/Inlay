using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace Inlay.Cli;

internal static class Discovery
{
    public static CheckIndex Scan(Workspace workspace, Runner[] runners, Inspection? inspection = null, int depth = 0)
    {
        using var session = MSBuildWorkspace.Create(new Dictionary<string, string> { ["Configuration"] = workspace.Configuration });
        var solution = Generation.DiscoverySolution(workspace, runners);
        Dotnet.Capture(workspace.Root, "restore", solution, $"-p:Configuration={workspace.Configuration}");
        session.OpenSolutionAsync(solution).GetAwaiter().GetResult();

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
            if (owner != null)
            {
                symbols.Add(owner, compilation);
                if (runner == null) inspection?.Production(owner, compilation);
            }
        }

        var data = CheckDiscovery.Collect(symbols, compilations, depth, inspection == null ? null : inspection.Record);
        return new CheckIndex(data.Subjects, data.Checks) { Findings = data.Findings }.WithExternal(runners);
    }
}
