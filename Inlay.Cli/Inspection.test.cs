namespace Inlay.Cli;

public class InspectionTests
{
    [Theory]
    [InlineData("SundayBelongsToPreviousYear", "Sunday belongs to previous year")]
    [InlineData("HTTPRequestsKeepJSON", "HTTP requests keep JSON")]
    [InlineData("InvalidFirstCommandCannotOpenAWeek", "Invalid first command cannot open a week")]
    [InlineData("an_admin_cant_read_JSON", "An admin cannot read JSON")]
    [InlineData("Can_read_JSON", "Can read JSON")]
    public void SeparatesWordsAndKeepsAcronyms(string input, string expected) =>
        Assert.Equal(expected, Inspection.Humanise(input));

    [Theory]
    [InlineData("test", "--check", "MissingType")]
    [InlineData("test", "--check", "Fixture.Example", "Other")]
    [InlineData("test", "--check", "Fixture.Example", "--check", "Fixture.Other")]
    [InlineData("explain", "--json")]
    [InlineData("inspect", "--depth", "6")]
    [InlineData("test", "--category", "unit", "--no-build")]
    [InlineData("gaps", "--access", "invalid")]
    [InlineData("describe", "--check")]
    [InlineData("describe", "--check", "--output", "results.json")]
    [InlineData("describe", "--format", "markdown", "--json")]
    public void RejectsInvalidReports(params string[] args) =>
        Assert.Throws<ArgumentException>(() => Command.Parse([.. args, "--solution", "Sample.slnx"]));

    [Fact]
    public void ProfilesCombineOwnershipTraitsAndRequirements()
    {
        var check = new Behaviour("Site", "Assembly", "xunit", "example", "SiteTests", "Loads",
            "Site.test.cs", 1, [], [], [], ["Docker"], "Loads", 1, ["integration"]);
        var profile = new Selection(["Site"], ["assembly"], ["integration"], Requires: ["Docker"]);
        var command = Command.Parse(["test", "--solution", "Site.slnx"]);
        Assert.True(profile.Matches(check, command));
        Assert.False(profile.Matches(check, command with { ExcludeCategory = "Integration" }));
        Assert.False(profile.Matches(check with { Requires = [] }, command));
    }
}
