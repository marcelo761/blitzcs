Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 10, 14, 24
AmbientLight 20, 20, 30
l = CreateLight(1)
LightColor l, 220, 140, 80
RotateEntity l, 25, 25, 0
For i = 0 To 3
    s = CreateSphere(20)
    PositionEntity s, (i - 1.5) * 2.1, 0, 6.2
    EntityColor s, 160, 80, 60
    EntityShininess s, i * 0.33
Next
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
