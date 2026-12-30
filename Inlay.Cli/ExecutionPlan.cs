using System.Text.Json.Serialization;

namespace Inlay.Cli;

internal sealed record Step(string[] Arguments, string Executable = "dotnet", string? WorkingDirectory = null,
    string? Framework = null)
{
    [JsonIgnore] public string? File { get; init; }
    [JsonIgnore] public string? Owner { get; init; }

    /// <summary>
    /// Runs the step. A test step writes its reports to the directory. A quiet step that passes prints only its warnings
    /// or its totals, and a step that fails prints everything.
    /// </summary>
    public (int Status, Outcome[] Outcomes) Run(string root, string reports, bool verbose)
    {
        if (Framework != null) return JavaScript.Run(this, verbose);
        var test = Arguments[0] == "test";
        if (test && Results.OwnsReport(Arguments)) return (Dotnet.Run(root, Arguments, live: true).Status, []);
        if (!verbose) Console.WriteLine($"{(test ? "Testing" : "Building")} {Target}");
        if (test) Directory.CreateDirectory(reports);
        var (status, lines) = Dotnet.Run(root, Arguments, verbose, test ? reports : null);
        var outcomes = test ? Results.Read(Directory.GetFiles(reports, "*.trx")) : [];
        if (status != 0 || test && outcomes.Length == 0) Child.Write(lines);
        else if (!verbose) Child.Write(test ? Results.Totals(outcomes) : Child.Warnings(lines));
        return (status, outcomes);
    }

    string Target => Path.GetFileNameWithoutExtension(Arguments.First(a => a.EndsWith("proj") || a.EndsWith(".slnx")));
}

internal sealed record ExecutionPlan(Step[] Steps)
{
    public static ExecutionPlan Create(Command command, Runner[] runners, Check[]? selection, string solution)
    {
        var steps = new List<Step>();
        var external = runners.Where(r => r.Mode == Mode.External &&
            (selection == null || selection.Any(c => c.Runner == r))).ToArray();
        runners = runners.Where(r => r.Mode != Mode.External).ToArray();
        if (external.Length > 0 && command.Arguments.Length > 0)
            throw new ArgumentException("Forwarded arguments require a .NET-only selection.");
        if (command.Record && Results.OwnsReport(command.Arguments))
            throw new ArgumentException("Recording results sets the TRX options. Remove --report-trx.");
        void Build(string target, bool verify = false)
        {
            if (command.NoBuild) return;
            string[] restore = selection == null ? [] : ["--no-restore"];
            steps.Add(new(["build", target, "-c", command.Configuration, $"-p:VerifyOnBuild={verify}", .. restore]));
        }

        if (command.Verb == "test" && command.Project == null && selection == null)
        {
            Build(solution);
            if (runners.Any(r => r.Mode != Mode.Contract))
                steps.Add(new(["test", "--solution", solution, "-c", command.Configuration, "--no-build", .. Forward(command.Arguments)]));
            return Finish();
        }

        if (command.Project != null && runners.Length == 0 && selection == null && external.Length > 0)
            Build(external[0].Owner.Path);
        bool verify = command.Verb == "verify";
        if (verify) Build(solution, true);
        foreach (var runner in runners)
        {
            var checks = selection?.Where(c => c.Runner == runner).ToArray();
            if (checks is { Length: 0 }) continue;
            if (!verify) Build(runner.Path);
            if (runner.Mode == Mode.Contract || verify) continue;
            foreach (var filter in Filters(runner.Framework, checks))
                steps.Add(new(["test", "--project", runner.Path, "-c", command.Configuration, "--no-build",
                    .. Forward([.. filter, .. command.Arguments])]));
        }
        return Finish();

        ExecutionPlan Finish()
        {
            foreach (var runner in external) steps.Add(JavaScript.Plan(runner));
            return steps.Count > 0 ? new([.. steps])
                : throw new InvalidOperationException("Selected contracts require compilation. Remove --no-build.");
        }
    }

    static string[] Forward(string[] args) => args.Length == 0 ? [] : ["--", .. args];

    static IEnumerable<string[]> Filters(string framework, Check[]? checks)
    {
        if (checks == null)
        {
            yield return [];
            yield break;
        }
        if (framework == "xunit")
        {
            yield return ["--filter-method", .. checks.Select(c => $"{c.Type}.{c.Method}").Distinct()];
            yield break;
        }

        if (framework == "nunit")
        {
            var methods = checks.Select(c => $"FullyQualifiedName={c.Type}.{c.Method}").Distinct();
            yield return ["--filter", string.Join("|", methods)];
            yield break;
        }

        foreach (var fixture in checks.GroupBy(c => c.Type))
        {
            var split = fixture.Key.LastIndexOf('.');
            var ns = split < 0 ? "*" : fixture.Key[..split];
            var methods = fixture.Select(c => c.Method).Distinct().ToArray();
            var selector = methods.Length == 1 ? methods[0] : $"({string.Join("|", methods)})";
            yield return ["--treenode-filter", $"/*/{ns}/{fixture.Key[(split + 1)..]}/{selector}"];
        }
    }
}
