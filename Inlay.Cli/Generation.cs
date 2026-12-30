using System.Text.Json;
using System.Xml.Linq;

namespace Inlay.Cli;

internal static class Generation
{
    internal const string VerifiesSource = """
        #nullable enable
        global using Inlay;

        namespace Inlay
        {
            [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Method, AllowMultiple = true)]
            internal sealed class VerifiesAttribute : System.Attribute
            {
                public VerifiesAttribute(System.Type type, string? member = null) { }
            }
        }
        """;

    public static Runner[] Create(Workspace workspace, bool write)
    {
        var output = Path.Combine(workspace.Root, "obj", "inlay");
        var runners = workspace.Owners.SelectMany(owner => owner.Companions.GroupBy(CompilationMode)
            .Select(group => CreateRunner(output, owner, group.Key, group.ToArray()))).ToArray();

        var collision = runners.GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (collision != null)
            throw new InvalidOperationException($"Duplicate runner {collision.Key} for {string.Join(", ", collision.Select(r => r.Owner.Path))}.");

        var projects = workspace.Projects.Concat(runners.Select(r => r.Path));
        Ensure(Solution(output, projects), Path.Combine(output, "Verification.slnx"), write);
        Ensure(VerifiesSource, Path.Combine(output, "Verifies.g.cs"), write);
        var assemblies = workspace.Owners.ToDictionary(o => o.Get("AssemblyName", o.Name), o => o.Path);
        foreach (var runner in runners)
        {
            var owner = runner.Owner with { Companions = [], Items = [], Properties = [],
                Production = runner.Mode == Mode.Source ? runner.Owner.Production : [] };
            var input = new IndexInput(runner with { Owner = owner }, assemblies);
            Ensure(JsonSerializer.Serialize(input), Path.Combine(Path.GetDirectoryName(runner.Path)!, "inlay.runner.json"), write);
            Ensure(Project(runner).ToString(), runner.Path, write);
        }

        var external = workspace.Owners.SelectMany(owner => owner.Get("InlayTest")
            .Select(test => new Runner(owner, Mode.External, test["Framework"], test["FullPath"], [])));
        return [.. runners, .. external];
    }

    static void Ensure(string content, string path, bool write)
    {
        if (File.Exists(path) && File.ReadAllText(path) == content) return;
        if (!write)
            throw new InvalidOperationException($"Missing or stale project input {path}. Run dotnet inlay test before --no-build.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public static string DiscoverySolution(Workspace workspace, Runner[] runners)
    {
        var directory = Path.Combine(workspace.Root, "obj", "inlay", "discovery");
        var owners = runners.Select(r => r.Owner).Distinct().ToArray();
        var name = owners.Length == 1 ? owners[0].Name + ".Tests" : "All";
        var path = Path.Combine(directory, name + ".slnx");
        var projects = owners.Select(o => o.Path).Concat(runners.Where(r => r.Mode != Mode.External).Select(r => r.Path));
        Ensure(Solution(directory, projects), path, write: true);
        return path;
    }

    static string Solution(string directory, IEnumerable<string> projects) =>
        new XElement("Solution", projects.Select(path =>
            new XElement("Project", new XAttribute("Path", Path.GetRelativePath(directory, path).Replace('\\', '/'))))).ToString();

    static Mode CompilationMode(string file) =>
        file.EndsWith(".source.test.cs", StringComparison.OrdinalIgnoreCase) ? Mode.Source :
        file.EndsWith(".contract.cs", StringComparison.OrdinalIgnoreCase) ? Mode.Contract : Mode.Assembly;

    static Runner CreateRunner(string output, Owner owner, Mode mode, string[] files)
    {
        var preference = owner.Get("InlayTestFramework", "xunit");
        var (suffix, framework) = mode switch
        {
            Mode.Contract => (".Contracts", "contract"),
            Mode.Source => (".Tests.Inlay", owner.Get("InlaySourceTestFramework", preference)),
            _ => (".Tests", preference)
        };
        var name = owner.Name + suffix;
        var path = Path.Combine(output, name, name + ".csproj");
        framework = framework.Trim().ToLowerInvariant();
        if (mode != Mode.Contract && framework is not ("xunit" or "tunit" or "nunit"))
            throw new InvalidOperationException($"{owner.Path} uses unsupported test framework '{framework}'. Choose xunit, tunit or nunit.");
        return new Runner(owner, mode, framework, path, files);
    }

    static XElement Project(Runner runner)
    {
        var owner = runner.Owner;
        var source = runner.Mode == Mode.Source;
        var contract = runner.Mode == Mode.Contract;
        var props = new XElement("PropertyGroup",
            new XElement("InlayGenerated", true),
            new XElement("TargetFramework", owner.Tfm),
            new XElement("EnableDefaultCompileItems", false),
            new XElement("IsPackable", false),
            new XElement("OutputType", contract ? "Library" : "Exe"));
        var reference = Include("ProjectReference", owner.Path);
        var items = new XElement("ItemGroup", reference, Include("Compile", "../Verifies.g.cs"),
            runner.Files.Select(file => Include("Compile", file)));
        var project = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"), props, items);
        foreach (var framework in owner.Get("FrameworkReference"))
            if (framework["IsImplicitlyDefined"] != "true" && framework["Identity"] != "Microsoft.NETCore.App")
                items.Add(Include("FrameworkReference", framework["Identity"]));

        if (source)
        {
            props.Add(new XElement("InlayProject", owner.Path));
            reference.SetAttributeValue("ReferenceOutputAssembly", false);
            items.Add(owner.Production.Select(file => Include("Compile", file)));
            items.Add(Package("Inlay.Static", owner.Version),
                Package("Inlay.Compilation", owner.Version));
            foreach (var dependency in owner.Get("ProjectReference"))
                items.Add(ProjectReference(dependency, false));
            foreach (var dependency in owner.Get("PackageReference"))
                if (dependency["IsImplicitlyDefined"] != "true" && !dependency["Identity"].StartsWith("Inlay.", StringComparison.OrdinalIgnoreCase))
                    items.Add(Package(dependency["Identity"], dependency["Version"]));
            foreach (var import in owner.Get("TestImport"))
                project.Add(new XElement("Import", new XAttribute("Project", import["FullPath"])));
        }

        bool InScope(Item item) => string.Equals(item["Scope"], "source", StringComparison.OrdinalIgnoreCase) == source;
        foreach (var dependency in owner.Get("TestReference").Where(InScope))
            if (!contract || dependency["OutputItemType"] == "Analyzer")
                items.Add(ProjectReference(dependency, contract));

        if (!contract)
        {
            items.Add(Package("Inlay.Build", owner.Version));
            // The CLI sets INLAY_REPORTS so that every run records durations. Other test projects in the solution are unaffected.
            props.Add(new XElement("StartArguments", new XAttribute("Condition", "'$(INLAY_REPORTS)' != ''"),
                "$(StartArguments) --report-trx --report-trx-filename \"$(INLAY_REPORTS)/$(MSBuildProjectName).trx\""));
            if (runner.Framework != "tunit")
                items.Add(Package("Microsoft.Testing.Extensions.TrxReport", "2.5.2"));
            AddFramework(runner, props, items);
            foreach (var support in owner.Get("TestSupport").Where(InScope))
                items.Add(Include("Compile", support["FullPath"]));
            foreach (var dependency in owner.Get("TestPackageReference").Where(InScope))
                items.Add(Package(dependency["Identity"], dependency["Version"]));
        }
        props.Add(new XElement("InlayIndexPath", "$(MSBuildProjectDirectory)/obj/$(Configuration).inlay-checks"));
        items.Add(Include("CompilerVisibleProperty", "InlayIndexPath"));
        var indexing = new XElement("ItemGroup", new XAttribute("Condition", "'$(DesignTimeBuild)' != 'true'"),
            Include("Analyzer", typeof(IndexAnalyzer).Assembly.Location),
            Include("AdditionalFiles", "inlay.runner.json"),
            Include("CustomAdditionalCompileOutputs", "$(InlayIndexPath)"),
            Include("FileWrites", "$(InlayIndexPath)"));
        project.Add(indexing);
        project.Add(XElement.Parse("""
            <Target Name="InlayCheckIndex" AfterTargets="CoreCompile" Condition="'$(DesignTimeBuild)' != 'true'">
              <ItemGroup>
                <_InlayIndexer Include="@(Analyzer)" Condition="'%(Analyzer.Filename)' == 'Inlay.Indexer'" />
              </ItemGroup>
              <Error Code="INLAY213"
                     Condition="'$(VerifyOnBuild)' == 'true' and '$(OutputType)' == 'Exe' and '$(InlaySupportsRunnerVerification)' != 'true'"
                     Text="Update Inlay.Build to match Inlay.Cli before running verification." />
              <Error Code="INLAY211"
                     Condition="'$(_SkipAnalyzers)' == 'true' or '@(_InlayIndexer)' == '' or !Exists('$(InlayIndexPath)')"
                     Text="Inlay requires its indexing analyser. Enable analysers for generated verification projects and rebuild." />
            </Target>
            """));
        project.Add(new XElement("Target", new XAttribute("Name", "InlayIndexInputs"),
            new XAttribute("AfterTargets", "Build"), new XAttribute("Condition", "'$(DesignTimeBuild)' != 'true'"),
            new XElement("WriteLinesToFile",
                new XAttribute("File", "$(MSBuildProjectDirectory)/obj/$(Configuration).inlay-inputs"),
                new XAttribute("Lines", "$(TargetPath);@(Compile->'%(FullPath)');@(AdditionalFiles->'%(FullPath)');@(Analyzer->'%(FullPath)');@(ReferencePath->'%(FullPath)');@(EditorConfigFiles->'%(FullPath)')"),
                new XAttribute("Overwrite", true), new XAttribute("WriteOnlyWhenDifferent", true))));
        return project;
    }

    static void AddFramework(Runner runner, XElement props, XElement items)
    {
        var owner = runner.Owner;
        if (runner.Framework == "xunit")
        {
            props.Add(new XElement("UseMicrosoftTestingPlatformRunner", true));
            items.Add(Package("xunit.v3", owner.Get("InlayXunitVersion", "4.0.3")), Include("Using", "Xunit"));
            return;
        }

        if (runner.Framework == "nunit")
        {
            props.Add(new XElement("EnableNUnitRunner", true));
            items.Add(Package("NUnit", owner.Get("InlayNUnitVersion", "4.4.0")),
                Package("NUnit3TestAdapter", owner.Get("InlayNUnitAdapterVersion", "6.3.1")),
                Include("Using", "NUnit.Framework"));
            return;
        }

        var assembly = Path.GetFileNameWithoutExtension(runner.Path);
        props.Add(new XElement("TUnitReflectionScanner", true),
            new XElement("EnableTUnitSourceGeneration", false),
            new XElement("StartupObject", assembly + ".MicrosoftTestingPlatformEntryPoint"));
        items.Add(Package("TUnit", owner.Get("InlayTUnitVersion", "1.95.7")), Include("Using", "TUnit.Core"),
            Package("Inlay.CsCheck", owner.Version));
    }

    static XElement ProjectReference(Item dependency, bool contract)
    {
        var reference = Include("ProjectReference", dependency["FullPath"]);
        if (dependency["OutputItemType"] == "Analyzer")
        {
            reference.SetAttributeValue("OutputItemType", "Analyzer");
            reference.SetAttributeValue("ReferenceOutputAssembly", !contract && dependency["ReferenceOutputAssembly"] != "false");
        }
        else if (dependency["ReferenceOutputAssembly"] == "false")
            reference.SetAttributeValue("ReferenceOutputAssembly", false);
        return reference;
    }

    static XElement Include(string type, string path) => new(type, new XAttribute("Include", path));

    static XElement Package(string id, string version)
    {
        var package = Include("PackageReference", id);
        if (version.Length > 0) package.SetAttributeValue("Version", version);
        package.SetAttributeValue("PrivateAssets", "all");
        return package;
    }
}
