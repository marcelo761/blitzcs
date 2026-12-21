Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 12, 16, 26
WireFrame 1
c = CreateCube()
PositionEntity c, -1.5, 0, 5.0
RotateEntity c, 25, 35, 0
EntityFX c, 1
EntityColor c, 80, 255, 120
s = CreateSphere(10)
PositionEntity s, 1.5, 0, 5.0
EntityFX s, 1
EntityColor s, 255, 180, 60
RenderWorld
WireFrame 0
Color 255, 80, 80
Rect 10, 10, 40, 20, 1
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
