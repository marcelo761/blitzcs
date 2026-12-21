# Runtime error contract

BlitzCS matches Blitz3D V1.118 for uncaught runtime errors in compiled BASIC
programs. A program that finishes normally exits with status `0`. A compile or
emission failure is reported by the `blitzcs build` command with a nonzero
status and a diagnostic on standard error.

When an uncaught runtime failure occurs inside the generated
`BlitzProgram.Main()` entry point (for example an array bounds violation,
`Out of data`, `Object does not exist`, `Return without Gosub`, `RuntimeError`,
or an exception crossing the C# bridge):

1. `Console.Out` is flushed so output written before the failure is preserved.
2. Any active graphics window registered via `AppContext`
   (`Blitz3DCS.CloseGraphics`, registered by `LegacyGraphics.Graphics3D`) is
   closed cleanly before the error is shown.
3. On Windows (default behavior), a native Win32 `MessageBoxW` is displayed with
   caption `Error!`, message text `error.Message`, and `MB_OK` (`0u`), matching
   the Blitz3D V1.118 runtime dialog (class `#32770`, title `Error!`, single
   `OK` button, no icon). No Windows Application Error (`0xE0434352`) dialog is
   raised.
4. When `BLITZCS_ERROR_DIALOG=0` is set (or on non-Windows hosts), no dialog is
   shown; instead `Error!: <message>` followed by the full exception and mapped
   `.bb` stack trace is written to standard error and flushed.
5. In both modes, the process exits with status `0`, matching Blitz3D V1.118
   for Blitz runtime errors. Integer divide/modulo by zero
   (`DivideByZeroException`) exits with `0xC0000094` (`3221225620`,
   `STATUS_INTEGER_DIVIDE_BY_ZERO`), matching Blitz3D V1.118's native SEH
   termination status without triggering a Windows Application Error dialog.

The `BlitzProgram.Main()` entry point stays decoupled from optional windowing
assemblies through the `AppContext` callback `Blitz3DCS.CloseGraphics`, the
same pattern used for `Blitz3DCS.WindowClosed`. Hosted execution
(`BasicCompiler.CompileHosted` / `BlitzProgram.Run`) continues to propagate
exceptions to its host.

The integration tests in `RuntimeErrorContractTests` exercise the contract at
the executable boundary with `BLITZCS_ERROR_DIALOG=0`: successful completion,
a BASIC array bounds failure after prior output, and an exception raised by a
C# method called from BASIC.

## RuntimeError externo (Milestone 9)

O catálogo `samples/Native/runtime.json` registra a implementação real de
`BlitzCS.LegacyRuntime.LegacyErrors.RuntimeError`. O serviço lança uma exceção
gerenciada com a mensagem fornecida; o ponto de entrada gerado captura a falha,
fecha a janela gráfica ativa e exibe o diálogo `Error!` (ou grava em stderr com
`BLITZCS_ERROR_DIALOG=0`), encerrando com status `0` e mantendo a posição `.bb`
na stack. Registro e empacotamento são opt-in, documentados em
[external-functions.md](external-functions.md). O núcleo não fornece mock nem
implementação silenciosa dos comandos de engine.
