Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 20, 30, 50
PositionEntity cam, 0, 2.2, -5.5
RotateEntity cam, 18, 0, 0
AmbientLight 40, 40, 50
l = CreateLight(1)
RotateEntity l, 35, 25, 0
mir = CreateMirror()
floor = CreateCube()
ScaleEntity floor, 6, 0.02, 6
PositionEntity floor, 0, -0.02, 2
EntityFX floor, 1
EntityColor floor, 80, 120, 180
EntityAlpha floor, 0.5
c = CreateCube()
PositionEntity c, 0, 1.5, 2.5
RotateEntity c, 25, 40, 0
EntityColor c, 255, 110, 60
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
