# SDL3 Windows runtime files

`Blitz3DCS.Windowing` uses SDL3 for windowing and input. (Audio no longer uses SDL3 or `libsndfile`; it uses FMOD Core under `native/fmod/`.) Install the official Windows SDL3 runtime binaries with:

```sh
python3 tools/install_sdl3.py
```

The script downloads SDL 3.4.18 release archives from the
[official SDL GitHub release](https://github.com/libsdl-org/SDL/releases/tag/release-3.4.18),
checks their pinned SHA-256 values, validates each DLL's PE architecture, and
copies only `SDL3.dll` and `LICENSE.txt` into `artifacts/native/sdl3/`. The
default download cache is outside the repository; `--cache-dir` and
`--output-dir` can override the locations. The generated per-target manifest
records source and installed-file hashes. `artifacts/` is ignored by Git, so
these redistributable binaries are not included in source commits.

The 3.4.18 archive SHA-256 pins are:

| Target | Archive | SHA-256 |
|---|---|---|
| Windows x64 | `SDL3-3.4.18-win32-x64.zip` | `75c2c0fc74e7d1206aaedc22893a35887332f4f85f5c8b74fddc10d177985f2c` |
| Windows x86 | `SDL3-3.4.18-win32-x86.zip` | `99f2ee6e126d828c5e5b3d20201930f3d16a8c6e147d1de90a59f4ae6df138c9` |

To install only one target, pass `--target win-x64` or `--target win-x86`.
Linux distributions should use their package manager to install SDL3 for the
required process architectures.

## Audio runtime (`native/fmod/`)

Audio is no longer decoded by `libsndfile` or played through SDL3. `Blitz3DCS.Audio` implements all 232 FMOD 3.75 exports on top of FMOD Core 2.04 (`fmodcore.dll` on Windows, `libfmod.so` on Linux). The Windows binaries (`win-x64`, `win-x86`, `win-arm64`) are included under `native/fmod/` and can be refreshed from a local FMOD Engine install with `./scripts/stage-fmod.ps1`. See [Blitz3DCS.Audio](../src/Blitz3DCS.Audio/README.md).

`tools/install_libsndfile.py` is retained only for historical reproduction of pre-FMOD checkpoints and is no longer needed by the current runtime.

## Installing without Python

The runtime looks only for `SDL3.dll` (window/input) and `fmodcore.dll` (audio, already included under `native/fmod/`). Nothing reads the `manifest.json` files that `tools/install_sdl3.py` writes, so `SDL3.dll` can be installed by hand. Download each SDL3 archive from the release page above, then check it against the pinned SHA-256 before extracting anything. In PowerShell:

```powershell
(Get-FileHash .\SDL3-3.4.18-win32-x64.zip -Algorithm SHA256).Hash
```

Copy these files, keeping the license text beside each DLL:

| From the archive | To |
|---|---|
| `SDL3.dll` and `LICENSE.txt` from `SDL3-3.4.18-win32-x64.zip` | `artifacts/native/sdl3/win-x64/` |
| `SDL3.dll` and `LICENSE.txt` from `SDL3-3.4.18-win32-x86.zip` | `artifacts/native/sdl3/win-x86/` |

Unlike the script, a manual install does not check each DLL's PE architecture or record hashes, so take each DLL from the archive for its own target.
