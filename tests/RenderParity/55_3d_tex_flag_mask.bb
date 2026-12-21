Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 30, 50, 100
bg = CreateCube()
PositionEntity bg, 0, 0, 7
ScaleEntity bg, 3.5, 2.2, 0.2
EntityFX bg, 1
EntityColor bg, 255, 220, 40
t = CreateTexture(64, 64, 1 Or 4)
SetBuffer TextureBuffer(t)
ClsColor 0, 0, 0
Cls
Color 255, 40, 40
Rect 0, 0, 64, 64, 1
Color 0, 0, 0
Oval 12, 12, 40, 40, 1
SetBuffer BackBuffer()
LockBuffer TextureBuffer(t)
For y = 0 To 63
    For x = 0 To 63
        p = ReadPixelFast(x, y, TextureBuffer(t))
        If (p And $FFFFFF) = 0 Then WritePixelFast x, y, 0, TextureBuffer(t)
    Next
Next
UnlockBuffer TextureBuffer(t)
q = CreateCube()
PositionEntity q, 0, 0, 4.2
ScaleEntity q, 1.4, 1.4, 0.1
EntityFX q, 1
EntityTexture q, t
FreeTexture t
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
