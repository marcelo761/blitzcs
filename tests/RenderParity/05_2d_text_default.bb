Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 10, 10, 20
Cls
Color 255, 255, 255
Text 10, 10, "BlitzCS Parity 123"
Color 255, 120, 60
Text 160, 60, "Centered X", 1, 0
Color 80, 255, 120
Text 160, 120, "Centered XY", 1, 1
Color 80, 180, 255
Text 310, 180, "Clipped Right Edge"
Color 255, 255, 0
Text 10, 210, "ABCXYZ abcxyz 0123456789"
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
