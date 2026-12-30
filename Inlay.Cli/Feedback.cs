namespace Inlay.Cli;

/// <summary>Tells the author of a test, after every run, what the test costs and what makes it hard to review.</summary>
internal static class Feedback
{
    const int Shown = 10;
    static readonly TimeSpan SlowTest = TimeSpan.FromSeconds(1);
    static readonly TimeSpan SlowFile = TimeSpan.FromSeconds(10);

    public static void Write(string root, IReadOnlyCollection<IndexedCheck> checks, IEnumerable<Finding> findings, IEnumerable<Outcome> outcomes)
    {
        var changes = Changes.OnBranch(root);
        var ranges = new Dictionary<string, (int Start, int End)[]>();
        var files = changes?.Files.ToHashSet();
        bool Changed(string file, int start, int end)
        {
            var path = Relative(root, file);
            if (files == null) return true;
            if (!files.Contains(path)) return false;
            if (!ranges.TryGetValue(path, out var changed)) ranges[path] = changed = changes!.Ranges(path);
            return changed.Any(r => r.Start <= end && Math.Max(r.Start, r.End) >= start);
        }
        foreach (var line in Lines(root, checks, findings, outcomes, Changed)) Console.WriteLine(line);
    }

    internal static IEnumerable<string> Lines(string root, IReadOnlyCollection<IndexedCheck> checks, IEnumerable<Finding> findings,
        IEnumerable<Outcome> outcomes, Func<string, int, int, bool> changed)
    {
        var timings = Timings(checks, outcomes);
        foreach (var line in Slowest(root, [.. timings.Where(t => t.Check.Kind != "file")], ".NET tests", SlowTest)) yield return line;
        foreach (var line in Slowest(root, [.. timings.Where(t => t.Check.Kind == "file")], "JavaScript files", SlowFile)) yield return line;

        var selected = checks.Select(c => (c.File, c.Line)).ToHashSet();
        var relevant = findings.Where(f => f.Tests.Any(t => selected.Contains((f.File, t.Line)) && changed(f.File, t.Line, t.EndLine)))
            .Concat(Slow(timings).Where(f => changed(f.File, f.Tests[0].Line, f.Tests[0].EndLine)))
            .OrderBy(f => f.File, StringComparer.Ordinal).ThenBy(f => f.Line).ToArray();
        if (relevant.Length == 0) yield break;
        yield return "";
        yield return "Review these new or changed tests (advisory)";
        foreach (var finding in relevant.Take(Shown))
            foreach (var line in Describe(root, finding)) yield return line;
        if (relevant.Length > Shown)
            yield return $"  {relevant.Length - Shown} more findings. Run dotnet inlay audit to list the findings in every test.";
    }

    static IEnumerable<string> Slowest(string root, (IndexedCheck Check, TimeSpan Time, int Cases)[] timings, string kind, TimeSpan limit)
    {
        var slow = timings.Where(t => t.Time >= limit).OrderByDescending(t => t.Time).ToArray();
        if (slow.Length == 0) yield break;
        yield return "";
        yield return $"{slow.Length} of {timings.Length} {kind} took {limit.TotalSeconds:0} s or longer: " +
            $"{slow.Sum(t => t.Time.TotalSeconds):0.0} s of {timings.Sum(t => t.Time.TotalSeconds):0.0} s of test time";
        var files = slow[0].Check.Kind == "file";
        if (files) yield return "Speed these files up, or accept the cost with a Justification on the InlayTest item (INLAY307, advisory)";
        foreach (var (check, time, _) in slow.Take(Shown))
        {
            var name = files ? "" : Name(check) + "  ";
            yield return $"  {time.TotalSeconds,6:0.0} s  {name}{Relative(root, check.File)}:{check.Line}";
            if (files) yield return "            " + (check.Accepted.TryGetValue(Audit.Slow, out var reason) ? "Accepted: " + reason : Advice(root, check.File));
        }
        if (slow.Length > Shown) yield return $"  {slow.Length - Shown} more";
    }

    static string Advice(string root, string file) =>
        FixedWaits.Longest(file) is { Total.TotalSeconds: >= 1 } waits
            ? $"{Relative(root, waits.File)}:{waits.Line} is the first of {waits.Count} fixed waits that add up to {waits.Total.TotalSeconds:0.0} s. " +
                "Wait for the expected state instead, such as a visible element or a finished request."
            : "Its fixed waits add up to less than 1 s. Time its steps to find the slow ones, and move cases that need no browser to .NET tests.";

    public static IEnumerable<string> Describe(string root, Finding finding)
    {
        yield return $"  {Relative(root, finding.File)}:{finding.Line}  {finding.Code}  {finding.Message}";
        yield return $"    {finding.Next}";
    }

    static IEnumerable<Finding> Slow(IEnumerable<(IndexedCheck Check, TimeSpan Time, int Cases)> timings) =>
        from timing in timings
        where timing.Check.Kind != "file" && timing.Time >= SlowTest && !timing.Check.Accepted.ContainsKey(Audit.Slow)
        let cases = timing.Cases > 1 ? $" over {timing.Cases} cases" : ""
        select new Finding(Audit.Slow, timing.Check.File, timing.Check.Line,
            $"{Name(timing.Check)} took {timing.Time.TotalSeconds:0.0} s{cases}.",
            "Remove real waits and share slow setup. The first test that uses a library also pays for its start-up.",
            [new(timing.Check.Method, timing.Check.Line, timing.Check.EndLine)]);

    static (IndexedCheck Check, TimeSpan Time, int Cases)[] Timings(IEnumerable<IndexedCheck> checks, IEnumerable<Outcome> outcomes)
    {
        var results = outcomes.ToLookup(o => (o.Runner, o.Type, o.Method));
        return [.. from check in checks
            let cases = results[(Path.GetFileNameWithoutExtension(check.Runner), check.Type, check.Method)].ToArray()
            where cases.Length > 0
            select (check, TimeSpan.FromMilliseconds(cases.Sum(c => c.DurationMs)), cases.Length)];
    }

    static string Name(IndexedCheck check) => check.Kind == "file" ? check.Method : $"{check.Type}.{check.Method}";

    static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');
}
