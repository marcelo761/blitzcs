Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 40, 110, 170
cube = CreateCube()
EntityFX cube, 1
PositionEntity cube, 0, 0, 5
RotateEntity cube, 20, 35, 0
CameraClsMode cam, 1, 1
RenderWorld
CameraClsMode cam, 0, 1
PositionEntity cube, 1.8, 0, 5
EntityColor cube, 255, 120, 60
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
