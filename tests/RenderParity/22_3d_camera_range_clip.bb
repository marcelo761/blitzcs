Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 25, 25, 40
CameraRange cam, 4.0, 8.0
light = CreateLight()
RotateEntity light, 30, 20, 0
nearCube = CreateCube()
PositionEntity nearCube, -2.2, 0, 3.0
EntityColor nearCube, 255, 60, 60
midCube = CreateCube()
PositionEntity midCube, 0, 0, 6.0
RotateEntity midCube, 20, 35, 0
EntityColor midCube, 80, 255, 80
farCube = CreateCube()
PositionEntity farCube, 2.2, 0, 9.5
EntityColor farCube, 60, 120, 255
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
