#!/bin/bash
set -eu
cd "$(dirname "$0")"
out="${1:?Pass an absolute output directory}"
include=${SDL3_INCLUDE:-"$out/SDL-release-3.4.20/include"}
python3 compile.py "$out/shaders.h"
g++ -std=c++17 -O2 -fPIC -Wall -Wextra -I"$include" -I"$out" -shared gpu.cpp -Wl,-z,defs -l:libSDL3.so.0 -l:libSDL3_ttf.so.0 -o "$out/libblitzvk.so"
