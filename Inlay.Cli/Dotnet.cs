using System.Diagnostics;

namespace Inlay.Cli;

internal static class Dotnet
{
    public static string Capture(string workingDirectory, params string[] args)
    {
        using var process = Start(workingDirectory, args, true);
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"dotnet {args[0]} failed ({process.ExitCode}). {output}");
        return output;
    }

    public static int Run(string directory, string[] args, string? reports = null)
    {
        using var process = Start(directory, args, false, reports);
        process.WaitForExit();
        return process.ExitCode;
    }

    static Process Start(string directory, string[] args, bool capture, string? reports = null)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = capture,
            UseShellExecute = false
        };
        if (reports == null) info.Environment.Remove("INLAY_REPORTS");
        else info.Environment["INLAY_REPORTS"] = reports;
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new InvalidOperationException("Unable to start dotnet.");
    }
}
