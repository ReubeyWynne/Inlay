using System.Text.Json;
using Microsoft.CodeAnalysis.Text;

namespace Inlay.Cli;

public class MutationTests
{
    [Fact]
    public void ACheckCanNarrowAMutationButNeedsAProductionSubject()
    {
        var command = Command.Parse(["mutate", "Limit.Allows", "--check", "LimitTests.Zero", "--solution", "App.slnx"]);
        Assert.Equal("Limit.Allows", command.Subject);
        Assert.Equal("LimitTests.Zero", command.CheckName);
        Assert.Throws<ArgumentException>(() => Command.Parse(["mutate", "--check", "LimitTests.Zero", "--solution", "App.slnx"]));
    }

    [Fact]
    public void RejectsMismatchedTestsAndKeepsUncoveredMutationsSeparate()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "a > b");
            var mutant = new
            {
                status = "NoCoverage", mutatorName = "Equality mutation", replacement = "a >= b",
                location = new { start = new { line = 1, column = 1 }, end = new { line = 1, column = 6 } }
            };
            var report = JsonSerializer.SerializeToElement(new
            {
                schemaVersion = "2",
                files = new Dictionary<string, object> { [path] = new { source = "a > b", mutants = new[] { mutant } } },
                testFiles = new { testsFile = new { tests = new[] { new { id = "1", name = "Tests.Zero" } } } }
            });
            var span = new TextSpan(0, 5);
            Assert.Throws<InvalidDataException>(() => Mutation.Read(report, path, span, ["Tests.Other"]));
            var result = Assert.Single(Mutation.Read(report, path, span, ["Tests.Zero"]));
            Assert.Equal("NoCoverage", result.Status);
            Assert.Empty(result.KilledBy);
            Assert.Equal("a > b", result.Original);
            File.WriteAllText(path, "a < b");
            Assert.Throws<InvalidDataException>(() => Mutation.Read(report, path, span, ["Tests.Zero"]));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
