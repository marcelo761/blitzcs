Graphics3D 320,240,0,2
If GfxDriverName(1) <> "Vulkan" Then RuntimeError "Wrong graphics backend"
SetBuffer BackBuffer()
tex = CreateTexture(16,16,9)
buf = TextureBuffer(tex)
SetBuffer buf
ClsColor 18,42,64
Cls
LockBuffer buf
LockBuffer
WritePixelFast 0,0,$FF123456
UnlockBuffer buf
If ReadPixelFast(0,0) <> $FF123456 Then RuntimeError "Nested pixel lock failed"
UnlockBuffer
SetBuffer BackBuffer()
CopyRect 0,0,16,16,10,20,buf,BackBuffer()
LockBuffer
If ReadPixelFast(10,20) <> $FF123456 Then RuntimeError "Texture copy failed"
If ReadPixelFast(11,21) <> $FF122A40 Then RuntimeError "Texture clear failed"
UnlockBuffer
camera = CreateCamera()
PositionEntity camera,0,0,-5
CameraRange camera,0.1,100
CameraClsColor camera,0,0,0
cube = CreateCube()
EntityFX cube,1
EntityTexture cube,tex
For pass = 0 To 1
    AntiAlias pass
    TurnEntity cube,10,15,0
    RenderWorld
    Color 75,95,115
    Rect 10,10,20,20
    LockBuffer
    If (ReadPixelFast(160,120) And $FFFFFF) = 0 Then RuntimeError "No geometry at screen centre"
    If (ReadPixelFast(12,12) And $FFFFFF) <> $4B5F73 Then RuntimeError "2D overlay failed"
    UnlockBuffer
    Flip 0
Next
FreeEntity cube
FreeEntity camera
FreeTexture tex
EndGraphics
Print "Vulkan pixel checks passed"
