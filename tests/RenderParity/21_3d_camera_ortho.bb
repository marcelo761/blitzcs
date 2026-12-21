Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraProjMode cam, 2
CameraZoom cam, 0.35
CameraClsColor cam, 18, 28, 44
CameraRange cam, 1, 100
light = CreateLight()
RotateEntity light, 35, 40, 0
a = CreateCube()
PositionEntity a, -2.0, 0, 10
RotateEntity a, 20, 30, 0
EntityColor a, 255, 80, 80
b = CreateCube()
PositionEntity b, 2.0, 0, 30
RotateEntity b, 20, 30, 0
EntityColor b, 80, 220, 120
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
