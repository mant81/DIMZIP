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
    Get-Command dotnet -ErrorAction Stop | Out-Null
    if ($Distribution -and $Configuration -ne 'Release') { throw 'Distribution packages require Release configuration.' }
    $buildLock = & (Join-Path $PSScriptRoot 'lock-build.ps1')

    Write-Host "Restoring solution..."
    dotnet restore Dimzip.sln
    if ($LASTEXITCODE -ne 0) { throw "Restore failed (exit $LASTEXITCODE)." }

    Write-Host "Building solution ($Configuration)..."
    dotnet build Dimzip.sln --configuration $Configuration --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Build failed (exit $LASTEXITCODE)." }

    Write-Host "Running mandatory archive integrity checks..."
    dotnet run --project tests/Dimzip.Core.Tests --configuration $Configuration --no-build --no-restore
    if ($LASTEXITCODE -ne 0) { throw "Archive integrity checks failed (exit $LASTEXITCODE). Publish was blocked." }

    if ($Distribution) {
        Write-Host 'Running real-file WPF checks...'
        dotnet run --project tests/Dimzip.Desktop.Smoke --configuration Release --no-build --no-restore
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
