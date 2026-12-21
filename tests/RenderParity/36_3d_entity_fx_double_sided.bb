Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 20, 24, 36
m1 = CreateMesh()
s1 = CreateSurface(m1)
v0 = AddVertex(s1, -2.2, -1, 5)
v1 = AddVertex(s1, -1.2,  1, 5)
v2 = AddVertex(s1, -0.2, -1, 5)
AddTriangle s1, 0, 2, 1
EntityColor m1, 255, 80, 80
EntityFX m1, 1
m2 = CreateMesh()
s2 = CreateSurface(m2)
v0 = AddVertex(s2, 0.2, -1, 5)
v1 = AddVertex(s2, 1.2,  1, 5)
v2 = AddVertex(s2, 2.2, -1, 5)
AddTriangle s2, 0, 2, 1
EntityColor m2, 80, 255, 120
EntityFX m2, 1 Or 16
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
