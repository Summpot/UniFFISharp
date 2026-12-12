# UniFFISharp

**UniFFISharp** is a Roslyn-native, zero-CLI UniFFI binding generator and runtime for .NET and Rust.

## Features

- **Zero-CLI Workflow**: Driven directly by MSBuild and Roslyn Incremental Source Generators. No manual code generation scripts or CLI bindgen tools needed.
- **Auto Cargo Integration**: Automatically detects and builds Cargo projects (`cargo build` / `cargo rustc`), extracts UniFFI metadata directly from PE (`.dll`/`.lib`), ELF (`.so`/`.a`), or Mach-O (`.dylib`/`.a`) binaries using `AsmResolver`.
- **First-class NativeAOT & Static Linking**: Seamless static linking into NativeAOT applications via `DirectPInvoke` with automatic Windows/Linux system library resolution.
- **Async & Task Support**: Idiomatic two-way `Task` / `Task<T>` asynchronous Rust FFI.
- **Async Streams (`IAsyncEnumerable<T>`)**: Automatic `IAsyncEnumerable<T>` generation for Rust async iterator / stream objects via method signature heuristics.
- **Two-way Callback Interfaces**: Pass C# delegates / interface implementations to Rust.
- **Extensible Partial Types**: All generated records, object classes/interfaces, tagged unions, and error classes are declared as `partial` for easy custom extension.
- **Cross-Compilation Ready**: Built-in integration with Zig toolsets for easy cross-platform compilation.

## Quickstart

Place `my_rust_lib` and `MyProject` in sibling directories. The example
uses the package version shown in the project file. For a local checkout,
run `dotnet pack UniFFISharp -c Release -o obj/feed` from the repository
root. Use the version from that build and the local feed path when restoring.

### 1. Rust crate (`Cargo.toml`)

```toml
[package]
name = "my_rust_lib"
version = "0.1.0"
edition = "2024"

[lib]
crate-type = ["cdylib", "staticlib"]

[dependencies]
uniffi = { version = "0.32", features = ["tokio"] }
```

Save the Rust entry point in `my_rust_lib/src/lib.rs`.

```rust
uniffi::setup_scaffolding!();

#[uniffi::export]
pub fn add(a: u64, b: u64) -> u64 {
    a + b
}
```

### 2. C# Project (`MyProject.csproj`)

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>

    <!-- Point to Cargo.toml (or omit if in project/parent directory) -->
    <UniFFICargoProject>..\my_rust_lib\Cargo.toml</UniFFICargoProject>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="UniFFISharp" Version="0.3.14" />
  </ItemGroup>
</Project>
```

### 3. Call Rust from `MyProject/Program.cs`

```csharp
using System;
using MyRustLib;

ulong sum = MyRustLibMethods.Add(40, 2);
Console.WriteLine($"Result: {sum}"); // Result: 42
```

Run `dotnet run` from `MyProject`. For a local package, run
`dotnet restore --source /path/to/obj/feed` first, then `dotnet run --no-restore`.
MSBuild invokes Cargo before the generator reads the native library.

## Multi-Crate Support (`uniffi_reexport_scaffolding!`)

UniFFISharp provides out-of-the-box support for Rust projects aggregating multiple component crates via `uniffi_reexport_scaffolding!()`.

- **Multi-File Generation**: Emits an isolated `UniFFIBindings.{crateNorm}.g.cs` for each component crate.
- **Isolated P/Invokes**: Each crate gets its own internal library handler and entry points matching its crate prefix (`uniffi_{sub_crate}_...`).
- **Cross-Crate Types**: Automatically resolves types and converters across crate boundaries with appropriate namespace prefixes.

### Configuring Namespaces

Use the `<UniFFINamespace>` MSBuild property to configure root and sub-crate namespaces in a single property separated by commas `,`, semicolons `;`, or pipes `|`:

```xml
<PropertyGroup>
  <!-- 
    Format: [RootNamespace], [crate1=SubNamespace], [crate2=global::AbsoluteNamespace]
    - Sub-crate namespaces without 'global::' are relative to RootNamespace.
    - Sub-crates using 'global::' escape to an absolute namespace.
    - Unconfigured sub-crates default to {RootNamespace}.{SubCratePascalCase}.
    - Delimiters: Comma ',', semicolon ';', or pipe '|' are supported.
      (UniFFISharp automatically URL-encodes MSBuild properties to prevent Roslyn 
       EditorConfig from truncating semicolons or hashes).
    - Advanced: 'base64:...' and 'hex:...' prefixes are also supported.
  -->
  <UniFFINamespace>MyCompany.Sdk, sub_alpha=Security, sub_legacy=global::LegacyVendor</UniFFINamespace>
</PropertyGroup>
```

In the example above:
- Umbrella crate maps to `MyCompany.Sdk`
- `sub_alpha` maps to `MyCompany.Sdk.Security`
- `sub_legacy` maps to `LegacyVendor`
- Unconfigured sub-crates (e.g. `sub_beta`) map to `MyCompany.Sdk.SubBeta`

## BoltFFI Dual-Engine Coexistence (v0.3.0+)

`Auto` and `Dual` inspect both UniFFI metadata and BoltFFI's `.boltffi`
section. Aggregate BoltFFI exports are routed to the component that
owns each symbol. When the two engines share a component namespace,
the default planner chooses between matching free functions.
A function exported by only one engine can still be used.
The [selection rules](benchmarks/README.md#auto-engine-selection) cover
scalars, strings, records and collections. Supported async exports also
participate in selection. The generator uses the selected engine's future
protocol. Method preferences on partial declarations take priority over
type and project preferences during selection.

[TypeBindings](UniFFISharp.Generator/Pipeline/Bindings/TypeBindings.cs) assigns
shared types separately from [method selection](UniFFISharp.Generator/Pipeline/Bindings/MethodBindings.cs).
When compatible records or data enums share a managed declaration,
each engine retains its own wire field order and variant tags.
`PreferUniFFI` keeps independent method generation for the two engines.
If both expose identical free methods, use separate namespaces or select
a single engine to avoid duplicate declarations. `Error` reports detected
symbol collisions as `UFFI0020`.

### Engine settings

```xml
<PropertyGroup>
  <!-- Choose Auto (default), Dual, UniFFI or BoltFFI. -->
  <UniFFIEngine>Auto</UniFFIEngine>

  <!-- Choose Auto (default), PreferBoltFFI, PreferUniFFI or Error. -->
  <UniFFIEnginePrefer>Auto</UniFFIEnginePrefer>

  <!-- UFFI0021 is enabled by default during joint selection. Set true to also check single-engine builds. -->
  <UniFFIWarnSuboptimalEngine>true</UniFFIWarnSuboptimalEngine>

  <!-- Uncomment to generate BoltFFI in a separate namespace. -->
  <!-- <BoltFFINamespace>MyCompany.Sdk.Bolt</BoltFFINamespace> -->
</PropertyGroup>
```

### Runtime and ownership

Generated BoltFFI bindings use `UniFFISharp.BoltFfi` from the runtime package
for `FfiBuf`, `FfiStatus`, wire codecs, streams and async completion.
Keep each handle with its own binding.

When a BoltFFI export takes a class **by value**, Rust owns the object
once the native entry point returns. This includes Rust `Err` results and
async calls that have started. The generated wrapper rejects further use.
A borrowed class parameter remains usable until disposed.
These guarantees cover classes emitted with the call. A custom or imported
class must implement the native library's ownership contract.

## Verifying a local build

The [source map](docs/refactoring.md#source-layout) pairs each module with
its tests. The [verification guide](docs/refactoring.md#verification-loop) covers the
test suite, API checks and local package consumers. The package checks also
exercise transitive native library references. On Windows, the targets add
`synchronization.lib` for the Rust address-wait functions when statically linking.

## License

MIT OR Apache-2.0
