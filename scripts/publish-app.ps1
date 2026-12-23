# Internal step invoked by build.ps1 after mandatory verification.
param([switch]$Distribution, [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release', [ValidateSet('app', 'app-candidate', 'app-installer')][string]$DistributionDirectory = 'app')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectRoot = Split-Path $PSScriptRoot -Parent
$releaseRoot = Join-Path $projectRoot $(if ($Distribution) { 'release' } else { 'artifacts' })
$stage = Join-Path $releaseRoot ('.staging-' + [Guid]::NewGuid().ToString('N'))
$previous = Join-Path $releaseRoot ('.previous-' + [Guid]::NewGuid().ToString('N'))
$outputName = if ($Distribution) { $DistributionDirectory } elseif ($Configuration -eq 'Release') { 'Dimzip' } else { 'Dimzip-Debug' }
$destination = Join-Path $releaseRoot $outputName
$stagedApp = Join-Path $stage 'app'

function Assert-GeneratedPath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $boundary = [IO.Path]::GetFullPath($releaseRoot).TrimEnd('\') + '\'
    if (-not $full.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) { throw 'Output path escaped release directory.' }
    for ($item = $full; $item; $item = [IO.Path]::GetDirectoryName($item)) {
        if ((Test-Path -LiteralPath $item) -and ((Get-Item -LiteralPath $item -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Linked output path is not supported: $item" }
    }
}
function Remove-GeneratedDirectory([string]$Path) {
    Assert-GeneratedPath $Path
    if (Test-Path -LiteralPath $Path) {
        foreach ($item in Get-ChildItem -LiteralPath $Path -Recurse -Force) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked content cannot be cleaned automatically.' }
        }
        Remove-Item -LiteralPath $Path -Recurse -Force
    }
}

foreach ($path in @($stage, $previous, $destination)) { Assert-GeneratedPath $path }
New-Item -ItemType Directory -Path $stagedApp -Force | Out-Null
try {
    $publishArguments = @('publish', (Join-Path $projectRoot 'src/Dimzip.Desktop/Dimzip.Desktop.csproj'), '-c', $Configuration, '-o', $stagedApp)
    $publishArguments += @('--no-build', '--no-restore', '-f', 'net481')
    if ($Distribution) { $publishArguments += @('-p:CopyOutputSymbolsToPublishDirectory=false', '-p:AllowedReferenceRelatedFileExtensions=.xml') }
    dotnet @publishArguments
    if ($LASTEXITCODE -ne 0) { throw 'Windows publish failed.' }
    [xml]$project = Get-Content -LiteralPath (Join-Path $projectRoot 'src/Dimzip.Desktop/Dimzip.Desktop.csproj') -Raw
    $version = [string]$project.Project.PropertyGroup.Version
    if ($Distribution) {
        & (Join-Path $projectRoot 'src/Dimzip.Explorer/build.cmd') $stagedApp $stage
        $menu = Join-Path $stagedApp 'DimzipMenu.dll'
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $menu -PathType Leaf)) {
            throw 'Explorer menu build failed.'
        }
        # Explorer can keep the previous version loaded during an upgrade.
        Rename-Item -LiteralPath $menu -NewName "DimzipMenu-$version.dll"
    }
    $files = @(Get-ChildItem -LiteralPath $stagedApp -Recurse -File | Sort-Object FullName | ForEach-Object {
        [ordered]@{ path = $_.FullName.Substring($stagedApp.Length + 1).Replace('\', '/'); length = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
    })
    [ordered]@{ version = $version; runtime = 'net481'; selfContained = $false; singleFile = $false; distribution = [bool]$Distribution; files = $files } |
        ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $stagedApp 'build-manifest.json') -Encoding UTF8
    & (Join-Path $projectRoot 'tools/Test-Package.ps1') -AppDirectory $stagedApp -RequireDistribution:$Distribution
    if (Test-Path -LiteralPath $destination) { Move-Item -LiteralPath $destination -Destination $previous }
    try { Move-Item -LiteralPath $stagedApp -Destination $destination }
    catch {
        if (Test-Path -LiteralPath $previous) { Move-Item -LiteralPath $previous -Destination $destination }
        throw
    }
    try { Remove-GeneratedDirectory $previous } catch { Write-Warning "Previous build retained at $previous" }
    Write-Host "Distribution ready: $(Join-Path $destination 'Dimzip.exe')"
    Write-Host 'Requires .NET Framework 4.8.1 (x64). Keep the entire app directory together.'
} finally {
    try { Remove-GeneratedDirectory $stage } catch { Write-Warning "Build staging retained at $stage" }
}
