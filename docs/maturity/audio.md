# Audio — Critérios de Maturidade (100% no Windows)

Componente: `Blitz3DCS.Audio` (+ integração `LegacyGraphics.Audio.cs` / `SceneAudio.cs`).
Branch: `mat/audio`.
Oráculos de referência:
- `tools/Fmod375Oracle/fmod.dll` (FMOD 3.75 x86) para os 232 exports `FSOUND_*`/`FMUSIC_*`.
- Blitz3D original nativo (`%BLITZ3D_HOME%`, V1.118 oficial) para comandos `gxAudio` disponíveis na V1.118.

## Critérios objetivos e verificáveis

| ID | Critério | Como verificar | Status |
| --- | --- | --- | --- |
| A1 | **Saída real via WASAPI loopback**: áudio reproduzido pelo caminho normal do runtime (`NativeAudio.LoadSound`/`PlaySound`, `PlayMusic`, áudio 3D `FSOUND_3D_*`) chega ao dispositivo padrão do Windows com energia RMS e frequência esperada (tom senoidal 440 Hz) e cai para silêncio após `StopChannel`. | `dotnet test tests/Blitz3DCS.Audio.Tests -c Release --filter WasapiLoopback` (skipped com motivo se não houver endpoint padrão) | Pendente |
| A2 | **`PlayCDTrack` / CD audio (`FSOUND_CD_*`)**: modos 1 (once), 2 (looped) e 3 (continuous -> `FSOUND_CD_PLAYCONTINUOUS=0`), modo inválido retorna `0`, retorno e erro idênticos ao original sem unidade de CD (`0` / `FMOD_ERR_CDDEVICE = 19`), `ReleaseCdDrives()` chamado em `CloseSystem()` sem vazamento de `Timer`/alias MCI. Teste opcional para unidade física presente. | `dotnet test tests/Blitz3DCS.Audio.Tests -c Release --filter CdAudio` + `misc.fmod` | Pendente |
| A3 | **Paridade diferencial `gxAudio` contra Blitz3D original nativo (`tools/audio_parity/`)**: ferramenta própria em `tools/audio_parity/run_parity.py` invocando `%BLITZ3D_HOME%\bin\blitzcc.exe` diretamente e BlitzCS CLI com o catálogo real de runtime Windows, comparando `LoadSound`, `Load3DSound`, `PlaySound`, `LoopSound`, `SoundPitch`, `SoundVolume`, `SoundPan`, `ChannelPitch`, `ChannelVolume`, `ChannelPan`, `PauseChannel`, `ResumeChannel`, `ChannelPlaying`, `StopChannel`, `PlayMusic`, `CreateListener`, `EmitSound`, `FreeSound`, nos formatos WAV/OGG/MP3/MOD (registrando divergências conhecidas entre V1.118 SoLoud e FMOD 3.75). | `python tools/audio_parity/run_parity.py` e teste integrado em `tests/Blitz3DCS.Audio.Tests` (skipped se `BLITZ3D_HOME` ausente) | Pendente |
| A4 | **Paridade FMOD 3.75 completa**: todos os 232 exports com aridade exata, todos os 6 scripts `.fmod` idênticos ao `.expected` de `tools/Fmod375Oracle/fmod.dll`, e `AudioNativeSmoke` verde em `win-x64` e `win-x86`. | `dotnet test tests/Blitz3DCS.Audio.Tests -c Release --filter Fmod375` + `AudioNativeSmoke` | Pendente |
| A5 | **Áudio 3D (atenuação, rolloff, doppler, panning)**: valores medidos no PCM misturado pelo FMOD Core real (`OutputNoSoundNonRealtime` + DSP callback) e `FSOUND_GetCurrentLevels` comparados com as fórmulas documentadas (`min / (min + rolloff * (d - min))`, Doppler `f' = f * c / (c + v_rel)`, panning L/R). Listener e emissores em movimento também cobertos. | `dotnet test tests/Blitz3DCS.Audio.Tests -c Release --filter SpatialAudio` | Pendente |
| A6 | **Sem vazamento de memória nem handles**: 10.000 ciclos `LoadSound`/`PlaySound`/`StopChannel`/`FreeSound` (WAV 2D e 3D), além de ciclos de streams (OGG/MP3) e módulos (MOD), com memória gerenciada/privada estável, `FSOUND_GetChannelsPlaying() == 0` e contagem de objetos internos constante. | `dotnet test tests/Blitz3DCS.Audio.Tests -c Release --filter Leak` | Pendente |
| A7 | **Suítes verdes e sem regressões**: `Blitz3DCS.Audio.Tests` 100% verde (skips apenas por hardware ausente ou `BLITZ3D_HOME` ausente), `BlitzCS.slnx` compila em Release sem erros, e `Blitz3DCS.Engine.Windows.Tests` sem regressões. | `dotnet build BlitzCS.slnx -c Release` e `dotnet test` | Pendente |

## Lacunas já identificadas na auditoria inicial

1. `Fmod375.ReleaseCdDrives()` existe em `src/Blitz3DCS.Audio/Fmod375/Fmod375.Cd.cs` mas nunca era chamado em `CloseSystem()`.
2. `NativeAudio.PlayCDTrack(int track, int mode = 1)` não valida `mode` (aceita valores fora de `1..3` e repassa como `(sbyte)mode` para `FSOUND_CD_SetPlayMode`).
3. Não havia teste automatizado capturando saída real do Windows via WASAPI loopback (som, música, áudio 3D e silêncio pós-stop).
4. Não havia testes quantitativos de atenuação, rolloff, Doppler e panning 3D sobre o áudio misturado real.
5. Não havia teste de vazamento com 10.000 ciclos load/play/free.
6. Não havia harness de paridade diferencial `gxAudio` em `tools/audio_parity/` contra o `blitzcc.exe` nativo.
7. `PlayCDTrack` foi removido no Blitz3D V1.118 (SoLoud); sua paridade é contra o contrato clássico Blitz3D (`gxaudio.cpp` / `bbaudio.cpp`) e o oráculo `fmod.dll` 3.75 (`FSOUND_CD_*`).

## Resultados medidos

_(Será preenchido conforme cada critério for implementado e verificado.)_

## Depende do usuário

_(Será consolidado ao final com os passos exatos para verificação humana/hardware ausente.)_
