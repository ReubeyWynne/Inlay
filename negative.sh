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
sed -i 's/Iterations = 500/Replay = "82_GSendfAq2"/' Buffer/HtmlBuffer.source.test.cs
reject Tests INLAY100
grep -Eq 'HtmlBuffer[.]source[.]test[.]cs[(][0-9]+.*INLAY100' build.log || { cat build.log; exit 1; }
grep 'INLAY100' build.log | grep -F '82_GSendfAq2' || { cat build.log; exit 1; }

cat > Tests/Failures.cs <<'CS'
public class Failures
{
    [Test, Inlay.ForAll(Iterations = 1)]
    public bool BrokenPredicate(int n) => false;

    [Test, Inlay.ForAll(Iterations = 1)]
    public async Task<bool> BrokenAsyncPredicate(int n)
    {
        await Task.Yield();
        return false;
    }

    [Test, Inlay.ForAll(Iterations = 1)]
    public async Task BrokenAssertion(int n)
    {
        await Task.Yield();
        throw new InvalidOperationException("assertion after await");
    }
}
CS
reject Tests INLAY100
for name in BrokenPredicate BrokenAsyncPredicate BrokenAssertion; do
    grep 'INLAY100' build.log | grep -F "$name" || { cat build.log; exit 1; }
done
grep 'INLAY100' build.log | grep -F 'assertion after await'
cat > Tests/Directory.Build.targets <<'XML'
<Project>
  <Target Name="CheckReport">
    <InlayReadReport Report="$(MSBuildProjectDirectory)/bad.trx" ExitCode="0"/>
  </Target>
</Project>
XML
for mode in missing malformed; do
    if [[ "$mode" == malformed ]]; then echo '<broken' > Tests/bad.trx; fi
    if dotnet msbuild Tests/Tests.csproj -t:CheckReport > report.log 2>&1; then exit 1; fi
    grep -F INLAY101 report.log || { cat report.log; exit 1; }
done
