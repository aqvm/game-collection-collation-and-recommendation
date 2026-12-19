<#
.SYNOPSIS
Runs every test, with the slow interface tests split across several processes.

.DESCRIPTION
The interface tests share one UI thread and process-wide settings, so inside one process they run one at a time.
Separate processes share nothing, so this starts several, each with some of the test classes.

.EXAMPLE
.\test.ps1
.\test.ps1 -Shards 2 -NoBuild
#>
param(
    [ValidateRange(1, 12)][int]$Shards = 4,
    [string]$Configuration = 'Release',
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$watch = [Diagnostics.Stopwatch]::StartNew()

if (-not $NoBuild) {
    dotnet build GameLibrary.slnx -c $Configuration --nologo -v q
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

dotnet test tests/GameLibrary.Tests -c $Configuration --no-build --nologo
$failed = $LASTEXITCODE -ne 0

# Each class goes to whichever shard has the fewest tests so far.
$classes = Get-ChildItem tests/GameLibrary.Desktop.Tests -Filter '*Tests.cs' | ForEach-Object {
    [pscustomobject]@{
        Name  = $_.BaseName
        Tests = @(Select-String -Path $_.FullName -Pattern '\[(AvaloniaFact|Fact|InlineData)\b').Count
    }
} | Sort-Object Tests -Descending

$plan = @(1..$Shards | ForEach-Object { [pscustomobject]@{ Tests = 0; Classes = [Collections.Generic.List[string]]::new() } })
foreach ($class in $classes) {
    $lightest = $plan | Sort-Object Tests | Select-Object -First 1
    $lightest.Tests += $class.Tests
    $lightest.Classes.Add($class.Name)
}

# The last shard runs whatever the others do not, so a class this script fails to find still runs.
$taken = @($plan | Select-Object -First ($Shards - 1) | ForEach-Object { $_.Classes })
$filters = @($plan | Select-Object -First ($Shards - 1) | ForEach-Object {
        ($_.Classes | ForEach-Object { "FullyQualifiedName~.$_." }) -join '|'
    })
$filters += ($taken | ForEach-Object { "FullyQualifiedName!~.$_." }) -join '&'

$logs = Join-Path ([IO.Path]::GetTempPath()) "game-library-test-logs-$PID"
New-Item -ItemType Directory -Force $logs | Out-Null

Write-Host "Running the interface tests in $Shards processes..."
$running = @(for ($i = 0; $i -lt $Shards; $i++) {
        $arguments = "test tests/GameLibrary.Desktop.Tests -c $Configuration --no-build --nologo"
        if ($filters[$i]) { $arguments += " --filter `"$($filters[$i])`"" }
        $process = Start-Process dotnet -ArgumentList $arguments -NoNewWindow -PassThru `
            -RedirectStandardOutput (Join-Path $logs "shard$i.log") -RedirectStandardError (Join-Path $logs "shard$i.err")
        $null = $process.Handle # Without this, ExitCode is empty once the process has ended.
        $process
    })
$running | Wait-Process

for ($i = 0; $i -lt $Shards; $i++) {
    $log = Get-Content (Join-Path $logs "shard$i.log")
    if ($running[$i].ExitCode -ne 0) {
        $failed = $true
        $log
        Get-Content (Join-Path $logs "shard$i.err")
    }
    else {
        $log | Where-Object { $_ -match '^(Passed|Failed)!' }
    }
}

Remove-Item -Recurse -Force $logs
Write-Host ("{0} in {1:N0} seconds." -f $(if ($failed) { 'Tests FAILED' } else { 'All tests passed' }), $watch.Elapsed.TotalSeconds)
exit [int]$failed
