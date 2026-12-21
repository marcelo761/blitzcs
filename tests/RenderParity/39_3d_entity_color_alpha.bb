Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 30, 80, 140
bg = CreateCube()
PositionEntity bg, 0, 0, 7
ScaleEntity bg, 3.5, 2.2, 0.2
EntityFX bg, 1
EntityColor bg, 250, 200, 50
c1 = CreateCube()
PositionEntity c1, -1.8, 0, 4.5
EntityFX c1, 1
EntityColor c1, 255, 40, 40
EntityAlpha c1, 1.0
c2 = CreateCube()
PositionEntity c2, 0, 0, 4.5
EntityFX c2, 1
EntityColor c2, 40, 220, 80
EntityAlpha c2, 0.6
c3 = CreateCube()
PositionEntity c3, 1.8, 0, 4.5
EntityFX c3, 1
EntityColor c3, 40, 100, 255
EntityAlpha c3, 0.25
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
