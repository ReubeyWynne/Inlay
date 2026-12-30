using System.Diagnostics;

namespace Inlay.Cli;

/// <summary>Runs a build or test process. Its output appears only when the reader needs it.</summary>
internal static class Child
{
    /// <summary>Returns the lines that a quiet run held back. A live run writes them as they arrive and returns none.</summary>
    public static (int Status, string[] Lines) Run(ProcessStartInfo info, bool live)
    {
        info.UseShellExecute = false;
        info.RedirectStandardOutput = info.RedirectStandardError = !live;
        var lines = new List<string>();
        using var process = new Process { StartInfo = info };
        if (!live)
        {
            void Hold(object _, DataReceivedEventArgs e)
            {
                if (e.Data != null) lock (lines) lines.Add(e.Data);
            }
            process.OutputDataReceived += Hold;
            process.ErrorDataReceived += Hold;
        }
        process.Start();
        if (!live)
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        process.WaitForExit();
        return (process.ExitCode, [.. lines]);
    }

    public static void Write(IEnumerable<string> lines)
    {
        foreach (var line in lines) Console.WriteLine(line);
    }

    /// <summary>The distinct compiler and MSBuild warnings, which a passing build must still show.</summary>
    public static IEnumerable<string> Warnings(IEnumerable<string> lines) =>
        lines.Select(l => l.Trim()).Where(l => l.Contains(": warning ", StringComparison.Ordinal)).Distinct();
}
