<#
.SYNOPSIS
Generates a CycloneDX 1.5 JSON SBOM for a BlitzCS release from resolved NuGet assets and pinned native dependencies.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OutPath,
    [string]$Version = "",
    [string]$RepoRoot = "",
    [string]$NativeDir = "artifacts/native",
    [string]$VulkanNative = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

if (-not $RepoRoot) {
    $RepoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
}
else {
    $RepoRoot = [System.IO.Path]::GetFullPath($RepoRoot)
}

if (-not $Version) {
    $propsPath = Join-Path $RepoRoot "Directory.Build.props"
    [xml]$propsXml = Get-Content -LiteralPath $propsPath -Raw
    $Version = $propsXml.SelectSingleNode("//PropertyGroup/VersionPrefix").InnerText.Trim()
}

$nativeDirFull = if ([System.IO.Path]::IsPathRooted($NativeDir)) {
    [System.IO.Path]::GetFullPath($NativeDir)
}
else {
    [System.IO.Path]::GetFullPath((Join-Path $RepoRoot $NativeDir))
}

$outFull = if ([System.IO.Path]::IsPathRooted($OutPath)) {
    [System.IO.Path]::GetFullPath($OutPath)
}
else {
    [System.IO.Path]::GetFullPath((Join-Path $RepoRoot $OutPath))
}

function Get-FileSha256Lower([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

$components = New-Object System.Collections.Generic.List[object]
$seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

# 1. Resolved NuGet packages from obj/project.assets.json files (excluding deprecated BCSBRE).
$assetsCandidates = @(
    "src\BlitzCS.CLI\obj\project.assets.json",
    "tools\GenerateWindowsRuntimeCatalog\obj\project.assets.json"
)
foreach ($rel in $assetsCandidates) {
    $assetsPath = Join-Path $RepoRoot $rel
    if (-not (Test-Path -LiteralPath $assetsPath -PathType Leaf)) {
        continue
    }
    $assets = Get-Content -LiteralPath $assetsPath -Raw | ConvertFrom-Json
    if ($null -eq $assets.libraries) { continue }
    foreach ($prop in $assets.libraries.PSObject.Properties) {
        $lib = $prop.Value
        if ($lib.type -ne "package") { continue }
        $parts = $prop.Name -split '/', 2
        if ($parts.Length -ne 2) { continue }
        $name = $parts[0]
        $ver = $parts[1]
        $purl = "pkg:nuget/$name@$ver"
        if (-not $seen.Add($purl)) { continue }

        $comp = [ordered]@{
            type = "library"
            name = $name
            version = $ver
            purl = $purl
            scope = "required"
            properties = @(
                [ordered]@{ name = "blitzcs:source"; value = $rel.Replace('\', '/') }
            )
        }
        $components.Add($comp)
    }
}

# 2. Pinned SDL3 native libraries from manifest.json.
foreach ($rid in @("win-x64", "win-x86")) {
    $manifestPath = Join-Path $nativeDirFull "sdl3\$rid\manifest.json"
    if (Test-Path -LiteralPath $manifestPath -PathType Leaf) {
        $m = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
        $ver = [string]$m.version
        $purl = "pkg:generic/libsdl-org/SDL@$ver`?rid=$rid"
        if ($seen.Add($purl)) {
            $components.Add([ordered]@{
                type = "library"
                name = "SDL3"
                version = $ver
                purl = $purl
                licenses = @(
                    [ordered]@{ license = [ordered]@{ id = "Zlib" } }
                )
                hashes = @(
                    [ordered]@{ alg = "SHA-256"; content = ([string]$m.runtimeSha256).ToLowerInvariant() }
                )
                externalReferences = @(
                    [ordered]@{ type = "distribution"; url = [string]$m.source }
                )
                properties = @(
                    [ordered]@{ name = "blitzcs:rid"; value = $rid }
                    [ordered]@{ name = "blitzcs:file"; value = [string]$m.runtimeFile }
                )
            })
        }
    }
}

# 3. Bundled FMOD Core native libraries under native/fmod/<rid>/fmodcore.dll.
foreach ($rid in @("win-x64", "win-x86", "win-arm64")) {
    $fmodPath = Join-Path $RepoRoot "native\fmod\$rid\fmodcore.dll"
    if (Test-Path -LiteralPath $fmodPath -PathType Leaf) {
        $sha = Get-FileSha256Lower $fmodPath
        $purl = "pkg:generic/firelight/fmodcore@2.04?rid=$rid"
        if ($seen.Add($purl)) {
            $components.Add([ordered]@{
                type = "library"
                name = "FMOD Core"
                version = "2.04"
                purl = $purl
                licenses = @(
                    [ordered]@{ license = [ordered]@{ name = "FMOD Proprietary License (Firelight Technologies)" } }
                )
                hashes = @(
                    [ordered]@{ alg = "SHA-256"; content = $sha }
                )
                properties = @(
                    [ordered]@{ name = "blitzcs:rid"; value = $rid }
                    [ordered]@{ name = "blitzcs:file"; value = "native/fmod/$rid/fmodcore.dll" }
                )
            })
        }
    }
}

# 4. Optional Windows Vulkan native dependencies (blitzvk.dll + SDL3_ttf.dll).
$vkDir = ""
if ($VulkanNative) {
    $vkDir = if ([System.IO.Path]::IsPathRooted($VulkanNative)) {
        [System.IO.Path]::GetFullPath($VulkanNative)
    }
    else {
        [System.IO.Path]::GetFullPath((Join-Path $RepoRoot $VulkanNative))
    }
}
elseif (Test-Path -LiteralPath (Join-Path $nativeDirFull "vulkan\manifest.json") -PathType Leaf) {
    $vkDir = Join-Path $nativeDirFull "vulkan"
}
if ($vkDir -and (Test-Path -LiteralPath $vkDir -PathType Container)) {
    $vkManifestPath = Join-Path $vkDir "manifest.json"
    $ttfVersion = "3.2.2"
    $ttfSource = "https://github.com/libsdl-org/SDL_ttf/releases/download/release-3.2.2/SDL3_ttf-devel-3.2.2-VC.zip"
    if (Test-Path -LiteralPath $vkManifestPath -PathType Leaf) {
        $vkManifest = Get-Content -LiteralPath $vkManifestPath -Raw | ConvertFrom-Json
        if ($vkManifest.PSObject.Properties.Name -contains "sdl3TtfVersion" -and $vkManifest.sdl3TtfVersion) {
            $ttfVersion = [string]$vkManifest.sdl3TtfVersion
        }
        if ($vkManifest.PSObject.Properties.Name -contains "sdl3TtfSource" -and $vkManifest.sdl3TtfSource) {
            $ttfSource = [string]$vkManifest.sdl3TtfSource
        }
    }
    $ttfPath = Join-Path $vkDir "SDL3_ttf.dll"
    if (Test-Path -LiteralPath $ttfPath -PathType Leaf) {
        $sha = Get-FileSha256Lower $ttfPath
        $purl = "pkg:generic/libsdl-org/SDL_ttf@$ttfVersion`?rid=win-x64"
        if ($seen.Add($purl)) {
            $components.Add([ordered]@{
                type = "library"
                name = "SDL3_ttf"
                version = $ttfVersion
                purl = $purl
                licenses = @(
                    [ordered]@{ license = [ordered]@{ id = "Zlib" } }
                )
                hashes = @(
                    [ordered]@{ alg = "SHA-256"; content = $sha }
                )
                externalReferences = @(
                    [ordered]@{ type = "distribution"; url = $ttfSource }
                )
                properties = @(
                    [ordered]@{ name = "blitzcs:rid"; value = "win-x64" }
                    [ordered]@{ name = "blitzcs:file"; value = "SDL3_ttf.dll" }
                )
            })
        }
    }
    $vkDllPath = Join-Path $vkDir "blitzvk.dll"
    if (Test-Path -LiteralPath $vkDllPath -PathType Leaf) {
        $sha = Get-FileSha256Lower $vkDllPath
        $purl = "pkg:generic/marcelo761/blitzvk@$Version`?rid=win-x64"
        if ($seen.Add($purl)) {
            $components.Add([ordered]@{
                type = "library"
                name = "blitzvk"
                version = $Version
                purl = $purl
                licenses = @(
                    [ordered]@{ license = [ordered]@{ id = "Apache-2.0" } }
                )
                hashes = @(
                    [ordered]@{ alg = "SHA-256"; content = $sha }
                )
                properties = @(
                    [ordered]@{ name = "blitzcs:rid"; value = "win-x64" }
                    [ordered]@{ name = "blitzcs:file"; value = "blitzvk.dll" }
                )
            })
        }
    }
}

# Sort deterministically by purl.
$sortedComponents = @($components | Sort-Object { $_.purl })

$timestamp = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
$bom = [ordered]@{
    bomFormat = "CycloneDX"
    specVersion = "1.5"
    serialNumber = "urn:uuid:$([guid]::NewGuid().ToString())"
    version = 1
    metadata = [ordered]@{
        timestamp = $timestamp
        tools = @(
            [ordered]@{
                vendor = "BlitzCS"
                name = "scripts/generate-sbom.ps1"
                version = $Version
            }
        )
        component = [ordered]@{
            type = "application"
            name = "BlitzCS"
            version = $Version
            licenses = @(
                [ordered]@{ license = [ordered]@{ id = "Apache-2.0" } }
            )
            externalReferences = @(
                [ordered]@{ type = "vcs"; url = "https://github.com/marcelo761/blitzcs" }
            )
        }
    }
    components = $sortedComponents
}

$parent = Split-Path -Parent $outFull
if ($parent -and -not (Test-Path -LiteralPath $parent)) {
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
}
[System.IO.File]::WriteAllText($outFull, (($bom | ConvertTo-Json -Depth 12) + "`n"), $utf8NoBom)
Write-Host "SBOM written: $outFull ($($sortedComponents.Count) components)"
Write-Output $outFull
