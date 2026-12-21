Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 10, 10, 20
AmbientLight 20, 20, 30
l = CreateLight(1)
LightColor l, 255, 180, 80
RotateEntity l, 35, 55, 0
s = CreateSphere(20)
PositionEntity s, 0, 0, 3.8
EntityColor s, 255, 255, 255
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
