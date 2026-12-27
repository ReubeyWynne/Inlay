#!/usr/bin/env bash
set -euo pipefail
feed="$PWD/packages"
cd consumer/samples/Shiftline
ln -s "$feed" ../../packages
sed -i "s/0.3.0-preview.4/${VERSION:?}/g" Shiftline.csproj dotnet-tools.json
dotnet tool restore
dotnet restore
dotnet inlay describe --json > before.json
dotnet inlay explain Plan.Decide --json > explain.json
dotnet inlay gaps --write-baseline gaps.txt --json > gaps.json
dotnet inlay gaps --baseline gaps.txt --enforce
dotnet inlay describe --output before.md
echo '{"database":{"requires":["Docker","PostgreSQL"]}}' > inlay.profiles.json
dotnet inlay test --profile database --dry-run --json > profile.json
dotnet inlay test --check PlanTests.SundayBelongsToPreviousYear --record
dotnet inlay describe --json > focused.json
dotnet inlay verify
dotnet inlay test --check PlanTests.SundayBelongsToPreviousYear --no-build
dotnet inlay describe --json > after.json
dotnet inlay describe --format markdown --output after.md
cmp before.md after.md
dotnet inlay describe --output docs/behaviours.md
dotnet inlay describe --output docs/behaviours.md --check
grep -F '(../Planning/Plan.test.cs#L' docs/behaviours.md
grep -F '<summary>Verification details</summary>' docs/behaviours.md
echo 'stale' >> docs/behaviours.md
if dotnet inlay describe --output docs/behaviours.md --check; then exit 1; fi
grep -Fx 'stale' docs/behaviours.md
dotnet tool install dotnet-stryker --version 5.2.0
dotnet inlay mutate Plan.WeekOf --json > mutations.json
echo '// stale' >> Planning/Plan.cs
dotnet inlay describe --json > stale.json
python3 - <<'PY'
import json
from pathlib import Path
def read(name): return json.loads(Path(name + '.json').read_text())
mutation = read('mutations')
assert mutation['checks'] == ['PlanTests.SundayBelongsToPreviousYear']
assert mutation['summary'] == {'Killed': 3}, mutation
assert all(m['killedBy'] == mutation['checks'] for m in mutation['mutations'])
before = read('before')
assert before['schemaVersion'] == 1 and before['verification'] == 'discovered'
assert len(before['checks']) == 8 and sum(c['cases'] for c in before['checks']) == 17
http = next(c for c in before['checks'] if c['type'] == 'ProgramTests')
assert http['requires'] == ['Docker', 'PostgreSQL']
assert any(f['type'] == 'ShiftlineFixture' and f['lifetime'] == 'class' for f in http['fixtures'])
assert http['type'] + '.' + http['method'] in read('profile')['steps'][-1]['arguments']
explain = read('explain')
assert len(explain['selected']) == 5 and len(explain['excluded']) == 3
assert all(any(r['association'] == 'direct' and r['line'] > 0 for r in c['reasons']) for c in explain['selected'])
assert any(g['subject'] == 'Slot.TransferLimitTo' for g in read('gaps')['gaps'])
focused = read('focused')
assert focused['verification'] == 'recorded'
assert [(c['method'], r['outcomeName']) for c in focused['checks'] for r in c['results']] == [
    ('SundayBelongsToPreviousYear', 'Passed')]
after = read('after')
assert after['verification'] == 'recorded'
results = [r for c in after['checks'] for r in c['results']]
assert len(results) == 17 and all(r['outcomeName'] == 'Passed' for r in results)
assert read('stale')['verification'] == 'stale'
PY
