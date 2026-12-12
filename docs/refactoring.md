# Refactoring notes

## Baseline and boundaries

Base `6eea0c8`, Windows x64, .NET SDK 11.0.100, Rust 1.100.1. Release build
(net8.0 and net10.0) and pack passed. The net10.0 suite reported 176 passes,
including two machine-specific dump tests without assertions. From
`benchmarks`, `cargo build --locked --release` succeeded with an unused
Diplomat Config warning. From the root, `dotnet build UniFFISharp.slnx -c Release`
and `dotnet run --project benchmarks/UniFFISharp.Benchmark -c Release --no-build -- --verify`
completed. The latter was only a smoke run because Release omitted Debug.Assert.
Keep generated files and package baselines outside tracked sources.

| Path | Owns | Boundary to preserve |
| --- | --- | --- |
| Runtime package, build and buildTransitive | Cargo invocation, RID, native dependencies, compiler-visible settings | Package paths, static vs dynamic linking, AdditionalFiles marker and path with optional ticks |
| Generator Binary and Metadata | PE, ELF, Mach-O and archive readers, UniFFI metadata, BoltFFI frames and JSON | File bounds, invalid input fallback, cache identity, declaration order |
| Generator pipeline and Arbitration | Roslyn inputs, namespace mapping, coexisting crates, overrides, diagnostics | Hint names, incremental equality, UFFI0020 and UFFI0021, no writes to cached models |
| Codegen | Managed declarations, converters, imports, calls, callbacks | Public overloads, escaping, generated partial signatures, entry points and ABI |
| Runtime | Big-endian UniFFI and little-endian BoltFFI formats, buffers, handles, future lifetimes | Wire bytes, ownership, exactly-once cleanup, error and cancellation paths |
| Tests and benchmarks | Roslyn compilation, fixtures, real mixed Rust library and other bindings | Keep generated vendor bindings and benchmark workloads independent of generator internals |

The runtime references the generator for build order only. Consumers load the
generator as a netstandard2.0 analyzer with embedded and packaged AsmResolver
assemblies. Generated C# links against runtime types and native exports by name.
Check reflection, string-emitted calls, MSBuild imports and package contents
before removing any path. Publishing is outside the scope of local verification.

## Source layout

Start in [the generator](../UniFFISharp.Generator) or [the runtime](../UniFFISharp).
Follow the same relative directory under [tests](../UniFFISharp.Tests).
`UniFFI` and `BoltFFI` contain engine rules. `Shared` within a layer holds
code both engines use and tests of their interaction.

| Responsibility | Source | Tests |
| --- | --- | --- |
| File formats, sections and cache | [Binary](../UniFFISharp.Generator/Binary) | [Binary](../UniFFISharp.Tests/Binary) |
| Decode and aggregate declarations | [Metadata](../UniFFISharp.Generator/Metadata) | [Metadata](../UniFFISharp.Tests/Metadata) |
| Read compiler settings, files and user syntax | [Pipeline/Inputs](../UniFFISharp.Generator/Pipeline/Inputs) | [Pipeline/Inputs](../UniFFISharp.Tests/Pipeline/Inputs) |
| Compare signatures and choose an engine | [Arbitration](../UniFFISharp.Generator/Arbitration) | [Arbitration](../UniFFISharp.Tests/Arbitration) |
| Bind crates, types and methods, report diagnostics | [Pipeline/Bindings](../UniFFISharp.Generator/Pipeline/Bindings) | [Pipeline/Bindings](../UniFFISharp.Tests/Pipeline/Bindings) |
| Emit `Calls`, `Callbacks` and `Types` | [Codegen](../UniFFISharp.Generator/Codegen) | [Codegen](../UniFFISharp.Tests/Codegen) |
| Run `Calls` and encode or decode `Wire` data | [Runtime](../UniFFISharp/Runtime) | [Runtime](../UniFFISharp.Tests/Runtime) |

For instance, change a BoltFFI native import in
[Codegen/BoltFFI/Calls](../UniFFISharp.Generator/Codegen/BoltFFI/Calls/NativeImports.cs)
and run [BoltFfiNativeImportTests](../UniFFISharp.Tests/Codegen/BoltFFI/Calls/NativeImportTests.cs).
The [UniFFI imports](../UniFFISharp.Generator/Codegen/UniFFI/Calls/NativeImports.cs)
and [their tests](../UniFFISharp.Tests/Codegen/UniFFI/Calls/NativeImportTests.cs)
can change independently. [Fixtures](../UniFFISharp.Tests/Fixtures) supplies
test inputs. [Architecture](../UniFFISharp.Tests/Architecture) checks dependencies.

Generator registration and analyzer loading stay at the project root.
Project paths, public namespaces (including `PeParser`, `BoltFfi` and
`Arbitration`) and NuGet `build` and `buildTransitive` paths remain stable
for consumers. Workloads, generated vendor sources and package consumers
retain their own layouts under `benchmarks` and `eng`.

### File names

The directory names the engine. Use the same relative filename for the
same responsibility, including `Calls/Objects.cs` and `Types/TypeMapping.cs`.
Keep protocol-specific names such as `BigEndianStream.cs` and `WireReader.cs`
where the work differs. Outside an engine directory, spell engine names
`UniFFI` and `BoltFFI`. Public type names keep their existing spelling.

| File within each engine | UniFFI entry point | BoltFFI entry point |
| --- | --- | --- |
| Binary / `MetadataExtractor.cs` | [PeMetadataExtractor](../UniFFISharp.Generator/Binary/UniFFI/MetadataExtractor.cs) | [BoltFfiMetadataExtractor](../UniFFISharp.Generator/Binary/BoltFFI/MetadataExtractor.cs) |
| Metadata / `BuiltinBindings.cs` | [NumericBinding](../UniFFISharp.Generator/Metadata/UniFFI/BuiltinBindings.cs) | [BoltFfiBuiltin](../UniFFISharp.Generator/Metadata/BoltFFI/BuiltinBindings.cs) |
| Codegen / `CodeGenerator.cs` | [CodeGenerator](../UniFFISharp.Generator/Codegen/UniFFI/CodeGenerator.cs) | [BoltFfiCodeGenerator](../UniFFISharp.Generator/Codegen/BoltFFI/CodeGenerator.cs) |
| Runtime / `Calls/AsyncCalls.cs` | [_UniFFIAsync](../UniFFISharp/Runtime/UniFFI/Calls/AsyncCalls.cs) | [BoltFfiAsync](../UniFFISharp/Runtime/BoltFFI/Calls/AsyncCalls.cs) |
| Runtime / `Wire/NativeBuffer.cs` | [RustBuffer](../UniFFISharp/Runtime/UniFFI/Wire/NativeBuffer.cs) | [FfiBuf](../UniFFISharp/Runtime/BoltFFI/Wire/NativeBuffer.cs) |

Test files containing cases end in `Tests.cs`. Fixture and helper files
use their own names. The test runner still filters on the original class
and method names. For example, both `Calls/NativeImportTests.cs` files
are covered by `--filter FullyQualifiedName~NativeImportTests`. To select
one engine, use `--filter FullyQualifiedName~UniFfiNativeImportTests` or
`--filter FullyQualifiedName~BoltFfiNativeImportTests`.

## Review index

In the 40 commits through the baseline, BoltFfiCodeGenerator, UniFFIGenerator,
and CodeGenerator changed 24, 17 and 16 times. The table lists representative
commits. Use `git log --oneline --reverse 6eea0c8..HEAD` for the full order.
Each batch has a local commit. Undo dependent batches newest first.

| Area | Examples | Checks and observed outcomes |
| --- | --- | --- |
| Tests and benchmark verification | `d6ad055`, `42cf346`, `419eaac` | Replaced machine-specific dumps and simulated arbitration. Wrong final bytes and echo suffixes now fail Release verification. Cargo exit 37 propagates. All 224 benchmark names stayed unchanged. |
| Binary formats and cache | `30e4bf6`, `0aa0430`, `9c86ed2`, `75fb966` | Matched metadata on 19 Rust and LLVM files for seven targets. Adding, replacing and removing adjacent archives caused recompilation. A repeat build skipped compilation. |
| Metadata models | `8e5211e`, `31ab32e`, `968dcb2`, `f31e848` | Matched 10,773 BoltFFI plans. Truncated UniFFI signatures at each byte. Recovered valid frames around 100,000-level inputs. Repeated crate builds keep member counts stable. |
| Compiler inputs and selection | `d178356`, `602bfbc`, `b512a80`, `0f78c4f`, `e9f46f6` | Compared 105,001 signatures under three preferences, including reasons. Checked async partials and aliased class markers. The last syntax refactor preserved selections on 23,039 nodes. |
| Crates and shared declarations | `3a03768`, `33bc3c3`, `e35c0c6`, `26a91b1` | Compiled cross-crate, split namespace and snake_case consumers. Ran Rust round-trips with shared records and data enums, including native unions. |
| UniFFI emission | `d33b1f9`, `7c899f9`, `236550a`, `e5b9824` | Verified reordered constructors and native boolean, signed byte, object and full-width unsigned futures. Traversed a 50,000-level type graph on three stack sizes. |
| BoltFFI emission | `1064029`, `0f0685e`, `a58697a`, `92497c1` | Reentered generation on one thread. Exercised fallible factories, primitive and record vectors, and five Rust subscriptions. Compared 18 legacy stream shapes. |
| Callback and argument ownership | `390dfd4`, `daaa35b`, `2c745f4`, `dd6ec47`, `1002284` | Tested dropped replies, rejected hooks, pre-entry failure and concurrent disposal. Verified 250 native class drops over 25 rounds. |
| Shared code generation | `06fc505`, `e2e8209`, `320fced`, `c42d20a` | Compiled named calls and both cancellation tokens. Compared literal escaping for every UTF-16 code unit. Only U+0085, U+2028 and U+2029 needed additional escaping. |
| Runtime | `85f30fc`, `77e95bb`, `3193af6`, `76eca61`, `83026fa` | Compared UniFFI and BoltFFI wire bytes on .NET 8 and 10. Filled and reused the handle table. Tested cancellation, bounds and simultaneous registrations. |
| Packaging and analyzer loading | `f56590f`, `d9084ed`, `9034633`, `c3e7380` | Built local package consumers and a static Windows x64 NativeAOT executable. Tested legacy embedded loading and all seven combinations of older parser assemblies on .NET 10. |
| Dependencies | `e0291ca`, `e32676d` | Compiled readers, selection and emitters separately. Injected cross-layer references failed the affected isolation tests even when the whole project built. |
| Source layout | `b87e5d0`, `cea48b7`, `a3d92e7`, `cb223e1`, `bb26fdb` | Isolating the BoltFFI reader exposed calls into UniFFI extractors. Archive and ELF detection now live with the shared readers. Runtime isolation identified the two shared exception types. |
| Test layout | `1204222`, `3cf2074`, `de864ad`, `c038599` | Grouped tests by the behavior under test. Retained existing xUnit class and method names, including partial classes spanning layers. |

### Measured scope

* Tracked C#, project and build files in `UniFFISharp.Generator` and `UniFFISharp`
  went from 17,966 lines in 47 files to 14,952 in 131. The three frequently
  edited files above went from 2,736, 1,341 and 2,864 lines to 185, 44 and 128.
  Smaller files alone do not demonstrate independent work. The two experiments
  below check which rules can change independently.
* In Release, SDK 10.0.115 passed 723 tests at `e9f46f6`, before the layout changes.
  SDK 11.0.100 passed the same 723 IDs before the last syntax-only refactor.
  Its build at `e9f46f6` succeeded. The two runtime targets and packaged analyzer
  passed strict API comparison with a baseline built by the same SDK.
  Of 176 original test IDs, 168 remain. Four hand-written arbitration
  simulations now exercise actual output, one EditorConfig test was split,
  one parsing test moved classes and two local dumps were replaced by
  assertions on portable fixtures.
* From `0220c3b` to `c038599`, 219 files moved byte for byte. MSBuild
  included each of the 253 tracked C# files in the three projects once
  and embedded all 106 sources used for isolated compilations. A static
  Roslyn comparison retained all 392 test declarations with their signatures
  and attributes and found five additions. This count excludes theory row
  expansion. Only focused tests ran for these changes. Strict package API
  comparisons passed on SDK 11.0.100 and all ten runtime, analyzer and
  build asset paths matched.
* From `dd94c1a` to `3ed3ea5`, 107 C# files changed path. Git blob IDs
  and modes matched for all 253 C# files in the three projects. A static
  Roslyn comparison found all 397 test declarations and their bodies
  unchanged. After removing the engine directory from each relative
  path, matching filenames rose from 9 to 20 pairs in production and
  from 1 to 17 pairs in tests. The checks for this batch used focused
  filters, including the native import filters for both engines.
* During the shared codec work, two local 64-configuration compilation
  comparisons kept every successful build and added no diagnostics. Each
  removed 16 missing-member errors. Generated sources alone compiled in
  56 configurations on both revisions. Four `Error` configurations expose
  deliberate collisions and four `PreferUniFFI` configurations expose
  duplicate free methods. Adding the sample caller compiled in 40 cases
  on both revisions. Its UniFFI-specific declarations do not fit every
  engine and namespace choice.
* Local differential probes and native fixtures were run at their respective
  changes. The byte comparisons covered 3,725,046 UniFFI bytes and 576,272
  BoltFFI bytes per runtime. Native execution was on Windows x64. Other
  targets were inspected as binaries. No new timing measurements were made.

## Decisions and change boundaries

### Inputs and selection

* `UniFFIGenerator` registers the incremental pipeline. `GeneratorSettings`
  normalizes compiler options. `LibraryInputs` owns invalidation. `UserDeclarations`
  visits syntax once. `PreferenceMarkers` and `CallbackCandidates` own their
  respective syntax filters and semantic checks. The first explicit method
  preference wins, followed by the containing class and then project settings.
* `CrateMap` pairs engines by configuration and resolves references using the
  actual declaration namespace. `BindingNames` owns crate and method spelling.
  `SingleCrateAggregator` attaches pending members once. `MetadataAggregator`
  preserves discovery order and skips empty components in `BuildAll`.
* `TypeBindings` assigns declarations without altering the input models.
  A method and an unrelated top-level type can share a name. `MethodBindings`
  matches partial declarations and asks `InteropArbitrator` to select an
  engine. `SignatureShape` classifies the signature independently of export
  availability. Only `BindingOutput` formats diagnostics and deduplicates hints
  for one invocation.
* `GeneratorBoundaryTests` compiles each metadata model independently,
  selection without emitters, and each binary reader and emitter with only
  its own metadata and shared dependencies. `RuntimeBoundaryTests` compiles
  each runtime with `Runtime/Shared`. The test project embeds the corresponding
  source directories recursively. Runtime and analyzer assemblies must
  remain independent.

### Metadata and generated bindings

* `BinaryView` bounds sections and offsets. `ArchiveReader` iterates members.
  `MetadataCache` tracks path, time and length in UniFFI search order
  (`.lib`, `.a`, requested file). BoltFFI reads only the requested file.
  `UniFFISidecars` augments the original MSBuild stamp. Replacing bytes while
  preserving timestamps and lengths can still evade invalidation.
* `BoltFfiType` reads payloads and results. `BoltFfiTypeReferences` resolves
  IDs by declaration kind within one envelope. Async symbols fall back as a
  group when the poll symbol is missing. Stream entries fall back individually.
* `ConstructorFields` keeps wire order distinct from positional C# defaults.
  Named arguments also work with a reordered external constructor.
  `ParameterNames` preserves public names while reserving generated locals.
  A defining partial declaration owns its defaults. The interface keeps its
  metadata defaults. The bare async alias must not override a sync method.
* A compatible shared record or data enum has one public definition.
  When UniFFI owns it, `SharedCodecs` emits internal BoltFFI helpers only
  for types used on the wire, including nested and recursive references.
  BoltFFI retains its field order and discriminants. UniFFI uses its own
  converters and one-based variant tags.
* `NumericBinding` describes UniFFI numeric widths and conversions. The future
  plan uses signed byte imports for booleans and retains all 64 bits for
  numeric results sharing a completion import with objects. Only object
  consumers convert to pointers. `BoltFfiBuiltin` supplies the BoltFFI types
  and paired codecs. `WireEncoding` serves the heap and span writers, which
  retain separate storage policies.
* BoltFFI `NativeParameter` describes slots and lengths for imports and
  callbacks. Primitive vectors carry element counts. Record vectors and
  `FfiBuf` carry bytes. `WireReader` enforces any positive capacity.
  Capacity zero preserves pointer-only views and requires valid caller memory.
  `NativeResult` owns the return slot and any output pointer.

### Ownership and concurrency

* Both engines scope lowered arguments to native entry. UniFFI `Lowering`
  pairs conversion with rollback. The caller lifts the result outside that
  guard. Opaque custom converters that only expose `Lower` still lack a
  release contract. `FfiConverterRustBuffer<T>` supports buffer rollback.
* BoltFFI `HandleLifetime` guards receiver calls, clones and disposal.
  The last borrower releases the handle. A by-value class argument transfers
  when the native call returns, even on a Rust error. Roll back unsubmitted
  transfers in reverse order. External classes manage their own handles.
  The subscription borrows the receiver and the enumerator owns cleanup.
  Direct batches use caller storage. Encoded batches return owned bytes.
* `FutureContinuation` owns the poll gate, cancellation registration and pool
  eligibility. Native callbacks and handle maps follow each engine's ABI.
  UniFFI retains cancellation through completion. BoltFFI unregisters first.
* `CallbackDispatch` selects guarded direct calls. UniFFI `CallbackSlot`
  defines the unmanaged signature. Hook fallback reuses lifted inputs.
  Only one completion may send a reply. A drop before conversion skips
  work and a drop during conversion rolls it back. Rust owns published
  vtables. The generator reclaims unpublished registrations.

### Package and test hosts

* `NativeDependencies.targets` owns native dependency traversal and Windows
  libraries. Forwarding projects do not opt into Cargo. `AnalyzerDependencies.props`
  lists parser packages, embedded resources and outputs. Legacy hosts resolve
  complete simple names. On modern hosts an older parser causes an isolated
  fallback for the parser group. Unload detaches the handler.
* `GeneratedBindings` shares immutable Roslyn references and creates a fresh
  compilation per test. `BoltTestLibrary` scopes the input file, stamp and
  driver. The unload tests run apart from unrelated assembly enumeration,
  with an explicit simultaneous-load test and the original collection limit.

## Compatibility decisions still open

* A real BoltFFI 0.31.0 record with `meta.default` keeps its positional
  constructor and direct layout on both revisions. Two eight-byte records
  passed 25 Rust round-trips each. In a separate synthetic legacy model,
  moving an optional field before a required one reordered the in-memory
  fields. One shape grew from the expected eight bytes to twelve on both
  revisions. No native call used this synthetic layout. Decide how to
  version the constructor and memory layout together before changing it.
* With the analyzer and runtime together, applying either engine marker
  triggers CS0436 on both revisions. A local package consumer failed with
  warnings as errors. Reflection in the regular build located both markers
  in the consumer. Using only the public runtime versions would change the
  declaring assembly. No diagnostics have been disabled.
* Keep `PreferUniFFI` free-method generation independent and preserve the
  existing keys for paired object methods. Changing either policy needs
  an overload, namespace and explicit-preference compatibility decision.
* UniFFI 0.32 reconstructs its native oneshot sender on reply. Confirm
  ownership after a dropped callback before changing the no-reply behavior.
  Clone callback exhaustion also needs an agreed error channel. Zero is
  already an invalid handle. Wider changes to pointer-sized handles need
  a native 32-bit target and an ABI migration plan.

## Two independent changes

The callback optimization (`7b4ac0f`) and missing-export warnings
(`c4048e1`) both changed UniFFIGenerator. At `6eea0c8` the two emitters
wrote five direct-call conditions, and three output paths reported UFFI0021.
For changes to the existing rules, the following paths are independent.

| Rule | Where to change it | Filter for dotnet test |
| --- | --- | --- |
| Which callbacks can run directly | [CallbackCandidates](../UniFFISharp.Generator/Pipeline/Inputs/CallbackCandidates.cs) resolves declarations. [CallbackTargets](../UniFFISharp.Generator/Pipeline/Bindings/CallbackTargets.cs) handles ambiguity. [CallbackDispatch](../UniFFISharp.Generator/Codegen/Shared/CallbackDispatch.cs) owns the type guard and order for both engines. | `FullyQualifiedName~CallbackSelectionTests\|FullyQualifiedName~CallbackDispatchTests` |
| When a missing export warrants a warning | [Arbitration](../UniFFISharp.Generator/Arbitration) classifies the signature. [MethodBindings.Decide](../UniFFISharp.Generator/Pipeline/Bindings/MethodBindings.cs) applies the preference and warning scope. [BindingOutput](../UniFFISharp.Generator/Pipeline/Bindings/BindingOutput.cs) formats the diagnostic. | `FullyQualifiedName~Suboptimal\|FullyQualifiedName~MissingExportWarningDefaultsAndPreferenceScope` |

The file comparison is a reading of history and present call sites. It does
not replay the two features. Adding compiler inputs can still involve
UniFFIGenerator, GeneratorSettings and the package props. New output data
can require BindingOutput changes. GeneratedBindings and BoltTestLibrary
remain common test infrastructure. `UserDeclarations` also used to contain
both marker and callback name filters. Those rules now change in their
respective modules. The shared syntax visit still owns ordering and the
choice to process a class preference before callback discovery.

At `dd6ec47` and `e9f46f6`, a disposable copy was rebuilt for each experiment.
The numbers are failed tests per group, with 27 callback and 14 warning
cases discovered each time. Both groups ran separately in Release.

| Change in the copy | Callbacks | Warnings |
| --- | ---: | ---: |
| Bypass the exact-type check in CallbackDispatch | 3 | 0 |
| Default an unset warning flag to false in MethodBindings | 0 | 1 |
| Both changes | 3 | 1 |
| Both changes reverted | 0 | 0 |

The combined failures were the same four tests as in the separate runs.
This measures the two test groups' sensitivity to these edits. It does
not guarantee conflict-free merges for arbitrary features.

## Verification loop

Start with `dotnet test UniFFISharp.Tests -c Release --filter FullyQualifiedName~ClassName`.
Use the narrowest relevant filter. The following tests belong to the normal
test project and need no external Rust checkout.

| Change | Focused checks |
| --- | --- |
| Dependency direction or analyzer loading | `GeneratorBoundaryTests`, `RuntimeBoundaryTests`, `AnalyzerDependencyTests` |
| File identification and extraction | `FormatDetectionTests`, `ArchiveMetadataExtractorRobustnessTests`, `BoltFfiMetadataExtractorTests` |
| Input, cache or crate routing | `MetadataReaderRobustnessTests`, `MetadataCacheTests`, `BindingOutputTests` |
| Preference, public signature or codec | `AsyncPartialTests`, `MethodBindingTests`, `SharedRecordTests`, `BoltFfiValuePlanTests` |
| Ownership and cancellation | `FutureLifetimeTests`, `BoltFfiClassLifetimeTests`, `BoltFfiStreamLifetimeTests` |

For changes to generated interop, use `pwsh ./benchmarks/build.ps1 -Verify`
to exercise the Release bindings against Rust. The benchmark implementations
and generated third-party bindings retain their independent calling conventions.

For an API-preserving change, keep a package built from the starting revision
and compare both **packaged** assemblies. Use the same SDK for both builds.
The SDK package check covers the runtime targets. A second check compares
the analyzer. Both include parameter names and attributes. These checks do
not cover generated consumer code, serialized bytes or native ABI behavior.

```sh
dotnet pack UniFFISharp -c Release -o obj/current
dotnet msbuild eng/VerifyApi.proj -p:BaselinePackage=path/to/before.nupkg -p:CurrentPackage=path/to/after.nupkg
```

Run `pwsh ./eng/VerifyPackage.ps1` to build the Rust fixture and test the
local package through an app, an unconfigured bridge and a bindings project.
The default run checks nested tagged unions and scalar calls on .NET 8 and
10. It compares packaged parser files with the embedded copies by SHA-256.
Add `-NativeUnions` with the .NET 11 SDK to exercise C# 15 unions against
the same Rust exports.
Add `-NativeAot` with the host toolchain and .NET 10 native packs available
in the local NuGet cache. The static check links and runs under `obj/`.
Neither path uploads the package.
