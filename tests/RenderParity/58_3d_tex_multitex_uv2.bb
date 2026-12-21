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
CameraClsColor cam, 15, 20, 30
t1 = MakeCheckerTex(32, 255, 255, 255, 80, 80, 80, 1)
t2 = MakeGradTex(32, 1)
TextureCoords t2, 1
TextureBlend t2, 2
m = CreateMesh()
s = CreateSurface(m)
v0 = AddVertex(s, -1.8, -1.3, 4.2, 0, 0) : VertexTexCoords s, v0, 0, 0, 1, 1
v1 = AddVertex(s,  1.8, -1.3, 4.2, 2, 0) : VertexTexCoords s, v1, 1, 0, 1, 1
v2 = AddVertex(s,  1.8,  1.3, 4.2, 2, 2) : VertexTexCoords s, v2, 1, 1, 1, 1
v3 = AddVertex(s, -1.8,  1.3, 4.2, 0, 2) : VertexTexCoords s, v3, 0, 1, 1, 1
AddTriangle s, 0, 2, 1
AddTriangle s, 0, 3, 2
EntityFX m, 1 Or 16
EntityTexture m, t1, 0, 0
EntityTexture m, t2, 0, 1
FreeTexture t1
FreeTexture t2
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
