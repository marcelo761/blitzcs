Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 12, 18, 28
AmbientLight 30, 30, 40
l = CreateLight(1)
RotateEntity l, 35, 45, 0
s1 = CreateSphere(6)
PositionEntity s1, -1.5, 0, 4.5
EntityColor s1, 200, 220, 255
EntityFX s1, 0
s2 = CreateSphere(6)
PositionEntity s2, 1.5, 0, 4.5
EntityColor s2, 200, 220, 255
EntityFX s2, 4
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
