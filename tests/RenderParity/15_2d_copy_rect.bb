Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 12, 24, 36
Cls
Color 255, 60, 60
Rect 10, 10, 50, 50, 1
Color 60, 255, 60
Rect 30, 30, 50, 50, 1
Color 60, 120, 255
Rect 50, 10, 30, 30, 1
CopyRect 10, 10, 70, 70, 120, 10
CopyRect 20, 20, 40, 40, 30, 30
t = CreateTexture(64, 64, 256)
CopyRect 10, 10, 64, 64, 0, 0, BackBuffer(), TextureBuffer(t)
CopyRect 0, 0, 64, 64, 20, 120, TextureBuffer(t), BackBuffer()
CopyRect -10, 0, 64, 64, 150, 120, TextureBuffer(t), BackBuffer()
FreeTexture t
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
