namespace Inlay.Cli;

public class ExecutionPlanTests
{
    static readonly Owner Owner = new("Shop.csproj", "net11.0", "1", [], [], [], []);
    static readonly Command Focused = Command.Parse(["test", "Order", "--solution", "Shop.slnx", "--no-build"]);

    [Theory]
    [InlineData("xunit")]
    [InlineData("tunit")]
    [InlineData("nunit")]
    public void VerifyRunsBothModesOnceThroughTheBuild(string framework)
    {
        var assembly = new Runner(Owner, Mode.Assembly, framework, "Tests.csproj", []);
        var source = assembly with { Mode = Mode.Source, Path = "Source.csproj" };
        var command = Command.Parse(["verify", "--solution", "Shop.slnx"]);
        var plan = ExecutionPlan.Create(command, [assembly, source], null, "Verification.slnx");
        Assert.Equal(new[] { "build", "Verification.slnx", "-c", "Release", "-p:VerifyOnBuild=True" },
            Assert.Single(plan.Steps).Arguments);
    }

    [Theory]
    [InlineData("xunit", "--filter-method", "Shop.First.Reads")]
    [InlineData("nunit", "--filter", "FullyQualifiedName=Shop.First.Reads")]
    [InlineData("tunit", "--treenode-filter", "/*/Shop/First/Reads")]
    public void QualifiesMethodsAndSkipsUnselectedRunners(string framework, string option, string filter)
    {
        var runner = new Runner(Owner, Mode.Assembly, framework, "Tests.csproj", []);
        var other = runner with { Mode = Mode.Source, Path = "Source.csproj" };
        var check = new Check(runner, "Shop.First", "Reads", "Order.test.cs", 1, "example", []);

        var plan = ExecutionPlan.Create(Focused, [runner, other], [check], "Verification.slnx");

        Assert.Equal(new[] { "test", "--project", runner.Path, "-c", "Release", "--no-build", "--", option, filter },
            Assert.Single(plan.Steps).Arguments);
    }

    [Fact]
    public void OnlyDiscoveryRestoresBeforeBuilding()
    {
        var runner = new Runner(Owner, Mode.Contract, "contract", "Contracts.csproj", []);
        var check = new Check(runner, "Shop", "Order", "Order.contract.cs", 1, "contract", []);
        var command = Focused with { NoBuild = false };

        var focused = ExecutionPlan.Create(command, [runner], [check], "Verification.slnx");
        var full = ExecutionPlan.Create(command with { Subject = null }, [runner], null, "Verification.slnx");

        Assert.Contains("--no-restore", Assert.Single(focused.Steps).Arguments);
        Assert.DoesNotContain("--no-restore", Assert.Single(full.Steps).Arguments);
    }

    [Fact]
    public void ContractOnlySelectionRequiresCompilation()
    {
        var runner = new Runner(Owner, Mode.Contract, "contract", "Contracts.csproj", []);
        var check = new Check(runner, "Shop", "Order", "Order.contract.cs", 1, "contract", []);
        Assert.Throws<InvalidOperationException>(() =>
            ExecutionPlan.Create(Focused, [runner], [check], "Verification.slnx"));
    }
}
