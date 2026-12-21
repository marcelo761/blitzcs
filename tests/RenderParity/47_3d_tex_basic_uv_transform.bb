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
CameraClsColor cam, 18, 22, 34
t = MakeCheckerTex(64, 255, 100, 60, 40, 180, 255, 1)
ScaleTexture t, 0.5, 0.5
PositionTexture t, 0.25, 0.1
RotateTexture t, 30
c = CreateCube()
PositionEntity c, 0, 0, 4.2
RotateEntity c, 25, 35, 0
EntityFX c, 1
EntityTexture c, t
FreeTexture t
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
