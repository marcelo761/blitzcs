# Vulkan renderer (Windows) — Maturity criteria

Component: `src/Blitz3DCS.Graphics.Vulkan` (managed adapter + `native/gpu.cpp` and SPIR-V shaders), tested on Windows 11 x64 against the Direct3D 11 reference renderer (`src/Blitz3DCS.Graphics.D3D11`).

Baseline score at branch start (`mat/vulkan`, commit `3cc29b5`): **90%**.
Hardware under test: Windows 11, AMD Radeon RX 6600, Vulkan SDK `1.4.370.0`, .NET 10 SDK.

> Note: Linux compatibility is out of scope for this branch. The deprecated BCSBRE / `BlitzCS.BinaryCompiler*` projects are out of scope.

## Objective criteria for 100% maturity on Windows

Each criterion below is verified by an automated test or reproducible command. Results, measurements, and fixing commits are recorded in this document as they complete.

| ID | Criterion | Verification | Status |
|---|---|---|---|
| VK-01 | **Vulkan validation + synchronization validation clean**: `VK_LAYER_KHRONOS_validation` with `VK_VALIDATION_FEATURE_ENABLE_SYNCHRONIZATION_VALIDATION_EXT` enabled programmatically when `BLITZCS_VK_DEBUG=1` across all Vulkan tests, reporting **0 errors**, **0 warnings**, and **0 live Vulkan objects** on shutdown (`vk_close`). | `tests/Blitz3DCS.Graphics.Vulkan.Tests` + `tests/Blitz3DCS.Engine.Windows.Tests` (`BlitzVulkan=true`) with `BLITZCS_VK_DEBUG=1` and `BLITZCS_VK_VALIDATION_STRICT=1` | pass |
| VK-02 | **Image parity vs Direct3D 11 across >= 60 scenes**: Automated suite covering all Blitz3D 2D and 3D features — fog (including negative fog start, `FX_NOFOG`, degenerate range), lights (ambient, directional, point, spot, attenuation, specular/shininess, 8-light limit, `FX_CONDLIGHT`), EntityFX (fullbright, vertex color, flat shading, no-fog, two-sided, vertex alpha, emissive, combinations), entity blends (replace/alpha/multiply/additive), textures (`TextureBlend` 0–6 incl. DOT3 & multiply2x, clamp U/V/UV, wrap, alpha-from-colour, masked, mipmaps, LOD bias, UV transforms, 2nd UV set), multitexture (2–8 stages), cube maps (all `CubeMode` values + face updates), sphere maps, sprites (all view modes, rotation, scaling, alpha), terrain, mirrors (`FlippedWinding`), `LockBuffer`/`WritePixelFast`/`ReadPixelFast`, `CopyRect`/self-copy, `FrontBuffer`, fonts/`Text` (normal & AA), viewport/clipping (`Viewport`, `CameraViewport`), render targets with/without depth, MSAA on/off, wireframe, and alpha particles. Max channel delta within documented threshold (target: <= 2/255 per channel, RMS <= 0.5/255, exact 0 on deterministic scenes); every real divergence fixed. | `tools/vulkan_parity/` (separate from D3D11 agent's `tests/RenderParity/` and `tools/render_parity.py`) | fail |
| VK-03 | **SCP:CB "red dots" and "smoke rooms" root-cause investigation & regression tests**: Reproducible scenes testing probable causes (alpha-blended particles/sprites, mipmap generation over non-premultiplied/masked/alpha-from-colour textures, transparency draw order, subrect uploads, dynamic mesh streaming, UV clamping/wrapping edge bleed, `BLITZCS_VK_NOMIP` comparison, `TextureLodBias`, and high-churn sprite/pivot creation & freeing with `UpdateWorld`/`RenderWorld`). Root causes fixed if found, or explicitly proven clean with automated assertions and frame-time measurements in smoke-room workload. | Dedicated tests in `tests/Blitz3DCS.Graphics.Vulkan.Tests` and `tools/vulkan_parity/` | depends on user |
| VK-04 | **Performance: Vulkan >= Direct3D 11 in all 3 benchmark scenarios** (single cube `Flip 0`, 800 unique cubes with own meshes/textures, 800 `CopyEntity` copies of one mesh, plus smoke-room particle benchmark tracking). Reproducible benchmark scripts in `benchmarks/` (or `tools/vulkan_parity/` invoking shared scenes), measured in Release at 1280×720 across multiple runs, medians and ranges recorded. | Reproducible benchmark runs comparing D3D11 vs Vulkan | fail |
| VK-05 | **Lifecycle & presentation robustness**: Window resize, minimize/restore (0×0 extent without crashing, hanging, or validation error), fullscreen enter/exit, display mode switch, swapchain out-of-date/suboptimal recreation, `Flip 0` and `Flip 1` switching, MSAA toggle preserving backbuffer, device-lost detection (`vk_device_lost` / `IsDeviceLost`), cross-thread/disposed/validation guards, and **0 leaked Vulkan objects** across repeated open/close cycles under validation layer. | Automated robustness tests in `tests/Blitz3DCS.Graphics.Vulkan.Tests` | depends on user |
| VK-06 | **Known code gaps closed**: Fix concrete divergences found during code audit: (a) negative `FogStart` in `mesh.frag`/`VulkanRenderer.cs`; (b) `FX_NOFOG` and `layers[0].Texture is not null` masked guard in `VulkanRenderer.cs`; (c) `safeNormalize` and VS specular saturation in `mesh.vert`, `FX_EMISSIVE` clamp; (d) `QueryVideoMemory()` on Windows (stop reading `/sys/class/drm`, query Vulkan heap/budget properly); (e) `TextureLodBias`, `SetSceneLighting`, `DrawMesh`, `DrawTextureRegions` source-rect clipping & validation parity with D3D11; (f) `vk_update` streaming null-pointer `memcpy` safety; (g) `vk_present` minimized swapchain guard; (h) `vk_validation_counts()` + programmatic sync validation. | Code changes + unit/GPU tests | pass |
| VK-07 | **Full relevant test suites green**: `Blitz3DCS.Graphics.Vulkan.Tests` and `Blitz3DCS.Engine.Windows.Tests` (both Vulkan and D3D11 builds, with GPU smoke env vars enabled) pass with 0 failures and no regressions vs `main`. | `dotnet test` output recorded below | fail |

## Audit findings at baseline (`3cc29b5`)

Identified by inspecting `src/Blitz3DCS.Graphics.Vulkan/VulkanRenderer.cs`, `native/gpu.cpp`, `native/mesh.vert`, `native/mesh.frag`, `native/blit.vert`, `native/blit.frag`, and comparing against `src/Blitz3DCS.Graphics.D3D11/`:

1. **Sync validation not enabled programmatically**: `gpu.cpp` enables `VK_LAYER_KHRONOS_validation` when `BLITZCS_VK_DEBUG=1`, without attaching `VkValidationFeaturesEXT` (`VK_VALIDATION_FEATURE_ENABLE_SYNCHRONIZATION_VALIDATION_EXT`). Also no message counters exist to assert 0 errors/0 warnings programmatically.
2. **Negative fog start silently disables fog**: `mesh.frag` checks `if(fog.w>=0)` and `VulkanRenderer.cs` sends `fog?.Start ?? -1`. D3D11 uses a dedicated enable flag (`FogParameters.z`), allowing negative `FogStart`.
3. **`DrawMesh` guards diverge from D3D11**: `VulkanRenderer.cs` does not clear fog when `(state.Effects & 8) != 0` (`FX_NOFOG`), sets `mask >= 0` even when `layers[0].Texture` is null, and lacks D3D11's validation for `SupportedEffects`, `color` bounds, `worldView` for fog, `CoordinateSet`, `Blend`, and `BumpMatrix`.
4. **`mesh.vert` NaN / specular interpolation / emissive clamp**: `normalize()` is called directly on `normalMatrix * normal`, `v`, and `v + normalize(eye - p)` (can produce NaN for degenerate vectors); `specular` is clamped only in `mesh.frag` after interpolation rather than per-vertex as in D3D11; `FX_EMISSIVE` uses `min(..., 1)` instead of `clamp(..., 0, 1)`.
5. **`QueryVideoMemory()` reads Linux sysfs on Windows**: `VulkanRenderer.cs` calls `Directory.EnumerateDirectories("/sys/class/drm", "card*")`, which throws `DirectoryNotFoundException` on Windows instead of querying Vulkan device memory.
6. **`IsDeviceLost` hardcoded `false`**: `vk_error` surfaces errors as exceptions, but `VK_ERROR_DEVICE_LOST` does not flip `IsDeviceLost` to `true` (`GraphicsLost()` always returns 0).
7. **`TextureLodBias` unvalidated**: Unlike D3D11 (`[-16, 16)` finite check), Vulkan accepts any float including `NaN`/`Infinity`.
8. **`DrawTextureRegions` missing source-rect clipping & validation**: Does not validate positive `SourceWidth`/`SourceHeight`, finite positive destination dimensions, or clip `SourceX`/`SourceY` outside `[0, source.Width)` / `[0, source.Height)`.
9. **`SetSceneLighting` missing validation**: Does not validate ambient in `[0, 1]`, finite `eye`, `lights.Length <= 8`, or `light.Type` in `1..3`.
10. **Minimized window swapchain hazard**: `createSwapchain()` returns early when `extent.width == 0 || extent.height == 0` leaving `c.swapchain` intact and `c.swapDirty = true`, so `vk_present` still calls `vkAcquireNextImageKHR` on the old swapchain (and can block indefinitely on `Flip 1`).
11. **Streaming `vk_update` UB on partial updates**: When `m->streaming` is true, `memcpy` is called on `v`/`i` even if `nv == 0 && v == nullptr` or `ni == 0 && i == nullptr`.
12. **Single-cube `Flip 0` benchmark gap**: `docs/linux-vulkan.md` records Vulkan 191 ms vs D3D11 138 ms (38% slower) on the single-cube `Flip 0` benchmark, while faster on the two 800-cube scenes (645 vs 844 ms and 579 vs 615 ms).
13. **SCP:CB red dots & smoke rooms unverified**: README notes both were not rechecked after the December 20 rewrite and engine `FreeEntity` fix.
14. **Present semaphore reuse check**: Needs verification under `VK_VALIDATION_FEATURE_ENABLE_SYNCHRONIZATION_VALIDATION_EXT` for `Flip 1` (`c.rendered[index]`).
15. **No `WaitForVerticalBlank` implementation**: `WaitForVerticalBlank()` is currently an empty method.

## Evidence & measurements

Run these commands from an x64 Visual Studio Developer PowerShell with Node.js 20 or later. The worktree build uses the SDL headers, import libraries and runtime DLLs under `artifacts/native`. The repository's `src/Blitz3DCS.Graphics.Vulkan/native/build-windows.cmd` also supports unpacked SDL VC development packages.

```powershell
$env:VULKAN_SDK = 'C:\VulkanSDK\1.4.370.0'
$env:VK_LAYER_PATH = "$env:VULKAN_SDK\Bin"
$env:BLITZCS_RUN_D3D11_SMOKE = '1'
$env:BLITZCS_RUN_VK_TESTS = '1'
$env:BLITZCS_VK_DEBUG = '1'
$env:BLITZCS_VK_VALIDATION_STRICT = '1'
.\tools\vulkan_parity\build-native.ps1
$env:Path = "$(Resolve-Path artifacts/native/vkbuild);$(Resolve-Path artifacts/native/vkdev);$(Resolve-Path artifacts/native/sdl3/win-x64);$env:Path"
dotnet test tests/Blitz3DCS.Graphics.Vulkan.Tests -c Release -m:2 -p:NuGetAudit=false --artifacts-path artifacts/provider-check --blame-hang --blame-hang-timeout 45s --blame-hang-dump-type none
dotnet test tests/Blitz3DCS.Engine.Windows.Tests -c Release -m:2 -p:NuGetAudit=false -p:BlitzVulkan=true --artifacts-path artifacts/engine-vk-check --blame-hang --blame-hang-timeout 120s --blame-hang-dump-type none
dotnet test tests/Blitz3DCS.Engine.Windows.Tests -c Release -m:2 -p:NuGetAudit=false --artifacts-path artifacts/engine-d3d-check --blame-hang --blame-hang-timeout 120s --blame-hang-dump-type none
node tools/vulkan_parity/compare.mjs
node tools/vulkan_parity/compare.mjs --skip-build --filter scpcb_ --vk-no-mip
node tools/vulkan_parity/compare.mjs --skip-build --bench --rounds 3
```

The image gate compares RGB at 128×128. Clear, locked writes and copies must match exactly. The other scenes must stay at or below 2 units maximum channel difference and 0.5 units RMS across RGB channels. The provider render-target blend test checks alpha independently. The `--vk-no-mip` run intentionally changes sampling and measures how that changes the comparison. Benchmark samples are wall-clock milliseconds for the second 600-frame pass at 1280×720. Lower is faster. `Flip 0` runs the app without display pacing, so the times measure the app frame loop and can include frames the compositor never displays.

### Vulkan validation and lifecycle

The provider suite asserts synchronization validation mode 2 and zero validation errors or warnings after each device shutdown. The repeated lifecycle test created and destroyed 10 devices, including textures, depth targets, cubemaps and both presentation modes. The resize test matched the Vulkan swapchain extent against SDL pixel dimensions at 480×320, 200×150 and 320×240, after restore and in desktop fullscreen. It also presented 10 times while minimized. Exclusive fullscreen failed before its extent assertion because SDL's `ChangeDisplaySettingsEx` call was rejected.

The contract and image checks cover finite material and light inputs, a missing masked texture, a negative fog start, `FX_NOFOG`, degenerate normals, render-target blend alpha, clipped blits, positive device-local memory, paced vertical blank, and vertex/index-only updates on a streaming mesh. Vulkan device loss is tracked when the driver returns `VK_ERROR_DEVICE_LOST`. No device-loss event occurred in these runs.

| Suite | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| Graphics.Vulkan (strict synchronization validation) | 15 | 1 | 0 |
| Engine.Windows with Vulkan (strict synchronization validation) | 324 | 1 | 0 |
| Engine.Windows with Direct3D 11 | 324 | 1 | 0 |

The final suite logs are `artifacts/provider-final.log`, `artifacts/engine-vk-final.log` and `artifacts/engine-d3d-check.log`. The only failure in each is exclusive display-mode selection. The Direct3D 11 engine build uses the unchanged reference at the branch baseline and reproduces the same SDL failure. The historical Vulkan checkpoint reported 325 passes in its test session.

### VK-02/VK-03 image results

`compare.mjs` measured 70/72 within the declared limits, 65 exact, and zero validation errors or warnings. The final Vulkan run used the freshly captured Direct3D 11 manifest from the same worktree. Raw frames and the JSON report are under `artifacts/vulkan-parity`.

| Scene above the limit | Maximum channel delta | RMS | Pixels with delta above 2 |
| --- | ---: | ---: | ---: |
| 26 Wireframe | 230 | 14.839 | 112 |
| 43 Mipmap distance | 11 | 1.076 | 1320 |

In the wireframe capture Vulkan colored 307 pixels and Direct3D 11 colored 419. The same 112 pixels differed after trying Vulkan line-rasterization modes. An explicit fine-derivative LOD calculation increased scene 43 to a maximum delta of 27 and RMS of 3.287. The experiments were reverted. The parity gate continues to report both differences.

Reproduce each difference with `node tools/vulkan_parity/compare.mjs --skip-build --filter wireframe` or `node tools/vulkan_parity/compare.mjs --skip-build --filter mipmap_distance`.

With normal mip sampling, all four synthetic red-dot and smoke scenes pass (maximum deltas 1, 2, 2, and 0 for scenes 69–72 respectively). Disabling mips on the Vulkan side alone changes scenes 69–71 to maximum deltas of 242, 12, and 10. The provider also checks pixels after 200 short-lived alpha draws on a texture with a subrect update. These measurements verify the synthetic cases. The cause of the marks originally seen in SCP:CB remains unverified.

### VK-04 benchmark results

Three paired Release runs of the final build alternated backend order on the RX 6600. `artifacts/vulkan-parity/benchmark-samples.json` contains the raw samples. The median is followed by the minimum and maximum in milliseconds.

| Scene | D3D11 ms | Vulkan ms | Gate |
| --- | ---: | ---: | --- |
| Single cube, Flip 0 | 72.4 (67.3–98.7) | 71.4 (66.7–87.9) | pass |
| 800 unique cubes | 2116.1 (1457.5–3371.5) | 1426.6 (831.5–2030.9) | pass |
| 800 CopyEntity instances | 689.1 (624.6–1348.0) | 903.8 (813.9–1078.5) | fail |
| Smoke workload with 900 sprites and 20 replacements per frame | 993.0 (974.2–1907.1) | 1346.0 (1257.8–1470.6) | diagnostic |

The trace in `artifacts/benchmark-final-trace.log` shows 800 copies rendered by one indexed draw per frame, with 800 instances. Unused texture stages and texture-coordinate generators skip shader work. A draft run on the same shared machine measured substantially higher and more variable per-pass times. A controlled Vulkan baseline is still needed to quantify the effect of the provider changes.

The criteria were committed previously as `489b5fd` (`Document Vulkan Windows maturity criteria`). The provider fixes for VK-01 and VK-04 through VK-06 are in the proposed `Harden Vulkan rendering and presentation on Windows` commit. The verification for all seven criteria is in `Add Windows Vulkan parity and lifecycle tests` and the measured results are in `Record Windows Vulkan validation and benchmark results`. This sandbox session left the patch unstaged.

## Depende do usuário

On a machine with SCP:CB 1.3.11 assets and a real display, package the Vulkan edition from a temporary copy of the game. Use the same save and position for the two renderers. Load a room where the red specks were previously visible, then enter a smoke-filled room, walk through it and turn the camera through the overlapping sprites. Capture each renderer's frame and record the room, save seed, GPU, and whether the red marks persist or smoke flashes or disappears. The synthetic scenes exercise texture and blending paths independently of that save and asset set.

On the physical Windows console, rerun the provider's `Exclusive_display_mode_switch_recreates_the_swapchain` test with `BLITZCS_VK_VALIDATION_STRICT=1` and the SDK validation layer available. SDL could enumerate a mode in the test session, then Windows rejected the mode change with `DISP_CHANGE_FAILED`. This happens before the Vulkan presentation path can be checked. Borderless desktop fullscreen is covered separately.
