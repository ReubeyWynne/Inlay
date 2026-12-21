namespace Inlay.Cli;

public class JavaScriptTests
{
    [Fact]
    public void AZeroExitCodeRequiresAValidReport()
    {
        Assert.Throws<InvalidOperationException>(() => JavaScript.Report([], 0));
        Assert.Throws<System.Text.Json.JsonException>(() => JavaScript.Report(JavaScript.Node(["{}"]), 0));
        Assert.Equal(7, JavaScript.Report([], 7));
    }

    [Fact]
    public void NodeKeepsTodoSeparateFromFailures()
    {
        var result = Assert.Single(JavaScript.Node([
            """{"file":"cart.mjs","name":"pending","line":4,"column":3,"status":"todo","message":"known failure"}"""
        ]));
        Assert.Equal(new JavaScript.Case("pending", "cart.mjs", 4, 3, "todo", "known failure"), result);
    }

    [Fact]
    public void VitestKeepsTheSuiteNameAndSourceLocation()
    {
        var result = Assert.Single(JavaScript.Vitest("""
            {"testResults":[{"name":"cart.test.ts","assertionResults":[
              {"fullName":"cart adds","status":"failed","location":{"line":6,"column":1},"failureMessages":["wrong total"]}
            ]}]}
            """));
        Assert.Equal(new JavaScript.Case("cart adds", "cart.test.ts", 6, 1, "failed", "wrong total"), result);
    }

    [Fact]
    public void AFileResolvesAgainstItsOwnerAndRunsOnceForBothOverloads()
    {
        var path = Path.GetFullPath("cart.test.mjs");
        var item = new Item(new() { ["FullPath"] = path, ["Verifies"] = "Cart.Add" });
        var owner = new Owner("Shop.csproj", "net11.0", "1", [], [], [], new() { ["InlayTest"] = [item] });
        var file = new Runner(owner, Mode.External, "node", path, []);
        var index = new CheckIndex([
            new(owner.Path, "T:Shop.Cart", "Shop.Cart.Add", "M:Shop.Cart.Add(System.Int32)"),
            new(owner.Path, "T:Shop.Cart", "Shop.Cart.Add", "M:Shop.Cart.Add(System.String)"),
            new("Other.csproj", "T:Other.Cart", "Other.Cart.Add", "M:Other.Cart.Add")
        ], []).WithExternal([file]);

        var checks = index.Select([file], "Cart.Add");
        Assert.Equal(path, Assert.Single(checks).File);
        var command = Command.Parse(["test", "Cart.Add", "--solution", "Shop.slnx"]);
        var step = Assert.Single(ExecutionPlan.Create(command, [file], checks, command.Solution).Steps);
        Assert.Equal("node", step.Executable);
        Assert.Equal(path, step.Arguments.Last());
        Assert.Throws<InvalidOperationException>(() => index.Select([file], "Other.Cart.Add"));
    }
}
