Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 20, 20, 30
CameraFogMode cam, 1
CameraFogColor cam, 220, 60, 60
CameraFogRange cam, 6, 6
c1 = CreateCube()
PositionEntity c1, -2.0, 0, 5
EntityFX c1, 1
EntityColor c1, 60, 255, 60
c2 = CreateCube()
PositionEntity c2, 0, 0, 7
EntityFX c2, 1
EntityColor c2, 60, 255, 60
c3 = CreateCube()
PositionEntity c3, 2.0, 0, 7
EntityFX c3, 1 Or 8
EntityColor c3, 60, 160, 255
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
