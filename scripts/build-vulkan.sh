#!/usr/bin/env bash
# Build BlitzCS and its Linux64 provider independently of the Windows build.
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/artifacts/vulkan"
mkdir -p "$out"
if [[ $(uname -sm) != "Linux x86_64" ]]; then
    echo "This provider build targets Linux x86-64." >&2
    exit 1
fi
if [[ -z ${SDL3_INCLUDE:-} ]]; then
    export SDL3_INCLUDE="$out/SDL-release-3.4.20/include"
    if [[ ! -f "$SDL3_INCLUDE/SDL3/SDL_gpu.h" ]]; then
        curl -fsSL --retry 3 https://codeload.github.com/libsdl-org/SDL/tar.gz/refs/tags/release-3.4.20 -o "$out/sdl.tar.gz"
        echo "5cb56d4223a41283f3c2baf6f1263fba171692409ae405a50417a7c8e7e28deb  $out/sdl.tar.gz" | sha256sum -c -
        tar -xzf "$out/sdl.tar.gz" -C "$out" SDL-release-3.4.20/include
    fi
fi
bash src/Blitz3DCS.Graphics.Vulkan/native/build.sh "$out"
dotnet build src/BlitzCS.CLI -c Release --artifacts-path "$out" --nologo
dotnet build tools/GenerateWindowsRuntimeCatalog -c Release -p:BlitzVulkan=true --artifacts-path "$out" --nologo
"$out/bin/GenerateWindowsRuntimeCatalog/release/GenerateWindowsRuntimeCatalog" "$out/catalog" "$out"
echo "BlitzCS CLI is ready at $out/bin/BlitzCS.CLI/release/BlitzCS.CLI"
