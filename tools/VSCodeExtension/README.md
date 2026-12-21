# BlitzCS for Visual Studio Code

Syntax highlighting, snippets, autocomplete, hover docs, semantic diagnostics, and Run/Build commands for BlitzCS (BlitzBasic / Blitz3D with embedded C#).

## Features

- Language support for `.bb` and `.decls`, including embedded `<?cs ... ?>` and `<?cs module ... ?>` C# blocks.
- Context-aware autocomplete and hover information for BlitzCS runtime commands, BASIC symbols, `Type` fields, `BB.*`, and `CS::*`.
- Live semantic diagnostics powered by `blitzcs check-semantics` on open and save.
- Standalone Windows package: the release `.vsix` bundles the Windows x64 `BlitzCS.CLI.exe`, the .NET 10 Win32 and Win64 runtimes and host packs, `crossgen2` (ReadyToRun, with x86 cross-compilation), Direct3D 11 and Vulkan 1.3 runtime catalogs, SDL3, and FMOD Core. **No .NET SDK installation is required** to run or build Win32 or Win64 executables.

## Commands

| Command | Shortcut | Description |
| --- | --- | --- |
| `BlitzCS: Run Current File` | `Ctrl+Alt+R` | Runs the active `.bb` file using `blitzcs.target` |
| `BlitzCS: Run (Auto)` | Editor Run Menu | Runs the active `.bb` file with automatic Win32/Win64 selection (Win32 when userlibs are x86, else Win64) |
| `BlitzCS: Run Win32` | Editor Run Menu | Builds and runs the active `.bb` file as a Windows x86 package |
| `BlitzCS: Run Win64` | Editor Run Menu | Compiles and runs the active `.bb` file in memory on Windows x64 |
| `BlitzCS: Build Executable (.exe)` | `Ctrl+Alt+B` | Prompts for target (`Auto`/`Win32`/`Win64`), layout (`Single File`/`Folder`), and subsystem (`Console`/`GUI`), remembering the last choice |
| `BlitzCS: Check Semantics` | — | Runs semantic validation using `blitzcs.target` and the selected runtime manifest |
| `BlitzCS: New Hybrid Project (BASIC + C#)` | — | Scaffolds a starter `Main.bb` combining BASIC and inline C# |

## Settings

| Setting | Default | Description |
| --- | --- | --- |
| `blitzcs.target` | `"auto"` | Target architecture for Run and Check Semantics, and default for Build: `"auto"`, `"win32"`, or `"win64"`. |
| `blitzcs.packageLayout` | `"singleFile"` | Default package layout for Build: `"singleFile"` (single `.exe`) or `"folder"` (executable with `runtime/`). |
| `blitzcs.subsystem` | `"console"` | Default application subsystem for Build: `"console"` or `"gui"`. |
| `blitzcs.renderer` | `"d3d11"` | Graphics backend for bundled runtime catalogs: `"d3d11"` (Direct3D 11) or `"vulkan"` (Vulkan 1.3; Win64 only). |
| `blitzcs.cliPath` | `""` | Optional path to a custom `BlitzCS.CLI.exe` or `BlitzCS.CLI.dll`. Leave empty to use the bundled compiler. |

## Third-party notices

BlitzCS is licensed under Apache-2.0 (`LICENSE`). The bundled release includes third-party components under their own licenses (see `THIRD_PARTY_NOTICES.md` and `licenses/`), including:

- **.NET runtime, host, HostModel, crossgen2, Roslyn, Iced** — MIT
- **SDL3 / SDL3_ttf** — zlib
- **FMOD Core** — proprietary software by Firelight Technologies (not Apache-2.0; see https://www.fmod.com/licensing)

## Links

- Repository: https://github.com/marcelo761/blitzcs
