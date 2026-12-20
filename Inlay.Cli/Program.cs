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
    return Execute(Command.Parse(args));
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
    var runners = Generation.Create(workspace, !command.NoBuild);
    if (command.Project is { } project)
    {
        var owners = workspace.Owners.Where(o => o.Name == project || o.Path == Path.GetFullPath(project)).ToArray();
        if (owners.Length != 1) throw new ArgumentException($"Expected one project matching {project}.");
        runners = runners.Where(r => r.Owner == owners[0]).ToArray();
    }
    if (runners.Length == 0) throw new InvalidOperationException("No companion files found.");
    if (command.Verb == "generate")
    {
        Console.WriteLine(solution);
        return 0;
    }
    if (command.NoBuild && (!File.Exists(solution) || runners.Any(r => !File.Exists(r.Path))))
        throw new InvalidOperationException("Missing generated projects. Run dotnet inlay test before --no-build.");

    Check[]? checks = null;
    if (command.Subject != null || command.Verb == "inspect")
    {
        if (!command.NoBuild)
            foreach (var runner in runners)
                Dotnet.Capture(workspace.Root, "restore", runner.Path, $"-p:Configuration={command.Configuration}");
        MSBuildLocator.RegisterDefaults();
        checks = Discovery.Find(workspace, runners, command.Subject);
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
                Console.WriteLine($"{c.kind,-10} {c.type}.{c.method}  {c.file}:{c.line}");
            return 0;
        }
    }

    var plan = ExecutionPlan.Create(command, runners, checks, solution);
    if (command.DryRun)
    {
        if (command.Json) Print(plan);
        else foreach (var step in plan.Steps) Console.WriteLine("dotnet " + string.Join(" ", step.Arguments));
        return 0;
    }
    foreach (var step in plan.Steps)
    {
        var status = Dotnet.Run(workspace.Root, step.Arguments);
        if (status != 0) return status;
    }
    return 0;
}

static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value, JsonSerializerOptions.Web));
