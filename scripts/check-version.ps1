<#
.SYNOPSIS
Verifies that Directory.Build.props, tools/VSCodeExtension/package.json, and an optional release tag share the same product version.
#>
[CmdletBinding()]
param(
    [string]$Tag = "",
    [string]$RepoRoot = "",
    [string]$PropsPath = "",
    [string]$ExtensionPackageJson = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if (-not $RepoRoot) {
    $RepoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
}
if (-not $PropsPath) {
    $PropsPath = Join-Path $RepoRoot "Directory.Build.props"
}
if (-not $ExtensionPackageJson) {
    $ExtensionPackageJson = Join-Path $RepoRoot "tools\VSCodeExtension\package.json"
}

if (-not (Test-Path -LiteralPath $PropsPath -PathType Leaf)) {
    throw "Missing Directory.Build.props: $PropsPath"
}
if (-not (Test-Path -LiteralPath $ExtensionPackageJson -PathType Leaf)) {
    throw "Missing VS Code extension package.json: $ExtensionPackageJson"
}

[xml]$propsXml = Get-Content -LiteralPath $PropsPath -Raw
$versionPrefixNodes = @($propsXml.SelectNodes("//PropertyGroup/VersionPrefix"))
if ($versionPrefixNodes.Count -ne 1) {
    throw "Expected exactly one <VersionPrefix> element in $PropsPath, found $($versionPrefixNodes.Count)."
}
$productVersion = $versionPrefixNodes[0].InnerText.Trim()
if ($productVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "Invalid <VersionPrefix> '$productVersion' in $PropsPath. Expected SemVer major.minor.patch."
}

$versionSuffixNodes = @($propsXml.SelectNodes("//PropertyGroup/VersionSuffix"))
$propsSuffix = if ($versionSuffixNodes.Count -ge 1) { $versionSuffixNodes[0].InnerText.Trim() } else { "" }

$pkg = Get-Content -LiteralPath $ExtensionPackageJson -Raw | ConvertFrom-Json
$extVersion = [string]$pkg.version
if (-not $extVersion) {
    throw "Missing version field in $ExtensionPackageJson."
}

if ($extVersion -cne $productVersion) {
    throw "Version mismatch: Directory.Build.props has '$productVersion', but $ExtensionPackageJson has '$extVersion'."
}

$effectiveVersion = if ($propsSuffix) { "$productVersion-$propsSuffix" } else { $productVersion }

if ($Tag) {
    $normalizedTag = $Tag.Trim()
    if ($normalizedTag.StartsWith("refs/tags/")) {
        $normalizedTag = $normalizedTag.Substring("refs/tags/".Length)
    }
    if (-not $normalizedTag.StartsWith("v")) {
        throw "Release tag '$normalizedTag' must start with 'v'."
    }
    $tagVersion = $normalizedTag.Substring(1)
    if ($tagVersion -notmatch '^(\d+\.\d+\.\d+)(?:-([0-9A-Za-z.-]+))?$') {
        throw "Release tag '$normalizedTag' is not valid SemVer (expected v<major>.<minor>.<patch>[-<prerelease>])."
    }
    $tagPrefix = $Matches[1]
    $tagSuffix = if ($Matches.Count -ge 3 -and $Matches[2]) { $Matches[2] } else { "" }
    if ($tagPrefix -cne $productVersion) {
        throw "Version mismatch: tag '$normalizedTag' has prefix '$tagPrefix', but Directory.Build.props has '$productVersion'."
    }
    $effectiveVersion = if ($tagSuffix) { "$tagPrefix-$tagSuffix" } else { $tagPrefix }
}

Write-Output "Version OK: prefix=$productVersion effective=$effectiveVersion (Directory.Build.props & VS Code extension match)"
