<#
.SYNOPSIS
Installs the portable BlitzCS CLI package to a target directory and optionally adds it to the user PATH.

.DESCRIPTION
Copies the contents of -SourceDir (default: the directory containing this script when bundled inside a
portable zip, or the parent directory) into -InstallDir (default: %LOCALAPPDATA%\Programs\BlitzCS),
writes an ownership marker (blitzcs-install.json), and optionally appends -InstallDir to the user PATH
unless -NoPath is supplied.
#>
[CmdletBinding()]
param(
    [string]$SourceDir = "",
    [string]$InstallDir = "",
    [switch]$NoPath,
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Normalize-PathEntry([string]$Value) {
    if (-not $Value) { return "" }
    return $Value.Trim().TrimEnd('\', '/').ToLowerInvariant()
}

function Add-DirectoryToPathString([string]$CurrentPath, [string]$Entry) {
    $normEntry = Normalize-PathEntry $Entry
    $items = @()
    if ($CurrentPath) {
        $items = @($CurrentPath.Split(';') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    foreach ($item in $items) {
        if ((Normalize-PathEntry $item) -eq $normEntry) {
            return ($items -join ';')
        }
    }
    $items += $Entry.TrimEnd('\', '/')
    return ($items -join ';')
}

if (-not $SourceDir) {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot "BlitzCS.CLI.exe") -PathType Leaf) {
        $SourceDir = $PSScriptRoot
    }
    else {
        throw "SourceDir not specified and BlitzCS.CLI.exe was not found next to install.ps1."
    }
}
$sourceFull = [System.IO.Path]::GetFullPath($SourceDir).TrimEnd('\', '/')
if (-not (Test-Path -LiteralPath (Join-Path $sourceFull "BlitzCS.CLI.exe") -PathType Leaf)) {
    throw "Invalid portable package directory '$sourceFull': missing BlitzCS.CLI.exe."
}

if (-not $InstallDir) {
    $InstallDir = Join-Path $env:LOCALAPPDATA "Programs\BlitzCS"
}
$installFull = [System.IO.Path]::GetFullPath($InstallDir).TrimEnd('\', '/')

if ($sourceFull.Equals($installFull, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "SourceDir and InstallDir must be different directories."
}

$markerName = "blitzcs-install.json"
$markerPath = Join-Path $installFull $markerName

if (Test-Path -LiteralPath $installFull) {
    $existingItems = @(Get-ChildItem -LiteralPath $installFull -Force)
    if ($existingItems.Count -gt 0 -and -not (Test-Path -LiteralPath $markerPath -PathType Leaf) -and -not $Force) {
        throw "Refusing to overwrite non-empty directory without $markerName`: $installFull (use -Force to override)."
    }
    if ($Force -or (Test-Path -LiteralPath $markerPath -PathType Leaf)) {
        Get-ChildItem -LiteralPath $installFull -Force | Remove-Item -Recurse -Force
    }
}
else {
    New-Item -ItemType Directory -Path $installFull -Force | Out-Null
}

foreach ($item in Get-ChildItem -LiteralPath $sourceFull -Recurse -File) {
    $rel = $item.FullName.Substring($sourceFull.Length).TrimStart('\', '/')
    $dest = Join-Path $installFull $rel
    $parent = Split-Path -Parent $dest
    if ($parent -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    Copy-Item -LiteralPath $item.FullName -Destination $dest -Force
}

$cliExe = Join-Path $installFull "BlitzCS.CLI.exe"
$version = ""
try {
    $version = (& $cliExe --version | Out-String).Trim()
}
catch {
    $version = "unknown"
}

$marker = [ordered]@{
    product = "BlitzCS"
    version = $version
    installDir = $installFull
    installedAt = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
    addedToUserPath = (-not $NoPath)
}
[System.IO.File]::WriteAllText($markerPath, (($marker | ConvertTo-Json -Depth 4) + "`n"), $utf8NoBom)

if (-not $NoPath) {
    $currentUserPath = [Environment]::GetEnvironmentVariable("Path", "User")
    $updatedUserPath = Add-DirectoryToPathString $currentUserPath $installFull
    if ($updatedUserPath -cne $currentUserPath) {
        [Environment]::SetEnvironmentVariable("Path", $updatedUserPath, "User")
        Write-Host "Added '$installFull' to user PATH. Open a new terminal to use 'blitzcs'."
    }
    else {
        Write-Host "'$installFull' is already in user PATH."
    }
}

Write-Host "Installed BlitzCS $version to $installFull"
Write-Output $installFull
