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
and CodeGenerator changed 24, 17 and 16 times. Start with reliable fixtures
and Release checks, then isolate per-run state, split input discovery from
binding decisions, and remove repeated ABI and encoding rules. Review archive
handling, build integration and package consumers. Keep separate policies for
different wire formats, allocation strategies and native async contracts.

For each change run the affected test class with
`dotnet test UniFFISharp.Tests -c Release --filter FullyQualifiedName~ClassName`,
then the full suite. Rebuild the benchmark and compare generated sources for
emitter changes. Recheck both runtime targets, pack and verify a real consumer
at integration points. Each local commit is a rollback boundary.
