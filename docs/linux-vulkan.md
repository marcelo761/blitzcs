# Linux x64 Vulkan provider

BlitzCS compiles BASIC to a .NET 10 assembly and packages a self-contained Linux x64 ELF host. Blitz3DCS uses the Vulkan backend of SDL GPU for rendering. It requests Vulkan explicitly, logs the device name on startup and has no OpenGL, Direct3D or Wine fallback. A software Vulkan driver can still be selected by the system.

## Build

Run the following from the repository root on Linux x86-64. The build uses .NET SDK 10, Python 3, g++ with C++17, libshaderc_shared.so.1, SDL3 3.4.20 and SDL3_ttf 3.2. The script downloads the pinned SDL headers with curl and checks their SHA-256 before extraction. Set SDL3_INCLUDE to the directory containing SDL3/SDL_gpu.h to use local headers instead. The managed projects require NuGet packages on the first build.

```bash
bash scripts/build-vulkan.sh
bash scripts/test-vulkan.sh
```

Run the pixel test on a graphical display. It compiles [a small BASIC program](../samples/ModernRuntime/vulkan-smoke.bb), creates a Vulkan device, checks a texture clear, nested pixel locks, GPU copies, a textured cube, 2D overlay and readback with multisampling off and on. A successful run prints `Vulkan pixel checks passed`.

To compile another program after building the provider, use the general catalog.

```bash
out="$PWD/artifacts/vulkan"
"$out/bin/BlitzCS.CLI/release/BlitzCS.CLI" build samples/ModernRuntime/cube.bb \
    --target linux-x64 --externals "$out/catalog/runtime.json" -o "$out/cube"
"$out/cube/cube"
```

The build selects the graphics adapter with `BlitzVulkan=true` and keeps its outputs under `artifacts/vulkan`. The normal Windows build continues to select Direct3D 11. The Linux catalog includes the native libblitzvk.so and the compiler follows the managed references. The shared graphics command adapter still has Windows in its assembly name and uses several historical D3D11 data type names. It sends geometry to VulkanRenderer in the Vulkan assembly. SDL handles the swapchain, memory transfers and synchronization. Shaderc compiles the shaders during the build.

## SCP: Containment Breach 1.3.11

Provide an original game tree containing Main.bb, its includes and the matching assets. Use a fresh output directory.

```bash
bash scripts/build-scpcb-vulkan.sh /path/to/scpcb-master "$HOME/Games/SCP-CB-Vulkan"
"$HOME/Games/SCP-CB-Vulkan/Jogar.sh"
```

The game uses a separate catalog to avoid collisions with three functions declared in its sources. The script copies the assets, credits, maps and a local options file. It disables the launcher, startup videos, automatic update check and fullscreen modes in the package. The launcher selects X11 when DISPLAY is set unless SDL_VIDEO_DRIVER is supplied. Saves go in the package's Saves folder. Keep the directory together and writable. Main.bb checks the sizes of fmod.dll and zlibwapi.dll on startup, so the original files are copied. Linux uses managed compression and the SDL3 audio implementation with libsndfile.

Runtime dependencies include a Vulkan driver, SDL3, SDL3_ttf and libsndfile.so.1. Constant-rate movie playback uses ffmpeg and ffprobe if enabled. No separate .NET installation is required.

## Verification and limits

On a Radeon RX 6600 with RADV under a nested Gamescope X11 session, the game reached the menu, generated a map, drew the first room and HUD, responded to camera and movement input, saved with F5 and restored that save from the pause menu. These checks used the dummy audio driver. A second run with startup videos enabled decoded both AVI clips and produced non-silent samples through the SDL disk driver. Physical audio playback and a full playthrough remain unverified. This provider supports a single window and a single active camera. Exclusive fullscreen, arbitrary Win32 user libraries, cube textures and rendering a 3D world directly into an image buffer remain outside the tested implementation. VRAM reporting currently reads Linux DRM memory counters when available. The built-in FPS display is not a benchmark.
