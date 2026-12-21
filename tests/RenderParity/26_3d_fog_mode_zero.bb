Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 15, 25, 45
CameraFogMode cam, 1
CameraFogColor cam, 255, 0, 0
CameraFogRange cam, 1, 2
CameraFogMode cam, 0
c = CreateCube()
PositionEntity c, 0, 0, 5
RotateEntity c, 20, 30, 0
EntityFX c, 1
EntityColor c, 60, 220, 180
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
