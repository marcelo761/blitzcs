Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 60, 80, 120
bg = CreateCube()
PositionEntity bg, 0, 0, 7
ScaleEntity bg, 3.5, 2.5, 0.2
EntityFX bg, 1
EntityColor bg, 200, 200, 200
q = CreateCube()
PositionEntity q, 0, 0, 4.5
ScaleEntity q, 1.5, 1.2, 0.2
EntityFX q, 1
EntityColor q, 255, 40, 40
EntityAlpha q, 0.5
EntityBlend q, 1
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
