Graphics3D 320,240,32,2
SetBuffer BackBuffer()
c1 = CreateCamera()
CameraViewport c1, 0, 0, 160, 240
CameraClsColor c1, 10, 40, 70
EntityOrder c1, 1
c2 = CreateCamera()
CameraViewport c2, 160, 0, 160, 240
CameraClsColor c2, 70, 30, 10
EntityOrder c2, 0
c3 = CreateCamera()
CameraViewport c3, 100, 70, 120, 100
CameraClsColor c3, 20, 70, 20
EntityOrder c3, -1
cube = CreateCube()
PositionEntity cube, 0, 0, 5
RotateEntity cube, 25, 40, 0
EntityColor cube, 240, 220, 120
light = CreateLight()
RotateEntity light, 40, -30, 0
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
