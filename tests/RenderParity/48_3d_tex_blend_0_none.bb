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
t = MakeCheckerTex(32, 255, 0, 0, 0, 0, 255, 1)
TextureBlend t, 0
c = CreateCube()
PositionEntity c, 0, 0, 4.2
RotateEntity c, 20, 35, 0
EntityFX c, 1
EntityColor c, 80, 220, 120
EntityTexture c, t
FreeTexture t
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
