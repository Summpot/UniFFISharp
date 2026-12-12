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
| Generator PeParser and Metadata | PE, ELF, Mach-O and archive readers, UniFFI metadata, BoltFFI frames and JSON | File bounds, invalid input fallback, cache identity, declaration order |
| Generator pipeline and Arbitration | Roslyn inputs, namespace mapping, coexisting crates, overrides, diagnostics | Hint names, incremental equality, UFFI0020 and UFFI0021, no writes to cached models |
| Codegen | Managed declarations, converters, imports, calls, callbacks | Public overloads, escaping, generated partial signatures, entry points and ABI |
| Runtime | Big-endian UniFFI and little-endian BoltFFI formats, buffers, handles, future lifetimes | Wire bytes, ownership, exactly-once cleanup, error and cancellation paths |
| Tests and benchmarks | Roslyn compilation, fixtures, real mixed Rust library and other bindings | Keep generated vendor bindings and benchmark workloads independent of generator internals |

The runtime references the generator for build order only. Consumers load the
generator as a netstandard2.0 analyzer with embedded and packaged AsmResolver
assemblies. Generated C# links against runtime types and native exports by name.
Check reflection, string-emitted calls, MSBuild imports and package contents
before removing any path. The publish workflow is outside this local exercise.

## Work queue

In the 40 commits through the baseline, BoltFfiCodeGenerator, UniFFIGenerator,
and CodeGenerator changed 24, 17 and 16 times.

| Status | Change and local verification |
| --- | --- |
| Done | Shared test fixtures and Release verification (`d6ad055`, `5b69781`). Negative checks cover a failing assertion and a Cargo exit code of 37. |
| Done | Per-call BoltFFI state, managed signatures and native imports (`1064029` through `3dbf92b`). Reentry and a complex constructor exposed incorrect output on the base revision. Compilation and reflection check managed and native signatures. |
| Done | Shared names and signature eligibility (`db534c0`, `7713d33`). Prediction does not require an export. Actual BoltFFI binding requires a symbol and return plan. |
| Done | Incremental inputs, method ownership, crate routing and output (`3ffba18` through `2d5e891`). 214 tests passed. A local Roslyn probe compared 160 sources and 64 diagnostic logs byte for byte across 64 settings. The matrix checks generation, with separate compilation tests for representative outputs. |
| Done | UniFFI imports, futures, signatures, numeric bindings and converters (`d33b1f9` through `716fa4e`). A compiled fixture exposed four swapped-field decoders. The constructor order and wire order are now tested separately. |
| Done | BoltFFI encoding, payload bounds and future lifetime (`85f30fc` through `77e95bb`). 276 tests passed. Two cancellation-count tests failed before the fix. Concurrent handle and lifetime tests also passed five repeated runs. |
| Done | Bounded binary parsing and symbol registration (`a248b23` through `0aa0430`). Real Rust/LLVM fixtures for seven targets produced identical metadata names on 19 files. Synthetic tests cover byte order, malformed bounds, index variants and padding. |
| Done | Cache and build invalidation (`9c86ed2`, `75fb966`). A local consumer regenerated after adding, rewriting and removing adjacent archives. Its original stamp was unchanged and a repeated build skipped compilation. |
| Done | Package integration (`f56590f` through `6c9a210`). 319 tests passed. The packaged benchmark bindings ran on net8.0, net10.0 and win-x64 NativeAOT. The static test originally failed to link the Windows address-wait APIs. |
| Done | Build and clean share Cargo manifest, package selection and validation (`4bfb6cf`). The package test uses an echo command to exercise both paths without cleaning the workspace. |
| Done | BoltFFI type plans, declaration text and per-envelope references (`8e5211e` through `9682d9b`). Before and after results matched on 10,773 local parser cases. 339 tests passed. |
| Done | UniFFI slice bounds, callable layouts and literal consumption (`9f3cb0a` through `1cb5231`). A three-byte input reproduced two integer overflow failures. Tests truncate four signature fixtures at every byte and check their checksums. |
| Done | BoltFFI recursive metadata reads (`968dcb2`). A separate process recovered the three valid frames around two 100,000-level frames on 512, 1024 and 4096 KiB stacks. 359 tests passed. |
| Done | Built-in codecs, optional errors and C# 15 unions (`dcef5fc` through `033b7ba`). A compiled 51-field model and both .NET 11 union formats round-trip. The package also runs a native union against Rust. |
| Done | Collection loops, field defaults, variant tags and nested codecs (`21b6717` through `9cb3563`). Both writer forms run against nested maps, sets and options. Shared Cdecl parameters are checked through live generated callbacks, with and without direct dispatch. Managed aliases are tested separately from import selection. |
| Done | Fallible class outputs (`0f0685e`). Two compilation tests and a temporary Rust fixture using BoltFFI 0.31.0 exposed mismatched imports. After the fix the real library passed 25 rounds of constructors, factories, scalar and buffer calls with eight error paths. 377 tests passed. |
| Done | Call argument scope, result conversion and record errors (`c3067a0` through `f0003a3`). A Rust fixture exercised ten error paths and the normal calls in 25 rounds. |
| Done | Callback registration, handle rollback and argument encoding (`ca7a6d7`, `627a9a2`). Six regression tests first failed. In the 64-setting matrix all diagnostic logs and 112 sources stayed identical. A local script checked the remaining 48 sources against the original with only the expected cleanup edits applied. |
| Done | Handle reuse and big-endian streams (`3193af6` through `9962318`). Filled and reused the handle table. On net8.0 and net10.0 the local UniFFI and BoltFFI wire probes matched the original 3,725,046 and 576,272 bytes respectively. |
| Done | Roslyn test isolation and compilation (`42cf346` through `b0194db`). All 403 tests passed with the same discovered IDs after splitting files. Driver tests now compile user and generated code together, including a synthetic dual export through a COFF archive. |
| Done | Arbitration (`602bfbc`, `d69183d`). A local comparison over 105,001 signatures and three preferences matched the original choices and reason text. The warmed numeric-signature probe reported zero managed bytes for 1, 8 and 32 inputs. This is a narrow allocation check. |
| Done | Callback dispatch, slots and completion (`a212864` through `54093fc`). Two failed partial-hook cases showed an extra buffer free. Compiled Cdecl fixtures exercise hook fallback, deferred completion and synchronous replies. |
| Done | Pending callbacks and registration (`fc90ef1` through `af24ac8`). Reproduced drop-time leaks, escaping exceptions and unpublished table leaks. Verified 25 rounds with UniFFI 0.32, with separate controlled managed tests for drop races and injected failures. |
| Done | UniFFI call ownership (`fa0d32d` through `2c745f4`). The constructor test detected a null Arc release. Eleven pre-transfer cases failed before the fix. Afterward 465 tests passed. In the generation matrix 64 sources and all diagnostic logs matched the base. A local comparison applied the reviewed edits to the other 96 and checked every byte. |
| Done | BoltFFI pre-call cleanup (`7f29099`). Six failures reproduced before the fix. Two post-transfer controls keep the proxy and callback owned by Rust. |
| Done | Callback selection (`211e65e` through `c483b1b`). Compiled explicit implementations and duplicate names across engines. Renaming an unrelated interface implementation now keeps binding output cached in a tracked Roslyn run. Renaming a real target still triggers generation. |
| Done | UniFFI future imports (`03f91a3`, `236550a`). Native calls round-trip signed byte, boolean, object and full-width unsigned values against UniFFI 0.32 over 25 rounds. |
| Done | Benchmark verification (`f2904ce` through `f814b44`). A corrupt final byte and an extra echo suffix passed the old verifier and failed the new one. Release output and all 224 discovered benchmark names stayed identical. Timing methods are untouched. |
| Done | Crate assembly (`f31e848`, `be74dcc`). Three repeated-build tests exposed duplicate members. All 19 binary samples retained their metadata. |
| Done | Imported types (`8e3618b` through `433e56f`). A pair estimated at two bytes actually wrote nine. Both enum layouts failed to compile for optional values and streams. Compiled round-trips, stream signatures and the .NET 11 nullable native union passed after the fixes. 507 tests passed. |
| Done | UniFFI layout traversal (`e5b9824`). A local probe checked 31,250 widths and 25 generated bindings. A 50,000-level graph finished on three small stacks. |
| Done | UTF-8 transfer and allocation bounds (`a94acc9` through `6ee19b4`). Tests cover a failed write, signed lengths, checked field and collection totals, and mixed map widths. A valid five-byte entry with an empty record previously failed. |
| Done | Callback discovery and dispatch (`9102d17`, `dd6ec47`). Both Cdecl bridges returned 1, 1, 1 when a derived class reimplemented its interface. Both now return 1, 2, 1. All 533 tests passed. |
| Done | Type ownership and namespaces (`3a03768`, `557b4d8`). Four preferences retain the input list on repeated use. Five tests first failed on global aliases. The dual bindings now compile into one namespace. |
| Done | UniFFI parameters and both callback bridges (`06fc505` through `9636f87`). Named calls reached all seven original positions. Cdecl tests cover an input shadowing the receiver, the partial hook, direct dispatch and the async reply. |
| Done | BoltFFI call state and parameters (`9964189` through `e2e8209`). Two tests cover 17 parameter names. A temporary dual-engine Rust library first failed C# compilation. 25 rounds then verified named arguments and cancellation parameters on both engines, plus BoltFFI errors. |
| Done | Constructor reads (`8c0ca5e`). An encoded field named reader failed compilation. Tested a re-ordered external constructor and read/write bytes. 555 tests passed, plus the .NET 11 union and both native fixtures. |
| Done | Async partial methods (`b512a80`, `cfce83e`). Five cases exposed missing implementations or incorrect alias handling. Both implementations in a real consumer also produced CS1066. The dual library now runs with warnings as errors, including both cancellation tokens. |
| Done | BoltFFI vector lengths (`a58697a`). The old callback received zero of three integers. A compiled length expression produced 8 for 4,294,967,304 bytes. Both directions now use the native units. A temporary Rust fixture passed 25 rounds including records, empty lists, direct and mixed callbacks. |
| Done | Buffer bounds and library resolution (`7d337f3`, `76eca61`). A capacity of three previously permitted a seven-byte view. In a controlled copy, a second registrar returned before installation on net8.0 and net10.0. It now waits. The host resolver remains in control. |
| Done | BoltFFI callback proxy (`014b25e`). Three tests exposed early release during invocation, cloning and concurrent disposal. Added a nested call case. All 581 tests passed. Five repeated runs of 62 lifetime and concurrency tests passed. |
| Done | Class and proxy lifetimes (`c93fa43` through `1002284`). Tested competing calls, disposal, aliasing, entry failure and transfer. A temporary Rust library counted exactly 250 drops over 25 rounds. |
| Done | Returned buffers and bulk reads (`d3b8d61` through `83026fa`). Injected status, cancellation and truncated input failures. Wire probes matched the base on .NET 8 and 10. |
| Done | Package API checks and quickstart (`d9084ed` through `069ac94`). SDKs 10 and 11 passed. Renaming a parameter on either side failed the strict check. Built the README consumer against UniFFI 0.32.2 and the local package in Debug and Release. |
| Done | Names and declaration ownership (`c0450b3` through `d451ab9`). Three Rust consumers exposed missing types and duplicate declarations in the original package. The new package passed 25 rounds each across crates, engine namespaces and snake_case metadata. All 652 tests passed. |
| Done | BoltFFI subscriptions (`eda4708` through `92497c1`). A C# consumer of a Rust library using BoltFFI 0.31.0 ran 25 rounds across five instance streams, including direct and encoded batches, early exit and disposal. Eighteen legacy metadata shapes generated identical stream code. |
| Done | Dependency boundaries (`e0291ca`). In a temporary copy, adding cross-reader edges and a Codegen reference to Arbitration broke exactly the three affected isolation tests. The entire project still compiled. Removing the edges restored all four checks. |
| Done | Analyzer loading and packaging (`74f2a34` through `c3e7380`). The legacy host read a real PE using only embedded dependencies. A .NET 10 host read the same crate and reclaimed both contexts for all seven combinations of lower-version parser stubs. Cold and repeated packs produced the same four analyzer files. |
| Next | Check preference declarations and run the final integration suite. |

### Decisions

The Roslyn entry point registers the pipeline. `AnalyzerDependencies.props`
lists the parser packages, resources and build outputs. `AnalyzerDependencies`
uses those embedded names. A .NET Framework host resolves exact simple names.
On a modern host, a lower version in the analyzer context triggers a local
fallback for the entire parser group. Existing compatible names remain
host-owned. Unloading detaches the handler and releases the fallback.
`LibraryInputs` owns library invalidation. `GeneratorSettings` and
`UserDeclarations` normalize independent inputs. `BindingOutput` deduplicates
per invocation. `CrateMap` scopes names to a library. `TypeBindings` filters
coexisting declarations without editing its inputs. `MethodBindings` matches
declarations and passes preferences to `InteropArbitrator`. Emitters never
change cached metadata. Generated hints, source encoding, SHA-256, diagnostic
IDs and public entry points remain stable.

Pair the engines by configuration. Resolve references using the namespace
each engine actually emits. A top-level type and a member of the methods
class can coexist. Keep the broad `Error` diagnostics and the existing
selection when both engines and a type shared the same name. Extra type
matches use the exact C# namespace and spelling. An enum shared only by
its managed spelling can retain explicit BoltFFI discriminants in `Auto`.
The UniFFI converter always maps variants to its own one-based tags.

ConstructorFields preserves declaration order for decoding even when required
C# constructor parameters precede optional ones. Use named read arguments
for records even when the local order matches. An externally supplied
constructor can declare its parameters in another order.
NumericBinding owns integer and float widths. WireEncoding writes the same bytes to the BoltFFI heap and
span writers. Each writer retains its storage and growth policy. The two
native async ABIs have independent callback signatures and handle maps.
FutureContinuation owns the poll gate, token registration and pool eligibility.
UniFFI keeps cancellation registered during completion. BoltFFI unregisters first.

Keep distinct wire formats, buffer ownership and native future protocols.
Changing the behavior of `PreferUniFFI` for shared free methods or adding a
namespace to paired object-method keys would affect existing source selection.
Both decisions require a separate compatibility review. The current behavior
is retained without a fallback path to remove.

The cache tracks path, time and length for the full UniFFI search order
(`.lib`, `.a`, then the original file). BoltFFI reads only the requested
file. MSBuild exposes optional `UniFFISidecars` metadata while retaining
the old stamp. Changing content without changing timestamps or length
can still evade invalidation. NativeDependencies.targets owns native
dependency traversal and the Windows system library list. A project
that only forwards dependencies does not opt in to Cargo.

For BoltFFI inputs, `BoltFfiType` decodes payloads and results.
`BoltFfiTypeReferences` resolves an entire envelope before it is cached.
Data declarations share field keys, defaults and docs. Callables share the
protocol symbol reader. Async symbols fall back as a group when the poll
symbol is missing. Stream entries fall back individually. A type ID is local
to its declaration kind. The final name determines the wire layout.

BoltFFI managed signatures and method selection live in Signatures. Class
ownership and instance methods are separate from the free function surface.
NativeParameter owns the pointer and length expansion for imports and callback
slots. NativeResult owns the return slot and optional output pointer. The
fallible class output uses BoltFFI's native u64 carrier. Existing object,
release and future imports use pointer-sized handles. Any wider change to
32-bit interop needs a native target and a compatible migration.

A partial implementation cannot supply effective defaults. The defining
partial method owns its defaults. The generated interface still reflects
metadata. Look up managed async declarations when considering a bare alias
only if there is no synchronous candidate for that name.

ParameterNames preserves user names and disambiguates synthetic parameters
and locals. Only private callback bridges use positional names. MethodSignature
keeps BoltFFI parameters in declaration order across imports, wrappers and
callbacks. CallBody keeps a single method's results and temporaries in scope.
CallArguments scopes pins and rentals to the initial native call. Calls owns
success conversion across sync and async forms. A callback bridge frees
a vtable only before publication and removes its managed root when native
creation fails. Rust owns successful registrations. Cleanup after transfer
must follow that protocol.

HandleLifetime shares the closing bit and borrow count for proxy and class
receivers. Within one generated binding, class arguments are borrowed
unless the handle plan explicitly transfers a class by value. Roll back
unsubmitted transfers in reverse order. A successful native entry commits
the transfer even if lifting the result fails. An external class still
supplies `GetHandle` and manages its lifetime independently.

A stream follows the class that owns its subscription. Keep the receiver
alive through subscription and give the enumerator its own cleanup.
A direct batch uses an element count and caller-provided storage. An
encoded batch returns owned bytes, including an empty probe. The older
untagged shape keeps its separate native signatures.

NativeParameter also owns vector length units. Primitive vectors carry
element counts. Record vectors carry bytes. FfiBuf carries bytes in either
case. WireReader enforces any positive capacity and preserves pointer-only
views with capacity zero. The caller must supply a valid memory range.

CallbackProxy borrows the same vtable for calls and clones. Disposal closes
the proxy to new work and the last borrower releases the handle. No lock is
held across user code. UniffiLibraryResolver publishes registrations under
a per-assembly lock. Its lookup path stays independent of registration.

SignatureShape describes overload eligibility for arbitration. CallbackDispatch
selects direct targets. UniFFI CallbackSlot maps a method to the corresponding
vtable pointer, callback declaration and result struct. Dispatch lifts each
input once. The fallback reuses those values if a partial hook declines.
On deferred completion the winning claim transfers the response. A drop
before conversion skips the work. A drop during conversion rolls it back.

UniFFI Lowering pairs each conversion with its release operation. CallArguments
guards the interval from the first conversion to the return of the native
call. The caller checks status and lifts results outside that guard. Custom
converters for functions and factories historically required only `Lower`.
The generator can reclaim their buffers when they implement
`FfiConverterRustBuffer<T>`. An opaque converter without a release contract
keeps its existing behavior. Receiver calls retain their original `Free`
requirement.

SingleCrateAggregator attaches pending members once. MetadataAggregator keeps
the order of discovery. The first discovered crate may be empty. BuildAll
omits empty crates. Build returns the first remaining crate or a fresh
empty instance. BindingNames owns the module prefix used
by aggregation and type resolution. Wire sizes cannot use a local name for
an imported type. Optional values and async streams let the C# compiler
unwrap a present item, including a struct from another crate.

The UniFFI future plan assigns boolean to the signed byte family. When a
numeric result shares a completion import with an object, the import keeps
all 64 bits and only object consumers convert to a pointer. Existing public
TypeHelper conventions remain available to standalone callers.

Two native lifecycle questions remain. A dropped UniFFI callback still sends
no reply. The Rust oneshot sender is reconstructed on reply in UniFFI 0.32.
Verify native ownership with upstream before changing that protocol.
A clone callback has no error channel for handle exhaustion. The native
code treats zero as an invalid handle. A new capacity policy would require
a compatible convention on both sides.

Test fixtures in BoltFfiCodegen, Arbitration and Performance keep the previous
class names and xUnit collection boundaries. New cases can live alongside
the behavior they exercise. GeneratedBindings shares immutable references
and creates a new compilation per test. BoltTestLibrary owns the temporary
file, stamp and driver for a single test.

### Compatibility decisions still open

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

### Two independent changes

The callback optimization (`7b4ac0f`) and missing-export warnings
(`c4048e1`) both changed UniFFIGenerator. At `6eea0c8` the two emitters
wrote five direct-call conditions, and three output paths reported UFFI0021.
For changes to the existing rules, the following paths are independent.

| Rule | Where to change it | Filter for dotnet test |
| --- | --- | --- |
| Which callbacks can run directly | CallbackCandidates resolves declarations, CallbackTargets handles ambiguity, CallbackDispatch owns the type guard and order for both engines | `FullyQualifiedName~CallbackSelectionTests\|FullyQualifiedName~CallbackDispatchTests` |
| When a missing export warrants a warning | SignatureShape and InteropArbitrator classify the signature. MethodBindings.Decide applies the preference and warning scope. BindingOutput formats the diagnostic. | `FullyQualifiedName~Suboptimal\|FullyQualifiedName~MissingExportWarningDefaultsAndPreferenceScope` |

The file comparison is a reading of history and present call sites. It does
not replay the two features. Adding compiler inputs can still involve
UniFFIGenerator, GeneratorSettings and the package props. New output data
can require BindingOutput changes. GeneratedBindings and BoltTestLibrary
remain common test infrastructure.

At `dd6ec47`, a disposable source copy was rebuilt for each experiment.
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

### Verification loop

For each change run the affected test class with
`dotnet test UniFFISharp.Tests -c Release --filter FullyQualifiedName~ClassName`,
then the full suite. Rebuild the benchmark and compare generated sources for
emitter changes. Recheck both runtime targets, pack and verify a real consumer
at integration points. Each local commit is a rollback boundary.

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
