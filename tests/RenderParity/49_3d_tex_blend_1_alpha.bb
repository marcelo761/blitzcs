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
CameraClsColor cam, 15, 20, 30
t = MakeAlphaGradTex(64, 1 Or 2)
TextureBlend t, 1
c = CreateCube()
PositionEntity c, 0, 0, 4.2
RotateEntity c, 20, 35, 0
EntityFX c, 1
EntityColor c, 40, 120, 255
EntityTexture c, t
FreeTexture t
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
