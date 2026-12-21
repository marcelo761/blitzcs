<#
.SYNOPSIS
Uninstalls a portable BlitzCS CLI installation created by scripts/install.ps1.
#>
[CmdletBinding()]
param(
    [string]$InstallDir = "",
    [switch]$NoPath,
    [switch]$KeepFiles
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Normalize-PathEntry([string]$Value) {
    if (-not $Value) { return "" }
    return $Value.Trim().TrimEnd('\', '/').ToLowerInvariant()
}

function Remove-DirectoryFromPathString([string]$CurrentPath, [string]$Entry) {
    if (-not $CurrentPath) { return "" }
    $normEntry = Normalize-PathEntry $Entry
    $remaining = @($CurrentPath.Split(';') | Where-Object {
        -not [string]::IsNullOrWhiteSpace($_) -and ((Normalize-PathEntry $_) -ne $normEntry)
    })
    return ($remaining -join ';')
}

if (-not $InstallDir) {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot "blitzcs-install.json") -PathType Leaf) {
        $InstallDir = $PSScriptRoot
    }
    else {
        $InstallDir = Join-Path $env:LOCALAPPDATA "Programs\BlitzCS"
    }
}
$installFull = [System.IO.Path]::GetFullPath($InstallDir).TrimEnd('\', '/')

if (-not (Test-Path -LiteralPath $installFull -PathType Container)) {
    throw "BlitzCS installation directory not found: $installFull"
}

$markerPath = Join-Path $installFull "blitzcs-install.json"
if (-not (Test-Path -LiteralPath $markerPath -PathType Leaf)) {
    throw "Refusing to remove '$installFull': missing ownership marker blitzcs-install.json."
}

$marker = Get-Content -LiteralPath $markerPath -Raw | ConvertFrom-Json
if ([string]$marker.product -ne "BlitzCS") {
    throw "Refusing to remove '$installFull': blitzcs-install.json does not belong to BlitzCS."
}

if (-not $NoPath) {
    $currentUserPath = [Environment]::GetEnvironmentVariable("Path", "User")
    $updatedUserPath = Remove-DirectoryFromPathString $currentUserPath $installFull
    if ($updatedUserPath -cne $currentUserPath) {
        [Environment]::SetEnvironmentVariable("Path", $updatedUserPath, "User")
        Write-Host "Removed '$installFull' from user PATH."
    }
}

if (-not $KeepFiles) {
    $currentLocation = [System.IO.Path]::GetFullPath((Get-Location).ProviderPath).TrimEnd('\', '/')
    if ($currentLocation.StartsWith($installFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        Set-Location ([System.IO.Path]::GetTempPath())
    }
    Remove-Item -LiteralPath $installFull -Recurse -Force
    Write-Host "Removed BlitzCS installation directory: $installFull"
}
else {
    Write-Host "Kept files in $installFull (-KeepFiles specified)."
}
