# Linux x64 Vulkan provider

BlitzCS compiles BASIC to a .NET 10 assembly and packages a self-contained Linux x64 ELF host. Blitz3DCS uses the Vulkan backend of SDL GPU for rendering. It requests Vulkan explicitly, logs the device name on startup and has no OpenGL, Direct3D or Wine fallback. A software Vulkan driver can still be selected by the system.

## Build

Run the following from the repository root on Linux x86-64. The build uses .NET SDK 10, Python 3, g++ with C++17, libshaderc_shared.so.1, SDL3 3.4.20 and SDL3_ttf 3.2. The script downloads the pinned SDL headers with curl and checks their SHA-256 before extraction. Set SDL3_INCLUDE to the directory containing SDL3/SDL_gpu.h to use local headers instead. The managed projects require NuGet packages on the first build.

```bash
bash scripts/build-vulkan.sh
bash scripts/test-vulkan.sh
```

Run the pixel test on a graphical display. It compiles [a small BASIC program](../samples/ModernRuntime/vulkan-smoke.bb), creates a Vulkan device, checks nested pixel locks, GPU copies and 2D overlays on a textured cube with multisampling off and on. It also verifies overlay cameras, polygon picking, fitted and painted primitive meshes, masked image collisions, self-tiling, a BMP round trip through file streams and a timer tick. The test script runs the program in a temporary directory. A successful run prints `Vulkan pixel checks passed`.

## Windows x64 build of the native library

The same provider also runs on Windows through SDL GPU's Vulkan backend. Windows packages select Direct3D 11 unless they are built with the Vulkan catalog described below. It needs the Visual Studio C++ build tools, the LunarG Vulkan SDK (which sets `VULKAN_SDK` and supplies shaderc), Python 3 and the SDL3 and SDL3_ttf `devel-VC` packages.

```bat
src\Blitz3DCS.Graphics.Vulkan\native\build-windows.cmd <output dir> <SDL3-3.4.x devel dir> <SDL3_ttf-3.2.x devel dir>
dotnet build tests\Blitz3DCS.Engine.Windows.Tests -c Release -p:BlitzVulkan=true --artifacts-path <managed dir>
```

Copy `blitzvk.dll` and `SDL3_ttf.dll` next to the test assembly, then run it with `BLITZCS_RUN_D3D11_SMOKE=1` to include the GPU tests. On December 19 this ran on an AMD Radeon RX 6600 with the AMD 26.12.1 driver (Vulkan 1.4.315). The native library was built with MSVC against the SDL 3.4.20 headers and ran with the project's SDL 3.4.18. **All 306** Windows engine tests passed in three consecutive runs. At the third December 19 checkpoint the suite had grown to 311 tests, and the Vulkan build passed all of them in three consecutive runs. These are the same tests the Direct3D 11 renderer passes, including front buffer, mirror, cube and sphere map, DOT3 and BSP lighting pixel checks. On Windows, this build uses the Win32 implementations of the native window commands. The Linux native library uses the same C++ source and shaders but has not been rebuilt or run on Linux since these changes.

To package a game with Vulkan on Windows, build the catalog generator with the Vulkan provider and run it on a directory holding `blitzvk.dll`, `SDL3_ttf.dll` and `sdl3/win-x64/SDL3.dll` (it picks up `native/fmod/win-x64/fmodcore.dll` automatically, or falls back to `<native dir>/fmod/win-x64/fmodcore.dll`). On Windows it writes a Win64 catalog that lists those four libraries.

```bat
dotnet build tools\GenerateWindowsRuntimeCatalog -c Release -p:BlitzVulkan=true --artifacts-path <build dir>
<build dir>\bin\GenerateWindowsRuntimeCatalog\release\GenerateWindowsRuntimeCatalog.exe <catalog dir> <native dir>
dotnet run -c Release --project src\BlitzCS.CLI -- build <game>\Main.bb -o <package dir> --externals <catalog dir>\scpcb.json --target windows-x64 --gui
```

On December 19 a package of SCP: Containment Breach 1.3.11 built this way contained the Vulkan provider and no Direct3D 11 assembly. It loaded the AMD Vulkan driver (`amdvlk64.dll`), played the game's XVID startup videos and rendered gameplay. Movies decode with Media Foundation on Windows and with ffmpeg on Linux. The run lasted under a minute: it does not cover a playthrough, saves, audio output or frame times.

## Using the CLI outside the repository

Copy the complete `artifacts/vulkan/bin/BlitzCS.CLI/release/` directory, including the `blitzcs` symlink and `runtime/`. The CLI needs .NET 10. With `--target linux-x64`, package builds, semantic checks and dependency audits automatically load the bundled `runtime/Linux64.json`. An explicit `--externals` argument overrides automatic selection. Use `runtime/Linux64.scpcb.json` for the original SCP:CB sources.

For example, build the cube from the repository root with the bundled catalog.

```bash
out="$PWD/artifacts/vulkan"
cli="$out/bin/BlitzCS.CLI/release/blitzcs"
"$cli" check-semantics samples/ModernRuntime/cube.bb --target linux-x64
"$cli" build samples/ModernRuntime/cube.bb \
    --target linux-x64 -o "$out/cube"
"$out/cube/cube"
```

The build selects the graphics adapter with `BlitzVulkan=true` and keeps its outputs under `artifacts/vulkan`. The normal Windows build continues to select Direct3D 11. The Linux catalog includes the native libblitzvk.so and the compiler follows the managed references. The shared graphics command adapter still has Windows in its assembly name and uses several historical D3D11 data type names. It sends geometry to VulkanRenderer in the Vulkan assembly. SDL handles the swapchain, memory transfers and synchronization. Shaderc compiles the shaders during the build.

## SCP: Containment Breach 1.3.11

Provide an original game tree containing Main.bb, its includes and the matching assets. Use a fresh output directory.

```bash
bash scripts/build-scpcb-vulkan.sh /path/to/scpcb-master "$HOME/Games/SCP-CB-Vulkan"
"$HOME/Games/SCP-CB-Vulkan/Jogar.sh"
```

The game uses a separate catalog to avoid collisions with three functions declared in its sources. The script copies the assets, credits, maps and a local options file. It disables the launcher, startup videos, automatic update check and fullscreen modes in the package. The launcher selects X11 when DISPLAY is set unless SDL_VIDEO_DRIVER is supplied. Saves go in the package's Saves folder. Keep the directory together and writable. Main.bb checks the sizes of fmod.dll and zlibwapi.dll on startup, so the original files are copied. Audio runs through the FMOD 3.75 layer over FMOD Core (`libfmod.so` on Linux, `fmodcore.dll` on Windows).

Runtime dependencies include a Vulkan driver, SDL3, SDL3_ttf and FMOD Core (`libfmod.so` on Linux; place it under `native/fmod/linux-x64/` or in the system library path). Constant-rate movie playback uses ffmpeg and ffprobe if enabled. No separate .NET installation is required.

## Verification and limits

The build runs `scripts/command-parity.py` on the bundled Linux catalog. It compares names case-insensitively and checks parameter types, trailing defaults and return types against [the pinned Blitz3D profile](../profiles/blitz3d.json). That profile includes the common BlitzBasic runtime and Blitz3D commands. The compiler handles `Print` and `End` separately. Extra host functions do not increase coverage. A signature match alone cannot establish equivalent behavior.

```bash
python3 scripts/command-parity.py artifacts/vulkan/catalog/Linux64.json --strict
```

The strict check returns a nonzero exit code for any missing name or signature difference. The regular build records gaps in `artifacts/vulkan/catalog/missing-commands.txt` and writes the per-module comparison, including mismatches and extensions, to `artifacts/vulkan/catalog/parity.json`.

### Compatibility details

- IPv4 sockets use one-based host address indexes. UDP reads consume a received packet while writes collect the next outgoing packet. Closing a TCP server closes streams accepted by it.
- Joystick buttons start at one. SDL supplies device-specific axes and hats. DirectInput mode switching is unavailable.
- Terrain uses byte heights, tiled edges and bilinear queries in world space. The renderer approximates detail with a uniform triangle budget and optional blended samples. Both modification modes update the local patch immediately. The original camera-dependent terrain refinement is still missing.
- MD2 animation interpolates vertex positions and recomputes surface normals. Embedded skin selection and the original normal lookup table remain unsupported.
- `Load3DSound` uses the same clip formats as `LoadSound`. `EmitSound` follows entities on `UpdateWorld`. The music adapter loads a decoded clip in memory. Movie handles support independent playback and scaled drawing of video frames without an audio track.
- `Write` draws into the selected graphics buffer and `Input` presents the editing line via the back buffer.
- `FrontBuffer`, `CreateMirror`, sphere and cube map textures (flags 64 and 128), `TextureBlend` 4 (DOT3) and the `BSPLighting`/`BSPAmbientLight` lighting modes work as with Direct3D 11. Cube maps keep six ordinary face textures and copy a changed face into the cube before the next draw that samples it. 2D blits are clipped to the `Viewport` rectangle in floating point before they reach the device. `VWait` returns immediately because presentation already waits for vertical sync.

The graphics provider reports a 32-bit color buffer. `SaveImage` and `SaveBuffer` write 24-bit BMP files without alpha. Use `LockBuffer` and the fast pixel commands for repeated reads to avoid synchronizing the GPU on each pixel.

On a Radeon RX 6600 with RADV under a nested Gamescope X11 session, the game reached the menu, generated a map, drew the first room and HUD, responded to camera and movement input, saved with F5 and restored that save from the pause menu. These checks used the dummy audio driver. A second run with startup videos enabled decoded both AVI clips and produced non-silent samples through the SDL disk driver. Physical audio playback and a full playthrough remain unverified. This provider supports a single window and a single active camera. Exclusive fullscreen, arbitrary Win32 user libraries and rendering a 3D world directly into an image buffer remain outside the tested implementation. VRAM reporting currently reads Linux DRM memory counters when available. The built-in FPS display is not a benchmark.
