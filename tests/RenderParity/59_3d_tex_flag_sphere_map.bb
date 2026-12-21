Graphics3D 320,240,32,2
SetBuffer BackBuffer()
Function MakeGradTex(sz, flags)
    Local t = CreateTexture(sz, sz, flags)
    Local b = TextureBuffer(t)
    Local x, y, r, g, bl
    LockBuffer b
    For y = 0 To sz - 1
        For x = 0 To sz - 1
            r = (x * 255) / (sz - 1)
            g = (y * 255) / (sz - 1)
            bl = 255 - r
            WritePixelFast x, y, ($FF000000 Or (r Shl 16) Or (g Shl 8) Or bl), b
        Next
    Next
    UnlockBuffer b
    Return t
End Function

cam = CreateCamera()
CameraClsColor cam, 15, 20, 32
t = MakeGradTex(64, 1 Or 64)
s = CreateSphere(20)
PositionEntity s, 0, 0, 3.8
EntityFX s, 1
EntityTexture s, t
FreeTexture t
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
