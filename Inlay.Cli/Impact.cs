namespace Inlay.Cli;

internal sealed record Impact(string[] Files, bool All, string Reason, HashSet<IndexedCheck> Checks)
{
    public static Impact Since(string root, string revision, Inspection inspection, CheckIndex index)
    {
        var changes = Changes.Since(root, revision);
        var selected = new HashSet<IndexedCheck>();
        foreach (var file in changes.Files)
        {
            var ranges = changes.Ranges(file);
            var matches = ranges.Any(r => r.End < r.Start) ? [] : inspection.Changes(file, index, ranges);
            if (matches.Length == 0)
                return new(changes.Files, true, $"Uncertain impact of {file}", [.. index.Checks]);
            selected.UnionWith(matches);
        }
        return new(changes.Files, false, "Changed companions and production declarations", selected);
    }
}
