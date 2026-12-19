using System.Reflection;

namespace Inlay;

public sealed class ProductionAssembly
{
    readonly Assembly assembly;

    ProductionAssembly(string path) => assembly = Assembly.LoadFile(Path.GetFullPath(path));

    public static ProductionAssembly Load(string path) => new(path);

    public ProductionAssembly ExcludesFixturesFrom(Assembly runner)
    {
        var names = assembly.GetTypes().Select(t => t.FullName).ToHashSet();
        foreach (var type in runner.GetTypes())
            if (names.Contains(type.FullName) && type.GetMethods().Any(m =>
                m.CustomAttributes.Any(a => a.AttributeType.FullName == "TUnit.Core.TestAttribute")))
                throw new InvalidOperationException($"Production contains {type.FullName}");
        return this;
    }

    public ProductionAssembly ExcludesReferences(params string[] names)
    {
        foreach (var reference in assembly.GetReferencedAssemblies())
            if (names.Any(n => reference.Name == n || reference.Name!.StartsWith(n + ".", StringComparison.Ordinal)))
                throw new InvalidOperationException($"Production references {reference}");
        return this;
    }
}
