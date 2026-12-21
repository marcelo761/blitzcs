Graphics3D 320,240,32,2
SetBuffer BackBuffer()
cam = CreateCamera()
CameraClsColor cam, 20, 30, 50
For i = 0 To 4
    c = CreateCube()
    PositionEntity c, (i - 2) * 1.4, 0, 4 + i * 2.0
    EntityFX c, 1
    EntityColor c, 255, 180, 60
    EntityAutoFade c, 5.0, 11.0
Next
RenderWorld
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
