param(
    [string] $VulkanSdk = $env:VULKAN_SDK,
    [string] $SdlDevelopment = "$PSScriptRoot/../../artifacts/native/vkdev"
)

$ErrorActionPreference = 'Stop'
if (-not $VulkanSdk) { throw 'Set VULKAN_SDK to the installed Vulkan SDK directory.' }
if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    throw 'Run this script from an x64 Visual Studio Developer PowerShell.'
}

$root = (Resolve-Path "$PSScriptRoot/../..").Path
$source = Join-Path $root 'src/Blitz3DCS.Graphics.Vulkan/native'
$output = (New-Item -ItemType Directory -Force "$root/artifacts/native/vkbuild").FullName
$sdl = (Resolve-Path $SdlDevelopment).Path
$glslc = Join-Path $VulkanSdk 'Bin/glslc.exe'

$header = foreach ($shader in 'mesh.vert', 'mesh.frag', 'blit.vert', 'blit.frag') {
    $spirv = Join-Path $output "$shader.spv"
    & $glslc "$source/$shader" -o $spirv
    if ($LASTEXITCODE -ne 0) { throw "glslc failed for $shader" }
    $bytes = [IO.File]::ReadAllBytes($spirv) -join ','
    "alignas(4) static const unsigned char $($shader.Replace('.', '_'))[]={$bytes};"
}
Set-Content -LiteralPath "$output/shaders.h" -Value $header -Encoding Ascii

Push-Location -LiteralPath $output
try {
    & cl.exe /nologo /std:c++17 /O2 /EHsc /W3 /utf-8 "/I$sdl/include" "/I$VulkanSdk/Include" "/I$output" /LD "$source/gpu.cpp" /Fe:blitzvk.dll /link "/DEF:$source/blitzvk.def" "$sdl/lib/SDL3.lib" "$sdl/lib/SDL3_ttf.lib"
    if ($LASTEXITCODE -ne 0) { throw 'The native Vulkan build failed.' }
} finally {
    Pop-Location
}
