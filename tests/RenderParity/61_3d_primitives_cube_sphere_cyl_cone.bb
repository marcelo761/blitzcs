Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 18, 26, 40
AmbientLight 30, 30, 40
l = CreateLight(1)
RotateEntity l, 35, 30, 0
p1 = CreateCube()
PositionEntity p1, -2.5, 0.8, 7.0
RotateEntity p1, 20, 35, 0
EntityColor p1, 255, 100, 80
p2 = CreateSphere(14)
PositionEntity p2, 0.5, 0.8, 7.0
EntityColor p2, 80, 220, 120
p3 = CreateCylinder(14)
PositionEntity p3, -2.0, -1.2, 7.0
RotateEntity p3, 15, 0, 0
EntityColor p3, 80, 160, 255
p4 = CreateCone(14)
PositionEntity p4, 1.5, -1.2, 7.0
EntityColor p4, 255, 220, 80
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
