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
| C7 | Benchmark de chamada `CS::` em laço quente em `benchmarks/BlitzCS.Interop/` executado em Release medindo tempo e alocações por chamada, com 0 bytes alocados/chamada para primitivos (`int`, `float`, opcional) e `BB.Arrays` 3D, sem eliminação pelo JIT. | **passa** | `dotnet run -c Release --no-build --project benchmarks/BlitzCS.Interop -- 500000` (resultados abaixo; **0 B/chamada** em todos os 11 cenários, com `[NoInlining]` e checksums conferidos) | `1e2a631`, `2423342` |
| C8 | Suítes completas `tests/BlitzCS.Compiler.Tests` e `tests/BlitzCS.CLI.Tests` verdes em Release sem regressão em relação a `main` (`3cc29b5`). | **passa** | `BlitzCS.Compiler.Tests`: **440 passed, 0 failed, 0 skipped** (37 s); `BlitzCS.CLI.Tests`: **633 passed, 0 failed, 27 skipped** (2 m 13 s) | `8f0933f` |
| C9 | Leituras/escritas/chamadas estáticas `CS::` sem parênteses encadeiam através de campos, propriedades e métodos de instância (`CS::T.Prop.Metodo()`, `CS::T.Campo.Prop`, `CS::T.Campo.Prop = v`). | **passa** | `InteropMatrixTests.Cs_static_member_reads_chain_through_fields_properties_and_methods` (inclui `BCS1004`, `BCS1010`, `BCS1011`, `BCS1012`, `BCS1014`) | `8f0933f` |
| C10 | `BlitzBridgeProbe` emite formas reais de `BB.Types` e `BB.Arrays` (incluindo `Dim` em blocos condicionais do main e campos de vetor fixo) e `__BlitzArray<T>` é `public` (membros `internal`) para assinaturas `public` em módulos C#. | **passa** | `InteropMatrixTests.Bridge_probe_exposes_real_bb_types_and_bb_arrays_shapes_to_csharp_modules` | `8f0933f` |
| C11 | `ParseCSharpType` aceita genéricos fechados (incluindo aninhados e `System.Tuple<...>`) e arrays; rejeita `T?`, tuplas `(...)`, genéricos abertos `<>`, `ValueTuple`, `Nullable<T>`, `System.Object`, `bool`, `double` e `long` com `BCS1001` e linha/coluna. | **passa** | `InteropMatrixTests.Csharp_type_syntax_supports_closed_generics_and_rejects_unsupported_types_with_bcs1001` (14 casos negativos + positivos) | `8f0933f` |
| C12 | Igualdade `=`/`<>` entre instância de `Type` BASIC e referência C# compatível (`CS::__BlitzObject`, nos dois sentidos) compara identidade CLR (`ReferenceEquals`); `Type` vs `Null` mantém semântica de objeto apagado (`__BlitzObject.Equal`). | **passa** | `InteropMatrixTests.Equality_compares_basic_type_instances_and_compatible_csharp_references_by_identity` (inclui pós-`Delete` e rejeição de tipos incompatíveis) | `8f0933f` |

## Benchmark em laço quente (C7)

Ambiente: Windows x64, .NET 10.0.16, Release, `500000` iterações, mediana de 5 rodadas após aquecimento JIT.
Comando: `dotnet build benchmarks/BlitzCS.Interop -c Release -m:2 --nologo; dotnet run -c Release --no-build --project benchmarks/BlitzCS.Interop -- 500000`.

Na segunda rodada, `BasicLoopTarget.Add`, `AddF` e `AddOpt` receberam `[MethodImpl(MethodImplOptions.NoInlining)]` e os resultados são gravados em globais e somados ao `checksum` para impedir eliminação de loop pelo JIT (os 0,251 ns anteriores refletiam dobramento para forma fechada). Um cenário adicional `basic-loop-cs-static-int-inlined` usa recorrência não fechada para medir o caminho inline.

| Cenário | Mediana (ns/chamada) | Mediana (B alocados/chamada) | Checksum |
| --- | ---: | ---: | ---: |
| `baseline-direct-static-int` | 2.207 | 0 | 12250000 |
| `cs-static-int-noinline` | 2.471 | 0 | 12250000 |
| `cs-static-float-noinline` | 2.118 | 0 | 875000 |
| `cs-static-optional-noinline` | 2.202 | 0 | 10500000 |
| `cs-instance-step` | 1.247 | 0 | 3500000 |
| `bb-call-basic-int` | 0.505 | 0 | 12250000 |
| `bb-arrays-3d-read-write` | 25.186 | 0 | 3500000 |
| `basic-loop-cs-static-int-noinline` | 2.083 | 0 | 12250000 |
| `basic-loop-cs-static-float-noinline` | 2.191 | 0 | 875000 |
| `basic-loop-cs-static-optional-noinline` | 2.156 | 0 | 10500000 |
| `basic-loop-cs-static-int-inlined` | 0.850 | 0 | 1470683536 |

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

7. **Revisão da segunda rodada**:
   - **Encadeamento estático sem parênteses (`CSharpBridge.SplitStaticChain`)**: como `Namespace.Type.Member` e `Type.Prop.Field` são sintaticamente idênticos, a divisão é feita semanticamente via Roslyn no prefixo mais curto que resolve para campo/propriedade, encaminhando o restante para `BindMemberRead`/`BindMemberWrite`/`BindInstanceCall`.
   - **`BlitzBridgeProbe` com formas reais**: passa a incluir `VectorRuntime.Source` (quando há campos vetorizados), `ObjectRuntime.Source` (quando há `Type`, com todos os métodos estáticos e campos de `BB.Types.*`) e `ArrayRuntime.Source` (coletando `Dim` recursivamente no main). `__BlitzArray<T>` foi tornado `public sealed class` com todos os membros `internal` (mesmo padrão de `__BlitzObject`) para permitir uso em assinaturas `public` de módulos C# sem CS0050/CS0051.
   - **Identificadores com `_` em `CS::` e `ParseCSharpType`**: o lexer aceita `_` inicial para tokens que alimentam `CS::` (ex.: `CS::__BlitzObject`, `CS::__BlitzArray<int>`), enquanto `Parser.RequireVariable` continua rejeitando `_` inicial em identificadores BASIC. `ParseCSharpType`/`ParseCSharpTypePart` agora reconhecem `?`, `(`, e `<>` emitindo `BCS1001` explícito em vez de erros léxicos/sintáticos sem código. Tipos primitivos/valor como `bool`, `double`, `long`, `ValueTuple`, `Nullable<T>` e `System.Object` permanecem intencionalmente fora de `CS::` conforme `docs/typed-interop.md` e testes existentes.
   - **Igualdade `Type` BASIC <-> referência C# compatível (`Semantics.cs`)**: removida a exigência de *ambos* os lados terem `IsManaged`; quando um lado é `IsManaged` e há conversão implícita de referência (ex.: `BB.Types.player` <-> `CS::__BlitzObject`), a comparação usa o tipo gerenciado com `ReferenceEquals` (identidade CLR). `Type` vs `Type` e `Type` vs `Null` preservam `__BlitzObject.Equal`.

## Resultados das suítes

- Baseline (`3cc29b5`):
  - `tests/BlitzCS.Compiler.Tests` (Release): **424 passed, 0 failed, 0 skipped** (31 s).
- Após primeira rodada (`1987830`):
  - `tests/BlitzCS.Compiler.Tests` (Release, `-m:2`): **436 passed, 0 failed, 0 skipped** (21 s).
  - `tests/BlitzCS.CLI.Tests` (Release, `-m:2`): **633 passed, 0 failed, 27 skipped** (70 s).
- Após segunda rodada (`mat/interop`):
  - `tests/BlitzCS.Compiler.Tests` (Release, `-m:2`): **440 passed, 0 failed, 0 skipped** (37 s) — +16 novos testes sobre `main` (+4 nesta rodada), 0 regressões.
  - `tests/BlitzCS.CLI.Tests` (Release, `-m:2`): **633 passed, 0 failed, 27 skipped** (2 m 13 s) — 0 falhas. Os 27 skipped são externos ao escopo de interop (symlinks sem privilégio, testes opt-in de publish/Win32 e fixtures do SDK original).

## Riscos de conflito com outros componentes

- Arquivos compartilhados tocados em `src/BlitzCS.Compiler/`: `ArrayRuntime.cs`, `BasicCompiler.cs`, `CSharpBridge.cs`, `EmbeddedCSharp.cs`, `ExternalBinding.cs`, `Semantics.cs`, `Syntax.cs` (mudanças localizadas e aditivas; `BasicDiagnosticException.Code` é opcional com default `null`; `__BlitzArray<T>` mantém todos os membros `internal`).
- Documentação: `docs/external-functions.md`, `docs/hybrid.md`, `docs/typed-interop.md`, `docs/maturity/interop.md`. `README.md` não foi alterado.

## Depende do usuário

Nenhum item pendente ou bloqueado por hardware/ação manual para o escopo Windows de interoperabilidade BASIC/C#.
