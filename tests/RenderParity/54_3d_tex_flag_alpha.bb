Graphics3D 320,240,32,2
SetBuffer BackBuffer()
Function MakeAlphaGradTex(sz, flags)
    Local t = CreateTexture(sz, sz, flags)
    Local b = TextureBuffer(t)
    Local x, y, a, r, g, bl
    LockBuffer b
    For y = 0 To sz - 1
        For x = 0 To sz - 1
            a = (x * 255) / (sz - 1)
            r = 255
            g = (y * 255) / (sz - 1)
            bl = 40
            WritePixelFast x, y, ((a Shl 24) Or (r Shl 16) Or (g Shl 8) Or bl), b
        Next
    Next
    UnlockBuffer b
    Return t
End Function

cam = CreateCamera()
CameraClsColor cam, 40, 80, 140
bg = CreateCube()
PositionEntity bg, 0, 0, 7
ScaleEntity bg, 3.5, 2.2, 0.2
EntityFX bg, 1
EntityColor bg, 250, 220, 50
t1 = MakeAlphaGradTex(64, 1 Or 2)
c1 = CreateCube()
PositionEntity c1, -1.5, 0, 4.5
EntityFX c1, 1
EntityTexture c1, t1
t2 = MakeAlphaGradTex(64, 2)
c2 = CreateCube()
PositionEntity c2, 1.5, 0, 4.5
EntityFX c2, 1
EntityTexture c2, t2
FreeTexture t1
FreeTexture t2
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
