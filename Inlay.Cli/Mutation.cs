using System.Text.Json;
using Microsoft.CodeAnalysis.Text;

namespace Inlay.Cli;

internal sealed record Mutation(string Status, string Operator, int Line, int Column, string Original,
    string Replacement, string[] CoveredBy, string[] KilledBy)
{
    public static int Run(Command command, string root, Declaration[] declarations, Check[] checks)
    {
        if (declarations is not [var member] || member.Id == member.TypeId)
            throw new ArgumentException("Select one declared method or property. Use a Roslyn documentation ID for an overload.");
        if (checks.Any(c => c.Runner is not { Mode: Mode.Assembly, Framework: "xunit" } ||
                            c.Runner.Owner.Path != member.ProjectPath))
            throw new InvalidOperationException("Mutation requires all selected checks to use the owner's xUnit assembly runner.");

        var project = Path.GetDirectoryName(member.ProjectPath)!;
        var source = Path.Combine(root, member.File);
        var path = Path.GetRelativePath(project, source).Replace('\\', '/');
        if (path.StartsWith("../", StringComparison.Ordinal) || path.IndexOfAny(['*', '?', '[', ']', '{', '}', '!', ',']) >= 0)
            throw new ArgumentException($"Cannot safely scope a Stryker file pattern to {path}.");
        var pattern = $"{path}{{{member.Span.Start}..{member.Span.End}}}";
        var names = checks.Select(c => $"{c.Type}.{c.Method}").Distinct().Order(StringComparer.Ordinal).ToArray();
        if (names.Length != checks.Length)
            throw new InvalidOperationException("The selected check names are ambiguous. Give each test method a unique name.");
        var directory = Path.GetDirectoryName(checks[0].Runner.Path)!;
        var output = Path.Combine(root, "obj", "inlay", "mutations", Guid.NewGuid().ToString("N"));
        string[] args = ["stryker", "--skip-version-check", "--test-runner", "mtp",
            "--configuration", command.Configuration, "--project", Path.GetFileName(member.ProjectPath),
            "--mutate", pattern, "--test-case-filter", string.Join("|", names.Select(n => "FullyQualifiedName=" + n)),
            "--reporter", "json", "--output", output];
        if (command.DryRun)
        {
            Console.WriteLine(command.Json
                ? JsonSerializer.Serialize(new { schemaVersion = 1, member.Name, member.File, pattern, checks = names }, JsonSerializerOptions.Web)
                : $"{member.Name}  {member.File}:{member.Line}\n" + string.Join("\n", names));
            return 0;
        }

        Dotnet.Capture(directory, args);
        var report = Path.Combine(output, "reports", "mutation-report.json");
        using var document = JsonDocument.Parse(File.ReadAllText(report));
        var mutations = Read(document.RootElement, source, member.Span, names);
        var summary = mutations.CountBy(m => m.Status).OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary();
        if (command.Json)
            Console.WriteLine(JsonSerializer.Serialize(new { schemaVersion = 1, member.Name, member.File,
                checks = names, summary, mutations, report = Path.GetRelativePath(root, report) }, JsonSerializerOptions.Web));
        else
        {
            Console.WriteLine($"{member.Name} · {names.Length} selected checks · {mutations.Length} mutations");
            Console.WriteLine(string.Join(" · ", summary.Select(p => $"{p.Value} {p.Key}")));
            foreach (var m in mutations)
            {
                Console.WriteLine($"{member.File}:{m.Line}:{m.Column}  {m.Status}  {m.Original} → {m.Replacement}");
                foreach (var name in m.KilledBy) Console.WriteLine($"    Killed by {name}");
            }
            Console.WriteLine($"Report: {report}");
        }
        return 0;
    }

    internal static Mutation[] Read(JsonElement report, string path, TextSpan span, string[] checks)
    {
        if (report.GetProperty("schemaVersion").GetString() != "2")
            throw new InvalidDataException("Expected a Stryker schema version 2 report.");
        var file = report.GetProperty("files").GetProperty(Path.GetFullPath(path));
        var source = SourceText.From(File.ReadAllText(path));
        if (source.ToString() != file.GetProperty("source").GetString())
            throw new InvalidDataException("Mutation source differs from the current file.");
        var names = report.GetProperty("testFiles").EnumerateObject()
            .SelectMany(f => f.Value.GetProperty("tests").EnumerateArray())
            .ToDictionary(t => t.GetProperty("id").GetString()!, t => t.GetProperty("name").GetString()!);
        if (!checks.ToHashSet(StringComparer.Ordinal).SetEquals(names.Values))
            throw new InvalidDataException("Stryker reported a different set of test methods from the selected checks.");
        var results = new List<Mutation>();
        foreach (var mutant in file.GetProperty("mutants").EnumerateArray())
        {
            var location = mutant.GetProperty("location");
            var start = Position(location.GetProperty("start"));
            var end = Position(location.GetProperty("end"));
            var range = source.Lines.GetTextSpan(new(start, end));
            if (!span.Contains(range)) continue;
            string[] Tests(string key) => mutant.TryGetProperty(key, out var ids)
                ? ids.EnumerateArray().Select(id => names[id.GetString()!]).Distinct().Order(StringComparer.Ordinal).ToArray() : [];
            results.Add(new(mutant.GetProperty("status").GetString()!, mutant.GetProperty("mutatorName").GetString()!,
                start.Line + 1, start.Character + 1, source.ToString(range), mutant.GetProperty("replacement").GetString()!,
                Tests("coveredBy"), Tests("killedBy")));
        }
        return [.. results];

        static LinePosition Position(JsonElement point) =>
            new(point.GetProperty("line").GetInt32() - 1, point.GetProperty("column").GetInt32() - 1);
    }
}
