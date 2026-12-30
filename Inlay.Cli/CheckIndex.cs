namespace Inlay.Cli;

internal sealed record CheckIndex(Subject[] Subjects, IndexedCheck[] Checks)
{
    public Finding[] Findings { get; init; } = [];

    public static CheckIndex Combine(IEnumerable<IndexData> indexes)
    {
        var subjects = new Dictionary<Subject, int>();
        var checks = new List<IndexedCheck>();
        var findings = new List<Finding>();
        foreach (var index in indexes)
        {
            var ids = new int[index.Subjects.Length];
            foreach (var (i, subject) in index.Subjects.Index())
            {
                subjects.TryAdd(subject, subjects.Count);
                ids[i] = subjects[subject];
            }
            findings.AddRange(index.Findings);
            checks.AddRange(index.Checks.Select(c => c with { Subjects = c.Subjects.Select(i => ids[i]).ToArray() }));
        }
        return new(subjects.OrderBy(pair => pair.Value).Select(pair => pair.Key).ToArray(), [.. checks]) { Findings = [.. findings] };
    }

    public CheckIndex WithExternal(Runner[] runners)
    {
        var external = runners.Where(r => r.Mode == Mode.External).Select(r =>
        {
            var item = r.Owner.Get("InlayTest").Single(i => i["FullPath"] == r.Path);
            var ids = Resolve(item["Verifies"], [r]);
            var parents = ids.Select(i => Subjects[i].Type).ToHashSet();
            ids.UnionWith(Subjects.Index().Where(s => s.Item.Project == r.Owner.Path && parents.Contains(s.Item.Id))
                .Select(s => s.Index));
            return new IndexedCheck(r.Path, r.Owner.Name, Path.GetFileName(r.Path), r.Path, 1, "file", [.. ids])
            {
                Accepted = item["Justification"] is { Length: > 0 } reason ? new() { [Audit.Slow] = reason } : []
            };
        });
        return this with { Checks = [.. Checks, .. external] };
    }

    public Check[] Select(Runner[] runners, string? subject, string? checkName = null)
    {
        var byPath = runners.ToDictionary(r => r.Path);
        var selected = subject == null ? null : Resolve(subject, runners);
        var candidates = Matching(runners, selected);
        if (checkName != null)
        {
            var separator = checkName.LastIndexOf('.');
            var type = checkName[..separator];
            var method = checkName[(separator + 1)..];
            var named = candidates.Where(c => c.Kind is not ("file" or "contract") && c.Method == method &&
                (c.Type == type || c.Type.EndsWith("." + type, StringComparison.Ordinal))).ToArray();
            if (named.Length == 0) throw new InvalidOperationException($"Unknown check '{checkName}'.");
            if (named.Length > 1)
            {
                var options = named.Select(c => $"{c.Type}.{c.Method} ({byPath[c.Runner].Owner.Name}, {c.File}:{c.Line})");
                throw new InvalidOperationException($"Ambiguous check '{checkName}'. Matches: {string.Join(", ", options)}.");
            }
            candidates = named;
        }
        var matches = candidates
            .Select(c => new Check(byPath[c.Runner], c.Type, c.Method, c.File, c.Line, c.Kind,
                c.Subjects.Select(i => Subjects[i].Name).Distinct().Order(StringComparer.Ordinal).ToArray()))
            .ToArray();
        if (subject != null && matches.Length == 0)
            throw new InvalidOperationException($"No matching checks for {subject}.");
        return matches;
    }

    public IEnumerable<IndexedCheck> Matching(Runner[] runners, HashSet<int>? selected)
    {
        var paths = runners.Select(r => r.Path).ToHashSet();
        return Checks.Where(c => paths.Contains(c.Runner) && (selected == null || c.Subjects.Any(selected.Contains)));
    }

    public HashSet<int> Resolve(string subject, Runner[] runners)
    {
        var projects = runners.Select(r => r.Owner.Path).ToHashSet();
        var matches = Subjects.Index().Where(pair => projects.Contains(pair.Item.Project) &&
            (pair.Item.Id == subject || pair.Item.Name == subject ||
             pair.Item.Name.EndsWith("." + subject, StringComparison.Ordinal))).ToArray();
        if (matches.Length == 0) throw new InvalidOperationException($"Unknown subject '{subject}'.");
        var targets = matches.Select(pair => pair.Item);
        if (targets.Select(t => (t.Project, t.Type, t.Name)).Distinct().Count() > 1)
        {
            var options = targets.Select(t => $"{t.Id} ({Path.GetFileName(t.Project)})").Order(StringComparer.Ordinal);
            throw new InvalidOperationException($"Ambiguous subject '{subject}'. Specify a project or symbol ID: {string.Join(", ", options)}.");
        }
        return matches.Select(pair => pair.Index).ToHashSet();
    }
}
