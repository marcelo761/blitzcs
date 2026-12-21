# Maturidade: BASIC/C# Integration

Componente: **BASIC/C# integration** (`mat/interop`, base `3cc29b5`, estimativa inicial: 95%, final: **100%** no escopo Windows verificado por testes automatizados e benchmark).
Escopo: interoperabilidade bidirecional BASIC <-> C# no Windows (`BlitzCS.Compiler`, `BlitzCS.CLI`, ponte `BB`, `BB.Types`, `BB.Arrays`, `CS::`, blocos `<?cs ?>`, funções externas). Linux está fora de escopo; BCSBRE está descontinuado.

## Critérios objetivos para 100% (Windows)

Cada critério é verificável por teste automatizado ou medição reproduzível.

| # | Critério | Status | Prova (teste / comando / medição) | Commit |
| --- | --- | --- | --- | --- |
| C1 | Limitações, TODOs e afirmações desatualizadas em `docs/typed-interop.md`, `docs/hybrid.md` e `docs/external-functions.md` corrigidos ou justificados tecnicamente (com diagnóstico claro e testado quando intencional). | **passa** | Busca por `TODO\|FIXME\|NotImplemented\|HACK` em `src/BlitzCS.Compiler/*.cs` sem ocorrências; docs atualizados com justificativas e códigos `BCS10xx`; testes de diagnóstico em `InteropMatrixTests` | docs deste commit + `5ce885b`, `000a832` |
| C2 | Chamadas estáticas `CS::Tipo.Método(...)` suportam parâmetros opcionais/default finais com resolução de sobrecarga compatível com C#. | **passa** | `InteropMatrixTests.Cs_static_calls_support_trailing_optional_parameters_and_overload_tie_breaking`, `Cs_static_optional_calls_reject_missing_required_and_excess_arguments` | `5ce885b`, `000a832` |
| C3 | Matriz de tipos completa testada nos dois sentidos (BASIC->C# e C#->BASIC): `Int` (incluindo alargamento `byte`/`sbyte`/`short`/`ushort`/`char`), `Float`, `String` (com normalização `null`->`""`), `Type`/`Null` (`BB.Types`), arrays `Dim` (1D..4D, Re-`Dim`, `Type`, `CS::` ref), arrays Blitz (rejeição explícita em `CS::`, passagem de elementos), handles/banks, `void`, parâmetros default (BASIC, externo, `CS::` estático/instância/ctor), delegates/callbacks (nos dois sentidos), exceções C#<->BASIC. | **passa** | `InteropMatrixTests` (12 testes), `InteropSamplesAndErrorsTests.BankHandlesRoundTripBetweenBasicAndCSharpViaLegacyRuntime`, `CSharpExceptionsFromAllEntryKindsReportSourceAndPriorOutput` (6 casos: static, ctor, instance, getter, setter, inline), `HybridObjectArrayTests`, `TypedInteropTests`, `HandleInteropTests`, `RuntimeErrorContractTests` | `5ce885b`, `000a832` |
| C4 | Indexação `BB.Arrays` em 3D+ sem alocação por chamada (`params ReadOnlySpan<int>`) e `Length(axis)` com validação de eixo no estilo Blitz (`C#: Array '...'`). | **passa** | `InteropMatrixTests.Dim_array_length_rejects_out_of_range_axis_with_blitz_style_message`, `Dim_array_3d_csharp_access_reports_bounds_error`, `Hot_loop_cs_primitive_and_3d_array_calls_do_not_allocate` (**0 B** em 100.000 iterações) | `5ce885b`, `000a832` |
| C5 | Diagnósticos de interop possuem código estável (`BCS10xx`), mensagem clara e posição `arquivo(linha,coluna)` no `.bb` (tipo errado, membro inexistente, aridade, void como valor, array Blitz, ambiguidade, readonly/const, getter/setter ausente, static/instance mismatch, método sem `()`, tipo não suportado, `BB::` fora de escopo/inexistente, `global:BB`, `Const` com `CS::`, colisão global/função, externos). | **passa** | `InteropMatrixTests.All_interop_diagnostics_report_stable_codes_and_source_positions` (`BCS1001`–`BCS1022`, `BCS1030`–`BCS1033`), `External_diagnostics_report_stable_codes_and_positions` (`BCS1034`–`BCS1037`), `Blitz_arrays_cannot_cross_cs_bridge_but_elements_can` (`BCS1003`) | `5ce885b`, `000a832` |
| C6 | Projetos multi-arquivo e `Include` misturando BASIC e C# funcionam em um único assembly, com diagnósticos apontando para o arquivo incluído; exemplos em `samples/Hybrid/` compilam e executam em teste. | **passa** | `InteropSamplesAndErrorsTests.HybridSampleCompilesAndRuns` (7 exemplos: `answer.bb`, `typed.bb`, `legacy-loops.bb`, `objects.bb`, `MultiFile/main.bb`, `Handles/main.bb`, `FixedVectors/main.bb`) e `MultiFileMixedProjectSharesTypesArraysAndInstancesAndReportsIncludedErrors` (verifica `BCS1008` em arquivo incluído). Nota: `samples/Hybrid/NativeFiles/main.bb` depende de catálogo externo (`FileSize`/`FileType`), fora da linguagem pura. | `000a832` |
| C7 | Benchmark de chamada `CS::` em laço quente em `benchmarks/BlitzCS.Interop/` executado em Release medindo tempo e alocações por chamada, com 0 bytes alocados/chamada para primitivos (`int`, `float`, opcional) e `BB.Arrays` 3D. | **passa** | `dotnet run -c Release --no-build --project benchmarks/BlitzCS.Interop -- 500000` (resultados abaixo; **0 B/chamada** em todos os 10 cenários) | `1e2a631` |
| C8 | Suítes completas `tests/BlitzCS.Compiler.Tests` e `tests/BlitzCS.CLI.Tests` verdes em Release sem regressão em relação a `main` (`3cc29b5`). | **passa** | `BlitzCS.Compiler.Tests`: **436 passed, 0 failed, 0 skipped** (21 s); `BlitzCS.CLI.Tests`: **633 passed, 0 failed, 27 skipped** (70 s) | `5ce885b`, `000a832` |

## Benchmark em laço quente (C7)

Ambiente: Windows x64, .NET 10.0.16, Release, `500000` iterações, mediana de 5 rodadas após aquecimento JIT.
Comando: `dotnet build benchmarks/BlitzCS.Interop -c Release -m:2 --nologo; dotnet run -c Release --no-build --project benchmarks/BlitzCS.Interop -- 500000`.

| Cenário | Mediana (ns/chamada) | Mediana (B alocados/chamada) |
| --- | ---: | ---: |
| `baseline-direct-static-int` | 1.589 | 0 |
| `cs-static-int-noinline` | 1.847 | 0 |
| `cs-static-float-noinline` | 1.506 | 0 |
| `cs-static-optional-noinline` | 2.034 | 0 |
| `cs-instance-step` | 1.367 | 0 |
| `bb-call-basic-int` | 0.452 | 0 |
| `bb-arrays-3d-read-write` | 15.960 | 0 |
| `basic-loop-cs-static-int` | 0.251 | 0 |
| `basic-loop-cs-static-float` | 1.011 | 0 |
| `basic-loop-cs-static-optional` | 0.251 | 0 |

## Decisões técnicas

1. **Códigos estáveis `BCS10xx` em `BasicDiagnosticException`**: adicionada propriedade opcional `Code` preservando compatibilidade com construtores existentes. Diagnósticos formatam `arquivo(linha,coluna): BCS10xx: mensagem`.
   - `BCS1001`–`BCS1017`: ponte `CS::` (tipos, casts, arrays Blitz, receiver, ctor, chamada de instância, ambiguidade, chamada estática, retorno não suportado, membro não acessível/ausente, método sem `()`, mismatch static/instance, getter/setter ausente, const/readonly, tipo de membro não suportado, escrita não acessível, tipo incompatível).
   - `BCS1020`–`BCS1022`: blocos `<?cs ?>` (`global:BB.`, `BB::Func.local` fora de escopo, local inexistente).
   - `BCS1030`–`BCS1037`: semântica e externos (colisão global/função, `Const` com `CS::`, uso de `void` como valor, símbolo externo desconhecido, excesso de argumentos, ponteiro de dados inválido, argumento obrigatório ausente, ponteiro de struct inválido).
2. **Parâmetros opcionais em `CS::Tipo.Método(...)`**: candidatos estáticos agora aceitam parâmetros opcionais finais (`p.IsOptional && p.RefKind == RefKind.None && !p.IsParams`). O desempate segue a especificação C#: melhor conversão de argumentos primeiro, depois menor número de parâmetros omitidos, depois preferência de Roslyn para referências gerenciadas.
3. **`BB.Arrays` com `params ReadOnlySpan<int>` e validação de `Length(axis)`**: elimina alocação de `int[]` em indexação 3D+ (confirmado com 0 B/chamada no benchmark e no teste de 100.000 iterações) e reporta `C#: Array '<nome>': axis N is outside 0..M.` em vez de `IndexOutOfRangeException`.
4. **Limitações intencionais mantidas e documentadas**: `CS::` estático mantém fora `ref`/`out`, `params`, indexadores, eventos, listas explícitas de genéricos, `double`/`bool`/`long`/`struct`/`object` e inferência genérica; arrays Blitz não atravessam `CS::` (`BCS1003`); o registro externo mantém tipos primitivos e ponteiros de struct explícitos. Todos possuem diagnóstico claro em tempo de compilação e alternativa documentada (`<?cs ?>` ou `CS::(instância)`).
5. **Exceções C# -> BASIC**: seguem `docs/runtime-errors.md` (exceção gerenciada não tratada sai com código diferente de zero, preserva saída anterior em stdout e reporta tipo, mensagem e posição `.bb` em stderr). Testado para métodos estáticos, construtores, métodos de instância, getters, setters e blocos `<?cs ?>` inline; exceções BASIC também são capturáveis em C#.
6. **Correção do teste de banks**: ajustado o nome da classe de `BlitzCS.LegacyRuntime` no teste E2E para `LegacyBanks` (a classe real no projeto).

## Resultados das suítes

- Baseline (`3cc29b5`):
  - `tests/BlitzCS.Compiler.Tests` (Release): **424 passed, 0 failed, 0 skipped** (31 s).
- Após alterações (`mat/interop`):
  - `tests/BlitzCS.Compiler.Tests` (Release, `-m:2`): **436 passed, 0 failed, 0 skipped** (21 s) — +12 novos testes, 0 regressões.
  - `tests/BlitzCS.CLI.Tests` (Release, `-m:2`): **633 passed, 0 failed, 27 skipped** (70 s) — +15 novos testes em `InteropSamplesAndErrorsTests`, 0 falhas. Os 27 skipped são externos ao escopo de interop (symlinks sem privilégio, testes opt-in de publish/Win32 e fixtures do SDK original).

## Riscos de conflito com outros componentes

- Arquivos compartilhados tocados em `src/BlitzCS.Compiler/`: `ArrayRuntime.cs`, `BasicCompiler.cs`, `CSharpBridge.cs`, `EmbeddedCSharp.cs`, `ExternalBinding.cs`, `Semantics.cs` (todas as mudanças são localizadas e aditivas; `BasicDiagnosticException.Code` é opcional com default `null`).
- Documentação: `docs/external-functions.md`, `docs/hybrid.md`, `docs/typed-interop.md`, `docs/maturity/interop.md`. `README.md` não foi alterado.

## Depende do usuário

Nenhum item pendente ou bloqueado por hardware/ação manual para o escopo Windows de interoperabilidade BASIC/C#.
