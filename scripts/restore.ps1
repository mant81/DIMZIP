# Downloads the pinned build inputs into packages/. Needs no SDK, NuGet or Visual Studio.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$ProgressPreference = 'SilentlyContinue'
$projectRoot = Split-Path $PSScriptRoot -Parent
$packages = Join-Path $projectRoot 'packages'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.IO.Compression.FileSystem
New-Item -ItemType Directory -Path $packages -Force | Out-Null

[xml]$list = Get-Content -LiteralPath (Join-Path $projectRoot 'build/packages.xml') -Raw
foreach ($package in $list.packages.package) {
    $name = "$($package.id).$($package.version)"
    $target = Join-Path $packages $name
    if (Test-Path -LiteralPath (Join-Path $target '.verified')) {
        if ((Get-Content -LiteralPath (Join-Path $target '.verified') -Raw).Trim() -eq $package.sha256) { continue }
        throw "Package differs from build/packages.xml. Remove it and retry: $target"
    }
    $id = $package.id.ToLowerInvariant()
    $download = Join-Path $packages "$name.nupkg"
    if (-not (Test-Path -LiteralPath $download)) {
        Write-Host "Downloading $name..."
        $partial = "$download.partial"
        Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/$id/$($package.version)/$id.$($package.version).nupkg" -OutFile $partial -UseBasicParsing
        Move-Item -LiteralPath $partial -Destination $download -Force
    }
    if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $package.sha256) {
        throw "Package SHA-256 mismatch. Remove it and retry: $download"
    }
    # Only the folder the build uses is extracted.
    $archive = [IO.Compression.ZipFile]::OpenRead($download)
    try {
        $boundary = [IO.Path]::GetFullPath($target) + '\'
        foreach ($entry in $archive.Entries) {
            $path = [Uri]::UnescapeDataString($entry.FullName)
            if (-not $path.StartsWith("$($package.folder)/", [StringComparison]::OrdinalIgnoreCase) -or $path.EndsWith('/')) { continue }
            $file = [IO.Path]::GetFullPath((Join-Path $target $path))
            if (-not $file.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) { throw "Unsafe package path: $path" }
            New-Item -ItemType Directory -Path (Split-Path $file -Parent) -Force | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $file, $true)
        }
    } finally { $archive.Dispose() }
    if (-not (Test-Path -LiteralPath (Join-Path $target $package.folder))) { throw "Package layout is unexpected: $name" }
    Set-Content -LiteralPath (Join-Path $target '.verified') -Value $package.sha256 -Encoding ASCII
}
Write-Host "Build packages ready: $packages"
