namespace Inlay.Cli;

internal sealed record Subject(string Project, string Type, string Name, string Id);

internal sealed record IndexedCheck(string Runner, string Type, string Method, string File, int Line, string Kind, int[] Subjects);

internal sealed record CheckIndex(Subject[] Subjects, IndexedCheck[] Checks)
{
    public Check[] Select(Runner[] runners, string? subject)
    {
        var byPath = runners.ToDictionary(r => r.Path);
        var selected = subject == null ? null : Resolve(subject, runners);
        var matches = Checks.Where(c => byPath.ContainsKey(c.Runner) &&
                (selected == null || c.Subjects.Any(selected.Contains)))
            .Select(c => new Check(byPath[c.Runner], c.Type, c.Method, c.File, c.Line, c.Kind,
                c.Subjects.Select(i => Subjects[i].Name).Distinct().Order(StringComparer.Ordinal).ToArray()))
            .ToArray();
        if (subject != null && matches.Length == 0)
            throw new InvalidOperationException($"No matching checks for {subject}.");
        return matches;
    }

    HashSet<int> Resolve(string subject, Runner[] runners)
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
