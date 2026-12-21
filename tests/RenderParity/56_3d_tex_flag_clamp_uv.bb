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
CameraClsColor cam, 15, 20, 30
Function MakeQuad(cx#)
    Local m = CreateMesh()
    Local s = CreateSurface(m)
    Local v0 = AddVertex(s, cx - 0.8, -0.8, 4.5, -0.5, -0.5)
    Local v1 = AddVertex(s, cx + 0.8, -0.8, 4.5,  1.5, -0.5)
    Local v2 = AddVertex(s, cx + 0.8,  0.8, 4.5,  1.5,  1.5)
    Local v3 = AddVertex(s, cx - 0.8,  0.8, 4.5, -0.5,  1.5)
    AddTriangle s, 0, 2, 1
    AddTriangle s, 0, 3, 2
    EntityFX m, 1 Or 16
    Return m
End Function
tWrap = MakeCheckerTex(16, 255, 60, 60, 60, 255, 60, 1)
tClamp = MakeCheckerTex(16, 255, 60, 60, 60, 255, 60, 1 Or 16 Or 32)
m1 = MakeQuad(-1.1) : EntityTexture m1, tWrap
m2 = MakeQuad(1.1) : EntityTexture m2, tClamp
FreeTexture tWrap
FreeTexture tClamp
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
