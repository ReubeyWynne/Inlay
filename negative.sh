#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
export NUGET_PACKAGES="$PWD/.cache"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
mkdir "$work/Buffer" "$work/Tests"
cp Directory.Build.props "$work/"
cp Buffer/*.{cs,csproj} "$work/Buffer"
cp Tests/*.{cs,csproj} "$work/Tests"
dotnet restore "$work/Tests" -p:RestoreAdditionalProjectSources="$PWD/packages"
cp global.json "$work/"
cd "$work"
reject() {
    if dotnet build "$1" -c Release --no-restore -p:VerifyOnBuild=true >build.log 2>&1; then
        echo "Unexpected success"
        exit 1
    fi
    grep -qF "$2" build.log || { cat build.log; exit 1; }
}
sed -i 's/MaxBytesPerChar = 3/MaxBytesPerChar = 2/' Buffer/HtmlBuffer.cs
reject Buffer INLAY001
sed -i 's/MaxBytesPerChar = 2/MaxBytesPerChar = 3/' Buffer/HtmlBuffer.cs
echo 'class Fault { void Check(int x) => System.Diagnostics.Debug.Assert(++x > 0); }' > Buffer/Fault.cs
reject Buffer INLAY003
rm Buffer/Fault.cs
sed -i '/CopyTo(larger);/a\        if (length > 0) larger[length - 1] ^= 1;' Buffer/HtmlBuffer.cs
sed -i 's/Iterations = 500/Replay = "82_GSendfAq2"/' Buffer/HtmlBuffer.test.cs
cat > Tests/Directory.Build.targets <<'XML'
<Project>
  <Target Name="IncludeFrameExamples" BeforeTargets="InlayVerify">
    <ItemGroup>
      <_InlayOutput Include="%1B[90m    at Example.Test() in /tmp/with spaces/Colour.cs:42%1B[m" />
      <_InlayOutput Include="    at Example.Test() in /tmp/Plain.cs:17" />
    </ItemGroup>
  </Target>
</Project>
XML
reject Tests INLAY100
for location in 'with spaces/Colour.cs(42)' 'Plain.cs(17)'; do
    grep -F "$location" build.log | grep -qF INLAY100 || { cat build.log; exit 1; }
done
grep -Eq 'HtmlBuffer[.]test[.]cs[(][0-9]+[)].*INLAY100' build.log || { cat build.log; exit 1; }
grep -F '[[75, 96, 59, 232, 213, 112, 78, 226, 135, 145], [84, 238, 159, 189, 212, 210, 240]]' build.log
