Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 30, 90, 120
CameraFogMode cam, 1
CameraFogColor cam, 30, 90, 120
CameraFogRange cam, 2, 12
AmbientLight 40, 40, 40
light = CreateLight()
RotateEntity light, 45, 30, 0
c1 = CreateSphere(12)
PositionEntity c1, -1.8, 0, 6
EntityColor c1, 255, 200, 60
c2 = CreateSphere(12)
PositionEntity c2, 1.8, 0, 8
EntityFX c2, 1
EntityColor c2, 255, 100, 200
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
