#!/usr/bin/env pwsh
#Requires -Version 5.1
<#
.SYNOPSIS
    Publish the Avalonia desktop frontend (Dn42Daemon.Frontend) as self-contained
    builds for win-x64 and/or linux-x64.

.DESCRIPTION
    The frontend is a normal managed application (no Native AOT), so it can be
    cross-published from Windows. Linux output still needs a Linux desktop with
    the usual X11/Wayland and font packages to run.

.PARAMETER Runtime
    win-x64, linux-x64, or all (default all).

.PARAMETER Configuration
    Build configuration, default Release.

.PARAMETER Output
    Base output directory, default artifacts/frontend. Each runtime gets a
    subdirectory.

.PARAMETER NoPackage
    Skip creating zip/tar.gz bundles.
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'linux-x64', 'all')]
    [string]$Runtime = 'all',

    [string]$Configuration = 'Release',

    [string]$Output = '',

    [switch]$NoPackage
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Write-Step([string]$Message) {
    Write-Host "[frontend] $Message"
}

function Fail([string]$Message) {
    throw "[frontend] $Message"
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src/Dn42Daemon.Frontend/Dn42Daemon.Frontend.csproj'
$baseOutput = if ([string]::IsNullOrWhiteSpace($Output)) {
    Join-Path $repoRoot 'artifacts/frontend'
}
else {
    [System.IO.Path]::GetFullPath($Output)
}

if (-not (Test-Path -LiteralPath $project -PathType Leaf)) {
    Fail "project not found: $project"
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($null -eq $dotnet) {
    Fail 'dotnet SDK not found in PATH.'
}

Write-Step "dotnet: $(dotnet --version)"

$runtimes = if ($Runtime -eq 'all') { @('win-x64', 'linux-x64') } else { @($Runtime) }

foreach ($rid in $runtimes) {
    $destination = Join-Path $baseOutput $rid
    Write-Step "publishing $rid ($Configuration) -> $destination"

    if (Test-Path -LiteralPath $destination) {
        Remove-Item -LiteralPath $destination -Recurse -Force
    }
    New-Item -ItemType Directory -Path $destination -Force | Out-Null

    $arguments = @(
        'publish', $project,
        '--configuration', $Configuration,
        '--runtime', $rid,
        '--self-contained', 'true',
        '-p:PublishSingleFile=false',
        '-p:IncludeNativeLibrariesForSelfExtract=false',
        '-p:DebugType=None',
        '-p:DebugSymbols=false',
        '--output', $destination
    )

    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        Fail "dotnet publish for $rid failed with exit code $LASTEXITCODE"
    }

    $executables = @(Get-ChildItem -LiteralPath $destination -File |
        Where-Object { $_.Name -in @('Dn42Daemon.Frontend.exe', 'Dn42Daemon.Frontend') })
    if ($executables.Count -eq 0) {
        Fail "publish did not produce the frontend executable for $rid"
    }

    $executable = $executables[0]
    Write-Step "executable: $($executable.FullName) ($([math]::Round($executable.Length / 1MB, 2)) MiB)"

    if (-not $NoPackage) {
        if ($rid -eq 'win-x64') {
            $bundle = Join-Path $baseOutput "dn42-daemon-frontend-$rid.zip"
            if (Test-Path -LiteralPath $bundle) {
                Remove-Item -LiteralPath $bundle -Force
            }
            Compress-Archive -Path (Join-Path $destination '*') -DestinationPath $bundle
        }
        else {
            $bundle = Join-Path $baseOutput "dn42-daemon-frontend-$rid.tar.gz"
            if (Test-Path -LiteralPath $bundle) {
                Remove-Item -LiteralPath $bundle -Force
            }
            tar -C $destination -czf $bundle .
            if ($LASTEXITCODE -ne 0) {
                Fail "tar failed for $rid (exit code $LASTEXITCODE)"
            }
        }
        Write-Step "package: $bundle"
    }
}

Write-Host ''
Write-Step 'done'

