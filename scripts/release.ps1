<#
.SYNOPSIS
Builds the complete Windows release artifact set in artifacts/release/ (mirrors .github/workflows/release.yml).

.DESCRIPTION
Produces:
  - blitzcs-<version>-win-x64.zip   (self-contained win-x64 CLI + blitzcs.cmd + install/uninstall scripts + notices)
  - blitzcs-<version>-win-x86.zip   (self-contained win-x86 CLI + blitzcs.cmd + install/uninstall scripts + notices)
  - blitzcs-<prefix>-win32-x64.vsix (bundled VS Code extension via tools/VSCodeExtension/package.ps1)
  - BlitzCS.Tool.<version>.nupkg    (.NET global/local tool package)
  - blitzcs-<version>-sbom.cdx.json (CycloneDX 1.5 JSON SBOM)
  - winget/*.yaml                   (winget 1.6.0 manifest templates for the win-x64 portable archive)
  - SHA256SUMS.txt                  (SHA-256 checksums for all top-level release artifacts)

Authenticode signing runs automatically via scripts/sign-artifacts.ps1 when BLITZCS_SIGN_PFX_PATH or
BLITZCS_SIGN_PFX_BASE64 is configured, and skips cleanly with a warning otherwise.
#>
[CmdletBinding()]
param(
    [string]$Tag = "",
    [string]$VersionSuffix = "",
    [string]$OutDir = "artifacts/release",
    [string]$NativeDir = "artifacts/native",
    [string]$VulkanNative = "",
    [switch]$SkipVsix,
    [switch]$SkipTests,
    [switch]$AllowUntrustedRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))

function Resolve-RepoPath([string]$PathValue) {
    if ([System.IO.Path]::IsPathRooted($PathValue)) {
        return [System.IO.Path]::GetFullPath($PathValue)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $repoRoot $PathValue))
}

function Invoke-Checked([string]$FilePath, [string[]]$Arguments, [string]$Label) {
    Push-Location $repoRoot
    try {
        & $FilePath @Arguments | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "$Label failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}

function New-DeterministicZip([string]$SourceDir, [string]$ZipPath) {
    $srcFull = [System.IO.Path]::GetFullPath($SourceDir).TrimEnd('\', '/')
    $files = Get-ChildItem -LiteralPath $srcFull -Recurse -File | Sort-Object {
        $_.FullName.Substring($srcFull.Length).TrimStart('\', '/').Replace('\', '/')
    }
    $tmpZip = "$ZipPath.tmp-$([guid]::NewGuid().ToString('N'))"
    try {
        $archive = [System.IO.Compression.ZipFile]::Open($tmpZip, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $files) {
                $entryName = $file.FullName.Substring($srcFull.Length).TrimStart('\', '/').Replace('\', '/')
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $archive,
                    $file.FullName,
                    $entryName,
                    [System.IO.Compression.CompressionLevel]::Optimal
                )
            }
        }
        finally {
            $archive.Dispose()
        }
        if (Test-Path -LiteralPath $ZipPath -PathType Leaf) {
            [System.IO.File]::Replace($tmpZip, $ZipPath, [NullString]::Value)
        }
        else {
            [System.IO.File]::Move($tmpZip, $ZipPath)
        }
    }
    finally {
        if (Test-Path -LiteralPath $tmpZip -PathType Leaf) {
            Remove-Item -LiteralPath $tmpZip -Force -ErrorAction SilentlyContinue
        }
    }
}

function Copy-Notices([string]$DestDir) {
    foreach ($file in @("LICENSE", "NOTICE", "THIRD_PARTY_NOTICES.md", "CHANGELOG.md")) {
        $src = Join-Path $repoRoot $file
        if (Test-Path -LiteralPath $src -PathType Leaf) {
            Copy-Item -LiteralPath $src -Destination (Join-Path $DestDir $file) -Force
        }
    }
    $licensesSrc = Join-Path $repoRoot "licenses"
    if (Test-Path -LiteralPath $licensesSrc -PathType Container) {
        $licensesDst = Join-Path $DestDir "licenses"
        New-Item -ItemType Directory -Path $licensesDst -Force | Out-Null
        $srcTrim = [System.IO.Path]::GetFullPath($licensesSrc).TrimEnd('\', '/')
        foreach ($item in Get-ChildItem -LiteralPath $srcTrim -Recurse -File) {
            $rel = $item.FullName.Substring($srcTrim.Length).TrimStart('\', '/')
            $target = Join-Path $licensesDst $rel
            $parent = Split-Path -Parent $target
            if ($parent -and -not (Test-Path -LiteralPath $parent)) {
                New-Item -ItemType Directory -Path $parent -Force | Out-Null
            }
            Copy-Item -LiteralPath $item.FullName -Destination $target -Force
        }
    }
}

# 1. Validate product version consistency (and tag if supplied).
$checkVersionParams = @{ RepoRoot = $repoRoot }
if ($Tag) {
    $checkVersionParams["Tag"] = $Tag
}
$checkVersionOutput = (& (Join-Path $PSScriptRoot "check-version.ps1") @checkVersionParams | Out-String).Trim()
Write-Host $checkVersionOutput
if ($checkVersionOutput -notmatch 'prefix=([0-9]+\.[0-9]+\.[0-9]+)\s+effective=([0-9A-Za-z.-]+)') {
    throw "Unable to parse version from check-version.ps1 output: $checkVersionOutput"
}
$versionPrefix = $Matches[1]
$effectiveVersion = $Matches[2]
if ($VersionSuffix) {
    $effectiveVersion = "$versionPrefix-$VersionSuffix"
}
elseif ($effectiveVersion -ne $versionPrefix -and $effectiveVersion.StartsWith("$versionPrefix-")) {
    $VersionSuffix = $effectiveVersion.Substring($versionPrefix.Length + 1)
}
$effectiveTag = if ($Tag) {
    $t = $Tag.Trim()
    if ($t.StartsWith("refs/tags/")) { $t.Substring("refs/tags/".Length) } else { $t }
}
else {
    "v$effectiveVersion"
}

Write-Host "Building BlitzCS release $effectiveVersion (tag=$effectiveTag)..."

$outFull = Resolve-RepoPath $OutDir
$nativeFull = Resolve-RepoPath $NativeDir
New-Item -ItemType Directory -Path $outFull -Force | Out-Null

# 2. Optional managed validation gates.
if (-not $SkipTests) {
    Write-Host "Running managed validation tests..."
    Invoke-Checked "dotnet" @("test", "tests/BlitzCS.Compiler.Tests", "-c", "Release", "-m:2", "--nologo") "BlitzCS.Compiler.Tests"
    Invoke-Checked "dotnet" @("test", "tests/BlitzCS.CLI.Tests", "-c", "Release", "-m:2", "--nologo") "BlitzCS.CLI.Tests"
    if (Get-Command node -ErrorAction SilentlyContinue) {
        Invoke-Checked "node" @("--test", "tools/VSCodeExtension/test/commandArgs.test.js") "VS Code extension tests"
    }
}

$workId = [guid]::NewGuid().ToString("N")
$stageRoot = Join-Path $outFull "_release_stage_$workId"
New-Item -ItemType Directory -Path $stageRoot -Force | Out-Null

try {
    # 3. Publish win-x64 and win-x86 self-contained CLI archives.
    $signScript = Join-Path $PSScriptRoot "sign-artifacts.ps1"
    $installScript = Join-Path $PSScriptRoot "install.ps1"
    $uninstallScript = Join-Path $PSScriptRoot "uninstall.ps1"

    foreach ($rid in @("win-x64", "win-x86")) {
        $cliStage = Join-Path $stageRoot $rid
        New-Item -ItemType Directory -Path $cliStage -Force | Out-Null

        Write-Host "Publishing BlitzCS.CLI ($rid, self-contained)..."
        $publishArgs = @(
            "publish", "src/BlitzCS.CLI",
            "-c", "Release",
            "-r", $rid,
            "--self-contained",
            "-m:1", "-nodeReuse:false",
            "-o", $cliStage
        )
        if ($VersionSuffix) {
            $publishArgs += "-p:VersionSuffix=$VersionSuffix"
        }
        Invoke-Checked "dotnet" $publishArgs "dotnet publish BlitzCS.CLI ($rid)"

        [System.IO.File]::WriteAllText((Join-Path $cliStage "blitzcs.cmd"), "@echo off`r`n`"%~dp0BlitzCS.CLI.exe`" %*`r`n", $utf8NoBom)
        Copy-Item -LiteralPath $installScript -Destination (Join-Path $cliStage "install.ps1") -Force
        Copy-Item -LiteralPath $uninstallScript -Destination (Join-Path $cliStage "uninstall.ps1") -Force
        Copy-Notices $cliStage

        $toSign = @(Get-ChildItem -LiteralPath $cliStage -Recurse -File | Where-Object {
            ($_.Name -eq "BlitzCS.CLI.exe" -or $_.Name -like "BlitzCS*.dll" -or $_.Name -like "Blitz3DCS*.dll") -and
            ($_.FullName -notmatch '\\toolchain\\')
        } | Select-Object -ExpandProperty FullName)
        if ($toSign.Count -gt 0) {
            $signParams = @{ Paths = $toSign }
            if ($AllowUntrustedRoot) {
                $signParams["AllowUntrustedRoot"] = $true
            }
            & $signScript @signParams | Out-Host
        }

        $zipPath = Join-Path $outFull "blitzcs-$effectiveVersion-$rid.zip"
        Write-Host "Creating archive $zipPath..."
        New-DeterministicZip $cliStage $zipPath
    }

    # 4. Pack BlitzCS.Tool NuGet package.
    Write-Host "Packing BlitzCS.Tool ($effectiveVersion)..."
    $packArgs = @(
        "pack", "src/BlitzCS.CLI",
        "-c", "Release",
        "-m:2", "-nodeReuse:false",
        "--nologo",
        "-o", $outFull
    )
    if ($VersionSuffix) {
        $packArgs += "-p:VersionSuffix=$VersionSuffix"
    }
    Invoke-Checked "dotnet" $packArgs "dotnet pack BlitzCS.CLI"

    # 5. Build bundled VS Code extension (.vsix).
    if (-not $SkipVsix) {
        Write-Host "Packaging VS Code extension (.vsix)..."
        $vsixParams = @{
            OutDir = $outFull
            NativeDir = $nativeFull
            Sign = $true
        }
        if ($VulkanNative) {
            $vsixParams["VulkanNative"] = $VulkanNative
        }
        if ($VersionSuffix) {
            $vsixParams["VersionSuffix"] = $VersionSuffix
        }
        if ($AllowUntrustedRoot) {
            $vsixParams["AllowUntrustedRoot"] = $true
        }
        & (Join-Path $repoRoot "tools\VSCodeExtension\package.ps1") @vsixParams | Out-Host
    }

    # 6. Generate CycloneDX 1.5 SBOM.
    $sbomPath = Join-Path $outFull "blitzcs-$effectiveVersion-sbom.cdx.json"
    Write-Host "Generating CycloneDX 1.5 SBOM..."
    & (Join-Path $PSScriptRoot "generate-sbom.ps1") -OutPath $sbomPath -Version $effectiveVersion -RepoRoot $repoRoot -NativeDir $nativeFull | Out-Host

    # 7. Generate winget 1.6.0 manifest templates from the win-x64 portable zip.
    $win64Zip = Join-Path $outFull "blitzcs-$effectiveVersion-win-x64.zip"
    $wingetOut = Join-Path $outFull "winget"
    Write-Host "Generating winget manifests..."
    & (Join-Path $PSScriptRoot "generate-winget-manifest.ps1") -Version $effectiveVersion -ArchivePath $win64Zip -OutDir $wingetOut -Tag $effectiveTag | Out-Host

    # 8. Generate SHA256SUMS.txt for all top-level release artifacts.
    $artifactFiles = @(Get-ChildItem -LiteralPath $outFull -File | Where-Object {
        $_.Name -ne "SHA256SUMS.txt"
    } | Sort-Object Name)
    $checksumLines = New-Object System.Collections.Generic.List[string]
    foreach ($file in $artifactFiles) {
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $checksumLines.Add("$hash  $($file.Name)")
    }
    $checksumPath = Join-Path $outFull "SHA256SUMS.txt"
    [System.IO.File]::WriteAllText($checksumPath, (($checksumLines -join "`n") + "`n"), $utf8NoBom)

    Write-Host "Release artifacts ready in $outFull`:"
    foreach ($file in $artifactFiles) {
        $mb = [Math]::Round($file.Length / 1MB, 2)
        Write-Host "  $($file.Name) ($mb MB)"
    }
    Write-Host "  SHA256SUMS.txt"
    Write-Host "  winget/"
}
finally {
    if (Test-Path -LiteralPath $stageRoot) {
        Remove-Item -LiteralPath $stageRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
