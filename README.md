# Inlay

[![Build and verification](https://github.com/ReubeyWynne/Inlay/actions/workflows/publish.yml/badge.svg?branch=main)](https://github.com/ReubeyWynne/Inlay/actions/workflows/publish.yml)
[![Inlay.Build downloads](https://img.shields.io/nuget/dt/Inlay.Build?label=Inlay.Build%20downloads)](https://www.nuget.org/packages/Inlay.Build)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)](https://github.com/ReubeyWynne/Inlay/blob/main/global.json)
[![MIT licence](https://img.shields.io/badge/licence-MIT-blue)](https://opensource.org/license/mit)

Keep C# tests beside their subjects. The local .NET tool generates test projects and an editor solution under `obj/inlay`. The production project excludes test and contract files.

| File | How Inlay checks it |
| --- | --- |
| `Slug.test.cs` | The runner references the production assembly. Standard C# accessibility applies. |
| `Slug.source.test.cs` | The runner recompiles the source with `TEST` defined for internal access. |
| `Slug.contract.cs` | A separate consumer assembly compiles ordinary C# against the production DLL. |

## What’s new in 0.3.0-preview.10

- **Changed output**: a passing `test` or `verify` run holds back build messages and test logs. A step that fails still prints everything, and `--verbose` shows all output.
- [The feedback](#read-the-feedback-after-a-run) lists up to ten slow .NET tests and ten slow JavaScript files, with their share of the test time.
- Every slow JavaScript file comes with advice, even if your branch didn't change it. Inlay names the script whose fixed waits add up to the most time.

### Preview.9

- [Review feedback after every run](#read-the-feedback-after-a-run). `dotnet inlay test` lists the slowest checks and reports repeated setup, tests that act again after asserting, and slow tests. It reports only tests that your branch adds or changes.
- `audit` covers TUnit, reports the same structural findings for every test and lists the findings that a developer accepted with a reason. Its JSON is now schema version 2. Each diagnostic holds a `tests` array in place of `check`.
- `test --record` and `verify` save one result for each Node or Vitest file, with its duration.

### Preview.8

- [Audit assertions](#review-assertions-without-running-tests) with `dotnet inlay audit`. Review self-comparisons, repeated calls, empty tests and constant assertions in xUnit and NUnit checks.
- [Mutate a production member](#mutate-a-production-member) with Stryker.NET 5.2.0 and an xUnit assembly runner. Use `--check Type.Method` to see which defects an individual test detects.

### Preview.7

- [Generate Markdown](#check-behaviour-documentation-in-ci) with source links and expandable verification details. Use `describe --check` in CI to detect stale documentation.
- **Changed enforcement** — `gaps --enforce` fails when a baseline entry gains verification. Remove the resolved entry so a later regression is visible.

- [Strict gap enforcement](#review-static-gaps) catches new members covered only by type-wide verification. Projects can store strictness, implementation filtering and exclusion patterns in MSBuild.
- Plain records with no declared members are skipped regardless of their parameter count.
- `explain` summarises exclusions. Add `--show-excluded` to see each excluded check.

### Preview.6

- [Rerun a single test method](#rerun-one-test-method) with `test --check`, including indexed runs with `--no-build`.
- `describe` groups examples by companion, explicit production type, Bobcat feature or test fixture. Calling an ID factory no longer puts the example under that factory.
- **Changed selection** — `[Verifies(typeof(Placement))]` now associates a check with all ordinary methods and properties declared by `Placement`. This includes protected members and future additions. Review existing type-level attributes before accepting changes to your gap baseline.
- [Exclude plumbing from gaps](#review-static-gaps) with repeatable name patterns. Preview.6 skips simple single-value records automatically.

### Preview.5

- [Describe tested behaviour](#explore-tested-behaviour) in plain text, Markdown or versioned JSON. Use `explain` to trace a selection to a source line, companion file or explicit association.
- [Review gaps](#review-static-gaps) and keep existing gaps in a baseline while CI checks new code.
- [Record results](#record-a-verification-run) to see individual cases and identify stale runs.
- [Choose checks](#select-checks-by-metadata-or-changes) by category, infrastructure profile or Git changes.

### Upgrading from preview.9

Run these commands from the directory containing your tool manifest. Replace `Catalog` with each production project that owns checks.

```sh
dotnet tool update Inlay.Cli --version 0.3.0-preview.10
dotnet add Catalog package Inlay.Build --version 0.3.0-preview.10
dotnet inlay test
```

The first run rebuilds the index for focused `--no-build` runs.

### Earlier preview changes

Both test modes now default to xUnit. Existing TUnit source companions need `<InlaySourceTestFramework>tunit</InlaySourceTestFramework>` when the assembly tests use xUnit. Teams using TUnit throughout can set `InlayTestFramework` once. Update Inlay.Build and Inlay.Cli together. INLAY213 means a generated runner cannot find the required verification targets.

`dotnet inlay verify` runs each generated xUnit, NUnit and TUnit suite once during the verification build. The [Shiftline workforce planner](samples/Shiftline) demonstrates an assembly test that renders a Hyper page and reports invalid layout constraints during verification.

## Try Inlay 0.3.0-preview.10

The commands below use the preview.10 packages from NuGet. For an unpublished build, [build Inlay from source](#build-and-verify-inlay-from-source). See the [0.2 guide](https://github.com/ReubeyWynne/Inlay/blob/v0.2.0-preview.1/README.md) for the previous CLI syntax.

Start with the .NET 11 SDK in an empty directory.

```sh
dotnet new sln -n Catalog
dotnet new classlib -n Catalog -f net11.0
dotnet sln add Catalog/Catalog.csproj
dotnet new tool-manifest
dotnet tool install Inlay.Cli --version 0.3.0-preview.10
dotnet add Catalog package Inlay.Build --version 0.3.0-preview.10
```

Set `PrivateAssets="all"` on Inlay.Build. Keep the CLI and library packages at the same version. Select Microsoft.Testing.Platform in the root `global.json`.

```json
{ "test": { "runner": "Microsoft.Testing.Platform" } }
```

Add `Catalog/Slug.cs`.

```csharp
namespace Catalog;

public static class Slug
{
    public static string Create(string text) =>
        string.Join("-", text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
```

Add `Catalog/Slug.test.cs`.

```csharp
namespace Catalog;

public class SlugTests
{
    [Fact]
    public void CollapsesSpaces() =>
        Assert.Equal("dark-blue", Slug.Create("Dark   Blue"));
}
```

Commit the tool manifest. From a fresh checkout run the following commands.

```sh
dotnet tool restore
dotnet inlay inspect Slug
dotnet inlay test Slug.Create
dotnet inlay test
```

Use `dotnet inlay generate` to create `obj/inlay/Verification.slnx` for your editor. Regenerate after adding files. The original solution omits the generated projects. The full test command regenerates them and runs the solution, including existing test projects. `dotnet inlay verify` builds contracts and runs generated assembly and source suites during the build. It reads TRX reports and emits MSBuild diagnostics. To repeat that step manually after generation, run `dotnet build obj/inlay/Verification.slnx -c Release -p:VerifyOnBuild=true`. The production solution alone does not include these runners.

## Explore tested behaviour

Run these commands from a solution directory after restoring the project and tool. The examples use Shiftline.

```sh
dotnet inlay describe --project Shiftline
dotnet inlay describe Plan --json
dotnet inlay describe --format markdown --output docs/behaviours.md
dotnet inlay explain Plan.Decide
dotnet inlay inspect Program --json
```

`describe` groups declarations by their companion type, then the first explicitly verified type, then the Bobcat feature title or test fixture. It uses framework display names, descriptions, XML summaries and finally the method name. Counts from inline data are static estimates. Dynamic sources can have an unknown case count. Markdown omits run-specific data so it can be checked in. An output path ending in `.md` selects Markdown by default.

`describe --json` returns schema version 1. Each check includes its project, framework, mode, relative source location, description, categories, associations, fixtures and infrastructure requirements. Declarations include namespaces, signatures and Roslyn documentation IDs. Use those IDs to distinguish overloads. `inspect --json` retains its array of checks.

`explain` lists selected checks and counts exclusions within the requested project scope. Use `--show-excluded` for the full text list. The versioned JSON report always includes the excluded checks. Direct references, companion filenames and explicit associations have separate provenance. Repeat `[Verifies]` on a method or class when an HTTP call hides the real subjects. Inlay cannot infer a request's path through a running application. Add `--depth 1` to a live query or focused test to follow calls into test helpers. The maximum is five levels. Indexed `--no-build` selection uses the default depth of zero.

### Check behaviour documentation in CI

Generate the document locally, review the diff and commit it alongside the tests.

```sh
dotnet inlay describe --output docs/behaviours.md
```

Each example links to the check’s declaration and line number. Links are relative to the output file, or to the solution directory for Markdown printed to standard output. Expand **Verification details** to see the group’s frameworks, fixtures, requirements, categories and explicitly associated subjects. Names such as `an_admin_reads_JSON` become “An admin reads JSON”. Authored display names and XML summaries retain their wording.

Use the same project and subject filters in CI.

```sh
dotnet inlay describe --output docs/behaviours.md --check
```

The check returns a non-zero exit code for a missing or outdated file and never writes to the destination. Line-ending differences are ignored. Moving a declaration can change a source link. Regenerate without `--check` to update the file. Markdown describes discovery and stays independent of the last test run.

### Try it with Shiftline

After [building Inlay](#build-and-verify-inlay-from-source), run these commands from the repository root. Discovery works without starting the app or PostgreSQL.

```sh
cd samples/Shiftline
export NUGET_PACKAGES="$PWD/../../.cache"
dotnet tool restore
dotnet restore
dotnet inlay describe
dotnet inlay explain Plan.Decide
```

Shiftline has eight examples and 17 cases. Five examples reference `Plan.Decide` directly. The HTTP concurrency check uses `ShiftlineFixture` and exercises the application through requests. Inspect its fixtures and requirements with `dotnet inlay inspect --json`.

With Docker running, use `dotnet inlay verify` and then `dotnet inlay describe --json`. Testcontainers supplies PostgreSQL. Read the top-level `verification` field before interpreting individual results.

| State | Meaning |
| --- | --- |
| `discovered` | Only static information is available. |
| `recorded` | A snapshot matches the current inputs. Check each case’s outcome and whether the run included the example. |
| `stale` | Inputs have changed since recording. Run verification again before relying on the results. |

### Review static gaps

```sh
dotnet inlay gaps --access internal
dotnet inlay gaps --exclude 'Shared.*Id' --exclude 'Host.Routing.BuildUrl'
dotnet inlay gaps --strict --write-baseline inlay.gaps
dotnet inlay gaps --strict --baseline inlay.gaps --enforce
```

The default surface includes public and protected types, ordinary methods and properties. `--access internal` includes internal declarations and `--access all` includes private ones. Generated declarations, auto-properties and empty methods are excluded. Only direct references and explicit verification clear a gap. A companion filename alone does not demonstrate that a behaviour ran. Use `--depth` to identify indirect links through helpers.

By default, `[Verifies(typeof(Placement))]` clears gaps for the type’s declared methods and properties. The report counts members that rely on this alone (`typeOnlyCount` in JSON) after access and exclusion filters, before applying a baseline. Use `--strict` to list them as **Type-level verification only**. A direct reference or an explicit member association still clears the gap. This changes gap reporting only. Focused test selection stays the same.

For CI, write and enforce the baseline with `--strict` as shown above. A new member on an already verified type will then fail enforcement until it has member-specific evidence or you explicitly accept it in the baseline.

Records with a single declaration and no declared members are treated as data, regardless of parameter count. Add `--skip-implementations` to omit overrides and interface implementations, including static interface methods. This can hide application logic, so review what it removes before using it in CI.

Store the gap policy in the production project or `Directory.Build.props` so local and CI runs use the same patterns.

```xml
<PropertyGroup>
  <InlayGapsStrict>true</InlayGapsStrict>
  <InlayGapsSkipImplementations>true</InlayGapsSkipImplementations>
  <InlayGapExclusions>Shared.*Id;Host.Routing.BuildUrl</InlayGapExclusions>
</PropertyGroup>
```

Both switches default to `false`. A project setting enables the policy for that owner. The corresponding command-line flag enables it for every selected project. With these settings, local and CI runs can omit both flags.

Each project applies its own semicolon-separated patterns. Repeated `--exclude` options add patterns to every selected project. Patterns match fully qualified type or member names case-sensitively. Use `*` for any sequence and `?` for one character. A matching type excludes its members. Use the same access and filtering options when writing and enforcing a baseline.

Each baseline line identifies a project and symbol. Review changes before committing the file. Enforcement returns a non-zero exit code for new gaps and resolved entries. The JSON `resolved` array lists baseline keys for declarations that now have sufficient evidence under the selected policy. Remove those lines after review so losing a check later fails CI. Entries outside the selected scope, removed symbols and excluded declarations are left alone. This is a static association check and makes no claim about line or branch coverage.

### Record a verification run

```sh
dotnet inlay verify
dotnet inlay test Plan.Decide --record
dotnet inlay describe --json
```

Verification and `test --record` save the latest run's .NET cases and JavaScript files in `obj/inlay/last-run.json`. A focused recording replaces the previous snapshot. Ordinary test runs leave it alone. The result includes case names, outcomes, durations, failure messages and completion times. A check without matching results is unverified. A source or configuration change marks the snapshot stale. External services and environment variables are outside this fingerprint. Treat failure messages as potentially sensitive.

### Select checks by metadata or changes

```sh
dotnet inlay test --category unit
dotnet inlay test --exclude-category infrastructure
dotnet inlay test --profile database --dry-run --json
dotnet inlay affected --since origin/main
dotnet inlay test --affected
```

Use xUnit `Trait("Category", "unit")`, NUnit `Category` or TUnit `Category`. For explicit requirements, use an xUnit trait or NUnit or TUnit property with the key `Requires`. Inlay recognises xUnit class, collection and assembly fixtures, NUnit setup methods, TUnit hooks and class data sources. It infers Docker and PostgreSQL from Testcontainers types in fixture dependencies. These are static hints. Frameworks still manage lifecycle and setup.

Define profiles in `inlay.profiles.json` next to the solution. Omitted fields impose no restriction. A check must match one listed project, mode and category, meet all listed requirements and have no excluded category.

```json
{
  "database": {
    "projects": ["Shiftline"],
    "modes": ["Assembly"],
    "requires": ["Docker", "PostgreSQL"],
    "excludeCategories": ["manual"]
  }
}
```

Change selection compares the working tree with the named Git revision, including untracked files. It selects checks associated with changed declarations and their containing types, and checks from edited companions. Deletions, project changes and unmapped changes such as shared support files conservatively select the full suite. Use a full run for changes with indirect effects beyond the static map. Metadata and change filters require live discovery.

## Find and run checks for a production symbol

When upgrading from 0.2, replace `test --subject Slug.Create` with `test Slug.Create`. Give each production project its own Inlay.Build reference and test dependencies. Run `doctor` to check ownership, then run the full suite before using `--no-build`.

```sh
dotnet inlay doctor
dotnet inlay inspect Slug.Create --json
dotnet inlay test Slug.Create --dry-run --json
dotnet inlay test Slug.Create --no-build
dotnet inlay test --project Catalog -- --filter-trait Category=Integration
```

Roslyn resolves direct references in a check. A matching companion filename associates the whole file with its type. A member query selects checks that reference that member or explicitly verify it or its declaring type. Supply a qualified name to disambiguate types or a Roslyn documentation ID to select one overload. A member name includes all its overloads.

Use `[Verifies(typeof(Slug), nameof(Slug.Create))]` on a fixture or method when a helper hides the call. Inspection lists declarations and their locations. A theory can produce multiple cases at runtime. A contract compiles with its entire consumer project.

Inspection and planning can generate projects and restore packages. A dry run prints the commands without running a build or tests. Arguments following `--` go directly to the selected runners. Scope framework-specific options to a compatible runner.

Use `[Verifies(typeof(Placement))]` when a check is intended to verify the whole type, for example through HTTP. Run `dotnet inlay explain Placement.Scaffold` to see the attribute location. The `explicit-type` reason records that intent separately from a `direct` reference. It clears the default static gap without proving execution. Use `gaps --strict` to require member-specific evidence. Inherited members and nested types retain their own associations. To limit verification to one protected member, use `[Verifies(typeof(Placement), "Scaffold")]`.

### Rerun one test method

```sh
dotnet inlay test --check PlacementTests.RejectsInvalidPlacement
dotnet inlay test --check PlacementTests.RejectsInvalidPlacement --no-build
dotnet inlay test --check Host.PlacementTests.RejectsInvalidPlacement --project Host --dry-run --json
```

Use the C# class and method names from `inspect`. Matching is case-sensitive. Include the namespace or scope the project if several declarations match. Inlay rejects missing and ambiguous matches. Choose either a production subject or `--check`. The selected framework runs all cases of a parameterised method. The indexed form requires a current index from a full or project run.

### Repeat focused runs with --no-build

After upgrading from 0.3.0-preview.1, run `dotnet inlay test` once to index existing projects. You can keep your `bin` and `obj` directories.

Run `dotnet inlay test` or `dotnet inlay verify` to create a semantic index under `obj/inlay/index`. To index one owner, run `dotnet inlay test --project Catalog`. The C# compiler runs Inlay’s analyser in each generated verification project. The analyser records the checks and their subjects in that runner’s intermediate directory. MSBuild regenerates the file when the runner needs compiling or the file is missing. The CLI combines those files after a successful build. Production projects do not load the indexing analyser.

Keep analysers enabled for generated projects. `INLAY210` reports a failure while indexing a check. `INLAY211` means the indexing analyser was skipped, missing or produced no file. Fix the reported issue and rebuild before reusing the index.

```sh
dotnet inlay test --project Catalog
dotnet inlay test Slug.Create --project Catalog --no-build
dotnet inlay test Slug --project Catalog --no-build --dry-run --json
```

Focused `--no-build` runs validate the index and select checks without opening an MSBuild or Roslyn workspace. Use the same configuration and target framework. A full index can serve a project query. A project index only covers that owner. Building an individual subject does not refresh the index.

Inlay checks file contents, including source files, project definitions, evaluated imports, generated projects, compiler inputs and runner assemblies. A change elsewhere in the solution can invalidate the index. If it is missing or stale, repeat the first command. Rebuild after changing SDKs, environment variables or external inputs that MSBuild does not record. Use `inspect` for live source discovery.

## Read the feedback after a run

A passing `dotnet inlay test` run prints its warnings, the totals for each test project, every slow check and the new or changed tests that need review. It holds back build messages and test logs. A step that fails prints its complete output. Add `--verbose` to see all output while a run is in progress, for example to investigate a test that hangs.

```text
Building Hyper.Tests
Testing Hyper.Tests
Hyper.Tests: 681 passed in 9.3 s

1 of 412 .NET tests took 1 s or longer: 3.5 s of 21.8 s of test time
     3.5 s  Hyper.Tests.BrowserAssetTests.BrowserAssetsLiveInStylesheetsAndScripts  Hyper/BrowserAsset.test.cs:10

Review these new or changed tests (advisory)
  Hyper/SessionStreams.test.cs:69  INLAY305  7 statements between lines 82 and 88 are repeated in 4 tests (lines 69, 127, 163, 191).
    Extract the shared setup and keep the values that differ visible in each test.
```

The feedback never changes the exit code. It covers the tests whose lines differ from the point where your branch left `origin/HEAD`, `origin/main` or `origin/master`, including uncommitted and untracked files. Without a remote branch, it compares the working tree with the last commit. Outside a Git repository it covers every test. A run lists at most ten slow .NET tests, ten slow JavaScript files and ten findings.

| Finding | Reported when |
| --- | --- |
| INLAY305 | At least three tests in one class share at least five statements that differ only in literal values. |
| INLAY306 | A test acts and asserts in three or more rounds. Reading a response body and taking text apart don't count as acting. |
| INLAY307 | A .NET test takes one second or longer across its cases, or a JavaScript file takes ten seconds or longer. Slow JavaScript files are reported in every run that includes them, even if your branch didn't change them. |

Some tests check a sequence or a real timeout on purpose. Accept the finding with a written reason, which reviewers can read in the test and in `dotnet inlay audit`.

```csharp
[Fact, SuppressMessage("Inlay", "INLAY306", Justification = "The lease must refuse renewal after each step.")]
```

`SuppressMessage` is in `System.Diagnostics.CodeAnalysis`. A suppression without a `Justification` has no effect. It works for every finding from INLAY301 to INLAY307. For a JavaScript file, set `Justification` on its `InlayTest` item.

For a slow JavaScript file, Inlay reads the file and the scripts that it names. It adds up the pauses with a constant length, such as `waitForTimeout(500)` and `setTimeout(resolve, 500)`.

```text
2 of 28 JavaScript files took 10 s or longer: 51.4 s of 421.0 s of test time
Speed these files up, or accept the cost with a Justification on the InlayTest item (INLAY307, advisory)
    40.1 s  tests/browser/kit.test.mjs:1
            tests/browser/kit.mjs:20 is the first of 76 fixed waits that add up to 21.6 s. Wait for the expected state instead, such as a visible element or a finished request.
```

.NET durations come from a TRX report that the generated runners write during the run. If you forward `--report-trx` yourself, Inlay leaves your report alone and skips the .NET durations. Tests run in parallel, and the first test that uses a library also pays for its start-up, so compare a surprising duration with a focused run.

## Would a passing test catch a defect?

Both commands are experimental and advisory. A completed report returns zero even if a mutant survives or an assertion looks suspicious. A failed tool run or unreadable report returns a non-zero status.

### Review assertions without running tests

```sh
dotnet inlay audit
dotnet inlay audit Plan.WeekOf --json
```

Roslyn resolves xUnit and NUnit assertion calls in discovered test methods. The report covers every test and includes the check, source location, reason and next step. It also lists [INLAY305 and INLAY306](#read-the-feedback-after-a-run) and every accepted finding with its reason. Review findings in context, especially repeated calls that deliberately test determinism.

| Finding | What to review |
| --- | --- |
| INLAY301 | Both sides of an equality or identity assertion have the same syntax. |
| INLAY302 | Simple local initialisers reveal the same invocation on both sides. |
| INLAY303 | The test method has an empty body. |
| INLAY304 | A true or false assertion passes on a compile-time constant. |

The audit does not infer assertions in helpers, fluent APIs or framework-specific specifications. A clean report cannot establish that the check exercises its named behaviour.

### Mutate a production member

Install [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) in the solution’s tool manifest. Inlay uses Stryker 5.2.0’s experimental Microsoft.Testing.Platform runner and JSON report. Start with a small, fast check. In Shiftline, run the following from the sample directory.

```sh
dotnet tool install dotnet-stryker --version 5.2.0
dotnet inlay mutate Plan.WeekOf --dry-run
dotnet inlay mutate Plan.WeekOf --check PlanTests.SundayBelongsToPreviousYear
dotnet inlay mutate Plan.WeekOf --json
```

Choose one declared method or property. Use a Roslyn documentation ID for an overload. Inlay resolves its source span and selects associated checks. Use `--depth 1` for calls through a helper or `--check Type.Method` to see what one associated test detects independently. A neighbouring test can otherwise kill the mutant before you learn anything about the test under review.

The initial integration requires the production owner’s generated xUnit assembly runner and a source file inside that project. Inlay rejects mixed runner selections. Stryker builds the runner, checks the baseline and measures which tests execute each mutation. Tests can start real infrastructure. Avoid concurrent runs against the same build outputs.

| Result | Interpretation |
| --- | --- |
| Killed | At least one selected check detected the change. Inspect the reported test and failure path. |
| Survived | The selected checks passed with the change. Look for a missing assertion, missing input or equivalent behaviour. |
| NoCoverage | The selected checks did not reach the change. Check the selection and test setup. |
| CompileError, Timeout, Ignored or other statuses | Keep these separate when assessing detection. |

The [acceptance example](acceptance/Mutation/Limit.test.cs) compares `Limit.Allows(0)` with itself. Both `count < 0` and `count >= 0` survive. A second check independently rejects zero and accepts one, killing both changes. This demonstrates sensitivity to two specific faults. Other defects may still pass.

The JSON output lists in-scope mutations, original and replacement expressions, source positions and distinct covering and killing method names. It includes a path to the raw Stryker report under `obj/inlay/mutations`. The raw report can contain production and test source. Review it before sharing. A focused survivor is evidence about the selected tests only.

## Each production project can own its tests.

Reference Inlay.Build privately in each owning project. Remove any solution-wide `DefaultItemExcludes` entries for companions. Inlay.Build collects companions before removing them from production compilation. Use `--solution` to select a .slnx file, `--configuration` to override Release and `--framework` to select a target for multi-target projects.

`InlayTestFramework` sets the default framework for both modes. `InlaySourceTestFramework` overrides the source framework. Both modes default to xUnit. Set the shared preference in Directory.Build.props to select one framework across a repository. Use `xunit`, `tunit` or `nunit` for either property. Each framework manages its own fixtures and infrastructure.

For example, this configuration runs both kinds of tests with TUnit.

```xml
<PropertyGroup>
  <InlayTestFramework>tunit</InlayTestFramework>
</PropertyGroup>
```

Set `InlayNUnitVersion` and `InlayNUnitAdapterVersion` to override the NUnit packages. Focused runs select the fixture and method. NUnit expands all cases of a selected parameterised method.

The [scheduling example](https://github.com/ReubeyWynne/Inlay/tree/main/acceptance/Scheduling) uses an ordinary xUnit class fixture to start PostgreSQL with Testcontainers and host the application with Alba. A request invokes a Wolverine handler that persists an allocation with Marten. Because HTTP hides the handler invocation, the test declares its subject with `[Verifies]`. The runner handles setup and disposal for both full and focused runs.

The [Bobcat specification](acceptance/Scheduling/AssigningWork.test.cs) uses the same host through `WolverineSpec`. Add `Bobcat.Xunit` and `WolverineFx.Bobcat` as `TestPackageReference` items. Keep the xUnit runner and mark each example with `[Fact]`. Bobcat sends the command and checks the stored Marten document. Inlay reads the class’s `[BobcatFeature]` title into the JSON `feature` field. The title affects presentation only. Use `dotnet inlay test --check AssigningWork.an_assignment_records_the_engineer` to rerun that example.

`doctor` reports unclaimed MSBuild items (INLAY201), production leaks (INLAY202), test methods in support files (INLAY204) and conflicting owners (INLAY209). Files excluded from all evaluated items are invisible.

Declare optional dependencies in the project that references Inlay.Build. Paths resolve relative to that project.

```xml
<ItemGroup>
  <TestReference Include="../Kit/Kit.csproj" />
  <TestReference Include="../Generators/Generators.csproj" OutputItemType="Analyzer" />
  <TestSupport Include="../Fixtures/*.cs" />
  <TestPackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="5.12.0" />
  <TestImport Include="../Resources.props" />
</ItemGroup>
```

The assembly runner uses test references, support files and test packages. Contracts receive the production reference and analyser projects. Use `Scope="source"` for source-only test packages, support files and references. The source runner imports each TestImport for shared resources and settings. Inlay already copies framework references, so exclude them from shared imports. Keep source companions in the owning directory. Set InlayXunitVersion or InlayTUnitVersion to override the framework versions.

## Run Node and Vitest companion files

Declare each file in the owning C# project alongside its private Inlay.Build reference.

```xml
<ItemGroup>
  <InlayTest Include="../browser/cart.test.mjs" Framework="node" Verifies="Shop.Cart.Add" />
  <InlayTest Include="../browser/payment.test.ts" Framework="vitest" Verifies="Shop.Payment" />
</ItemGroup>
```

Install Node on PATH and restore your application's JavaScript dependencies first. The acceptance fixture uses Node 24 and Vitest 5. Install Vitest locally in the package or a parent workspace. Inlay starts each file from its nearest package.json directory, falling back to the file's directory. The test framework owns setup, browser launches and application hosting.

```sh
dotnet inlay inspect Shop.Cart.Add --json
dotnet inlay test
dotnet inlay test Shop.Cart.Add --no-build
```

`Verifies` resolves a C# symbol in that project. A member name covers all overloads. Use a Roslyn documentation ID for one overload. Inspection lists one entry per file without importing JavaScript. A focused run executes the entire matching file and any matching C# checks. Arguments after `--` require a .NET-only selection.

Node's test events and Vitest's JSON report supply individual results and locations. A failing Node test marked `todo` retains that status. A failing process, missing report or empty result set fails the run. `doctor` reports a missing file, framework or subject declaration as INLAY212.

A project with only JavaScript companions uses Roslyn workspace discovery to populate its index after a build. Mixed projects reuse the compiler index. Run the full or project-scoped suite again after editing companions.

## Migrate from 0.1.

Rename previous TUnit companions to `*.source.test.cs`. Ordinary `*.test.cs` now targets the built DLL. Move runner dependencies into MSBuild items. Remove the old runner from the solution once the generated suite passes. The [buffer example](Buffer/HtmlBuffer.source.test.cs) demonstrates nested private access. The repository also retains an explicit runner to test package targets independently.

## Generate inputs with Inlay.CsCheck.

Set `InlaySourceTestFramework` to `tunit` for CsCheck. Create a fixture in `Catalog/Slug.source.test.cs` with `using Inlay;`, `using TUnit.Core;`, `using TUnit.Assertions;` and `using TUnit.Assertions.Extensions;`. The generated source runner already includes CsCheck.

```csharp
[Test, ForAll(Iterations = 500)]
public async Task NormalisingTwicePreservesTheSlug(string input)
{
    var slug = Slug.Create(input);
    await Assert.That(Slug.Create(slug)).IsEqualTo(slug);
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

The generated source runner includes `Inlay.Compilation`. The build copies the production DLL into the runner's `inspection` directory. Call `consumer.WithAspNetCore()` in a runner referencing Microsoft.AspNetCore.App to include ASP.NET Core. Use `ProductionAssembly.Load(dll).ExcludesFixturesFrom(typeof(SlugTests).Assembly).ExcludesReferences("Inlay", "TUnit", "CsCheck")` to check isolation.

For an internal Slug class, add this negative probe to the source fixture. The public quickstart class would compile successfully.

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

The first script clears the local cache entries for the five package versions, packs them into `packages/` and runs the bootstrap sample, the CLI’s own co-located tests and independent packed-tool checks. To run just the CLI tests afterwards, use `dotnet run --project Inlay.Cli -c Release --no-build -- test --project Inlay.Cli`. The second requires Linux and GNU sed. It checks the diagnostics and replays a known failure in a temporary copy.

Open `Inlay.slnx` after the first build. To rerun the sample without rebuilding, run `dotnet test --project Tests -c Release --no-build`.

The sample adapts [Hyper’s HtmlBuffer](https://github.com/ReubeyWynne/hyperwidgets/blob/main/Hyper/HtmlBuffer.cs) from blob `841bd7dae09c53f2553ff6b966a4064db197436e`. Import shared resources from a common `.props` file using `$(MSBuildThisFileDirectory)` to anchor paths in both projects. Its isolation test checks production types, declared methods and assembly references.

## Increasing the version on main publishes all five packages and a GitHub Release.

Increase `Version` in `Directory.Build.props` and merge the change into `main`. The workflow compares NuGet versions across the whole push. Pull requests, unchanged versions and decreases only run verification.

After both verification scripts pass, the workflow publishes the five tested packages through the `Nuget` environment. It then creates a GitHub Release with generated notes and a `v` tag on the verified commit. Versions such as `0.1.0-preview.4` produce prereleases.

You can still push a matching version tag with or without the `v` prefix. The release uses that tag. To retry a failed job, rerun the original workflow run so that the commit stays the same. Retries skip existing package versions and releases.

For a manual release, open [the publishing workflow](https://github.com/ReubeyWynne/Inlay/actions/workflows/publish.yml), select **Run workflow** on `main` and enter the exact version without a prefix. Leave it blank to verify only.
