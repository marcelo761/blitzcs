Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 30, 60, 140
bg = CreateCube()
PositionEntity bg, 0, 0, 7
ScaleEntity bg, 3, 2, 0.5
EntityFX bg, 1
EntityColor bg, 255, 220, 40
m = CreateMesh()
s = CreateSurface(m)
v0 = AddVertex(s, -2, -1.5, 4) : VertexColor s, v0, 255, 0, 0, 0.0
v1 = AddVertex(s,  2, -1.5, 4) : VertexColor s, v1, 255, 0, 0, 1.0
v2 = AddVertex(s,  2,  1.5, 4) : VertexColor s, v2, 0, 0, 255, 1.0
v3 = AddVertex(s, -2,  1.5, 4) : VertexColor s, v3, 0, 0, 255, 0.0
AddTriangle s, 0, 2, 1
AddTriangle s, 0, 3, 2
EntityFX m, 1 Or 2 Or 16 Or 32
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
