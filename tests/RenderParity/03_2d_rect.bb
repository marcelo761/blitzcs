Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 15, 15, 30
Cls
Color 220, 60, 60
Rect 20, 20, 80, 60, 1
Color 60, 220, 60
Rect 60, 50, 90, 70, 0
Color 60, 120, 240
Rect 180, 30, 100, 90, 1
Color 255, 220, 0
Rect 180, 30, 100, 90, 0
Color 255, 255, 255
Rect -15, 150, 50, 50, 1
Rect 290, 210, 60, 60, 1
Rect 120, 150, 1, 40, 1
Rect 130, 150, 40, 1, 1
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
