using System.Text.RegularExpressions;

namespace Inlay.Cli;

/// <summary>The pauses of a constant length in one script, which cost their full time even when the page is ready.</summary>
internal sealed partial record FixedWaits(string File, int Count, TimeSpan Total, int Line)
{
    /// <summary>Reads a test file and the scripts that it names, and returns the script whose waits add up to the most time.</summary>
    public static FixedWaits? Longest(string path)
    {
        var seen = new HashSet<string>();
        var pending = new Queue<string>([Path.GetFullPath(path)]);
        FixedWaits? longest = null;
        while (pending.TryDequeue(out var file))
        {
            if (!seen.Add(file) || !System.IO.File.Exists(file)) continue;
            var text = Comment().Replace(System.IO.File.ReadAllText(file), "");
            foreach (Match script in Script().Matches(text))
                if (!script.Value.Contains("node_modules"))
                    pending.Enqueue(Path.GetFullPath(script.Groups[1].Value, Path.GetDirectoryName(file)!));
            var waits = Wait().Matches(text);
            if (waits.Count == 0) continue;
            var total = TimeSpan.FromMilliseconds(waits.Sum(w => double.Parse(w.Groups[1].Value.Replace("_", ""))));
            if (longest == null || total > longest.Total)
                longest = new(file, waits.Count, total, text.AsSpan(0, waits[0].Index).Count('\n') + 1);
        }
        return longest;
    }

    [GeneratedRegex(@"^[ \t]*//.*$", RegexOptions.Multiline)]
    private static partial Regex Comment();

    [GeneratedRegex("""['"]([^'"\s:]+\.[cm]?[jt]s)['"]""")]
    private static partial Regex Script();

    // A setTimeout that only resolves a promise is a pause. One that rejects is a time limit.
    [GeneratedRegex(@"(?:\bwaitForTimeout\(|\bsetTimeout\(\s*(?!rej)\w+\s*,)\s*(\d[\d_]{0,8})\s*\)")]
    private static partial Regex Wait();
}
