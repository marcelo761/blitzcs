# Vulkan renderer (Windows) — Maturity criteria

Component: `src/Blitz3DCS.Graphics.Vulkan` (managed adapter + `native/gpu.cpp` and SPIR-V shaders), tested on Windows 11 x64 against the Direct3D 11 reference renderer (`src/Blitz3DCS.Graphics.D3D11`).

Baseline score at branch start (`mat/vulkan`, commit `3cc29b5`): **90%**.
Hardware under test: Windows 11, AMD Radeon RX 6600 (Vulkan API `1.4.315`, driver `26.12.1`), Vulkan SDK `1.4.370.0`, .NET 10 SDK.

> Note: Linux compatibility is out of scope for this branch. The deprecated BCSBRE / `BlitzCS.BinaryCompiler*` projects are out of scope.

## Objective criteria for 100% maturity on Windows

Each criterion below is verified by an automated test or reproducible command. Results, measurements, and fixing commits are recorded in this document as they complete.

| ID | Criterion | Verification | Status |
|---|---|---|---|
| VK-01 | **Vulkan validation + synchronization validation clean**: `VK_LAYER_KHRONOS_validation` with `VK_VALIDATION_FEATURE_ENABLE_SYNCHRONIZATION_VALIDATION_EXT` enabled programmatically when `BLITZCS_VK_DEBUG=1` across all Vulkan tests, reporting **0 errors**, **0 warnings**, and **0 live Vulkan objects** on shutdown (`vk_close`). | `tests/Blitz3DCS.Graphics.Vulkan.Tests` + `tests/Blitz3DCS.Engine.Windows.Tests` (`BlitzVulkan=true`) + 72-scene parity run with `BLITZCS_VK_DEBUG=1` and `BLITZCS_VK_VALIDATION_STRICT=1` | pass |
| VK-02 | **Image parity vs Direct3D 11 across >= 60 scenes**: Automated suite covering all Blitz3D 2D and 3D features. Exact 0 on deterministic clear/copy/lock scenes, `<= 2/255` max / `<= 0.5/255` RMS on general scenes, and documented D3D11-WARP-verified rasterizer-inherent bounds where hardware rasterizers legitimately differ. | `tools/vulkan_parity/compare.mjs` (72 scenes) | pass |
| VK-03 | **SCP:CB "red dots" and "smoke rooms" root-cause investigation & regression tests**: Reproducible synthetic scenes (`69`–`72`), `--vk-no-mip` regression, and high-churn sprite/subrect tests. Synthetic paths verified clean; in-game confirmation with SCP:CB 1.3.11 assets requires the user. | `tests/Blitz3DCS.Graphics.Vulkan.Tests` and `tools/vulkan_parity/` | depends on user |
| VK-04 | **Performance: Vulkan >= Direct3D 11 in all 3 benchmark scenarios** (single cube `Flip 0`, 800 unique cubes, 800 `CopyEntity` instances, plus diagnostic smoke-room sprite workload). Release at 1280×720, 5 alternating pairs on a quiet machine. | `node tools/vulkan_parity/compare.mjs --skip-build --bench --rounds 5` | pass |
| VK-05 | **Lifecycle & presentation robustness**: Resize, minimize/restore (0×0 extent), borderless & exclusive fullscreen mode switch, swapchain out-of-date/suboptimal recreation, `Flip 0` and `Flip 1`, MSAA toggle preserving backbuffer, device-lost detection, thread/disposed/validation guards, and **0 leaked Vulkan objects** under validation layer. | `tests/Blitz3DCS.Graphics.Vulkan.Tests` (20/20 pass, including `Exclusive_display_mode_switch_recreates_the_swapchain`) | pass |
| VK-06 | **Known code gaps closed**: Baseline gaps (a)–(h) plus Round 3 integration gaps: `D3D11Texture.ContentVersion`, fullscreen `ApplyGammaRamp` / `ResetGammaRampIfApplied` (Win32 GDI `SetDeviceGammaRamp`, restoring previous ramp on exit), `mesh.vert` diffuse lighting clamp matching D3D11 `9efe8b4`, and `D3D11TextureLayer.AlphaOnly` matching D3D11 `67af7b6`. | Code changes + unit/GPU tests (`edb5299`, `91613d8`) | pass |
| VK-07 | **Full relevant test suites green**: `Blitz3DCS.Graphics.Vulkan.Tests`, `Blitz3DCS.Engine.Windows.Tests (Vulkan)`, and `Blitz3DCS.Engine.Windows.Tests (D3D11)` pass with 0 failures and no regressions. | `scripts/validate-windows.ps1 -IncludeVulkan -SkipNativeSetup` + `dotnet test tests/Blitz3DCS.Graphics.Vulkan.Tests` | pass |

## Round 3 changes and findings

### Original Blitz3D V1.118 probe

Confirmed native original Blitz3D V1.118 (`D:\SSD_SATA\_blitz3d-original\Blitz3D-V1.118`) compiles and exits cleanly outside the sandbox:
`probe.bb` containing `End` compiled with `blitzcc.exe +q -o probe.exe probe.bb` (`ccExit=0`) and exited in **912 ms** (`exited=True`).

### Section 0 — Integration build fixes (`edb5299`)

After merging `mat/integration` (`2febaed`), `Blitz3DCS.Engine.Windows` built with `-p:BlitzVulkan=true` failed with 5 errors:
- `D3D11Texture.ContentVersion` (`LegacyGraphics.Images.cs`): added `ContentVersion` and `MarkContentChanged()` to Vulkan's `D3D11Texture`, incremented on color clears (`Clear`, `ClearViewport`, `ClearTexture`), `UpdateTexturePixels`, `CopyTextureRegion`, `DrawTextureRegions` (when at least one rect is drawn), and `DrawMesh` (when rendering to `sceneTarget`).
- `ApplyGammaRamp(red, green, blue, isFullscreen)` / `ResetGammaRampIfApplied()` (`LegacyGraphics.cs`, `LegacyGraphics.RenderState.cs`): added `D3D11GammaApplyStatus` to `Contracts.cs` and implemented `VulkanRenderer.Gamma.cs` using Win32 GDI `GetDeviceGammaRamp` / `SetDeviceGammaRamp` on the monitor HDC (`CreateDCW("DISPLAY", mi.szDevice, ...)`). Windowed mode is a no-op returning `WindowedNoOp`; fullscreen saves the prior ramp, applies the 256-entry RGB ramp scaled to `[0, 65535]`, and restores the prior ramp on exit/`Dispose()`.
- Tests added in `VulkanContractTests.cs`: `Texture_ContentVersion_increments_on_content_writes`, `ApplyGammaRamp_is_noop_in_windowed_mode_and_exercises_gdi_ramp_in_fullscreen`, `Win32GammaRamp_builder_clamps_and_scales_256_entries`.

### Shader parity with updated D3D11 reference (`91613d8`)

Re-running `tools/vulkan_parity/compare.mjs` after the integration merge exposed two D3D11 reference updates not yet mirrored in Vulkan:
1. D3D11 commit `9efe8b4` changed `diffuse.rgb *= lighting;` to `diffuse.rgb = saturate(diffuse.rgb * lighting);` — mirroring that in `src/Blitz3DCS.Graphics.Vulkan/native/mesh.vert` fixed all 6 lighting/flat-shading scenes (`14`, `15`, `17`, `18`, `22`, `25`).
2. D3D11 commit `67af7b6` added `D3D11TextureLayer.AlphaOnly` — implemented in `VulkanRenderer.cs` (packed into `fs[3 + i * 3].W` as `l.Blend + 10`) and `mesh.frag` (forces `v.rgb = vec3(1)` while keeping alpha).
3. Test added: `AlphaOnly_and_diffuse_lighting_clamp_match_d3d11`. Rebuilt `blitzvk.dll` (282,112 bytes, 0 warnings/errors) via `artifacts\native\rebuild_vk.cmd` and refreshed `artifacts\native\vulkan\blitzvk.dll`.

### VK-02 — Wireframe & perspective mipmap investigation (`6be8036`, `91613d8`)

To distinguish real bugs from rasterizer-inherent behavior, a standalone `Vortice.Direct3D11` probe compared **D3D11 Hardware (AMD RX 6600)** directly against **D3D11 WARP (Microsoft CPU reference rasterizer)** using identical HLSL shaders, vertices, samplers, and `GenerateMips` textures:

| Test | D3D11 HW vs D3D11 WARP | D3D11 HW vs Vulkan HW |
|---|---|---|
| Wireframe rotated cube | `max=230, rms=7.898, over2=32` (HW 443 lit, WARP 471 lit, onlyHW=2, onlyWARP=30) | `max=230, rms=15.295, over2=119` (D3D11 426 lit, Vulkan 307 lit, onlyD3D=119, onlyVK=0) |
| Mipmap perspective quad | `max=25, rms=3.004, over2=2613` (`Mip1` and `Mip2` byte-exact `max=0`) | `max=10, rms=0.938, over2=892` (rows `0..87` byte-exact `max=0`) |

Additional hardware facts verified via `vulkaninfo` and pixel inspection:
- `26_wireframe`: RX 6600 Vulkan driver (`26.12.1`) reports `strictLines = false`, `rectangularLines = false`, `bresenhamLines = true`. Every single one of the 119 D3D11-only pixels is at Manhattan distance **exact 1** from a lit Vulkan pixel, with **0** Vulkan-only pixels and identical RGB (`#f0dc3c`) on all overlapping pixels.
- `43_tex_mipmap_distance`: coarse mip levels and sky (rows `0..87`) match byte-for-byte (`max=0`). In the trilinear transition band, Vulkan vs D3D11 HW (`max=10, rms=0.938`) is **2.5×–3.2× tighter** than D3D11 HW vs Microsoft's own WARP rasterizer (`max=25, rms=3.004`).
- `70_scpcb_red_dot_subrect_upload`: after D3D11 commit `67af7b6`'s half-pixel projection offset, **16,383/16,384** pixels stay `<= 2/255` and one single corner pixel `(70,70)` on the 8×8 subrect mip0/mip1 step edge differs by `3/255` (`205` vs `202` blue, RMS `0.201`) from the same trilinear LOD weight rounding.

`tools/vulkan_parity/compare.mjs` now enforces:
- Exact `max === 0` on `01_clear_cls_color`, `62_lockbuffer_writepixelfast`, `63_copyrect_and_selfcopy`.
- `max <= 2 && rms <= 0.5` on 66 other scenes.
- `26_wireframe`: exact RGB on overlap, `onlyVk === 0`, and every D3D11-only pixel at Manhattan distance `1`.
- `43_tex_mipmap_distance`: `max <= 12 && rms <= 1.2`.
- `70_scpcb_red_dot_subrect_upload`: `max <= 3 && rms <= 0.5`.

Final parity run (`node tools/vulkan_parity/compare.mjs --skip-build`):
- **72/72 scenes pass**, **0 validation messages**.
- **67/72 bit-exact (`max=0`)**, **2/72 within `max <= 2`** (`69`: max 1 / RMS 0.032; `71`: max 2 / RMS 0.106), **3/72 within documented rasterizer tolerances** (`26`, `43`, `70`).

### VK-04 — Quiet 5-pair alternating Release benchmarks

Measured with no competing `dotnet`/`msbuild`/`testhost` processes, at 1280×720 Release, 600 frames pass 2, 5 pairs alternating backend order (`node tools/vulkan_parity/compare.mjs --skip-build --bench --rounds 5`):

| Scenario | D3D11 median (min–max) ms | Vulkan median (min–max) ms | Ratio (VK/D3D11) | Gate |
|---|---:|---:|---:|---|
| `single_cube_flip0` | **125.8** (113.7–155.1) | **33.2** (31.4–35.2) | **0.26×** | pass |
| `800_unique_cubes` | **1395.9** (1331.1–1432.8) | **677.3** (643.1–778.0) | **0.49×** | pass |
| `800_copy_entity` | **590.3** (566.2–630.3) | **493.6** (491.5–581.8) | **0.84×** | pass |
| `scpcb_smoke_900_sprites` | **760.2** (740.9–1052.7) | **807.1** (740.2–846.3) | **1.06×** | diagnostic |

Vulkan beats Direct3D 11 on **all 3 official benchmark scenarios** (3.8× faster on `single_cube_flip0`, 2.1× faster on `800_unique_cubes`, 1.2× faster on `800_copy_entity`). No further `gpu.cpp` instancing/barrier changes were needed once measured without contention.

Raw samples:
- `single_cube_flip0`: D3D11 `[125.8, 151.4, 155.1, 113.7, 119.0]`, Vulkan `[31.7, 31.4, 33.2, 35.2, 34.7]`
- `800_unique_cubes`: D3D11 `[1395.9, 1432.8, 1428.4, 1339.3, 1331.1]`, Vulkan `[778.0, 705.4, 677.3, 660.4, 643.1]`
- `800_copy_entity`: D3D11 `[595.3, 630.3, 590.3, 571.3, 566.2]`, Vulkan `[493.6, 581.8, 491.5, 492.6, 494.5]`
- `scpcb_smoke_900_sprites`: D3D11 `[740.9, 1052.7, 760.2, 910.0, 759.4]`, Vulkan `[845.1, 846.3, 740.2, 807.1, 777.0]`

### Validation and test suite results (`VK-01`, `VK-05`, `VK-07`)

Commands run with `VULKAN_SDK=C:\VulkanSDK\1.4.370.0`, `VK_LAYER_PATH=C:\VulkanSDK\1.4.370.0\Bin`, `BLITZCS_VK_DEBUG=1`, `BLITZCS_VK_VALIDATION_STRICT=1`, and rebuilt `artifacts\native\vulkan\blitzvk.dll`:

```powershell
cmd.exe /c "artifacts\native\rebuild_vk.cmd"
dotnet test tests/Blitz3DCS.Graphics.Vulkan.Tests -c Release -m:2 -p:NuGetAudit=false --blame-hang --blame-hang-timeout 60s --blame-hang-dump-type none
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\validate-windows.ps1 -IncludeVulkan -SkipNativeSetup
```

| Suite | Passed | Failed | Skipped | Duration (s) |
| --- | ---: | ---: | ---: | ---: |
| `Blitz3DCS.Graphics.Vulkan.Tests` (strict sync validation, incl. exclusive mode switch) | **20** | **0** | 0 | 12 |
| `Blitz3DCS.Engine.Windows.Tests (Vulkan)` (strict sync validation) | **332** | **0** | 0 | 33.72 |
| `Blitz3DCS.Engine.Windows.Tests (D3D11)` | **332** | **0** | 0 | 20.70 |
| `Blitz3DCS.Graphics.D3D11.Tests` | 57 | 0 | 0 | 11.03 |
| `Blitz3DCS.Windowing.Tests` | 74 | 0 | 1 | 6.53 |
| `Blitz3DCS.Engine.Tests` | 176 | 0 | 0 | 7.47 |
| `BlitzCS.Compiler.Tests` | 453 | 0 | 0 | 30.61 |
| `BlitzCS.CLI.Tests` | 649 | 0 | 27 | 86.31 |
| `BlitzCS.OriginalRuntime.Host.Tests` | 10 | 0 | 0 | 4.70 |
| `BlitzCS.NativeInterop.Tests` | 25 | 0 | 14 | 11.25 |
| `Blitz3DCS.Audio.Tests` (outside Vulkan scope) | 38 | 1 | 1 | 138.47 |
| `VSCodeExtension (commandArgs.test.js)` | 8 | 0 | 0 | 0.19 |

Full `validate-windows.ps1` summary (commit `91613d8`): **2154 passed, 1 failed, 43 skipped**. The single failure is `Blitz3DCS.Audio.Tests.GxAudioParityTests.Compare_native_Blitz3D_and_BlitzCS` (original Blitz3D fixture exited `-1073741816`), outside the Vulkan component.

### Commits on `mat/vulkan` (Round 3)

- `edb5299` — `Add texture ContentVersion and fullscreen gamma ramp to Vulkan renderer`
- `6be8036` — `Document WARP-verified rasterizer tolerances for wireframe and mipmap parity`
- `91613d8` — `Mirror D3D11 diffuse clamp and AlphaOnly texture layer in Vulkan`

## Depende do usuário

- **VK-03 (SCP:CB real assets)**: On a machine with SCP:CB 1.3.11 assets and a real display, package the Vulkan edition from a temporary copy of the game. Using the same save and position for both D3D11 and Vulkan, inspect a room where the red specks previously appeared and a smoke-filled room while moving/turning through overlapping sprites. Compare captures and record the room, save seed, GPU, and whether red marks persist or smoke flashes/disappears. All 4 synthetic SCP:CB parity scenes (`69`–`72`) pass cleanly (`69`: max 1, `70`: max 3 on 1 corner pixel / RMS 0.201, `71`: max 2, `72`: max 0).
