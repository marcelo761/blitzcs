Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 16, 24, 32
Cls
img = CreateImage(40, 30)
SetBuffer ImageBuffer(img)
ClsColor 0, 0, 0
Cls
Color 255, 100, 60
Rect 0, 0, 40, 30, 1
Color 255, 255, 255
Rect 0, 0, 40, 30, 0
SetBuffer BackBuffer()
DrawImage img, 60, 60
MidHandle img
DrawImage img, 160, 60
HandleImage img, 40, 30
DrawImage img, 260, 60
AutoMidHandle 1
img2 = CreateImage(32, 32)
SetBuffer ImageBuffer(img2)
Color 60, 200, 255
Oval 0, 0, 32, 32, 1
SetBuffer BackBuffer()
DrawImage img2, 160, 160
AutoMidHandle 0
Color 255, 255, 0
Plot 60, 60
Plot 160, 60
Plot 260, 60
Plot 160, 160
FreeImage img
FreeImage img2
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
