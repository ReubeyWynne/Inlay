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
dotnet inlay inspect Slug.Id
dotnet inlay generate
dotnet inlay test
dotnet inlay verify
sed -i 's/Assert.NotNull(new object())/throw new Exception("unexpected example")/' Buffer/Slug.test.cs
dotnet inlay test --subject Slug.Id
dotnet inlay test --subject HtmlBuffer.Bytes
if dotnet inlay test --subject MissingSubject; then exit 1; fi
echo 'public class Broken { Hyper.HtmlBuffer value; }' > Buffer/Slug.contract.cs
if dotnet inlay test > failed.log 2>&1; then exit 1; fi
grep CS0122 failed.log || { cat failed.log; exit 1; }
