#!/usr/bin/env pwsh
#Requires -Version 5.1
<#
.SYNOPSIS
    Build the dn42-daemon Native AOT binary for Windows (analysis / local runs).

.DESCRIPTION
    IMPORTANT: this script can only produce a win-x64 binary. Native AOT cannot
    cross-compile the target OS from Windows, so a Linux binary MUST be built on
    Linux (CI Ubuntu job or scripts/publish-aot.sh). This script is useful to
    catch AOT/trimming analyzer errors on Windows and to run the daemon locally.

    The daemon is intended to run on Linux nodes; a win-x64 build is not a
    supported deployment artifact.

.PARAMETER Runtime
    Only win-x64 is accepted. Any linux-* value is rejected on purpose.

.PARAMETER Configuration
    Build configuration, default Release.

.PARAMETER Output
    Output directory, default artifacts/aot/<runtime>.

.PARAMETER NoPackage
    Skip creating artifacts/dn42-daemon-<runtime>.zip.
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64')]
    [string]$Runtime = 'win-x64',

    [string]$Configuration = 'Release',

    [string]$Output = '',

    [switch]$NoPackage
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Write-Step([string]$Message) {
    Write-Host "[publish] $Message"
}

function Write-Warn([string]$Message) {
    Write-Warning "[publish] $Message"
}

function Fail([string]$Message) {
    throw "[publish] $Message"
}

if ($env:OS -ne 'Windows_NT') {
    Fail "this script targets Windows. On Linux use scripts/publish-aot.sh instead."
}

if ($Runtime -like 'linux-*') {
    Fail "Linux Native AOT cannot be produced on Windows. Build it on Linux (scripts/publish-aot.sh or the CI AOT job)."
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src/Dn42Daemon.Daemon/Dn42Daemon.Daemon.csproj'
$artifactsRoot = Join-Path $repoRoot 'artifacts'
$destination = if ([string]::IsNullOrWhiteSpace($Output)) {
    Join-Path $artifactsRoot "aot/$Runtime"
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
$sdks = dotnet --list-sdks
if (-not ($sdks | Where-Object { $_ -match '^10\.' })) {
    Write-Warn 'no .NET 10 SDK detected; global.json requires 10.0.401 (rollForward latestFeature)'
}

# Native AOT on Windows needs the MSVC toolchain + Windows SDK.
$cl = Get-Command cl.exe -ErrorAction SilentlyContinue
if ($null -eq $cl) {
    Write-Warn 'cl.exe was not found in PATH. Native AOT on Windows requires Visual Studio C++ build tools and a Windows SDK.'
    Write-Warn 'If the publish step fails with a linker error, run it from a "x64 Native Tools Command Prompt for VS" or install the build tools.'
}

Write-Step 'Linux AOT is NOT built by this script; use Linux/CI for deployment artifacts.'
Write-Step "publishing $Runtime ($Configuration) -> $destination"

if (Test-Path -LiteralPath $destination) {
    Remove-Item -LiteralPath $destination -Recurse -Force
}
New-Item -ItemType Directory -Path $destination -Force | Out-Null

$arguments = @(
    'publish', $project,
    '--configuration', $Configuration,
    '--runtime', $Runtime,
    '--self-contained', 'true',
    '-p:PublishAot=true',
    '-p:StripSymbols=true',
    '-p:InvariantGlobalization=true',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '--output', $destination
)

try {
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        Fail "dotnet publish failed with exit code $LASTEXITCODE"
    }
}
catch {
    Write-Warn 'publish failed. If the error mentions clang/link.exe, install the Visual Studio C++ build tools and Windows SDK.'
    throw
}

$binary = Join-Path $destination 'dn42-daemon.exe'
if (-not (Test-Path -LiteralPath $binary -PathType Leaf)) {
    Fail "publish did not produce $binary"
}

Write-Step 'smoke check: dn42-daemon version'
& $binary version
if ($LASTEXITCODE -ne 0) {
    Fail "published binary failed to run 'version'"
}

$hash = (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  dn42-daemon.exe" | Set-Content -LiteralPath (Join-Path $destination 'SHA256SUMS') -Encoding utf8NoBOM
Write-Step "sha256: $hash"
Write-Step "binary size: $([math]::Round((Get-Item -LiteralPath $binary).Length / 1MB, 2)) MiB"

if (-not $NoPackage) {
    $bundle = Join-Path $artifactsRoot "dn42-daemon-$Runtime.zip"
    if (Test-Path -LiteralPath $bundle) {
        Remove-Item -LiteralPath $bundle -Force
    }
    Compress-Archive -Path (Join-Path $destination '*') -DestinationPath $bundle
    Write-Step "package: $bundle"
}

Write-Host ''
Write-Step 'done (win-x64 is for analysis/local use only).'
Write-Step 'For deployment build Linux AOT with scripts/publish-aot.sh on Linux or the CI AOT job.'

