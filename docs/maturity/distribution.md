# Distribution and automation — Maturity criteria (Windows)

Component: **Distribution and automation** (baseline: 75% at `3cc29b5`).
Branch: `mat/distribution`.

This document defines objective, test-verifiable criteria for 100% maturity of
BlitzCS distribution and automation on Windows. Items that cannot be executed
automatically in this environment (remote pushes, GitHub Releases, paid
code-signing certificates, physical self-hosted GPU runners, winget PR
submission) are listed explicitly under **Depende do usuário**.

Linux distribution/CI work is out of scope except preserving the validity of
the existing cross-platform `.github/workflows/managed.yml`. The deprecated
BCSBRE / `BlitzCS.BinaryCompiler*` projects are out of scope.

## Gaps found and resolved

1. **No single product version source**: no `.csproj` or `Directory.Build.props` sets `<Version>`/`<VersionPrefix>`, so assemblies and the `BlitzCS.Tool` NuGet package default to `1.0.0` while `tools/VSCodeExtension/package.json` is `0.1.0` and the git tag is `v0.1.0-preview`. Fixed in `8ce0ea3`.
2. **No `blitzcs --version` command**: `CliApplication.Run` rejected `--version` with exit code 2. Fixed in `16b8228`.
3. **No `CHANGELOG.md`**: added in `8ce0ea3` (Keep a Changelog 1.1.0).
4. **No release workflow or unified local release script**: added `.github/workflows/release.yml` and `scripts/release.ps1` producing the `win-x64` CLI zip (with bundled Win32/Win64 SDK-free toolchain), `.vsix` (D3D11 + Vulkan), `BlitzCS.Tool.<version>.nupkg`, CycloneDX 1.5 SBOM, winget 1.6.0 manifests, and `SHA256SUMS.txt`.
5. **No Authenticode signing step/script**: added `scripts/sign-artifacts.ps1` (integrated into `release.ps1` and `tools/VSCodeExtension/package.ps1`, signing `BlitzCS.CLI.exe`, `BlitzCS*.dll`, `Blitz3DCS*.dll`, and `blitzvk.dll`).
6. **No GPU CI workflow and no unified Windows validation matrix script**: added `.github/workflows/gpu.yml` and `scripts/validate-windows.ps1`; fixed stale `libsndfile` prerequisite check in `scripts/test-windows-smokes.ps1`.
7. **No portable install/uninstall scripts or winget manifest generator**: added `scripts/install.ps1`, `scripts/uninstall.ps1`, and `scripts/generate-winget-manifest.ps1`.
8. **No SBOM generation**: added `scripts/generate-sbom.ps1` (now including `blitzvk` and `SDL3_ttf` when Vulkan native bundle is present).
9. **Round 2 review fixes**:
   - **Removed `win-x86` CLI archive and reverted `BLITZCS_HAS_HOSTMODEL`**: the Round 1 `win-x86` CLI build dropped `Microsoft.NET.HostModel` (losing SDK-free `DirectPublisher`). Because the `win-x64` CLI already builds and publishes both Win32 (`0x014C`) and Win64 (`0x8664`) games, `src/BlitzCS.CLI/DirectPublisher.cs` and `src/BlitzCS.CLI/BlitzCS.CLI.csproj` were reverted to `main` (`4d50a4e`), the `win-x86` CLI archive was removed from `scripts/release.ps1`, `.github/workflows/release.yml`, and `CHANGELOG.md`, and the `win-x64` zip now bundles `toolchain/` (`runtime.win-x64`, `host.win-x64`, `runtime.win-x86`, `host.win-x86`, `crossgen2.win-x64`) so Win32 and Win64 publishing works with zero .NET SDK (`0752993`).
   - **Included Windows Vulkan native runtime in the `.vsix` release**: added `scripts/build-vulkan-windows.ps1` (`94bea88`) which fetches pinned `SDL3-devel-3.4.18-VC.zip` and `SDL3_ttf-devel-3.2.2-VC.zip` (SHA-256 verified), builds `blitzvk.dll` with the LunarG Vulkan SDK + MSVC, stages `SDL3_ttf.dll` and `sdl3/win-x64/SDL3.dll`, and writes `manifest.json`. `scripts/release.ps1` and `.github/workflows/release.yml` include `-VulkanNative` by default (`-SkipVulkan` opts out).
   - **Fixed `scripts/validate-windows.ps1` nonzero exit & native setup bug**: switched failure reporting from `exit 1` to `[Environment]::ExitCode = 1; throw ...` so failures exit nonzero across `-File`, `-Command`, and `& { ... }` invocations; added automatic `tools/install_sdl3.py` execution when `SDL3.dll` is missing and fail-fast checks for `native/fmod/win-x64/fmodcore.dll` (and Vulkan natives when enabled); enabled Vulkan suite by default whenever GPU smokes are enabled (disable with `-SkipVulkan`) (`4c45da8`).

Note on existing `.vsix` script: `tools/VSCodeExtension/package.ps1` already existed (`734c4fb`/`a41b6e7`). It is version-checked against `Directory.Build.props`, supports optional `-Sign` (now covering `blitzvk.dll`), and is called by `scripts/release.ps1` with `-VulkanNative`.

## Objective criteria

| # | Criterion | Verification method | Status | Result | Commit |
| --- | --- | --- | --- | --- | --- |
| C1 | **Single product version source & `CHANGELOG.md`**: `Directory.Build.props` defines `<VersionPrefix>` as the single source of truth; `BlitzCS.CLI`, `BlitzCS.Tool`, `tools/VSCodeExtension/package.json`, `package.ps1`, and release artifacts match; `CHANGELOG.md` follows Keep a Changelog 1.1.0. | `scripts/check-version.ps1` (positive + negative mismatch tests); inspect nupkg and VSIX `extension/package.json`. | Pass | `prefix=0.1.0 effective=0.1.0`; `v0.1.0` & `refs/tags/v0.1.0-preview` accepted; `9.9.9` & `v9.9.9` rejected; nupkg and VSIX report `0.1.0`. | `8ce0ea3` |
| C2 | **`blitzcs --version`**: CLI supports `--version` (exit 0, prints version to stdout) and lists it in usage text. | `VersionTests` in `BlitzCS.CLI.Tests` and running packaged `win-x64` `BlitzCS.CLI.exe --version` with SDK hidden. | Pass | `VersionTests` passed in `BlitzCS.CLI.Tests` (621 passed, 0 failed, 27 skipped); packaged `win-x64` EXE printed `0.1.0` (exit 0) without SDK. | `16b8228`, `0752993` |
| C3 | **Release pipeline (`scripts/release.ps1` + `.github/workflows/release.yml`)**: tag-triggered (`v*`) draft GitHub Release workflow and matching local script producing in `artifacts/release/`: `win-x64` CLI zip (no `win-x86` CLI zip, `DirectPublisher` restored to `main` with SDK-free Win32+Win64 toolchain), `.vsix` with Vulkan native runtime, `BlitzCS.Tool.<version>.nupkg`, CycloneDX 1.5 SBOM JSON (with `blitzvk` and `SDL3_ttf`), `SHA256SUMS.txt`, and winget 1.6.0 manifests. | Execute `scripts/release.ps1 -SkipTests`; extract `win-x64` zip and run `--version`, `run`, `build --target Win32`, and `build --target Win64` (plus execute both EXEs) with `PATH` stripped to System32, `DOTNET_ROOT` removed, empty `NUGET_PACKAGES`, and `BLITZCS_PUBLISHER=direct`; extract `.vsix` and verify `runtime-vulkan` contents, `commandArgs.js`, and run `samples/ModernRuntime/vulkan-smoke.bb` without SDK; verify `SHA256SUMS.txt`, SBOM, and `actionlint`. | Pass | Completed in 2m39s (exit 0). No `win-x86` CLI artifact. All 4 SHA-256s verified. SBOM: CycloneDX 1.5, 20 components (`blitzvk=True`, `SDL3_ttf=True`). No-SDK `win-x64` zip: `--version=0.1.0`, `run=42`, `build+exe Win32` (`0x014C`)=`42`, `build+exe Win64` (`0x8664`)=`42`. `.vsix` Vulkan: all 8 required files present, no D3D11 ref in `Win64.json`, `commandArgs` selected `runtime-vulkan/runtime.json`, `vulkan-smoke.bb` exited 0 with `Vulkan pixel checks passed` on AMD Radeon RX 6600. `actionlint`: exit 0. | `4d50a4e`, `94bea88`, `0752993` |
| C4 | **Optional Authenticode signing (`scripts/sign-artifacts.ps1`)**: signs PE files (`.exe`/`.dll`, including `blitzvk.dll`) with `signtool.exe` from `BLITZCS_SIGN_PFX_PATH` or `BLITZCS_SIGN_PFX_BASE64` + `BLITZCS_SIGN_PFX_PASSWORD`; skips with warning when unset; verified via `Get-AuthenticodeSignature`. | Automated test with temporary in-memory self-signed code-signing PFX (Round 1): (a) unset skips with warning (exit 0); (b) `-PfxPath` signs & matches thumbprint; (c) `BLITZCS_SIGN_PFX_BASE64` signs & matches thumbprint; (d) wrong password fails nonzero. | Pass (local self-signed); production cert depends on user | Skip warning exit 0. `signtool.exe` (10.0.26100.0 x64) signed SHA-256; `thumbMatch=True` (`A23C9D7F7817FF4739FB047A8F6CC57C4A87D338`, `Status=UnknownError` expected for untrusted self-signed root). Wrong password failed explicitly. | `cd3ef5c`, `e4a44cd`, `94bea88` |
| C5 | **GPU CI workflow & local Windows validation matrix**: `.github/workflows/gpu.yml` targets `[self-hosted, windows, gpu]`, disabled by default unless `vars.BLITZCS_GPU_CI_ENABLED == 'true'` or manual dispatch; `scripts/validate-windows.ps1` auto-installs missing SDL3 via `tools/install_sdl3.py`, checks FMOD Core, runs all non-BCSBRE Windows suites including D3D11 and Vulkan (default-on with GPU, `-SkipVulkan` opt-out) + VS Code extension tests, writes JSON/Markdown reports, and **exits nonzero** when any suite fails across `-File`, `-Command`, and `& { ... }`. | Validate `gpu.yml` with `actionlint v1.7.12`; run negative exit-code test with a failing mock `dotnet.cmd` on PATH; execute `scripts/validate-windows.ps1 -IncludeVulkan` on AMD Radeon RX 6600. | Pass (local); self-hosted runner depends on user | `actionlint` exit 0. Negative exit-code test: `FileExit=1`, `ScriptblockExit=1`, `allPassed=False`, `failed=9`. Full matrix (`4d50a4e`, Release, D3D11 + Vulkan): **2,063 passed, 0 failed, 42 skipped** (`Blitz3DCS.Engine.Windows.Tests (Vulkan)`: 325/325 passed in 36.29s). | `51b3735`, `4c45da8` |
| C6 | **Portable install/uninstall & winget manifest generator**: `scripts/install.ps1` and `scripts/uninstall.ps1` (bundled inside `win-x64` CLI zip) manage installation, optional user PATH, and `blitzcs-install.json` marker; `scripts/generate-winget-manifest.ps1` emits winget 1.6.0 manifests using the built zip's real SHA-256. | End-to-end test in `%TEMP%` with `-NoPath` (Round 1) + `winget validate --manifest artifacts/release/winget` against Round 2 zip hash. | Pass (local); PR submission depends on user | Installed `0.1.0`, `blitzcs.cmd --version=0.1.0`, `run=42`, PATH helper add/idempotent/remove OK, uninstall removed directory. Round 2 `winget validate` returned `Manifest validation succeeded.` (exit 0). | `a71a2c5`, `0752993` |
| C7 | **Existing CI & test suites green**: `.github/workflows/managed.yml` remains valid; all non-BCSBRE Windows suites (including D3D11, Vulkan, CLI, and VS Code extension) pass with no regressions. | Validate `managed.yml`, `release.yml`, and `gpu.yml` with `actionlint v1.7.12`; run `scripts/validate-windows.ps1 -IncludeVulkan`. | Pass | `actionlint` exit 0 on all 3 workflows. Matrix: **2,063 passed, 0 failed, 42 skipped**. | `4d50a4e`, `4c45da8`, `0752993` |

Note on `.vsix` signing: `signtool.exe` supports PE binaries (`.exe`/`.dll`), not `.vsix` ZIP/OPC containers. Both `scripts/release.ps1` and `tools/VSCodeExtension/package.ps1` Authenticode-sign BlitzCS-authored `.exe`/`.dll` binaries (including `blitzvk.dll`) **before** packing the `.zip` and `.vsix` archives.

## Measurements and test results

### Round 2 release artifacts (`scripts/release.ps1 -SkipTests`, exit 0, 2m39s)

| Artifact | Size | SHA-256 |
| --- | ---: | --- |
| `BlitzCS.Tool.0.1.0.nupkg` | 6.61 MB | `3b94c8485a2f4fc515ec01c33535f669218089afa1737771571dcc6cc590a3e1` |
| `blitzcs-0.1.0-sbom.cdx.json` | 0.02 MB | `4e27911334282b5b8e2352862f9cbcad81c014bc29236c0bab15d317eec71497` |
| `blitzcs-0.1.0-win32-x64.vsix` | 131.07 MB | `6847134168a9bf35f89613d9fc6265545c4ca913f420b1328fc4ef8aae5077dc` |
| `blitzcs-0.1.0-win-x64.zip` | 122.40 MB | `bef20d4ed1d29a6b69d2fb5e655f15966ff0ab17dd27aefb239e71aa67e9a3d3` |
| `SHA256SUMS.txt` | — | Verified all 4 entries |
| `winget/` | 3 YAML files | `winget validate --manifest artifacts/release/winget` → exit 0 |

### SDK-free `win-x64` CLI archive verification

Executed from extracted `blitzcs-0.1.0-win-x64.zip` with `PATH=%SystemRoot%\System32;%SystemRoot%`, `DOTNET_ROOT*` and `BLITZCS_TOOLCHAIN` removed, empty `NUGET_PACKAGES`, and `BLITZCS_PUBLISHER=direct`:

- `BlitzCS.CLI.exe --version` → exit `0`, `0.1.0`
- `BlitzCS.CLI.exe run samples/Hybrid/answer.bb` → exit `0`, `42`
- `BlitzCS.CLI.exe build samples/Hybrid/answer.bb --target Win32` → exit `0`; `answer.exe` PE machine `0x014C` (x86), exit `0`, `42`
- `BlitzCS.CLI.exe build samples/Hybrid/answer.bb --target Win64` → exit `0`; `answer.exe` PE machine `0x8664` (x64), exit `0`, `42`

### `.vsix` Vulkan runtime verification

Extracted `blitzcs-0.1.0-win32-x64.vsix` and verified:

- `extension/cli/runtime-vulkan/` contains `runtime.json`, `Win64.json`, `Win64.scpcb.json`, `blitzvk.dll`, `SDL3_ttf.dll`, `SDL3.dll`, `fmodcore.dll`, and `Blitz3DCS.Graphics.Vulkan.dll`.
- `Win64.json` has zero references to D3D11 assemblies and lists native libraries `blitzvk.dll, SDL3_ttf.dll, SDL3.dll, fmodcore.dll`.
- `commandArgs.js` (`buildArgs('run', 'game.bb', { renderer: 'vulkan', target: 'win64' }, extDir)`) resolves `extension\cli\runtime-vulkan\runtime.json`.
- Running `samples/ModernRuntime/vulkan-smoke.bb` with the extracted `extension/cli/BlitzCS.CLI.exe --externals <ext>/cli/runtime-vulkan/runtime.json --target Win64` (SDK hidden, empty `NUGET_PACKAGES`, `BLITZCS_PUBLISHER=direct`) exited `0` and printed `Vulkan pixel checks passed` (`Blitz3DCS: vulkan / AMD Radeon RX 6600 / 320x240`).

### Windows Vulkan native bundle (`scripts/build-vulkan-windows.ps1`)

Built with `C:\VulkanSDK\1.4.370.0`, MSVC 2022 Build Tools, pinned `SDL3-devel-3.4.18-VC.zip` (`78d84602ae616cfe26b33a73b7d3b9b6b56e8a6650e53d92c9c6ca938f747acd`), and pinned `SDL3_ttf-devel-3.2.2-VC.zip` (`67805c5babfc49ca0c56882dc9b8cabbcdd1e6f9edde10ddac91ddb38f3afb8c`):

- `artifacts/native/vulkan/blitzvk.dll` (274,432 bytes, SHA-256 `46797c2358f60d1a9bccb6958386f38b8bc09106cd3f2172505b5437d3acbdd9`)
- `artifacts/native/vulkan/SDL3_ttf.dll` (2,021,888 bytes, SHA-256 `95a20af07f194f057b6e778bee0ce608d3c90c3dbd64a4b5120dc4879f43a6be`)
- `artifacts/native/vulkan/sdl3/win-x64/SDL3.dll` (2,848,256 bytes, SHA-256 `2b4b128d8d510cc2d442693cf848c050d700d43dc667afe9e5fd82b0570d667e`)

### Workflow syntax validation (`actionlint v1.7.12` portable)

- Command: `actionlint.exe -config-file .github/actionlint.yaml .github/workflows/managed.yml .github/workflows/release.yml .github/workflows/gpu.yml`
- Result: exit `0` (0 errors, 0 warnings).

### Windows validation matrix (`scripts/validate-windows.ps1 -IncludeVulkan`, commit `4d50a4e`, Release)

Generated at `2026-12-21T16:54:51Z` (`artifacts/validation/windows/report.json` and `report.md`):

| Suite | Passed | Failed | Skipped | Duration (s) | Exit |
| --- | ---: | ---: | ---: | ---: | ---: |
| `BlitzCS.Compiler.Tests` | 424 | 0 | 0 | 55.38 | 0 |
| `BlitzCS.CLI.Tests` | 621 | 0 | 27 | 207.60 | 0 |
| `BlitzCS.OriginalRuntime.Host.Tests` | 10 | 0 | 0 | 7.94 | 0 |
| `BlitzCS.NativeInterop.Tests` | 25 | 0 | 14 | 18.39 | 0 |
| `Blitz3DCS.Engine.Tests` | 176 | 0 | 0 | 13.06 | 0 |
| `Blitz3DCS.Audio.Tests` | 23 | 0 | 0 | 22.60 | 0 |
| `Blitz3DCS.Windowing.Tests` | 74 | 0 | 1 | 12.93 | 0 |
| `Blitz3DCS.Graphics.D3D11.Tests` | 52 | 0 | 0 | 98.36 | 0 |
| `Blitz3DCS.Engine.Windows.Tests (D3D11)` | 325 | 0 | 0 | 400.42 | 0 |
| `Blitz3DCS.Engine.Windows.Tests (Vulkan)` | 325 | 0 | 0 | 36.29 | 0 |
| `VSCodeExtension (commandArgs.test.js)` | 8 | 0 | 0 | 0.29 | 0 |
| **Total** | **2,063** | **0** | **42** | | **0** |

Skips are expected environment opt-ins/platform-specific tests: `BlitzCS.CLI.Tests` (27: symlink privileges, `BLITZCS_TEST_PUBLISH`, `BLITZ3D_HOME` SDK assets, packaged run opt-ins), `BlitzCS.NativeInterop.Tests` (14: Linux `cc` `.so` fixtures), and `Blitz3DCS.Windowing.Tests` (1: X11-only test).

Because `Blitz3DCS.Engine.Windows.Tests (Vulkan)` passed 325/325 cleanly in 36.29s on this AMD Radeon RX 6600, `scripts/validate-windows.ps1` now enables the Vulkan suite by default whenever GPU smokes are enabled (disable with `-SkipVulkan`).

### Negative exit-code verification (`scripts/validate-windows.ps1`)

With a synthetic failing `dotnet.cmd` prepended to `PATH` (`-DisableGpu -SkipNativeSetup`):

- `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\validate-windows.ps1 ...` → exit `1`
- `powershell -NoProfile -ExecutionPolicy Bypass -Command "& { & scripts\validate-windows.ps1 ... }"` → exit `1`
- Generated `report.json`: `allPassed=False`, `failed=9`, `vulkanIncluded=False`.

## Depende do usuário

The following actions require external credentials, remote permissions, paid certificates, or dedicated hardware and could not be executed in this worktree:

1. **Publish a GitHub Release (`v0.1.0`)**:
   - After merging `mat/distribution` into `main` and pushing, create and push the release tag:
     ```bash
     git tag v0.1.0
     git push origin v0.1.0
     ```
   - `.github/workflows/release.yml` installs the LunarG Vulkan SDK, restores runtime/host/crossgen2 packs, builds the Windows Vulkan native bundle, runs tests, builds and checksums all artifacts (including the Vulkan-enabled `.vsix` and SDK-free `win-x64` CLI zip), and creates a **draft** GitHub Release. Review the notes/assets and click **Publish release**.

2. **Configure trusted Authenticode code signing (eliminates Smart App Control blocks)**:
   - Obtain a trusted Windows code-signing certificate (`.pfx` or cloud HSM-backed certificate).
   - Add GitHub repository secrets:
     - `BLITZCS_SIGN_PFX_BASE64`: base64-encoded `.pfx` bytes (`[Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx"))`)
     - `BLITZCS_SIGN_PFX_PASSWORD`: certificate password
     - `BLITZCS_SIGN_TIMESTAMP_URL` (optional, recommended): RFC 3161 timestamp server URL (e.g. `http://timestamp.digicert.com`)
   - Once configured, both `.github/workflows/release.yml` and local `scripts/release.ps1` automatically sign and verify BlitzCS `.exe`/`.dll` binaries (including `blitzvk.dll` and assemblies inside the `.vsix`) with `Status=Valid`.

3. **Enable self-hosted GPU CI runner**:
   - Provision a Windows machine with a real GPU/display, Visual Studio C++ Build Tools, and the LunarG Vulkan SDK, and register a GitHub Actions self-hosted runner with labels `self-hosted`, `windows`, `gpu`.
   - Set repository variable `BLITZCS_GPU_CI_ENABLED=true` to enable the weekly scheduled runs of `.github/workflows/gpu.yml`, or trigger it manually via **Actions → Windows GPU validation → Run workflow**.

4. **Submit winget manifests (`microsoft/winget-pkgs`)**:
   - After publishing the `v0.1.0` GitHub Release (so `InstallerUrl` returns HTTP 200), copy the three generated files from `artifacts/release/winget/` (or from the GitHub Release assets) to `manifests/m/marcelo761/BlitzCS/0.1.0/` in a fork of `microsoft/winget-pkgs`.
   - Re-verify with `winget validate --manifest <path>` and open a pull request to `microsoft/winget-pkgs`.

5. **Publish `BlitzCS.Tool` to NuGet.org / VS Code extension to Marketplace (optional)**:
   - If desired, push `BlitzCS.Tool.<version>.nupkg` to NuGet.org with an API key, and/or publish `blitzcs-<version>-win32-x64.vsix` to the VS Code Marketplace / Open VSX (Marketplace handles `.vsix` package-level signing).
