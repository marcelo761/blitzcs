

<p align="center">
  <img src="blitzcs-wordmark.png" alt="Modern BlitzBasic compiler powered by C# and .NET" width="700">
</p>





# BlitzCS - Same Code. More Performance. More Integrations.

BlitzCS is an experimental, general-purpose BlitzBasic language compiler and interoperability infrastructure for .NET 10. It compiles BASIC and embedded C# into one assembly through Roslyn, with typed calls and shared state in both directions.

AI coding agents are used to support implementation, research, testing, and code review. Architectural decisions, project direction, and technical priorities are established by the project creator.

Created and led by **Marcelo Buratti de Freitas Filho**, BlitzCS explores how legacy BASIC programs can move to a managed runtime while integrating modern C# and native libraries. Compatibility research uses the original Blitz3D compiler and real legacy projects, including SCP: Containment Breach. These are reference targets, not a restriction on what BlitzCS can be used to build.

BlitzCS is an independent project. It is not an official Blitz Research, Microsoft, FMOD, or SCP project.

`blitzcs build` turns a game into one self-contained Windows x64 executable, with the .NET runtime, the BlitzCS runtime and its native libraries inside the EXE:

```bash
blitzcs build Main.bb --gui
```

The result is `dist/Main/Main.exe`, also when compiling on Linux. Put the game's assets and configuration beside it. On first launch the EXE extracts its native libraries (about 5 MB) to `%TEMP%\.net` and reuses them afterwards. Add `--folder` for a folder package with the dependencies in `dist/Main/runtime/`. See [Windows application builds](docs/windows-build.md) for tool installation, assets, explicit Linux builds and validation, and [the modern Windows runtime](docs/windows-runtime-modernization.md) for the Direct3D 11 and SDL3 runtime that these packages use. The earlier binary-recompilation path (BCSBRE, [native-library status](docs/windows-native-status.md)) is deprecated and kept only for reference.

## Linux x64 with Vulkan

Use `bash scripts/build-vulkan.sh` to build the Linux64 catalogs and the SDL3 Vulkan provider. Run `bash scripts/test-vulkan.sh` to compile and run a BASIC pixel test. The CLI in `artifacts/vulkan/bin/BlitzCS.CLI/release/` includes a relocatable runtime catalog for `--target linux-x64`. The [Linux Vulkan guide](docs/linux-vulkan.md) covers dependencies, compiling a game, packaging SCP:CB from your own copy, and tested limits.

## Godot .NET integration

[BlitzCS.Godot](https://github.com/marcelo761/BlitzCS.Godot) runs BlitzBasic / Blitz3D programs inside Godot 4.7 .NET scenes using this compiler and runtime. It is an experimental add-on with its own tests. It has been tested on Linux x64 with an unmodified SCP: Containment Breach (`Main.bb` + 23 includes). The compiler's hosted mode (`BasicCompiler.CompileHosted`) supports it: `End` unwinds the program instead of exiting the process, and BASIC loops observe cancellation.

## Quick start

For the verified full-solution build, use **Linux**, the **.NET 10 SDK**, and a **C compiler available as `cc`**. The native integration test project explicitly requires Linux. Window/input tests additionally require SDL3 and, on Linux, Xvfb; interactive samples require a desktop display. Run these commands from a checkout of this repository:

```bash
dotnet restore BlitzCS.slnx
dotnet build BlitzCS.slnx -c Release --nologo
dotnet run --project src/BlitzCS.CLI -c Release --no-build -- build samples/Hybrid/answer.bb -o artifacts/answer.dll
dotnet run --project src/BlitzCS.CLI -c Release --no-build -- run artifacts/answer.dll
```

You can also compile and run a `.bb` source directly in memory without writing an assembly to disk (`dotnet run --project src/BlitzCS.CLI -c Release --no-build -- run samples/Hybrid/answer.bb`), which avoids Windows Smart App Control blocks on newly emitted unsigned `.dll` files.

The program prints `42`. Emitted assemblies enable JIT optimizations; see [compiler performance](docs/compiler-performance.md) for array indexing measurements. The compiler also writes generated C#, portable debugging symbols and runtime configuration alongside the assembly. Generated programs need .NET 10; compilation needs the SDK and Roslyn. External runtime libraries must accompany programs that use them.

BlitzCS is distributed as source. The compiler and managed tests run in Linux and Windows CI. See the [Windows build guide](docs/windows-build.md) for building a local CLI tool and publishing self-contained applications.

### When Python is needed

Compiling and running BASIC does not need Python. The CLI, `dotnet build`, `dotnet test` and the programs that BlitzCS produces never run it. Python 3 is used only by development and packaging scripts. On Windows the command is usually `python` instead of `python3`.

| Task | Python |
| --- | --- |
| Build the solution, run `dotnet test`, compile BASIC with the CLI | Not needed. On Linux, the x86 oracle tests of the deprecated BCSBRE also use Python and are skipped without it |
| Install the Windows SDL3 runtime for windowing and input (`tools/install_sdl3.py`) | Needed, or install it by hand as described in [the native runtime guide](docs/install-sdl3.md#installing-without-python). Windows FMOD Core DLLs are included under `native/fmod/` |
| Build the Linux Vulkan provider (`scripts/build-vulkan.sh`, which compiles shaders and writes the parity report) | Needed |
| Differential tests, `scripts/verify.sh`, `scripts/command-parity.py` and the research tools in `tools/` | Needed |

## Architecture

```text
.bb entry + Include files + embedded C#
                   |
       lexer / parser / semantic analysis
                   |
       generated C# + external bindings
                   |
                Roslyn
                   |
         one .NET program assembly
```

| Component | Responsibility |
| --- | --- |
| `BlitzCS.Compiler` | Language parsing, typing, compatibility semantics and C# generation |
| `BlitzCS.CLI` | Compilation, diagnostics, catalogs and deployment of dependencies |
| `BlitzCS.NativeInterop` | Generic native-library ownership and typed binding infrastructure |
| `BlitzCS.LegacyRuntime` | Optional legacy errors and checked memory-bank services |
| `Blitz3DCS.Runtime` | Engine-specific legacy file, string and system services |
| `Blitz3DCS.Audio` | FMOD 3.75 API (all 232 `FSOUND_*`/`FMUSIC_*` exports) and Blitz3D `NativeAudio` over FMOD Core 2.04 (`fmodcore.dll` / `libfmod.so`) |
| `Blitz3DCS.Windowing` | SDL3 window host and legacy keyboard/mouse bindings; the Windows renderer draws into its window |
| `Blitz3DCS.Engine` | Renderer-independent scene graph, B3D and DirectX X model loaders, animation, collision and picking |
| `Blitz3DCS.Engine.Windows` | Legacy Blitz3D graphics command adapter over the engine and the Direct3D 11 renderer |
| `Blitz3DCS.Graphics.Vulkan` | Linux x64 SDL GPU renderer with SPIR-V shaders, readback, textures, lights and MSAA |
| `Blitz3DCS.Graphics.D3D11` | Direct3D 11 renderer: MSAA, mipmaps, texture blends, per-flush object constants and instanced draws |

**BlitzCS is language infrastructure; Blitz3DCS is an engine integration built on it.** The compiler has no dependency on the Blitz3DCS projects. Other engines can register their own typed external functions without adopting Blitz3D APIs.

See [compiler architecture](docs/architecture.md), [external functions](docs/external-functions.md), [native interoperability](docs/native-interop-m13.md) and the [proposed Blitz3DCS architecture](docs/blitz3dcs-architecture.md).

Historical API [profiles](docs/api-profiles.md) compose declarations and real providers through `--externals`. Declaration validation does not imply runtime support; builds reject required unbound calls. See [measured original-source compatibility](docs/legacy-source-compatibility.md).

## BASIC and C# in one program

This is the checked-in [answer example](samples/Hybrid/answer.bb):

```blitzbasic
Global answer%=0

<?cs module
public static class MathBridge
{
    public static int Compute() => BB.add(19, 22);
}
?>

answer = CS::MathBridge.Compute()
<?cs
BB.answer += 1;
?>
Print answer
End

Function Add%(left%, right%)
    Return left + right
End Function
```

`CS::` calls C# from BASIC. `BB.` exposes BASIC globals and functions to C#, `BB.Types.<name>` each BASIC Type and its list operations, and `BB.Arrays.<name>` each `Dim` array. Statement blocks use `<?cs ... ?>`; module blocks use `<?cs module ... ?>`. Both languages share the same generated state and assembly. `CS::` passes Integer `%` (`System.Int32`), Float `#` (`System.Single`), String `$` (`System.String`) and Type instances (`BB.Types.<name>`, or `Null`), calls `void` methods as statements, and checks signatures and overloads statically.

The [typed example](samples/Hybrid/typed.bb) prints `42`, `3.5` and `[Blitz] C#`:

```bash
dotnet run --project src/BlitzCS.CLI -c Release --no-build -- build samples/Hybrid/typed.bb -o artifacts/typed.dll
dotnet artifacts/typed.dll
```

The [multifile example](samples/Hybrid/MultiFile/main.bb) demonstrates the same bridge across `Include` files. See [hybrid syntax](docs/hybrid.md), [typed semantics](docs/typed-interop.md) and [Include resolution](docs/multifile.md). Embedded C# is executable application code, not a sandbox.

## Implemented language capabilities

- Typed globals, locals and functions; constant expressions, hexadecimal/binary literals and optional trailing parameters.
- `If`, `ElseIf`, `While`, `For`, `Repeat`, `Select`, nested control flow and `Exit`.
- `Dim` arrays with inclusive upper bounds and multiple dimensions; fixed vectors, including fields.
- `Type`, `Field`, `New`, `Delete`, ordered object lists, `For Each`, navigation and managed object handles.
- `Data`, `Read`, `Restore`, labels, `Goto` and `Gosub` within the implemented legacy control-flow contract.
- Multifile compilation into one assembly, preserving original `.bb` locations in diagnostics.
- Managed lifetime handling for deleted objects and explicit native resource ownership.

These are tested capabilities, not a claim of complete BlitzBasic compatibility. Detailed contracts and edge cases are in [legacy language](docs/legacy-language.md), [fixed vectors](docs/fixed-vectors.md), [objects](docs/legacy-objects.md), [handles](docs/handles.md), [Data](docs/data-M10.md) and [runtime errors](docs/runtime-errors.md).

## External and native libraries

Typed catalogs separate three stages: **semantic declaration**, **binding to an implementation**, and **runtime execution**. A declaration can be checked before a library runs; emitting a used declaration without an implementation fails explicitly. Registered managed functions compile to direct static calls. External commands may return `void`; typed trailing defaults can be declared without binding a method. `DebugLog` is implemented through host-provided .NET trace listeners. See the [external signature contract](docs/external-signatures-m14.md).

C/C++ integration uses explicit bindings, ABI contracts and resource ownership. It does not make arbitrary BASIC integers into native pointers. [Checked memory banks and synchronous native buffer borrowing](docs/legacy-memory-m18.md) preserve this boundary. The [native sample](samples/NativeInterop) and its [contract](docs/native-interop-m13.md) exercise integers, floats, UTF-8 strings, library errors and resource release. A Win32 FMOD DLL cannot be loaded into the verified Linux x64 .NET process; the original FMOD is used separately under Proton as a compatibility reference.

The [historical API inventory](docs/blitz3d-api-inventory.md) separates signatures, declarations, bindings and scoped validation. The complete 18-function [legacy string family](docs/historical-api-m19.md) is implemented with an explicit CP1252 boundary, historical byte casing/trimming and real local clock formatting.

The audio layer (`Blitz3DCS.Audio`) implements all 232 FMOD 3.75 exports (`FSOUND_*` and `FMUSIC_*`) on top of FMOD Core 2.04 (`fmodcore.dll` on Windows x86/x64/arm64, included under `native/fmod/`; `libfmod.so` on Linux), identically on x86 and x64. Samples, streams, 3D audio, DSP/FX, reverb, CD audio, and FMUSIC modules (MOD, S3M, XM, IT, MIDI) run through this layer, and Blitz3D `NativeAudio`/`LegacyGraphics` audio commands delegate to it. Six differential scripts in `tests/Blitz3DCS.Audio.Tests/Fmod375/` compare behavior against the original `fmod.dll` 3.75 oracle, and `AudioNativeSmoke` produced identical output on `win-x86` and `win-x64`. The earlier SDL audio, `libsndfile`, managed mixer, and managed module player paths have been removed. See [audio requirements](src/Blitz3DCS.Audio/README.md) and the historical [M15 audio notes](docs/audio-milestone15.md).

## Build and validation

```bash
dotnet build BlitzCS.slnx -c Release --nologo
dotnet test BlitzCS.slnx -c Release --no-build --nologo
dotnet build BlitzCS.slnx -c Debug --nologo
dotnet test BlitzCS.slnx -c Debug --no-build --nologo
python3 -m unittest discover -s tests/differential -v
bash scripts/verify.sh
```

The complete verification script additionally needs **Python 3**, a **C compiler available as `cc`**, **SDL3** (windowing and input) and **FMOD Core** (audio). On Windows, `native/fmod/<rid>/fmodcore.dll` is included in the checkout; on Linux, place `libfmod.so` under `native/fmod/linux-x64/` or install it in the library search path alongside `libSDL3.so.0`. Basic compiler examples do not require these native libraries.

The [managed CI workflow](.github/workflows/managed.yml) builds the CLI and runs compiler, scene graph, graphics contract, CLI, original-runtime host, and native interop tests on Linux and Windows. The Linux job also builds the managed Vulkan provider. GPU checks run separately on a machine with a display.

The December 17 retro-compatibility change passed [Windows and Ubuntu CI](https://github.com/marcelo761/blitzcs/actions/runs/50195902743). On native Windows, the [modern cube sample](samples/ModernRuntime/README.md) compiled and ran as a self-contained x86 and x64 app. The local Direct3D 11 renderer and Windows engine suites passed 46 and 289 tests respectively, with GPU tests enabled. The managed Vulkan provider and the native C++ source compiled. A graphical Vulkan run of the new viewport path remains pending on Linux. On December 19 it ran on Windows; see [the Windows Vulkan run](docs/linux-vulkan.md#windows-x64-build-of-the-native-library).

At the December 19 checkpoint ([`16003d3`](https://github.com/marcelo761/blitzcs/commit/16003d3)) the full Windows Release suite ran locally with GPU tests enabled (`BLITZCS_RUN_D3D11_SMOKE=1`). The build had no warnings. With Direct3D 11, the Windows engine suite passed 306 tests, the Direct3D 11 suite 46, the CLI suite 601 (21 skipped), the binary compiler suite 478 (31 skipped) and the compiler suite 403. The other managed suites passed. The CLI large-file test needs several GB of free space in the temporary folder. The same engine suite built for Vulkan passed all 306 tests on an AMD Radeon RX 6600. The deprecated BCSBRE Win32 suite failed three `HostDirectDrawBridgeTests` and its test host crashed, exactly as on the earlier `62664bc` checkout. One audio timing test (`BufferedAudioStreamTests`) failed in some earlier runs on both checkouts and passed in the final run. The Linux Vulkan provider compiled; no Linux GPU run was made.

At the fourth December 19 checkpoint ([`d40499b`](https://github.com/marcelo761/blitzcs/commit/d40499b)) the SDL audio/`libsndfile`/managed-mixer path was replaced with the full 232-export FMOD 3.75 layer over FMOD Core 2.04, and Terrain/MD2 parity refinements were added. The Release build (`BlitzCS.slnx` and the Vulkan catalog generator) finished with 0 warnings and 0 errors. All 8 test suites passed (**1,831 passed, 0 failed, 95 skipped**): `Blitz3DCS.Audio.Tests` 23/23 (all 6 FMOD 3.75 parity scripts + 232-export check), `Blitz3DCS.Engine.Tests` 175/175, `Blitz3DCS.Engine.Windows.Tests` 284 passed / 30 skipped on both D3D11 and Vulkan, `BlitzCS.Compiler.Tests` 409/409, `BlitzCS.CLI.Tests` 603 passed / 21 skipped, `BlitzCS.BinaryCompiler.Unpack.Tests` 24 passed / 5 skipped, and `BlitzCS.Linking.E2E.Tests` 29 passed / 9 skipped. Self-contained `AudioNativeSmoke` runs on `win-x86` and `win-x64` produced identical output (`fmodVersion=3.75`, exit 0). SCP: Containment Breach 1.3.11 compiled against the regenerated `Win64.scpcb.json` catalog (exit 0) and packaged `fmodcore.dll` and `SDL3.dll` with no `sndfile.dll`.

Historical Linux x64 baseline (Release; skipped tests need Windows, an SDK or original assets):

| Verification | Recorded result |
| --- | --- |
| `BlitzCS.Compiler.Tests` | 381 passed |
| `BlitzCS.CLI.Tests` | 582 passed, 15 skipped |
| `Blitz3DCS.Engine.Tests` | 134 passed |
| `Blitz3DCS.Engine.Windows.Tests` | 264 passed, 11 skipped (native Direct3D smokes) |
| `Blitz3DCS.Graphics.D3D11.Tests` | 42 passed, 4 skipped (native Direct3D smokes) |
| `Blitz3DCS.Audio.Tests`, `Blitz3DCS.Windowing.Tests`, `BlitzCS.NativeInterop.Tests` | 69, 74 and 41 passed |
| Python harness and differential tests | 124 passing |
| Direct3D and adapter tests filtered by `Smoke` under Proton with DXVK | 4 renderer tests and 13 adapter tests passed |
| Linux Vulkan BASIC test | Passed on Radeon RX 6600 with RADV |

Historical native Windows 11 Pro x64 baseline (Release, Smart App Control enabled, AMD Radeon RX 6600, December 15, 2026; SDL3 3.4.18 and libsndfile 1.2.2 installed; `scripts/test-windows-smokes.ps1` sets `BLITZCS_TEST_SDL_WINDOW_NATIVE_HWND=1` and `BLITZCS_RUN_D3D11_SMOKE=1`):

| Verification | Recorded result |
| --- | --- |
| `dotnet build BlitzCS.slnx -c Release` | 0 errors, 0 warnings |
| `BlitzCS.Compiler.Tests` | 382 passed |
| `BlitzCS.CLI.Tests` | 577 passed, 20 skipped (symlinks without privilege, publish/Wine opt-ins, SDK assets) |
| `Blitz3DCS.Engine.Tests` | 139 passed |
| `Blitz3DCS.Engine.Windows.Tests` | 278 passed (includes all 11 native D3D11, windowing, and audio smokes) |
| `Blitz3DCS.Graphics.D3D11.Tests` | 46 passed (includes all 4 native Direct3D 11 smokes on Radeon RX 6600) |
| `BlitzCS.OriginalRuntime.Host.Tests` | 10 passed |
| `BlitzCS.NativeInterop.Tests` | 25 passed, 14 skipped (Linux `cc` `.so` fixtures) |
| `BlitzCS.BinaryCompiler.Tests` / `BinaryCompiler.Unpack.Tests` | 478 passed, 31 skipped / 24 passed, 5 skipped |
| `Blitz3DCS.Audio.Tests` | 69 passed (official `SDL3.dll` 3.4.18 and `sndfile.dll` 1.2.2) |
| `Blitz3DCS.Windowing.Tests` | 73 passed, 1 skipped (X11-only) |
| Deprecated BCSBRE (`BinaryCompiler.Win32.Tests`, `Linking.E2E.Tests`) | `Win32.Tests`: 3 D3D7 failures + `DynamicCodeTests` host abort; `Linking.E2E.Tests.dll` blocked from disk load by Smart App Control (`0x800711C7`) |

The native smokes run only with a real display on Windows or under Wine/Proton, not on a virtual X server. `ArrayCompilerTests.RepeatedArrayAccessDoesNotAllocateIndexBuffers` is intermittently unstable (about 8 percent of runs, also on the unmerged `main`): it asserts zero allocations and can see a one-off allocation. The historical differential evidence is recorded in the [M19 report](docs/historical-api-m19.md).

The publication audit reruns the available suite; see [release validation and audit](docs/public-release-audit.md) for its actual results. Differential replay reuses recorded genuine original captures where stated; it is not a new run of the original compiler for every fixture. Local expectations alone do not prove equivalence. The known `upper-bound-error` difference retains useful nonzero error termination in BlitzCS. See [differential validation](docs/differential.md) and [M16 evidence](docs/evidence/m16-validation.json).

Audio evidence includes non-silent PCM measured after SDL's disk output and playback tests. It does not prove audible sound at a physical speaker. The FMOD comparison records deliberate and unresolved differences separately.

## Modern Windows runtime and SCP: Containment Breach

The Windows x64 and x86 packages use a managed runtime instead of translating the legacy engine: Direct3D 11 (or Vulkan on Win64) for graphics, SDL3 for window and input, and all 232 FMOD 3.75 exports over FMOD Core 2.04 (`fmodcore.dll`). The command catalog is chosen from the compilation target and binds Blitz3D commands to managed implementations. Details, the compatibility boundary and the validation plan are in [the modern Windows runtime](docs/windows-runtime-modernization.md); the Direct3D renderer needs Windows, or Wine/Proton on Linux.

With the Windows x64 Direct3D 11 package running SCP: Containment Breach 1.3.11 at 1280×720, VSync off, on a Core i5-10400F and Radeon RX 6600, median FPS rose from 328.2 to **496.2**. The p99 frame time changed from 5.28 to **3.71 ms**. Median working set went from 1,429 to **1,423 MiB** across three 30-second runs. See [Windows measurements](docs/windows-performance.md) for the route, ranges, private bytes and ten-minute session with three returns to the menu.

SCP: Containment Breach is the real-world compatibility case study. Its original sources and assets are **not distributed here**. With the unchanged sources, the runtime catalogs validate with no unresolved external call for Win64 and Win32, and `build` produces a self-contained Windows x64 package (about 19 seconds, a ReadyToRun game assembly). Under Proton on Linux the game loads, reaches the main menu, starts a new game and renders the world; the author's manual play found doors, interactions, NPCs, collisions and the options menu working. This is a manual validation, not a certified full playthrough, and some behaviours differ from the original (see below). In manual play under Proton on Linux, the author saw peaks near 490 FPS. The frame profiler and per-phase counters used to find bottlenecks are part of the runtime.

A separate Windows x64 test of SCP: Containment Breach **1.2.4** loaded the original assets, generated a map with seed `uaktf8ks` and rendered gameplay. The test build started the seeded run without menu interaction and presented 781 frames including loading. The fixes cover signed B3D bone weights, empty brush texture slots, multiple cameras ordered by `EntityOrder`, viewport-local clearing, and FastExt render targets with optional depth. The scoped Direct3D 7 compatibility surface serves supported native userlib calls through the current renderer. [Compatibility changes in PR #7](https://github.com/marcelo761/blitzcs/pull/7)

Building the package on a clean checkout needs SDL3 (not stored in git), the generated catalogs and the game's own sources and assets. Windows FMOD Core binaries (`fmodcore.dll`) are included under `native/fmod/`:

```bash
dotnet build BlitzCS.slnx -c Release --nologo
python3 tools/install_sdl3.py            # pinned official SDL3 release (window/input), SHA-256 checked
dotnet run -c Release --project tools/GenerateWindowsRuntimeCatalog -- artifacts/windows-runtime-catalog artifacts/native
dotnet run -c Release --project src/BlitzCS.CLI --no-build -- build /path/to/SCP/Main.bb -o artifacts/scpcb/SCPCB.exe \
  --externals artifacts/windows-runtime-catalog/scpcb.json --target windows-x64 --gui
```

The install script needs Python and network access. To install SDL3 by hand, see [installing without Python](docs/install-sdl3.md#installing-without-python).

The result is the single file `artifacts/scpcb/SCPCB/SCPCB.exe`. Place the game's `GFX`, `SFX`, `Data`, `Loadingscreens` and `Saves` folders and its option files next to it, then run it on Windows or with Proton. With `--folder`, keep the package's `runtime/` directory beside `Main.exe`. On December 19 (`d40499b`), SCP: Containment Breach 1.3.11 compiled with `--folder` against the regenerated `Win64.scpcb.json` catalog and packaged `runtime/fmodcore.dll` and `runtime/SDL3.dll` (no `sndfile.dll`). A smaller graphics example is [samples/ModernRuntime](samples/ModernRuntime/README.md). Measurement and diagnostic switches (`BLITZCS_ENGINE_PROFILE`, `BLITZCS_TRACE_*`) are described in the source of `FrameProfiler` and `EngineTrace`.

## Project maturity

**88% estimated engineering maturity** at the fourth December 19 checkpoint ([`d40499b`](https://github.com/marcelo761/blitzcs/commit/d40499b)), up from **87%** at [`a879641`](https://github.com/marcelo761/blitzcs/commit/a879641), **84%** at [`8d32d60`](https://github.com/marcelo761/blitzcs/commit/8d32d60) and **81%** on December 17 using the same eight components.

| Component | Estimated maturity |
| --- | ---: |
| BlitzBasic compiler | 🟢 95% |
| BASIC/C# integration | 🟢 95% |
| Runtime and memory management | 🟢 90% |
| Direct3D 11 | 🟢 95% |
| Vulkan | 🟠 85% |
| Audio | 🟢 90% |
| Overall Blitz3D compatibility | 🟠 85% |
| Distribution and automation | 🟠 70% |

<details>
<summary>How the maturity scores were calculated</summary>

Start with the [December 17 estimates](https://github.com/marcelo761/blitzcs/blob/5dca795/README.md#project-maturity). For this checkpoint, move a component by one five-point step when the commits and validation show a material capability added or lost. Retain the baseline when the evidence only shows maintenance, wider test coverage, or a build without the runtime validation needed to establish a capability. The five-point step is an estimation convention. Each step needs a documented reason, and commit volume alone carries no weight. The deprecated BCSBRE binary recompiler is not one of the eight components: its features and test results do not move any estimate.

| Component | Dec 17 | Change | Dec 19 | Reason |
| --- | ---: | ---: | ---: | --- |
| BlitzBasic compiler | 95% | 0 | 95% | No compiler capability changed after the previous checkpoint. |
| BASIC/C# integration | 90% | 0 | 90% | The typed bridge and hosted compilation are unchanged. |
| Runtime and memory management | 85% | +5 | 90% | The runtime gained Multiplay sessions over TCP with LAN discovery and `CallDLL` bank calls, both covered by tests. The broader memory and lifetime assessment is unchanged. [Runtime change](https://github.com/marcelo761/blitzcs/commit/c62f0ab) |
| Direct3D 11 | 90% | +5 | 95% | Mirrors, `FrontBuffer`, sphere and cube maps, DOT3 blending, `RenderWorld` tweening, and Quake 3 BSP lighting are implemented and pass GPU tests on Windows. [Rendering change](https://github.com/marcelo761/blitzcs/commit/c62f0ab) |
| Vulkan | 75% | +5 | 80% | The provider ran on a GPU for the first time since the viewport changes, on Windows with an AMD Radeon RX 6600 (Vulkan 1.4.315), and gained the features previously exclusive to Direct3D 11 (front buffer, mirrors, sphere and cube maps, DOT3, BSP lighting). All 306 engine tests passed with GPU tests enabled in three consecutive runs. [Vulkan change](https://github.com/marcelo761/blitzcs/commit/16003d3) · [Windows Vulkan run](docs/linux-vulkan.md#windows-x64-build-of-the-native-library) |
| Audio | 80% | 0 | 80% | Opening files with Unicode paths is a fix. `PlayCDTrack` has not been run against a physical CD drive. [Unicode paths](https://github.com/marcelo761/blitzcs/commit/8911c61) |
| Overall Blitz3D compatibility | 70% | +5 | 75% | All 534 historical commands are bound with exact signatures on Windows x86 and x64, and each newly bound command has a behavioral test. No game was run again on this runtime, so the step reflects command behavior, not application validation. [Coverage change](https://github.com/marcelo761/blitzcs/commit/c62f0ab) |
| Distribution and automation | 65% | 0 | 65% | Single-file self-contained publishing was added without a recorded run of the produced executables. [Single-file publishing](https://github.com/marcelo761/blitzcs/commit/62664bc) |

The unweighted mean rose from **81.25%** (650 ÷ 8) to **83.75%** (670 ÷ 8). The chart rounds the overall estimate to a whole percent. Catalog coverage and test results are reported separately.

A second checkpoint the same day applies the same rule to the commits after `16003d3`. Only the Vulkan estimate moves. Each provider is scored on the platforms where it was validated. Linux packaging and the Linux command catalog belong to distribution and compatibility, not to the renderer.

| Component | Dec 19 (`16003d3`) | Change | Dec 19 (`8d32d60`) | Reason |
| --- | ---: | ---: | ---: | --- |
| Vulkan | 80% | +5 | 85% | SCP: Containment Breach 1.3.11 was packaged for Windows x64 with the Vulkan provider and no Direct3D 11 assembly. The game loaded the AMD Vulkan driver, played its XVID startup videos through Media Foundation and rendered gameplay. The run was short: no playthrough, saves or frame-time measurement. [Packaging and movie change](https://github.com/marcelo761/blitzcs/commit/8d32d60) · [SCP:CB with Vulkan on Windows](docs/linux-vulkan.md#windows-x64-build-of-the-native-library) |

The other seven components keep their `16003d3` values. The unweighted mean is **84.375%** (675 ÷ 8), shown as 84%.

A third checkpoint the same day applies the rule to the work after `12359ef`. Every managed suite passed with GPU tests enabled on Direct3D 11, the Vulkan build of the engine suite passed all 311 tests in three consecutive runs, the 347-file corpus gave the same results as before (339 accepted, and the 8 rejected files are also rejected by the original compiler), and SCP: Containment Breach 1.3.11 still compiled for Windows x64.

| Component | Dec 19 (`8d32d60`) | Change | Dec 19 (third) | Reason |
| --- | ---: | ---: | ---: | --- |
| BlitzBasic compiler | 95% | 0 | 95% | Dialect fixes (unterminated strings, statement separators, `Print` without an argument, a `Global` or `Const` sharing an external function's name) are corrections found by the corpus. Floating-point and encoding corner cases still lack differential coverage. |
| BASIC/C# integration | 90% | +5 | 95% | Types (`BB.Types`) and `Dim` arrays (`BB.Arrays`) are shared with embedded C#; `CS::` passes and returns Type instances and `Null` and calls `void` methods, with compile-time type checks and BASIC bounds checks. [Typed semantics](docs/typed-interop.md#objetos-e-arrays) |
| Runtime and memory management | 90% | 0 | 90% | No new runtime capability. |
| Direct3D 11 | 95% | 0 | 95% | The renderer changes serve command compatibility and are counted there. |
| Vulkan | 85% | 0 | 85% | Same shader changes as Direct3D 11 and the same 311 tests; no new provider capability. |
| Audio | 80% | +5 | 85% | `PlaySound`/`EmitSound` reuse channels as gxAudio does, `PlayMusic` streams and restarts its cached channel, and `FSOUND_SetFrequency` with 0 or a negative rate and `FSOUND_Init` flags behave as the recorded FMOD 3.75 probes. [Audio commands](src/Blitz3DCS.Audio/README.md#blitz3d-sound-commands) |
| Overall Blitz3D compatibility | 75% | +5 | 80% | Behavior was matched to the original source: collision and picking order, tangent sphere picks, keyed X and 3DS animation, partial and camera copies, `RenderWorld` tweening of bones and alpha, Quake 3 BSP cluster culling with one collider, sphere and cube maps under non-uniform scale, locked-buffer drawing, and command arguments the original accepts. |
| Distribution and automation | 65% | +5 | 70% | Self-contained single-file executables are the default (`--folder` keeps the folder layout), and the single-file SCP: Containment Breach build was run on Windows. |

The unweighted mean is **86.875%** (695 ÷ 8), shown as 87%.

A fourth checkpoint the same day applies the rule to [`d40499b`](https://github.com/marcelo761/blitzcs/commit/d40499b) and the bundled Windows FMOD binaries. All 8 test suites passed (**1,831 passed, 0 failed, 95 skipped**), `command-parity.py --strict` exited 0 on Win32 and Win64 (534/534 exact historical bindings), `AudioNativeSmoke` matched identically on `win-x86` and `win-x64`, and SCP: Containment Breach 1.3.11 compiled with `fmodcore.dll` and `SDL3.dll` (no `sndfile.dll`).

| Component | Dec 19 (third) | Change | Dec 19 (`d40499b`) | Reason |
| --- | ---: | ---: | ---: | --- |
| BlitzBasic compiler | 95% | 0 | 95% | No compiler changes. |
| BASIC/C# integration | 95% | 0 | 95% | No interop changes. |
| Runtime and memory management | 90% | 0 | 90% | No new core runtime capability outside audio/engine. |
| Direct3D 11 | 95% | 0 | 95% | Terrain and MD2 changes serve Blitz3D compatibility and are counted there. |
| Vulkan | 85% | 0 | 85% | Same 284 passed / 30 skipped Engine.Windows suite on Vulkan; no new provider capability. |
| Audio | 85% | +5 | 90% | All 232 FMOD 3.75 exports (`FSOUND_*`/`FMUSIC_*`, including MOD/S3M/XM/IT/MIDI) are implemented over FMOD Core 2.04 (`fmodcore.dll` / `libfmod.so`), pass all 6 differential parity scripts against `fmod.dll` 3.75, and produce identical x86/x64 smoke outputs. SDL audio, `libsndfile`, the managed mixer and the managed module player are removed. Physical speaker and CD-drive playback remain unverified manually. |
| Overall Blitz3D compatibility | 80% | +5 | 85% | Added `TerrainGrid`/`TerrainRep` refinement and collision parity, `MD2` animation/normals parity, and the full 232-export FMOD 3.75 + `FMUSIC` API with 534/534 exact historical bindings on Win32 and Win64. |
| Distribution and automation | 70% | 0 | 70% | Windows `fmodcore.dll` binaries (`win-x64`, `win-x86`, `win-arm64`) are included under `native/fmod/`; Linux `libfmod.so` is not yet bundled in the repository. |

The unweighted mean is **88.125%** (705 ÷ 8), shown as 88%.

</details>

### Evidence from the commit history

- The October M11–M16 checkpoints established original-source syntax and semantics, typed native calls, SDL3/FSOUND playback and the SCP checkpoints. Checked banks and native buffer borrowing followed in [`db2a114`](https://github.com/marcelo761/blitzcs/commit/db2a114). [Checkpoint tags](https://github.com/marcelo761/blitzcs/tags)
- December added the relocatable Linux Vulkan CLI, hosted compilation, broader Windows/Linux CI and scoped legacy control flow. [Vulkan bundle](https://github.com/marcelo761/blitzcs/commit/b648071) · [Hosted compilation](https://github.com/marcelo761/blitzcs/commit/6ecfd23) · [CI expansion](https://github.com/marcelo761/blitzcs/commit/74ff9be) · [`Goto` and `Gosub`](https://github.com/marcelo761/blitzcs/commit/db33c66)
- The latest checkpoints integrated the measured Windows performance work, moved application dependencies into `runtime/` and restored legacy rendering behavior exercised by SCP 1.2.4. [Performance integration](https://github.com/marcelo761/blitzcs/commit/3fe8e24) · [Package layout](https://github.com/marcelo761/blitzcs/commit/fc636f9) · [Rendering compatibility](https://github.com/marcelo761/blitzcs/pull/7)

### Historical command coverage

Auditing the regenerated general Windows x86 and Windows x64 catalogs on December 19 (`d40499b`) binds **all 534** historical command names, and **534 of 534** match the historical parameter types, trailing defaults and return types. `command-parity.py --strict` exits with zero for both targets. In addition, all **232** FMOD 3.75 exports (`FSOUND_*` and `FMUSIC_*`) are bound in both catalogs (**867** general / **864** SCP-compatible commands total, with `FSOUND_Stream_Open` defaulting `length` to `0`). The commands added since the previous audit include `LoadBSP`, `BSPLighting`, `BSPAmbientLight`, `CreateMirror`, `FrontBuffer`, `SetCubeFace`, `SetCubeMode`, `LoadAnimSeq`, `AddAnimSeq`, `SetAnimKey`, `CaptureWorld`, `CallDLL`, `PlayCDTrack` and the Multiplay commands. The Linux x64 catalog was last measured at `5dca795` (**490 of 534** bound, **477** exact): regenerating it needs the native Vulkan library on Linux. The audit checks catalog metadata. Runtime behavior is measured separately by tests and application runs. See [the catalog auditor](scripts/command-parity.py), [the pinned profile](profiles/blitz3d.json) and [Vulkan verification](docs/linux-vulkan.md#verification-and-limits).

## Current limitations

- The modern x86 and x64 packages have run on native Windows. Windows Smart App Control can block newly generated unsigned binaries. Signing and distribution policy are publisher responsibilities. See [Windows Smart App Control](docs/windows-build.md#windows-smart-app-control).
- The adapter supports nested `LockBuffer` calls. Drawing into a locked buffer follows the original: `Line` draws into it and the other drawing commands are ignored. Unmatched unlocks and fast pixel access without a lock are undefined in the original and stay explicit errors here. `CloseDir` ignores unknown handles. `CloseFile` and `CloseTCPStream` accept zero after a failed open and reject invalid nonzero handles.
- See [the Vulkan provider's details](docs/linux-vulkan.md#compatibility-details) for its differences.
- Behavior that differs from the original by design or by measurement: Multiplay uses its own TCP relay and UDP LAN discovery on port 2357 (override with `BLITZCS_NET_PORT`) instead of DirectPlay, so it cannot join original Blitz3D games and has no host migration; `StartNetGame` asks Yes (host) / No (join the first LAN game) / Cancel in a message box. FMOD 3.75 parity tests and `AudioNativeSmoke` were measured on `NOSOUND` / `NOSOUND_NONREALTIME`; physical speaker output and physical CD drives have not been verified manually, and `FSOUND_Stream_GetPosition` on compressed MP3/OGG streams is interpolated from decoded PCM rather than exact frame-table jumps. `FrontBuffer` is emulated by copying the presented frame; drawing to it presents immediately. Video playback uses Media Foundation and could not decode the game's AVI files under Proton; the game's startup videos are disabled in its options.
- Blitz arrays (`Local a[10]`, `Field a[10]`) do not cross `CS::`, as the original does not pass them to functions; Types and `Dim` arrays do (see [typed semantics](docs/typed-interop.md#objetos-e-arrays)). Floating-point boundaries, encodings and other historical corner cases still need broader differential coverage. `Print` targets the console on the language-only path, while original Blitz3D draws to a graphical surface.
- Experimental alternatives exist but are not the supported path: the [original-runtime provider](providers/OriginalBlitz3D/README.md) runs generated managed BASIC inside the unmodified Blitz3D `runtime.dll`, and the deprecated BCSBRE translates legacy PE32 libraries (see [Windows native status](docs/windows-native-status.md)).

## Roadmap

1. Add GPU-backed CI for the Windows Direct3D and Linux Vulkan smoke tests, including multi-camera compositing.
2. Continue the full SCP: Containment Breach validation (longer play sessions, audio, save and load) and document the measurement method for frame time and loading.
3. Close the remaining differences from the original runtime listed above, and broaden differential coverage of language and runtime corner cases without changing original application sources.
4. Document the clean-checkout build flow in the Windows build guide, and keep the diagnostic and measurement tools described.

These are future directions, not implemented features or delivery guarantees.

## Contributing and project history

Read [CONTRIBUTING.md](CONTRIBUTING.md). Existing commits and milestone tags are retained. Historical research notes and reports are point-in-time records; some are in Portuguese and contain development-machine paths.

## License and credits

Copyright 2026 Marcelo Buratti de Freitas Filho. Project created and led by Marcelo Buratti de Freitas Filho.

Original BlitzCS and Blitz3DCS contributions in this repository are licensed under the **Apache License 2.0**, subject to the explicit scope and exclusions in [LICENSING.md](LICENSING.md). See [LICENSE](LICENSE), [NOTICE](NOTICE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Third-party code, dependencies, excerpts and separately licensed fixtures retain their own terms.

Blitz Research Ltd and the original Blitz3D authors provided the legacy compiler/runtime reference. Microsoft and .NET contributors provide .NET and Roslyn; SDL3, FMOD Core (Firelight Technologies) and xUnit contributors provide important runtime and test dependencies. SCP: Containment Breach and its contributors provide a separately licensed compatibility target. These acknowledgments do not imply endorsement or transfer of ownership.

## Legacy window and input host

The [M20 input example](samples/LegacyInput/window-input.bb) opens an SDL3 window and processes native keyboard/mouse events through typed external bindings, with shared BASIC/C# state. See [setup, contracts and verified limitations](docs/m20-windowing-input.md). On its own this sample supplies no 3D rendering; on Windows the Direct3D 11 runtime draws into the same SDL3 window.

Historical `.decls` discovery, catalog composition and optional binding traces are documented in [legacy dependency resolution](docs/legacy-dependency-resolution.md); [SCP:CB results](docs/scp-legacy-dependency-results.md) distinguish semantic acceptance from executable generation.
