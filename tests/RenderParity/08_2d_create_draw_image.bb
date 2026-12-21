Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 20, 20, 50
Cls
img = CreateImage(48, 48)
SetBuffer ImageBuffer(img)
ClsColor 0, 0, 0
Cls
Color 255, 80, 80
Rect 4, 4, 40, 40, 1
Color 80, 255, 80
Oval 10, 10, 28, 28, 1
Color 0, 0, 0
Rect 18, 18, 12, 12, 1
SetBuffer BackBuffer()
DrawImage img, 30, 40
DrawBlock img, 120, 40
DrawImage img, 210, 40
Color 255, 255, 0
Rect 30, 110, 140, 48, 1
DrawImage img, 40, 110
DrawBlock img, 110, 110
FreeImage img
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
