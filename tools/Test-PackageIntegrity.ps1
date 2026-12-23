[CmdletBinding()]
param([string]$AppDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'release/app'))
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectRoot = Split-Path $PSScriptRoot -Parent
$source = (Resolve-Path -LiteralPath $AppDirectory).Path
$testRoot = Join-Path $projectRoot ('artifacts/package-test-' + [Guid]::NewGuid().ToString('N'))
$checker = Join-Path $PSScriptRoot 'Test-Package.ps1'
function Assert-Rejected([string]$Name) {
    try { & $checker -AppDirectory $testRoot }
    catch { Write-Host "PASS: $Name"; return }
    throw "Package verification incorrectly accepted: $Name"
}
try {
    Copy-Item -LiteralPath $source -Destination $testRoot -Recurse
    & $checker -AppDirectory $testRoot
    $manifest = Get-Content -LiteralPath (Join-Path $testRoot 'build-manifest.json') -Raw | ConvertFrom-Json
    $file = Join-Path $testRoot 'Dimzip.exe'
    $original = [IO.File]::ReadAllBytes($file)
    $damaged = [byte[]]$original.Clone()
    $damaged[0] = $damaged[0] -bxor 1
    [IO.File]::WriteAllBytes($file, $damaged)
    Assert-Rejected 'Same-size package corruption is rejected'
    [IO.File]::WriteAllBytes($file, $original)
    Move-Item -LiteralPath $file -Destination (Join-Path $testRoot 'Dimzip.missing')
    Assert-Rejected 'Missing executable is rejected'
    Move-Item -LiteralPath (Join-Path $testRoot 'Dimzip.missing') -Destination $file
    $configPath = Join-Path $testRoot 'Dimzip.exe.config'
    Move-Item -LiteralPath $configPath -Destination "$configPath.missing"
    Assert-Rejected 'Missing Framework configuration is rejected'
    Move-Item -LiteralPath "$configPath.missing" -Destination $configPath
    $manifestPath = Join-Path $testRoot 'build-manifest.json'
    $manifest.selfContained = $true
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
    Assert-Rejected 'Bundled runtime mode is rejected'
    Copy-Item -LiteralPath (Join-Path $source 'build-manifest.json') -Destination $manifestPath -Force
    [IO.File]::WriteAllText((Join-Path $testRoot 'unexpected.txt'), 'unexpected')
    Assert-Rejected 'Unlisted package file is rejected'
    Remove-Item -LiteralPath (Join-Path $testRoot 'unexpected.txt')
    & $checker -AppDirectory $testRoot
    & $checker -AppDirectory $source
} finally {
    $boundary = [IO.Path]::GetFullPath((Join-Path $projectRoot 'artifacts')).TrimEnd('\') + '\'
    if (Test-Path -LiteralPath $testRoot) {
        $resolved = (Resolve-Path -LiteralPath $testRoot).Path
        if (-not $resolved.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) { throw 'Test cleanup escaped artifacts directory.' }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
