#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p packages
export NUGET_PACKAGES="$PWD/.cache"
for package in Inlay.Build Inlay.Static Inlay.Compilation Inlay.CsCheck; do
    rm -rf "$NUGET_PACKAGES/${package,,}/0.1.0-preview.2"
    dotnet pack "$package" -o packages
done
dotnet restore Tests -p:RestoreAdditionalProjectSources="$PWD/packages" --force
dotnet build Tests --no-restore -c Release -p:VerifyOnBuild=true
