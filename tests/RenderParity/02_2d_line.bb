Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 10, 15, 25
Cls
Color 255, 0, 0
Line 10, 10, 300, 10
Color 0, 255, 0
Line 10, 20, 10, 220
Color 0, 128, 255
Line 20, 20, 200, 200
Color 255, 255, 0
Line 200, 20, 20, 200
Color 255, 0, 255
Line 160, 120, 310, 50
Line 160, 120, 50, 230
Color 255, 255, 255
Line -40, 60, 360, 180
Line 80, -30, 240, 270
Line 100, 100, 100, 100
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
