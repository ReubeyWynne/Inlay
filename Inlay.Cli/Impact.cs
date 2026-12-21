using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Inlay.Cli;

internal sealed record Impact(string[] Files, bool All, string Reason, HashSet<IndexedCheck> Checks)
{
    public static Impact Since(string root, string revision, Inspection inspection, CheckIndex index)
    {
        string Git(params string[] args)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var git = Process.Start(start)!;
            var text = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            if (git.ExitCode != 0) throw new InvalidOperationException($"Cannot determine changes since {revision}.");
            return text;
        }

        var commit = Git("rev-parse", "--verify", "--end-of-options", revision + "^{commit}").Trim();
        var files = (Git("diff", "--no-renames", "--relative", "--name-only", "-z", commit, "--", ".") +
            Git("ls-files", "--others", "--exclude-standard", "-z", "--", "."))
            .Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct().Order(StringComparer.Ordinal).ToArray();
        var selected = new HashSet<IndexedCheck>();
        foreach (var file in files)
        {
            var diff = Git("diff", "--no-ext-diff", "--no-textconv", "--no-color", "--unified=0", commit, "--", file);
            var ranges = Regex.Matches(diff, @"^@@ -[0-9,]+ \+(\d+)(?:,(\d+))? @@", RegexOptions.Multiline).Select(m =>
            {
                var start = int.Parse(m.Groups[1].Value);
                var count = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 1;
                return (Start: start, End: start + count - 1);
            }).ToArray();
            var matches = ranges.Any(r => r.End < r.Start) ? [] : inspection.Changes(file, index, ranges);
            if (matches.Length == 0)
                return new(files, true, $"Uncertain impact of {file}", [.. index.Checks]);
            selected.UnionWith(matches);
        }
        return new(files, false, "Changed companions and production declarations", selected);
    }
}
