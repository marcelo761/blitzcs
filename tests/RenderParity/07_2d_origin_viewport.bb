Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 30, 30, 40
Cls
Viewport 40, 30, 200, 150
ClsColor 10, 60, 30
Cls
Origin 40, 30
Color 255, 80, 80
Rect -20, -10, 100, 80, 1
Color 255, 255, 0
Line -30, 70, 240, 70
Color 80, 180, 255
Oval 100, 40, 130, 130, 1
Color 255, 255, 255
Rect 0, 0, 200, 150, 0
Viewport 0, 0, 320, 240
Origin 0, 0
Color 255, 0, 255
Rect 39, 29, 202, 152, 0
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
