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

## Gaps found in baseline (`3cc29b5`)

1. **No single product version source**: no `.csproj` or `Directory.Build.props` sets `<Version>`/`<VersionPrefix>`, so assemblies and the `BlitzCS.Tool` NuGet package default to `1.0.0` while `tools/VSCodeExtension/package.json` is `0.1.0` and the git tag is `v0.1.0-preview`.
2. **No `blitzcs --version` command**: `CliApplication.Run` rejects `--version` with exit code 2 and usage text.
3. **No `CHANGELOG.md`**.
4. **No release workflow or unified local release script**: `.github/workflows/` only contains `managed.yml`. There is no `.github/workflows/release.yml` and no `scripts/release.ps1` producing `win-x64`/`win-x86` CLI zips, `.vsix`, SBOM, and SHA-256 checksums.
5. **No Authenticode signing step/script**: no reusable signing helper that reads a certificate from environment variables/secrets, signs PE binaries (`.exe`/`.dll`), verifies signatures, and skips cleanly with a warning when no certificate is supplied.
6. **No GPU CI workflow and no unified Windows validation matrix script**: `scripts/test-windows-smokes.ps1` was also stale — it required `artifacts/native/libsndfile/win-x64/sndfile.dll` even though audio moved to FMOD Core (`native/fmod/<rid>/fmodcore.dll`) at `d40499b`.
7. **No portable install/uninstall scripts or winget manifest generator**.
8. **No SBOM generation**.
9. **Cross-publishing `win-x86` CLI from an x64 SDK bundled x64 `Microsoft.NET.HostModel.dll`** (`PE Machine: 0x8664`, `OptHeader Magic: 0x020B`), which cannot load in a 32-bit process. Fixed in `fe38110` by excluding `Microsoft.NET.HostModel` for `win-x86` builds from non-x86 SDKs and falling back to the SDK publisher (or throwing explicitly when `BLITZCS_PUBLISHER=direct`).
10. Note on existing `.vsix` script: `tools/VSCodeExtension/package.ps1` already existed (added in `734c4fb`/`a41b6e7`). It is now version-checked against `Directory.Build.props`, supports optional `-Sign`, and is integrated into `scripts/release.ps1`.

## Objective criteria

| # | Criterion | Verification method | Status | Result | Commit |
| --- | --- | --- | --- | --- | --- |
| C1 | **Single product version source & `CHANGELOG.md`**: `Directory.Build.props` defines `<VersionPrefix>` as the single source of truth; `BlitzCS.CLI` assembly, `BlitzCS.Tool` package, `tools/VSCodeExtension/package.json`, `package.ps1`, and release artifacts all match; `CHANGELOG.md` follows Keep a Changelog 1.1.0. | `scripts/check-version.ps1` (positive + mismatch negative tests); inspect `BlitzCS.Tool.0.1.0.nupkg` nuspec and VSIX `extension/package.json`. | Pass | `prefix=0.1.0 effective=0.1.0`; `v0.1.0` & `refs/tags/v0.1.0-preview` accepted; `9.9.9` package.json & `v9.9.9` tag rejected; nupkg & VSIX report `0.1.0`. | `8ce0ea3` |
| C2 | **`blitzcs --version`**: CLI supports `--version` (exit 0, prints product version to stdout without needing a source file) and lists it in usage text. | `dotnet test tests/BlitzCS.CLI.Tests -c Release` (`VersionTests`) and running packaged `win-x64`/`win-x86` `BlitzCS.CLI.exe --version`. | Pass | `VersionTests` passed inside `BlitzCS.CLI.Tests` (621 passed, 0 failed, 27 skipped); both packaged `win-x64` and `win-x86` EXEs printed `0.1.0` (exit 0). | `16b8228`, `fe38110` |
| C3 | **Release pipeline (`scripts/release.ps1` + `.github/workflows/release.yml`)**: tag-triggered (`v*`) draft GitHub Release workflow and matching local script generating in `artifacts/release/`: `win-x64` CLI zip, `win-x86` CLI zip, `.vsix`, `BlitzCS.Tool.<version>.nupkg`, CycloneDX 1.5 SBOM JSON, `SHA256SUMS.txt`, and winget manifest templates. | Execute `scripts/release.ps1 -SkipTests`; extract both zips to `%TEMP%`, run `--version`, `run samples/Hybrid/answer.bb`, and `build` + execute `answer.exe`; validate `.vsix`, `.nupkg`, SBOM JSON, `SHA256SUMS.txt`; validate `release.yml` with `actionlint v1.7.12`. | Pass | Completed in 1m37s (exit 0). All 5 SHA-256 checksums verified. SBOM: CycloneDX 1.5, 18 components. VSIX: 682 entries, version `0.1.0`. Both `win-x64` and `win-x86`: `--version=0.1.0`, `run=42`, `build+exe=42`. `actionlint`: exit 0. | `e4a44cd`, `49cca07`, `fe38110`, `7f8f894` |
| C4 | **Optional Authenticode signing (`scripts/sign-artifacts.ps1`)**: signs PE files (`.exe`/`.dll`) with `signtool.exe` from `BLITZCS_SIGN_PFX_PATH` or `BLITZCS_SIGN_PFX_BASE64` + `BLITZCS_SIGN_PFX_PASSWORD`; skips with warning when unset; integrated into `release.ps1` and `tools/VSCodeExtension/package.ps1` before zipping/packing `.vsix` so bundled binaries are signed; verified via `Get-AuthenticodeSignature`. | Automated test with temporary in-memory self-signed code-signing PFX (no cert store mutation): (a) unset env vars skip with warning and exit 0; (b) `-PfxPath` signs and matches thumbprint; (c) `BLITZCS_SIGN_PFX_BASE64` env var signs and matches thumbprint; (d) wrong password fails nonzero. | Pass (local self-signed); production cert depends on user | Skip warning exit 0. `signtool.exe` (10.0.26100.0 x64) signed SHA-256; `Get-AuthenticodeSignature` reported `thumbMatch=True` (`A23C9D7F7817FF4739FB047A8F6CC57C4A87D338`, `Status=UnknownError` expected for untrusted self-signed root). Wrong password threw explicit load error. | `cd3ef5c`, `e4a44cd` |
| C5 | **GPU CI workflow & local Windows validation matrix**: `.github/workflows/gpu.yml` targets `[self-hosted, windows, gpu]`, disabled by default unless `vars.BLITZCS_GPU_CI_ENABLED == 'true'` or manual dispatch; `scripts/validate-windows.ps1` runs all non-BCSBRE Windows suites + VS Code extension tests and emits JSON/Markdown reports; stale `libsndfile` check fixed in `scripts/test-windows-smokes.ps1`. | Validate `gpu.yml` with `actionlint v1.7.12`; verify no `libsndfile`/`sndfile.dll` references remain in `scripts/*.ps1` and AST-parse `test-windows-smokes.ps1`; execute `scripts/validate-windows.ps1` with GPU smokes enabled. | Pass (local); self-hosted runner depends on user | `actionlint` exit 0. Zero `libsndfile`/`sndfile.dll` hits in `scripts/*.ps1`; 0 AST parse errors in `test-windows-smokes.ps1`. `validate-windows.ps1` completed in 6m47s (exit 0): **1,738 passed, 0 failed, 42 skipped**, wrote `report.json` and `report.md`. | `51b3735`, `49cca07`, `7f8f894` |
| C6 | **Portable install/uninstall & winget manifest generator**: `scripts/install.ps1` and `scripts/uninstall.ps1` (bundled inside CLI zips) install/remove the portable CLI with optional user PATH management and `blitzcs-install.json` ownership marker; `scripts/generate-winget-manifest.ps1` emits winget 1.6.0 manifests using the built zip's real SHA-256. | End-to-end test in `%TEMP%` with `-NoPath` (no User PATH mutation): install, verify marker and `blitzcs.cmd --version` / `run answer.bb`, test PATH helper functions (add/idempotent/remove), uninstall and confirm directory removed; validate manifests with `winget validate --manifest artifacts/release/winget`. | Pass (local); PR submission depends on user | Installed `0.1.0`, `blitzcs.cmd --version=0.1.0`, `run=42`, `marker.version=0.1.0`, PATH helper add/idempotent/remove OK, uninstall removed directory. `winget validate` returned `Manifest validation succeeded.` (exit 0). | `a71a2c5` |
| C7 | **Existing CI & test suites green**: `.github/workflows/managed.yml` remains valid; `BlitzCS.CLI.Tests`, VS Code extension tests (`node --test`), and full non-BCSBRE Windows validation suites pass with no regressions. | Validate `managed.yml` with `actionlint v1.7.12`; run `scripts/validate-windows.ps1` and record exact counts. | Pass | `actionlint` exit 0 on `managed.yml`, `release.yml`, and `gpu.yml`. `BlitzCS.CLI.Tests`: 621 passed, 0 failed, 27 skipped. VS Code extension: 8/8 passed. Full matrix: **1,738 passed, 0 failed, 42 skipped**. | `7f8f894` |

Note on `.vsix` signing: `signtool.exe` supports PE binaries (`.exe`/`.dll`), not `.vsix` ZIP/OPC containers. Both `scripts/release.ps1` and `tools/VSCodeExtension/package.ps1` Authenticode-sign BlitzCS-authored `.exe`/`.dll` binaries **before** packing the `.zip` and `.vsix` archives so every bundled executable and assembly carries the signature.

Note on `win-x86` CLI cross-publishing (`fe38110`): `Microsoft.NET.HostModel.dll` shipped in the x64 .NET 10 SDK is ReadyToRun for AMD64 (`0x8664`, PE32+). Excluding it when cross-publishing `win-x86` from a non-x86 SDK allows the 32-bit CLI to build and run cleanly; it uses the SDK publisher fallback (or throws an explicit `InvalidOperationException` when `BLITZCS_PUBLISHER=direct`).

## Measurements and test results

### Release artifacts (`scripts/release.ps1 -SkipTests`, commit `7f8f894`, exit 0, 1m37s)

| Artifact | Size | SHA-256 |
| --- | ---: | --- |
| `BlitzCS.Tool.0.1.0.nupkg` | 6.61 MB | `53295a82e0dff048789a9132f5bc4bafd760083b502016f8abc660058e539609` |
| `blitzcs-0.1.0-sbom.cdx.json` | 0.02 MB | `9bb86d13ed86f4e3641f81ee563733ab606a7e7d71b93c38069793af3b4bd2bb` |
| `blitzcs-0.1.0-win32-x64.vsix` | 127.15 MB | `2e3f282061e1c85bf0ef6ee39692e6dad4d7ec84429af6a03959821e209b323a` |
| `blitzcs-0.1.0-win-x64.zip` | 40.65 MB | `a5e9069dfdd54a461d8a74b491edb755bf56978e9d9897357ca2455ac5bb1eff` |
| `blitzcs-0.1.0-win-x86.zip` | 37.86 MB | `2e4a9c49d2b5a8f201d55810e8ffea267a2703ab99da27bcebffa081d3e7da88` |
| `SHA256SUMS.txt` | — | Verified all 5 entries |
| `winget/` | 3 YAML files | `winget validate --manifest artifacts/release/winget` → exit 0 |

### Workflow syntax validation (`actionlint v1.7.12` portable)

- Command: `actionlint.exe -config-file .github/actionlint.yaml .github/workflows/managed.yml .github/workflows/release.yml .github/workflows/gpu.yml`
- Result: exit `0` (0 errors, 0 warnings).

### Windows validation matrix (`scripts/validate-windows.ps1`, commit `7f8f894`, Release, GPU smokes enabled)

Generated at `2026-12-21T07:04:26Z` (`artifacts/validation/windows/report.json` and `report.md`):

| Suite | Passed | Failed | Skipped | Duration (s) | Exit |
| --- | ---: | ---: | ---: | ---: | ---: |
| `BlitzCS.Compiler.Tests` | 424 | 0 | 0 | 35.49 | 0 |
| `BlitzCS.CLI.Tests` | 621 | 0 | 27 | 114.50 | 0 |
| `BlitzCS.OriginalRuntime.Host.Tests` | 10 | 0 | 0 | 5.25 | 0 |
| `BlitzCS.NativeInterop.Tests` | 25 | 0 | 14 | 12.42 | 0 |
| `Blitz3DCS.Engine.Tests` | 176 | 0 | 0 | 8.08 | 0 |
| `Blitz3DCS.Audio.Tests` | 23 | 0 | 0 | 13.53 | 0 |
| `Blitz3DCS.Windowing.Tests` | 74 | 0 | 1 | 6.96 | 0 |
| `Blitz3DCS.Graphics.D3D11.Tests` | 52 | 0 | 0 | 34.31 | 0 |
| `Blitz3DCS.Engine.Windows.Tests (D3D11)` | 325 | 0 | 0 | 174.53 | 0 |
| `VSCodeExtension (commandArgs.test.js)` | 8 | 0 | 0 | 0.22 | 0 |
| **Total** | **1,738** | **0** | **42** | | **0** |

Skips are expected environment opt-ins/platform-specific tests: `BlitzCS.CLI.Tests` (27: symlink privileges, `BLITZCS_TEST_PUBLISH`, `BLITZ3D_HOME` SDK assets, packaged run opt-ins), `BlitzCS.NativeInterop.Tests` (14: Linux `cc` `.so` fixtures), and `Blitz3DCS.Windowing.Tests` (1: X11-only test).

Note: `Blitz3DCS.Engine.Windows.Tests (Vulkan)` was not included in this run (`-IncludeVulkan` is optional and requires `blitzvk.dll` from the Vulkan component build).

## Depende do usuário

The following actions require external credentials, remote permissions, paid certificates, or dedicated hardware and could not be executed in this worktree:

1. **Publish a GitHub Release (`v0.1.0`)**:
   - After merging `mat/distribution` into `main` and pushing, create and push the release tag:
     ```bash
     git tag v0.1.0
     git push origin v0.1.0
     ```
   - `.github/workflows/release.yml` will build all artifacts, verify SHA-256 checksums, and create a **draft** GitHub Release. Review the notes/assets and click **Publish release** in GitHub.
   - Note: `release.yml` builds the `.vsix` without `-VulkanNative` until a Windows Vulkan native build (`blitzvk.dll`, `SDL3_ttf.dll`, `sdl3/win-x64/SDL3.dll`) is provided to the workflow.

2. **Configure trusted Authenticode code signing (eliminates Smart App Control blocks)**:
   - Obtain a trusted Windows code-signing certificate (`.pfx` or cloud HSM-backed certificate).
   - Add GitHub repository secrets:
     - `BLITZCS_SIGN_PFX_BASE64`: base64-encoded `.pfx` bytes (`[Convert]::ToBase64String([IO.File]::ReadAllBytes("cert.pfx"))`)
     - `BLITZCS_SIGN_PFX_PASSWORD`: certificate password
     - `BLITZCS_SIGN_TIMESTAMP_URL` (optional, recommended): RFC 3161 timestamp server URL (e.g. `http://timestamp.digicert.com`)
   - Once configured, both `.github/workflows/release.yml` and local `scripts/release.ps1` automatically sign and verify BlitzCS `.exe`/`.dll` binaries (including those inside the `.vsix`) with `Status=Valid`.

3. **Enable self-hosted GPU CI runner**:
   - Provision a Windows machine with a real GPU/display and register a GitHub Actions self-hosted runner with labels `self-hosted`, `windows`, `gpu`.
   - Set repository variable `BLITZCS_GPU_CI_ENABLED=true` to enable the weekly scheduled runs of `.github/workflows/gpu.yml`, or trigger it manually via **Actions → Windows GPU validation → Run workflow**.

4. **Submit winget manifests (`microsoft/winget-pkgs`)**:
   - After publishing the `v0.1.0` GitHub Release (so `InstallerUrl` returns HTTP 200), copy the three generated files from `artifacts/release/winget/` (or from the GitHub Release assets) to `manifests/m/marcelo761/BlitzCS/0.1.0/` in a fork of `microsoft/winget-pkgs`.
   - Re-verify with `winget validate --manifest <path>` and open a pull request to `microsoft/winget-pkgs`.

5. **Publish `BlitzCS.Tool` to NuGet.org / VS Code extension to Marketplace (optional)**:
   - If desired, push `BlitzCS.Tool.<version>.nupkg` to NuGet.org with an API key, and/or publish `blitzcs-<version>-win32-x64.vsix` to the VS Code Marketplace / Open VSX (Marketplace handles `.vsix` package-level signing).
