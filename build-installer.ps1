[CmdletBinding()]
param(
    [string]$Compiler,
    [ValidateSet('app', 'app-candidate', 'app-installer')]
    [string]$DistributionDirectory = 'app-installer'
)

$ErrorActionPreference = 'Stop'
# Started from PowerShell 7, Windows PowerShell inherits module paths that hide Get-FileHash.
if ($PSVersionTable.PSEdition -eq 'Desktop') {
    $env:PSModulePath = [Environment]::GetEnvironmentVariable('PSModulePath', 'Machine')
}
Set-StrictMode -Version Latest

function Resolve-InnoCompiler {
    param([string]$RequestedPath)

    if ($RequestedPath) {
        if (-not (Test-Path -LiteralPath $RequestedPath -PathType Leaf)) {
            throw "Inno Setup compiler not found: $RequestedPath"
        }
        return (Get-Item -LiteralPath $RequestedPath).FullName
    }
    if ($env:DIMZIP_ISCC) {
        if (-not (Test-Path -LiteralPath $env:DIMZIP_ISCC -PathType Leaf)) {
            throw "DIMZIP_ISCC points to a missing compiler: $env:DIMZIP_ISCC"
        }
        return (Get-Item -LiteralPath $env:DIMZIP_ISCC).FullName
    }

    $candidates = @((Join-Path $PSScriptRoot 'tools\vendor\InnoSetup\ISCC.exe'))
    foreach ($programDirectory in @(${env:ProgramFiles(x86)}, $env:ProgramFiles)) {
        if ($programDirectory) {
            $candidates += Join-Path $programDirectory 'Inno Setup 6\ISCC.exe'
        }
    }
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return (Get-Item -LiteralPath $candidate).FullName
        }
    }
    throw 'Inno Setup 6 is required. Pass -Compiler <ISCC.exe> or set DIMZIP_ISCC.'
}

Push-Location $PSScriptRoot
$buildLock = $null
try {
    $compilerPath = Resolve-InnoCompiler -RequestedPath $Compiler
    $projectFile = Join-Path $PSScriptRoot 'src\Dimzip.Desktop\Dimzip.Desktop.csproj'
    [xml]$project = Get-Content -LiteralPath $projectFile -Raw
    $versionNodes = @($project.SelectNodes("/*[local-name()='Project']/*[local-name()='PropertyGroup']/*[local-name()='Version']"))
    if ($versionNodes.Count -ne 1) {
        throw 'Dimzip.Desktop.csproj must define exactly one Version value.'
    }
    $appVersion = $versionNodes[0].InnerText.Trim()
    if ($appVersion -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') {
        throw "Installer requires a numeric three- or four-part project Version: $appVersion"
    }
    # Inno Setup's numeric file version components are unsigned 16-bit values.
    foreach ($part in $appVersion.Split('.')) {
        if ([long]$part -gt 65535) { throw "Installer version component exceeds 65535: $appVersion" }
    }

    # Always rebuild with mandatory Core/WPF checks; never package a stale publish.
    & (Join-Path $PSScriptRoot 'build-exe.cmd') -DistributionDirectory $DistributionDirectory
    if ($LASTEXITCODE -ne 0) { throw 'DIMZIP executable build or mandatory verification failed.' }
    $buildLock = & (Join-Path $PSScriptRoot 'scripts\lock-build.ps1')

    $packageDirectory = Join-Path $PSScriptRoot ('release\' + $DistributionDirectory)
    $LASTEXITCODE = 0
    & (Join-Path $PSScriptRoot 'tools\Test-Package.ps1') -AppDirectory $packageDirectory -RequireDistribution
    if ($LASTEXITCODE -ne 0) { throw 'DIMZIP package verification failed.' }

    $setupDirectory = Join-Path $PSScriptRoot 'release\setup'
    New-Item -ItemType Directory -Path $setupDirectory -Force | Out-Null
    $installerName = "dimzip_inst_x64_$appVersion.exe"
    $installerPath = Join-Path $setupDirectory $installerName
    $hashPath = "$installerPath.sha256"
    # Keep the previous installer until the newly compiled output is verified.
    $stagingDirectory = Join-Path $setupDirectory ('.staging-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stagingDirectory | Out-Null
    $stagedInstallerPath = Join-Path $stagingDirectory $installerName
    $stagedHashPath = "$stagedInstallerPath.sha256"

    $compilerArguments = @(
        '/Q',
        "/DAppVersion=$appVersion",
        "/DAppSource=$packageDirectory",
        "/DSetupOutput=$stagingDirectory",
        (Join-Path $PSScriptRoot 'installer\DIMZIP.iss')
    )
    & $compilerPath @compilerArguments
    if ($LASTEXITCODE -ne 0) { throw 'DIMZIP installer compilation failed.' }
    if (-not (Test-Path -LiteralPath $stagedInstallerPath -PathType Leaf)) {
        throw "Compiler did not produce the expected installer: $stagedInstallerPath"
    }
    $productVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($stagedInstallerPath).ProductVersion.Trim()
    if ($productVersion -ne $appVersion) {
        throw "Installer ProductVersion mismatch: expected $appVersion, found $productVersion"
    }

    $sha256 = (Get-FileHash -LiteralPath $stagedInstallerPath -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($stagedHashPath, "$sha256  $installerName`r`n", [Text.Encoding]::ASCII)
    if ((Get-FileHash -LiteralPath $stagedInstallerPath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $sha256) {
        throw 'Installer changed while generating its SHA-256 companion file.'
    }
    Move-Item -LiteralPath $stagedInstallerPath -Destination $installerPath -Force
    Move-Item -LiteralPath $stagedHashPath -Destination $hashPath -Force
    Remove-Item -LiteralPath $stagingDirectory
    Write-Host "Installer: $installerPath"
    Write-Host "SHA-256:   $hashPath"
} finally {
    if ($null -ne $buildLock) { $buildLock.Dispose() }
    Pop-Location
}
