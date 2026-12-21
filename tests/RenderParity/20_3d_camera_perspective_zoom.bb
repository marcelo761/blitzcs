Graphics3D 320,240,32,2
SetBuffer BackBuffer()
c1 = CreateCamera()
CameraViewport c1, 0, 0, 106, 240
CameraClsColor c1, 20, 20, 40
CameraZoom c1, 0.6
c2 = CreateCamera()
CameraViewport c2, 106, 0, 107, 240
CameraClsColor c2, 20, 40, 20
CameraZoom c2, 1.0
c3 = CreateCamera()
CameraViewport c3, 213, 0, 107, 240
CameraClsColor c3, 40, 20, 20
CameraZoom c3, 1.8
cube = CreateCube()
EntityColor cube, 230, 200, 80
PositionEntity cube, 0, 0, 6
RotateEntity cube, 25, 40, 0
light = CreateLight()
RotateEntity light, 45, 30, 0
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
