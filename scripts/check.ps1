$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    dotnet build Dimzip.sln -c Release
    if ($LASTEXITCODE -ne 0) { throw '빌드 실패' }
    dotnet run --project tests/Dimzip.Core.Tests -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw '아카이브 안전성 검사 실패' }
    dotnet run --project tests/Dimzip.Desktop.Smoke -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'WPF 화면 검사 실패' }
    node .agents/skills/dimzip-dev/scripts/validate-harness.mjs
    if ($LASTEXITCODE -ne 0) { throw '하네스 검사 실패' }
} finally { Pop-Location }
