<#
.SYNOPSIS
Builds the Windows installer, with checksums and a list of dependencies, into artifacts/release.

.DESCRIPTION
The installer is per-user: it needs no administrator rights and installs to
%LOCALAPPDATA%\aqvm.GameLibrary, apart from the library in %LOCALAPPDATA%\GameLibrary, so uninstalling
never deletes a library. It is unsigned unless -SignParams is given.

.EXAMPLE
.\scripts\Build-Installer.ps1
.\scripts\Build-Installer.ps1 -Version 0.9.0 -SignParams '/fd sha256 /a /tr http://timestamp.digicert.com /td sha256'
#>
param(
    # Defaults to the version in the desktop project.
    [string]$Version,
    # Passed to signtool through vpk, once there is a certificate.
    [string]$SignParams
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

$project = 'src/GameLibrary.Desktop/GameLibrary.Desktop.csproj'
if (-not $Version) { $Version = ([xml](Get-Content $project)).Project.PropertyGroup.Version }

$publish = Join-Path $root 'artifacts/publish'
$release = Join-Path $root 'artifacts/release'
foreach ($folder in $publish, $release) {
    if (Test-Path $folder) { Remove-Item -Recurse -Force $folder }
}

function Invoke-Step([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed." }
}

Invoke-Step 'Restoring tools' { dotnet tool restore }
Invoke-Step 'Publishing' { dotnet publish $project -c Release -r win-x64 --self-contained -p:Version=$Version -o $publish --nologo }

$pack = @(
    'pack',
    '--packId', 'aqvm.GameLibrary',
    '--packTitle', 'Game Library',
    '--packAuthors', 'Game Library contributors',
    '--packVersion', $Version,
    '--packDir', $publish,
    '--mainExe', 'GameLibrary.exe',
    '--runtime', 'win-x64',
    '--icon', 'src/GameLibrary.Desktop/Design/Library.ico',
    '--outputDir', $release
)
if ($SignParams) { $pack += '--signParams', $SignParams }
Invoke-Step 'Packaging' { dotnet vpk @pack }

Invoke-Step 'Listing dependencies' {
    dotnet list $project package --include-transitive | Set-Content -Encoding utf8 (Join-Path $release 'dependencies.txt')
}

Get-ChildItem $release -File |
    ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name } |
    Set-Content -Encoding ascii (Join-Path $release 'SHA256SUMS.txt')

Write-Host "Installer and checksums are in $release"
