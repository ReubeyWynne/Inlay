using System.Diagnostics;

namespace Inlay.Cli;

internal static class Dotnet
{
    public static string Capture(string workingDirectory, params string[] args)
    {
        var info = Info(workingDirectory, args, null);
        info.RedirectStandardOutput = true;
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Unable to start dotnet.");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"dotnet {args[0]} failed ({process.ExitCode}). {output}");
        return output;
    }

    public static (int Status, string[] Lines) Run(string directory, string[] args, bool live, string? reports = null) =>
        Child.Run(Info(directory, args, reports), live);

    static ProcessStartInfo Info(string directory, string[] args, string? reports)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            UseShellExecute = false
        };
        if (reports == null) info.Environment.Remove("INLAY_REPORTS");
        else info.Environment["INLAY_REPORTS"] = reports;
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }
}
