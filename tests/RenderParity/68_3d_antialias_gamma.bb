Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 10, 14, 24
AntiAlias 1
c = CreateCube()
PositionEntity c, 0, 0, 4.5
RotateEntity c, 28, 38, 12
EntityFX c, 1
EntityColor c, 255, 255, 255
SetGamma 128, 128, 128, 180, 100, 200
UpdateGamma 0
RenderWorld
SetGamma 128, 128, 128, 128, 128, 128
UpdateGamma 0
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
