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
# The CLI bundle must still work when moved away from the source tree.
cli="$out/bin/BlitzCS.CLI/release"
provider="$out/bin/GenerateWindowsRuntimeCatalog/release"
mkdir -p "$cli/runtime"
cp "$provider"/Blitz*.dll "$provider/StbImageSharp.dll" "$out/libblitzvk.so" "$cli/runtime/"
python3 - "$out/catalog" "$cli/runtime" <<'PYTHON'
import json
from pathlib import Path
import sys

source, target = map(Path, sys.argv[1:])

def bundled(path):
    name = Path(path).name
    if not (target / name).is_file():
        raise FileNotFoundError(name)
    return name

for filename in ("Linux64.json", "Linux64.scpcb.json"):
    catalog = json.loads((source / filename).read_text())
    for function in catalog["functions"]:
        function["assembly"] = bundled(function["assembly"])
    catalog["nativeLibraries"] = [bundled(path) for path in catalog["nativeLibraries"]]
    (target / filename).write_text(json.dumps(catalog, indent=2) + "\n")

profile = json.loads(Path("profiles/blitz3d.json").read_text())
general = json.loads((target / "Linux64.json").read_text())
expected = {entry["name"].casefold() for entry in profile["functions"]}
actual = {entry["name"].casefold() for entry in general["functions"]}
missing = sorted(entry["name"] for entry in profile["functions"] if entry["name"].casefold() not in actual)
(source / "missing-commands.txt").write_text("".join(name + "\n" for name in missing))
print(f"Historical command names present: {len(expected & actual)}/{len(expected)} (name comparison only)")
PYTHON
ln -sfn BlitzCS.CLI "$cli/blitzcs"
echo "BlitzCS CLI is ready at $cli/blitzcs"
