#!/usr/bin/env bash
set -euo pipefail
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp global.json "$work"
cp -r acceptance/Mutation packages "$work"
cd "$work"
export NUGET_PACKAGES="$work/.packages"
export DOTNET_CLI_HOME="$work/.home"
echo '<Solution><Project Path="Mutation/Mutation.csproj" /></Solution>' > Mutation.slnx
cat > Mutation/Mutation.csproj <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
  <ItemGroup><PackageReference Include="Inlay.Build" Version="${VERSION:?}" PrivateAssets="all" /></ItemGroup>
</Project>
XML
dotnet new tool-manifest
dotnet tool install Inlay.Cli --version "$VERSION" --source "$work/packages"
dotnet tool install dotnet-stryker --version 5.2.0
dotnet restore --source "$work/packages"
dotnet inlay mutate Limit.Allows --dry-run --json > plan.json
if dotnet inlay mutate Limit.Allows --check LimitTests.Unrelated --dry-run; then exit 1; fi
dotnet inlay audit --json > audit.json
dotnet inlay mutate Limit.Allows --check LimitTests.ComparesWithItself --json > weak.json
dotnet inlay mutate Limit.Allows --check LimitTests.ChecksTheBoundary --json > strong.json
python3 - <<'PY'
import json
def read(name):
    with open(name + ".json") as file:
        return json.load(file)

assert read("plan")["checks"] == ["LimitTests.ChecksTheBoundary", "LimitTests.ComparesWithItself", "LimitTests.ComputesItsOwnExpectation"]
assert {d["tests"][0]["check"]: d["code"] for d in read("audit")["diagnostics"]} == {
    "LimitTests.ComparesWithItself": "INLAY301",
    "LimitTests.ComputesItsOwnExpectation": "INLAY302",
    "LimitTests.Empty": "INLAY303",
    "LimitTests.ConstantCondition": "INLAY304",
}
for report, name, status in [("weak", "ComparesWithItself", "Survived"), ("strong", "ChecksTheBoundary", "Killed")]:
    run = read(report)
    check = "LimitTests." + name
    assert run["checks"] == [check]
    assert run["summary"] == {status: 2}, run
    assert {m["replacement"] for m in run["mutations"]} == {"count < 0", "count >= 0"}
    for m in run["mutations"]:
        assert m["original"] == "count > 0" and m["line"] == 3
        assert m["coveredBy"] == [check]
        assert m["killedBy"] == ([check] if status == "Killed" else [])
PY
