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
CameraClsColor cam, 60, 100, 160
PositionEntity cam, 16, 12, -8
RotateEntity cam, 28, 0, 0
AmbientLight 50, 50, 60
l = CreateLight(1)
RotateEntity l, 45, 35, 0
ter = CreateTerrain(32)
TerrainDetail ter, 2000, 0
TerrainShading ter, 1
For z = 0 To 31
    For x = 0 To 31
        dx# = (x - 16.0) / 8.0
        dz# = (z - 16.0) / 8.0
        h# = Exp(-(dx * dx + dz * dz)) * 0.8
        ModifyTerrain ter, x, z, h
    Next
Next
ScaleEntity ter, 1, 10, 1
t = MakeCheckerTex(32, 100, 200, 80, 70, 150, 60, 1)
ScaleTexture t, 8, 8
EntityTexture ter, t
FreeTexture t
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
