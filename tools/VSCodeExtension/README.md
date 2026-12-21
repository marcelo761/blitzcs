# BlitzCS for Visual Studio Code

Syntax highlighting, snippets, autocomplete, hover docs, semantic diagnostics, and Run/Build commands for BlitzCS (BlitzBasic / Blitz3D with embedded C#).

## Features

- Language support for `.bb` and `.decls`, including embedded `<?cs ... ?>` and `<?cs module ... ?>` C# blocks.
- Context-aware autocomplete and hover information for BlitzCS runtime commands, BASIC symbols, `Type` fields, `BB.*`, and `CS::*`.
- Live semantic diagnostics powered by `blitzcs check-semantics` on open and save.
- Standalone Windows x64 package: the release `.vsix` bundles `BlitzCS.CLI.exe`, the .NET 10 Windows runtime, host packs, `crossgen2` (ReadyToRun), Direct3D 11 and Vulkan 1.3 runtime catalogs, SDL3, and FMOD Core. **No .NET SDK installation is required** to run or build Windows x64 executables.

## Commands

| Command | Shortcut | Description |
| --- | --- | --- |
| `BlitzCS: Run Current File` | `Ctrl+Alt+R` | Compiles and runs the active `.bb` file in memory |
| `BlitzCS: Build Executable (.exe)` | `Ctrl+Alt+B` | Builds a self-contained single-file Windows x64 console `.exe` |
| `BlitzCS: Build GUI Executable (--gui)` | — | Builds a self-contained single-file Windows x64 GUI `.exe` |
| `BlitzCS: Check Semantics` | — | Runs semantic validation against the selected runtime catalog |
| `BlitzCS: New Hybrid Project (BASIC + C#)` | — | Scaffolds a starter `Main.bb` combining BASIC and inline C# |

## Settings

| Setting | Default | Description |
| --- | --- | --- |
| `blitzcs.renderer` | `"d3d11"` | Graphics backend for bundled runtime catalogs: `"d3d11"` (Direct3D 11) or `"vulkan"` (Vulkan 1.3). |
| `blitzcs.cliPath` | `""` | Optional path to a custom `BlitzCS.CLI.exe` or `BlitzCS.CLI.dll`. Leave empty to use the bundled compiler. |

## Third-party notices

BlitzCS is licensed under Apache-2.0 (`LICENSE`). The bundled release includes third-party components under their own licenses (see `THIRD_PARTY_NOTICES.md` and `licenses/`), including:

- **.NET runtime, host, HostModel, crossgen2, Roslyn, Iced** — MIT
- **SDL3 / SDL3_ttf** — zlib
- **FMOD Core** — proprietary software by Firelight Technologies (not Apache-2.0; see https://www.fmod.com/licensing)

## Links

- Repository: https://github.com/marcelo761/blitzcs
