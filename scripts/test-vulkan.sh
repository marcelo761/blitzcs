#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
out="$PWD/artifacts/vulkan"
"$out/bin/BlitzCS.CLI/release/blitzcs" build samples/ModernRuntime/vulkan-smoke.bb \
    --target linux-x64 -o "$out/smoke"
scratch=$(mktemp -d)
trap 'rm -rf -- "$scratch"' EXIT
cd "$scratch"
"$out/smoke/vulkan-smoke"
