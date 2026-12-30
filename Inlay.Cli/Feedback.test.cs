using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Inlay.Cli;

public class FeedbackTests
{
    const string Setup = """
        var first = Machine.Create(1);
        first.Name = "a";
        first.Speed = 2;
        first.Colour = 3;
        first.Start();
        """;

    [Fact]
    public void SetupThatDiffersOnlyInItsValuesIsReportedOnceForTheGroup()
    {
        var finding = Assert.Single(Read($$"""
            [Fact] public void A() { {{Setup}} Assert.Equal(1, first.Speed); }
            [Fact] public void B() { {{Setup.Replace("2", "20")}} Assert.Equal(20, first.Speed); }
            [Fact] public void C() { {{Setup.Replace("\"a\"", "\"c\"")}} Assert.Equal("c", first.Name); }
            [Fact] public void Different() { Assert.Equal(1, Machine.Create(1).Speed); }
            """).Findings);

        Assert.Equal("INLAY305", finding.Code);
        Assert.Equal(["Tests.A", "Tests.B", "Tests.C"], finding.Tests.Select(t => t.Check));
    }

    [Fact]
    public void TwoTestsMayRepeatTheirSetup() => Assert.Empty(Read($$"""
        [Fact] public void A() { {{Setup}} Assert.Equal(1, first.Speed); }
        [Fact] public void B() { {{Setup}} Assert.Equal(1, first.Speed); }
        """).Findings);

    [Theory]
    [InlineData("machine.Start(); Assert.True(machine.On); machine.Stop(); Assert.False(machine.On);", false)]
    [InlineData("machine.Start(); Assert.True(machine.On); machine.Stop(); Assert.False(machine.On); machine.Start(); Assert.True(machine.On);", true)]
    [InlineData("foreach (var speed in new[] { 1, 2 }) { machine.Start(); Assert.True(machine.On); machine.Stop(); Assert.False(machine.On); } await Machine.Reset(); Assert.False(machine.On);", true)]
    [InlineData("machine.Start(); Assert.True(machine.On); var name = machine.Name.Trim(); Assert.Empty(name); var part = Part(name); Assert.Empty(part);", false)]
    public void OnlyAThirdRoundOfActingAndAssertingIsReported(string body, bool reported)
    {
        var findings = Read($$"""
            [Fact] public async Task Sequence() { var machine = Machine.Create(1); {{body}} }
            static string Part(string text) => text;
            """).Findings;

        Assert.Equal(reported ? ["INLAY306"] : [], findings.Select(f => f.Code));
    }

    [Theory]
    [InlineData(", Justification = \"The order is the behaviour.\"", 0, "The order is the behaviour.")]
    [InlineData("", 1, null)]
    public void OnlyAWrittenReasonAcceptsAFinding(string justification, int findings, string? reason)
    {
        var index = Read($$"""
            [Fact, System.Diagnostics.CodeAnalysis.SuppressMessage("Inlay", "INLAY303:Empty"{{justification}})]
            public void Empty() { }
            """);

        Assert.Equal(findings, index.Findings.Length);
        Assert.All(index.Findings, f => Assert.EndsWith("The suppression needs a Justification.", f.Next));
        Assert.Equal(reason, Assert.Single(index.Checks).Accepted.GetValueOrDefault("INLAY303"));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(9, false)]
    public void ARunReportsOnlyFindingsThatTouchAChangedTest(int line, bool reported)
    {
        var check = Check("Slow", 1, 5);
        var finding = new Finding("INLAY306", check.File, 1, "Acts again.", "Split it.", [new("T.Slow", 1, 5)]);

        var lines = Feedback.Lines("/app", [check], [finding], [], (_, start, end) => start <= line && line <= end);

        Assert.Equal(reported, lines.Contains("  a.test.cs:1  INLAY306  Acts again."));
    }

    [Fact]
    public void TheirCasesAddUpToTheTimeOfASlowTest()
    {
        Outcome Case(string method, double ms) => new("App.Tests", "T", method, method, "Passed", ms, default, null);
        var accepted = Check("Accepted", 20, 25) with { Accepted = new() { ["INLAY307"] = "It checks a real timeout." } };

        var lines = Feedback.Lines("/app", [Check("Slow", 1, 5), Check("Fast", 7, 9), accepted], [],
            [Case("Slow", 700), Case("Slow", 800), Case("Fast", 10), Case("Accepted", 3000)], (_, _, _) => true).ToArray();

        Assert.Equal([
            "", "2 of 3 .NET tests took 1 s or longer: 4.5 s of 4.5 s of test time", "     3.0 s  T.Accepted  a.test.cs:20", "     1.5 s  T.Slow  a.test.cs:1",
            "", "Review these new or changed tests (advisory)", "  a.test.cs:1  INLAY307  T.Slow took 1.5 s over 2 cases.",
            "    Remove real waits and share slow setup. The first test that uses a library also pays for its start-up."
        ], lines);
    }

    [Fact]
    public void SlowBrowserFilesDoNotHideSlowTests()
    {
        Outcome Case(string type, string method, double ms) => new("App.Tests", type, method, method, "Passed", ms, default, null);
        var files = Enumerable.Range(1, 11).Select(i => Check($"{i}.test.mjs", 1, 1) with { Type = $"{i}.test.mjs", Kind = "file" }).ToArray();

        var lines = Feedback.Lines("/app", [Check("Slow", 1, 5), .. files], [],
            [Case("T", "Slow", 1500), .. files.Select(f => Case(f.Type, f.Method, 20_000))], (_, _, _) => false).ToArray();

        Assert.Contains("     1.5 s  T.Slow  a.test.cs:1", lines);
        Assert.Contains("11 of 11 JavaScript files took 10 s or longer: 220.0 s of 220.0 s of test time", lines);
        Assert.Equal("  1 more", lines[^1]);
    }

    [Theory]
    [InlineData(false, "tests/kit.mjs:2 is the first of 2 fixed waits that add up to 12.5 s. Wait for the expected state instead, such as a visible element or a finished request.")]
    [InlineData(true, "Accepted: It checks a real timeout.")]
    public void AnUnchangedSlowBrowserFileStillGetsAdvice(bool accepted, string advice)
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var file = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "tests")).FullName, "kit.test.mjs");
            File.WriteAllText(file, "suite('kit', { script: 'kit.mjs' });");
            File.WriteAllText(Path.Combine(root, "tests", "kit.mjs"), """
                // await page.waitForTimeout(90_000);
                await page.waitForTimeout(12_000);
                await new Promise(r => setTimeout(r, 500));
                await new Promise((_, reject) => setTimeout(reject, 60_000));
                """);
            var check = Check("kit.test.mjs", 1, 1) with { Type = "kit.test.mjs", File = file, Kind = "file",
                Accepted = accepted ? new() { ["INLAY307"] = "It checks a real timeout." } : [] };

            var lines = Feedback.Lines(root, [check], [],
                [new("App.Tests", "kit.test.mjs", "kit.test.mjs", "kit", "Passed", 20_000, default, null)], (_, _, _) => false);

            Assert.Equal(["    20.0 s  tests/kit.test.mjs:1", "            " + advice], lines.TakeLast(2));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    static IndexedCheck Check(string method, int line, int end) =>
        new("/app/obj/App.Tests.csproj", "T", method, "/app/a.test.cs", line, "example", []) { EndLine = end };

    static IndexData Read(string members)
    {
        const string path = "/app/a.test.cs";
        var tree = CSharpSyntaxTree.ParseText($$"""
            using System.Threading.Tasks;
            using Xunit;
            public class Machine
            {
                public string Name = ""; public int Speed, Colour; public bool On;
                public static Machine Create(int id) => new();
                public static Task Reset() => Task.CompletedTask;
                public void Start() => On = true;
                public void Stop() => On = false;
            }
            public class Tests
            {
            {{members}}
            }
            """, path: path, cancellationToken: TestContext.Current.CancellationToken);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("App", [tree], references, new(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));
        var owner = new Owner("/app/App.csproj", "net11.0", "1", [], [], [], []);
        return CheckDiscovery.Collect(new(), new() { [new(owner, Mode.Assembly, "xunit", "/app/obj/App.Tests.csproj", [path])] = compilation });
    }
}
