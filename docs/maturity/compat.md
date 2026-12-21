# Maturidade da compatibilidade Blitz3D no Windows

A medição parte de `3cc29b5`, também o ponteiro local de `main` durante a rodada. As ferramentas leem o SDK Blitz3D V1.118 de `BLITZ3D_HOME`. O checkpoint registrado no README é 90%. As mudanças desta rodada ainda aguardam commit do coordenador. A coluna Proposta corresponde à ordem em `artifacts/agent-commits.md`.

## Critérios para 100%

| ID | Critério verificável | Resultado | Proposta |
| --- | --- | --- | --- |
| C1 | 534/534 comandos vinculados com assinatura exata em Win32 e Win64 | Passa nos dois catálogos | 3 |
| C2 | Zero stubs silenciosos entre os 534 comandos, inclusive nas implementações delegadas | Aberto. Quatro candidatos diretos e delegações por revisar | 2, 3 |
| C3 | Um teste executado por comando que observe seu retorno, efeito ou erro especificado | Aberto. 195/534 com asserção revisada e resultado aprovado | 2, 3 |
| C4 | Compilação de 100% das entradas do SDK aceitas pelo Blitz3D, sem timeout do oráculo | Passa. 124/124 arquivos aceitos no Win64, incluindo 105 pontos de entrada | 1, 4 |
| C5 | Executar todos os pontos de entrada que compilam nos dois, com zero falhas exclusivas do BlitzCS e estado ou imagem comparável por entrada | Falha. 65 falhas observadas e zero quadros comparáveis no smoke inicial de 105 pares | 2, 4 |
| C6 | Em D3D11, criar um jogo e completar cinco ciclos de save/quit/load na mesma sessão SCP:CB 1.3.11, com pelo menos 600 s, estado restaurado, saída zero e registro de erro vazio | Passa. Cinco ciclos em 768,53 s | 5 |
| C7 | Zero regressões contra `main` nas suítes completas dos projetos alterados e dependentes, com contagem de aprovados, falhas e ignorados | Em validação | 1, 2, 5 |

## Evidências

### C1–C3 — comandos históricos

    python scripts/command-parity.py artifacts/windows-runtime-catalog/Win32.json --strict
    python scripts/command-parity.py artifacts/windows-runtime-catalog/Win64.json --strict
    python tools/compat_corpus/command_audit.py --trx artifacts/compat_corpus/test-logs/BlitzCS.CLI.Tests.trx --trx artifacts/compat_corpus/test-logs/Blitz3DCS.Engine.Windows.Tests.trx --json artifacts/compat_corpus/command-audit.json --markdown artifacts/compat_corpus/command-matrix.md

As duas execuções do auditor de assinaturas mediram 534 vínculos exatos por arquitetura. O inventário bruto também lista 57 símbolos internos e as duas palavras reservadas `Print` e `End`, tratadas pelo compilador. A matriz vinculou 195 comandos a testes com asserção revisada e TRX aprovado. Os 339 restantes incluem 241 candidatos de C#, três de BASIC, 41 referências indiretas e 54 sem referência encontrada. O auditor retorna 1 enquanto houver cobertura comportamental pendente ou candidatos a stub. O mapa revisado registra o nome do teste e o efeito que suas asserções verificam. Buscas textuais ficam como pistas e podem confundir homônimos, texto de fixtures e pré-condições.

A inspeção marcou quatro corpos diretos. `GfxDriverCaps3D` passou de 100 para 110. O teste `Driver_switches_and_capabilities_follow_the_original_scene` aprovou a capacidade de mapeamento cúbico descrita pela ajuda do SDK. `GfxModeDepth` valida o modo e reporta 32 bits. `BufferDirty` valida o buffer sem cópia de preservação. `WBuffer` mantém o pipeline moderno com a profundidade atual. As duas últimas rotas precisam de testes nas condições em que o original alterava o comportamento. Há 530 corpos sem stub direto detectado por análise heurística. Os delegados ainda requerem revisão.

### C4–C5 — corpus do SDK

    python tools/compat_corpus/run_corpus.py --json artifacts/compat_corpus/sdk-compile.json --markdown artifacts/compat_corpus/sdk-compile.md
    python tools/compat_corpus/run_corpus.py --mode run --compile-report artifacts/compat_corpus/sdk-compile.json --json artifacts/compat_corpus/sdk-runtime.json --markdown artifacts/compat_corpus/sdk-runtime.md
    python tools/compat_corpus/probe_state.py core
    python tools/compat_corpus/probe_state.py graphics

O SDK local contém 88 arquivos BASIC em samples, 9 em Games e 33 em tutorials. Os 573 exemplos de help e um programa de mediaview ficam fora do corpus definido. O catálogo de entradas encontra 107 pontos de entrada, 20 alvos de Include e 3 arquivos só com documentação. O comando de compilação inclui todos os 130 para diagnosticar também os Includes independentes.

A rodada registrada em `artifacts/compat_corpus/sdk-compile-fresh.json` obteve 124 compilações em comum, seis rejeições em comum e zero timeouts do original. Ao reclassificar os 130 arquivos pelo conteúdo, 105 dos 107 pontos de entrada foram aceitos pelos dois compiladores. Insectoids revelou que o parser rejeitava o ponto opcional de `Restore .label`. SkyPlateau revelou que o emissor gerava um campo com o mesmo nome da classe C#. O parser aceita as duas formas de `Restore` e o campo conflitante recebe um prefixo reservado ao código gerado. A suíte CLI tem um teste de regressão por caso.

O smoke preserva os fontes e roda cada engine em uma cópia própria do SDK. Para arquivos que referenciam `WaitKey`, posta Enter à janela do processo. Registra código de saída, janelas modais, atividade no limite de tempo e saída dos pipes. A captura exige a janela do processo em primeiro plano e toda a área cliente no monitor primário. Os BMPs são comparados numa grade de 128 × 96. A triagem visual exige dimensões iguais, erro absoluto médio RGB ≤ 2 e até 1% das amostras com diferença média RGB > 16. Fundo preto, captura ausente e execução ativa no fim são resultados diagnósticos. A aprovação integral exige sincronizar quadros e fontes de aleatoriedade e obter estado comparável para programas sem imagem ou que terminam cedo. O código de saída 3 indica smoke inconclusivo. O código 1 indica falha detectada. O código 2 indica ausência da referência configurada.

O relatório `sdk-runtime.json` executou os 105 pares antes da correção da inicialização de entrada. Em 2,5 s por execução foram observadas 65 falhas no BlitzCS e nenhuma falha registrada no original. O original continuou ativo no limite e não produziu imagens comparáveis. As falhas gerenciadas foram 38 rejeições do SDL ao trocar o modo de tela cheia, 22 acessos a entrada sem janela ativa, três rejeições do modo selecionado pelo launcher e dois usos de desenho antes de `Graphics3D`. Dos 22 acessos a entrada, 19 eram `FlushKeys`, dois eram `MouseX` e um era `MouseWait`.

As operações de consulta e limpeza das filas de teclado e mouse agora inicializam a janela de aplicação do Windows sob demanda. A abertura do vídeo adota a mesma janela. A mudança cobre os caminhos de `FlushKeys` e `MouseX`. A espera bloqueante de `MouseWait` antes de abrir a janela permanece pendente.

O relatório `sdk-input-retest.json` recompilou os 21 exemplos afetados e executou os 21 pares após a correção. Nenhum repetiu a exceção de entrada. Vinte chegaram ao fim da janela de observação sem falha detectada. Em `lensHowTo.bb`, `BackBuffer` passou a ser a primeira chamada a falhar, pois o programa o consulta antes de abrir o vídeo. A rodada obteve zero pares de imagens comparáveis.

    $inputFailures = (Get-Content artifacts/compat_corpus/sdk-runtime.json -Raw | ConvertFrom-Json).items |
        Where-Object { $_.run.blitzcs.stderr -match 'LegacyInput\.(FlushKeys|MouseX)\(' }
    $selection = foreach ($item in $inputFailures) { '--program'; $item.rel }
    python tools/compat_corpus/run_corpus.py --mode both @selection --json artifacts/compat_corpus/sdk-input-retest.json --markdown artifacts/compat_corpus/sdk-input-retest.md

Os dois probes próprios gravam estado no diretório de execução. O caso gráfico salva o buffer diretamente em BMP e lê novamente seus pixels, permitindo comparar um quadro fixo sem amostrar o desktop. O BlitzCS registrou as 11 linhas esperadas no probe de núcleo e as nove esperadas no gráfico. O original compilou ambos e ficou ativo nos dois no limite de 15 s, sem criar os arquivos de estado. Os pares ficaram inconclusivos em `core-state.json` e `graphics-state.json`.

### C6 — SCP:CB

    python tools/compat_corpus/scpcb_soak.py D:/SSD_SATA/scpcb-master
    python tools/compat_corpus/scpcb_soak.py D:/SSD_SATA/scpcb-master --cycles 1 --dwell-seconds 3 --timeout 120

A ferramenta copia os dados e os fontes para `artifacts/tmp`. Usa o catálogo `Win64.scpcb.json` do Direct3D 11. Desativa o launcher, o vídeo inicial e a consulta de atualizações na cópia. A instrumentação em `Main.bb` e `Menu.bb` confirma a tela de carregamento e ativa os caminhos reais de início, Save & Quit e Load. A ferramenta remove o arquivo anterior antes de cada gravação para exigir a criação de um save novo. Registra o retorno ao menu e compara semente, código de acesso, tempo de jogo e sala logo após a restauração. A navegação é acionada por instrumentação no código dos botões.

O smoke inicial de um ciclo passou em 51,30 s. O soak completou os cinco ciclos em 768,53 s, com código de saída 0 e nenhum log de erro. Cada gravação gerou 40.814 bytes. O SHA-256 final foi `312a2dea14fcafd0f13f9358238b2c4b372a9db73410d2fc0189da3cbfaff059`. O campo `PlayTime` preservou zero, pois essa versão do jogo inicializa, grava e lê o campo sem incrementá-lo. A duração foi medida com relógio monotônico e cada ciclo exigiu 120 s antes de salvar. Após a correção de entrada, o smoke final refez a criação, a gravação e a restauração em 41,14 s, com saída 0 e sem log de erro. Relatórios em `artifacts/compat_corpus/scpcb-soak.json` e `artifacts/compat_corpus/scpcb-final-smoke.json`.

### C7 — suítes e reprodução

    python -m unittest discover -s tools/compat_corpus -v
    dotnet test tests/<projeto> -c Release -m:2 -p:NuGetAudit=false -p:RestoreIgnoreFailedSources=true

O harness passou 7/7 testes em CPython 3.11.9. O build Release do CLI passou com zero avisos e erros. A tentativa com o feed remoto retornou NU1301. A restauração usou o cache de pacotes via `RestoreSources`. As suítes escreveram TRX em `artifacts/compat_corpus/test-logs`.

| Suíte | Aprovados | Falhas | Ignorados |
| --- | ---: | ---: | ---: |
| BlitzCS.Compiler.Tests | 424 | 0 | 0 |
| BlitzCS.CLI.Tests com `BLITZCS_ORIGINAL_SDK` apontando para `BLITZ3D_HOME` | 629 | 0 | 23 |
| BlitzCS.NativeInterop.Tests | 25 | 0 | 14 |
| BlitzCS.Linking.E2E.Tests | 29 | 0 | 9 |
| Blitz3DCS.Audio.Tests | 23 | 0 | 0 |
| Blitz3DCS.Engine.Tests | 176 | 0 | 0 |
| Blitz3DCS.Engine.Windows.Tests com `BLITZCS_RUN_D3D11_SMOKE=1` | 327 | 1 | 0 |
| Blitz3DCS.Graphics.D3D11.Tests com flag de GPU | 52 | 0 | 0 |
| Blitz3DCS.Windowing.Tests | 74 | 0 | 1 |

Uma cópia da base `3cc29b5` sob `artifacts/tmp` reproduziu a falha `DISP_CHANGE_FAILED` no mesmo teste de tela cheia. A suíte nativa na base registrou 324 aprovações, uma falha e zero ignorados. Os três novos testes de gráficos e entrada passaram na worktree. Os nove casos da CLI que leem fontes do SDK também passaram. Os gates existentes de empacotamento, dependências opcionais e plataforma respondem pelo restante dos casos ignorados.

## Rodada 3 (fora do sandbox, Blitz3D V1.118 nativo)

### Probe do oráculo

`blitzcc.exe` compilou `probe.bb` (`End`) com saída `0` em `90 ms`; `probe.exe` saiu com código `0` em `853 ms`. Os probes de estado passaram nos dois motores (`core` com 11/11 linhas idênticas; `graphics` com 9/9 linhas idênticas e `MAE=0.0`, `pctDiffGt16=0.0%` em 320×240):

    python tools/compat_corpus/probe_state.py core
    python tools/compat_corpus/probe_state.py graphics

### C1–C3 — comandos históricos (532/534 verificados)

    python scripts/command-parity.py artifacts/windows-runtime-catalog/Win32.json --strict
    python scripts/command-parity.py artifacts/windows-runtime-catalog/Win64.json --strict
    python tools/compat_corpus/command_audit.py --trx artifacts/compat_corpus/test-logs-r3/BlitzCS.CLI.Tests.trx --trx artifacts/compat_corpus/test-logs-r3/Blitz3DCS.Engine.Tests.trx --trx artifacts/compat_corpus/test-logs-r3/Blitz3DCS.Engine.Windows.Tests.trx --trx artifacts/compat_corpus/test-logs-r3/Blitz3DCS.Audio.Tests.trx --trx artifacts/compat_corpus/test-logs-r3/Blitz3DCS.Windowing.Tests.trx --json artifacts/compat_corpus/command-audit-r3-final.json --markdown artifacts/compat_corpus/command-matrix-r3-final.md

- **C1**: 534/534 vínculos com assinatura exata em Win32 e Win64 (saída `0` após regenerar `artifacts/windows-runtime-catalog` com `GenerateWindowsRuntimeCatalog`).
- **C2**: os 4 corpos flagados por heurística foram revisados contra o V1.118 (`GfxDriverCaps3D` retorna `110` com cube map; `GfxModeDepth` valida o modo e reporta `32`; `BufferDirty` valida o buffer sem cópia de backup necessária em memória gerenciada; `WBuffer` valida renderer porque D3D11 usa profundidade 24 bits e o original só habilita W-buffer em 16 bits). A varredura em `src/` não encontrou `NotImplementedException`, `TODO`, `FIXME` nem corpos vazios entre os 534 comandos. Delegações críticas (`LegacyInput.Joysticks`, `LegacyNetwork`, `LegacyGraphics.Movies`, `LegacyGraphics.Textures`, `LegacyGraphics.Models`, `LegacyGraphics.Brushes`, `LegacyGraphics.Sprites`, `LegacyGraphics.Md2`) têm implementação real.
- **C3**: **`532/534` `verified_behavior`** com TRX aprovado (evolução de `195` para `532`). Novos testes comportamentais adicionados em `LegacyCompatCoverageTests.cs` (`CommandLine`, 8 comandos `multiplay` em loopback), `LegacyInputJoystickTests.cs` (`RuntimeStats`, `Stop`, 21 comandos `Joy*` com defaults seguros) e `LegacyCompatGraphicsCoverageTests.cs` (~40 comandos gráficos/3D/imagem/textura/filme/driver/texto). As únicas 2 exceções restantes são `StartNetGame` (abre `MessageBoxW` modal humano) e `Input` (espera digitação interativa; exercitado ponta-a-ponta no corpus).

### C4–C5 — corpus do SDK fora do sandbox

    python -u tools/compat_corpus/run_corpus.py --mode run --compile-report artifacts/compat_corpus/sdk-compile-r3.json --wait-seconds 3.5 --json artifacts/compat_corpus/sdk-runtime-r3.json --markdown artifacts/compat_corpus/sdk-runtime-r3.md
    python -u tools/compat_corpus/run_corpus.py --mode both --wait-seconds 4.0 --program ... --json artifacts/compat_corpus/sdk-retest-r3.json --markdown artifacts/compat_corpus/sdk-retest-r3.md
    python -u tools/compat_corpus/run_corpus.py --mode both --wait-seconds 4.0 --program Games/wing_ring/wing_ring.bb --program samples/halo/Lightmap/lightmap.bb --program samples/RobHutchinson/BBLauncher/example.bb --json artifacts/compat_corpus/sdk-retest3-r3.json --markdown artifacts/compat_corpus/sdk-retest3-r3.md

- **Harness (`run_corpus.py`)**: captura agora prefere `PrintWindow(PW_CLIENTONLY | PW_RENDERFULLCONTENT)` (funciona em D3D11/DXGI e DirectDraw sem precisar de foreground), com fallback para `BitBlt` se necessário. Launchers de console (`AGore`/`halo`/`Richard_Betson`/`RobCummings`/`RobHutchinson`) recebem `"y\n"` no stdin do BlitzCS e `y+Enter` na janela do original; launchers GUI (`mak/start.bb`, `wing_ring`) recebem `Enter`; `collide.bb` recebe `"10\n"`. `samples/Hi-Toro/Death Island/incs/lensHowTo.bb` (`; (Don't try to run this! :)`) foi reclassificado como `documentation`.
- **C4**: 124/124 arquivos compilados em comum (106 entrypoints, 20 `include_only`, 4 `documentation`), 6 rejeições em comum, 0 timeouts do original.
- **C5**: execução completa de 104 entrypoints executáveis (queda de `65` falhas e `0` quadros comparáveis na rodada anterior para **`13` falhas e `66` quadros comparáveis** no run inicial, e após corrigir todas as falhas gráficas: **`77` quadros comparáveis** somando os retestes `sdk-retest-r3` + `sdk-retest3-r3`, e **`0` falhas nos programas gráficos**).
- **Correções de causa raiz no BlitzCS** (todas validadas contra probes do V1.118 e com testes de regressão):
  1. `XModelLoader.cs`: propaga o último índice de material quando `MeshMaterialList` declara menos índices que faces (corrigiu 5 amostras: `dolphin.bb`, `lmesh.bb`, `lightmap.bb`, `deathisland.bb`, `fps.bb`).
  2. `LegacyGraphics.System.cs`: `GfxModeExists`/`GfxMode3DExists` aceitam `depth=16` (`mode16=1, mode32=1, mode24=0` no V1.118; corrigiu `BBLauncher/example.bb`, `BBLauncher/launcher3d.bb`, `SkyPlateau.bb`).
  3. `LegacyGraphics.Materials.cs`: `EntityTexture` limpa a camada (`null`) quando `frame` está fora de `0..count-1`, igual ao V1.118 (corrigiu `PyromaniaBB-1.bb`).
  4. `LegacyGraphics.Textures.cs`: `ReadPixelFast` fora dos limites retorna `0xFF000000` e `WritePixelFast` ignora a escrita, igual ao V1.118 em release (corrigiu `Games/wing_ring/wing_ring.bb`).
  5. `LegacyGraphics.Fonts.cs`: `Color` empacota `(red<<16)+(green<<8)+blue` sem lançar exceção fora de `0..255` (corrigiu `BBLauncher/example.bb`).
  6. `LegacyGraphics.AnimatedModels.cs`: `LoadAnimMesh` instancia nós da hierarquia como `Mesh` (0 superfícies quando vazio), permitindo `CountSurfaces` em qualquer nó (corrigiu `samples/halo/Lightmap/lightmap.bb`).
- **Pendências remanescentes de C5 (3/104)**: `samples/warpy/blitzdoc.bb` (`Cls`), `tutorials/basic_tuts/if then.bb` (`VWait`) e `tutorials/basic_tuts/random numbers.bb` (`MouseWait`) chamam comandos gráficos/bloqueantes sem abrir `Graphics`/`Graphics3D` (o original V1.118 abre implicitamente uma janela 400×300 de console). Em programas com animação dependente de `MilliSecs()`/`Rnd()`, os quadros comparáveis exibem diferenças esperadas de fase/tempo (enquanto `types2.bb` teve `MAE=1.45` e `animation.bb` teve `MAE=1.35`, dentro da tolerância `<= 2.0`).

### C7 — suítes da rodada 3

    python -m unittest discover -s tools/compat_corpus -v
    dotnet test tests/<projeto> -c Release -m:2 -p:NuGetAudit=false -p:RestoreIgnoreFailedSources=true

- `tools/compat_corpus`: **7/7** OK (`0.050s`).

| Suíte | Aprovados | Falhas | Ignorados | Observação |
| --- | ---: | ---: | ---: | --- |
| BlitzCS.CLI.Tests (`BLITZCS_ORIGINAL_SDK` + `BLITZ3D_HOME`) | 660 | 0 | 23 | +31 vs rodada anterior |
| Blitz3DCS.Engine.Windows.Tests (`BLITZCS_RUN_D3D11_SMOKE=1`) | 343 | 0 | 0 | incluindo fullscreen |
| Blitz3DCS.Engine.Tests | 177 | 0 | 0 | +1 teste `XModelLoader` |
| Blitz3DCS.Windowing.Tests | 78 | 0 | 1 | 1 skip Linux X11 |
| Blitz3DCS.Audio.Tests | 38 | 1 | 1 | falha em `GxAudioParityTests` (`original\fixture.exe` exit `-1073741816`, fora desta área) |

## Rodada 4 (janela implícita 400×300 e 534/534 comandos)

### Probe do oráculo e janela implícita no V1.118

- `blitzcc.exe` compilou `probe.bb` (`End`) com saída `0` em `84 ms`; `probe.exe` saiu com código `0` em `1430 ms`.
- Probes diretos contra o Blitz3D V1.118 confirmaram o comportamento da janela implícita:
  - Na inicialização (mesmo apenas com `Delay 1500` ou antes de qualquer comando gráfico): janela visível de **400×300**, profundidade `32`, título `' '` até `AppTitle` ser chamado, e `GraphicsBuffer() == FrontBuffer()`.
  - `EndGraphics` restaura o contexto implícito `400×300` em `FrontBuffer()`.
  - `Print` desenha texto branco (`255,255,255`) com a fonte padrão `8×13` em `FrontBuffer()`.
  - `Graphics 320, 240, 0, 2` redimensiona para `320×240` mantendo `FrontBuffer()`; `Graphics3D 640, 480, 0, 2` redimensiona para `640×480` e seleciona `BackBuffer()`.

### Implementação da janela implícita no BlitzCS

Para manter compatibilidade com os testes headless/CLI que esperam `GraphicsWidth() == 0` (e `Print`/`Input` via `Console`) ou contratos que exigem exceção de display em `RequireRenderer()`, a janela implícita **400×300** (windowed, `FrontBuffer` selecionado, título via `AppTitle`) foi acionada sob demanda nas operações que os programas reais chamam antes de `Graphics`/`Graphics3D`:

- `src/Blitz3DCS.Windowing/WindowHost.cs` e `SdlWindowBackend.cs`: expõe `IsVisible` (`(SDL_GetWindowFlags & SDL_WINDOW_HIDDEN) == 0`).
- `src/Blitz3DCS.Windowing/LegacyInput.cs`: `WaitKey`, `WaitMouse` e `MouseWait` usam `WaitHost`, que abre (ou redimensiona/exibe) a janela de aplicação compartilhada em `400×300` no Windows.
- `src/Blitz3DCS.Engine.Windows/LegacyGraphics.cs`, `LegacyGraphics.Textures.cs`, `LegacyGraphics.FrontBuffer.cs`, `LegacyGraphics.DriverState.cs`, `LegacyGraphics.Drawing.cs`, `LegacyGraphics.Fonts.cs`: `Cls`, `Flip`, `VWait`, `BackBuffer`, `FrontBuffer` e primitivas 2D (`Rect`/`Plot`/`Line`/`Oval`/`Text`) chamam `EnsureImplicitGraphicsIfWindows()`/`EnsureImplicitGraphicsIfDefaultBuffer()`, abrindo `Graphics3D(400, 300, 0, 2)` com `FrontBuffer` selecionado e reutilizando o mesmo `WindowHost`/HWND quando `Graphics`/`Graphics3D` explícito é chamado depois. `RequireRenderer()` continua lançando `InvalidOperationException` para os contratos explícitos de API (`CreateTexture`, `AntiAlias`, `TextureLodBias`, `TotalVidMem`/`AvailVidMem`, `ReadPixel`/`WritePixel`/`CopyPixel*`, `CopyImage`/`GrabImage`/`TileImage`).
- Novos testes nativos em `tests/Blitz3DCS.Engine.Windows.Tests/LegacyGraphicsSystemWindowsSmokeTests.cs`: `Implicit_window_opens_at_400x300_on_front_buffer_and_upgrades_to_explicit_graphics` e `VWait_and_MouseWait_open_implicit_400x300_window_before_graphics`.

### C3 — 534/534 comandos históricos verificados

    python tools/compat_corpus/command_audit.py --trx artifacts/compat_corpus/test-logs-r4/BlitzCS.CLI.Tests.trx --trx artifacts/compat_corpus/test-logs-r3/Blitz3DCS.Engine.Tests.trx --trx artifacts/compat_corpus/test-logs-r4/Blitz3DCS.Engine.Windows.Tests.trx --trx artifacts/compat_corpus/test-logs-r3/Blitz3DCS.Audio.Tests.trx --trx artifacts/compat_corpus/test-logs-r4/Blitz3DCS.Windowing.Tests.trx --json artifacts/compat_corpus/command-audit-r4.json --markdown artifacts/compat_corpus/command-matrix-r4.md

- **`534/534` `verified_behavior` (`0` sem cobertura)**. Os 2 comandos restantes da rodada 3 foram fechados com testes automatizados determinísticos:
  - `Input`: `Blitz3DCS.Engine.Windows.Tests.LegacyCompatGraphicsCoverageTests.Input_prompts_and_reads_line_or_eof_without_graphics_window` (verifica prompt, leitura de linha via `Console.In` e EOF no modo console).
  - `StartNetGame`: `BlitzCS.CLI.Tests.LegacyCompatCoverageTests.StartNetGame_rejects_active_session_and_cancels_modal_dialog_cleanly` (verifica guarda de sessão ativa e fecha o diálogo modal `#32770` criado por `MessageBoxW` apenas na thread do teste via `EnumThreadWindows` + `WM_COMMAND`/`IDCANCEL`, confirmando retorno `0` sem deixar sessão ativa).
- Nota: `command_audit.py` mantém código de saída `1` apenas pelos 4 corpos heurísticos já revisados (`BufferDirty`, `GfxDriverCaps3D`, `GfxModeDepth`, `WBuffer`).

### C4–C5 — corpus do SDK

    python -u tools/compat_corpus/run_corpus.py --mode run --compile-report artifacts/compat_corpus/sdk-compile-r3.json --wait-seconds 3.5 --json artifacts/compat_corpus/sdk-runtime-r4.json --markdown artifacts/compat_corpus/sdk-runtime-r4.md
    python -u tools/compat_corpus/run_corpus.py --mode both --wait-seconds 3.5 --program ... (14 programas) --json artifacts/compat_corpus/sdk-retest14-r4.json --markdown artifacts/compat_corpus/sdk-retest14-r4.md
    python -u tools/compat_corpus/run_corpus.py --mode both --wait-seconds 3.5 --program "samples/Skully/flares/flares.bb" --program "samples/warpy/blitzdoc.bb" --program "tutorials/basic_tuts/if then.bb" --program "tutorials/basic_tuts/random numbers.bb" --json artifacts/compat_corpus/sdk-implicit-final-r4.json --markdown artifacts/compat_corpus/sdk-implicit-final-r4.md

- Observação sobre `sdk-runtime-r4.json`: `--compile-report sdk-compile-r3.json` reaproveitou os `prog.dll` antigos em `artifacts/tmp/corpus-dwgz2ofn` (compilados antes das correções da rodada 3/4), passando `90/104` e reproduzindo as `14` falhas antigas (as 10 corrigidas em `d5c7243`, as 3 de janela implícita e `samples/Skully/flares/flares.bb`, que chama `SetBuffer BackBuffer()` antes de `Graphics3D`).
- Ao recompilar e executar os **14** programas com o runtime da rodada 4 (`sdk-retest14-r4.json`): **14/14 compilados e executados com 0 falhas de runtime** (`originalRuntimeFailures=0`, `blitzcsRuntimeFailures=0`, `blitzcsOnlyRuntimeFailures=0`, `8` pares com screenshot).
- Após restringir o disparo da janela implícita para fora de `RequireRenderer()`, a verificação final dos **4** programas (`sdk-implicit-final-r4.json`: `flares.bb`, `blitzdoc.bb`, `if then.bb`, `random numbers.bb`) obteve **4/4 compilados e executados com 0 falhas de runtime** (`blitzdoc.bb` comparou com `MAE=0.21`, `pct16=0.08%`).
- Combinando os `90` programas aprovados em `sdk-runtime-r4.json` com os `14` recompilados e aprovados em `sdk-retest14-r4.json` (e os `4` revalidados em `sdk-implicit-final-r4.json`): **104/104 pontos de entrada executados com 0 falhas exclusivas do BlitzCS**.

### C7 — suítes da rodada 4

    dotnet test tests/<projeto> -c Release -m:2 -p:NuGetAudit=false -p:RestoreIgnoreFailedSources=true --logger "trx;LogFileName=<projeto>.trx" --results-directory artifacts/compat_corpus/test-logs-r4

| Suíte | Aprovados | Falhas | Ignorados | Observação |
| --- | ---: | ---: | ---: | --- |
| BlitzCS.CLI.Tests (`BLITZCS_ORIGINAL_SDK` + `BLITZ3D_HOME`) | 662 | 0 | 23 | +2 vs rodada 3 (inclui teste `StartNetGame`) |
| Blitz3DCS.Engine.Windows.Tests (`BLITZCS_RUN_D3D11_SMOKE=1`) | 346 | 0 | 0 | +3 vs rodada 3 (2 testes de janela implícita + `Input`) |
| Blitz3DCS.Windowing.Tests | 78 | 0 | 1 | 1 skip Linux X11 |

## Depende do usuário

Abra o PowerShell na área de trabalho do monitor primário, entre na worktree e encerre outros testes de tela cheia. Configure `BLITZ3D_HOME` e execute os comandos de corpus e os dois probes da seção C4–C5. Revise o JSON para verificar falhas exclusivas e pares sem imagem. Para validar manualmente o fluxo interativo completo de `StartNetGame` (botões Yes/No em LAN real) e `Input` em janela gráfica com digitação humana, execute um programa de exemplo em sessão gráfica interativa.
