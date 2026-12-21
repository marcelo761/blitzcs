Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 10, 10, 20
AmbientLight 180, 100, 60
s = CreateSphere(16)
PositionEntity s, 0, 0, 4
EntityColor s, 255, 255, 255
c = CreateCube()
PositionEntity c, 2.2, 0, 6
RotateEntity c, 25, 45, 0
EntityColor c, 200, 220, 255
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
