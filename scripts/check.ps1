$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    & (Join-Path $PSScriptRoot 'restore.ps1')
    & (Join-Path $PSScriptRoot 'msbuild.ps1')
    & 'tests/Dimzip.Core.Tests/bin/Release/net481/Dimzip.Core.Tests.exe'
    if ($LASTEXITCODE -ne 0) { throw '아카이브 안전성 검사 실패' }
    & 'tests/Dimzip.Desktop.Smoke/bin/Release/net481/Dimzip.Desktop.Smoke.exe'
    if ($LASTEXITCODE -ne 0) { throw 'WPF 화면 검사 실패' }
    node .agents/skills/dimzip-dev/scripts/validate-harness.mjs
    if ($LASTEXITCODE -ne 0) { throw '하네스 검사 실패' }
} finally { Pop-Location }
