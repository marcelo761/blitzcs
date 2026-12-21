Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 5, 5, 10
AmbientLight 0, 0, 0
For i = 0 To 7
    a# = i * 45.0
    l = CreateLight(2)
    PositionEntity l, Cos(a) * 3.0, Sin(a) * 2.5, 2.5
    LightRange l, 2.0
    LightColor l, (i And 1) * 180 + 40, ((i Shr 1) And 1) * 180 + 40, ((i Shr 2) And 1) * 180 + 40
Next
s = CreateSphere(20)
PositionEntity s, 0, 0, 4.0
EntityColor s, 255, 255, 255
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
