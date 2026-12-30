using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace Inlay.Cli;

internal sealed record Outcome(string Runner, string Type, string Method, string Name, string OutcomeName,
    double DurationMs, DateTimeOffset Finished, string? Failure);

internal sealed record Results(string Fingerprint, Outcome[] Cases)
{
    /// <summary>Whether forwarded arguments already configure the TRX report.</summary>
    public static bool OwnsReport(string[] arguments) =>
        arguments.Any(a => a.StartsWith("--report-trx", StringComparison.Ordinal));

    public static Outcome[] Read(IEnumerable<string> reports) => [.. reports.SelectMany(ReadTrx)];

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

    /// <summary>The reports that the verification build writes.</summary>
    public static string[] VerificationReports(Command command, Runner[] runners) => runners
        .Where(r => r.Mode is Mode.Source or Mode.Assembly)
        .Select(r => Path.Combine(Path.GetDirectoryName(r.Path)!, "obj", command.Configuration, r.Owner.Tfm, "inlay", "results.trx")).ToArray();

    public static void Clear(string root) => File.Delete(FileName(root));

    public static void Save(string root, string fingerprint, Outcome[] cases)
    {
        if (cases.Length == 0) return;
        var path = FileName(root);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        File.WriteAllText(temp, JsonSerializer.Serialize(new Results(fingerprint, [.. cases.OrderBy(c => c.Name, StringComparer.Ordinal)])));
        File.Move(temp, path, true);
    }
}
