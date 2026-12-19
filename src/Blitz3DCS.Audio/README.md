# Blitz3DCS.Audio

This standalone `net10.0` assembly implements the FMOD 3.75 API (`fmod.dll` shipped with Blitz3D, all 232 `FSOUND_*` and `FMUSIC_*` exports) on top of FMOD Core 2.04 (`fmodcore.dll` on Windows x86/x64, `libfmod.so` on Linux), identically on x86 and x64. It has no Compiler or CLI project dependency.

`NativeAudio` and `LegacyGraphics` audio commands (`LoadSound`, `Load3DSound`, `PlaySound`, `EmitSound`, `PlayMusic`, `PlayCDTrack`, `CreateListener`, and channel controls) run on the same `Fmod375` layer. SDL audio, `libsndfile`, the managed PCM mixer, and the managed module player have been removed.

## Native runtime staging and licensing

FMOD Core is proprietary software and is not committed to this repository. Distributing an application built with `fmodcore.dll` requires an FMOD license (https://www.fmod.com/licensing).

Install the FMOD Engine Core API locally and stage `fmodcore.dll` (renamed so it never collides with a game's own FMOD 3.75 `fmod.dll`) into `artifacts/native/fmod/<rid>/fmodcore.dll`:

```powershell
./scripts/stage-fmod.ps1
```

On Windows, `NativeAudioImportResolver` resolves `"fmodcore"` to `fmodcore.dll`. The original FMOD 3.75 `fmod.dll` is never packaged or committed; it is used only locally by `tools/Fmod375Oracle/oracle.exe` to generate the `.expected` parity references under `tests/Blitz3DCS.Audio.Tests/Fmod375/`.

## Parity testing

`tests/Blitz3DCS.Audio.Tests/Fmod375/` contains differential scripts (`system.fmod`, `samples.fmod`, `channels.fmod`, `streams.fmod`, `music.fmod`, `misc.fmod`) with `.expected` outputs recorded from the original `fmod.dll` 3.75. `ParityTests` runs every script against `Blitz3DCS.Audio.Fmod375` and verifies that all 232 exports exist with matching arity.
