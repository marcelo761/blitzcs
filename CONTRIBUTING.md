# Contributing to BlitzCS

Start with a small change you can verify locally. For a bug, a short `.bb` program with the expected output or diagnostic makes a good reproducer.

## Build and test your checkout

Install Git and the **.NET 10 SDK**. See [`global.json`](global.json) for the SDK version policy. From the repository root on Windows or Linux, run:

```sh
dotnet build src/BlitzCS.CLI -c Release
dotnet run --project src/BlitzCS.CLI -c Release --no-build -- run samples/Hybrid/answer.bb
dotnet test tests/BlitzCS.Compiler.Tests -c Release
```

The sample prints `42`. These checks need no Python, native runtime setup, or game assets. The [managed CI workflow](.github/workflows/managed.yml) lists the other checks that run on both platforms.

## Find the right project

| If you are changing… | Start here | Test here |
| --- | --- | --- |
| BASIC syntax, semantics, diagnostics, or BASIC/C# interop | [`src/BlitzCS.Compiler`](src/BlitzCS.Compiler/) | [`tests/BlitzCS.Compiler.Tests`](tests/BlitzCS.Compiler.Tests/) |
| CLI commands, assembly output, or application packaging | [`src/BlitzCS.CLI`](src/BlitzCS.CLI/) | [`tests/BlitzCS.CLI.Tests`](tests/BlitzCS.CLI.Tests/) and the [Windows packaging checks](docs/windows-build.md#verification) |
| Native bindings and library ownership | [`src/BlitzCS.NativeInterop`](src/BlitzCS.NativeInterop/) | [`tests/BlitzCS.NativeInterop.Tests`](tests/BlitzCS.NativeInterop.Tests/). The C fixtures build on Linux with `cc`. |
| Blitz3D runtime, windowing, audio, or graphics | The matching `Blitz3DCS.*` project under [`src/`](src/) | The matching suite under [`tests/`](tests/) and a smoke test on the affected backend |

Keep `BlitzCS.Compiler` independent of engine-specific APIs. Implement Blitz3D behavior in the `Blitz3DCS.*` components and expose it to BASIC through [typed external functions](docs/external-functions.md). If your change crosses the BASIC/C#/native boundary, test any affected diagnostics, object lifetimes, and resource ownership. Document changes to public contracts in the relevant guide. The [compiler architecture](docs/architecture.md) describes the project boundaries.

## Choose the checks for your change

For a focused run, use `dotnet test tests/<project> -c Release` with the relevant project directory. For a full solution test run on Linux, install a C compiler available as `cc` and run:

```sh
dotnet test BlitzCS.slnx -c Release
```

Window and input tests use [SDL3](docs/install-sdl3.md), with Xvfb on headless Linux. Native audio tests use [FMOD Core](src/Blitz3DCS.Audio/README.md). For graphics changes, see the [Windows Direct3D 11 runtime guide](docs/windows-runtime-modernization.md) or the [Linux Vulkan build and smoke test](docs/linux-vulkan.md#build).

The additional Linux integration checks in [`scripts/verify.sh`](scripts/verify.sh) use Bash, Python 3, and ripgrep (`rg`) alongside the suite's native dependencies. The script builds the solution in Release, runs tests and samples, and checks compatibility fixtures.

### Changes to legacy behavior

1. Reduce the case to a small BASIC fixture. Cover the behavior being fixed and a relevant boundary or error case.
2. When the behavior can be compared with original Blitz3D, add or update a case in [`tests/Compatibility/`](tests/Compatibility/). Build the CLI in Release and run `python3 tools/differential.py`. Use `--manifest` to select a specific suite. See the [differential harness guide](docs/differential.md) for the original runner.
3. In your pull request, say whether the result came from local expectations, replayed captures, or a fresh run against the original compiler/runtime. Mark the original comparison as pending if you couldn't run it. Document deliberate differences and make unsupported behavior fail explicitly.

## Open an issue or pull request

For a [bug report](https://github.com/marcelo761/blitzcs/issues), include the smallest reproduction you can share, the exact command, expected and actual results, and your OS, architecture, BlitzCS version or commit, and .NET SDK version. For graphics or audio bugs, name the backend. Remove credentials and private data from logs.

For a patch, create a topic branch and open a [pull request](https://github.com/marcelo761/blitzcs/pulls) against `main`. Keep unrelated formatting and refactors out of the diff. Use descriptive commit messages and preserve shared history and milestone tags. Before submitting, run `git diff --check` and review the staged diff with `git diff --cached`.

In the pull request, explain what changed and why, list the tests you ran and their results, and call out behavior changes or checks you couldn't run.

If GitHub offers a private reporting channel for the repository, use it for suspected vulnerabilities. Keep exploit details and credentials out of public issues.

## Licensing and attribution

Submit work you have the right to contribute. Unless explicitly agreed otherwise, original contributions are submitted under Apache-2.0 as described in [`LICENSING.md`](LICENSING.md). Contributors retain their copyright. For third-party material, record its source, preserve license and copyright notices, and update [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) when needed. The bundled FMOD binaries remain under Firelight Technologies' license terms.

Use small, redistributable fixtures and document how generated fixtures were made and licensed. Keep original Blitz3D executables, SCP game assets and source snapshots, downloaded SDKs, credentials, and local development files out of the patch.
