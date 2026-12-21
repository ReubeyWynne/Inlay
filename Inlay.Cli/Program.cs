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
    if (command.NoBuild && command.Subject != null)
    {
        var build = BuildIndex.Read(command) ?? throw new InvalidOperationException(
            "Missing or stale discovery index. Run dotnet inlay test before --no-build.");
        var runners = Select(command, build.Runners);
        var checks = build.Index.Select(runners, command.Subject);
        return Run(command, Path.GetDirectoryName(command.Solution)!, runners, checks, null);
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

    Check[]? checks = null;
    if (command.Subject != null || command.Verb == "inspect")
    {
        checks = Discovery.Scan(workspace, runners).Select(runners, command.Subject);
        if (checks.Length == 0) throw new InvalidOperationException("No matching checks.");
        if (command.Verb == "inspect")
        {
            var results = checks.Select(c => new {
                project = c.Runner.Owner.Name, mode = c.Runner.Mode.ToString(), framework = c.Runner.Framework,
                kind = c.Kind, type = c.Type, method = c.Method, file = Path.GetRelativePath(workspace.Root, c.File),
                line = c.Line, subjects = c.Subjects
            });
            if (command.Json) Print(results);
            else foreach (var c in results)
                Console.WriteLine(c.kind == "file" ? $"file       {c.framework}  {c.file}" :
                    $"{c.kind,-10} {c.type}.{c.method}  {c.file}:{c.line}");
            return 0;
        }
    }

    return Run(command, workspace.Root, runners, checks, workspace);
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

static int Run(Command command, string root, Runner[] runners, Check[]? checks, Workspace? workspace)
{
    var plan = ExecutionPlan.Create(command, runners, checks, Path.Combine(root, "obj", "inlay", "Verification.slnx"));
    if (command.DryRun)
    {
        if (command.Json) Print(plan);
        else foreach (var step in plan.Steps) Console.WriteLine(step.Executable + " " + string.Join(" ", step.Arguments));
        return 0;
    }
    var lastBuild = plan.Steps.LastOrDefault(s => s.Arguments[0] == "build");
    foreach (var step in plan.Steps)
    {
        var status = step.Run(root);
        if (status != 0) return status;
        if (step == lastBuild && checks == null && workspace != null)
            BuildIndex.Update(command, workspace, runners);
    }
    return 0;
}

static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value, JsonSerializerOptions.Web));
