# Extensão VS Code: Run e Build com Auto, Win32 e Win64

Data: 2026-12-21. Aprovado pelo autor na conversa.

## Por quê

O autor está avaliando a BlitzCS como ferramenta de desenvolvimento no Antigravity IDE. A extensão só roda e empacota em Win64 e com formato fixo. Ele quer escolher a arquitetura e o empacotamento pelo próprio botão de execução, como o C/C++ Runner faz (botão ▷ com seta e várias opções).

## Objetivos

- Botão ▷ no título do editor com seta: **Run (Auto)**, **Run Win32**, **Run Win64**. O VS Code repete a última opção usada no botão principal.
- **Build** pergunta arquitetura (Auto/Win32/Win64), formato (arquivo único/pasta com `runtime/`) e tipo (console/janela), com a última escolha pré-selecionada.
- Configurações `blitzcs.target`, `blitzcs.packageLayout`, `blitzcs.subsystem` para quem quer deixar fixo (o Build usa elas como padrão da pergunta).
- A extensão empacotada traz o runtime x86 do .NET, os packs de host x86 e o catálogo Win32, para que Win32 funcione **sem .NET SDK**. Tamanho maior foi aceito pelo autor.
- Um script versionado gera o `.vsix` (hoje não existe nenhum no repositório).

## Fora do escopo

- Linux na extensão.
- Vulkan em Win32: a `blitzvk.dll` só existe para x64. Win32 + `blitzcs.renderer = vulkan` dá erro claro, sem cair silenciosamente para D3D11.
- Debug (depurador) e publicação no Marketplace/Open VSX.

## Como funciona hoje (base)

- A CLI já aceita `--target Win32|Win64`; sem `--target`, escolhe Win32 se todas as DLLs de userlib (`.decls` ao lado do `.bb`) forem PE32 x86, senão Win64 (`UserLibResolver.InspectUserLibTarget`). Isso é o **Auto**.
- `blitzcs run` executa na memória, dentro do processo da CLI (64 bits). Com userlib nativa de 32 bits a CLI recusa (`CliApplication.RunCommand`).
- `DirectPublisher`/`RuntimeToolchain` já são genéricos por RID (`runtime.<rid>`, `host.<rid>`, `crossgen2.<host-rid>`).
- `RuntimeCatalogSelector.FindBundled` procura `runtime/<Target>.json` ao lado da CLI. `tools/GenerateWindowsRuntimeCatalog` já gera `Win32.json` e `Win64.json` (mesmas funções gerenciadas; nativos `win-x86` vs `win-x64`).
- Extensão instalada hoje: `cli/` (CLI self-contained win-x64), `cli/runtime/` (D3D11, Win64), `cli/runtime-vulkan/` (Vulkan, Win64), `cli/toolchain/{runtime,host,crossgen2}.win-x64`.

## Abordagens consideradas

1. **Run Win32 = gerar pacote x86 temporário e abrir o `.exe`** (escolhida). É execução real em 32 bits, usa o mesmo caminho do Build e não exige nada novo na CLI além de aceitar o alvo.
2. Host x86 separado da CLI para rodar na memória: duplicaria a CLI inteira em x86 na extensão; mais peso e mais código para manter.
3. Rodar Win32 na memória do processo x64: impossível com DLL nativa x86, e sem DLL nativa não seria um teste de 32 bits de verdade.

## Desenho

- **Run Win64 / Auto→Win64:** como hoje, `blitzcs run <arquivo> --target Win64` (na memória).
- **Run Win32 / Auto→Win32:** `blitzcs run <arquivo> --target Win32` gera um pacote x86 em pasta num cache temporário e executa o `.exe` com diretório de trabalho na pasta do `.bb` (variável `BLITZCS_WORKING_DIRECTORY`, que o pacote respeita). Saída e código de saída repassados ao terminal.
- **Auto** no Run: a extensão não passa `--target`. A própria CLI aplica a regra e, se der Win32, gera o pacote x86 e o executa (`blitzcs run` cuida disso). A regra fica num lugar só, sem comando extra.
- **Catálogos na extensão:** `cli/runtime/runtime.json` = `{Win32: Win32.json, Win64: Win64.json}`; nativos x86 em `cli/runtime/x86/` (nomes iguais aos x64). Vulkan continua só Win64.
- **Toolchain na extensão:** acrescenta `runtime.win-x86` e `host.win-x86`. O `crossgen2.win-x64` gera ReadyToRun para x86 se a invocação passar a arquitetura alvo; se não passar, ajustar `DirectPublisher`.
- **Script:** `tools/VSCodeExtension/package.ps1` monta a pasta e gera o `.vsix` (com `vsce` via `npx`, ou zip manual com `[Content_Types].xml` e `extension.vsixmanifest`).

## Verificação

- Testes da CLI para `run --target Win32` (processo x86, pasta de trabalho, código de saída) e para pacote `Win32` pelo publicador direto.
- Script gera o `.vsix`; instalar no Antigravity; rodar um `.bb` de exemplo em Auto, Win32 e Win64 e conferir a arquitetura do processo (por exemplo imprimindo o tamanho de ponteiro via C# embutido).
- Build nas combinações formato × tipo, abrindo o `.exe`.

## Decidido pelo builder (Claude)

- Nomes das configurações.
- Run Win32 resolvido dentro da CLI em vez de um comando `resolve-target`.
- Pasta temporária do Run Win32: `%TEMP%/blitzcs-run/<hash do caminho>/Win32`, reaproveitada entre execuções.
