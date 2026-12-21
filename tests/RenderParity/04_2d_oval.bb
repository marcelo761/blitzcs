Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 12, 20, 32
Cls
Color 255, 80, 80
Oval 20, 20, 80, 80, 1
Color 80, 255, 80
Oval 120, 20, 120, 60, 1
Color 80, 160, 255
Oval 20, 120, 60, 100, 1
Color 255, 255, 80
Oval 110, 100, 110, 90, 0
Color 255, 120, 255
Oval 240, 130, 100, 100, 1
Oval -20, -20, 60, 60, 0
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
