using System.Diagnostics;
using System.Text.Json;

namespace Inlay.Cli;

internal static class JavaScript
{
    public static Step Plan(Runner runner)
    {
        var root = PackageDirectory(runner.Path);
        if (runner.Framework == "node")
        {
            var reporter = new Uri(Path.Combine(AppContext.BaseDirectory, "node-reporter.mjs")).AbsoluteUri;
            return new(["--test", "--test-reporter=" + reporter, "--test-reporter-destination={report}", runner.Path],
                "node", root, "node") { File = runner.Path, Owner = runner.Owner.Name };
        }

        for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
        {
            var cli = Path.Combine(dir.FullName, "node_modules", "vitest", "vitest.mjs");
            if (File.Exists(cli))
                return new([cli, "run", runner.Path, "--includeTaskLocation", "--reporter=json", "--outputFile={report}"],
                    "node", root, "vitest") { File = runner.Path, Owner = runner.Owner.Name };
        }
        throw new InvalidOperationException($"Install Vitest locally for {runner.Path}.");
    }

    static string PackageDirectory(string path)
    {
        var directory = Path.GetDirectoryName(path)!;
        for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "package.json"))) return dir.FullName;
        return directory;
    }

    public static (int Status, Outcome[] Outcomes) Run(Step step, bool verbose)
    {
        var report = Path.Combine(Path.GetTempPath(), $"inlay-{Guid.NewGuid():N}.json");
        try
        {
            var start = new ProcessStartInfo(step.Executable) { WorkingDirectory = step.WorkingDirectory! };
            foreach (var arg in step.Arguments)
                start.ArgumentList.Add(arg is "--test-reporter-destination={report}" or "--outputFile={report}"
                    ? arg.Replace("{report}", report) : arg);
            var clock = Stopwatch.StartNew();
            var (exitCode, lines) = Child.Run(start, verbose);
            var elapsed = clock.Elapsed;
            if (exitCode != 0) Child.Write(lines);
            if (!File.Exists(report))
                throw new InvalidOperationException($"{step.Framework} produced no report (exit {exitCode}).");
            var cases = (step.Framework == "node" ? Node(File.ReadLines(report)) : Vitest(File.ReadAllText(report))).ToArray();
            var status = Report(cases, exitCode, verbose);
            var file = Path.GetFileName(step.File!);
            var totals = cases.CountBy(c => c.Status).Select(p => $"{p.Value} {p.Key}");
            Console.WriteLine($"{file}: {string.Join(", ", totals)} in {elapsed.TotalSeconds:0.0} s");
            return (status, [new(Path.GetFileNameWithoutExtension(step.File)!, step.Owner!, file, file, status == 0 ? "Passed" : "Failed",
                elapsed.TotalMilliseconds, DateTimeOffset.UtcNow, cases.FirstOrDefault(c => c.Status == "failed")?.Message)]);
        }
        finally { File.Delete(report); }
    }

    internal static int Report(IEnumerable<Case> cases, int exitCode, bool verbose = false)
    {
        var count = 0;
        var failed = false;
        foreach (var test in cases)
        {
            if (string.IsNullOrWhiteSpace(test.Name) || string.IsNullOrWhiteSpace(test.File) ||
                test.Status is not ("passed" or "failed" or "todo" or "skipped" or "pending"))
                throw new JsonException("Invalid JavaScript test result.");
            count++;
            if (test.Status == "failed")
            {
                failed = true;
                Console.Error.WriteLine($"{test.File}({test.Line},{test.Column}): error INLAY100: {test.Name}: {test.Message}");
            }
            else if (verbose || test.Status != "passed") Console.WriteLine($"{test.Status} {test.Name} ({test.File}:{test.Line})");
        }
        if (exitCode != 0) return exitCode;
        if (count == 0) throw new InvalidOperationException("No matching checks in JavaScript report.");
        return failed ? 1 : 0;
    }

    internal sealed record Case(string Name, string File, int? Line, int? Column, string Status, string? Message);

    internal static IEnumerable<Case> Node(IEnumerable<string> lines) =>
        lines.Select(line => JsonSerializer.Deserialize<Case>(line, JsonSerializerOptions.Web)
            ?? throw new JsonException("Invalid Node test result."));

    internal static IEnumerable<Case> Vitest(string json)
    {
        using var report = JsonDocument.Parse(json);
        foreach (var file in report.RootElement.GetProperty("testResults").EnumerateArray())
        foreach (var test in file.GetProperty("assertionResults").EnumerateArray())
        {
            var location = test.TryGetProperty("location", out var value) && value.ValueKind == JsonValueKind.Object;
            yield return new(test.GetProperty("fullName").GetString()!, file.GetProperty("name").GetString()!,
                location ? value.GetProperty("line").GetInt32() : null,
                location ? value.GetProperty("column").GetInt32() : null,
                test.GetProperty("status").GetString()!,
                string.Join(Environment.NewLine, test.GetProperty("failureMessages").EnumerateArray().Select(e => e.GetString())));
        }
    }
}
