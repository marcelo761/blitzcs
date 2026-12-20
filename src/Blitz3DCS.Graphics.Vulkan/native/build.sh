#!/bin/bash
set -eu
cd "$(dirname "$0")"
out="${1:?Pass an absolute output directory}"
include=${SDL3_INCLUDE:-"$out/SDL-release-3.4.20/include"}
# The Vulkan headers come from the system (vulkan-headers, libvulkan-dev) or from a LunarG SDK.
vulkan=()
if [[ -n ${VULKAN_SDK:-} ]]; then vulkan=(-I"$VULKAN_SDK/include"); fi
python3 compile.py "$out/shaders.h"
g++ -std=c++17 -O2 -fPIC -Wall -Wextra -I"$include" "${vulkan[@]}" -I"$out" -shared gpu.cpp -Wl,-z,defs -l:libSDL3.so.0 -l:libSDL3_ttf.so.0 -o "$out/libblitzvk.so"
