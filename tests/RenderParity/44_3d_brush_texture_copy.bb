Graphics3D 320,240,32,2
SetBuffer BackBuffer()
Function MakeCheckerTex(sz, r1, g1, b1, r2, g2, b2, flags)
    Local t = CreateTexture(sz, sz, flags)
    Local b = TextureBuffer(t)
    Local x, y, stepSz = sz / 4
    If stepSz < 1 Then stepSz = 1
    SetBuffer b
    For y = 0 To sz - 1
        For x = 0 To sz - 1
            If (((x / stepSz) + (y / stepSz)) Mod 2) = 0 Then
                Color r1, g1, b1
            Else
                Color r2, g2, b2
            EndIf
            Plot x, y
        Next
    Next
    SetBuffer BackBuffer()
    Return t
End Function

cam = CreateCamera()
CameraClsColor cam, 20, 24, 36
t = MakeCheckerTex(64, 255, 220, 40, 40, 80, 220, 1)
b = CreateBrush(255, 255, 255)
BrushFX b, 1
BrushTexture b, t
FreeTexture t
c1 = CreateCube()
PositionEntity c1, -1.6, 0, 5
RotateEntity c1, 20, 30, 0
PaintEntity c1, b
FreeBrush b
eb = GetEntityBrush(c1)
c2 = CreateCube()
PositionEntity c2, 1.6, 0, 5
RotateEntity c2, 20, -30, 0
PaintSurface GetSurface(c2, 1), eb
FreeBrush eb
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
