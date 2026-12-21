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
6. **No GPU CI workflow and no unified Windows validation matrix script**: `scripts/test-windows-smokes.ps1` is also stale — it still requires `artifacts/native/libsndfile/win-x64/sndfile.dll` and `tools/install_libsndfile.py` even though audio moved to FMOD Core (`native/fmod/<rid>/fmodcore.dll`) at `d40499b`.
7. **No portable install/uninstall scripts or winget manifest generator**.
8. **No SBOM generation**.
9. Note on existing `.vsix` script: `tools/VSCodeExtension/package.ps1` already exists (added in `734c4fb`/`a41b6e7`). It must be integrated into the release pipeline and kept synchronized with the single product version.

## Objective criteria

| # | Criterion | Verification method | Status | Result | Commit |
| --- | --- | --- | --- | --- | --- |
| C1 | **Single product version source & `CHANGELOG.md`**: `Directory.Build.props` defines `<VersionPrefix>` as the single source of truth; `BlitzCS.CLI` assembly, `BlitzCS.Tool` package, `tools/VSCodeExtension/package.json`, `package.ps1`, and release artifacts all match; `CHANGELOG.md` follows Keep a Changelog 1.1.0. | `scripts/check-version.ps1` exits 0; negative test detects mismatch; `dotnet pack` produces `BlitzCS.Tool.<version>.nupkg`. | Pending | — | — |
| C2 | **`blitzcs --version`**: CLI supports `--version` (exit 0, prints product version to stdout without needing a source file) and lists it in usage text. | `dotnet test tests/BlitzCS.CLI.Tests -c Release` (new `VersionTests`) and running packaged `BlitzCS.CLI.exe --version`. | Pending | — | — |
| C3 | **Release pipeline (`scripts/release.ps1` + `.github/workflows/release.yml`)**: tag-triggered (`v*`) draft GitHub Release workflow and identical local script generating in `artifacts/release/`: `win-x64` CLI zip, `win-x86` CLI zip, `.vsix`, CycloneDX 1.5 SBOM JSON, `SHA256SUMS.txt`, and winget manifest templates. | Execute `scripts/release.ps1`; extract both CLI zips to temp dirs, run `--version`, run `samples/Hybrid/answer.bb` (prints `42`), build and execute `answer.exe` (prints `42`); validate `.vsix` contents; validate `SHA256SUMS.txt`; validate SBOM JSON; validate `release.yml` syntax. | Pending | — | — |
| C4 | **Optional Authenticode signing (`scripts/sign-artifacts.ps1`)**: signs PE files (`.exe`/`.dll`) with `signtool.exe` from `BLITZCS_SIGN_PFX_PATH` or `BLITZCS_SIGN_PFX_BASE64` + `BLITZCS_SIGN_PFX_PASSWORD`; skips with warning when unset; integrated into `release.ps1` (before zipping/packing `.vsix` so bundled binaries are signed) and `release.yml`. | Automated test with temporary in-memory self-signed code-signing PFX (no machine/user cert store mutation): (a) unset env vars skip with warning and exit 0; (b) signing test PE embeds verifiable Authenticode signature (`Get-AuthenticodeSignature` reports matching signer thumbprint and hash); (c) negative test with wrong password fails nonzero. | Pending | — | — |
| C5 | **GPU CI workflow & local Windows validation matrix**: `.github/workflows/gpu.yml` targets `[self-hosted, windows, gpu]`, disabled by default unless `vars.BLITZCS_GPU_CI_ENABLED == 'true'` or manual dispatch; `scripts/validate-windows.ps1` runs all non-BCSBRE Windows test suites + extension tests and emits JSON/Markdown report with real passed/failed/skipped counts; stale `libsndfile` check fixed in `scripts/test-windows-smokes.ps1`. | Validate `gpu.yml` syntax; run `scripts/test-windows-smokes.ps1` (or via `scripts/validate-windows.ps1`); execute `scripts/validate-windows.ps1` and verify report output and exit code. | Pending | — | — |
| C6 | **Portable install/uninstall & winget manifest generator**: `scripts/install.ps1` and `scripts/uninstall.ps1` (also bundled in CLI zips) install/remove the portable CLI cleanly with optional PATH management and `blitzcs-install.json` ownership marker; `scripts/generate-winget-manifest.ps1` emits winget 1.6.0 manifests using the built zip's real SHA-256. | End-to-end test in temp directory (without mutating system/user PATH): install, run installed `blitzcs.cmd --version` and `run samples/Hybrid/answer.bb`, verify PATH helper logic (add/idempotent/remove), uninstall, confirm dir removed; generate and validate winget YAML manifests. | Pending | — | — |
| C7 | **Existing CI & test suites green**: `.github/workflows/managed.yml` remains valid; `BlitzCS.CLI.Tests`, VS Code extension tests (`node --test`), and full non-BCSBRE Windows validation suites pass with no regressions. | Validate `managed.yml` syntax; run `validate-windows.ps1` and record exact passed/failed/skipped numbers for every suite. | Pending | — | — |

## Measurements and test results

_(Populated as criteria are verified.)_

## Depende do usuário

_(Populated at completion with exact manual steps for items requiring external credentials, runners, or publishing.)_
