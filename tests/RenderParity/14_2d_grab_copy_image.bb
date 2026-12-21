Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 10, 20, 40
Cls
Color 255, 160, 0
Rect 20, 20, 64, 48, 1
Color 0, 220, 255
Oval 30, 26, 44, 36, 1
img = CreateImage(64, 48, 2)
GrabImage img, 20, 20, 0
Color 255, 0, 128
Rect 20, 20, 64, 48, 1
Color 255, 255, 0
Rect 34, 30, 36, 28, 1
GrabImage img, 20, 20, 1
cp = CopyImage(img)
DrawBlock img, 120, 20, 0
DrawBlock img, 220, 20, 1
DrawBlock cp, 120, 110, 0
DrawBlock cp, 220, 110, 1
FreeImage img
FreeImage cp
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
