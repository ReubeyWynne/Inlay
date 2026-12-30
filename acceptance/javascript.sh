#!/usr/bin/env bash
set -euo pipefail
feed="$PWD/packages"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp global.json "$work"
cd "$work"
export DOTNET_CLI_HOME="$work/home"
export NUGET_PACKAGES="$work/.cache"
dotnet new tool-manifest
dotnet tool install Inlay.Cli --version "$VERSION" --source "$feed"
echo '<Solution><Project Path="Shop/Shop.csproj" /></Solution>' > Shop.slnx
mkdir Shop
cat > Shop/Shop.csproj <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Inlay.Build" Version="$VERSION" PrivateAssets="all" />
    <InlayTest Include="../cart.test.mjs" Framework="node" Verifies="Shop.Cart" />
    <InlayTest Include="../payment.test.ts" Framework="vitest" Verifies="Shop.Payment" />
  </ItemGroup>
</Project>
XML
echo 'namespace Shop; public class Cart {} public class Payment {}' > Shop/Shop.cs
echo '{"private":true,"type":"module"}' > package.json
npm install --ignore-scripts --no-audit --no-fund vitest@5.1.2
cat > cart.test.mjs <<'JS'
import { test } from 'node:test'
import { writeFileSync } from 'node:fs'
test('known issue', { todo: 'pending' }, () => { throw Error('expected') })
test('adds', () => {
  writeFileSync('cart.ran', '')
  if (process.env.FAIL_CART) throw Error('wrong cart')
})
JS
cat > payment.test.ts <<'JS'
import { test } from 'vitest'
import { writeFileSync } from 'node:fs'
test('pays', () => {
  writeFileSync('payment.ran', '')
  if (process.env.FAIL_PAY) throw Error('wrong payment')
})
JS
dotnet restore --source "$feed"
dotnet inlay inspect Cart --json > inspect.json
node -e 'const c=require("./inspect.json"); require("node:assert")(c.length===1 && c[0].framework==="node" && c[0].file==="cart.test.mjs")'
dotnet inlay test --dry-run --json > plan.json
test ! -e cart.ran
test ! -e payment.ran
dotnet inlay test --record | tee run.txt
grep -E '^cart.test.mjs: 1 todo, 1 passed in [0-9.]+ s$' run.txt
node -e 'const r=require("./obj/inlay/last-run.json").Cases; require("node:assert")(r.length===2 && r.every(c=>c.DurationMs>0))'
test -e cart.ran
test -e payment.ran
FAIL_PAY=1 dotnet inlay test Cart --no-build
FAIL_CART=1 dotnet inlay test Payment --no-build
if FAIL_CART=1 dotnet inlay test Cart --no-build; then exit 1; fi
if FAIL_PAY=1 dotnet inlay test Payment --no-build; then exit 1; fi
echo '// edit' >> cart.test.mjs
if dotnet inlay test Cart --no-build; then exit 1; fi
sed -i 's/Shop.Cart/Shop.Missing/' Shop/Shop.csproj
if dotnet inlay inspect Cart; then exit 1; fi
