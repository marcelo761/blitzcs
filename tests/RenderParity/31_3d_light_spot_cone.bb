Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 8, 8, 16
AmbientLight 10, 10, 10
l = CreateLight(3)
LightColor l, 255, 220, 100
LightRange l, 10.0
LightConeAngles l, 18, 45
PositionEntity l, 0, 0, 0
RotateEntity l, 0, 0, 0
m = CreateMesh()
surf = CreateSurface(m)
v0 = AddVertex(surf, -3, -2, 5) : VertexNormal surf, v0, 0, 0, -1
v1 = AddVertex(surf,  3, -2, 5) : VertexNormal surf, v1, 0, 0, -1
v2 = AddVertex(surf,  3,  2, 5) : VertexNormal surf, v2, 0, 0, -1
v3 = AddVertex(surf, -3,  2, 5) : VertexNormal surf, v3, 0, 0, -1
AddTriangle surf, 0, 2, 1
AddTriangle surf, 0, 3, 2
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
