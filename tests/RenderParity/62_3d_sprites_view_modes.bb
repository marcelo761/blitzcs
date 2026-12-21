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
CameraClsColor cam, 18, 24, 36
RotateEntity cam, 12, 20, 0
t = MakeCheckerTex(32, 255, 200, 40, 220, 60, 80, 1)
For m = 1 To 4
    sp = CreateSprite()
    PositionEntity sp, (m - 2.5) * 2.2, 0, 7.0
    RotateEntity sp, 0, 35, 25
    ScaleSprite sp, 0.7, 0.9
    RotateSprite sp, (m - 1) * 15
    HandleSprite sp, 0.0, 0.0
    SpriteViewMode sp, m
    EntityTexture sp, t
Next
FreeTexture t
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
