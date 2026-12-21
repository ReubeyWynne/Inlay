using Microsoft.CodeAnalysis;

namespace Inlay.Cli;

internal sealed record Fixture(string Type, string Lifetime, string? Setup = null);
internal sealed record Infrastructure(Fixture[] Fixtures, string[] Requires)
{
    public static Infrastructure Read(IMethodSymbol method)
    {
        var fixtures = new HashSet<Fixture>();
        var requires = new SortedSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var type = method.ContainingType;

        void Dependencies(INamedTypeSymbol dependency)
        {
            if (!visited.Add(dependency)) return;
            if (dependency.ContainingNamespace.ToDisplayString().StartsWith("Testcontainers.", StringComparison.Ordinal))
            {
                requires.Add("Docker");
                if (dependency.ContainingNamespace.ToDisplayString() == "Testcontainers.PostgreSql")
                    requires.Add("PostgreSQL");
            }
            if (!SymbolEqualityComparer.Default.Equals(dependency.ContainingAssembly, method.ContainingAssembly)) return;
            Requirements(dependency);
            foreach (var member in dependency.GetMembers())
            {
                if (member is IFieldSymbol { Type: INamedTypeSymbol field }) Dependencies(field);
                if (member is IPropertySymbol { Type: INamedTypeSymbol property }) Dependencies(property);
            }
            foreach (var parameter in dependency.InstanceConstructors.SelectMany(c => c.Parameters))
                if (parameter.Type is INamedTypeSymbol parameterType) Dependencies(parameterType);
        }

        void Requirements(ISymbol symbol)
        {
            foreach (var attribute in symbol.GetAttributes())
                if (attribute.AttributeClass?.ToDisplayString() is "Xunit.TraitAttribute" or "NUnit.Framework.PropertyAttribute" or "TUnit.Core.PropertyAttribute"
                    && attribute.ConstructorArguments is [{ Value: "Requires" }, { Value: string name }])
                    requires.Add(name);
        }

        void Register(INamedTypeSymbol fixture, string lifetime, string? setup = null)
        {
            fixtures.Add(new(fixture.ToDisplayString(), lifetime, setup));
            Dependencies(fixture);
        }

        Requirements(method);
        Dependencies(type);
        foreach (var fixture in type.AllInterfaces)
            if (fixture.OriginalDefinition.ToDisplayString() == "Xunit.IClassFixture<TFixture>" &&
                fixture.TypeArguments[0] is INamedTypeSymbol shared) Register(shared, "class");

        foreach (var attribute in method.ContainingAssembly.GetAttributes())
            if (attribute.AttributeClass?.ToDisplayString() == "Xunit.AssemblyFixtureAttribute" &&
                attribute.ConstructorArguments.FirstOrDefault().Value is INamedTypeSymbol shared) Register(shared, "assembly");

        foreach (var attribute in type.GetAttributes().Concat(method.GetAttributes()))
        {
            var name = attribute.AttributeClass;
            if (name?.ContainingNamespace.ToDisplayString() == "Xunit" && name.Name == "CollectionAttribute")
            {
                var key = attribute.ConstructorArguments.FirstOrDefault().Value ?? name.TypeArguments.FirstOrDefault();
                var definition = key as INamedTypeSymbol;
                if (key is string label)
                    definition = Types(method.ContainingAssembly.GlobalNamespace).FirstOrDefault(t => t.GetAttributes().Any(a =>
                        a.AttributeClass?.ToDisplayString() == "Xunit.CollectionDefinitionAttribute" &&
                        Equals(a.ConstructorArguments.FirstOrDefault().Value, label)));
                if (definition == null) continue;
                foreach (var fixture in definition.AllInterfaces)
                    if (fixture.OriginalDefinition.ToDisplayString() == "Xunit.ICollectionFixture<TFixture>" &&
                        fixture.TypeArguments[0] is INamedTypeSymbol shared) Register(shared, "collection");
            }
            if (name?.ContainingNamespace.ToDisplayString() == "TUnit.Core" && name.Name == "ClassDataSourceAttribute")
            {
                var shared = EnumName(attribute.NamedArguments.FirstOrDefault(p => p.Key == "Shared").Value);
                var lifetime = shared switch { "PerClass" => "class", "PerAssembly" => "assembly", "None" or null => "test", _ => shared };
                foreach (var arg in name.TypeArguments.Concat(attribute.ConstructorArguments.Select(a => a.Value).OfType<ITypeSymbol>()))
                    if (arg is INamedTypeSymbol source) Register(source, lifetime);
            }
        }

        for (var current = type; current != null; current = current.BaseType)
            foreach (var setup in current.GetMembers().OfType<IMethodSymbol>())
                foreach (var attribute in setup.GetAttributes())
                {
                    var lifetime = attribute.AttributeClass?.ToDisplayString() switch
                    {
                        "NUnit.Framework.SetUpAttribute" => "test",
                        "NUnit.Framework.OneTimeSetUpAttribute" => "class",
                        "TUnit.Core.BeforeAttribute" => EnumName(attribute.ConstructorArguments.FirstOrDefault())?.ToLowerInvariant(),
                        _ => null
                    };
                    if (lifetime != null) Register(current, lifetime, setup.Name);
                }
        return new(fixtures.OrderBy(f => f.Type, StringComparer.Ordinal).ThenBy(f => f.Setup, StringComparer.Ordinal).ToArray(), [.. requires]);
    }

    static string? EnumName(TypedConstant value) => value.Type?.GetMembers().OfType<IFieldSymbol>()
        .FirstOrDefault(f => f.HasConstantValue && Equals(f.ConstantValue, value.Value))?.Name;

    static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol ns) =>
        ns.GetTypeMembers().Concat(ns.GetNamespaceMembers().SelectMany(Types));
}
