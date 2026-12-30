[CmdletBinding()]
param([string]$AppDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'release/app'), [switch]$RequireDistribution)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path -LiteralPath $AppDirectory).Path.TrimEnd('\')
$manifest = Get-Content -LiteralPath (Join-Path $root 'build-manifest.json') -Raw | ConvertFrom-Json
if ($manifest.runtime -ne 'net481' -or $manifest.selfContained -or $manifest.singleFile) {
    throw 'Expected a .NET Framework 4.8.1 package without a bundled runtime.'
}
if ($RequireDistribution -and -not $manifest.distribution) { throw 'Expected a distribution build.' }
$required = @('Dimzip.exe', 'Dimzip.exe.config', 'Dimzip.Core.dll', 'SharpCompress.dll', 'ICSharpCode.SharpZipLib.dll', 'BouncyCastle.Cryptography.dll', 'System.Text.Json.dll')
if ($manifest.distribution) { $required += "DimzipMenu-$($manifest.version).dll" }
foreach ($name in $required) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) { throw "Package file missing: $name" }
}
[xml]$config = Get-Content -LiteralPath (Join-Path $root 'Dimzip.exe.config') -Raw
if ($config.configuration.startup.supportedRuntime.sku -ne '.NETFramework,Version=v4.8.1') {
    throw 'Incorrect .NET Framework startup configuration.'
}
foreach ($dependency in $config.configuration.runtime.assemblyBinding.dependentAssembly) {
    $name = $dependency.assemblyIdentity.name
    $library = Join-Path $root "$name.dll"
    if (-not (Test-Path -LiteralPath $library -PathType Leaf)) { throw "Redirected assembly missing: $name" }
    if ([string][Reflection.AssemblyName]::GetAssemblyName($library).Version -ne $dependency.bindingRedirect.newVersion) { throw "Binding redirect mismatch: $name" }
}
$assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $root 'Dimzip.exe'))
if ($assembly.ProcessorArchitecture -ne 'Amd64') { throw 'Expected a managed x64 executable.' }
$actualVersion = (Get-Item -LiteralPath (Join-Path $root 'Dimzip.exe')).VersionInfo.ProductVersion
if ($actualVersion -ne $manifest.version) { throw "EXE version mismatch: $actualVersion" }
$listed = @{}
foreach ($file in $manifest.files) {
    $path = [IO.Path]::GetFullPath((Join-Path $root $file.path))
    if (-not $path.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Manifest path escaped the package.' }
    if ($listed.ContainsKey($path)) { throw 'Duplicate manifest path.' }
    $listed[$path] = $true
    $item = Get-Item -LiteralPath $path
    if ($item.Length -ne $file.length -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $file.sha256) { throw "Package hash mismatch: $($file.path)" }
}
foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File) {
    if ($file.FullName -eq (Join-Path $root 'build-manifest.json')) { continue }
    if ($file.Name -match '^(coreclr|clrjit|hostfxr|hostpolicy|System\.Private\.CoreLib|PresentationFramework|.*_cor3)\.dll$|\.(runtimeconfig|deps)\.json$') {
        throw "Unexpected .NET runtime file: $($file.Name)"
    }
    if (-not $listed.ContainsKey($file.FullName)) { throw "Untracked package file: $($file.Name)" }
}
Write-Host "PACKAGE: OK ($($manifest.version), $($manifest.files.Count) files, $($manifest.runtime), SHA-256 verified)"
