Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 30, 30, 50
Cls
img = CreateImage(32, 32)
SetBuffer ImageBuffer(img)
ClsColor 0, 0, 0
Cls
Color 255, 80, 80
Rect 0, 0, 16, 16, 1
Color 80, 255, 80
Rect 16, 0, 16, 16, 1
Color 80, 80, 255
Rect 16, 16, 16, 16, 1
SetBuffer BackBuffer()
Viewport 10, 10, 140, 100
TileImage img, 5, 5
Viewport 170, 10, 140, 100
TileBlock img, 10, 10
Viewport 0, 0, 320, 240
DrawImageRect img, 40, 140, 0, 0, 24, 24
DrawBlockRect img, 120, 140, 8, 8, 24, 24
DrawImageRect img, 200, 140, 16, 0, 16, 32
FreeImage img
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
