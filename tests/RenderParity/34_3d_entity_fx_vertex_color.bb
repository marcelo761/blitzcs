Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 12, 16, 24
m = CreateMesh()
s = CreateSurface(m)
v0 = AddVertex(s, -2, -1.5, 4) : VertexColor s, v0, 255, 0, 0
v1 = AddVertex(s,  0,  1.5, 4) : VertexColor s, v1, 0, 255, 0
v2 = AddVertex(s,  2, -1.5, 4) : VertexColor s, v2, 0, 0, 255
AddTriangle s, 0, 1, 2
EntityFX m, 1 Or 2 Or 16
m2 = CopyEntity(m)
PositionEntity m2, 0, -0.5, 5.5
EntityFX m2, 1 Or 16
EntityColor m2, 255, 255, 255
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
