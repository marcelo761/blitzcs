#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/artifacts/vulkan"
"$out/bin/BlitzCS.CLI/release/BlitzCS.CLI" build samples/ModernRuntime/vulkan-smoke.bb \
    --externals "$out/catalog/runtime.json" --target linux-x64 -o "$out/smoke"
"$out/smoke/vulkan-smoke"
