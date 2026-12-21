using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace Inlay.Cli;

internal sealed record Outcome(string Runner, string Type, string Method, string Name, string OutcomeName,
    double DurationMs, DateTimeOffset Finished, string? Failure);

internal sealed record Results(string Fingerprint, Outcome[] Cases)
{
    static IEnumerable<Outcome> ReadTrx(string path)
    {
        var root = XElement.Load(path);
        if (root.Name.LocalName != "TestRun") throw new InvalidDataException($"Invalid TRX report {path}.");
        var ns = root.Name.Namespace;
        var methods = root.Descendants(ns + "UnitTest")
            .ToDictionary(t => (string)t.Attribute("id")!, t => t.Element(ns + "TestMethod")!);
        foreach (var result in root.Descendants(ns + "UnitTestResult"))
        {
            if (!methods.TryGetValue((string)result.Attribute("testId")!, out var method)) continue;
            var name = (string)method.Attribute("name")!;
            yield return new(Path.GetFileNameWithoutExtension((string)method.Attribute("codeBase")!),
                (string)method.Attribute("className")!, name, (string)result.Attribute("testName")!,
                (string)result.Attribute("outcome")!, TimeSpan.Parse((string?)result.Attribute("duration") ?? "0",
                    CultureInfo.InvariantCulture).TotalMilliseconds, (DateTimeOffset)result.Attribute("endTime")!,
                result.Element(ns + "Output")?.Element(ns + "ErrorInfo")?.Element(ns + "Message")?.Value);
        }
    }

    static string FileName(string root) => Path.Combine(root, "obj", "inlay", "last-run.json");

    public static Results? Load(string root)
    {
        var path = FileName(root);
        return File.Exists(path) ? JsonSerializer.Deserialize<Results>(File.ReadAllText(path)) : null;
    }

    public static int Run(Command command, Workspace workspace, Runner[] runners, string directory, Func<int> execute)
    {
        var path = FileName(workspace.Root);
        File.Delete(path);
        var before = BuildIndex.SourceStamp(command, workspace, runners);
        var reports = runners.Where(r => r.Mode is Mode.Source or Mode.Assembly)
            .Select(r => Path.Combine(Path.GetDirectoryName(r.Path)!, "obj", command.Configuration, r.Owner.Tfm, "inlay", "results.trx")).ToArray();
        if (command.Verb == "verify")
            foreach (var report in reports.Where(File.Exists)) File.Delete(report);
        else Directory.CreateDirectory(directory);

        var status = execute();
        if (command.Verb == "test") reports = Directory.GetFiles(directory, "*.trx");
        var cases = reports.Where(File.Exists).SelectMany(ReadTrx).OrderBy(c => c.Name, StringComparer.Ordinal).ToArray();
        if (command.Record) Directory.Delete(directory, recursive: true);
        if (cases.Length > 0)
        {
            var temp = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllText(temp, JsonSerializer.Serialize(new Results(before, cases)));
            File.Move(temp, path, true);
        }
        return status;
    }
}
