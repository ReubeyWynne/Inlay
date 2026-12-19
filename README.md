# Inlay

[![Build and verification](https://github.com/ReubeyWynne/Inlay/actions/workflows/publish.yml/badge.svg?branch=main)](https://github.com/ReubeyWynne/Inlay/actions/workflows/publish.yml)
[![Inlay.Build downloads](https://img.shields.io/nuget/dt/Inlay.Build?label=Inlay.Build%20downloads)](https://www.nuget.org/packages/Inlay.Build)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)](https://github.com/ReubeyWynne/Inlay/blob/main/global.json)
[![MIT licence](https://img.shields.io/badge/licence-MIT-blue)](https://opensource.org/license/mit)

Write C# tests beside the code they exercise. Inlay compiles the same source into two assemblies. Your library excludes `*.test.cs` files. A separate test runner includes them.

Put `Slug.test.cs` beside `Slug.cs` and call an internal method directly. You can keep the class internal without adding `partial` or `InternalsVisibleTo`.

```csharp
using TUnit.Core;

namespace Catalog;

public class SlugTests
{
    [Test]
    public void CollapsesRepeatedSpaces()
    {
        if (Slug.Create("  Dark   Blue  ") != "dark-blue")
            throw new InvalidOperationException("Expected a single hyphen between words.");
    }
}
```

[Working example](https://github.com/ReubeyWynne/Inlay/tree/main/Buffer) · [Runner project](https://github.com/ReubeyWynne/Inlay/blob/main/Tests/Tests.csproj) · [Releases](https://github.com/ReubeyWynne/Inlay/releases) · [Report an issue](https://github.com/ReubeyWynne/Inlay/issues)

## Start with Inlay.Build and add the checks you need.

The version badges include prereleases. Use the same Inlay version across both projects.

| Package | Latest version | Install in | Purpose |
| --- | --- | --- | --- |
| [Inlay.Build](https://www.nuget.org/packages/Inlay.Build) | [![Inlay.Build version](https://img.shields.io/nuget/vpre/Inlay.Build?label=NuGet)](https://www.nuget.org/packages/Inlay.Build) | Both projects | Separate companion tests from production code. |
| [Inlay.CsCheck](https://www.nuget.org/packages/Inlay.CsCheck) | [![Inlay.CsCheck version](https://img.shields.io/nuget/vpre/Inlay.CsCheck?label=NuGet)](https://www.nuget.org/packages/Inlay.CsCheck) | Runner | Generate inputs and replay failing cases with TUnit. |
| [Inlay.Static](https://www.nuget.org/packages/Inlay.Static) | [![Inlay.Static version](https://img.shields.io/nuget/vpre/Inlay.Static?label=NuGet)](https://www.nuget.org/packages/Inlay.Static) | Projects that compile assertions | Check constant assertions and detect mutations in debug assertions. |
| [Inlay.Compilation](https://www.nuget.org/packages/Inlay.Compilation) | [![Inlay.Compilation version](https://img.shields.io/nuget/vpre/Inlay.Compilation?label=NuGet)](https://www.nuget.org/packages/Inlay.Compilation) | Runner | Check which calls compile against a built DLL. |

## Run your first companion test.

Use the .NET 11 SDK. From an empty directory, create two sibling projects. The commands below install the latest available Inlay preview or stable release.

```sh
dotnet new classlib -n Catalog -f net11.0
dotnet new classlib -n Catalog.Tests -f net11.0
dotnet add Catalog package Inlay.Build --prerelease
dotnet add Catalog.Tests package Inlay.Build --prerelease
dotnet add Catalog.Tests package TUnit --version 1.95.7
```

In both project files, add `PrivateAssets="all"` to the `Inlay.Build` package reference. This keeps the build rules local to each project.

Add this property group inside `Catalog.Tests/Catalog.Tests.csproj`. Keep the generated target framework, implicit usings and package references.

```xml
<PropertyGroup>
  <OutputType>Exe</OutputType>
  <IsPackable>false</IsPackable>
  <InlayProject>../Catalog/Catalog.csproj</InlayProject>
  <EnableTUnitSourceGeneration>false</EnableTUnitSourceGeneration>
  <TUnitReflectionScanner>true</TUnitReflectionScanner>
</PropertyGroup>
<ItemGroup>
  <ProjectReference Include="$(InlayProject)" ReferenceOutputAssembly="false" />
</ItemGroup>
```

Save the following code as `Catalog/Slug.cs` and the test above as `Catalog/Slug.test.cs`. You can delete both generated `Class1.cs` files.

```csharp
namespace Catalog;

internal static class Slug
{
    internal static string Create(string text) =>
        string.Join("-", text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();
}
```

Build the library and run the tests from the parent directory.

```sh
dotnet build Catalog -c Release
dotnet build Catalog.Tests -c Release -p:VerifyOnBuild=true
```

The second command runs the whole suite after compilation. A failing test fails the build. Design-time builds skip execution.

### The runner compiles its own copy of your source.

Inlay includes C# files recursively from the directory of `InlayProject`, skips `bin` and `obj`, and defines `TEST`. The runner needs its own references, compiler settings, generators and exclusions. A normal project reference to the library can introduce duplicate types.

Use `#if TEST` for an inline fixture that needs private access. Select the runner project in your editor to activate that code. The [buffer example](https://github.com/ReubeyWynne/Inlay/blob/main/Buffer/HtmlBuffer.cs) also uses `partial` to share private access with a nested fixture in another file.

The example uses TUnit's reflection scanner because TUnit 1.95.7 generated code that tried to box a `ReadOnlySpan<byte>` property on the enclosing type.

## Generate inputs with Inlay.CsCheck.

Run `dotnet add Catalog.Tests package Inlay.CsCheck --prerelease`. Add `using Inlay;` to the test file and place this method inside `SlugTests`.

```csharp
[Test, ForAll(Iterations = 500)]
public void NormalisingTwicePreservesTheSlug(string input)
{
    var slug = Slug.Create(input);
    if (Slug.Create(slug) != slug)
        throw new InvalidOperationException("Normalising an existing slug changed it.");
}
```

Each property runs as one TUnit test. CsCheck generates inputs on one worker and reuses the fixture between iterations. Use a public instance method returning `bool`, `void`, `Task` or `Task<bool>`. A false result fails the property. Await TUnit assertions inside async methods.

Inlay resolves explicit providers first, then types implementing `IGenerator<T>` for themselves, then built-ins. Use `[From<Capacity>] int capacity` to select a provider. Built-ins cover numeric primitives, Boolean values, characters, strings, GUIDs, enums, nullable value types, arrays, lists and value tuples. Use `[From<Utf16>]` for arbitrary UTF-16 code units, `[From<Ascii>]` for ASCII including controls or `[From<AlphaNumeric>]` for letters and digits.

```csharp
[Test, ForAll]
public bool NormalisationIsIdempotent([From<Utf16>] string input) =>
    Slug.Create(Slug.Create(input)) == Slug.Create(input);
```

To reproduce a failure, replace `Iterations = 500` with `Replay = "…"` using the seed from CsCheck. Replay runs one iteration. TUnit can display placeholder arguments during discovery. Use the generated inputs in the failure report.

Preview.5 replaces `InlaySource` with a project path in `InlayProject`. Keep the explicit project reference for clean restores. Replace `[From<T, Provider>]` with `[From<Provider>]`. Replay with the same package versions and generators.

## Check constants during compilation with Inlay.Static.

Install `Inlay.Static` with `PrivateAssets="all"` in each project that compiles the annotated code. Keep analysers enabled and leave `INLAY_KEEP_ASSERTIONS` undefined.

```csharp
[Inlay.StaticAssert(Utf8Buffer.MaxBytesPerChar >= 3)]
internal static class Utf8Buffer
{
    internal const int MaxBytesPerChar = 3;
}
```

The C# compiler requires a constant attribute argument. Changing the multiplier to 2 produces `INLAY001` during the build.

| Diagnostic | Cause |
| --- | --- |
| `INLAY001` | A static assertion evaluates to false. |
| `INLAY003` | A direct assignment, increment or decrement inside `Debug.Assert` disappears when the compiler omits the call. The analyser does not inspect called methods. |
| `INLAY100` | A test failed. Inlay reads the message and source location from the TRX report. |
| `INLAY101` | The runner failed or its TRX report was missing or invalid. |

## Test the public API against the production DLL.

Install `Inlay.Compilation` in the runner. The build copies the production DLL into the runner's `inspection` directory. Call `consumer.WithAspNetCore()` in a runner referencing Microsoft.AspNetCore.App to include ASP.NET Core. Use `ProductionAssembly.Load(dll).ExcludesFixturesFrom(typeof(SlugTests).Assembly).ExcludesReferences("Inlay", "TUnit", "CsCheck")` to check isolation.

The fixture can call `Slug.Create` because the runner compiles the source. An external caller should receive `CS0122` because `Slug` is internal. Add this method to `SlugTests` with `using Inlay;` in scope.

```csharp
[Test]
public void ExternalCallersCannotAccessSlug()
{
    var dll = Path.Combine(AppContext.BaseDirectory, "inspection", "Catalog.dll");
    var consumer = new Consumer("using Catalog;", dll);
    consumer.Rejects("CS0122", """Slug.Create("Dark Blue");""");
}
```

`Compiles(body)` requires zero compiler errors. `Rejects(code, body)` requires exactly one error with that code. `Infers<T>(expression)` checks the type that the compiler infers for a local variable.

The probe references installed System assemblies and the DLL paths you supply. It ignores warnings and does not run consumer source generators.

## Build and verify Inlay from source.

Use the [pinned SDK](https://github.com/ReubeyWynne/Inlay/blob/main/global.json), Bash 4 or later and access to NuGet.org or a local mirror. Run these commands from the repository root.

```sh
bash build.sh
bash negative.sh
```

The first script clears the local cache entries for the four package versions, packs them into `packages/` and runs the sample in Release mode. The second requires Linux and GNU sed. It checks the diagnostics and replays a known failure in a temporary copy.

Open `Inlay.slnx` after the first build. To rerun the sample without rebuilding, run `dotnet test --project Tests -c Release --no-build`.

The sample adapts [Hyper’s HtmlBuffer](https://github.com/ReubeyWynne/hyperwidgets/blob/main/Hyper/HtmlBuffer.cs) from blob `841bd7dae09c53f2553ff6b966a4064db197436e`. Import shared resources from a common `.props` file using `$(MSBuildThisFileDirectory)` to anchor paths in both projects. Its isolation test checks production types, declared methods and assembly references.

## Increasing the version on main publishes all four packages and a GitHub Release.

Increase `Version` in `Directory.Build.props` and merge the change into `main`. The workflow compares NuGet versions across the whole push. Pull requests, unchanged versions and decreases only run verification.

After both verification scripts pass, the workflow publishes the four tested packages through the `Nuget` environment. It then creates a GitHub Release with generated notes and a `v` tag on the verified commit. Versions such as `0.1.0-preview.4` produce prereleases.

You can still push a matching version tag with or without the `v` prefix. The release uses that tag. To retry a failed job, rerun the original workflow run so that the commit stays the same. Retries skip existing package versions and releases.

For a manual release, open [the publishing workflow](https://github.com/ReubeyWynne/Inlay/actions/workflows/publish.yml), select **Run workflow** on `main` and enter the exact version without a prefix. Leave it blank to verify only.
