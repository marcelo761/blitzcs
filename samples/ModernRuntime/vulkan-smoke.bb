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
RotateEntity cube,0,0,0
EntityPickMode cube,2
If LinePick(0.1,0.2,-5,0,0,10) <> cube Then RuntimeError "Cube pick missed"
If Abs(PickedTime()-0.4) > 0.0001 Then RuntimeError "Wrong pick time"
surface = PickedSurface()
If surface = 0 Then RuntimeError "Missing picked surface"
If PickedTriangle() < 0 Or PickedTriangle() >= CountTriangles(surface) Then RuntimeError "Wrong triangle"
FreeEntity cube
For shapeIndex = 1 To 3
    If shapeIndex = 1 Then shape = CreateSphere()
    If shapeIndex = 2 Then shape = CreateCylinder()
    If shapeIndex = 3 Then shape = CreateCone()
    FitMesh shape,-1.5,-1,-1,3,2,2
    If Abs(MeshWidth(shape)-3) > 0.001 Then RuntimeError "Incorrect fitted width"
    paint = CreateBrush(255,0,0)
    BrushFX paint,1
    PaintMesh shape,paint
    FreeBrush paint
    RenderWorld
    If (ReadPixel(160,120) And $FFFFFF) <> $FF0000 Then RuntimeError "Missing painted primitive"
    FreeEntity shape
Next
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
; Exercise both direct GPU copies and locked CPU copies.
WritePixel 10,10,$FF000000
WritePixel 11,10,$FF112233
CopyPixel 11,10,BackBuffer(),12,10
LockBuffer
CopyPixelFast 12,10,BackBuffer(),13,10
UnlockBuffer
tile = CreateImage(4,4)
GrabImage tile,10,10
If ImageRectCollide(tile,0,0,0,0,0,1,1) <> 0 Then RuntimeError "Mask lost on grab"
If ReadPixel(3,0,ImageBuffer(tile)) <> $FF112233 Then RuntimeError "Pixel copy failed"
HandleImage tile,1,1
duplicate = CopyImage(tile)
If ImageXHandle(duplicate) <> 1 Or ImageYHandle(duplicate) <> 1 Then RuntimeError "Image handle lost"
If ImagesCollide(tile,1,1,0,duplicate,1,1,0) = 0 Then RuntimeError "Missing image collision"
SetBuffer ImageBuffer(duplicate)
TileBlock duplicate,2,1
If ReadPixel(0,0) <> $FF112233 Then RuntimeError "Self-tiling failed"
If (ReadPixel(0,0,ImageBuffer(tile)) And $FFFFFF) <> 0 Then RuntimeError "Aliased image copy"
SetBuffer BackBuffer()
TileImage duplicate,1,1
If ReadPixel(4,4) <> $FF112233 Then RuntimeError "Tiling failed"
; Verify file and bitmap commands in the smoke runner's temporary directory.
If FileType("tile.bmp") <> 0 Or FileType("copy.bmp") <> 0 Then RuntimeError "Use an empty test directory"
If SaveImage(duplicate,"tile.bmp") = 0 Then RuntimeError "Bitmap save failed"
srcFile = ReadFile("tile.bmp")
dstFile = WriteFile("copy.bmp")
CopyStream srcFile,dstFile,3
CloseFile dstFile
CloseFile srcFile
If LoadBuffer(ImageBuffer(tile),"copy.bmp") = 0 Then RuntimeError "Bitmap load failed"
If ReadPixel(0,0,ImageBuffer(tile)) <> $FF112233 Then RuntimeError "Bitmap pixel mismatch"
DeleteFile "copy.bmp"
DeleteFile "tile.bmp"
timer = CreateTimer(100)
If WaitTimer(timer) < 1 Then RuntimeError "Missing timer tick"
FreeTimer timer
FreeImage duplicate
FreeImage tile
FreeImage menuImage
EndGraphics
Print "Vulkan pixel checks passed"
