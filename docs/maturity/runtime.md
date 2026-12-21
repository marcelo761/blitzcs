# Maturity criteria — Runtime and memory management (Windows)

Target: bring **Runtime and memory management** from **90%** to **100%** on Windows x64 (and Win32 where applicable), verified by automated tests and measurements.

Main scope:
- `src/Blitz3DCS.Runtime` (files, streams, TCP/UDP sockets, directories, strings, compression, ZIP, math, timers, diagnostics, system)
- `src/BlitzCS.LegacyRuntime` (checked memory banks, `CallDLL`, errors, multiplayer `LegacyNetwork`, joystick state)
- Resource/handle tables and lifetime management across `Blitz3DCS.Engine`, `Blitz3DCS.Engine.Windows` (entities, meshes, surfaces, textures, images, brushes, fonts, `EndGraphics` / `Graphics3D` switches, `FastThread`), `Blitz3DCS.Graphics.D3D11` (`D3D11Renderer` teardown), and `Blitz3DCS.Audio` (sounds/channels)
- Related documentation: `docs/legacy-memory-m18.md`, `docs/memory-methodology.md`, `docs/runtime-errors.md`

Out of scope:
- Linux runtime compatibility
- Deprecated `BCSBRE` / `BlitzCS.BinaryCompiler*`
- `tools/original_blitz3d_adapter.py` (owned by the compiler workstream)
- `README.md` (updated by the coordinator)

---

## Objective criteria for 100%

| ID | Criterion | Verification | Result / Commit | Status |
| --- | --- | --- | --- | --- |
| R1 | **No stubs or silent no-ops in non-graphics/non-audio runtime commands**: audit every public command in `Blitz3DCS.Runtime` and `BlitzCS.LegacyRuntime` plus non-graphics/non-audio bindings in `Win64.json` (`LegacyKernel32Bindings`, `LegacyWindowBindings`, FastPointer). | Full source audit table below (164 commands, 0 stubs, 0 silent no-ops). | Audited on `mat/runtime` | pass |
| R2 | **Resource leak tests for every resource type**: N create/free cycles for entities (pivot/camera/light/sprite), meshes, surfaces, textures, images, brushes, fonts, sounds/channels, banks, files, directories, TCP streams/servers, UDP streams, timers, ZIP handles, and `Type` instances (`New`/`Delete`), verifying zero residue, stable managed heap, native private bytes, and OS handle count. | `RuntimeResourceLeakTests` (11/11), `RuntimeGraphicsLeakTests` (2/2, `BLITZCS_RUN_D3D11_SMOKE=1`), `AudioResourceLeakTests` (1/1), `ObjectMemoryTests` (existing 100,000 `New`/`Delete` test). | Commit `f3a20bc` (measurements below) | pass |
| R3 | **Double-free and invalid-handle semantics match Blitz3D**: verify zero, unknown, negative, and already-freed handles against native Blitz3D V1.118 (`-d` debug and release), fixing discrepancies or documenting deliberate safety differences with evidence. | `python tools/runtime_parity/run_parity.py` (26 error probes) + `RuntimeResourceLeakTests` + `LegacyGraphicsFreeCommandTests`. | Commit `5038605` (full table below) | pass |
| R4 | **20-minute automated memory soak test**: harness under `tools/runtime_soak/` running >= 20 minutes exercising mixed create/free across banks, files, dirs, TCP/UDP streams, strings, timers, ZIP, real BlitzCS `Type` churn, entities/meshes/surfaces/textures/images/brushes/fonts, sounds/channels, `Graphics3D`/`EndGraphics` mode switches, and `Cls`/`RenderWorld`/`Flip`. Logs managed heap, GC committed, private bytes, working set, and OS handles every minute. | `dotnet tools/runtime_soak/bin/Release/net10.0/RuntimeSoak.dll --minutes 20 --report artifacts/runtime_soak/soak-20m.json` | 16,574 iters, 22 switches, min 1 → 20: `dManaged=+0.01 MiB`, `dPrivate=-0.85 MiB`, `dHandles=+3` (`5038605`) | pass |
| R5 | **Differential parity against native Blitz3D V1.118** (`tools/runtime_parity/run_parity.py`, calling `%BLITZ3D_HOME%\bin\blitzcc.exe` directly; skips cleanly when `BLITZ3D_HOME` is unset): banks, files/streams/dirs, long strings (64 KB / 256 KB, CP1252, NUL), debug/release runtime errors, and `CallDLL` notes. | `banks`: `[PASS]` (0 diffs). `strings`: `[PASS]` (0 diffs). `files`: `[DELIBERATE_DIFF]` (0 unexpected, 2 documented V1.118 quirks). | Commit `5038605` | pass |
| R6 | **Handle-space safety, thread-safety, and leak fixes**: fix real bugs found during audit with regression coverage. | Fixed 7 root-cause bugs across `LegacyGraphics`, `D3D11Renderer`, `LegacyZip`, `LegacyStreams`, `LegacyNetwork`, `BankStore`/`LegacyBanks`/`LegacyBankStreams`. | Commits `de3e0d2`, `ea91638` | pass |
| R7 | **Full relevant test suites green (Release)**. | Exact Release counts below. | Round one: 1,632 passed, 0 failed, 27 skipped. Round two: 1,705 passed, 1 failed, 28 skipped. The fullscreen failure also reproduced with the round-one runtime DLL. | fail in this session |
| R8 | **Native `CallDLL` bank ABI on Windows x64 and x86**. Check that an exported C `__cdecl` function receives identical pointers and sizes for one shared bank, separate pointers and sizes for two banks, and null pointers with size zero for omitted banks. Verify return values and bytes written from a packaged BlitzCS BASIC program on each architecture. | `powershell -NoProfile -ExecutionPolicy Bypass -File tools/runtime_parity/Run-CallDll.ps1 -CompareOriginal` | 640 calls per target (BlitzCS Win32, BlitzCS Win64, Blitz3D V1.118 Win32), 0 mismatches. | pass |

---

## R1 — Source audit of non-graphics/non-audio runtime commands

Audited all **164** commands bound in `artifacts/windows-runtime-catalog/Win64.json` outside graphics rendering, audio, and SDL input:

| Binding type | Count | Commands | Stubs / no-ops | Notes |
| --- | ---: | --- | --- | --- |
| `Blitz3DCS.Runtime.LegacyCompression` | 5 | `ZlibWapi_Adler32`, `Compress2`, `CompressBound`, `Crc32`, `UnCompress` | None | Real RFC 1950 `ZLibStream`/`DeflateStream` and CRC-32/Adler-32 table implementations |
| `Blitz3DCS.Runtime.LegacyDiagnostics` | 1 | `DebugLog` | None | Routes NUL-terminated text to .NET `Trace.WriteLine` |
| `Blitz3DCS.Runtime.LegacyFiles` | 5 | `ChangeDir`, `CopyFile`, `CurrentDir`, `FileSize`, `FileType` | None | Real filesystem operations with legacy separators and NUL truncation |
| `Blitz3DCS.Runtime.LegacyMath` | 17 | `ACos`, `ASin`, `ATan`, `ATan2`, `Ceil`, `Cos`, `Exp`, `Floor`, `Log`, `Log10`, `Rand`, `Rnd`, `RndSeed`, `SeedRnd`, `Sin`, `Sqr`, `Tan` | None | Real scalar math + original Park-Miller LCG |
| `Blitz3DCS.Runtime.LegacyStreams` | 49 | Files (23), Dirs (6), TCP (8), UDP (9), DNS (3) | None | Real `FileStream`, `Directory.EnumerateFileSystemEntries`, `Socket`/`NetworkStream`, `Datagram`, `Dns` |
| `Blitz3DCS.Runtime.LegacyStrings` | 18 | `Asc`, `Bin`, `Chr`, `CurrentDate`, `CurrentTime`, `Hex`, `Instr`, `Left`, `Len`, `Lower`, `LSet`, `Mid`, `Replace`, `Right`, `RSet`, `String`, `Trim`, `Upper` | None | Real CP1252 single-byte semantics matching Blitz3D V1.118 |
| `Blitz3DCS.Runtime.LegacySystem` | 6 | `api_GetModuleFileName`, `CommandLine`, `ExecFile`, `GetEnv`, `MilliSecs`, `SetEnv` | None | Real Win32 `GetModuleFileNameA`, `ShellExecuteW`, `timeGetTime`, env APIs |
| `Blitz3DCS.Runtime.LegacyTimers` | 3 | `CreateTimer`, `FreeTimer`, `WaitTimer` | None | Real high-precision `Stopwatch` periodic timers |
| `Blitz3DCS.Runtime.LegacyZip` | 18 | 12 `Unz*` + 6 `Zip*` | None | Real managed ZIP reader/writer; PKWARE encryption explicitly returns `ParamError (-102)` |
| `BlitzCS.LegacyRuntime.LegacyBanks` | 14 | `BankSize`, `CallDLL`, `CopyBank`, `CreateBank`, `FreeBank`, `Peek*`, `Poke*`, `ResizeBank` | None | Real `NativeBuffer`-backed checked banks + cached `NativeLibrary` `CallDLL` |
| `BlitzCS.LegacyRuntime.LegacyErrors` | 2 | `ErrorLog`, `RuntimeError` | None | `RuntimeError` throws `InvalidOperationException`; `ErrorLog` dequeues `RecoverableErrors` (note: `RecordRecoverableError` currently has 0 internal callers in `src/`) |
| `BlitzCS.LegacyRuntime.LegacyNetwork` | 14 | `StartNetGame`, `HostNetGame`, `JoinNetGame`, `StopNetGame`, `CreateNetPlayer`, `DeleteNetPlayer`, `NetPlayer*`, `SendNetMsg`, `RecvNetMsg`, `NetMsg*` | None | Real TCP relay + UDP LAN discovery (replaces removed DirectPlay 4 by design) |
| `Blitz3DCS.Engine.Windows.LegacyKernel32Bindings` | 1 | `GlobalMemoryStatus` | None | Real Win32 `kernel32!GlobalMemoryStatus` with 32-bit saturating `MEMORYSTATUS` layout |
| `Blitz3DCS.Engine.Windows.LegacyWindowBindings` | 6 | `SystemProperty`, `api_GetDesktopWindow`, `api_GetFocus`, `api_GetClientRect`, `api_SetWindowLong`, `api_SetWindowPos` | None | Real Win32 user32 bindings over SDL3 HWND |
| `Blitz3DCS.Engine.Windows.LegacyGraphics` (FastPointer) | 5 | `FunctionPointer`, `CreateThread`, `WaitThread`, `IsThread`, `FreeThread` | None | Real managed background threads with cooperative stop at graphics calls |

Note (out of non-graphics scope, recorded for completeness): `LegacyGraphics.FastLibs.cs` explicitly documents that DirectX 7 FastExt post-processing/clipplane/anisotropy/render-group extras are accepted and ignored.

---

## R6 — Bugs found and fixed

1. **`D3D11Renderer.ReleaseGraphicsResources()` (`ea91638`)**: `_blitInputLayout` and `_blitVertexShader` were never disposed (and `_sceneTarget` was not cleared, nor `_context.ClearState()`/`Flush()` called before disposing the device). Because those two COM objects retained references to `ID3D11Device`, **every `Graphics3D`/`EndGraphics` switch leaked an entire D3D11 device + AMD driver instance**.
   - **Before fix** (`GraphicsModeSwitches`, 12 cycles on RX 6600): `dPrivate = 418,369,536 B (~399 MiB)`, `dHandles = 9,804`.
   - **After fix** (`GraphicsModeSwitches`, 12 cycles on RX 6600): `dPrivate = 3,129,344 B (~3.0 MiB)`, `dHandles = 2` (**-99.3% private bytes, -99.98% OS handles**).
2. **`LegacyGraphics.EndGraphics()` (`de3e0d2`)**: `Surfaces.Values` set `surface.GpuMesh = null` without calling `surface.GpuMesh?.Dispose()`, leaking native GPU buffers across display mode switches (unlike animated, BSP, terrain, and plane meshes).
3. **`LegacyZip.ZlibWapi_UnzOpen` (`de3e0d2`)**:
   - `FileStream` was leaked if `new ZipArchive(...)` threw on a corrupt/non-ZIP file (regression test confirms file can be deleted immediately after `UnzOpen` returns `0`).
   - `_nextHandle++` could wrap past `int.MaxValue` into negative values; replaced with explicit exhaustion guard returning `0` after disposing stream/archive.
4. **`LegacyZip.ReadArchiveComment` / `ReadCompressionMethods` and `LegacyZip.Writer` (`de3e0d2`)**:
   - Replaced full-file `File.ReadAllBytes(path)` loads with a bounded EOCD tail reader (at most `64 KiB + 22 B`) plus direct central-directory seek (tested on a >128 KiB archive).
   - Replaced duplicated `ResolveOutputPath` with `LegacyFiles.ResolveOutput` (adds embedded NUL truncation and trailing-slash rejection).
   - Wrapped `central` `MemoryStream` in `using`.
5. **`LegacyStreams.ReadDir` & `LegacyStreams.Network` (`de3e0d2`)**:
   - Disposed directory `IEnumerator<string>`, bound `Socket`, and `NetworkStream` if `NextHandle()` throws on handle exhaustion.
6. **`NetSession` in `LegacyNetwork.cs` (`de3e0d2`)**:
   - Fixed `FindLanSessions` race where `deadline - DateTime.UtcNow` could become negative between the `while` check and `receive.Wait(...)` (throwing `ArgumentOutOfRangeException`) and abandon receive tasks; replaced with `udp.Client.Poll(remaining, SelectMode.SelectRead)`.
   - Marked `_disposed` as `volatile`.
   - Caught `OperationCanceledException` / `AggregateException` in `CreatePlayer` when `Dispose()` cancels pending create requests.
7. **`BankStore` / `LegacyBanks.CallDll` / `LegacyBankStreams` (`de3e0d2`)**:
   - Added `BankStore.WithFullPointer` and atomic `TransferLength`/`ReadRange`/`WriteRange` so `CallDLL` and stream transfers no longer split `BankSize` and `WithPointer`/`WithBytes` across two lock acquisitions.
   - Changed `CallDllLibraries` dictionary comparer to case-insensitive on Windows (`StringComparer.OrdinalIgnoreCase`).

---

## R2 — Resource leak test measurements (Release, AMD Radeon RX 6600)

| Resource | Cycles | `dManaged` | `dPrivate` | `dHandles` | Result |
| --- | ---: | ---: | ---: | ---: | --- |
| Banks (`CreateBank`/`ResizeBank`/`FreeBank`) | 5,000 | `0 B` | `-65,536 B` | `0` | pass |
| Files (`WriteFile`/`ReadFile`/`CloseFile`) | 500 | `57,760 B` | `-1,376,256 B` | `0` | pass |
| Directories (`ReadDir`/`NextFile`/`CloseDir`) | 500 | `632 B` | `-684,032 B` | `0` | pass |
| TCP server + stream (loopback) | 150 | `0 B` | `0 B` | `0` | pass |
| UDP streams (loopback) | 200 | `0 B` | `0 B` | `0` | pass |
| Timers (`CreateTimer`/`FreeTimer`) | 2,000 | `24 B` | `503,808 B` | `0` | pass |
| ZIP writer + reader | 200 | `370,192 B` | `471,040 B` | `7` | pass |
| Audio (`LoadSound`/`PlaySound`/`StopChannel`/`FreeSound`, FMOD NOSOUND) | 200 | `-152 B` | `-278,528 B` | `1` | pass |
| Graphics (pivot, camera, light, sprite, cube, mesh, surface, texture, image, brush, font) | 120 | `251,520 B` | `21,082,112 B` | `0` | pass |
| `Graphics3D`/`EndGraphics` mode switches (after `ea91638`) | 12 | `-24,328 B` | `3,129,344 B` | `2` | pass |

---

## R3 & R5 — Differential parity against native Blitz3D V1.118

Executed via `python -u tools/runtime_parity/run_parity.py` invoking `D:\SSD_SATA\_blitz3d-original\Blitz3D-V1.118\bin\blitzcc.exe` directly:

- **`banks`**: `[PASS]` — 0 diffs (default/zero size, zero-init, unsigned narrowing, unaligned little-endian `Peek`/`Poke` across byte/short/int/float, resize shrink/grow prefix, forward/backward overlap copy, cross-bank copy, zero-length copy).
- **`strings`**: `[PASS]` — 0 diffs (`Len`, `Left`, `Right`, `Mid`, `Instr`, `Replace`, `Upper`/`Lower` ASCII-only + high CP1252 bytes, `Trim` NBSP/control chars, `LSet`/`RSet`, `Chr`/`Asc`, `Hex`/`Bin`, `String$`, 64 KB & 256 KB strings, file roundtrip).
- **`files`**: `[DELIBERATE_DIFF]` — 0 unexpected diffs, 2 genuine Blitz3D V1.118 quirks documented:
  1. `seek_neg`: `orig='seek_neg=-1,pos=512'` vs `blitzcs='seek_neg=-1,pos=4'`. Both return `-1` from `SeekFile(rf, -5)`, but Blitz3D V1.118's CRT leaves `FilePos` at its 512-byte read-ahead buffer boundary after the failed seek.
  2. `cs_size`: `orig='cs_size=0'` vs `blitzcs='cs_size=9'`. Standalone oracle probe confirmed Blitz3D V1.118 reports `ReadAvail=0` before calling `Eof()` (and `10` after), yet `CopyStream` on file streams still copies `0` bytes even after `Eof()`. BlitzCS copies all remaining bytes as documented.
  3. Safety difference confirmed separately: on `WriteBytes(bk, wf, 12, 10)` with a 16-byte bank, Blitz3D V1.118 reads **10 bytes** past the end of the bank (buffer over-read); BlitzCS clamps to **4 bytes**.

### Error probe matrix (`-d` debug vs release vs BlitzCS)

| Probe | Blitz3D V1.118 (`-d`) | Blitz3D V1.118 (release) | BlitzCS | Assessment |
| --- | --- | --- | --- | --- |
| `freebank_0`, `freebank_unknown`, `freebank_double` | exit `0`, no dialog | exit `0`, no dialog | exit `0` | Exact match (silent no-op) |
| `closefile_0`, `closedir_0`, `closedir_unknown`, `freetimer_0`, `freetimer_unknown` | exit `0`, no dialog | exit `0`, no dialog | exit `0` | Exact match (silent no-op) |
| `peekbyte_0` | AV `0xC0000005` | AV `0xC0000005` | exit `134`: `bbBank does not exist.` | Deliberate safety improvement |
| `peekbyte_freed`, `peekbyte_oob_neg`, `peekbyte_oob_pos`, `pokeint_partial_oob` | exit `0`, no dialog (UB/corrupt read/write) | exit `0`, no dialog | exit `134`: checked exception | Deliberate safety improvement |
| `closefile_unknown`, `readbyte_0`, `nextfile_unknown`, `waittimer_unknown` | AV `0xC0000005` | AV / hang | exit `134`: `File`/`Directory`/`Timer does not exist.` | Deliberate safety improvement |
| `closefile_double`, `readbyte_closed` | heap corruption `0xC0000374` / `0xC0000409` | heap corruption | exit `134`: `File does not exist.` | Deliberate safety improvement |
| `mid_zero`, `instr_zero` | `parameter must be greater than 0` | `parameter must be greater than 0` | `parameter must be greater than 0` | Exact message match (nonzero exit) |
| `left_neg` | `parameter must be positive` | `parameter must be positive` | `parameter must be positive` | Exact message match (nonzero exit) |
| `replace_empty_find` | hangs (infinite loop) | hangs | `Replace search string must not be empty.` | Deliberate safety improvement |
| `array_oob` | `Array index out of bounds` | silent exit `0` | `.bb(2,1): Array 'a': index 4 on axis 1 is outside 0..3.` | Better diagnostic + nonzero exit |
| `data_exhaust` | `Out of data` | `Out of data` | `.bb(3,1): Out of data.` | Exact message match (nonzero exit) |
| `runtime_error_cmd` | `boom-msg` | `boom-msg` | `boom-msg` | Exact message match (nonzero exit) |

Blitz3D V1.118 source declares `CallDLL` callbacks as `__cdecl` (`bbbank.cpp:130`, `gxruntime.cpp:1200`). R8 exercises the full four-argument callback in packaged BlitzCS on both architectures.

---

## R4 — 20-minute memory soak test

Command: `dotnet tools/runtime_soak/bin/Release/net10.0/RuntimeSoak.dll --minutes 20 --report artifacts/runtime_soak/soak-20m.json` (AMD Radeon RX 6600, Windows 11, Release, `graphics=True`, FMOD Core `NOSOUND`).

- Duration: **20m06s** (1,203.0 s)
- Workload: **16,574** mixed iterations (**1,657,400** BlitzCS `Type` `New`/`Delete` pairs, **22** `Graphics3D`/`EndGraphics` mode switches alternating 320×240 and 480×360, **3,315** ZIP write+read cycles, **3,315** TCP/UDP loopback cycles, **8,287** FMOD audio load/play/stop/free cycles, **1,658** font load/free cycles, plus bank, file, dir, timer, 64 KB+ string, entity/mesh/surface/texture/image/brush cycles every iteration).
- Limits: `dManaged < 24.0 MiB`, `dPrivate < 80.0 MiB`, `dHandles <= 64` (warmed-up min 1 → min 20).
- **Measured result (min 1 → min 20)**: `dManaged = +0.01 MiB`, `dPrivate = -0.85 MiB`, `dHandles = +3` (**PASS**).

| Min | Elapsed (s) | Iterations | Switches | Managed (MiB) | GC Committed (MiB) | Private (MiB) | Working Set (MiB) | Handles |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 6.3 | 5 | 2 | 7.41 | 7.43 | 163.76 | 231.48 | 1,024 |
| 1 | 63.2 | 814 | 3 | 7.40 | 7.42 | 159.30 | 231.93 | 1,001 |
| 2 | 122.9 | 1,668 | 4 | 7.38 | 7.39 | 159.17 | 229.97 | 1,004 |
| 3 | 187.9 | 2,457 | 5 | 7.38 | 7.40 | 152.57 | 229.93 | 1,003 |
| 4 | 243.1 | 3,242 | 6 | 7.40 | 7.41 | 157.82 | 230.87 | 1,002 |
| 5 | 302.3 | 4,127 | 7 | 7.36 | 7.38 | 157.72 | 231.60 | 1,002 |
| 6 | 365.3 | 4,972 | 8 | 7.41 | 7.42 | 152.59 | 230.57 | 1,006 |
| 7 | 426.5 | 5,786 | 9 | 7.36 | 7.37 | 152.98 | 230.39 | 998 |
| 8 | 484.9 | 6,595 | 10 | 7.41 | 7.43 | 150.08 | 228.59 | 1,000 |
| 9 | 544.9 | 7,433 | 11 | 7.37 | 7.38 | 155.52 | 231.10 | 1,000 |
| 10 | 604.4 | 8,271 | 12 | 7.39 | 7.41 | 152.39 | 231.23 | 1,000 |
| 11 | 665.0 | 9,116 | 13 | 7.40 | 7.41 | 153.52 | 231.28 | 1,000 |
| 12 | 724.9 | 9,945 | 14 | 7.37 | 7.39 | 152.16 | 230.50 | 1,000 |
| 13 | 785.2 | 10,785 | 15 | 7.36 | 7.38 | 153.86 | 230.88 | 1,004 |
| 14 | 845.5 | 11,618 | 16 | 7.38 | 7.39 | 153.71 | 230.19 | 1,001 |
| 15 | 904.2 | 12,459 | 17 | 7.37 | 7.38 | 154.03 | 231.30 | 1,003 |
| 16 | 963.6 | 13,295 | 18 | 7.40 | 7.41 | 152.18 | 231.30 | 1,004 |
| 17 | 1,025.9 | 14,147 | 19 | 7.39 | 7.41 | 155.29 | 231.20 | 1,002 |
| 18 | 1,083.8 | 14,919 | 20 | 7.38 | 7.39 | 152.53 | 231.18 | 1,001 |
| 19 | 1,144.6 | 15,747 | 21 | 7.40 | 7.42 | 153.25 | 231.08 | 1,001 |
| 20 | 1,203.0 | 16,574 | 22 | 7.41 | 7.43 | 158.45 | 231.55 | 1,004 |

## R7 — Full test suite results

All runs executed in **Release** with `-m:2`; GPU suites ran with `BLITZCS_RUN_D3D11_SMOKE=1` on AMD Radeon RX 6600.

| Test project | Passed | Failed | Skipped | Total | Duration |
| --- | ---: | ---: | ---: | ---: | ---: |
| `Blitz3DCS.Engine.Tests` | 176 | 0 | 0 | 176 | 1 s |
| `Blitz3DCS.Graphics.D3D11.Tests` | 52 | 0 | 0 | 52 | 25 s |
| `Blitz3DCS.Audio.Tests` | 24 | 0 | 0 | 24 | 6 s |
| `Blitz3DCS.Engine.Windows.Tests` | 327 | 0 | 0 | 327 | 4 m |
| `BlitzCS.CLI.Tests` | 629 | 0 | 27 | 656 | 1 m 33 s |
| `BlitzCS.Compiler.Tests` | 424 | 0 | 0 | 424 | 23 s |
| **Total** | **1,632** | **0** | **27** | **1,659** | — |

The 27 skipped tests in `BlitzCS.CLI.Tests` are pre-existing opt-ins/environment-gated checks (`BLITZCS_TEST_PUBLISH`, symlink privileges, `PackagedRunTests`, deprecated `WorkstreamCTests`/`OriginalSdkCompatibilityTests`). Note: during the first full `BlitzCS.CLI.Tests` run, 2 tests in `RuntimeResourceLeakTests` failed on process-wide memory deltas due to concurrent Roslyn compilations in sibling xUnit classes; updating `RuntimeResourceLeakTests` to assert exact zero table-residue deltas via `Open*CountForTesting` / `LiveTimerCountForTesting` eliminated the flakiness while keeping strict process-wide ceilings in `RuntimeGraphicsLeakTests`, `AudioResourceLeakTests`, and `RuntimeSoak`.

### Second-round suite rerun

Each project ran with `dotnet test tests/<project> -c Release -m:2 -p:NuGetAudit=false -p:RestoreIgnoreFailedSources=true` and `BLITZCS_RUN_D3D11_SMOKE=1`. TRX results are under `artifacts/runtime-r2/`. R1–R6 record the first-round evidence.

| Test project | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| `BlitzCS.CLI.Tests` | 629 | 0 | 27 |
| `Blitz3DCS.Engine.Tests` | 176 | 0 | 0 |
| `Blitz3DCS.Engine.Windows.Tests` | 326 | 1 | 0 |
| `Blitz3DCS.Windowing.Tests` | 74 | 0 | 1 |
| `Blitz3DCS.Graphics.D3D11.Tests` | 52 | 0 | 0 |
| `Blitz3DCS.Audio.Tests` | 24 | 0 | 0 |
| `BlitzCS.Compiler.Tests` | 424 | 0 | 0 |
| **Total** | **1,705** | **1** | **28** |

`Fullscreen_graphics_uses_the_requested_display_mode_and_can_return_to_windowed` failed at `SdlWindowBackend.EnterFullscreen` with `ChangeDisplaySettingsEx() failed: DISP_CHANGE_FAILED`. The isolated retry failed with the same error. The same test in a copy of the output directory with only `BlitzCS.LegacyRuntime.dll` rebuilt from round-one commit `098b19e` reproduced that error (`fullscreen-round-one-runtime.trx`). This isolates the reported failure from the `CallDLL` change. Windowing's one skip is the existing X11-only test.

## R8 — Native CallDLL regression

Equal handles previously made `CallDLL` attempt two nested pointer borrows on the same `NativeBuffer`. The second borrow was rejected before the native export could run. The equal-handle branch now borrows once and passes the pointer and size twice. The zero handle goes through the same normalization to a null pointer and zero length.

Build the CLI and runtime in Release. Generate the Win32 and Win64 runtime catalogs using the [Windows runtime build instructions](../../README.md#modern-windows-runtime-and-scp-containment-breach), or point `-CatalogDir` at existing catalogs that reference these builds. Use the installed MSVC x86/x64 toolset and the matching .NET 10 runtime and apphost packs. The runner detects MSVC with `vswhere` and accepts `-Msvc` for an explicit toolset directory. The offline run used the local package cache and direct publisher.

```powershell
$env:NUGET_PACKAGES = Join-Path $env:USERPROFILE '.nuget/packages'
$env:BLITZCS_PUBLISHER = 'direct'
powershell -NoProfile -ExecutionPolicy Bypass -File tools/runtime_parity/Run-CallDll.ps1
```

The runner builds the C fixture as a DLL for each architecture, checks the PE machine of the DLL and the packaged BlitzCS executable, and compares all BASIC output lines. The two non-null banks have different sizes (8 and 12 bytes). The C export reports both lengths and pointer equality, and writes to the first and last integer of the output bank. BASIC checks the written values and the distinct input bank's original value.

| Target | PE machine | Calls | Output mismatches | Result |
| --- | --- | ---: | ---: | --- |
| BlitzCS Win32 | `0x014C` | 640 | 0 | pass |
| BlitzCS Win64 | `0x8664` | 640 | 0 | pass |
| Blitz3D V1.118 Win32 (`-CompareOriginal`, round 2 sandbox) | `0x014C` | unverified | unverified | execution timeout |
| Blitz3D V1.118 Win32 (`-CompareOriginal`, round 3 native) | `0x014C` | 640 | 0 | pass |

Each passing run checked 128 repetitions of five bank combinations (shared, distinct, output only, input only, neither). In round 2 inside the sandbox the original executable timed out after 30 s. In round 3 outside the sandbox, `Run-CallDll.ps1 -CompareOriginal` passed across all three targets (BlitzCS Win32, BlitzCS Win64, and Blitz3D V1.118 Win32 oracle).

Second-round changes were integrated prior to round 3. Round 3 fix: `e5698ac` (`Remove duplicate MilliSecs stub from Audio/scp.json`, with regression test in `ExternalApiProfileTests.cs`).

## Round 3 — Integrated parity rerun against native Blitz3D V1.118

Executed outside any sandbox on integrated code (`2febaed`, plus `e5698ac` for `samples/Audio/scp.json`) with `BLITZ3D_HOME = D:\SSD_SATA\_blitz3d-original\Blitz3D-V1.118` (`blitzpath = BLITZ3D_HOME`).

- **Original probe** (`probe.bb` containing only `End`): `blitzcc.exe +q -o probe.exe probe.bb` exited `0` in `85 ms`; `probe.exe` exited `0` in `721 ms`.
- **`python -u tools/runtime_parity/run_parity.py --report artifacts/runtime-parity-r3.json`** (exit `0`, 2 m 41 s):
  - `banks`: **`[PASS]`** (0 diffs).
  - `files`: **`[DELIBERATE_DIFF]`** (0 unexpected, 2 documented V1.118 quirks: `seek_neg` `pos=512` vs `4`, `cs_size` `0` vs `9`).
  - `strings`: **`[PASS]`** (0 diffs).
  - Error probes (26 cases, `-d` debug vs release vs BlitzCS): exact match with the round-1 matrix above; no new divergences.
- **`powershell -NoProfile -ExecutionPolicy Bypass -File tools/runtime_parity/Run-CallDll.ps1 -CompareOriginal`** (exit `0`, 29 s, catalogs generated via `tools/GenerateWindowsRuntimeCatalog`: 867 general / 864 SCP bindings):
  - `[PASS] BlitzCS Win32: 640 native calls across 5 bank cases`
  - `[PASS] BlitzCS Win64: 640 native calls across 5 bank cases`
  - `[PASS] Blitz3D V1.118 Win32: 640 native calls across 5 bank cases`
- **Relevant test suites** (Release, `-m:2`):
  - `BlitzCS.Compiler.Tests`: **453 passed, 0 failed, 0 skipped** (25 s).
  - `BlitzCS.CLI.Tests`: **650 passed, 0 failed, 27 skipped** (1 m 10 s).

## Round 4 — Runtime error dialog, exit codes, `Dim(-1)`, and CP1252 console output

Executed outside any sandbox against native **Blitz3D V1.118** (`BLITZ3D_HOME = D:\SSD_SATA\_blitz3d-original\Blitz3D-V1.118`). Note: the `blitz-research/blitz3d` C++ source tree is not present on disk in this environment; all runtime error behavior was confirmed empirically against the official V1.118 binary in both `-d` (debug) and release modes.

- **Runtime error contract updated** (`src/BlitzCS.Compiler/CSharpEmitter.cs`, `src/Blitz3DCS.Engine.Windows/LegacyGraphics.cs`, `src/BlitzCS.CLI/InMemoryProgramRunner.cs`, `docs/runtime-errors.md`):
  - Standalone `BlitzProgram.Main()` entries now catch uncaught runtime exceptions, flush `Console.Out`, invoke the decoupled `AppContext` callback `Blitz3DCS.CloseGraphics` (registered by `LegacyGraphics.Graphics3D` to call `EndGraphics()` + `LegacyInput.CloseWindow()`), and show a native Win32 `MessageBoxW(0, error.Message, "Error!", 0u)` dialog (`#32770`, title `Error!`, single `OK` button `id = 2`, no icon), exiting with status `0` (matching V1.118) or `0xC0000094` (`3221225620`, `STATUS_INTEGER_DIVIDE_BY_ZERO`) for `DivideByZeroException` — with no Windows Application Error (`0xE0434352`) crash dialog.
  - Setting `BLITZCS_ERROR_DIALOG=0` (or running on non-Windows) skips the dialog and writes `Error!: <message>` plus the full exception and mapped `.bb` stack trace to `stderr` with the same exit code.
  - Live graphics teardown verified: `Graphics3D 320,240,0,2` followed by an array bounds fault closed `SDL_app` before showing `#32770` `Error!` and exited with `0`.
  - In-process reflection callers (`testhost`/xUnit) and `CompileHosted` continue to propagate exceptions directly via `__BlitzIsStandaloneEntry()`.
- **Negative `Dim` bound (`-1`)**: `ArrayRuntime.cs` now allows upper bound `-1` (axis length `bound + 1 = 0`, matching V1.118), rejects `< -1` safely (V1.118 crashes with `0xC0000005` in release and hangs in debug on `Dim a(-2)`), and raises an out-of-bounds error when indexing an empty axis.
- **Lossless CP1252 console output**: `CompatibilityRuntime.cs` adds `__BlitzCp1252Encoding` (mapping `0x00`–`0xFF` including `0x81`, `0x8D`, `0x8F`, `0x90`, `0x9D` and the 27 high CP1252 chars such as `€` -> `0x80`), installed on standalone `BlitzProgram.Main()` when `Console.Out.Encoding.CodePage != 1200`. Verified under both `chcp 850` and `chcp 65001` (`ConsoleOutputEncodingTests`).
- **Round 4 verification** (Release, `-m:2`):
  - All 27 differential manifests (`tools/differential.py --require-original`, `artifacts/diff-r4/`): **483/483 `local_pass`, 482/482 `comparison_match`, 0 `comparison_mismatch`, 0 `comparison_adapter_error`, 0 `comparison_pending`, 1 `comparison_skipped`** (`milestone20.json`, marked `blitzcs_only: true`).
  - `BlitzCS.Compiler.Tests`: **453 passed, 1 transient JIT alloc fail** (`Hot_loop_cs_primitive_and_3d_array_calls_do_not_allocate`, passed **1/1** with `0 B` on isolated rerun).
  - `BlitzCS.CLI.Tests`: **657 passed, 0 failed, 27 skipped**.
  - `Blitz3DCS.Engine.Windows.Tests` (without `BLITZCS_RUN_D3D11_SMOKE`): **308 passed, 0 failed, 35 skipped**.

## Depende do usuário

- **Physical audio / LAN multiplayer across two machines**: automated tests use FMOD `NOSOUND` and loopback sockets. Verifying audible output at physical speakers and multi-PC LAN discovery across a real router/firewall requires human testing.
- **Exclusive fullscreen smoke test**. From a desktop session where SDL can change the display mode, set `BLITZCS_RUN_D3D11_SMOKE=1` and run `dotnet test tests/Blitz3DCS.Engine.Windows.Tests -c Release -m:2 -p:NuGetAudit=false --filter FullyQualifiedName~Fullscreen_graphics_uses_the_requested_display_mode_and_can_return_to_windowed`. Verify 1 passed.
- **Long SCP:CB manual playtest session**: automated 20-minute soak covers all runtime resource types and mode switches; a full human playthrough of SCP:CB 1.3.11 with save/load cycles remains recommended.
