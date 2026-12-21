Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 20, 30, 50
Cls
LockBuffer BackBuffer()
Color 255, 0, 0
Rect 0, 0, 320, 240, 1
Cls
Color 255, 255, 0
Line 10, 10, 300, 220
Color 0, 255, 255
Line 300, 10, 10, 220
Color 255, 128, 0
Line 160, 0, 160, 239
UnlockBuffer BackBuffer()
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
