#!/usr/bin/env bash
set -euo pipefail
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp global.json "$work/"
cp -r acceptance/Scheduling packages "$work/"
cd "$work"
export DOTNET_CLI_HOME="$work/.dotnet-home"
export NUGET_PACKAGES="$work/.packages"
cat > NuGet.Config <<'XML'
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="packages" />
    <add key="public" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="Inlay.*" /></packageSource>
    <packageSource key="public"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
XML
echo '<Solution><Project Path="Scheduling/Scheduling.csproj" /></Solution>' > Scheduling.slnx
export InlayVersion="${VERSION:?Set VERSION to the local Inlay package version}"
dotnet new tool-manifest
dotnet tool install Inlay.Cli --version "$InlayVersion" --source "$work/packages"
dotnet inlay doctor
dotnet inlay test
dotnet inlay inspect AllocateEngineerHandler.Handle --json > checks.json
python3 -c 'import json; checks=json.load(open("checks.json")); assert [c["method"] for c in checks] == ["AllocationPersistsTheEngineer"], checks'
dotnet inlay test AllocateEngineerHandler.Handle --no-build
