namespace Inlay.Cli;

public class CheckIndexTests
{
    static Runner Assembly(string owner) =>
        new(new(owner, "net11.0", "1", [], [], [], []), Mode.Assembly, "xunit", owner + ".Tests.csproj", []);

    static readonly Runner Shop = Assembly("Shop.csproj");
    static readonly Runner Other = Assembly("Other.csproj");
    static readonly CheckIndex Index = new(
        [
            new(Shop.Owner.Path, "T:Shop.Cart", "Shop.Cart.Add", "M:Shop.Cart.Add(System.Int32)"),
            new(Shop.Owner.Path, "T:Shop.Cart", "Shop.Cart.Add", "M:Shop.Cart.Add(System.String)"),
            new(Other.Owner.Path, "T:Other.Cart", "Other.Cart.Add", "M:Other.Cart.Add(System.String)")
        ],
        [
            new(Shop.Path, "Tests", "Number", "Cart.test.cs", 1, "example", [0]),
            new(Shop.Path, "Tests", "Text", "Cart.test.cs", 2, "example", [1]),
            new(Other.Path, "Tests", "Text", "Cart.test.cs", 3, "example", [2])
        ]);

    [Fact]
    public void CheckNamesRequireOneDeclarationInScope()
    {
        Assert.Throws<InvalidOperationException>(() => Index.Select([Shop, Other], null, "Tests.Text"));
        Assert.Throws<InvalidOperationException>(() => Index.Select([Shop], null, "ests.Text"));
        Assert.Equal("Text", Assert.Single(Index.Select([Shop], null, "Tests.Text")).Method);
    }

    [Fact]
    public void DocumentationIdSelectsOneOverload() =>
        Assert.Equal("Number", Assert.Single(Index.Select([Shop, Other], "M:Shop.Cart.Add(System.Int32)")).Method);

    [Fact]
    public void ProjectScopeDisambiguatesBeforeMatchingOverloads()
    {
        Assert.Throws<InvalidOperationException>(() => Index.Select([Shop, Other], "Cart.Add"));
        Assert.Equal(new[] { "Number", "Text" }, Index.Select([Shop], "Cart.Add").Select(c => c.Method));
    }
}
