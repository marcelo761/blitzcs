# Maturidade — BlitzBasic Compiler (Windows)

Este documento registra os critérios objetivos, as evidências automatizadas e as divergências conhecidas do componente **BlitzBasic compiler** (`src/BlitzCS.Compiler`, `tools/original_blitz3d_adapter.py`, `tools/differential.py`, `tests/Compatibility/`) no Windows.

Referência de execução nativa: Blitz3D V1.118 oficial (`BLITZ3D_HOME = D:\SSD_SATA\_blitz3d-original\Blitz3D-V1.118`), runtime SoLoud.

## Critérios objetivos para 100%

| # | Critério | Verificação automatizada | Status | Resultado medido | Commit |
| --- | --- | --- | --- | --- | --- |
| C1 | `tools/original_blitz3d_adapter.py` executa **nativamente no Windows** usando apenas `BLITZ3D_HOME` (sem Wine), preservando o modo Wine para outras plataformas; testes unitários de `tools/tests` e `tests/differential/test_original_adapter.py` passam. | `python -m unittest discover -s tools/tests -v` e `python -m unittest tests/differential/test_original_adapter.py -v` + execução real contra `BLITZ3D_HOME` | Passa | `tools/tests`: **2/2 OK**; `test_original_adapter.py`: **20/20 OK**; 474 fixtures reais executadas nativamente sem Wine (**0 adapter_error** após correções) | `bb16a2e`, `ede8ec4` |
| C2 | `tools/differential.py` executa adaptadores `.py` nativamente no Windows e mantém compatibilidade com executáveis arbitrários; testes de harness passam. | `python -m unittest tests/differential/test_harness.py tests/differential/test_external_harness.py -v` | Passa | **11/11 OK** (`test_harness.py` + `test_external_harness.py`, total 31/31 junto com `test_original_adapter.py`) | `bb16a2e` |
| C3 | Corpus diferencial ampliado com **>= 300 fixtures novas** comparadas contra o Blitz3D V1.118 original cobrindo formatação de floats, conversões, overflow/wrap 32 bits, divisão por zero, `Mod`/`Shl`/`Shr`/`Sar`, precedência/booleano bitwise, strings/CP1252 (bytes 128–255), `Select`/`Case`, laços, `Goto`/`Gosub`/`Return`, `Data`/`Read`/`Restore`, `Dim`/arrays de `Type`, blitz arrays `[n]`, `Type`/handles, `Const`, escopo/defaults/coerção, recursão, `Include` e paridade de erros de compilação. | `tools/differential.py --manifest tests/Compatibility/<novo>.json --original-runner tools/original_blitz3d_adapter.py --require-original` | Passa | **9 manifests novos, 381 fixtures novas** com `expected_phase` e `expected_stdout` capturados do Blitz3D V1.118 nativo (`floats_format`: 45, `conversions_overflow`: 40, `operators_bitwise`: 45, `strings_core`: 25, `strings_runtime`: 36, `control_flow_loops`: 45, `data_arrays_types`: 45, `scope_const_functions`: 40, `compile_errors_parity`: 60) | `6fd0766` |
| C4 | **0 mismatch não intencional** e **0 adapter_error** em todos os manifests (novos e antigos) executados contra o Blitz3D V1.118 nativo; divergências reais intencionais explicitamente documentadas com motivo e código de saída preservado. | Execução em lote dos 15 manifests antigos puros/runtime + 9 manifests novos contra `BLITZ3D_HOME` | Passa | **474 fixtures**: **457 exact match**, **17 divergências intencionais documentadas** (16 `exit_code=0` vs não zero em `runtime_error` + 1 guarda de segurança em `Dim` negativo), **0 mismatch não intencional**, **0 adapter_error** | `ede8ec4`, `9b9f397`, `6fd0766` |
| C5 | Cada divergência encontrada no compilador/runtime é corrigida na causa raiz com teste de regressão em `tests/BlitzCS.Compiler.Tests`. | `dotnet test tests/BlitzCS.Compiler.Tests -c Release --filter DifferentialParityRegressionTests` | Passa | **13/13** novos testes de regressão passaram (`Int(string)` saturante, comparações float `NaN` x87, ordenação CP1252 sem sinal, `BasicCompiler.ReadSourceFile` UTF-8 estrito + fallback CP1252) | `9b9f397` |
| C6 | Causa raiz do teste instável `ArrayCompilerTests.RepeatedArrayAccessDoesNotAllocateIndexBuffers` identificada e corrigida, estável em **50 execuções consecutivas**. | Loop de 50 execuções de `dotnet test tests/BlitzCS.Compiler.Tests -c Release --no-build --filter RepeatedArrayAccessDoesNotAllocateIndexBuffers` | Passa | **50/50 passaram (0 falhas)**; causa raiz já corrigida no commit `97d0c08` (warmup de 100 iterações antes de medir e limite `< 200_000` bytes contra alocações pontuais de JIT/loading) | `97d0c08` |
| C7 | Suítes `tests/BlitzCS.Compiler.Tests` e `tests/BlitzCS.CLI.Tests` verdes em Release (0 falhas). | `dotnet test tests/BlitzCS.Compiler.Tests -c Release -m:2 --no-build` e `dotnet test tests/BlitzCS.CLI.Tests -c Release -m:2` | Passa | `BlitzCS.Compiler.Tests`: **437 passed, 0 failed, 0 skipped** (24 s); `BlitzCS.CLI.Tests`: **618 passed, 0 failed, 27 skipped** (1 m 23 s; skips pré-existentes de opt-in publish/Win32/symlinks/SDK) | `9b9f397`, `6fd0766` |

## Resultados por manifest (Blitz3D V1.118 nativo)

### Manifests existentes (15 executados no escopo do compilador)

| Manifest | Fixtures | Match | Divergência intencional | Adapter error | Observação |
| --- | ---: | ---: | ---: | ---: | --- |
| `constants.json` | 13 | 13 | 0 | 0 | — |
| `controls.json` | 1 | 1 | 0 | 0 | — |
| `data.json` | 3 | 3 | 0 | 0 | — |
| `fixtures.json` | 15 | 14 | 1 | 0 | `upper-bound-error`: exit `0` original vs não zero BlitzCS |
| `goto_gosub.json` | 4 | 4 | 0 | 0 | — |
| `handles.json` | 7 | 7 | 0 | 0 | — |
| `lifetime.json` | 10 | 10 | 0 | 0 | — |
| `milestone9.json` | 6 | 6 | 0 | 0 | — |
| `milestone11.json` | 2 | 2 | 0 | 0 | — |
| `milestone18.json` | 1 | 1 | 0 | 0 | Com `--externals samples/LegacyMemory/banks.json` |
| `milestone19.json` | 7 | 1 | 6 | 0 | Com `--externals samples/LegacyStrings/runtime.json`; 6 `runtime_error` exit `0` vs não zero |
| `multifile.json` | 5 | 5 | 0 | 0 | — |
| `numeric.json` | 3 | 3 | 0 | 0 | — |
| `objects.json` | 3 | 3 | 0 | 0 | — |
| `vectors.json` | 13 | 13 | 0 | 0 | — |
| **Subtotal existentes** | **93** | **86** | **7** | **0** | `milestone12`/`17`/`20` dependem de assets/áudio/janela externos (fora do escopo puro do compilador) |

### Novos manifests do corpus (9 manifests, 381 fixtures)

| Manifest | Fixtures | Match | Divergência intencional | Adapter error | Observação |
| --- | ---: | ---: | ---: | ---: | --- |
| `floats_format.json` | 45 | 45 | 0 | 0 | 9 fixtures ajustadas para aritmética decimal (ver nota sobre notação científica) |
| `conversions_overflow.json` | 40 | 40 | 0 | 0 | 2 divergências corrigidas (`Int(string)` saturante) |
| `operators_bitwise.json` | 45 | 45 | 0 | 0 | 1 divergência corrigida (`NaN` em comparações float) |
| `strings_core.json` | 25 | 25 | 0 | 0 | 9 divergências corrigidas (CP1252 + ordenação byte sem sinal); 1 `adapter_error` corrigido (`0x81`) |
| `strings_runtime.json` | 36 | 30 | 6 | 0 | `--externals samples/LegacyStrings/runtime.json`; 2 corrigidas (CP1252); 6 `runtime_error` exit `0` vs não zero |
| `control_flow_loops.json` | 45 | 45 | 0 | 0 | `cf-select-default-first` e `cf-for-next-var`: `compile_error` em ambos |
| `data_arrays_types.json` | 45 | 41 | 4 | 0 | 3 `runtime_error` exit `0` vs não zero (`dt-data-out-of-data`, `dt-dim-oob-2d`, `dt-vec-oob-rt`) + 1 guarda (`dt-dim-neg-bound`) |
| `scope_const_functions.json` | 40 | 40 | 0 | 0 | Inclui `Include` em subpasta, aninhado, deduplicado, case-insensitive |
| `compile_errors_parity.json` | 60 | 60 | 0 | 0 | 1 `adapter_error` corrigido (diagnóstico `"":65536:...`); `ce-unclosed-string` e `ce-int-div-min-neg1` executam em ambos |
| **Subtotal novos** | **381** | **371** | **10** | **0** | **0 mismatch não intencional**, **0 adapter_error** |

> Nota de método: os 9 manifests novos passaram pela rodada inicial completa contra o Blitz3D V1.118 nativo (`task-120`, 347/381 match inicial, 3 `adapter_error`, 31 diferenças). Após as correções em `ede8ec4` e `9b9f397`, todas as 30 fixtures que haviam falhado/mudado foram reexecutadas contra o original (`retest_30.py`: **29/29 match**, 1 divergência intencional de exit code `dt-vec-oob-rt`), e os `expected_stdout` dos 9 manifests foram preenchidos a partir das capturas nativas reais do Blitz3D V1.118.

## Bugs reais encontrados e corrigidos

1. **`Int(string)` com wraparound em vez de saturação** (`src/BlitzCS.Compiler/CompatibilityRuntime.cs`, `Semantics.cs`, commit `9b9f397`):
   `Int("2147483648")` produzia `-2147483648` e `Int("4294967295")` produzia `-1` no BlitzCS, enquanto o Blitz3D V1.118 (CRT `atoi`/`strtol`) satura em `2147483647` / `-2147483648`. Corrigido no runtime emitido e no constant folding.
2. **Comparações float com `NaN`** (`src/BlitzCS.Compiler/CompatibilityRuntime.cs`, `CSharpEmitter.cs`, `Semantics.cs`, commit `9b9f397`):
   No x87 do Blitz3D V1.118 (`fcompp`/`fnstsw`/`sahf` sem teste de paridade), `NaN` retorna `1` para `=`, `>`, `>=` e `0` para `<>`, `<`, `<=`. BlitzCS agora replica exatamente esse comportamento via helpers inline `__BlitzFloatEq`/`Ne`/`Gt`/`Ge` (avaliando cada operando uma única vez) e em `CompareConstant`.
3. **Ordenação de strings por UTF-16 em vez de bytes CP1252 sem sinal** (`src/BlitzCS.Compiler/CompatibilityRuntime.cs`, `CSharpEmitter.cs`, `Semantics.cs`, commit `9b9f397`):
   `Chr(128)` (`€`, `U+20AC`) era comparado como maior que `Chr(255)` (`ÿ`, `U+00FF`). Corrigido com mapeamento direto dos 27 bytes altos divergentes (`__BlitzByte` / `__BlitzCompareString` e `Cp1252Byte` / `CompareCp1252Strings`), sem dependência de `CodePagesEncodingProvider` nos assemblies emitidos.
4. **Leitura de fontes `.bb` sempre como UTF-8** (`src/BlitzCS.Compiler/BasicCompiler.cs`, `IncludeResolver.cs`, `src/BlitzCS.CLI/CliApplication.cs`, `src/BlitzCS.CLI/InMemoryProgramRunner.cs`, commit `9b9f397`):
   Bytes CP1252 (`0x80`–`0xFF`, ex.: `0x80` e `0xE9`) viravam `U+FFFD` e passavam a ser iguais entre si. Adicionado `BasicCompiler.ReadSourceFile`, que aceita BOM UTF-8 e UTF-8 estrito (preservando projetos híbridos como `Olá 🌱`) e faz fallback para Windows-1252 sem perdas (incluindo `0x81`, `0x8D`, `0x8F`, `0x90`, `0x9D`).
5. **Três lacunas do adaptador nativo** (`tools/original_blitz3d_adapter.py`, commit `ede8ec4`):
   - Reconhecimento da mensagem `"Blitz array index out of bounds"` para vetores fixos `[n]`.
   - Regex de diagnóstico de compilação aceitando nome de arquivo vazio (`"":65536:65536:65536:65536:...` em `ce-data-nonconst`).
   - Codec CP1252 sem perdas para os 5 bytes indefinidos (`0x81`, `0x8D`, `0x8F`, `0x90`, `0x9D`), alinhado ao Windows-1252 do .NET.

## Divergências intencionais e diferenças de dialeto documentadas

- **Código de saída em erros de runtime**: quando o Blitz3D V1.118 exibe um diálogo `Error!` (ex.: `Array index out of bounds`, `Blitz array index out of bounds`, `Out of data`, `parameter must be positive`/`greater than 0`), o executável original encerra com `exit_code = 0`. O BlitzCS lança exceção gerenciada e encerra com código não zero (preservando o comportamento de falha explícita em 16 fixtures: `upper-bound-error`, 6 em `milestone19.json`, 6 em `strings_runtime.json`, `dt-data-out-of-data`, `dt-dim-oob-2d`, `dt-vec-oob-rt`).
- **Dimensão negativa em `Dim`** (`dt-dim-neg-bound`): no original, `Dim a%(-1)` aloca 0 bytes sem erro e `Dim b%(-2)` falha com `0xC0000005` (`ACCESS_VIOLATION`). O BlitzCS rejeita explicitamente qualquer limite negativo em `Dim` com `InvalidOperationException` (contrato de segurança já documentado em `docs/legacy-language.md`).
- **Notação científica em literais float (`e`/`E`)**: o lexer do Blitz3D V1.118 rejeita literais como `1e-7`, `1e12` e `2.5E+2` na compilação. O BlitzCS mantém suporte deliberado como extensão usada pelo teste existente `ControlFlowTests.cs` (`Step 3e9`); os testes de formatação científica de `Str()`/`Print` em `floats_format.json` geram esses valores via aritmética decimal e coincidem byte a byte com o original.
- **Acesso `\campo` após expressão entre parênteses** (ex.: `(First N)\v`): rejeitado pelo parser do Blitz3D V1.118 (`Expecting end-of-file`), aceito pelo BlitzCS. As fixtures de navegação `Type` em `data_arrays_types.json` atribuem o resultado a uma variável local antes de acessar `\v`.
- **Testes fora do escopo do compilador puro**: `milestone12.json` (assets `BLITZCS_M12_ROOT`), `milestone17.json` (áudio `samples/Audio/scp.json`) e `milestone20.json` (janela/entrada SDL3) pertencem aos componentes de runtime/áudio/janela.

## Depende do usuário

Nada bloqueando os critérios de maturidade do compilador no Windows: todas as verificações automatizadas foram executadas neste ambiente com `BLITZ3D_HOME` nativo. (A atualização da tabela agregada em `README.md` fica com o coordenador.)

## Rodada 3 — Reexecução integrada contra o Blitz3D V1.118 nativo

Executado fora de sandbox sobre o código integrado (`2febaed`) com `BLITZ3D_HOME = D:\SSD_SATA\_blitz3d-original\Blitz3D-V1.118` (`blitzpath = BLITZ3D_HOME`).

- **Probe inicial** (`probe.bb` contendo apenas `End`): `blitzcc.exe +q -o probe.exe probe.bb` → `exit=0`, `85 ms`; `probe.exe` → `exit=0`, `721 ms`.
- **Execução completa de todos os 27 manifests** (`tests/Compatibility/*.json`) via `tools/differential.py --original-runner tools/original_blitz3d_adapter.py --require-original --timeout 30`:
  - **26 manifests comparados ao original** (após o fix `e5698ac`): **482 fixtures**, **465 exact match**, **17 divergências intencionais documentadas** (16 `runtime_error` exit `0` vs não zero + 1 guarda `dt-dim-neg-bound`), **0 mismatch não intencional**, **0 adapter_error**, **0 local_fail**.
  - `milestone12.json` (`--externals samples/Native/blitz3dcs.json`, assets preparados com `tools/prepare_native_fixtures.py artifacts/m12-assets`): **5/5 exact match** contra o Blitz3D V1.118 nativo.
  - `milestone17.json` (`--externals samples/Audio/scp.json`): na primeira passagem falhou com `Duplicate external BASIC name 'MilliSecs'` (entrada não ligada duplicada em `samples/Audio/scp.json`, linha 287, ao lado da implementação ligada na linha 193, introduzida no histórico em `39f4a7a`). Removida a entrada duplicada com teste de regressão `ExternalApiProfileTests.AudioScpCatalogLoadsWithoutDuplicateExternalNames` (`e5698ac`). Reexecução: **3/3 exact match**.
  - `milestone20.json` (`--externals samples/LegacyInput/runtime.json`, sem equivalente no original): requer `SDL_VIDEO_DRIVER=dummy` e `artifacts/native/win-x64` no `PATH` (sem `SDL3.dll` no `PATH` falha com `DllNotFoundException`). Com `PATH` configurado: **1/1 local_pass** (`comparison_pending`).
  - **Total geral (27 manifests)**: **483/483 local_pass**, **0 local_fail**, **0 mismatch não intencional**, **0 adapter_error**.
- **Suítes de teste (Release, `-m:2`)**:
  - `dotnet test tests/BlitzCS.Compiler.Tests -c Release -m:2 --nologo` → **453 passed, 0 failed, 0 skipped** (25 s).
  - `dotnet test tests/BlitzCS.CLI.Tests -c Release -m:2 --nologo` → **650 passed, 0 failed, 27 skipped** (1 m 10 s; skips pré-existentes de symlink/publish/SDK/BCSBRE).

