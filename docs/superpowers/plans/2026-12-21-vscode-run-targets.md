# VS Code Run/Build Targets Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Run and build BlitzCS programs from the editor as Auto, Win32 or Win64, choose the package layout and subsystem, and ship a reproducible `.vsix` that does all of it without the .NET SDK.

**Architecture:** The CLI owns target selection. `blitzcs run` keeps running Win64 in memory; when the target (explicit or auto-selected from userlibs) is Win32 it builds an x86 folder package into a cache directory and launches it with the source directory as working directory. The extension only passes `--target` and a `runtimeTargets` manifest; a PowerShell script assembles the extension with both x64 and x86 runtimes and toolchain packs and zips it as a `.vsix`.

**Tech Stack:** C# / .NET 10 (CLI, xUnit), JavaScript (VS Code extension API ^1.85, `node --test`), Windows PowerShell 5.1.

**Spec:** `docs/superpowers/specs/2026-12-21-vscode-run-targets-design.md` (the CLI-side run replaces the spec's proposed `resolve-target` command; same behavior, one place for the rule).

## Global Constraints

- Targets exposed: `Auto` (no `--target`), `Win32`, `Win64`. Auto rule stays `UserLibResolver.InspectUserLibTarget`.
- Win32 must work with no .NET SDK installed: the `.vsix` carries `runtime.win-x86` and `host.win-x86` beside the existing x64 packs.
- Vulkan is Win64 only; Win32 + `blitzcs.renderer = vulkan` is an error with a clear message, never a silent fallback.
- Settings: `blitzcs.target` (`auto`|`win32`|`win64`, default `auto`), `blitzcs.packageLayout` (`singleFile`|`folder`, default `singleFile`), `blitzcs.subsystem` (`console`|`gui`, default `console`).
- Nothing is pushed or published; the `.vsix` is installed locally only.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

- Source path with spaces or apostrophes (e.g. `D:\Meus Jogos\Dave's.bb`): Run Win32 must still build and launch. → test in Task 1.
- Running Win32 twice in a row: the second run must replace the cached package, not fail with "already exists and is not a BlitzCS package". → test in Task 1.
- Program that reads a file relative to its source folder in Run Win32: works because the working directory is the source folder. → test in Task 1.
- Program exit code under Run Win32 is the CLI's exit code (the terminal shows failures). → test in Task 1.
- Explicit Win32 with the Vulkan renderer selected: message, no run. → test in Task 3.

---

### Task 1: CLI runs Win32 programs as an x86 package

**Files:**
- Create: `src/BlitzCS.CLI/PackagedProgramRunner.cs`
- Modify: `src/BlitzCS.CLI/CliApplication.cs` (`RunCommand` gets `output` and routes Win32), `src/BlitzCS.CLI/ApplicationPublisher.cs` (startup honors `BLITZCS_WORKING_DIRECTORY`)
- Test: `tests/BlitzCS.CLI.Tests/PackagedRunTests.cs`

**Interfaces:**
- Produces: `blitzcs run <source.bb> [--target Win32|Win64] [--externals <catalog|manifest>]` — Win32 runs as a real x86 process; stdout/stderr forwarded; exit code returned.
- Produces: `internal static int PackagedProgramRunner.Run(string sourcePath, IReadOnlyList<string> externalPaths, CompilationTarget target, string[] programArgs, TextWriter output, TextWriter error)`.
- Produces: env var `BLITZCS_WORKING_DIRECTORY` — when set and the directory exists, the packaged startup uses it instead of the executable directory.

- [ ] **Step 1: Write the failing tests** (gated like `ApplicationPackageTests` with `[PublishFact]` and `BLITZCS_TEST_PUBLISH=1`; reuse `PackageFixture.RunCli`)

```csharp
[PublishFact] RunWin32ExecutesAsX86FromTheSourceDirectory
// source dir name contains a space and an apostrophe: "dir with 'quote"
// data.txt beside the source contains "ok"
// program:
//   <?cs Console.WriteLine(IntPtr.Size); Console.WriteLine(System.IO.File.ReadAllText("data.txt")); ?>
//   End
// RunCli("run", source, "--target", "Win32") -> ExitCode 0, StandardOutput == "4\nok\n" (normalize CRLF)
// second identical RunCli -> ExitCode 0, same output (cache replaced)

[PublishFact] RunWin64StaysInMemory
// same program, "--target", "Win64" -> StandardOutput starts with "8\n"

[PublishFact] RunWin32ReturnsTheProgramExitCode
// program: <?cs Environment.Exit(7); ?>  -> ExitCode 7
```

- [ ] **Step 2: Run them and see them fail**

Run: `$env:BLITZCS_TEST_PUBLISH='1'; dotnet test tests/BlitzCS.CLI.Tests -c Release --filter FullyQualifiedName~PackagedRunTests`
Expected: FAIL — Win32 run currently runs in-memory in the 64-bit host and prints `8`, or throws the "Cannot execute a 32-bit native userlib in-memory" error.

- [ ] **Step 3: Implement**

- `ApplicationPublisher` startup: `SetCurrentDirectory(Environment.GetEnvironmentVariable("BLITZCS_WORKING_DIRECTORY") is { Length: > 0 } d && Directory.Exists(d) ? d : <current applicationDirectory expression>)`.
- `PackagedProgramRunner.Run`: package directory `Path.Combine(Path.GetTempPath(), "blitzcs-run", <first 16 hex of SHA-256 of the lower-cased full source path>, target.CanonicalName(), name)`; build with the same path `CliApplication` uses for `build` (catalog load, `BasicCompiler.Compile`, `ApplicationPublisher.Build(..., graphical: false, singleFile: false)`), so an existing cached package (it carries the ownership marker) is replaced; start `<package>/<name>.exe` with `UseShellExecute=false`, redirect stdout/stderr and copy each line to `output`/`error` as it arrives, stdin not redirected, `BLITZCS_WORKING_DIRECTORY` = source directory, `WorkingDirectory` = source directory; wait and return `ExitCode`. Build-step output (the package path line) goes to a `TextWriter.Null`, not to `output`.
- `CliApplication.Run`: pass `output` to `RunCommand(args[1..], output, error)`. In `RunCommand`, after `InspectUserLibTarget`, when the resolved target is Win32 and `Environment.Is64BitProcess` → `PackagedProgramRunner.Run(...)`; remove the now-unreachable "Cannot execute a 32-bit native userlib in-memory" throw for that case. Update usage text to `--target Win32|Win64|linux-x64|windows-x64`.

- [ ] **Step 4: Run the tests and see them pass**

Same command. Expected: PASS (3 tests). Then run the whole `BlitzCS.CLI.Tests` with `BLITZCS_TEST_PUBLISH=1`: 0 failed.

- [ ] **Step 5: Commit** `Run Win32 programs as an x86 package from the CLI`

---

### Task 2: Reproducible `.vsix` with x86 and x64 runtimes

**Files:**
- Create: `tools/VSCodeExtension/package.ps1`
- Modify: `.gitignore` if `artifacts/vscode/` is not already ignored

**Interfaces:**
- Consumes: Task 1 CLI.
- Produces: `artifacts/vscode/blitzcs-<version>-win32-x64.vsix` with this layout under `extension/`:
  - `cli/` self-contained `dotnet publish src/BlitzCS.CLI -c Release -r win-x64 --self-contained`
  - `cli/runtime/{runtime.json, scpcb.json, Win32.json, Win32.scpcb.json, Win64.json, Win64.scpcb.json}`, managed runtime DLLs, x64 `SDL3.dll`/`fmodcore.dll` at the folder root, x86 ones in `cli/runtime/x86/`
  - `cli/runtime-vulkan/` (Win64 only, only when `-VulkanNative` is given): Vulkan managed DLLs, `blitzvk.dll`, `SDL3_ttf.dll`, `SDL3.dll`, `fmodcore.dll`, `Win64.json`, `Win64.scpcb.json`, `runtime.json`, `scpcb.json`
  - `cli/toolchain/{runtime.win-x64, host.win-x64, crossgen2.win-x64, runtime.win-x86, host.win-x86}` copied from the NuGet cache version matching the CLI's runtime, without the version folder (layout `RuntimeToolchain.Locate` expects)
  - extension files, `LICENSE`, `NOTICE`, `THIRD_PARTY_NOTICES.md`, `licenses/`
  - root `extension.vsixmanifest` (same fields as the installed one, `TargetPlatform="win32-x64"`) and `[Content_Types].xml`

- [ ] **Step 1: Write the script** `package.ps1 [-VulkanNative <dir>] [-OutDir artifacts/vscode]`. Catalogs come from `tools/GenerateWindowsRuntimeCatalog` (D3D11 build → Win32 + Win64; with `-p:BlitzVulkan=true` → Vulkan Win64). Rewrite every `assembly` to its file name and every `nativeLibraries` entry to `SDL3.dll`-style names (Win32 catalogs: `x86/<name>`), copying each referenced file once. `runtime.json` = `{"runtimeTargets":{"Win32":"Win32.json","Win64":"Win64.json"}}` (Vulkan: Win64 only); `scpcb.json` likewise with `*.scpcb.json`. Zip with `System.IO.Compression.ZipFile`; fail on any missing input.

- [ ] **Step 2: Run it**

Run: `powershell -File tools/VSCodeExtension/package.ps1 -VulkanNative E:\blitzcs-vk\native`
Expected: prints the `.vsix` path; exit 0.

- [ ] **Step 3: Verify the bundle without the SDK on PATH**

Extract the `.vsix` to a temp folder, then with `$env:PATH` stripped of `C:\Program Files\dotnet` and `$env:DOTNET_ROOT` unset, run from a temp dir holding the Task 1 program:
- `cli\BlitzCS.CLI.exe run prog.bb --target Win32 --externals cli\runtime\runtime.json` → prints `4`
- same with `--target Win64` → prints `8`
- `cli\BlitzCS.CLI.exe build prog.bb --target Win32 --externals cli\runtime\runtime.json` → `dist\prog\prog.exe` is PE32 (machine 0x14C) and prints `4`
- `--externals cli\runtime-vulkan\runtime.json --target Win32` → nonzero exit, message names target `Win32`

- [ ] **Step 4: Commit** `Package the VS Code extension with Win32 and Win64 runtimes`

---

### Task 3: Run split button, Build choices and settings in the extension

**Files:**
- Create: `tools/VSCodeExtension/commandArgs.js` (no `vscode` import), `tools/VSCodeExtension/test/commandArgs.test.js`
- Modify: `tools/VSCodeExtension/extension.js`, `tools/VSCodeExtension/package.json`, `tools/VSCodeExtension/README.md`

**Interfaces:**
- Consumes: Task 1 `run`/`build` flags; Task 2 bundle layout (`cli/runtime/runtime.json`, `cli/runtime-vulkan/runtime.json`).
- Produces: `commandArgs.js` exports
  - `findBundledManifest(renderer: "d3d11"|"vulkan", baseDir: string): string|null` — `cli/runtime-vulkan/runtime.json` for vulkan when present, else `cli/runtime/runtime.json`, else `null`
  - `buildArgs(kind: "run"|"build", file: string, opts: {target: "auto"|"win32"|"win64", layout: "singleFile"|"folder", subsystem: "console"|"gui", renderer: "d3d11"|"vulkan"}, baseDir: string): {args: string[]} | {error: string}`

- [ ] **Step 1: Write the failing tests** (`node --test tools/VSCodeExtension/test`; temp `baseDir` with the two `runtime.json` files)

```js
test("auto passes no --target", ...)            // buildArgs("run", f, {target:"auto",...}).args === ["run", f, "--externals", <runtime.json>]
test("win32 adds --target Win32", ...)          // [..., "--target", "Win32"]
test("win64 adds --target Win64", ...)
test("build folder gui", ...)                   // ["build", f, "--externals", m, "--target", "Win64", "--folder", "--gui"]
test("build singleFile console adds nothing", ...)
test("vulkan + win32 is an error", ...)         // {error: matches /Vulkan/ and /Win32/}
test("vulkan manifest falls back to d3d11 when missing", ...)
```

- [ ] **Step 2: Run them and see them fail** — `node --test tools/VSCodeExtension/test` → FAIL (module missing).

- [ ] **Step 3: Implement**

- `commandArgs.js` as specified.
- `package.json`: commands `blitzcs.runAuto` ("BlitzCS: Run (Auto)", `$(play)`), `blitzcs.runWin32` ("BlitzCS: Run Win32"), `blitzcs.runWin64` ("BlitzCS: Run Win64"); menu `editor/title/run` with the three (when `resourceLangId == blitzcs`, groups `navigation@1..3`); remove `blitzcs.run` from `editor/title`; keep `blitzcs.run` command (runs with `blitzcs.target`) bound to Ctrl+Alt+R; remove `blitzcs.buildGui`; the three settings from Global Constraints.
- `extension.js`: run commands call `buildArgs("run", ...)` with the fixed target (or the setting for `blitzcs.run`), show `error` with `showErrorMessage`, else `runCommandInTerminal`. `blitzcs.build` shows three `showQuickPick`s (target, layout, subsystem), each with the last choice (`context.globalState`, falling back to the settings) as the first item marked "(last used)"; Esc cancels. `loadCatalogFunctions` keeps reading the concrete `cli/runtime/Win64.json`.
- README: commands table and settings table.

- [ ] **Step 4: Run the tests** — `node --test tools/VSCodeExtension/test` → PASS (7). `node -e "require('./tools/VSCodeExtension/package.json')"` parses.

- [ ] **Step 5: Commit** `Add Auto/Win32/Win64 run button and build choices to the VS Code extension`

---

### Task 4: Install and check in Antigravity

- [ ] **Step 1:** Rebuild the `.vsix` (Task 2 script) and install: `antigravity --install-extension artifacts/vscode/blitzcs-0.1.0-win32-x64.vsix --force` (CLI in `C:\Users\marce\AppData\Local\Programs\Antigravity IDE\bin`).
- [ ] **Step 2:** Confirm the installed folder has `cli/runtime/Win32.json`, `cli/runtime/x86/SDL3.dll`, `cli/toolchain/runtime.win-x86` and the new `package.json` commands.
- [ ] **Step 3:** Ask the author to open a `.bb`, use the ▷ dropdown (Auto/Win32/Win64) and Build, and report what they see.
- [ ] **Step 4:** Update `docs/windows-build.md` (Run Win32 behavior and `BLITZCS_WORKING_DIRECTORY`) and commit `Document Win32 runs and the extension package script`.
