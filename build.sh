#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p packages
export NUGET_PACKAGES="$PWD/.cache"
version=$(dotnet msbuild Inlay.Build/Inlay.Build.csproj -getProperty:Version)
for package in Inlay.Build Inlay.Static Inlay.Compilation Inlay.CsCheck Inlay.Cli; do
    rm -rf "$NUGET_PACKAGES/${package,,}/$version"
    dotnet pack "$package" -o packages
done
dotnet restore Tests -p:RestoreAdditionalProjectSources="$PWD/packages" --force
dotnet build Tests --no-restore -c Release -p:VerifyOnBuild=true

dotnet run --project Inlay.Cli -c Release --no-build -- test --project Inlay.Cli
bash cli-tests.sh
