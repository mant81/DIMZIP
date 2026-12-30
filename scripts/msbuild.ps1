# Runs the MSBuild that ships with Windows (.NET Framework 4.8.1). Never uses the dotnet CLI.
param(
    [string]$Project = 'Dimzip.sln',
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release',
    [string]$Target = 'Build',
    [string[]]$Property = @()
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$projectRoot = Split-Path $PSScriptRoot -Parent
$release = [int](Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full').Release
if ($release -lt 533320) { throw ".NET Framework 4.8.1 is required (Release $release found)." }
$msbuild = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe'
$arguments = @((Join-Path $projectRoot $Project), "/t:$Target", "/p:Configuration=$Configuration", '/nologo', '/verbosity:minimal', '/maxcpucount', '/nodeReuse:false')
if ($Project -like '*.sln') { $arguments += '/p:Platform=x64' }
foreach ($item in $Property) { $arguments += "/p:$item" }
& $msbuild @arguments
if ($LASTEXITCODE -ne 0) { throw "MSBuild failed (exit $LASTEXITCODE)." }
