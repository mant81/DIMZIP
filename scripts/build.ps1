[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$Distribution,
    [ValidateSet('app', 'app-candidate', 'app-installer')]
    [string]$DistributionDirectory = 'app'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectRoot = Split-Path $PSScriptRoot -Parent
$buildLock = $null

Push-Location $projectRoot
try {
    if ($Distribution -and $Configuration -ne 'Release') { throw 'Distribution packages require Release configuration.' }
    $buildLock = & (Join-Path $PSScriptRoot 'lock-build.ps1')

    Write-Host "Restoring build packages..."
    & (Join-Path $PSScriptRoot 'restore.ps1')

    Write-Host "Building solution ($Configuration)..."
    & (Join-Path $PSScriptRoot 'msbuild.ps1') -Configuration $Configuration

    Write-Host "Running mandatory archive integrity checks..."
    & "tests/Dimzip.Core.Tests/bin/$Configuration/net481/Dimzip.Core.Tests.exe"
    if ($LASTEXITCODE -ne 0) { throw "Archive integrity checks failed (exit $LASTEXITCODE). Publish was blocked." }

    if ($Distribution) {
        Write-Host 'Running real-file WPF checks...'
        & 'tests/Dimzip.Desktop.Smoke/bin/Release/net481/Dimzip.Desktop.Smoke.exe'
        if ($LASTEXITCODE -ne 0) { throw "WPF checks failed (exit $LASTEXITCODE). Publish was blocked." }
        & (Join-Path $PSScriptRoot 'publish-app.ps1') -Distribution -DistributionDirectory $DistributionDirectory
        return
    }

    & (Join-Path $PSScriptRoot 'publish-app.ps1') -Configuration $Configuration
} catch {
    Write-Host "Build failed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
} finally {
    if ($null -ne $buildLock) { $buildLock.Dispose() }
    Pop-Location
}
