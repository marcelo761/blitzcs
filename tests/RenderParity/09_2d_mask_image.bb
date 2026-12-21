Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 40, 60, 120
Cls
img = CreateImage(64, 48)
SetBuffer ImageBuffer(img)
ClsColor 255, 0, 255
Cls
Color 0, 0, 0
Rect 6, 6, 20, 36, 1
Color 255, 255, 0
Rect 26, 6, 20, 36, 1
Color 255, 0, 255
Oval 18, 12, 20, 24, 1
SetBuffer BackBuffer()
DrawImage img, 20, 30
MaskImage img, 255, 0, 255
DrawImage img, 120, 30
MaskImage img, 0, 0, 0
DrawImage img, 220, 30
MaskImage img, 255, 255, 0
DrawImage img, 120, 120
FreeImage img
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
