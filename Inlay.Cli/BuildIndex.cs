using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Inlay.Cli;

internal sealed record BuildIndex(string Fingerprint, string[] Inputs, Runner[] Runners, CheckIndex Index)
{
    const int ChecksumSize = SHA256.HashSizeInBytes;

    static string FileName(Command command, string? project)
    {
        var key = JsonSerializer.SerializeToUtf8Bytes(new { command.Solution, command.Configuration, command.Framework, project });
        return Path.Combine(Path.GetDirectoryName(command.Solution)!, "obj", "inlay", "index",
            Convert.ToHexString(SHA256.HashData(key)) + ".idx");
    }

    public static BuildIndex? Read(Command command)
    {
        if (command.Project is { } project)
        {
            var name = project.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(project) : project;
            if (Load(command, name) is { } scoped) return scoped;
        }
        return Load(command, null);
    }

    static BuildIndex? Load(Command command, string? project)
    {
        var path = FileName(command, project);
        var result = ReadFile(path);
        if (result == null) return null;
        try { return result.Fingerprint == Stamp(command, path, result.Inputs, result.Runners) ? result : null; }
        catch (IOException) { return null; }
    }

    static BuildIndex? ReadFile(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length <= ChecksumSize || !SHA256.HashData(bytes.AsSpan(ChecksumSize)).AsSpan().SequenceEqual(bytes.AsSpan(0, ChecksumSize)))
                return null;
            return JsonSerializer.Deserialize<BuildIndex>(bytes.AsSpan(ChecksumSize));
        }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
    }

    public static CheckIndex Update(Command command, Workspace workspace, Runner[] runners)
    {
        var scope = command.Project == null ? null : runners[0].Owner.Name;
        var path = FileName(command, scope);
        var inputs = InputsFor(workspace, runners).Distinct().Order(StringComparer.Ordinal).ToArray();
        var fingerprint = Stamp(command, path, inputs, runners);
        if (ReadFile(path) is { } previous && previous.Fingerprint == fingerprint && inputs.SequenceEqual(previous.Inputs)) return previous.Index;
        var managed = runners.Where(r => r.Mode != Mode.External).ToArray();
        var index = CheckIndex.Combine(managed.Select(r => ReadChecks(workspace, r)));
        var standalone = runners.Where(r => r.Mode == Mode.External && !managed.Any(m => m.Owner == r.Owner)).ToArray();
        if (standalone.Length > 0)
        {
            var symbols = Discovery.Scan(workspace, standalone).Subjects;
            index = index with { Subjects = [.. index.Subjects.Concat(symbols).Distinct()] };
        }
        index = index.WithExternal(runners);
        var compact = runners.Select(r => r with
        {
            Owner = r.Owner with { Production = [], Companions = [], Properties = [], Items = [] }, Files = []
        }).ToArray();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new BuildIndex(fingerprint, inputs, compact, index));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var file = File.Create(temp))
            {
                file.Write(SHA256.HashData(bytes));
                file.Write(bytes);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
        return index;
    }

    static string CheckFile(Workspace workspace, Runner runner) =>
        Path.Combine(Path.GetDirectoryName(runner.Path)!, "obj", workspace.Configuration + ".inlay-checks");

    static IndexData ReadChecks(Workspace workspace, Runner runner) =>
        JsonSerializer.Deserialize<IndexData>(File.ReadAllBytes(CheckFile(workspace, runner)))!;

    public static string SourceStamp(Command command, Workspace workspace, Runner[] runners) =>
        Stamp(command, FileName(command, null), [.. SourceInputs(workspace)], runners);

    static IEnumerable<string> SourceInputs(Workspace workspace)
    {
        yield return Path.Combine(workspace.Root, "obj", "inlay", "Verification.slnx");
        yield return Path.Combine(workspace.Root, "obj", "inlay", "Verifies.g.cs");
        yield return workspace.Solution;
        foreach (var path in workspace.Projects.Concat(workspace.Imports)) yield return path;
        foreach (var owner in workspace.Owners)
        {
            foreach (var file in owner.Production.Concat(owner.Companions)) yield return file;
            foreach (var item in owner.Get("TestImport").Concat(owner.Get("TestSupport"))) yield return item["FullPath"];
        }
        foreach (var test in workspace.Owners.SelectMany(o => o.Get("InlayTest"))) yield return test["FullPath"];
    }

    static IEnumerable<string> InputsFor(Workspace workspace, Runner[] runners)
    {
        foreach (var file in SourceInputs(workspace)) yield return file;
        foreach (var runner in runners)
        {
            yield return runner.Path;
            if (runner.Mode == Mode.External) continue;
            yield return CheckFile(workspace, runner);
            var list = Path.Combine(Path.GetDirectoryName(runner.Path)!, "obj", workspace.Configuration + ".inlay-inputs");
            yield return list;
            foreach (var file in File.ReadLines(list)) yield return file;
        }
    }

    static string Stamp(Command command, string indexPath, string[] inputs, Runner[] runners)
    {
        var root = Path.GetDirectoryName(command.Solution)!;
        var hash = new XxHash128();
        var content = new XxHash128();
        Span<byte> digest = stackalloc byte[16];
        hash.Append(Encoding.UTF8.GetBytes(indexPath));
        hash.Append(typeof(BuildIndex).Module.ModuleVersionId.ToByteArray());
        foreach (var path in inputs.Concat(Sources(root, runners.Any(r => r.Mode == Mode.External))).Distinct().Order(StringComparer.Ordinal))
        {
            hash.Append(Encoding.UTF8.GetBytes(path));
            using var stream = File.OpenRead(path);
            content.Append(stream);
            content.GetHashAndReset(digest);
            hash.Append(digest);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    static IEnumerable<string> Sources(string root, bool javascript)
    {
        foreach (var file in Directory.EnumerateFiles(root))
            if ((javascript && Path.GetExtension(file) is ".js" or ".mjs" or ".cjs" or ".ts" or ".tsx" or ".jsx" or ".mts" or ".cts")
                || Path.GetExtension(file) is ".cs" or ".csproj" or ".props" or ".targets" or ".slnx" or ".editorconfig" or ".globalconfig"
                || Path.GetFileName(file) == "global.json")
                yield return file;
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            if (Path.GetFileName(directory) is "bin" or "obj" or ".git" or ".cache" or "node_modules" ||
                File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach (var file in Sources(directory, javascript)) yield return file;
        }
    }
}
