namespace Inlay.Cli;

public class CommandTests
{
    [Fact]
    public void RunnerArgumentsRemainOpaque()
    {
        var command = Command.Parse(["test", "Slug.Id", "--solution", "Sample.slnx",
            "--", "--project", "Other", "--no-build"]);

        Assert.Equal("Slug.Id", command.Subject);
        Assert.Null(command.Project);
        Assert.False(command.NoBuild);
        Assert.Equal(new[] { "--project", "Other", "--no-build" }, command.Arguments);
    }

    [Theory]
    [InlineData("verify", "--no-build")]
    [InlineData("inspect", "--dry-run")]
    [InlineData("test", "--json")]
    [InlineData("test", "--subject")]
    public void RejectsUnsupportedOptions(string verb, string option) =>
        Assert.Throws<ArgumentException>(() => Command.Parse([verb, "--solution", "Sample.slnx", option]));
}
