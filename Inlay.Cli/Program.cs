using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

try { return Execute(args); }
catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }

static int Execute(string[] args)
{
    if (args is not (["generate"] or ["test"] or ["verify"] or ["inspect", ..] or ["test", "--subject", _]))
    {
        Console.Error.WriteLine("dotnet inlay generate | inspect [subject] | test [--subject Type.Member] | verify");
        return 2;
    }

    var root = Directory.GetCurrentDirectory();
    var solution = XElement.Load(Directory.EnumerateFiles(root, "*.slnx").Single());
    var projects = solution.Descendants("Project").Select(p => Path.GetFullPath(p.Attribute("Path")!.Value.Replace('\\','/')))
        .Where(p => p.EndsWith(".csproj")).Distinct().ToArray();
    var owners = projects.Where(p => XElement.Load(p).Descendants("PackageReference")
        .Any(r => (string?)r.Attribute("Include") == "Inlay.Build")).ToArray();
    if (owners.Length != 1) throw new InvalidOperationException("Reference Inlay.Build directly in one project in the solution.");
    var owner = owners.Single();
    var name = Path.GetFileNameWithoutExtension(owner);
    var files = projects.SelectMany(p => Directory.EnumerateFiles(Path.GetDirectoryName(p)!, "*.cs", SearchOption.AllDirectories))
        .Where(p => !Path.GetRelativePath(root, p).Split(Path.DirectorySeparatorChar).Any(d => d is "bin" or "obj"))
        .Where(p => p.EndsWith(".test.cs") || p.EndsWith(".contract.cs")).Distinct().Order().ToArray();
    if (files.Length == 0) throw new InvalidOperationException("No companion files found.");
    var filter = args.Length == 3 && args[0] == "test";
    var selected = new HashSet<(string Kind, string Class, string Method)>();
    if (filter || args[0] == "inspect")
    {
        var terms = args.Skip(filter ? 2 : 1).SelectMany(a => a.Split('.', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        if (terms.Length > 1 && terms[0] == name) terms = terms[1..];
        foreach (var file in files)
        {
            var subject = Path.GetFileName(file).Replace(".source.test.cs","").Replace(".test.cs","").Replace(".contract.cs","");
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file));
            foreach (var method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var labels = method.AttributeLists.SelectMany(a => a.Attributes).Select(a => a.Name.ToString().Split('.').Last()).ToArray();
                var kind = file.EndsWith(".contract.cs") ? "contract" : labels.Contains("ForAll") ? "property"
                    : labels.Any(a => a is "Test" or "Theory" or "Fact") ? "example" : null;
                if (kind == null || method.Modifiers.Any(m => m.RawKind == (int)SyntaxKind.PrivateKeyword)) continue;
                var title = $"{subject}.{method.Identifier.ValueText}";
                if (terms.Length > 0 && !title.Contains(terms[0], StringComparison.OrdinalIgnoreCase)) continue;
                var ids = method.DescendantNodes().OfType<SimpleNameSyntax>().Select(n => n.Identifier.ValueText).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!terms.Skip(1).All(t => ids.Contains(t) || title.Contains(t, StringComparison.OrdinalIgnoreCase))) continue;
                var type = string.Join(".", method.Ancestors().Reverse().Select(n => n switch {
                    BaseNamespaceDeclarationSyntax ns => ns.Name.ToString(), TypeDeclarationSyntax t => t.Identifier.ValueText, _ => null
                }).OfType<string>());
                selected.Add((Kind(file), type, method.Identifier.ValueText));
                Console.WriteLine($"{kind,-10} {title}  {Path.GetRelativePath(root, file)}:{method.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");
            }
        }
        if (selected.Count == 0) throw new InvalidOperationException("No matching checks.");
        if (!filter) return 0;
    }

    var output = Path.Combine(root, "obj", "inlay");
    Directory.CreateDirectory(output);
    var runners = new Dictionary<string,string>();
    var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, UseShellExecute = false };
    string[] query = ["msbuild", owner, "-nologo", "-p:Configuration=Release",
        "-getProperty:TargetFramework,InlayTUnitVersion,InlayXunitVersion", "-getItem:PackageReference,TestReference,TestPackageReference,TestSupport,TestImport,FrameworkReference"];
    foreach (var arg in query) info.ArgumentList.Add(arg);
    using var process = Process.Start(info)!;
    var json = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException(json);
    using var data = JsonDocument.Parse(json);
    string Property(string key) => data.RootElement.GetProperty("Properties").GetProperty(key).GetString()!;
    JsonElement.ArrayEnumerator Items(string key) => data.RootElement.GetProperty("Items").GetProperty(key).EnumerateArray();
    var version = Items("PackageReference").Single(p => Value(p,"Identity") == "Inlay.Build").GetProperty("Version").GetString()!;
    var tfm = Property("TargetFramework");
    if (string.IsNullOrEmpty(tfm)) throw new InvalidOperationException("Select a single TargetFramework.");
    foreach (var group in files.GroupBy(Kind))
    {
        var source = group.Key == "source";
        var contract = group.Key == "contract";
        var assembly = name + (source ? ".Tests.Inlay" : contract ? ".Contracts" : ".Tests");
        var directory = Path.Combine(output, assembly);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, assembly + ".csproj");
        var props = new XElement("PropertyGroup", new XElement("TargetFramework", tfm), new XElement("EnableDefaultCompileItems", false),
            new XElement("IsPackable", false), new XElement("OutputType", contract ? "Library" : "Exe"));
        var items = new XElement("ItemGroup");
        var project = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"), props, items);
        var reference = Item("ProjectReference", owner);
        items.Add(reference);
        foreach (var framework in Items("FrameworkReference").Where(x => Value(x,"IsImplicitlyDefined") != "true" && Value(x,"Identity") != "Microsoft.NETCore.App"))
            items.Add(Item("FrameworkReference", Value(framework,"Identity")));
        if (source)
        {
            if (group.Any(p => !p.StartsWith(Path.GetDirectoryName(owner)! + Path.DirectorySeparatorChar)))
                throw new InvalidOperationException("Source companions must belong to the project referencing Inlay.Build.");
            reference.SetAttributeValue("ReferenceOutputAssembly", false);
            props.Add(new XElement("InlayProject", owner), new XElement("TUnitReflectionScanner", true),
                new XElement("EnableTUnitSourceGeneration", false), new XElement("StartupObject", assembly + ".MicrosoftTestingPlatformEntryPoint"));
            items.Add(Package("TUnit", Property("InlayTUnitVersion") is { Length: > 0 } t ? t : "1.95.7"), Item("Using","TUnit.Core"));
            foreach (var id in new[] { "Build", "CsCheck", "Compilation", "Static" }) items.Add(Package("Inlay." + id, version));
            foreach (var import in Items("TestImport")) project.Add(new XElement("Import", new XAttribute("Project",Value(import,"FullPath"))));
        }
        else
        {
            items.Add(group.Select(p => Item("Compile", p)));
            if (!contract)
            {
                items.Add(Package("xunit.v3", Property("InlayXunitVersion") is { Length: > 0 } x ? x : "4.0.3"), Item("Using","Xunit"));
                items.Add(Items("TestSupport").Select(p => Item("Compile",Value(p,"FullPath"))));
            }
            foreach (var dep in Items("TestReference"))
            {
                var analyzer = Value(dep,"OutputItemType") == "Analyzer";
                if (contract && !analyzer) continue;
                var item = Item("ProjectReference",Value(dep,"FullPath"));
                if (analyzer)
                {
                    item.SetAttributeValue("OutputItemType","Analyzer");
                    item.SetAttributeValue("ReferenceOutputAssembly",!contract);
                }
                items.Add(item);
            }
        }
        if (!contract)
            foreach (var dep in Items("TestPackageReference").Where(d => (Value(d,"Scope") == "source") == source))
                items.Add(Package(Value(dep,"Identity"),Value(dep,"Version")));
        Save(project,path);
        runners.Add(group.Key,path);
    }
    var generated = Path.Combine(output, "Verification.slnx");
    Save(new XElement("Solution", projects.Concat(runners.Values).Select(p =>
        new XElement("Project", new XAttribute("Path", Path.GetRelativePath(output, p).Replace('\\', '/'))))), generated);
    Console.WriteLine(generated);
    if (args[0] == "generate") return 0;
    var status = Run("build", generated, "-c", "Release", "-p:VerifyOnBuild=" + (args[0] == "verify" ? "true" : "false"));
    if (status != 0) return status;
    if (args[0] == "test" && !filter)
        return runners.Keys.All(k => k == "contract") ? 0 : Run("test", "--solution", generated, "-c", "Release", "--no-build");
    if (args[0] == "verify")
        return runners.TryGetValue("test", out var tests) ? Run("test", "--project", tests, "-c", "Release", "--no-build") : 0;
    foreach (var group in selected.Where(s => s.Kind != "contract").GroupBy(s => s.Kind))
    {
        var options = new List<string> { "test", "--project", runners[group.Key], "-c", "Release", "--no-build", "--" };
        if (group.Key == "source")
        {
            options.Add("--treenode-filter");
            options.Add("/*/*/*/(" + string.Join("|", group.Select(m => m.Method).Distinct()) + ")");
        }
        else
        {
            options.Add("--filter-method");
            options.AddRange(group.Select(m => m.Class + "." + m.Method));
        }
        status = Run(options.ToArray());
        if (status != 0) return status;
    }
    return 0;
}

static string Kind(string file) => file.EndsWith(".contract.cs") ? "contract" : file.EndsWith(".source.test.cs") ? "source" : "test";
static string Value(JsonElement item, string key) => item.TryGetProperty(key,out var value) ? value.GetString()! : "";
static XElement Item(string kind, string include) => new(kind, new XAttribute("Include",include));
static XElement Package(string id, string version) => new("PackageReference",new XAttribute("Include",id),new XAttribute("Version",version),new XAttribute("PrivateAssets","all"));
static void Save(XElement xml, string path)
{
    var content = xml.ToString();
    if (!File.Exists(path) || File.ReadAllText(path) != content) File.WriteAllText(path, content);
}

static int Run(params string[] arguments)
{
    var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);
    using var process = Process.Start(start)!;
    process.WaitForExit();
    return process.ExitCode;
}
