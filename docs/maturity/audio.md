# Maturidade do áudio no Windows

A avaliação cobre `Blitz3DCS.Audio` e os comandos gxAudio do catálogo Windows. O FMOD Core 2.04 executa a mixagem. As referências são o FMOD 3.75 x86 em `tools/Fmod375Oracle/fmod.dll` e o Blitz3D V1.118 indicado por `BLITZ3D_HOME`. A V1.118 usa SoLoud e deixou de expor `PlayCDTrack`. O contrato de CD vem do gxAudio clássico e do FMOD 3.75.

## Critérios e verificação

Execute os filtros com `dotnet test tests/Blitz3DCS.Audio.Tests -c Release -m:2 -p:NuGetAudit=false --filter <filtro>`.

| ID | Critério para conclusão | Verificação |
| --- | --- | --- |
| A1 | O endpoint padrão recebe tom de 440 Hz por `LoadSound`/`PlaySound`, música WAV/OGG/MP3/MOD e o tom espacial de 520 Hz por `CreateListener`/`EmitSound`/`UpdateWorld`. Os três caminhos ficam silenciosos após parar a reprodução. Os comandos 2D de pitch, volume e pan alteram a frequência, a energia e o lado da saída conforme configurado. | `WasapiLoopback` mede frequência, RMS e balanço estéreo. |
| A2 | `PlayCDTrack` toca uma vez no modo 1, repete no modo 2 e segue até o fim do disco no modo 3. O canal mantém a semântica clássica de `ChannelPlaying` e `StopChannel`. Modos inválidos retornam 0. Sem unidade, o retorno é 0 e o erro FSOUND é 19. Fechar o sistema libera aliases e temporizadores MCI. | `CdAudio` cobre ausência de unidade e, com mídia, parada no fim da primeira faixa, reinício da faixa, avanço para a segunda, parada no fim do disco e cancelamento da repetição. `Fmod375` compara o contrato sem unidade. |
| A3 | Carga, reprodução, loop, pitch, volume, pan, pausa, retomada, consulta, parada, música, listener, emissor e liberação apresentam retornos e estados equivalentes. Os fixtures incluem WAV, OGG, MP3 e MOD. A duração deve respeitar a janela do fixture e a tolerância entre runtimes. | `GxAudioParity` compila os mesmos programas BASIC com o `blitzcc.exe` e com o catálogo Windows gerado. Preserva capturas em `artifacts/tmp/gx-audio-*`. |
| A4 | As 232 assinaturas têm aridade correspondente, os seis scripts FMOD 3.75 passam e `AudioNativeSmoke` roda em x86 e x64. | `Fmod375` e os smokes nativos com `--output 0`. |
| A5 | Ganhos seguem a atenuação inversa `min/(min + rolloff*(d-min))`, com distância limitada a `[min,max]`. O pan acompanha a orientação do listener e a posição do emissor. O Doppler acompanha as velocidades radiais dos dois e retorna à frequência original quando desativado. | `SpatialAudio` mede PCM do DSP em `NOSOUND_NONREALTIME`. Para uma fonte a 1.000 Hz e velocidade de 85 m/s, as referências são 1.250 Hz em aproximação, 750 Hz no afastamento do emissor e 1.125 Hz com escala 0,5 em aproximação. |
| A6 | Após 10.000 ciclos WAV 2D/3D e 1.000 ciclos por combinação OGG+MOD e MP3+MOD, a contagem de objetos volta ao valor inicial e nenhum canal permanece ativo. O delta após coleta completa fica abaixo de 8 MiB gerenciados e 32 MiB privados por lote. | `AudioLeak`. |
| A7 | Build Release passa. Suítes Audio e Engine.Windows passam sem regressões frente a `main`. Skips de áudio dependem de hardware ausente ou de `BLITZ3D_HOME` ausente. | Build Release com `-m:2`. Suítes completas com TRX, incluindo `BLITZCS_RUN_D3D11_SMOKE=1` para Engine.Windows. |

O teste diferencial usa a configuração do build para carregar o catálogo Windows gerado. Os executáveis originais e as capturas ficam na área temporária ignorada pelo Git.

O loopback do endpoint mede os tons de referência na saída padrão. A captura WASAPI filtrada pelo processo mede o sinal do BlitzCS e o silêncio após a parada, inclusive quando há áudio de outros aplicativos no mesmo endpoint. [Ativação com filtro de processo no WASAPI](https://learn.microsoft.com/en-us/windows/win32/api/mmdeviceapi/nf-mmdeviceapi-activateaudiointerfaceasync)

## Histórico de implementação

- `dc5d690` registrou os critérios iniciais.
- `0eba573` validou modos de CD, ligou a liberação MCI ao fechamento do sistema e corrigiu a transição de Doppler por zero. O FMOD Core 2.04 deixa de atualizar o pitch Doppler em cache com fator zero. O adaptador zera as velocidades enviadas ao Core nesse caso e conserva os vetores do chamador.
- A proposta `Prevent queued CD timers from restarting stopped tracks` invalida um temporizador substituído ou cancelado antes que uma chamada já enfileirada possa reiniciar a reprodução. Ela aplica modo e faixa na mesma operação e conserva o erro FSOUND do chamador quando o temporizador repete uma faixa.
- A proposta `Preserve sound dimensionality when enabling loops` corrige A1 e A3. O teste mediu o mesmo RMS à esquerda e à direita após `LoopSound` e `SoundPan -1`. O comando gxAudio agora mantém o bit 2D ao alterar o loop. O contrato direto de `FSOUND_Sample_SetMode` continua coberto pelo script `samples.fmod`.
- A proposta `Verify Windows audio playback and resource cleanup` contém as verificações novas de A1–A7. A2 também cobre os commits de CD e A5 exercita a correção de Doppler de `0eba573`. As propostas aguardam aplicação pelo coordenador.

## Resultados medidos

| ID | Resultado | Evidência |
| --- | --- | --- |
| A1 | Passa | O endpoint de 48 kHz mediu amplitude 0,21453 no tom de 440 Hz e 0,00000 após a parada. Os tons de música WAV e do emissor 3D chegaram ao mesmo endpoint a 660 e 520 Hz, com amplitudes de 0,18992 e 0,03374. Na captura por processo, WAV, OGG, MP3 e MOD mediram RMS de 0,11418, 0,01786, 0,11329 e 0,08989. O ganho espacial longe/perto foi 0,102, e o RMS pós-parada foi 0,00001 em todos os caminhos. O ganho de volume medido a 220 Hz no mesmo lado foi 2,0079. A frequência e o pan passaram de 220 Hz à esquerda para 440 Hz à direita. |
| A2 | Passa sem unidade. Depende de hardware para CD-DA | Modos 1–3 retornaram 0 com erro 19. O cenário de modos inválidos passou, e os aliases abertos ficaram em 0. O teste físico foi pulado por ausência de unidade de CD. A compilação direta de uma chamada a `PlayCDTrack` no V1.118 retornou `Function 'playcdtrack' not found`. |
| A3 | Falha no diferencial | O catálogo Windows gerou 867 comandos gerais. O BlitzCS gerou 35 observações 2D e 8 observações 3D. Os WAV de 22,05 kHz, 22,05 kHz com pitch dobrado e 44,1 kHz estéreo duraram 1.045, 532 e 527 ms. O compilador original produziu ambos os executáveis, que excederam 30 s sem captura. Uma sonda contendo apenas `End` excedeu 10 s. Outra sonda, em Release e Debug, excedeu 5 s sem escrever o marcador de início. Os três binários do SDK coincidiram com os hashes em `docs/original-adapter.md`. |
| A4 | Passa | Os seis testes e as 232 aridades passaram. A execução do oráculo x86 produziu 671 linhas, das quais 670 coincidiram literalmente com as capturas versionadas. `FSOUND_GetCPUUsage` variou de 2,78232×10⁻⁸ a 1,40874×10⁻⁶, ambos com erro 0. `AudioNativeSmoke --output 0` passou em x86 e x64 com os mesmos valores fora do campo de arquitetura. Os dois processos relataram 2 canais ativos, posição OGG de 3.694 bytes e níveis de 0,2757123 e 0,13186242. |
| A5 | Passa | DSP mediu ganhos de 0,4997, 0,2499 e 0,1000 em 4, 8 e 20 unidades, com distância mínima 2 e rolloff 1. Rolloff 2 produziu 0,3336 em 4 unidades. O Doppler mediu 1.250, 750, 1.250 e 1.125 Hz nas quatro condições de movimento, 1.000 Hz ao desativar e 1.250 Hz ao reativar. Inverter a orientação relativa deslocou o sinal para o outro lado. |
| A6 | Passa | Os 10.000 ciclos WAV liberaram o som enquanto o canal tocava e verificaram o fim da reprodução a cada ciclo. O lote levou 1,01 s, com delta privado de −3,21 MiB. Os lotes OGG+MOD e MP3+MOD tiveram deltas privados de +4,43 e −3,65 MiB. Os três lotes terminaram com 5 objetos FMOD e 0 canais ativos. Os deltas gerenciados foram +0,01, −0,02 e −0,10 MiB. |
| A7 | Build e comparação com `main` passam. Suítes com falhas | Os projetos testados compilaram em Release. Audio teve 36 aprovados, 2 falhas do oráculo e 1 skip por ausência de CD. Os 23 testes da baseline passaram. Engine.Windows teve 324 aprovados, 1 falha e 0 skips com os smokes D3D11 ativos em `main` (`3cc29b5`) e na worktree. A comparação por nome e resultado deu zero diferenças nos 325 casos. O teste de tela cheia falhou nos dois em `ChangeDisplaySettingsEx` com `DISP_CHANGE_FAILED`. |

A cobertura dos seis scripts inclui o contrato de CD sem unidade. A compatibilidade de `FSOUND_Stream_GetPosition` e `FSOUND_Stream_SetPosition` para MP3 e OGG ainda tem a limitação documentada de conversão aproximada entre bytes comprimidos e PCM. `FSOUND_File_SetCallbacks` aceita os cinco parâmetros e limpa o erro. O script `misc.fmod` cobre a chamada com parâmetros nulos. A instalação de callbacks do usuário permanece pendente.

## Reprodução

As rodadas finais estão em `artifacts/tmp/audio/audio-delivery.trx` e `artifacts/tmp/audio/engine-verified.trx`. A baseline foi compilada a partir do snapshot Git de `3cc29b5` na área temporária da worktree. Seus relatórios são `audio-main.trx` e `engine-main.trx` no mesmo diretório.

```powershell
dotnet test tests/Blitz3DCS.Audio.Tests -c Release -m:2 -p:NuGetAudit=false --logger trx --results-directory artifacts/tmp/audio
$env:BLITZCS_RUN_D3D11_SMOKE = '1'
dotnet test tests/Blitz3DCS.Engine.Windows.Tests -c Release -m:2 -p:NuGetAudit=false --logger trx --results-directory artifacts/tmp/audio
```

Para repetir o smoke por arquitetura, execute `dotnet publish tools/AudioNativeSmoke -c Release -r win-x64 --self-contained true -m:2 -p:NuGetAudit=false -o artifacts/tmp/audio/smoke-win-x64` e faça o mesmo para `win-x86`. Copie a `fmodcore.dll` de `native/fmod/<rid>/` ao lado do executável. Execute-o com `--ogg` apontando para o caminho absoluto de `tests/Blitz3DCS.Audio.Tests/Fixtures/generated-tone.ogg`, `--work-dir` apontando para `artifacts/tmp/audio/` ou um subdiretório e `--output 0`.

Para recapturar as referências, compile `tools/Fmod375Oracle/oracle.c` com MSVC x86 em `artifacts/tmp/`. Execute `oracle.exe <caminho absoluto de tools/Fmod375Oracle/fmod.dll> <caminho de um script .fmod>` para cada um dos seis scripts em `tests/Blitz3DCS.Audio.Tests/Fmod375/` e compare a saída com os arquivos `.expected`.

## Depende do usuário

- CD-DA. Conecte uma unidade óptica e insira, na unidade padrão do Windows, um CD com exatamente duas faixas de áudio de 1 a 10 segundos cada. Execute `dotnet test tests/Blitz3DCS.Audio.Tests -c Release -m:2 -p:NuGetAudit=false --filter Play_cd_track_finishes_repeats_or_advances_on_physical_drive`. Confirme também que o som é audível. A captura WASAPI dos demais testes termina no endpoint digital.
- Oráculo V1.118. Em uma sessão interativa no Windows, defina `blitzpath` para o SDK em `BLITZ3D_HOME`. Compile um `probe.bb` contendo apenas `End` com `blitzcc.exe +q -o probe.exe probe.bb` e confirme que `probe.exe` termina em até 10 segundos. Em seguida, execute a suíte de áudio com `--filter GxAudioParity`.
- Smokes D3D11. Execute a suíte Engine.Windows com `BLITZCS_RUN_D3D11_SMOKE=1` em uma sessão Windows em que o SDL3 consiga alterar o modo de vídeo para tela cheia.
