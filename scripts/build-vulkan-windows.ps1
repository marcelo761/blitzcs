<#
.SYNOPSIS
Builds blitzvk.dll and stages the Windows x64 Vulkan native bundle (blitzvk.dll, SDL3_ttf.dll, sdl3/win-x64/SDL3.dll).

.DESCRIPTION
Downloads pinned SDL3 and SDL3_ttf VC development packages (with SHA-256 verification) into a cache
outside the repository, invokes src/Blitz3DCS.Graphics.Vulkan/native/build-windows.cmd with the LunarG
Vulkan SDK and MSVC x64 build tools, copies artifacts/native/sdl3/win-x64/SDL3.dll into the bundle,
and writes manifest.json recording versions and SHA-256 hashes.
#>
[CmdletBinding()]
param(
    [string]$OutDir = "artifacts/native/vulkan",
    [string]$NativeDir = "artifacts/native",
    [string]$CacheDir = "",
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))

function Resolve-RepoPath([string]$PathValue) {
    if ([System.IO.Path]::IsPathRooted($PathValue)) {
        return [System.IO.Path]::GetFullPath($PathValue)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $repoRoot $PathValue))
}

function Get-FileSha256Lower([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Ensure-PinnedArchive([string]$Url, [string]$ExpectedSha256, [string]$DestPath) {
    if (Test-Path -LiteralPath $DestPath -PathType Leaf) {
        $existingHash = Get-FileSha256Lower $DestPath
        if ($existingHash -eq $ExpectedSha256) {
            return
        }
        Write-Warning "Cached archive checksum mismatch for $DestPath (got $existingHash); re-downloading."
        Remove-Item -LiteralPath $DestPath -Force
    }

    $parent = Split-Path -Parent $DestPath
    if ($parent -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }

    $tmpPath = "$DestPath.tmp-$([guid]::NewGuid().ToString('N'))"
    try {
        Write-Host "Downloading $Url..."
        $curl = Get-Command curl.exe -ErrorAction SilentlyContinue
        if ($curl) {
            & $curl.Source -fsSL --retry 3 -o $tmpPath $Url
            if ($LASTEXITCODE -ne 0) {
                throw "curl.exe failed ($LASTEXITCODE) downloading $Url"
            }
        }
        else {
            Invoke-WebRequest -Uri $Url -OutFile $tmpPath -UseBasicParsing
        }
        $actualHash = Get-FileSha256Lower $tmpPath
        if ($actualHash -ne $ExpectedSha256) {
            throw "SHA-256 mismatch for $Url`: expected $ExpectedSha256, got $actualHash"
        }
        Move-Item -LiteralPath $tmpPath -Destination $DestPath -Force
    }
    finally {
        if (Test-Path -LiteralPath $tmpPath -PathType Leaf) {
            Remove-Item -LiteralPath $tmpPath -Force -ErrorAction SilentlyContinue
        }
    }
}

$sdlVersion = "3.4.18"
$sdlUrl = "https://github.com/libsdl-org/SDL/releases/download/release-3.4.18/SDL3-devel-3.4.18-VC.zip"
$sdlSha256 = "78d84602ae616cfe26b33a73b7d3b9b6b56e8a6650e53d92c9c6ca938f747acd"

$ttfVersion = "3.2.2"
$ttfUrl = "https://github.com/libsdl-org/SDL_ttf/releases/download/release-3.2.2/SDL3_ttf-devel-3.2.2-VC.zip"
$ttfSha256 = "67805c5babfc49ca0c56882dc9b8cabbcdd1e6f9edde10ddac91ddb38f3afb8c"

$outFull = Resolve-RepoPath $OutDir
$nativeFull = Resolve-RepoPath $NativeDir
if (-not $CacheDir) {
    $CacheDir = Join-Path ([System.IO.Path]::GetTempPath()) "blitzcs-vulkan-devel"
}
$cacheFull = [System.IO.Path]::GetFullPath($CacheDir)

$vkDll = Join-Path $outFull "blitzvk.dll"
$ttfDll = Join-Path $outFull "SDL3_ttf.dll"
$sdlDest = Join-Path $outFull "sdl3\win-x64\SDL3.dll"
$manifestPath = Join-Path $outFull "manifest.json"
$vkNativeSrcDir = Join-Path $repoRoot "src\Blitz3DCS.Graphics.Vulkan\native"

# Check if already up to date.
if (-not $Force -and
    (Test-Path -LiteralPath $vkDll -PathType Leaf) -and
    (Test-Path -LiteralPath $ttfDll -PathType Leaf) -and
    (Test-Path -LiteralPath $sdlDest -PathType Leaf) -and
    (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    $dllTime = (Get-Item -LiteralPath $vkDll).LastWriteTimeUtc
    $newestSrc = Get-ChildItem -LiteralPath $vkNativeSrcDir -File | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if ($null -eq $newestSrc -or $newestSrc.LastWriteTimeUtc -le $dllTime) {
        Write-Host "Windows Vulkan native bundle is up to date at $outFull."
        Write-Output $outFull
        return
    }
}

# Locate Vulkan SDK.
$vulkanSdk = $env:VULKAN_SDK
if (-not $vulkanSdk -or -not (Test-Path -LiteralPath (Join-Path $vulkanSdk "Include\vulkan\vulkan.h") -PathType Leaf)) {
    $candidates = @()
    if (Test-Path -LiteralPath "C:\VulkanSDK" -PathType Container) {
        $candidates = @(Get-ChildItem -LiteralPath "C:\VulkanSDK" -Directory | Sort-Object Name -Descending)
    }
    foreach ($cand in $candidates) {
        if ((Test-Path -LiteralPath (Join-Path $cand.FullName "Include\vulkan\vulkan.h") -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $cand.FullName "Bin\shaderc_shared.dll") -PathType Leaf)) {
            $vulkanSdk = $cand.FullName
            break
        }
    }
}
if (-not $vulkanSdk -or -not (Test-Path -LiteralPath (Join-Path $vulkanSdk "Bin\shaderc_shared.dll") -PathType Leaf)) {
    throw "LunarG Vulkan SDK with headers and shaderc_shared.dll not found. Set VULKAN_SDK or install the Vulkan SDK."
}

# Ensure SDL3 runtime DLL exists (for runtime staging into the bundle).
$sdlRuntime = Join-Path $nativeFull "sdl3\win-x64\SDL3.dll"
if (-not (Test-Path -LiteralPath $sdlRuntime -PathType Leaf)) {
    Write-Host "Installing pinned SDL3 runtime via tools/install_sdl3.py..."
    $py = Get-Command python -ErrorAction SilentlyContinue
    if (-not $py) {
        throw "SDL3.dll missing at $sdlRuntime and python is not available on PATH."
    }
    Push-Location $repoRoot
    try {
        & $py.Source "tools/install_sdl3.py" "--output-dir" (Join-Path $nativeFull "sdl3") | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "tools/install_sdl3.py failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}

# Download and verify VC devel packages.
$sdlZip = Join-Path $cacheFull "SDL3-devel-$sdlVersion-VC.zip"
$ttfZip = Join-Path $cacheFull "SDL3_ttf-devel-$ttfVersion-VC.zip"
Ensure-PinnedArchive $sdlUrl $sdlSha256 $sdlZip
Ensure-PinnedArchive $ttfUrl $ttfSha256 $ttfZip

$extractDir = Join-Path $cacheFull ("extract-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $extractDir -Force | Out-Null
New-Item -ItemType Directory -Path $outFull -Force | Out-Null

$prevVulkanSdk = $env:VULKAN_SDK
try {
    Write-Host "Extracting SDL3 and SDL3_ttf VC devel packages..."
    Expand-Archive -LiteralPath $sdlZip -DestinationPath $extractDir -Force
    Expand-Archive -LiteralPath $ttfZip -DestinationPath $extractDir -Force

    $sdlDevel = Join-Path $extractDir "SDL3-$sdlVersion"
    $ttfDevel = Join-Path $extractDir "SDL3_ttf-$ttfVersion"
    if (-not (Test-Path -LiteralPath (Join-Path $sdlDevel "include\SDL3\SDL_vulkan.h") -PathType Leaf)) {
        throw "Extracted SDL3 devel package missing include/SDL3/SDL_vulkan.h under $sdlDevel"
    }
    if (-not (Test-Path -LiteralPath (Join-Path $ttfDevel "lib\x64\SDL3_ttf.dll") -PathType Leaf)) {
        throw "Extracted SDL3_ttf devel package missing lib/x64/SDL3_ttf.dll under $ttfDevel"
    }

    $env:VULKAN_SDK = $vulkanSdk
    $buildCmd = Join-Path $vkNativeSrcDir "build-windows.cmd"
    Write-Host "Building blitzvk.dll with VULKAN_SDK=$vulkanSdk..."
    & cmd.exe /c "`"$buildCmd`" `"$outFull`" `"$sdlDevel`" `"$ttfDevel`"" | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "build-windows.cmd failed with exit code $LASTEXITCODE."
    }

    $sdlDestDir = Split-Path -Parent $sdlDest
    New-Item -ItemType Directory -Path $sdlDestDir -Force | Out-Null
    Copy-Item -LiteralPath $sdlRuntime -Destination $sdlDest -Force
    $sdlLicense = Join-Path $nativeFull "sdl3\win-x64\LICENSE.txt"
    if (Test-Path -LiteralPath $sdlLicense -PathType Leaf) {
        Copy-Item -LiteralPath $sdlLicense -Destination (Join-Path $sdlDestDir "LICENSE.txt") -Force
    }

    $manifest = [ordered]@{
        builtAt = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
        vulkanSdk = $vulkanSdk
        sdl3DevelVersion = $sdlVersion
        sdl3DevelSource = $sdlUrl
        sdl3DevelSha256 = $sdlSha256
        sdl3TtfVersion = $ttfVersion
        sdl3TtfSource = $ttfUrl
        sdl3TtfSha256 = $ttfSha256
        files = [ordered]@{
            "blitzvk.dll" = (Get-FileSha256Lower $vkDll)
            "SDL3_ttf.dll" = (Get-FileSha256Lower $ttfDll)
            "sdl3/win-x64/SDL3.dll" = (Get-FileSha256Lower $sdlDest)
        }
    }
    [System.IO.File]::WriteAllText($manifestPath, (($manifest | ConvertTo-Json -Depth 6) + "`n"), $utf8NoBom)
    Write-Host "Windows Vulkan native bundle ready at $outFull"
    Write-Output $outFull
}
finally {
    if ($null -eq $prevVulkanSdk) {
        Remove-Item Env:VULKAN_SDK -ErrorAction SilentlyContinue
    }
    else {
        $env:VULKAN_SDK = $prevVulkanSdk
    }
    if (Test-Path -LiteralPath $extractDir) {
        Remove-Item -LiteralPath $extractDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
