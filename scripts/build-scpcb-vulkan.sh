#!/usr/bin/env bash
set -euo pipefail
src=$(realpath "${1:?Supply the original SCP-CB game directory}")
dest=$(realpath -m "${2:?Supply a new output directory}")
if [[ -e "$dest" ]]; then
    echo "Output already exists. Pick an unused path to keep saved games intact." >&2
    exit 1
fi
cd "$(dirname "$0")/.."
bash scripts/build-vulkan.sh
out="$PWD/artifacts/vulkan"
"$out/bin/BlitzCS.CLI/release/BlitzCS.CLI" build "$src/Main.bb" \
    --target linux-x64 --externals "$out/catalog/scpcb.json" -o "$dest"
bash scripts/scpcb-assets.sh "$src" "$dest"
cat >"$dest/Jogar.sh" <<'LAUNCH'
#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")"
if [[ -n ${DISPLAY:-} && -z ${SDL_VIDEO_DRIVER:-} ]]; then
    export SDL_VIDEO_DRIVER=x11
fi
exec ./Main "$@"
LAUNCH
chmod +x "$dest/Jogar.sh"
echo "$dest/Jogar.sh"
