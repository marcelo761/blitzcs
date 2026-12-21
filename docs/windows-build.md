# Windows x64 application builds

The normal application build selects Windows x64 regardless of the compiler host:

```bash
dotnet run --project src/BlitzCS.CLI -- build Main.bb
```

The output is the single self-contained executable `dist/Main/Main.exe`, relative to the command's working directory. It embeds the generated application assembly, the .NET 10 Windows runtime and the catalog's managed and native dependencies. Assets and configuration files belong next to `Main.exe`. Add `--folder` to write those dependencies, and any translated BCSBRE artifacts, to `dist/Main/runtime/` instead; then distribute the entire directory. No target option or installed .NET runtime is required on the destination machine. Packages follow the [official .NET self-contained deployment mechanism](https://learn.microsoft.com/dotnet/core/deploying/#publish-as-self-contained) and keep the original Roslyn-emitted application assembly, which preserves implementation-bound BCSBRE bridge metadata without recompiling it against reference-pack facades. See [Publishers](#publishers) for what a build needs on the compiler host. Wine is used only for execution tests.

For the short `blitzcs` command, package and install the CLI as a local .NET tool:

```bash
dotnet pack src/BlitzCS.CLI -c Release -o artifacts/tools
dotnet tool install BlitzCS.Tool --tool-path artifacts/bin --add-source artifacts/tools
export PATH="$PWD/artifacts/bin:$PATH"
blitzcs build Main.bb
```

On Windows, add the corresponding `artifacts/bin` directory to `PATH`.

## Publishers

Windows packages are laid out by the compiler itself (`DirectPublisher`), without the .NET SDK or MSBuild. It needs three .NET packs of the same release:

* the runtime pack `Microsoft.NETCore.App.Runtime.win-x64`, whose `data/RuntimeList.xml` lists the framework files;
* the host pack `Microsoft.NETCore.App.Host.win-x64`, for `apphost.exe` and `singlefilehost.exe`;
* optionally `Microsoft.NETCore.App.Crossgen2.<host>`, for ReadyToRun. Without it the game and its managed references stay IL-only.

The compiler looks for them in `BLITZCS_TOOLCHAIN`, then in a `toolchain` directory beside the compiler, each pack extracted without its version folder (`runtime.win-x64`, `host.win-x64`, `crossgen2.win-x64`). On a development machine it uses the NuGet cache and the .NET installation's `packs` folder instead, preferring the runtime version the compiler runs on. The apphost and the single-file bundle are written with `Microsoft.NET.HostModel`, the library the SDK uses for the same step; the build copies it beside the compiler from the SDK that builds the compiler.

The result matches `dotnet publish`: the same files, `runtimeconfig.json` and `deps.json`, ReadyToRun for the game and its managed references, and the same single-file bundle entries. `DirectPublisherBuildsTheSamePackagesAsTheSdk` checks this. One difference: the executable carries the game assembly's Win32 resources (none today) instead of the empty version resource of the SDK's shell project.

When no complete toolchain is found, or for `--target linux-x64`, the compiler falls back to `dotnet publish` of a temporary shell project. That path needs the .NET 10 SDK and the target runtime/apphost packs (NuGet access on first restore). `BLITZCS_PUBLISHER=sdk` forces it; `BLITZCS_PUBLISHER=direct` makes a missing toolchain an error instead of a fallback.

## Single-file packages for shared mod folders

Windows package builds embed the generated program, the .NET runtime and the
catalog's managed and native dependencies in the EXE by default. `--single-file`
is still accepted and changes nothing; `--folder` selects the directory layout.
Linux packages always use the directory layout.

```bash
blitzcs build Main.bb -o dist/MyMod.exe --assets game-assets
```

The executable is `dist/MyMod/MyMod.exe`. Assets and configuration remain beside
it. Give each mod a distinct EXE name and keep any assets that use identical
relative paths compatible when merging folders.

The Windows apphost loads managed assemblies directly from the bundle and
extracts native DLLs into a per-bundle cache under `%TEMP%/.net`, or under
`DOTNET_BUNDLE_EXTRACT_BASE_DIR` when set. Translated guest packages also unpack
their file-backed payloads. Updating an EXE creates a separate cache entry for
its new contents. Bundles retain ReadyToRun and use uncompressed contents.
The first launch writes the cache and subsequent launches reuse it.

## Options and deployment contracts

* `-o <directory>` changes the package directory. A `.exe` output spelling selects a package subdirectory named after that executable. Existing directories are replaced only if they carry BlitzCS's package ownership marker; failed compilation/publishing preserves the old package. Keep application inputs and assets outside the output directory.
* `--target linux-x64` explicitly publishes a Linux x64 self-contained package. `--target win-x64` and `--target windows-x64` select Windows. The application's target also selects BCSBRE's ABI; catalog/environment binary defaults cannot silently change a Windows application into a Linux native artifact.
* `--externals <catalog.json>` uses the existing typed managed/native/BCSBRE catalog. Managed assemblies and their same-directory managed dependencies are included. Declare every required direct native dependency in the catalog; the publisher does not infer arbitrary DLL imports. Direct native libraries must match the selected platform and x64 architecture. Declare legacy x86 PE32 input in `binaryLibraries`, never as a direct native library.
* `--assets <directory>` copies that directory's contents into the package, preserving relative paths. Declare the asset root explicitly so a build never recursively packages the source repository or unrelated files. The Windows folder layout reserves the top-level `runtime/` directory for published dependencies, regardless of case. The application starts with its working directory set to its own package directory, including when launched from elsewhere; if `BLITZCS_WORKING_DIRECTORY` is set to an existing directory, it starts there instead. Subsequent application `ChangeDir` behavior remains available.
* Console startup is the default. `--gui` requests a Windows GUI subsystem apphost; this selects the process subsystem and does not implement a renderer, window system or graphical APIs.
* Explicit `-o <file.dll>` preserves the existing low-level framework-dependent emission workflow for tooling and regression tests. It does not produce a deployable self-contained package. Asset and GUI options require package output.

## Running source files

`blitzcs run <source.bb>` picks the target from the userlib rule when `--target` is omitted: `Win32` when every discovered native userlib DLL is 32-bit PE32 x86, and `Win64` otherwise.

* `Win64` runs in memory inside the CLI process.
* `Win32` (on a 64-bit CLI host) builds an x86 folder package in `%TEMP%\blitzcs-run\<hash>\Win32\<name>` (reused and replaced on each run, where `<hash>` is the first 16 lowercase hex digits of the SHA-256 of the lowercased full source path and `<name>` is the source file name without its extension). It then starts `<name>.exe` with the console inherited (`UseShellExecute = false`), the working directory and `BLITZCS_WORKING_DIRECTORY` set to the source folder, and any arguments after `--` passed through.

## VS Code extension package

`tools/VSCodeExtension/package.ps1` builds `artifacts/vscode/blitzcs-<version>-win32-x64.vsix` (version from `tools/VSCodeExtension/package.json`). It bundles the self-contained `win-x64` CLI, the D3D11 `Win32` and `Win64` runtime catalogs and native libraries, the matching .NET runtime and host packs for `win-x64` and `win-x86`, and the `crossgen2` toolchain pack for `win-x64` (including `clrjit_win_x86_x64.dll` for Win32 cross-compilation), so users do not need a .NET SDK installed.

Prerequisites:

* Run `python tools/install_sdl3.py` so `artifacts/native/sdl3/win-x86/SDL3.dll` and `artifacts/native/sdl3/win-x64/SDL3.dll` exist (override the root with `-NativeDir`).
* Optional `-VulkanNative <dir>`: when provided, `<dir>` must contain `blitzvk.dll`, `SDL3_ttf.dll` and `sdl3\win-x64\SDL3.dll`. The script adds the `runtime-vulkan` catalog for `Win64` only.

See [tools/VSCodeExtension/README.md](../tools/VSCodeExtension/README.md) for the editor commands.

## Windows Smart App Control

On Windows 11 systems with **Smart App Control** enabled, loading newly compiled, unsigned `.dll` files from disk (especially from temporary directories) can fail with `FileLoadException` (`0x800711C7`):

* For development and testing workflows with emitted `.dll` assemblies or direct `.bb` execution, use `blitzcs run <program.dll>` or `blitzcs run <source.bb>`, which loads generated assemblies and managed dependencies from memory bytes without disk-image code integrity blocks or file locks.
* Self-contained `.exe` packages produced by `blitzcs build Main.bb` contain newly built, unsigned binaries (`Main.exe`, `runtime/Main.dll`). Distributing packages to Windows 11 machines with Smart App Control enabled requires code signing with a trusted certificate, which is a publisher decision.
* Unsigned test assemblies that embed synthetic PE or x86 shellcode fixtures (such as the deprecated BCSBRE `BlitzCS.Linking.E2E.Tests.dll`) may also be blocked by Smart App Control when `testhost.exe` loads them from disk.

Packages ship the runtime without trimming. Native DLLs and `.bcx` guest artifacts retain stable paths in the published runtime or the single-file extraction cache. Original BlitzBasic input is never modified. Existing optional runtime/engine bindings remain catalog dependencies, not compiler dependencies.

## Verification

Run the package integration tests explicitly (they restore target runtime packs):

```bash
BLITZCS_TEST_PUBLISH=1 dotnet test tests/BlitzCS.CLI.Tests --filter ApplicationPackageTests
```

They use the direct publisher when the packs are present. Set `BLITZCS_PUBLISHER=sdk` to run them through `dotnet publish`.

Use `scripts/wine/verify-application-package.sh` for the default build and Wine execution checks. The script requires the existing Wine/Proton test environment; it is not part of compiling applications. Its console/file/asset/native-call probe uses the supported hybrid C# bridge. It does not establish support for unimplemented historical BASIC APIs.

See [Windows native-library status](windows-native-status.md) for BCSBRE contracts and measured historical-library limits. Packaging does not imply FMOD playback, functional graphics/input or full SCP:CB compatibility.

On 2026-10-24 the full Linux solution test run completed without failures (1,456 passed; 25 explicit skips). The opt-in package/Wine suite subsequently passed all five cases without skips, covering Windows console/GUI apphosts, Linux execution, rebuild preservation, relative asset access from another launch directory, console input, file write/read, a kernel32 call and a catalog-managed dependency. The separate BCSBRE package regression also built and executed successfully under Wine. The I/O probe uses the hybrid bridge; historical library fixture coverage and missing fixtures are reported separately in the native status document.
