param(
    [switch]$NoBuild,
    [switch]$Empty,
    [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$Session = ('ui-' + (Get-Date -Format 'yyyyMMdd-HHmmss')),
    [switch]$Resume
)
$ErrorActionPreference = 'Stop'
$workspacePath = Split-Path $PSScriptRoot -Parent
$sessionPath = Join-Path $workspacePath "artifacts/ui-tests/$Session"
$appPath = Join-Path $workspacePath 'src/GameLibrary.Desktop/bin/Release/net10.0/GameLibrary.exe'
if ((Test-Path -LiteralPath $sessionPath) -and !$Resume) { throw 'Session exists. Use -Resume to reopen it or choose a new session name.' }
if ($Resume -and !(Test-Path -LiteralPath $sessionPath)) { throw 'Cannot resume a session that does not exist.' }
if (!$NoBuild) {
    dotnet build (Join-Path $workspacePath 'GameLibrary.slnx') -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
if (!(Test-Path -LiteralPath $appPath)) { throw 'Build the desktop application first.' }
New-Item -ItemType Directory -Path $sessionPath -Force | Out-Null
if (!$Resume -and !$Empty) { Copy-Item -LiteralPath (Join-Path $workspacePath 'tests/fixtures/ui-library.json') -Destination (Join-Path $sessionPath 'seed.json') }
$oldProfile = $env:GAMELIBRARY_SANDBOX
try {
    # A sandbox uses an in-memory key vault, never fetches online, and imports seed.json once into an empty library.
    $env:GAMELIBRARY_SANDBOX = $sessionPath
    # This is the interactive application under test, intentionally visible.
    $appProcess = Start-Process -FilePath $appPath -WorkingDirectory $workspacePath -WindowStyle Normal -PassThru -RedirectStandardOutput (Join-Path $sessionPath 'stdout.log') -RedirectStandardError (Join-Path $sessionPath 'stderr.log')
} finally { $env:GAMELIBRARY_SANDBOX = $oldProfile }
@{ session = $Session; profile = $sessionPath; processId = $appProcess.Id; executable = $appPath; startedAt = (Get-Date).ToUniversalTime().ToString('o'); seeded = !$Empty } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $sessionPath 'session.json')
Get-Content -LiteralPath (Join-Path $sessionPath 'session.json')
