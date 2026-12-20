namespace Inlay.Cli;

internal sealed record Step(string[] Arguments);
internal sealed record ExecutionPlan(Step[] Steps)
{
    public static ExecutionPlan Create(Command command, Runner[] runners, Check[]? selection, string solution)
    {
        var steps = new List<Step>();
        void Build(string target, bool verify = false)
        {
            if (!command.NoBuild)
                steps.Add(new(["build", target, "-c", command.Configuration, $"-p:VerifyOnBuild={verify}"]));
        }

        if (command.Verb == "test" && command.Project == null && selection == null)
        {
            Build(solution);
            if (runners.Any(r => r.Mode != Mode.Contract))
                steps.Add(new(["test", "--solution", solution, "-c", command.Configuration, "--no-build", .. Forward(command.Arguments)]));
            return new([.. steps]);
        }

        bool verify = command.Verb == "verify";
        if (verify) Build(solution, true);
        foreach (var runner in runners)
        {
            var checks = selection?.Where(c => c.Runner == runner).ToArray();
            if (checks is { Length: 0 }) continue;
            if (!verify) Build(runner.Path);
            if (runner.Mode == Mode.Contract || verify && runner.Mode == Mode.Source && runner.Framework == "tunit") continue;
            var filter = checks == null ? [] : Filter(runner.Framework, checks);
            steps.Add(new(["test", "--project", runner.Path, "-c", command.Configuration, "--no-build",
                .. Forward([.. filter, .. command.Arguments])]));
        }
        return new([.. steps]);
    }

    static string[] Forward(string[] args) => args.Length == 0 ? [] : ["--", .. args];

    static string[] Filter(string framework, Check[] checks)
    {
        if (framework == "xunit")
            return ["--filter-method", .. checks.Select(c => $"{c.Type}.{c.Method}").Distinct()];

        var paths = checks.Select(c =>
        {
            var split = c.Type.LastIndexOf('.');
            var ns = split < 0 ? "*" : c.Type[..split];
            return $"/*/{ns}/{c.Type[(split + 1)..]}/{c.Method}";
        }).Distinct().ToArray();
        return ["--treenode-filter", paths.Length == 1 ? paths[0] : string.Join("|", paths.Select(p => $"({p})"))];
    }
}
