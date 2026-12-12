#requires -Version 7
# Build a private feed, then exercise a consumer that only sees the package.
# The bridge deliberately has no Cargo configuration or package reference.
[CmdletBinding()]
param([switch] $NativeAot, [switch] $NativeUnions)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root "obj/package-check/$([Guid]::NewGuid().ToString('N'))"
$feed = Join-Path $work 'feed'
$packages = Join-Path $work 'packages'
$bench = Join-Path $root 'benchmarks'
$release = Join-Path $bench 'target/release'
$dynamic = if ($IsWindows) { 'uniffi_bench.dll' } elseif ($IsMacOS) { 'libuniffi_bench.dylib' } else { 'libuniffi_bench.so' }
$static = if ($IsWindows) { 'uniffi_bench.lib' } else { 'libuniffi_bench.a' }

function Invoke-PackageCheck([scriptblock] $Run) {
    & $Run
    if ($LASTEXITCODE -ne 0) { throw "Package check exited with code $LASTEXITCODE while running $Run" }
}

function Assert-AnalyzerContents([string] $Directory) {
    $file = Join-Path $Directory 'UniFFISharp.Generator.dll'
    $generator = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file))
    $dependencies = @($generator.GetManifestResourceNames() | Where-Object { $_ -like 'AsmResolver*.dll' })
    $files = @(Get-ChildItem -LiteralPath $Directory -File -Filter '*.dll')
    if (!$dependencies.Count -or $files.Count -ne $dependencies.Count + 1) {
        throw "Unexpected analyzer files in $Directory. Found $($files.Name)"
    }
    foreach ($name in $dependencies) {
        $stream = $generator.GetManifestResourceStream($name)
        try {
            $embedded = Get-FileHash -InputStream $stream
            $packaged = Get-FileHash -LiteralPath (Join-Path $Directory $name)
            if ($embedded.Hash -ne $packaged.Hash) { throw "The packaged $name differs from its embedded copy." }
        } finally {
            $stream.Dispose()
        }
    }
    Write-Host "Verified $($dependencies.Count) embedded and packaged parser dependencies."
}

New-Item -ItemType Directory -Path $feed | Out-Null
Write-Host "Checking local consumers in $work"
# Cargo discovers the benchmark's boltffi_metadata setting from this directory.
Push-Location -LiteralPath $bench
try {
    Invoke-PackageCheck { cargo build --release --locked --target-dir "$bench/target" --package uniffi_bench }
} finally {
    Pop-Location
}
Invoke-PackageCheck { dotnet pack "$root/UniFFISharp" -c Release -o $feed --nologo }
$version = (Get-Item "$feed/UniFFISharp.*.nupkg").BaseName.Substring('UniFFISharp.'.Length)
$archive = (Get-Item -LiteralPath "$release/$static").FullName

# Leave .NET 10 as the input to the MSBuild and optional NativeAOT checks below.
$frameworks = @('net8.0', 'net10.0')
if ($NativeUnions) { $frameworks = @('net11.0') + $frameworks }
foreach ($tfm in $frameworks) {
    $dir = Join-Path $work $tfm
    Copy-Item -LiteralPath "$PSScriptRoot/PackageTests" -Destination $dir -Recurse
    $app = Join-Path $dir 'App/App.csproj'
    $props = @("-p:TestFramework=$tfm", "-p:TestPackageVersion=$version", "-p:Configuration=Release",
               "-p:DynamicLibrary=$release/$dynamic", "-p:StaticLibrary=$archive")
    Invoke-PackageCheck { dotnet restore $app --source $feed --packages $packages @props --nologo }
    Invoke-PackageCheck { dotnet build $app --no-restore @props --nologo }
    Invoke-PackageCheck { dotnet "$dir/App/bin/Release/$tfm/App.dll" }
}

Assert-AnalyzerContents (Get-Item "$packages/uniffisharp/*/analyzers/dotnet/cs").FullName

# Inspect the package's build and clean arguments without running Cargo clean.
$probe = New-Item -ItemType Directory -Path "$work/cargo-probe"
$manifest = Join-Path $probe.FullName 'Cargo.toml'
Set-Content -LiteralPath $manifest -Value '[workspace]'
$cargoProps = $props + @("-p:UniFFICargoManifestPath=$manifest", '-p:UniFFIPackageName=probe-crate',
                        '-p:UniFFICargoClean=true', '-p:_CargoExecutable=echo')
$bindings = Join-Path $dir 'Bindings/Bindings.csproj'
foreach ($specified in 'true', 'false') {
    $output = Invoke-PackageCheck {
        dotnet msbuild $bindings -nologo @cargoProps "-p:UniFFICargoPackageSpecified=$specified" `
            '-t:_UniFFIRunCargoCore,UniFFICleanCargo' '-getProperty:_CargoCommand,_CargoCleanCommand'
    }
    $commands = ($output | ConvertFrom-Json).Properties
    foreach ($command in $commands._CargoCommand, $commands._CargoCleanCommand) {
        if (!$command.Contains("--manifest-path ""$manifest""") -or
            $command.Contains(' --package "probe-crate"') -ne ($specified -eq 'true')) {
            throw "Unexpected Cargo arguments in $command"
        }
    }
}

# Query MSBuild directly without requiring the NativeAOT toolchain.
foreach ($project in 'Bindings', 'Bridge', 'App') {
    $path = Join-Path $dir "$project/$project.csproj"
    $targets = if ($project -eq 'Bindings') {
        '-p:UniFFILinkMode=Static', '-t:UniFFIEmitInput'
    } else {
        '-p:PublishAot=true', '-t:ResolveTransitiveUniFFINativeLibraries'
    }
    $output = Invoke-PackageCheck {
        dotnet msbuild $path -nologo @props @targets '-getItem:NativeLibrary,DirectPInvoke' '-getProperty:_UniFFIImported'
    }
    $result = $output | ConvertFrom-Json
    $files = @($result.Items.NativeLibrary.Identity)
    $names = @($result.Items.DirectPInvoke.Identity)
    if (($files -eq $archive).Count -ne 1 -or ($names -eq [IO.Path]::GetFileNameWithoutExtension($archive)).Count -ne 1) {
        throw "Incorrect native dependencies for $project. Found $files and $names"
    }
    if ($project -ne 'Bindings' -and $result.Properties._UniFFIImported) {
        throw "The transitive project $project unexpectedly imported direct build rules."
    }
    if ($IsWindows) {
        foreach ($system in 'ws2_32.lib', 'iphlpapi.lib', 'userenv.lib', 'bcrypt.lib', 'synchronization.lib') {
            if (($files -eq $system).Count -ne 1) { throw "Expected one $system in $project." }
        }
    }
    Write-Host "Verified static inputs for $project."
}

if ($NativeAot) {
    # Reuse the installed SDK's runtime packs, keeping the test package isolated.
    $cache = Invoke-PackageCheck { dotnet msbuild "$root/UniFFISharp/UniFFISharp.csproj" -nologo -getProperty:NuGetPackageRoot }
    $rid = [Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
    $aot = $props + @("-p:RuntimeIdentifier=$rid", "-p:RestoreFallbackFolders=$cache",
                      '-p:PublishAot=true', '-p:SelfContained=true', '-p:UniFFILinkMode=Static')
    Invoke-PackageCheck { dotnet restore $app --source $feed --packages $packages @aot --nologo }
    Invoke-PackageCheck { dotnet msbuild $app -nologo @aot '-t:Build;ComputeFilesToPublish' }
    $native = Join-Path $dir "App/bin/Release/$tfm/$rid/native"
    $executable = if ($IsWindows) { 'App.exe' } else { 'App' }
    if (Test-Path -LiteralPath "$native/$dynamic") { throw "Unexpected dynamic library in $native" }
    Invoke-PackageCheck { & "$native/$executable" }
    Write-Host "Verified NativeAOT static linkage on $rid."
}
