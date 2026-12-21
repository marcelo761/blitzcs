Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 18, 22, 34
AmbientLight 30, 30, 40
l = CreateLight(1)
RotateEntity l, 35, 35, 0
b1 = CreateBrush(255, 80, 80)
BrushFX b1, 1
BrushAlpha b1, 0.7
BrushBlend b1, 1
b2 = CreateBrush(80, 200, 255)
BrushShininess b2, 0.9
c1 = CreateCube()
PositionEntity c1, -1.6, 0, 5
RotateEntity c1, 20, 35, 0
PaintEntity c1, b1
c2 = CreateSphere(18)
PositionEntity c2, 1.6, 0, 5
PaintSurface GetSurface(c2, 1), b2
FreeBrush b1
FreeBrush b2
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
