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
CameraClsColor cam, 20, 30, 50
PositionEntity cam, 0, 2.5, -4
RotateEntity cam, 18, 0, 0
t = MakeCheckerTex(64, 240, 240, 240, 30, 30, 30, 1 Or 8)
m = CreateMesh()
s = CreateSurface(m)
v0 = AddVertex(s, -8, 0, 0, 0, 0)
v1 = AddVertex(s,  8, 0, 0, 16, 0)
v2 = AddVertex(s,  8, 0, 60, 16, 60)
v3 = AddVertex(s, -8, 0, 60, 0, 60)
AddTriangle s, 0, 2, 1
AddTriangle s, 0, 3, 2
EntityFX m, 1 Or 16
EntityTexture m, t
FreeTexture t
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
