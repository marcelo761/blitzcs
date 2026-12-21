<#
.SYNOPSIS
Generates winget 1.6.0 manifest YAML files for the portable BlitzCS win-x64 CLI archive.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [Parameter(Mandatory = $true)]
    [string]$ArchivePath,
    [Parameter(Mandatory = $true)]
    [string]$OutDir,
    [string]$PackageIdentifier = "marcelo761.BlitzCS",
    [string]$Publisher = "Marcelo Buratti de Freitas Filho",
    [string]$RepositoryUrl = "https://github.com/marcelo761/blitzcs",
    [string]$Tag = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

$archiveFull = [System.IO.Path]::GetFullPath($ArchivePath)
if (-not (Test-Path -LiteralPath $archiveFull -PathType Leaf)) {
    throw "Archive not found: $archiveFull"
}

if (-not $Tag) {
    $Tag = "v$Version"
}

$archiveName = [System.IO.Path]::GetFileName($archiveFull)
$sha256 = (Get-FileHash -LiteralPath $archiveFull -Algorithm SHA256).Hash.ToUpperInvariant()
$installerUrl = "$RepositoryUrl/releases/download/$Tag/$archiveName"

$outFull = [System.IO.Path]::GetFullPath($OutDir)
New-Item -ItemType Directory -Path $outFull -Force | Out-Null

$versionYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.1.6.0.schema.json

PackageIdentifier: $PackageIdentifier
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: 1.6.0
"@

$installerYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.1.6.0.schema.json

PackageIdentifier: $PackageIdentifier
PackageVersion: $Version
InstallerType: zip
NestedInstallerType: portable
NestedInstallerFiles:
  - RelativeFilePath: BlitzCS.CLI.exe
    PortableCommandAlias: blitzcs
Installers:
  - Architecture: x64
    InstallerUrl: $installerUrl
    InstallerSha256: $sha256
ManifestType: installer
ManifestVersion: 1.6.0
"@

$localeYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.1.6.0.schema.json

PackageIdentifier: $PackageIdentifier
PackageVersion: $Version
PackageLocale: en-US
Publisher: $Publisher
PublisherUrl: $RepositoryUrl
PublisherSupportUrl: $RepositoryUrl/issues
PackageName: BlitzCS
PackageUrl: $RepositoryUrl
License: Apache-2.0
LicenseUrl: $RepositoryUrl/blob/$Tag/LICENSE
ShortDescription: Modern BlitzBasic compiler powered by C# and .NET 10 with bidirectional interop and Blitz3D runtime support.
Moniker: blitzcs
Tags:
  - blitzbasic
  - blitz3d
  - compiler
  - dotnet
  - csharp
ManifestType: defaultLocale
ManifestVersion: 1.6.0
"@

[System.IO.File]::WriteAllText((Join-Path $outFull "$PackageIdentifier.yaml"), $versionYaml.TrimStart() + "`n", $utf8NoBom)
[System.IO.File]::WriteAllText((Join-Path $outFull "$PackageIdentifier.installer.yaml"), $installerYaml.TrimStart() + "`n", $utf8NoBom)
[System.IO.File]::WriteAllText((Join-Path $outFull "$PackageIdentifier.locale.en-US.yaml"), $localeYaml.TrimStart() + "`n", $utf8NoBom)

Write-Host "Winget 1.6.0 manifests written to $outFull (SHA256=$sha256)"
Write-Output $outFull
