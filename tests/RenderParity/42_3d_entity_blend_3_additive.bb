Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 40, 50, 80
bg = CreateCube()
PositionEntity bg, 0, 0, 7
ScaleEntity bg, 3.5, 2.5, 0.2
EntityFX bg, 1
EntityColor bg, 80, 100, 140
q = CreateCube()
PositionEntity q, 0, 0, 4.5
ScaleEntity q, 1.5, 1.2, 0.2
EntityFX q, 1
EntityColor q, 180, 100, 60
EntityAlpha q, 0.75
EntityBlend q, 3
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
