$projectRoot = Split-Path $PSScriptRoot -Parent
$lockDirectory = Join-Path $projectRoot 'artifacts'
New-Item -ItemType Directory -Path $lockDirectory -Force | Out-Null
try {
    [IO.File]::Open((Join-Path $lockDirectory '.build.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
} catch {
    throw 'Another build or installer packaging process holds the project build lock. Retry after it finishes.'
}
