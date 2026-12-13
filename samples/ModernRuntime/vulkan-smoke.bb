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
    ; Draw again after unlocking so no CPU upload intervenes before RenderWorld.
    Rect 40,10,20,20
    ; AA text uses a small orthographic camera over an existing 2D menu.
    CameraClsMode camera,0,0
    CameraProjMode camera,2
    CameraZoom camera,0.1
    CameraViewport camera,200,150,80,60
    RenderWorld
    LockBuffer
    If (ReadPixelFast(42,12) And $FFFFFF) <> $4B5F73 Then RuntimeError "Overlay camera erased the 2D menu"
    If (ReadPixelFast(240,180) And $FFFFFF) = 0 Then RuntimeError "Overlay camera did not draw"
    UnlockBuffer
    CopyRect 0,0,16,16,40,20,buf,BackBuffer()
    RenderWorld
    LockBuffer
    If (ReadPixelFast(40,20) And $FFFFFF) <> $123456 Then RuntimeError "Overlay camera erased CopyRect"
    WritePixelFast 70,20,$FF2468AC
    UnlockBuffer
    RenderWorld
    LockBuffer
    If (ReadPixelFast(70,20) And $FFFFFF) <> $2468AC Then RuntimeError "Overlay camera erased WritePixelFast"
    UnlockBuffer
    CameraViewport camera,0,0,320,240
    CameraZoom camera,1
    CameraProjMode camera,1
    CameraClsMode camera,1,1
    Flip 0
Next
FreeEntity cube
FreeEntity camera
FreeTexture tex
; The menu background survives a world teardown and can be drawn again.
menuImage = CreateImage(8,8)
SetBuffer ImageBuffer(menuImage)
ClsColor 22,44,66
Cls
SetBuffer BackBuffer()
ResizeImage menuImage,16,16
ClearWorld
DrawImage menuImage,10,10
LockBuffer
If (ReadPixelFast(12,12) And $FFFFFF) <> $162C42 Then RuntimeError "ClearWorld lost menu image"
UnlockBuffer
FreeImage menuImage
EndGraphics
Print "Vulkan pixel checks passed"
