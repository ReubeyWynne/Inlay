#!/usr/bin/env bash
set -euo pipefail
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
version=$(dotnet msbuild Inlay.Build/Inlay.Build.csproj -getProperty:Version)
cp Directory.Build.props global.json "$work/"
mkdir "$work/Buffer"
cp Buffer/*.{cs,csproj} "$work/Buffer/"
cp -r packages "$work/"
cd "$work"
export DOTNET_CLI_HOME="$work/.dotnet-home"
echo '<Solution><Project Path="Buffer/Buffer.csproj" /></Solution>' > Sample.slnx
dotnet new tool-manifest
dotnet tool install Inlay.Cli --version "$version" --source "$work/packages"
cat > Buffer/Slug.cs <<'CS'
public static class Slug { public static string Id(string input) => input; }
CS
cat > Buffer/Slug.test.cs <<'CS'
public class SlugTests
{
    [Fact] public void IdPreservesText() => Assert.Equal("test", Slug.Id("test"));
    [Fact] public void AnotherExample() => Assert.NotNull(new object());
}
CS
echo 'public class External { public string Id() => Slug.Id("x"); }' > Buffer/Slug.contract.cs
mkdir Other
cat > Other/Other.csproj <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <InlayGapExclusions>Other.Hidden; Other.Plumbing.Ignored</InlayGapExclusions>
    <InlayTestFramework>tunit</InlayTestFramework>
    <InlaySourceTestFramework>xunit</InlaySourceTestFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Inlay.Build" Version="$(Version)" PrivateAssets="all" />
  </ItemGroup>
</Project>
XML
dotnet sln Sample.slnx add Other/Other.csproj
echo 'namespace Other; public class Counter { public int Value => 42; protected int Scaffold() => 1; }' > Other/Counter.cs
cat > Other/Plumbing.cs <<'CS'
namespace Other;
public record GrantId(Guid Value);
public record ReserveIdentity(Guid Join, GrantId Command);
public record WithBehaviour(int Value, int Offset) { public int Sum => Value + Offset; }
public class Hidden { public int Calculate() => 1; }
public interface IFactory<T> { static abstract T From(int value); }
public class Plumbing : IFactory<Plumbing>
{
    public static Plumbing From(int value) => new();
    public static Plumbing From(string value) => new();
    public override string ToString() => "plumbing";
    public int Ignored() => 2;
    public static int New() => 42;
    protected int Scaffold() => 2;
}
CS
cat > Other/Workflow.source.test.cs <<'CS'
namespace Other;
public class WorkflowTests
{
    [Fact] public void UsesHelper() => Assert.Equal(42, Plumbing.New());
    [Fact, Verifies(typeof(Plumbing), nameof(Plumbing.New))]
    public void NamedMember() => Assert.Equal(42, Plumbing.New());
}
CS
cat > Other/Counter.test.cs <<'CS'
namespace Other;
public class First
{
    [Before(HookType.Test)]
    public Task Prepare() => Task.CompletedTask;
    [Test] public void ReadsValue() { if (new Counter().Value != 42) throw new Exception(); }
}
public class Second
{
    [Test] public void ReadsValue() { }
}
CS
cat > Other/Counter.source.test.cs <<'CS'
namespace Other;
[Verifies(typeof(Counter))]
public class Explicit
{
    [Fact, Verifies(typeof(Counter), nameof(Counter.Value))]
    public void ViaHelper() => Assert.Equal(42, Read());
    static int Read() => new Counter().Value;
}
CS
mkdir Scheduling
cat > Scheduling/Scheduling.csproj <<'XML'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <InlayTestFramework>nunit</InlayTestFramework>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Inlay.Build" Version="$(Version)" PrivateAssets="all" />
  </ItemGroup>
</Project>
XML
dotnet sln Sample.slnx add Scheduling/Scheduling.csproj
echo 'namespace Scheduling; public record Shift(int Start, int End) { public int Duration => End - Start; }' > Scheduling/Shift.cs
cat > Scheduling/Shift.test.cs <<'CS'
namespace Scheduling;
public class Rota
{
    [OneTimeSetUp]
    public void Prepare() { }
    [TestCase(1, 3)]
    [TestCase(2, 4)]
    public void Length(int start, int end)
    {
        Assert.That(new Shift(start, end).Duration, Is.EqualTo(2));
        if (Environment.GetEnvironmentVariable("MARKERS") is { } path)
            File.WriteAllText(Path.Combine(path, start.ToString()), "ran");
    }
}
public class Unrelated
{
    [Test] public void Length() => Assert.That(Environment.GetEnvironmentVariable("MARKERS"), Is.Null);
}
CS
echo 'namespace Scheduling; public class Internal { [Test] public void StartTime() => Assert.That(new Shift(1, 2).Start, Is.EqualTo(1)); }' > Scheduling/Shift.source.test.cs
dotnet inlay test --project Scheduling
mkdir markers
MARKERS="$PWD/markers" dotnet inlay test Shift.Duration --project Scheduling --no-build
test -f markers/1 && test -f markers/2 || exit 1
dotnet inlay doctor
dotnet inlay inspect Slug.Id --json > index.json
python3 -c 'import json; checks=json.load(open("index.json")); assert sorted(c["kind"] for c in checks)==["contract","example"],checks'
dotnet inlay test Slug.Id --dry-run --json > plan.json
if grep -q Other.Tests plan.json; then exit 1; fi
dotnet inlay generate
# A run reports its durations and the tests that need review. Outside a Git repository, every test is in scope.
cat > Buffer/Costly.test.cs <<'CS'
public class Costly
{
    [Fact] public void Waits() { Thread.Sleep(1100); Assert.Equal("a", Slug.Id("a")); }
    [Fact] public void Sequence()
    {
        var a = Slug.Id("a"); Assert.Equal("a", a);
        var b = Slug.Id("b"); Assert.Equal("b", b);
        var c = Slug.Id("c"); Assert.Equal("c", c);
    }
}
CS
dotnet inlay test > feedback.txt
grep -E 'Costly.test.cs:3  INLAY307  Costly.Waits took' feedback.txt
grep -E 'Costly.test.cs:4  INLAY306 ' feedback.txt
grep -E '^Buffer.Tests.*: [0-9]+ passed' feedback.txt || { cat feedback.txt; exit 1; }
if grep -F 'Build succeeded' feedback.txt; then exit 1; fi
dotnet inlay test --check Costly.Sequence --verbose > verbose.txt
grep -F 'Build succeeded' verbose.txt
sed -i 's/Assert.Equal("c", c)/Assert.Equal("expected-c", c)/' Buffer/Costly.test.cs
if dotnet inlay test --check Costly.Sequence > broken.txt; then exit 1; fi
grep -F 'expected-c' broken.txt || { cat broken.txt; exit 1; }
sed -i 's/"expected-c"/"c"/' Buffer/Costly.test.cs
dotnet inlay test --project Buffer > /dev/null
dotnet inlay test --check Costly.Sequence --no-build > focused.txt
grep -F INLAY306 focused.txt
if grep -F INLAY307 focused.txt; then exit 1; fi
rm Buffer/Costly.test.cs
dotnet inlay test
assembly_index=obj/inlay/Other.Tests/obj/Release.inlay-checks
source_index=obj/inlay/Other.Tests.Inlay/obj/Release.inlay-checks
test -s "$assembly_index"
test -s "$source_index"
touch -r "$source_index" source-time
rm "$assembly_index"
dotnet inlay verify
# Each project exercises a different framework combination. Both modes must run.
for name in Buffer Other Scheduling; do
    for suffix in Tests Tests.Inlay; do
        test -s "obj/inlay/$name.$suffix/obj/Release/net11.0/inlay/results.trx"
    done
done
test -s "$assembly_index"
if [[ "$source_index" -nt source-time ]]; then echo "Unchanged source runner was reindexed"; exit 1; fi
dotnet inlay test --check Other.Explicit.ViaHelper --no-build
dotnet inlay test --check First.ReadsValue --no-build --dry-run --json > named.json
if dotnet inlay test --check Missing.ReadsValue --no-build --dry-run; then exit 1; fi
dotnet inlay test Counter.Scaffold --no-build --dry-run --json > protected.json
dotnet inlay explain Counter.Scaffold --json > explained.json
dotnet inlay explain Counter.Scaffold --project Other > brief.txt
dotnet inlay explain Counter.Scaffold --project Other --show-excluded > detailed.txt
grep -Fx 'Excluded 4 checks' brief.txt
if grep -q 'No discoverable association' brief.txt; then exit 1; fi
test "$(grep -c 'No discoverable association' detailed.txt)" = 4
dotnet inlay gaps --project Other --json > gaps.json
dotnet inlay gaps --project Other --strict --skip-implementations --write-baseline strict.txt --json > strict.json
cp Other/Counter.cs counter.saved
sed -i 's/protected int Scaffold/public int Later() => 7; protected int Scaffold/' Other/Counter.cs
if dotnet inlay gaps --project Other --strict --skip-implementations --baseline strict.txt --enforce --json > introduced.json; then exit 1; fi
mv counter.saved Other/Counter.cs
cp Other/Other.csproj project.saved
sed -i '/<InlayGapExclusions>/a\    <InlayGapsStrict>true</InlayGapsStrict><InlayGapsSkipImplementations>true</InlayGapsSkipImplementations>' Other/Other.csproj
dotnet inlay gaps --project Other --baseline strict.txt --enforce
cp Other/Counter.source.test.cs check.saved
sed -i 's/nameof(Counter.Value)/"Scaffold"/' Other/Counter.source.test.cs
if dotnet inlay gaps --project Other --baseline strict.txt --enforce --json > resolved.json; then exit 1; fi
mv check.saved Other/Counter.source.test.cs
mv project.saved Other/Other.csproj
dotnet inlay gaps --project Other --exclude 'Other.Plumb*' --json > excluded.json
dotnet inlay describe --project Other --format markdown > behaviours.md
grep -Fx '## Other.WorkflowTests' behaviours.md
grep -Fx '## Other.Plumbing' behaviours.md
dotnet inlay inspect Counter.Value --project Other --depth 1 --json > live.json
dotnet inlay inspect Shift.Duration --project Scheduling --json > nunit.json
python3 - <<'PYTEST'
import json
def read(name): return json.load(open(name + ".json"))
assert len(read("named")["steps"]) == 1
assert any("First/ReadsValue" in a for a in read("named")["steps"][0]["arguments"])
assert "Other.Explicit.ViaHelper" in read("protected")["steps"][0]["arguments"]
selected = read("explained")["selected"]
assert len(selected) == 1 and selected[0]["reasons"][0]["association"] == "explicit-type"
gaps = {g["subject"] for g in read("gaps")["gaps"]}
assert read("gaps")["typeOnlyCount"] == 1
assert {"Other.WithBehaviour", "Other.WithBehaviour.Sum", "Other.Plumbing.ToString"} <= gaps
assert not {"Other.Hidden", "Other.Hidden.Calculate", "Other.Plumbing.Ignored", "Other.ReserveIdentity"} & gaps
strict = read("strict")["gaps"]
assert "Other.Counter.Scaffold" in {g["subject"] for g in strict}
assert not any(g["subject"] == "Other.Plumbing.ToString" for g in strict)
overload, = [g for g in strict if g["subject"] == "Other.Plumbing.From"]
assert "System.String" in overload["key"]
assert read("resolved")["gaps"] == []
assert read("resolved")["resolved"] == ["Other/Other.csproj:M:Other.Counter.Scaffold"]
new, = read("introduced")["gaps"]
assert new["subject"] == "Other.Counter.Later" and new["reason"] == "Type-level verification only"
assert "Other.Plumbing.Scaffold" in gaps and "Other.Counter.Scaffold" not in gaps and "Other.GrantId" not in gaps
assert "Other.Plumbing.Scaffold" not in {g["subject"] for g in read("excluded")["gaps"]}
checks = json.load(open("live.json"))
helper = next(c for c in checks if c['method'] == 'ViaHelper')
assert {'explicit', 'helper', 'companion'} <= {a['association'] for a in helper['associations']}
assert any(f['setup'] == 'Prepare' for c in checks for f in c['fixtures'])
assert any(f['lifetime'] == 'class' for c in json.load(open("nunit.json")) for f in c['fixtures'])
PYTEST
dotnet inlay test Counter.Value --no-build --dry-run --json > plan.json
grep -F 'First/ReadsValue' plan.json
grep -F 'Other.Explicit.ViaHelper' plan.json
if grep -Eq 'Second/ReadsValue|"build"' plan.json; then exit 1; fi
dotnet inlay test HtmlBuffer --no-build
dotnet inlay test HtmlBuffer.AppendUtf8 --no-build
reject_stale_index() {
    if dotnet inlay test Counter.Value --no-build --dry-run "$@" > stale.log 2>&1; then exit 1; fi
    grep -F 'stale discovery index' stale.log
}
runner=obj/inlay/Other.Tests/bin/Release/net11.0/Other.Tests.dll
mv "$runner" saved.dll
reject_stale_index
mv saved.dll "$runner"
mkdir saved-index
cp obj/inlay/index/*.idx saved-index/
for index in obj/inlay/index/*.idx; do printf broken > "$index"; done
reject_stale_index
mv saved-index/*.idx obj/inlay/index/
reject_stale_index --configuration Debug
reject_stale_index --framework net11.0
echo 'class NewInput {}' > Other/NewInput.cs
reject_stale_index
rm Other/NewInput.cs
cp Other/Counter.test.cs saved
sed -i 's/ReadsValue/OtherValue/g' Other/Counter.test.cs
touch -r saved Other/Counter.test.cs
reject_stale_index
mv saved Other/Counter.test.cs
dotnet inlay test Counter.Value --no-build --dry-run --json > reused.json
cmp plan.json reused.json
other_runner=obj/inlay/Other.Tests/Other.Tests.csproj
cp Other/Counter.test.cs saved
sed -i 's/ReadsValue/Renamed/g' Other/Counter.test.cs
for option in RunAnalyzers RunAnalyzersDuringBuild; do
    if dotnet build "$other_runner" -c Release --no-restore "-p:$option=false" > disabled.log 2>&1; then exit 1; fi
    grep -F INLAY211 disabled.log
    reject_stale_index
done
sed -i 's/\[Test\]/[Test, Verifies(typeof(Counter), "Missing")]/' Other/Counter.test.cs
if dotnet build "$other_runner" -c Release --no-restore -p:NoWarn=INLAY210 > invalid.log 2>&1; then exit 1; fi
grep -F INLAY210 invalid.log
reject_stale_index
mv saved Other/Counter.test.cs
touch Other/Counter.test.cs
sed -i 's/ReadsValue() { }/ReadsValue() { throw new Exception(); }/' Other/Counter.test.cs
dotnet inlay test --check First.ReadsValue
dotnet inlay test Counter.Value
sed -i 's/ReadsValue() { throw new Exception(); }/ReadsValue() { }/' Other/Counter.test.cs
sed -i 's/Assert.NotNull(new object())/throw new Exception("unexpected example")/' Buffer/Slug.test.cs
dotnet inlay test Slug.Id
reject_stale_index
echo 'public class Late { [Fact] public void Example() {} }' > Other/Late.test.cs
if dotnet inlay test --no-build > stale.log 2>&1; then exit 1; fi
grep -F 'stale project' stale.log
rm Other/Late.test.cs
dotnet sln Sample.slnx remove Scheduling/Scheduling.csproj
if dotnet inlay test --no-build --dry-run > stale.log 2>&1; then exit 1; fi
grep -F 'Verification.slnx' stale.log
dotnet sln Sample.slnx add Scheduling/Scheduling.csproj
echo '// stale' >> obj/inlay/Verifies.g.cs
if dotnet inlay test --no-build --dry-run > stale.log 2>&1; then exit 1; fi
grep -F 'Verifies.g.cs' stale.log
echo 'namespace Duplicate; public class Slug { public static string Id() => ""; }' > Other/Slug.cs
if dotnet inlay inspect Slug.Id > ambiguous.log 2>&1; then exit 1; fi
grep -F 'Ambiguous subject' ambiguous.log
rm Other/Slug.cs
echo 'public class Misplaced { [Fact] public void Example() {} }' > Support.cs
sed -i '/<ItemGroup>/a\    <TestSupport Include="../Support.cs" />' Other/Other.csproj
if dotnet inlay doctor --json > doctor.json; then exit 1; fi
grep INLAY204 doctor.json
sed -i '/<TestSupport/d' Other/Other.csproj
if dotnet inlay test MissingSubject; then exit 1; fi
echo 'public class Broken { Hyper.HtmlBuffer value; }' > Buffer/Slug.contract.cs
if dotnet inlay test > failed.log 2>&1; then exit 1; fi
grep CS0122 failed.log || { cat failed.log; exit 1; }
