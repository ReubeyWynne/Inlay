using Microsoft.Build.Evaluation;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Inlay.Cli;

internal static class WorkspaceLoader
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static Workspace Load(string solution, string configuration, string? framework)
    {
        solution = Path.GetFullPath(solution);
        var root = Path.GetDirectoryName(solution)!;
        var projects = XElement.Load(solution).Descendants("Project")
            .Select(p => (string?)p.Attribute("Path"))
            .OfType<string>().Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.GetFullPath(p.Replace('\\', '/'), root))
            .Distinct(Paths).Order(Paths).ToArray();

        var imports = new HashSet<string>(Paths);
        var owners = new List<Owner>();
        var diagnostics = new SortedSet<string>(StringComparer.Ordinal);
        var candidates = new HashSet<string>(Paths);
        var claimed = new Dictionary<string, string>(Paths);
        string Relative(string path) => Path.GetRelativePath(root, path);

        using var collection = new ProjectCollection();
        foreach (var project in projects)
        {
            var evaluation = Evaluate(collection, root, project, configuration, framework);
            imports.UnionWith(evaluation.Imports);
            var properties = evaluation.Properties;
            if (properties["InlayProject"].Length > 0) continue;

            var production = evaluation.Files("Compile");
            foreach (var file in production.Where(IsCompanion))
                diagnostics.Add($"INLAY202 {Relative(file)} is compiled into {Relative(project)}.");
            candidates.UnionWith(production.Where(IsCompanion));
            candidates.UnionWith(evaluation.Files("None").Where(IsCompanion));
            candidates.UnionWith(evaluation.Files("Content").Where(IsCompanion));

            if (evaluation.BuildReference is not { } package) continue;
            var version = new[] { package["VersionOverride"], package["Version"],
                evaluation.FindBuild("PackageVersion")?["Version"] }.FirstOrDefault(v => !string.IsNullOrEmpty(v))
                ?? throw new InvalidOperationException($"Cannot resolve the Inlay.Build version for {project}.");

            var companions = evaluation.Files("InlayCompanion");
            foreach (var test in evaluation.Items["InlayTest"])
            {
                var path = test["FullPath"];
                if (!File.Exists(path) || test["Framework"] is not ("node" or "vitest") ||
                    string.IsNullOrWhiteSpace(test["Verifies"]))
                    diagnostics.Add($"INLAY212 {Relative(path)} requires an existing file, Framework (node or vitest) and Verifies.");
            }
            foreach (var file in companions.Concat(evaluation.Files("InlayTest")))
                if (!claimed.TryAdd(file, project))
                    diagnostics.Add($"INLAY209 {Relative(file)} belongs to both {Relative(claimed[file])} and {Relative(project)}.");

            foreach (var file in evaluation.Files("TestSupport"))
                if (File.Exists(file) && ContainsTests(file))
                    diagnostics.Add($"INLAY204 {Relative(file)} contains tests. Move them to a companion file.");

            owners.Add(new Owner(project, properties["TargetFramework"], version, production,
                companions.Distinct(Paths).ToArray(), properties, evaluation.Items));
        }

        foreach (var file in candidates.Except(claimed.Keys, Paths))
            diagnostics.Add($"INLAY201 {Relative(file)} has no enabled owner.");
        if (owners.Count == 0)
            diagnostics.Add("INLAY201 Reference Inlay.Build in at least one production project.");

        return new Workspace(root, solution, configuration, projects, [.. owners], [.. diagnostics], [.. imports]);
    }

    private static bool IsCompanion(string path) =>
        path.EndsWith(".test.cs", StringComparison.Ordinal) || path.EndsWith(".contract.cs", StringComparison.Ordinal);

    private static bool ContainsTests(string file) =>
        CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().SelectMany(m => m.AttributeLists).SelectMany(l => l.Attributes)
            .Any(a => a.Name.GetLastToken().ValueText is "Fact" or "FactAttribute" or "Theory" or "TheoryAttribute"
                or "Test" or "TestAttribute" or "TestCase" or "TestCaseAttribute" or "TestCaseSource" or "TestCaseSourceAttribute" or "ForAll" or "ForAllAttribute");

    private sealed record Evaluation(Dictionary<string, string> Properties, Dictionary<string, Item[]> Items, string[] Imports)
    {
        public Item? BuildReference => FindBuild("PackageReference");

        public Item? FindBuild(string name) => Items[name].FirstOrDefault(
            item => item["Identity"].Equals("Inlay.Build", StringComparison.OrdinalIgnoreCase));

        public string[] Files(string name) => Items[name].Select(item => item["FullPath"]).Order(Paths).ToArray();
    }

    private static Evaluation Evaluate(ProjectCollection collection, string root, string project, string configuration, string? framework)
    {
        Dictionary<string, string> globals = new() { ["Configuration"] = configuration };
        string[] propertyNames = [
            "AssemblyName", "TargetFramework", "TargetFrameworks", "InlayProject", "InlayBuildImported",
            "InlayGapsStrict", "InlayGapsSkipImplementations", "InlayGapExclusions", "InlayTestFramework", "InlaySourceTestFramework", "InlayTUnitVersion",
            "InlayXunitVersion", "InlayNUnitVersion", "InlayNUnitAdapterVersion"
        ];
        string[] itemNames = [
            "Compile", "None", "Content", "InlayCompanion", "InlayTest", "PackageReference", "PackageVersion",
            "TestReference", "TestPackageReference", "TestSupport", "TestImport", "FrameworkReference", "ProjectReference"
        ];

        Evaluation Query()
        {
            var evaluated = collection.LoadProject(project, globals, null);
            var properties = propertyNames.ToDictionary(name => name, evaluated.GetPropertyValue);
            var items = itemNames.ToDictionary(name => name, name => evaluated.GetItems(name)
                .Where(i => name is not ("None" or "Content") || IsCompanion(i.EvaluatedInclude))
                .Select(ReadItem).ToArray());
            var imports = evaluated.Imports.Select(i => i.ImportedProject.FullPath).ToArray();
            collection.UnloadProject(evaluated);
            return new Evaluation(properties, items, imports);
        }

        var evaluation = Query();
        if (evaluation.Properties["TargetFrameworks"] is { Length: > 0 } targets)
        {
            var options = targets.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var selected = framework ?? (options.Length == 1 ? options[0] : null);
            if (selected is null || !options.Contains(selected, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Select --framework for {project} from {targets}.");
            globals["TargetFramework"] = selected;
            evaluation = Query();
        }

        if (evaluation.BuildReference is null || evaluation.Properties["InlayProject"].Length > 0) return evaluation;
        if (evaluation.Properties["InlayBuildImported"] != "true")
        {
            Dotnet.Capture(root, "restore", project, $"-p:Configuration={configuration}");
            evaluation = Query();
            if (evaluation.Properties["InlayBuildImported"] != "true")
                throw new InvalidOperationException($"Missing Inlay.Build targets in {project}. Check package versions and build assets.");
        }
        return evaluation;
    }

    static Item ReadItem(ProjectItem item)
    {
        Dictionary<string, string> metadata = new() { ["Identity"] = item.EvaluatedInclude };
        if (item.ItemType is not ("PackageReference" or "PackageVersion" or "TestPackageReference" or "FrameworkReference"))
            metadata["FullPath"] = item.GetMetadataValue("FullPath");
        if (item.ItemType is not ("Compile" or "None" or "Content" or "InlayCompanion"))
            foreach (var key in new[] { "Version", "VersionOverride", "OutputItemType", "ReferenceOutputAssembly", "Scope", "IsImplicitlyDefined" })
                metadata[key] = item.GetMetadataValue(key);
        if (item.ItemType == "InlayTest")
        {
            metadata["Framework"] = item.GetMetadataValue("Framework");
            metadata["Verifies"] = item.GetMetadataValue("Verifies");
        }
        return new Item(metadata);
    }
}
