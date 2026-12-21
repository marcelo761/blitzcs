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
- `ee61cfa` (`Prevent queued CD timers from restarting stopped tracks`) invalida um temporizador substituído ou cancelado antes que uma chamada já enfileirada possa reiniciar a reprodução. Ela aplica modo e faixa na mesma operação e conserva o erro FSOUND do chamador quando o temporizador repete uma faixa.
- `81a04e9` (`Preserve sound dimensionality when enabling loops`) corrige A1 e A3. O teste mediu o mesmo RMS à esquerda e à direita após `LoopSound` e `SoundPan -1`. O comando gxAudio agora mantém o bit 2D ao alterar o loop. O contrato direto de `FSOUND_Sample_SetMode` continua coberto pelo script `samples.fmod`.
- `ada99b4` (`Verify Windows audio playback and resource cleanup`) contém as verificações novas de A1–A7.
- `a94ff62` e `1966b4d` corrigem `GxAudioParityTests` para a falha de encerramento do `PlayMusic` no Blitz3D V1.118 (SoLoud) e verificam explicitamente as duas divergências conhecidas entre SoLoud e gxAudio clássico/FMOD 3.75 (`PlayMusic_mod_nonzero` e `PlayMusic_case_reuse`).
- `f5c4695` implementa `FSOUND_File_SetCallbacks` sobre os callbacks de arquivo do FMOD Core 2.04 (`fileuseropen`/`close`/`read`/`seek`) em `Sample`, `Stream` e `Music`, e substitui a interpolação de `FSOUND_Stream_GetPosition` para MP3/OGG pelo offset real em bytes lido pelo leitor de arquivo, além de tentar `FMOD_TIMEUNIT_RAWBYTES` em `FSOUND_Stream_SetPosition`.

## Resultados medidos (rodada 3)

Sonda inicial do oráculo original (`BLITZ3D_HOME=D:\SSD_SATA\_blitz3d-original\Blitz3D-V1.118`, `blitzcc.exe -v` = `11.18:SoLoud`): `probe.bb` contendo apenas `End` compilou em 93 ms e saiu com código 0 em 825 ms.

| ID | Resultado | Evidência |
| --- | --- | --- |
| A1 | Passa | Endpoint de 48 kHz mediu amplitude 0,21453 no tom de 440 Hz e 0,00000 após a parada. Música WAV (660 Hz) e emissor 3D (520 Hz) chegaram com amplitudes 0,18992 e 0,03374. Na captura por processo, WAV, OGG, MP3 e MOD mediram RMS 0,11589, 0,01786, 0,11267 e 0,09079 (0,00001 pós-parada). O ganho de volume a 220 Hz foi 2,0079; pan/pitch passaram de 220 Hz à esquerda (L=0,09362, R=0,00001) para 440 Hz à direita (L=0,00001, R=0,18031). Razão longe/perto 3D: 0,100 (esperado ~0,10). |
| A2 | Passa sem unidade. Depende de hardware para CD-DA | Modos 1–3 retornaram 0 com erro 19. Modos inválidos foram rejeitados sem tocar no dispositivo. O teste físico foi pulado por ausência de unidade de CD-ROM. |
| A3 | Passa | `gxaudio_3d_parity.bb`: 8/8 observações coincidiram (saída 0 nos dois runtimes). `gxaudio_parity.bb`: 31/31 observações comparáveis coincidiram (incluindo `LoadSound_mod_nonzero=0` e durações: 22 kHz 1.010 vs 1.039 ms, 2× pitch 558 vs 546 ms, 44 kHz estéreo 560 vs 528 ms). As 2 divergências (4 linhas no BlitzCS) são documentadas como regressões do SoLoud no V1.118 frente ao gxAudio clássico/FMOD 3.75: `PlayMusic_mod_nonzero` (V1.118=0, BlitzCS=1, com `PlayMusic_mod_playing=1` e `PlayMusic_mod_stopped=0`; no oráculo `fmod.dll` 3.75 `FSOUND_Sample_Load("song.mod")` retorna null err=10 e `FMUSIC_LoadSong("song.mod")` retorna ptr err=0) e `PlayMusic_case_reuse` (V1.118=0, BlitzCS=1; o gxAudio clássico reaproveita o canal pelo nome em minúsculas). Bissecção no V1.118 confirmou que `LoadSound`/`PlaySound` saem com código 0 em ~400 ms (3/3 para WAV, OGG, MP3 e MOD), mas qualquer `PlayMusic` em WAV/OGG/MP3 causa crash (`0xC0000008` ou `0xC0000005`) ou hang no `End` após gravar `complete=1`. |
| A4 | Passa | Os 6 scripts FMOD 3.75 (`system`, `misc`, `samples`, `music`, `channels`, `streams`) e a verificação das 232 aridades passaram. `FSOUND_File_SetCallbacks` foi implementado com callbacks reais (validado em `FileCallbacksAndStreamPositionTests` 4/4: WAV, RAW, OGG, MP3 e MOD servidos de memória virtual, erro 9 para arquivo ausente, reset para OS com `(0,0,0,0,0)` e erro 14 para registro parcial). Um probe MSVC x86 contra `tools/Fmod375Oracle/fmod.dll` confirmou que o original usa `__stdcall` para os 5 callbacks e reporta em `FSOUND_Stream_GetPosition` o offset de `usertell()` para MP3 (`2604` após open, `2916` após `SetPosition(1000)`). No BlitzCS com FMOD Core 2.04, `FSOUND_Stream_GetPosition` agora coincide exatamente com `callbackTell` (`tone.mp3`: 4.096 bytes, `SetPosition(1000)` → `time=35 ms`; `tone.ogg`: 3.694 bytes, `SetPosition(1000)` → `time=32 ms`). |
| A5 | Passa | Atenuação inversa (0,9997, 0,9995, 0,4997, 0,2499, 0,1000, 0,1000; rolloff 2 → 0,3336; rolloff 0 → 1,0012), pan estéreo e Doppler (1.250, 750, 1.250, 1.125, 1.000 e 1.250 Hz) passaram. |
| A6 | Passa | 10.000 ciclos WAV em 1,44 s (objetos 5→5, gerenciado +0,00 MiB, privado +0,80 MiB, working +0,51 MiB). 1.000 ciclos `tone.mp3`+MOD (objetos 5→5, gerenciado −0,12 MiB, privado −1,67 MiB). 1.000 ciclos `tone.ogg`+MOD (objetos 5→5, gerenciado −0,02 MiB, privado +4,87 MiB). |
| A7 | Passa (Audio) | `tests/Blitz3DCS.Audio.Tests` (Release, `BLITZ3D_HOME` definido): **44 total, 43 aprovados, 0 falhas, 1 ignorado** (ausência de unidade de CD-ROM). Relatório: `artifacts/tmp/audio-r3-final/audio-r3-final.trx`. |

### Referência por comando quando V1.118 (SoLoud) e FMOD 3.75 divergem

| Comando / comportamento | Blitz3D V1.118 (SoLoud) | FMOD 3.75 / gxAudio clássico | Referência adotada no BlitzCS e motivo |
| --- | --- | --- | --- |
| `PlayCDTrack` | Removido (`Function 'playcdtrack' not found`) | Presente (modos 1–3, erro 19 sem drive) | gxAudio clássico / FMOD 3.75 |
| `LoadSound("song.mod")` | `0` | `0` (`FSOUND_Sample_Load` → null err=10) | Ambos concordam (`0`) |
| `PlayMusic("song.mod")` | `0` (SoLoud sem MOD) | `!= 0` (`FMUSIC_LoadSong` → ptr err=0) | gxAudio clássico / FMOD 3.75 (suporte real a módulos) |
| `PlayMusic` com mesma string em caixa diferente | Novo canal (`0`) | Reaproveita canal por caminho em minúsculas (`1`) | gxAudio clássico (restaurado em `a879641`) |
| `FSOUND_File_SetCallbacks` | N/A | Callbacks `__stdcall` ativos (`open`/`close`/`read`/`seek`/`tell`) | FMOD 3.75 real (`tools/Fmod375Oracle/fmod.dll`) |
| `FSOUND_Stream_GetPosition` (MP3/OGG) | N/A | Bytes comprimidos reais lidos (`usertell()` em MP3) | FMOD 3.75 / offset real do leitor do FMOD Core 2.04 |

## Reprodução

```powershell
$env:BLITZ3D_HOME = 'D:\SSD_SATA\_blitz3d-original\Blitz3D-V1.118'
dotnet test tests/Blitz3DCS.Audio.Tests -c Release -m:2 -p:NuGetAudit=false --logger "trx;LogFileName=audio-r3-final.trx" --results-directory artifacts/tmp/audio-r3-final
```

A rodada final está em `artifacts/tmp/audio-r3-final/audio-r3-final.trx` (43 aprovados, 0 falhas, 1 ignorado).

Os dois testes que falharam na rodada anterior eram ambos `GxAudioParityTests` (timeout de 30 s no sandbox). Fora do sandbox, `gxaudio_3d_parity.bb` passou imediatamente e `gxaudio_parity.bb` passou após tratar o crash/hang conhecido do SoLoud no encerramento de `PlayMusic` (somente depois de `complete=1` gravado) e registrar as duas divergências acima.

## Depende do usuário

- CD-DA. Conecte uma unidade óptica e insira, na unidade padrão do Windows, um CD com exatamente duas faixas de áudio de 1 a 10 segundos cada. Execute `dotnet test tests/Blitz3DCS.Audio.Tests -c Release -m:2 -p:NuGetAudit=false --filter Play_cd_track_finishes_repeats_or_advances_on_physical_drive`. Confirme também que o som é audível. A captura WASAPI dos demais testes termina no endpoint digital.
- Audição física. A prova automatizada WASAPI confirma sinal e silêncio no endpoint digital padrão; confirme manualmente audição em alto-falante/fone físico se desejar validação perceptiva.
