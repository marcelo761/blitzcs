Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 180, 200, 220
bg = CreateCube()
PositionEntity bg, 0, 0, 7
ScaleEntity bg, 3.5, 2.5, 0.2
EntityFX bg, 1
EntityColor bg, 200, 180, 160
q = CreateCube()
PositionEntity q, 0, 0, 4.5
ScaleEntity q, 1.5, 1.2, 0.2
EntityFX q, 1
EntityColor q, 128, 64, 255
EntityBlend q, 2
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
