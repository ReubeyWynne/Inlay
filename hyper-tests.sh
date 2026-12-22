#!/usr/bin/env bash
set -euo pipefail
feed="$PWD/packages"
cd consumer
export NUGET_PACKAGES="$RUNNER_TEMP/hyper-cache"
export DOTNET_CLI_HOME="$RUNNER_TEMP/hyper-dotnet-home"
cat > NuGet.Config <<XML
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$feed" />
    <add key="public" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local"><package pattern="Inlay.*" /></packageSource>
    <packageSource key="public"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
XML
python3 - <<'PY'
from pathlib import Path
import json, os, subprocess, xml.etree.ElementTree as ET
version = os.environ['VERSION']
route = Path("Hyper/RouteClient.test.cs")
snapshot = Path("Hyper.Generators/GeneratorSnapshot.test.cs")
prefix, tests = route.read_text().split('/// <summary>A hand-written', 1)
declaration, tests = tests.split('/// <summary><see cref="Send', 1)
main, repo = snapshot.read_text().split('internal static class Repo', 1)
Path('Hyper.Tests/SharedFixtures.cs').write_text('namespace Hyper.Tests;\n\n/// <summary>A hand-written'+declaration+'internal static class Repo'+repo)
route.write_text(prefix+'/// <summary><see cref="Send'+tests)
snapshot.write_text(main)
manifest = Path('.config/dotnet-tools.json')
data = json.loads(manifest.read_text())
data['tools']['inlay.cli']['version'] = version
manifest.write_text(json.dumps(data))
core = ET.parse('Hyper/Hyper.csproj')
ui = ET.parse('Hyper.UI/Hyper.UI.csproj')
for project in (core, ui):
    ET.SubElement(ET.SubElement(project.getroot(), "PropertyGroup"), "InlaySourceTestFramework").text = "tunit"
for ref in core.iter('PackageReference'):
    if ref.get('Include').startswith('Inlay.'):
        ref.set('Version', version)
group = ET.SubElement(ui.getroot(), 'ItemGroup')
ET.SubElement(group, 'PackageReference', Include='Inlay.Build', Version=version, PrivateAssets='all')
for tag in ['TestPackageReference', 'TestSupport', 'TestReference']:
    for item in core.iter(tag):
        if item.get('Include') != '../Hyper.UI/Hyper.UI.csproj':
            group.append(item)
groups = [ET.SubElement(project.getroot(), 'ItemGroup') for project in (core, ui)]
for group in groups:
    ET.SubElement(group, 'InternalsVisibleTo', Include='Hyper.UI.Tests')
paths = subprocess.check_output(['git','ls-files','*.test.cs','*.contract.cs'],text=True).splitlines()
for path in paths:
    ET.SubElement(groups[int(path.startswith('Hyper.UI/'))], 'InlayCompanion', Include='../'+path)
core.write('Hyper/Hyper.csproj')
ui.write('Hyper.UI/Hyper.UI.csproj')
PY
dotnet tool restore
time dotnet inlay doctor
time dotnet inlay test
time dotnet inlay inspect Kit.DataGrid --project Hyper.UI --json > grid.json
python3 -c 'import json; c=json.load(open("grid.json")); print([x["method"] for x in c]); assert len(c) == 7 and any(x["file"].endswith("Pager.test.cs") for x in c)'
time dotnet inlay test Kit.DataGrid --project Hyper.UI --no-build
time dotnet inlay inspect Hyper.Patch.Combine --project Hyper --json > patch.json
python3 -c 'import json; c=json.load(open("patch.json")); assert len(c) == 6 and len({x["framework"] for x in c}) > 1, c'
time dotnet inlay test Hyper.Patch.Combine --project Hyper --no-build
