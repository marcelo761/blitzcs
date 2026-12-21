; Differential gxAudio 3D parity script: CreateListener / Load3DSound / EmitSound.
; Both runtimes open a real Graphics3D window for the listener and emitter.

Global out = WriteFile("parity_3d_result.txt")
If out = 0 Then End

Function LogVal(key$, val$)
    WriteLine out, key$ + "=" + val$
End Function

Graphics3D 320, 240, 0, 2

Local root = CreatePivot()
Local listener = CreateListener(root, 1.0, 1.0, 1.0)
LogVal "CreateListener_nonzero", (listener <> 0)

Local emitter = CreatePivot()
PositionEntity emitter, 4.0, 0.0, 0.0

Local s3d = Load3DSound("tone22k-mono16.wav")
LogVal "Load3DSound_wav_nonzero", (s3d <> 0)

If s3d <> 0 Then
    Local ch = EmitSound(s3d, emitter)
    LogVal "EmitSound_nonzero", (ch <> 0)
    LogVal "EmitSound_playing", ChannelPlaying(ch)
    PauseChannel ch
    Delay 40
    LogVal "EmitSound_paused", ChannelPlaying(ch)
    ResumeChannel ch
    Delay 40
    LogVal "EmitSound_resumed", ChannelPlaying(ch)
    StopChannel ch
    Delay 40
    LogVal "EmitSound_stopped", ChannelPlaying(ch)
    FreeSound s3d
    LogVal "FreeSound_3d_completed", 1
EndIf

LogVal "complete", 1
CloseFile out
End
