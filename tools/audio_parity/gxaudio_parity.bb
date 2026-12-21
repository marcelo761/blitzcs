; Differential gxAudio parity script: compiled by both Blitz3D V1.118 (blitzcc.exe)
; and BlitzCS CLI against the Windows audio runtime catalog.
; Writes key=value lines to parity_result.txt and exits with End.

Global out = WriteFile("parity_result.txt")
If out = 0 Then End

Function LogVal(key$, val$)
    WriteLine out, key$ + "=" + val$
End Function

; --- Channel 0 / invalid handle sentinels ---
LogVal "ChannelPlaying_0", ChannelPlaying(0)

; --- LoadSound across formats + missing file ---
Local sWav = LoadSound("tone22k-mono16.wav")
LogVal "LoadSound_wav_nonzero", (sWav <> 0)
Local sWavStereo = LoadSound("tone44k-stereo16.wav")
LogVal "LoadSound_wav_stereo_nonzero", (sWavStereo <> 0)
Local sOgg = LoadSound("tone.ogg")
LogVal "LoadSound_ogg_nonzero", (sOgg <> 0)
Local sMp3 = LoadSound("tone.mp3")
LogVal "LoadSound_mp3_nonzero", (sMp3 <> 0)
Local sMod = LoadSound("song.mod")
LogVal "LoadSound_mod_nonzero", (sMod <> 0)
Local sMiss = LoadSound("does-not-exist.wav")
LogVal "LoadSound_missing", sMiss

; --- Load3DSound across formats + missing file ---
Local s3dWav = Load3DSound("tone22k-mono16.wav")
LogVal "Load3DSound_wav_nonzero", (s3dWav <> 0)
Local s3dOgg = Load3DSound("tone.ogg")
LogVal "Load3DSound_ogg_nonzero", (s3dOgg <> 0)
Local s3dMp3 = Load3DSound("tone.mp3")
LogVal "Load3DSound_mp3_nonzero", (s3dMp3 <> 0)
Local s3dMiss = Load3DSound("does-not-exist.wav")
LogVal "Load3DSound_missing", s3dMiss

; --- PlaySound / ChannelPlaying / Pause / Resume / Stop / Pitch / Volume / Pan ---
If sWav <> 0 Then
    SoundPitch sWav, 11025
    SoundVolume sWav, 0.5
    SoundPan sWav, -0.5
    Local ch = PlaySound(sWav)
    LogVal "PlaySound_wav_nonzero", (ch <> 0)
    LogVal "ChannelPlaying_active", ChannelPlaying(ch)
    ChannelPitch ch, 22050
    ChannelVolume ch, 0.7
    ChannelPan ch, 0.5
    PauseChannel ch
    Delay 40
    LogVal "ChannelPlaying_paused", ChannelPlaying(ch)
    ResumeChannel ch
    Delay 40
    LogVal "ChannelPlaying_resumed", ChannelPlaying(ch)
    StopChannel ch
    Delay 40
    LogVal "ChannelPlaying_stopped", ChannelPlaying(ch)
EndIf

; --- LoopSound keeps playing beyond the 1.0s sample length ---
Local sLoop = LoadSound("tone22k-mono16.wav")
If sLoop <> 0 Then
    LoopSound sLoop
    Local chLoop = PlaySound(sLoop)
    Delay 1150
    LogVal "LoopSound_playing_after_1150ms", ChannelPlaying(chLoop)
    StopChannel chLoop
    Delay 40
    LogVal "LoopSound_stopped", ChannelPlaying(chLoop)
    FreeSound sLoop
EndIf

; --- One-shot playback duration (tone22k-mono16.wav = 1000ms) ---
Local sOnce = LoadSound("tone22k-mono16.wav")
If sOnce <> 0 Then
    Local t0 = MilliSecs()
    Local chOnce = PlaySound(sOnce)
    While ChannelPlaying(chOnce) And (MilliSecs() - t0 < 2500)
        Delay 15
    Wend
    LogVal "OneShot_wav_22k_ms", (MilliSecs() - t0)
    FreeSound sOnce
EndIf

; --- One-shot duration at double pitch (tone22k-mono16.wav @ 44100 Hz = ~500ms) ---
Local sFast = LoadSound("tone22k-mono16.wav")
If sFast <> 0 Then
    SoundPitch sFast, 44100
    Local tf = MilliSecs()
    Local chFast = PlaySound(sFast)
    While ChannelPlaying(chFast) And (MilliSecs() - tf < 2000)
        Delay 15
    Wend
    LogVal "OneShot_wav_2x_pitch_ms", (MilliSecs() - tf)
    FreeSound sFast
EndIf

; --- One-shot duration for stereo 44.1 kHz WAV (500ms) ---
If sWavStereo <> 0 Then
    Local ts = MilliSecs()
    Local chSt = PlaySound(sWavStereo)
    While ChannelPlaying(chSt) And (MilliSecs() - ts < 2500)
        Delay 15
    Wend
    LogVal "OneShot_wav_44k_stereo_ms", (MilliSecs() - ts)
EndIf

; --- PlayMusic across WAV/OGG/MP3/MOD + missing + case-insensitive reuse ---
Local mWav = PlayMusic("tone22k-mono16.wav")
LogVal "PlayMusic_wav_nonzero", (mWav <> 0)
LogVal "PlayMusic_wav_playing", ChannelPlaying(mWav)
If mWav <> 0 Then StopChannel mWav
Delay 40
LogVal "PlayMusic_wav_stopped", ChannelPlaying(mWav)

Local mOgg = PlayMusic("tone.ogg")
LogVal "PlayMusic_ogg_nonzero", (mOgg <> 0)
If mOgg <> 0 Then
    LogVal "PlayMusic_ogg_playing", ChannelPlaying(mOgg)
    PauseChannel mOgg
    Delay 30
    LogVal "PlayMusic_ogg_paused", ChannelPlaying(mOgg)
    ResumeChannel mOgg
    Delay 30
    StopChannel mOgg
    Delay 40
    LogVal "PlayMusic_ogg_stopped", ChannelPlaying(mOgg)
EndIf

Local mMp3 = PlayMusic("tone.mp3")
LogVal "PlayMusic_mp3_nonzero", (mMp3 <> 0)
If mMp3 <> 0 Then StopChannel mMp3

Local mMod = PlayMusic("song.mod")
LogVal "PlayMusic_mod_nonzero", (mMod <> 0)
If mMod <> 0 Then
    LogVal "PlayMusic_mod_playing", ChannelPlaying(mMod)
    ChannelPitch mMod, 11025
    ChannelPan mMod, -1.0
    ChannelVolume mMod, 0.5
    StopChannel mMod
    Delay 40
    LogVal "PlayMusic_mod_stopped", ChannelPlaying(mMod)
EndIf

Local mMiss = PlayMusic("does-not-exist.ogg")
LogVal "PlayMusic_missing", mMiss

Local mCase1 = PlayMusic("tone.ogg")
Local mCase2 = PlayMusic("TONE.OGG")
LogVal "PlayMusic_case_reuse", (mCase1 <> 0 And mCase1 = mCase2)
If mCase2 <> 0 Then StopChannel mCase2

; --- FreeSound cleanup (including 0 sentinel) ---
If sWav <> 0 Then FreeSound sWav
If sWavStereo <> 0 Then FreeSound sWavStereo
If sOgg <> 0 Then FreeSound sOgg
If sMp3 <> 0 Then FreeSound sMp3
If sMod <> 0 Then FreeSound sMod
If s3dWav <> 0 Then FreeSound s3dWav
If s3dOgg <> 0 Then FreeSound s3dOgg
If s3dMp3 <> 0 Then FreeSound s3dMp3
FreeSound 0
LogVal "FreeSound_completed", 1
LogVal "complete", 1

CloseFile out
End
