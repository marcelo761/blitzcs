Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 20, 30, 40
Cls
Color 180, 90, 210
Rect 10, 10, 60, 60, 1
GetColor 30, 30
Color ColorRed(), ColorGreen(), ColorBlue()
Rect 90, 10, 60, 60, 1
img = CreateImage(40, 40)
SetBuffer ImageBuffer(img)
ClsColor 40, 180, 120
Cls
Color 255, 200, 40
Oval 4, 4, 32, 32, 1
SetBuffer BackBuffer()
SaveImage img, "tmp_parity_img.bmp"
loaded = LoadImage("tmp_parity_img.bmp")
DrawBlock loaded, 180, 20
DrawImage loaded, 180, 90
FreeImage img
FreeImage loaded
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
