Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 8, 8, 16
AmbientLight 10, 10, 10
l = CreateLight(2)
LightColor l, 120, 255, 160
LightRange l, 4.0
PositionEntity l, -1.5, 1.5, 2.2
s1 = CreateSphere(16)
PositionEntity s1, -1.3, 0, 4.5
s2 = CreateSphere(16)
PositionEntity s2, 1.5, 0, 5.5
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
