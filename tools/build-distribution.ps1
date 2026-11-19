#requires -Version 5.1
<#
.SYNOPSIS
    Builds the distribution packages for the Inventory Analytics Dashboard.

.DESCRIPTION
    Publishes two Windows x64 packages, adds the shortcut and documentation, checks that no
    credential or generated payload leaked into the output, zips both packages, and writes a release
    manifest plus SHA-256 checksums.

      dist\InventoryDashboard-<version>-win-x64\               framework-dependent (needs .NET 10)
      dist\InventoryDashboard-<version>-win-x64-selfcontained\  includes the .NET runtime
      dist\InventoryDashboard-<version>-win-x64.zip
      dist\InventoryDashboard-<version>-win-x64-selfcontained.zip
      dist\SHA256SUMS.txt
      dist\release-<version>.json

.PARAMETER Version
    Overrides the version stamped into the manifest and the package names. Defaults to the
    <Version> property in InventoryDashboard.csproj.

.PARAMETER SkipSelfContained
    Builds only the framework-dependent package (faster; not suitable for machines without .NET 10).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\build-distribution.ps1
#>
param(
    [string]$Version,
    [switch]$SkipSelfContained
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'InventoryDashboard.csproj'
$dist = Join-Path $root 'dist'
$readme = Join-Path $root 'README.md'

function Write-Step([string]$Message) { Write-Host "== $Message" -ForegroundColor Cyan }
function Write-Ok([string]$Message) { Write-Host "   $Message" -ForegroundColor DarkGray }

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet CLI not found. Install the .NET 10 SDK before packaging.'
}

if (-not $Version) {
    [xml]$projectXml = Get-Content -LiteralPath $project
    $Version = ($projectXml.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if (-not $Version) { throw 'Could not read <Version> from InventoryDashboard.csproj; pass -Version.' }
}

$version = $Version.Trim()
$commit = $null
try { $commit = (git -C $root rev-parse --short HEAD 2>$null) } catch { $commit = $null }
if (-not $commit) { $commit = 'unknown' }

Write-Step "Cleaning $dist"
if (Test-Path $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
New-Item -ItemType Directory -Path $dist | Out-Null

function Test-Package {
    param([string]$PackageDirectory, [string]$Name)

    $exe = Join-Path $PackageDirectory 'InventoryDashboard.exe'
    if (-not (Test-Path $exe)) { throw "$Name is missing InventoryDashboard.exe" }
    if (-not (Test-Path (Join-Path $PackageDirectory 'wwwroot\index.html'))) { throw "$Name is missing wwwroot\index.html" }

    # A packaged credential is the one failure that must never ship.
    Get-ChildItem -LiteralPath $PackageDirectory -Recurse -File -Filter 'appsettings.json' | ForEach-Object {
        throw "$Name contains appsettings.json ($($_.FullName)). The operator configuration must never be packaged."
    }
    Get-ChildItem -LiteralPath $PackageDirectory -Recurse -File -Filter 'data.json' | ForEach-Object {
        throw "$Name contains a generated dashboard payload ($($_.FullName))."
    }
    Get-ChildItem -LiteralPath $PackageDirectory -Recurse -Directory -Filter '*.WebView2' | ForEach-Object {
        throw "$Name contains a WebView2 profile folder ($($_.FullName))."
    }
}

function Publish-Package {
    param(
        [string]$Name,
        [bool]$SelfContained,
        [string[]]$Arguments
    )

    $target = Join-Path $dist $Name
    Write-Step "Publishing $Name"
    $publishArgs = @(
        'publish', $project,
        '--configuration', 'Release',
        '--runtime', 'win-x64',
        '--nologo',
        '--verbosity', 'minimal',
        '-p:DebugType=None',
        '-p:DebugSymbols=false',
        '--output', $target
    ) + $Arguments

    # Keep dotnet's console output out of this function's return value.
    & dotnet @publishArgs 2>&1 | ForEach-Object { Write-Host "   $_" -ForegroundColor DarkGray }
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $Name (exit $LASTEXITCODE)." }

    Copy-Item -LiteralPath $readme -Destination (Join-Path $target 'README.md') -Force
    Get-ChildItem -LiteralPath $target -Filter '*.pdb' -File | Remove-Item -Force
    # Assembly XML docs and IntelliSense files are documentation for developers, not for operators.
    Get-ChildItem -LiteralPath $target -Filter '*.xml' -File | Remove-Item -Force
    Test-Package -PackageDirectory $target -Name $Name

    $exe = Join-Path $target 'InventoryDashboard.exe'
    Write-Ok ("{0:N1} MB, {1} files" -f ((Get-ChildItem $target -Recurse -File | Measure-Object Length -Sum).Sum / 1MB),
        (Get-ChildItem $target -Recurse -File).Count)

    return [pscustomobject]@{
        Name            = $Name
        Directory       = $target
        Executable      = 'InventoryDashboard.exe'
        Version         = (Get-Item $exe).VersionInfo.FileVersion
        Bytes           = (Get-Item $exe).Length
        ExeSha256       = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
        SelfContained   = $SelfContained
    }
}

$packages = @()
$packages += Publish-Package -Name "InventoryDashboard-$version-win-x64" -SelfContained $false `
    -Arguments @('--self-contained', 'false')

if (-not $SkipSelfContained) {
    $packages += Publish-Package -Name "InventoryDashboard-$version-win-x64-selfcontained" -SelfContained $true `
        -Arguments @(
            '--self-contained', 'true',
            '-p:PublishSingleFile=true',
            '-p:IncludeNativeLibrariesForSelfExtract=true'
        )
}

Write-Step 'Packaging archives'
$archives = @()
foreach ($package in $packages) {
    $zipPath = Join-Path $dist ($package.Name + '.zip')
    Compress-Archive -Path (Join-Path $package.Directory '*') -DestinationPath $zipPath -CompressionLevel Optimal
    $archives += [pscustomobject]@{
        name   = [System.IO.Path]::GetFileName($zipPath)
        bytes  = (Get-Item $zipPath).Length
        sha256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    }
    Write-Ok ("{0} ({1:N1} MB)" -f $archives[-1].name, ($archives[-1].bytes / 1MB))
}

Write-Step 'Writing manifest and checksums'
$manifest = [ordered]@{
    application   = 'Inventory Analytics Dashboard'
    version       = $version
    commit        = $commit
    builtUtc      = (Get-Date).ToUniversalTime().ToString('o')
    runtime       = 'win-x64'
    dotnetSdk     = (& dotnet --version)
    packages      = @($packages | ForEach-Object {
        [ordered]@{
            name          = $_.Name
            exeVersion    = $_.Version
            exeBytes      = $_.Bytes
            exeSha256     = $_.ExeSha256
            selfContained = [bool]$_.SelfContained
        }
    })
    archives      = @($archives)
    prerequisites = @('Microsoft Edge WebView2 Runtime (Evergreen)', 'Windows 10 1809 or later, x64')
}
$manifestPath = Join-Path $dist "release-$version.json"
$manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $manifestPath -Encoding UTF8

$checksumPath = Join-Path $dist 'SHA256SUMS.txt'
$archives | ForEach-Object { '{0}  {1}' -f $_.sha256.ToLowerInvariant(), $_.name } |
    Set-Content -LiteralPath $checksumPath -Encoding ASCII

Write-Host ''
Write-Host "Distribution ready: $dist" -ForegroundColor Green
Write-Host "  version      : $version (commit $commit)"
Write-Host "  packages     : $($packages.Count)"
Write-Host "  manifest     : release-$version.json"
Write-Host "  checksums    : SHA256SUMS.txt"
Write-Host '  next         : copy a package folder (or unzip it) to the workstation and run InventoryDashboard.exe'
