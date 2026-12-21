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

## Depende do usuário

Abra o PowerShell na área de trabalho do monitor primário, entre na worktree e encerre outros testes de tela cheia. Configure `BLITZ3D_HOME` e execute os comandos de corpus e os dois probes da seção C4–C5. Revise o JSON para verificar falhas exclusivas e pares sem imagem. Para isolar a troca de modo que falhou nesta sessão, rode também este teste com o monitor disponível.

    $env:BLITZCS_RUN_D3D11_SMOKE = '1'
    dotnet test tests/Blitz3DCS.Engine.Windows.Tests -c Release -m:2 -p:NuGetAudit=false --filter FullyQualifiedName~Fullscreen_graphics_uses_the_requested_display_mode

Casos com aleatoriedade, temporização e observação de estado ainda requerem instrumentação de engenharia.
