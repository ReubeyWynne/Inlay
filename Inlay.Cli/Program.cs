using System.Text.Json;
using Inlay.Cli;
using Microsoft.Build.Locator;

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(Command.Usage);
    return 0;
}
try
{
    var command = Command.Parse(args);
    if (command.NoBuild && command.Focused)
    {
        var build = BuildIndex.Read(command) ?? throw new InvalidOperationException(
            "Missing or stale discovery index. Run dotnet inlay test before --no-build.");
        var runners = Select(command, build.Runners);
        var checks = build.Index.Select(runners, command.Subject, command.CheckName);
        return Run(command, Path.GetDirectoryName(command.Solution)!, runners, checks, null, build.Index);
    }
    MSBuildLocator.RegisterDefaults();
    return Execute(command);
}
catch (Exception e)
{
    Console.Error.WriteLine(e.Message);
    return e is ArgumentException ? 2 : 1;
}

static int Execute(Command command)
{
    var workspace = WorkspaceLoader.Load(command.Solution, command.Configuration, command.Framework);
    if (command.Verb == "doctor")
    {
        if (command.Json) Print(new { diagnostics = workspace.Diagnostics });
        else foreach (var diagnostic in workspace.Diagnostics) Console.WriteLine(diagnostic);
        return workspace.Diagnostics.Length == 0 ? 0 : 1;
    }
    if (workspace.Diagnostics.Length > 0)
        throw new InvalidOperationException(string.Join(Environment.NewLine, workspace.Diagnostics));

    var solution = Path.Combine(workspace.Root, "obj", "inlay", "Verification.slnx");
    var runners = Select(command, Generation.Create(workspace, !command.NoBuild));
    if (command.Verb == "generate")
    {
        Console.WriteLine(solution);
        return 0;
    }

    if (command.Report || command.Filtered)
    {
        var inspection = new Inspection(workspace.Root, runners, command);
        var index = Discovery.Scan(workspace, runners, inspection, command.Depth);
        inspection.Complete(index);
        if (command.Report) return inspection.Write(command, index, workspace);

        var impact = command.Since == null ? null : Impact.Since(workspace.Root, command.Since, inspection, index);
        var profile = Selection.Load(workspace.Root, command.Profile);
        var selected = index.Checks.Where(c => (impact == null || impact.Checks.Contains(c)) &&
            profile.Matches(inspection.Details(c), command)).ToArray();
        if (command.Verb == "affected")
        {
            var rows = selected.Select(inspection.Details).ToArray();
            if (command.Json) Print(new { schemaVersion = 1, impact!.Files, impact.All, impact.Reason, checks = rows });
            else
            {
                Console.WriteLine(impact!.Reason);
                foreach (var row in rows) Console.WriteLine($"{row.Type}.{row.Method}  {row.File}:{row.Line}");
            }
            return 0;
        }
        if (impact is { Files.Length: 0 })
        {
            if (command.Json) Print(new ExecutionPlan([]));
            else Console.WriteLine("No changes.");
            return 0;
        }
        var filtered = index with { Checks = selected };
        var matches = filtered.Select(runners, command.Subject, command.CheckName);
        if (matches.Length == 0) throw new InvalidOperationException("No matching checks.");
        var full = impact?.All == true && selected.Length == index.Checks.Length && !command.Focused;
        return Run(command, workspace.Root, runners, full ? null : matches, workspace, index);
    }

    var discovered = command.Focused ? Discovery.Scan(workspace, runners, depth: command.Depth) : null;
    return Run(command, workspace.Root, runners, discovered?.Select(runners, command.Subject, command.CheckName), workspace, discovered);
}

static Runner[] Select(Command command, Runner[] runners)
{
    if (command.Project is { } project)
    {
        var paths = runners.Select(r => r.Owner.Path).Distinct()
            .Where(path => Path.GetFileNameWithoutExtension(path) == project || path == Path.GetFullPath(project)).ToArray();
        if (paths.Length != 1) throw new ArgumentException($"Expected one project matching {project}.");
        runners = runners.Where(r => r.Owner.Path == paths[0]).ToArray();
    }
    if (runners.Length == 0) throw new InvalidOperationException("No companion files found.");
    return runners;
}

static int Run(Command command, string root, Runner[] runners, Check[]? checks, Workspace? workspace, CheckIndex? index)
{
    var plan = ExecutionPlan.Create(command, runners, checks, Path.Combine(root, "obj", "inlay", "Verification.slnx"));
    if (command.DryRun)
    {
        if (command.Json) Print(plan);
        else foreach (var step in plan.Steps) Console.WriteLine(step.Executable + " " + string.Join(" ", step.Arguments));
        return 0;
    }

    var verify = command.Verb == "verify";
    var recording = verify || command.Record;
    var verification = verify ? Results.VerificationReports(command, runners) : [];
    foreach (var report in verification.Where(File.Exists)) File.Delete(report);
    if (recording) Results.Clear(root);
    var fingerprint = recording ? BuildIndex.SourceStamp(command, workspace!, runners) : "";
    var directory = Path.Combine(root, "obj", "inlay", "reports", Guid.NewGuid().ToString("N"));
    var outcomes = new List<Outcome>();
    var status = 0;
    var built = true;
    try
    {
        var lastBuild = plan.Steps.LastOrDefault(s => s.Arguments[0] == "build");
        foreach (var (number, step) in plan.Steps.Index())
        {
            (status, var results) = step.Run(root, Path.Combine(directory, number.ToString()), command.Verbose);
            outcomes.AddRange(results);
            if (status != 0)
            {
                built = step.Arguments[0] != "build";
                break;
            }
            if (step == lastBuild && checks == null && workspace != null)
                index = BuildIndex.Update(command, workspace, runners);
        }
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
    var verified = Results.Read(verification.Where(File.Exists));
    if (!command.Verbose && status == 0) Child.Write(Results.Totals(verified));
    outcomes.AddRange(verified);
    if (recording) Results.Save(root, fingerprint, [.. outcomes]);

    index ??= BuildIndex.Read(command)?.Index;
    if (built && index != null)
    {
        var selected = checks?.Select(c => (c.File, c.Line)).ToHashSet();
        var paths = runners.Select(r => r.Path).ToHashSet();
        Feedback.Write(root, [.. index.Checks.Where(c => paths.Contains(c.Runner) && selected?.Contains((c.File, c.Line)) != false)],
            index.Findings, outcomes);
    }
    return status;
}

static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value, JsonSerializerOptions.Web));
