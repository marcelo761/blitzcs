Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 180, 190, 210
CameraFogMode cam, 1
CameraFogColor cam, 180, 190, 210
CameraFogRange cam, 3, 15
light = CreateLight()
RotateEntity light, 30, 45, 0
For i = 0 To 5
    c = CreateCube()
    PositionEntity c, (i - 2.5) * 1.6, 0, 4 + i * 2.1
    RotateEntity c, 20, 35, 0
    EntityColor c, 240, 80, 60
Next
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
