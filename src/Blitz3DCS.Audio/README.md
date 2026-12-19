# Blitz3DCS.Audio

This standalone `net10.0` assembly implements the FMOD 3.75 API (`fmod.dll` shipped with Blitz3D, all 232 `FSOUND_*` and `FMUSIC_*` exports) on top of FMOD Core 2.04 (`fmodcore.dll` on Windows x86/x64/arm64, `libfmod.so` on Linux), identically on x86 and x64. It has no Compiler or CLI project dependency.

`NativeAudio` and `LegacyGraphics` audio commands (`LoadSound`, `Load3DSound`, `PlaySound`, `EmitSound`, `PlayMusic`, `PlayCDTrack`, `CreateListener`, and channel controls) run on the same `Fmod375` layer. SDL audio, `libsndfile`, the managed PCM mixer, and the managed module player have been removed.

## Bundled native libraries

- **Windows FMOD Core**: `native/fmod/win-x64/fmodcore.dll`, `native/fmod/win-x86/fmodcore.dll`, and `native/fmod/win-arm64/fmodcore.dll` (renamed from `fmod.dll` so they never collide with a game's own FMOD 3.75 `fmod.dll`).
- **Linux FMOD Core**: `native/fmod/linux-x64/libfmod.so` is picked up automatically by the catalog generator when present; otherwise `libfmod.so` is loaded from the system library search path.
- **FMOD 3.75 test oracle**: `tools/Fmod375Oracle/fmod.dll` (x86), used solely by `tools/Fmod375Oracle/oracle.exe` to generate the `.expected` parity references under `tests/Blitz3DCS.Audio.Tests/Fmod375/`.

FMOD binaries are proprietary software by Firelight Technologies and remain under FMOD's own license terms (https://www.fmod.com/licensing), separate from this repository's Apache-2.0 license.

To refresh the Windows `fmodcore.dll` binaries from a local FMOD Engine Core API installation:

```powershell
./scripts/stage-fmod.ps1
```

On Windows, `NativeAudioImportResolver` resolves `"fmodcore"` to `fmodcore.dll`. On Linux, it resolves `"fmodcore"` to `libfmod.so`.

## Parity testing

`tests/Blitz3DCS.Audio.Tests/Fmod375/` contains differential scripts (`system.fmod`, `samples.fmod`, `channels.fmod`, `streams.fmod`, `music.fmod`, `misc.fmod`) with `.expected` outputs recorded from the original `fmod.dll` 3.75. `ParityTests` runs every script against `Blitz3DCS.Audio.Fmod375` and verifies that all 232 exports exist with matching arity.
