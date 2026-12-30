using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Inlay.Cli;

internal sealed record Link(string Project, string Subject, string Id, string Association, string File, int Line, string? Via);
internal sealed record Behaviour(string Project, string Mode, string Framework, string Kind, string Type, string Method,
    string File, int Line, string[] Subjects, Link[] Associations, Fixture[] Fixtures, string[] Requires,
    string Description, int? Cases, string[] Categories, Outcome[]? Results = null, string? Feature = null);

internal sealed class Inspection(string root, Runner[] runners, Command options)
{
    readonly Dictionary<IndexedCheck, Behaviour> checks = [];
    readonly Dictionary<string, Runner> byPath = runners.ToDictionary(r => r.Path);
    readonly List<Declaration> surface = [];
    readonly HashSet<string> shared = [];
    readonly HashSet<ISymbol> visited = new(SymbolEqualityComparer.Default);

    string Relative(string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    public void Production(Owner owner, Compilation compilation)
    {
        if (!runners.Any(r => r.Owner.Path == owner.Path)) return;
        var skip = options.SkipImplementations || (options.Verb is "describe" or "gaps" &&
            Declaration.Enabled(owner, "InlayGapsSkipImplementations"));
        surface.AddRange(Declaration.Read(owner, compilation, root, skip));
    }

    public void Record(IndexedCheck check, IMethodSymbol? method, List<Evidence> evidence, SemanticModel model)
    {
        if (options.Verb is "mutate" or "audit") return;
        if (method != null && visited.Add(method.ContainingType))
        {
            foreach (var member in method.ContainingType.GetMembers().OfType<IMethodSymbol>())
            {
                if (member.MethodKind != MethodKind.Ordinary || member.DeclaredAccessibility == Accessibility.Private ||
                    member.GetAttributes().Length != 0) continue;
                foreach (var source in member.DeclaringSyntaxReferences) shared.Add(Relative(source.SyntaxTree.FilePath));
            }
        }
        var associations = evidence.Select(e =>
        {
            var location = e.Location.GetLineSpan();
            return new Link(Relative(e.Subject.Project), e.Subject.Name, e.Subject.Id, e.Association, Relative(location.Path),
                location.StartLinePosition.Line + 1, e.Via);
        });
        checks.Add(check, Create(check, method, associations));
    }

    Behaviour Create(IndexedCheck check, IMethodSymbol? method, IEnumerable<Link> evidence)
    {
        var runner = byPath[check.Runner];
        var associations = evidence.Distinct().OrderBy(a => a.File, StringComparer.Ordinal).ThenBy(a => a.Line)
            .ThenBy(a => a.Id, StringComparer.Ordinal).ToArray();
        var infrastructure = method == null ? new Infrastructure([], []) : Infrastructure.Read(method);
        var feature = method?.ContainingType.GetAttributes().FirstOrDefault(a =>
            a.AttributeClass?.ToDisplayString() == "Bobcat.BobcatFeatureAttribute");
        return new(runner.Owner.Name, runner.Mode.ToString(), runner.Framework, check.Kind, check.Type, check.Method,
            Relative(check.File), check.Line, associations.Select(a => a.Subject).Distinct().Order(StringComparer.Ordinal).ToArray(),
            associations, infrastructure.Fixtures, infrastructure.Requires,
            method == null ? check.Method : Describe(method), method == null ? null : Cases(method, check.Kind), method == null ? [] : Selection.Tags(method),
            Feature: feature?.ConstructorArguments.FirstOrDefault().Value as string);
    }

    static int? Cases(IMethodSymbol method, string kind)
    {
        var attributes = method.GetAttributes().Select(a => a.AttributeClass?.Name).ToArray();
        if (kind == "property" || attributes.Any(a => a is "MemberDataAttribute" or "ClassDataAttribute" or "TestCaseSourceAttribute"
            || a?.EndsWith("DataSourceAttribute", StringComparison.Ordinal) == true)) return null;
        var count = attributes.Count(a => a is "InlineDataAttribute" or "TestCaseAttribute" or "ArgumentsAttribute");
        if (count > 0) return count;
        return method.Parameters.Length == 0 ? 1 : null;
    }

    static string Describe(IMethodSymbol method)
    {
        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass?.Name is "DescriptionAttribute" or "DisplayNameAttribute" &&
                attribute.ConstructorArguments.FirstOrDefault().Value is string name) return name;
            foreach (var arg in attribute.NamedArguments)
                if (arg.Key is "DisplayName" or "TestName" or "Description" && arg.Value.Value is string text) return text;
        }
        if (method.GetDocumentationCommentXml() is { Length: > 0 } xml)
        {
            try
            {
                if (XElement.Parse(xml).Element("summary") is { } summary)
                {
                    var text = Regex.Replace(summary.Value.Trim(), @"\s+", " ");
                    if (text.Length > 0) return text;
                }
            }
            catch (System.Xml.XmlException) { }
        }
        return Humanise(method.Name);
    }

    internal static string Humanise(string name)
    {
        var words = Regex.Split(name, @"_+|(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])");
        return string.Join(" ", words.Where(w => w.Length > 0).Select((w, i) =>
            w is "Cant" or "cant" ? (i == 0 ? "Cannot" : "cannot") :
            i == 0 ? char.ToUpperInvariant(w[0]) + w[1..] :
            w.Length > 1 && w.All(char.IsUpper) ? w : char.ToLowerInvariant(w[0]) + w[1..]));
    }

    public IndexedCheck[] Changes(string file, CheckIndex index, (int Start, int End)[] ranges)
    {
        if (shared.Contains(file) || checks.Values.Any(c => c.File == file && c.Fixtures.Length > 0)) return [];
        var companions = index.Checks.Where(c => checks[c].File == file).ToArray();
        if (companions.Length > 0) return companions;
        var declarations = surface.Where(s => s.File == file && s.Id != s.TypeId).ToArray();
        var affected = new HashSet<IndexedCheck>();
        foreach (var (start, end) in ranges)
        {
            if (declarations.Where(d => d.Line <= start && end <= d.EndLine).ToArray() is not [var member]) return [];
            var matches = index.Checks.Where(c => c.Subjects.Any(i => index.Subjects[i].Project == member.ProjectPath &&
                (index.Subjects[i].Id == member.Id || index.Subjects[i].Id == member.TypeId))).ToArray();
            if (matches.Length == 0) return [];
            affected.UnionWith(matches);
        }
        return [.. affected];
    }

    public Behaviour Details(IndexedCheck check) => checks[check];

    public void Complete(CheckIndex index)
    {
        if (options.Verb is "mutate" or "audit") return;
        foreach (var check in index.Checks.Where(c => !checks.ContainsKey(c)))
        {
            var owner = byPath[check.Runner].Owner;
            checks.Add(check, Create(check, null, check.Subjects.Select(i =>
                new Link(Relative(owner.Path), index.Subjects[i].Name, index.Subjects[i].Id, "explicit", Relative(owner.Path), 1, null))));
        }
    }

    public int Write(Command command, CheckIndex index, Workspace workspace)
    {
        var targets = command.Subject == null ? null : index.Resolve(command.Subject, runners);
        var all = index.Checks;
        var selected = index.Matching(runners, targets).OrderBy(c => c.File, StringComparer.Ordinal).ThenBy(c => c.Line).ToArray();
        if (command.Verb == "audit")
        {
            var positions = selected.Select(c => (c.File, c.Line)).ToHashSet();
            var diagnostics = index.Findings.Where(f => f.Tests.Any(t => positions.Contains((f.File, t.Line)))).ToArray();
            var skipped = selected.Count(c => c.Kind is "file" or "contract");
            var analysed = selected.Length - skipped;
            var accepted = selected.SelectMany(c => c.Accepted.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a =>
                new { code = a.Key, check = $"{c.Type}.{c.Method}", file = Relative(c.File), c.Line, reason = a.Value })).ToArray();
            if (command.Json) Console.WriteLine(Json(new { schemaVersion = 2, analysed, skipped,
                diagnostics = diagnostics.Select(d => d with { File = Relative(d.File) }), accepted }));
            else
            {
                foreach (var line in diagnostics.SelectMany(d => Feedback.Describe(root, d))) Console.WriteLine(line);
                if (accepted.Length > 0) Console.WriteLine("Accepted with a reason");
                foreach (var a in accepted) Console.WriteLine($"  {a.file}:{a.Line}  {a.code}  {a.reason}");
                Console.WriteLine($"{analysed} checks analysed · {skipped} skipped · {diagnostics.Length} advisory findings · {accepted.Length} accepted");
            }
            return 0;
        }
        var declarations = surface.Distinct().OrderBy(s => s.File, StringComparer.Ordinal).ThenBy(s => s.Line)
            .ThenBy(s => s.Id, StringComparer.Ordinal).Where(s => targets == null ||
                targets.Any(i => index.Subjects[i].Project == s.ProjectPath &&
                    (index.Subjects[i].Id == s.Id || index.Subjects[i].Id == s.TypeId))).ToArray();
        if (command.Verb == "mutate")
            return Mutation.Run(command, root, declarations, index.Select(runners, command.Subject, command.CheckName));

        var rows = selected.Select(c => checks[c]).ToArray();
        (Gap[] Gaps, int TypeOnlyCount, string[] Resolved) ReportGaps() => Declaration.Gaps(declarations, checks.Values, command, workspace.Owners);
        string Json(object value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
        string output;
        int status = 0;
        switch (command.Verb)
        {
            case "inspect":
                if (rows.Length == 0) throw new InvalidOperationException("No matching checks.");
                output = command.Json ? Json(rows) : string.Join("\n", rows.Select(c => c.Kind == "file"
                    ? $"file       {c.Framework}  {c.File}" : $"{c.Kind,-10} {c.Type}.{c.Method}  {c.File}:{c.Line}"));
                break;
            case "explain":
                var ids = targets!.Select(i => (Relative(index.Subjects[i].Project), index.Subjects[i].Id)).ToHashSet();
                var included = rows.Select(c => new { check = c, reasons = c.Associations.Where(a => ids.Contains((a.Project, a.Id))).ToArray() }).ToArray();
                var excluded = all.Except(selected).Select(c => new { check = checks[c], reason = "No discoverable association" });
                if (command.Json) output = Json(new { schemaVersion = 1, command.Subject, selected = included, excluded });
                else
                {
                    var lines = new List<string> { $"Selected {included.Length} checks" };
                    foreach (var entry in included)
                    {
                        lines.Add($"  {entry.check.Type}.{entry.check.Method}");
                        foreach (var reason in entry.reasons)
                            lines.Add($"    {reason.Association} {reason.Subject} at {reason.File}:{reason.Line}" +
                                (reason.Via == null ? "" : $" via {reason.Via}"));
                    }
                    lines.Add($"Excluded {all.Length - selected.Length} checks");
                    if (command.ShowExcluded) lines.AddRange(excluded.Select(e => $"  {e.check.Type}.{e.check.Method}  {e.reason}"));
                    output = string.Join("\n", lines);
                }
                break;
            case "gaps":
                var (gaps, typeOnlyCount, resolved) = ReportGaps();
                if (command.WriteBaseline != null)
                    File.WriteAllLines(command.WriteBaseline, gaps.Select(g => g.Key).Order(StringComparer.Ordinal));
                status = command.Enforce && (gaps.Length > 0 || resolved.Length > 0) ? 1 : 0;
                output = command.Json ? Json(new { schemaVersion = 1, gaps, typeOnlyCount, resolved })
                    : string.Join("\n", gaps.Select(g => $"{g.File}:{g.Line}  {g.Subject}  {g.Reason}")
                        .Concat(resolved.Select(key => $"Resolved baseline entry — remove {key}")));
                if (!command.Json && typeOnlyCount > 0)
                    output = (output.Length == 0 ? "" : output + "\n") +
                        $"Members with type-level verification only: {typeOnlyCount}";
                break;
            default:
                var verification = "discovered";
                if (command.Format != "markdown" && Results.Load(root) is { } history)
                {
                    verification = history.Fingerprint == BuildIndex.SourceStamp(command, workspace, runners) ? "recorded" : "stale";
                    var results = history.Cases.ToLookup(c => (c.Runner, c.Type, c.Method));
                    var keys = all.ToLookup(c => (c.Runner, c.Type, c.Method));
                    rows = selected.Select(c => keys[(c.Runner, c.Type, c.Method)].Count() > 1 ? checks[c] :
                        checks[c] with { Results = [.. results[(Path.GetFileNameWithoutExtension(c.Runner), c.Type, c.Method)]] }).ToArray();
                }
                var projects = runners.Select(r => r.Owner).DistinctBy(o => o.Path).OrderBy(o => o.Path, StringComparer.Ordinal)
                    .Select(o => new { o.Name, file = Relative(o.Path), framework = o.Tfm,
                        namespaces = declarations.Where(d => d.ProjectPath == o.Path).Select(d => d.Namespace)
                            .Distinct().Order(StringComparer.Ordinal) });
                output = command.Json ? Json(new { schemaVersion = 1, verification, projects, checks = rows,
                    declarations, gaps = ReportGaps().Gaps })
                    : command.Format == "markdown" ? Markdown.Render(rows, root, command.Output)
                    : Document(rows, verification);
                break;
        }
        if (command.CheckOutput)
        {
            if (File.Exists(command.Output) && File.ReadAllText(command.Output).ReplaceLineEndings("\n") == output + "\n") return 0;
            Console.Error.WriteLine($"Missing or stale documentation: {command.Output}. Regenerate without --check.");
            return 1;
        }
        if (command.Output == null) Console.WriteLine(output);
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(command.Output))!);
            File.WriteAllText(command.Output, output + "\n");
        }
        return status;
    }

    internal static string Heading(Behaviour check) =>
        check.Associations.FirstOrDefault(a => a.Association == "companion")?.Subject ??
        check.Associations.FirstOrDefault(a => a.Association == "explicit" && a.Id.StartsWith("T:", StringComparison.Ordinal))?.Subject ??
        check.Feature ?? check.Type;

    static string Document(Behaviour[] rows, string verification)
    {
        var lines = new List<string>();
        foreach (var project in rows.GroupBy(c => c.Project).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            lines.Add(project.Key);
            var count = project.All(c => c.Cases != null) ? $" · {project.Sum(c => c.Cases)} cases" : "";
            lines.Add($"Discovered {project.Count()} examples{count}");
            var results = project.SelectMany(c => c.Results ?? []).ToArray();
            if (verification == "stale") lines.Add("Previous results are stale.");
            else if (results.Length > 0)
                lines.Add($"Last run {results.Max(c => c.Finished):u} · {results.Count(c => c.OutcomeName == "Passed")} passed · " +
                    $"{results.Count(c => c.OutcomeName == "Failed")} failed · {results.Sum(c => c.DurationMs):0.##} ms");
            else lines.Add("Discovery only. No verification claimed.");
            foreach (var group in project.GroupBy(Heading).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                lines.Add("");
                lines.Add("  " + group.Key);
                lines.AddRange(group.Select(c => "    • " + c.Description));
            }
        }
        return string.Join("\n", lines);
    }
}
