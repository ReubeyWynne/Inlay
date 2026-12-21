using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;

namespace Inlay.Cli;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Selection(string[]? Projects = null, string[]? Modes = null, string[]? Categories = null,
    string[]? ExcludeCategories = null, string[]? Requires = null)
{
    public static Selection Load(string root, string? profile)
    {
        if (profile == null) return new();
        var path = Path.Combine(root, "inlay.profiles.json");
        var profiles = JsonSerializer.Deserialize<Dictionary<string, Selection>>(File.ReadAllText(path), JsonSerializerOptions.Web);
        return profiles?.GetValueOrDefault(profile) ?? throw new ArgumentException($"Unknown profile '{profile}'.");
    }

    public bool Matches(Behaviour check, Command command)
    {
        static bool Includes(string[]? list, string value) =>
            list is not { Length: > 0 } || list.Contains(value, StringComparer.OrdinalIgnoreCase);
        bool Tagged(string value) => check.Categories.Contains(value, StringComparer.OrdinalIgnoreCase);
        return Includes(Projects, check.Project) && Includes(Modes, check.Mode) &&
            (Categories is not { Length: > 0 } || Categories.Any(Tagged)) &&
            ExcludeCategories?.Any(Tagged) != true &&
            Requires?.All(r => check.Requires.Contains(r, StringComparer.OrdinalIgnoreCase)) != false &&
            (command.Category == null || Tagged(command.Category)) &&
            (command.ExcludeCategory == null || !Tagged(command.ExcludeCategory));
    }

    public static string[] Tags(IMethodSymbol method)
    {
        var tags = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var attribute in method.GetAttributes().Concat(method.ContainingType.GetAttributes()))
        {
            var args = attribute.ConstructorArguments;
            switch (attribute.AttributeClass?.ToDisplayString())
            {
                case "Xunit.TraitAttribute" when args is [{ Value: string key }, { Value: string tag }]
                    && key.Equals("Category", StringComparison.OrdinalIgnoreCase):
                    tags.Add(tag);
                    break;
                case "NUnit.Framework.CategoryAttribute" or "TUnit.Core.CategoryAttribute":
                    if (args.FirstOrDefault().Value is string name) tags.Add(name);
                    break;
            }
        }
        return [.. tags];
    }
}
