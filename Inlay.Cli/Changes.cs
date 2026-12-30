using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Inlay.Cli;

/// <summary>The lines of the working tree that differ from a commit.</summary>
internal sealed class Changes
{
    readonly string root;
    readonly string commit;
    readonly HashSet<string> untracked;

    public string[] Files { get; }

    Changes(string root, string commit)
    {
        (this.root, this.commit) = (root, commit);
        untracked = [.. Git("ls-files", "--others", "--exclude-standard", "-z", "--", ".").Split('\0', StringSplitOptions.RemoveEmptyEntries)];
        Files = [.. Git("diff", "--no-renames", "--relative", "--name-only", "-z", commit, "--", ".")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries).Union(untracked).Order(StringComparer.Ordinal)];
    }

    public static Changes Since(string root, string revision) => new(root,
        Run(root, "rev-parse", "--verify", "--end-of-options", revision + "^{commit}")?.Trim()
            ?? throw new InvalidOperationException($"Cannot determine changes since {revision}."));

    /// <summary>The changes that this branch adds to the default branch, or null outside a Git repository.</summary>
    public static Changes? OnBranch(string root)
    {
        if (Run(root, "rev-parse", "--verify", "HEAD^{commit}") is not { } head) return null;
        foreach (var branch in new[] { "origin/HEAD", "origin/main", "origin/master" })
            if (Run(root, "merge-base", "HEAD", branch) is { } start) return new(root, start.Trim());
        return new(root, head.Trim());
    }

    public (int Start, int End)[] Ranges(string file)
    {
        if (untracked.Contains(file)) return [(1, int.MaxValue)];
        var diff = Git("diff", "--no-ext-diff", "--no-textconv", "--no-color", "--unified=0", commit, "--", file);
        return Regex.Matches(diff, @"^@@ -[0-9,]+ \+(\d+)(?:,(\d+))? @@", RegexOptions.Multiline).Select(m =>
        {
            var start = int.Parse(m.Groups[1].Value);
            var count = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 1;
            return (start, start + count - 1);
        }).ToArray();
    }

    string Git(params string[] args) => Run(root, args) ?? throw new InvalidOperationException($"git {args[0]} failed.");

    static string? Run(string root, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        try
        {
            using var git = Process.Start(start)!;
            git.ErrorDataReceived += (_, _) => { };
            git.BeginErrorReadLine();
            var text = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            return git.ExitCode == 0 ? text : null;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }
}
