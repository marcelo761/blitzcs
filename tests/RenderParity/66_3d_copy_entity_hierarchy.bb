Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 18, 22, 34
AmbientLight 30, 30, 40
l = CreateLight(1)
RotateEntity l, 40, 30, 0
parent = CreateCube()
PositionEntity parent, -1.8, 0, 6.0
RotateEntity parent, 20, 30, 0
EntityColor parent, 255, 90, 90
child = CreateSphere(10, parent)
PositionEntity child, 0, 1.6, 0
ScaleEntity child, 0.6, 0.6, 0.6
EntityColor child, 255, 240, 80
cp = CopyEntity(parent)
PositionEntity cp, 1.8, 0, 6.0
RotateEntity cp, -15, -35, 0
EntityColor cp, 80, 220, 120
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
