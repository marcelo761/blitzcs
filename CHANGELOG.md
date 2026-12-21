# Changelog

All notable changes to BlitzCS are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- Single product version source in `Directory.Build.props` (`<VersionPrefix>0.1.0</VersionPrefix>`) shared across .NET assemblies, the `BlitzCS.Tool` NuGet package, the VS Code extension, and release artifacts.
- `blitzcs --version` command printing the compiled product version and exiting with code `0`.
- `scripts/check-version.ps1` to validate version consistency between `Directory.Build.props`, `tools/VSCodeExtension/package.json`, and optional release tags.
- `scripts/release.ps1` and `.github/workflows/release.yml` for reproducible Windows release artifacts (self-contained `win-x64` CLI archive with bundled Win32/Win64 SDK-free toolchain, `.vsix` bundling Direct3D 11 and Vulkan 1.3 runtimes, CycloneDX 1.5 SBOM, SHA-256 checksums, and winget manifest templates) and draft GitHub Releases on `v*` tags.
- `scripts/build-vulkan-windows.ps1` to fetch pinned SDL3/SDL3_ttf VC development packages, compile `blitzvk.dll`, and stage the Windows Vulkan native bundle for the `.vsix` and validation matrix.
- `scripts/generate-sbom.ps1` generating CycloneDX 1.5 JSON software bills of materials from resolved NuGet assets and pinned native dependencies.
- `scripts/sign-artifacts.ps1` for optional Authenticode signing and verification of PE binaries (`.exe`/`.dll`) from environment/secret certificates, skipping cleanly with a warning when unset.
- `scripts/install.ps1` and `scripts/uninstall.ps1` for portable Windows installation with optional user `PATH` management and an ownership marker (`blitzcs-install.json`).
- `scripts/generate-winget-manifest.ps1` producing winget 1.6.0 manifest files from the built portable archive and its SHA-256 hash.
- `scripts/validate-windows.ps1` for running the full non-BCSBRE Windows test matrix with automatic native prerequisite checks/installation, TRX parsing, nonzero failure exit across all PowerShell invocation modes, and structured JSON/Markdown reporting.
- `.github/workflows/gpu.yml` for opt-in self-hosted Windows GPU runner CI (`[self-hosted, windows, gpu]`, gated by `BLITZCS_GPU_CI_ENABLED`).
- `tools/VSCodeExtension/package.ps1` version check against `Directory.Build.props` and optional `-SignScript` / signing hook before packaging the `.vsix`.

### Changed
- Fixed stale `libsndfile` prerequisite check in `scripts/test-windows-smokes.ps1` to verify bundled FMOD Core (`native/fmod/win-x64/fmodcore.dll`) instead.

## [0.1.0-preview] - 2026-12-20

Baseline preview release corresponding to tag `v0.1.0-preview` (`19d3d87`) and subsequent VS Code extension packaging (`3cc29b5`).

### Added
- BlitzBasic-to-C#/.NET 10 compiler powered by Roslyn with bidirectional `BB.` / `CS::` interop, embedded `<?cs ... ?>` blocks, `Type` and `Dim` array sharing.
- Self-contained single-file Windows executables by default (`--folder` selects the directory layout) using the SDK-free `DirectPublisher` over .NET runtime/host/crossgen2 packs.
- Full 534/534 historical Blitz3D command parity on Win32 and Win64 catalogs, Direct3D 11 renderer, and Windows Vulkan 1.3 renderer.
- Full 232-export FMOD 3.75 audio layer (`FSOUND_*`/`FMUSIC_*`) over FMOD Core 2.04 (`native/fmod/<rid>/fmodcore.dll`).
- SDL3 windowing and input host.
- Multiplay sessions over TCP with LAN discovery and `CallDLL` bank calls.
- VS Code extension with syntax highlighting, snippets, autocomplete, semantic diagnostics, Auto/Win32/Win64 run targets, Direct3D 11/Vulkan catalog selection, and bundled `.vsix` packaging script (`tools/VSCodeExtension/package.ps1`).
