# Inlay

Inlay lets you write C# tests beside the code they exercise. It compiles the tests into a separate TUnit runner and checks constant assertions during compilation.

Run `bash build.sh` with .NET SDK 11.0.101 and Bash 4 or later. It builds four preview packages in `packages/`, restores the sample from that feed and runs six Release tests. The first restore needs NuGet.org or a local mirror. The build script clears the four local preview versions from the project cache before repacking them.

Run `bash negative.sh` afterwards on Linux with GNU sed. It copies the sample into a temporary directory and checks three expected failures. It verifies the exact inputs that CsCheck reproduces from a captured seed.

Open `Inlay.slnx` after bootstrapping the packages. Select the Tests project context for the linked file to activate `#if TEST`.

Run the test executable directly with `dotnet Tests/bin/Release/net11.0/Tests.dll --progress off`. The SDK also has Microsoft.Testing.Platform configured for `dotnet test --project Tests -c Release --no-build`.

## The sample compiles Hyper’s buffer twice.

The sample adapts `Hyper/HtmlBuffer.cs` from ReubeyWynne/hyperwidgets, blob `841bd7dae09c53f2553ff6b966a4064db197436e`. It makes the class partial, names its UTF-8 capacity multiplier and adds an assertion and a nested fixture. The companion file holds the growth and property tests.

- `Inlay.Build` removes companion files from production. The test project sets `InlaySource` to the production directory. It links C# files except under bin and obj, defines TEST and leaves project dependencies explicit. This glob suits a single source tree. Projects with custom exclusions, generated files, additional references or compiler flags must reproduce those settings in the test project.
- `Inlay.Static` supplies a compile-only attribute and a Roslyn analyser. The compiler requires constant attribute arguments. INLAY001 rejects false assertions. INLAY003 flags direct assignments and increments or decrements inside Debug.Assert. It does not analyse called methods. Keep analysers enabled and leave INLAY_KEEP_ASSERTIONS undefined. This preview uses SDK Roslyn and targets .NET 11.
- `Inlay.Compilation` checks method bodies with Compiles and Rejects. Rejects requires exactly one matching compiler error. Infers compares the inferred local type with the requested type. The probe references installed System assemblies and explicit paths. It ignores warnings and does not run consumer generators. The sample checks the actual Release DLL from outside its assembly.
- From preview.3, replace `[Test, Inlay.Property(Iterations = 500)]` with `[Test, ForAll(Iterations = 500)]` and import `Inlay`. TUnit retains `[Property]` for test metadata.
- `Inlay.CsCheck` registers one TUnit test per property. CsCheck runs samples on one worker and shares the fixture across samples. Use synchronous public instance methods returning void. Built-in inputs cover byte arrays, byte, int and string. See Tests/Contracts.cs for a typed provider. Use Replay on the attribute to rerun a seed with one iteration. TUnit may display placeholder arguments during discovery. The CsCheck failure includes the generated inputs.

## The runner uses reflection for nested tests.

TUnit 1.95.7 generated a getter that attempted to box the enclosing buffer’s ReadOnlySpan<byte> property. Compilation failed with CS0029 and CS1662. The sample disables TUnit source generation and enables its reflection scanner. Production builds have neither dependency.

Set VerifyOnBuild on the runner project to execute its whole test suite after building. The target strips ANSI colour codes before extracting source paths and line numbers for INLAY100. The runner retains its original console colours. It depends on the runner’s console format and falls back to an exit-code diagnostic. It skips design-time builds.

The isolation test loads the output DLL, checks the complete list of types, checks declared method names and rejects non-System assembly references. This checks the sample’s metadata. It does not establish byte-for-byte equality with the original Hyper binary.

## Pushing a matching version tag publishes all four packages.

Set `Version` in `Directory.Build.props` and commit the change. Tag that commit with the exact version, optionally prefixed with `v`. Pushing the tag starts publication, including for prereleases. A version mismatch fails verification. Branch pushes and pull requests only run verification.

To retry or publish a tag that predates this workflow, first check that `main` contains the intended release source. Open [the publishing workflow](https://github.com/ReubeyWynne/Inlay/actions/workflows/publish.yml), choose **Run workflow** on `main` and enter the exact project version without a prefix. This builds the current main commit. Leave the version blank to verify only.

The build job runs both verification scripts. The publish job downloads the tested packages and authenticates as `deydotci` through NuGet trusted publishing in the `Nuget` environment. A retry skips package versions that NuGet already contains.
