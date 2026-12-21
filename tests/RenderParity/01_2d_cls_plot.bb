Graphics3D 320,240,32,2
SetBuffer BackBuffer()
ClsColor 20, 40, 80
Cls
Color 255, 255, 0
For y = 10 To 220 Step 10
    For x = 10 To 300 Step 10
        Plot x, y
    Next
Next
Color 255, 0, 0
Plot 0, 0
Plot 319, 0
Plot 0, 239
Plot 319, 239
Color 0, 255, 128
Plot 160, 120
SaveBuffer BackBuffer(),"render_parity_out.bmp"
End
