Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 15, 20, 35
AmbientLight 20, 20, 20
l = CreateLight(1)
RotateEntity l, 40, -60, 0
c1 = CreateCube()
PositionEntity c1, -1.6, 0, 5
RotateEntity c1, 20, 35, 0
EntityColor c1, 240, 120, 60
EntityFX c1, 0
c2 = CreateCube()
PositionEntity c2, 1.6, 0, 5
RotateEntity c2, 20, 35, 0
EntityColor c2, 240, 120, 60
EntityFX c2, 1
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
